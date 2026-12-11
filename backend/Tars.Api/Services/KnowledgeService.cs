using System.Text.Json;
using System.Text.RegularExpressions;
using Tars.Api.Data;
using Tars.Api.Models;
using Tars.Api.Services.Brd;
using Microsoft.Extensions.Options;

namespace Tars.Api.Services;

/// Process guide: answers "how do I…" questions from the HRMS support window using the project's BRD/PRD chunks.
/// Retrieval over every module of the project (conversation topic anchored, or current page boosted) → score gate → grounded answer → log.
/// Spec: docs/sdd/specs/process-guide.md.
public sealed partial class KnowledgeService(
    ModuleRepository modules,
    KnowledgeRepository log,
    GeminiClientService gemini,
    DocumentFileRepository files,
    DocumentImageRepository docImages,
    DocumentLinkService links,
    QdrantVectorService qdrant,
    ProjectSearchMetaCache searchMeta,
    IOptions<KnowledgeOptions> options,
    ILogger<KnowledgeService> logger)
{
    private readonly KnowledgeOptions _o = options.Value;

    public sealed record ConversationAnchor(
        int? ExplicitModuleId,
        int? AnchoredModuleId,
        string? ActiveModuleName,
        IReadOnlySet<string> AnchoredDocuments,
        string? LastValidUser,
        bool IsExplicitSwitch)
    {
        public int? ActiveModuleId => ExplicitModuleId ?? AnchoredModuleId;
    }

    public sealed record ScoredCandidate(
        int ChunkId,
        int ModuleId,
        string ModuleName,
        string? DocumentName,
        string? SectionTitle,
        int Dims,
        double RawCosine,
        double Margin,
        double StandaloneCosine,
        double StandaloneMargin);

    public sealed record RankedCandidate(
        int ChunkId,
        int ModuleId,
        string ModuleName,
        string? DocumentName,
        string? SectionTitle,
        int Dims,
        double RawCosine,
        double Gated,
        double Margin);

    private sealed record RetrievalOutcome(
        bool HasDocuments,
        IReadOnlyList<DocumentMatcher.Doc> Docs,
        string Asked,
        string DocContext,
        bool ExplicitDoc,
        ConversationAnchor Anchor,
        List<ProjectChunk> Ranked,
        double? GateRaw,
        int GateDims,
        double GateMargin,
        string GateModuleName,
        List<ProjectChunk>? AllSqlChunks);

    /// emit (stream endpoint only, spec assistant-streaming.md): status / delta / step / reset events while the answer is built.
    /// The returned answer is the same as without emit; the caller sends it as the final "done" event.
    public async Task<KnowledgeAnswerDto> AskAsync(Project project, KnowledgeAskDto dto, CancellationToken ct = default,
        Func<KnowledgeStreamEvent, Task>? emit = null)
    {
        var streaming = emit is not null;
        emit ??= _ => Task.CompletedTask;
        await emit(KnowledgeStreamEvent.Status("searching"));
        var question = TextNormalizer.Normalize(dto.Question);
        var rawHistory = (dto.History ?? []).Where(h => !string.IsNullOrWhiteSpace(h.Text)).TakeLast(10)
            .Select(h => new KnowledgeTurnDto
            {
                Role = h.Role == "assistant" ? "assistant" : "user",
                Text = TextNormalizer.Normalize(h.Text),
                ModuleName = string.IsNullOrWhiteSpace(h.ModuleName) ? null : h.ModuleName.Trim(),
                Documents = h.Documents?.Where(d => !string.IsNullOrWhiteSpace(d)).Select(d => d.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
                OutOfScope = h.OutOfScope
            }).ToList();
        var history = FilterInScopeTurns(rawHistory, _o.OutOfScopeMessage)
            .Select(h => (h.Role, h.Text)).ToList();

        var routePath = string.IsNullOrWhiteSpace(dto.RoutePath) ? ModuleRepository.NormalizePath(dto.PageUrl) : dto.RoutePath.Trim();
        var projectModules = await modules.GetByProjectAsync(project.ProjectId);
        var current = ModuleRepository.Match(projectModules, routePath, dto.ModuleName);

        // Overall answer budget governs both query embedding (via a short linked timeout) and LLM answer generation.
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(Math.Max(5, _o.AnswerTimeoutSeconds)));
        using var embedBudget = CancellationTokenSource.CreateLinkedTokenSource(budget.Token);
        embedBudget.CancelAfter(TimeSpan.FromSeconds(Math.Min(10, Math.Max(5, _o.AnswerTimeoutSeconds))));

        RetrievalOutcome retrieval;
        if (qdrant.IsEnabled)
        {
            try
            {
                retrieval = await RetrieveViaQdrantAsync(project, projectModules, question, rawHistory, current, embedBudget.Token, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                logger.LogWarning("Process guide Qdrant retrieval for {Project} failed ({Msg}); falling back to SQL lexical search", project.ProjectCode, ex.Message);
                retrieval = await RetrieveViaSqlAsync(project, projectModules, question, rawHistory, current);
            }
        }
        else
        {
            retrieval = await RetrieveViaSqlAsync(project, projectModules, question, rawHistory, current);
        }

        if (!retrieval.HasDocuments)
            return await Finish(project, dto, routePath, current, question, "noDocuments", _o.NoDocumentsMessage, [], [], null, gemini.IsMock ? "mock" : "gemini");

        var asked = retrieval.Asked;
        var docs = retrieval.Docs;
        var explicitDoc = retrieval.ExplicitDoc;
        var docContext = retrieval.DocContext;
        var anchor = retrieval.Anchor;
        var ranked = retrieval.Ranked;

        Task<KnowledgeAnswerDto> DeliverMatch(double? score, string mode) =>
            DocumentReply(project, dto, routePath, current, question,
                DocumentMatcher.Match(asked, docs, docContext, anchor.ActiveModuleId, anchor.AnchoredDocuments), score, mode);

        if (ranked.Count == 0)
            return explicitDoc ? await DeliverMatch(null, gemini.IsMock ? "mock" : "gemini")
                : await Finish(project, dto, routePath, current, question, "outOfScope", _o.OutOfScopeMessage, [], [], null, gemini.IsMock ? "mock" : "gemini");

        var top = retrieval.GateRaw!.Value;
        var space = Space(retrieval.GateDims);
        logger.LogInformation("Process guide '{Question}' for {Project}: best score {Score:F3} (gate {Gate:F2}, {Mode}, margin {Margin:F3}, {Module}, anchor {Anchor})",
            Trunc(question, 80), project.ProjectCode, top, Gate(retrieval.GateDims), space, retrieval.GateMargin, retrieval.GateModuleName,
            anchor.ActiveModuleName ?? "(none)");

        if (retrieval.GateMargin < 0)
            return explicitDoc ? await DeliverMatch(top, space)
                : await Finish(project, dto, routePath, current, question, "outOfScope", _o.OutOfScopeMessage, [], [], top, space);

        // Offline only when Gemini itself is off. Chunks embedded with mock vectors (an upload whose Gemini embedding failed)
        // are still searched lexically, but the live model writes the full answer from them.
        if (gemini.IsMock)
        {
            if (explicitDoc) return await DeliverMatch(top, "mock");
            // Offline: return the whole section of the best passage (no generation), clearly labelled.
            var best = ranked[0];
            var passage = await GetSectionPassageAsync(best, retrieval.AllSqlChunks);
            var mockImgs = await CollectFallbackPassageImagesAsync(project, best, ct);
            return await Finish(project, dto, routePath, current, question, "answered",
                $"From the {best.ModuleName} documentation:\n{passage}", [], [Source(best)], top, "mock", images: mockImgs);
        }

        await emit(KnowledgeStreamEvent.Status("writing"));
        // Model text is shown while it is written only when it will be the reply: an in-scope how_to / information / clarify
        // answer whose intent the server's rules do not override. Every other reply is written by the server and arrives in
        // "done" (spec assistant-streaming.md AC-3).
        var mayStream = streaming && !explicitDoc && !IntentRules.LooksLikeActionStatus(question) && !IntentRules.LooksLikeActionRequest(question);
        int sentChars = 0, sentSteps = 0;
        async Task Reset()
        {
            if (sentChars > 0 || sentSteps > 0) await emit(KnowledgeStreamEvent.Reset());
            sentChars = 0; sentSteps = 0;
        }
        async Task OnPartial(GeminiClientService.GuidePartial p)
        {
            if (p.Restart) { await Reset(); return; }
            if (!mayStream || p.InScope != true || p.Intent is not (KnowledgeIntents.HowTo or KnowledgeIntents.Information or KnowledgeIntents.Clarify)) return;
            if (p.Answer.Length > sentChars) { await emit(KnowledgeStreamEvent.Delta(p.Answer[sentChars..])); sentChars = p.Answer.Length; }
            for (; sentSteps < Math.Min(15, p.Steps.Count); sentSteps++) await emit(KnowledgeStreamEvent.Step(sentSteps, p.Steps[sentSteps]));
        }
        try
        {
            var excerptChunks = await WithSectionFamilyAsync(ranked, anchor.ActiveModuleId, retrieval.AllSqlChunks);
            if (excerptChunks.Count > ranked.Count)
                logger.LogInformation("Process guide: added {Count} more chunk(s) of '{Section}' so the procedure is complete", excerptChunks.Count - ranked.Count, Family(ranked[0]));
            var excerpts = excerptChunks.Select(Excerpt).ToList();
            var candidateImages = await CollectCandidateImagesAsync(excerptChunks, anchor.ActiveModuleId, ct);
            var promptImages = candidateImages.Select(FormatPromptImage).ToList();
            var a = await gemini.AnswerFromDocumentsAsync(asked, history, excerpts, _o.AnswerModel, budget.Token,
                docs.Select(d => $"{d.FileName} (module: {d.ModuleName})").ToList(), streaming ? OnPartial : null, promptImages);
            var intent = explicitDoc ? KnowledgeIntents.DocumentRequest
                : IntentRules.LooksLikeActionStatus(question) ? KnowledgeIntents.ActionStatus
                : IntentRules.LooksLikeActionRequest(question) ? KnowledgeIntents.ExecuteAction
                : a.Intent;
            logger.LogInformation("Process guide intent: {Intent} (model {ModelIntent}, explicit document request {Explicit})", intent, a.Intent, explicitDoc);

            // Document requests return the original uploaded file, never a summary (AC-4/AC-5).
            if (intent == KnowledgeIntents.DocumentRequest && (a.InScope || explicitDoc))
            {
                var picked = (a.Documents ?? []).Select(n => docs[n - 1]).ToList();
                var matched = DocumentMatcher.Match(asked, docs, docContext, anchor.ActiveModuleId, anchor.AnchoredDocuments);
                // "Share the Cluster Master PDF" names no type and fits the BRD and the SOP equally: ask, don't pick one (AC-5).
                if (DocumentMatcher.RequestedType(question) is null && matched.Count > 1 && picked.All(matched.Contains)) picked = matched;
                if (anchor.ActiveModuleId is int aid && matched.Any(m => m.ModuleId == aid) && picked.All(p => p.ModuleId != aid))
                    picked = matched;
                return await DocumentReply(project, dto, routePath, current, question, picked.Count > 0 ? picked : matched, top, "gemini");
            }
            var usedChunks = (a.UsedSources.Count > 0 ? a.UsedSources.Select(n => excerptChunks[n - 1]) : excerptChunks.Take(1)).ToList();
            var used = usedChunks.Select(Source).Distinct().ToList();

            // TARS performs no HRMS actions (golden rule 6): say so first, with where it is done, and offer guidance (AC-2).
            // The model's wording is used only when it classified the action itself; otherwise its text is a how-to answer.
            if (intent == KnowledgeIntents.ActionStatus)
                return await Finish(project, dto, routePath, current, question, "actionUnsupported", ActionStatusMessage, [], [], top, "gemini", intent);
            if (intent == KnowledgeIntents.ExecuteAction)
            {
                var text = a.Intent == KnowledgeIntents.ExecuteAction && a.InScope && a.Answer.Length > 0 ? a.Answer : ActionUnsupportedMessage;
                return await Finish(project, dto, routePath, current, question, "actionUnsupported", text, [], a.InScope ? used : [], top, "gemini", intent);
            }
            if (!a.InScope)
                return await Finish(project, dto, routePath, current, question, "outOfScope", _o.OutOfScopeMessage, [], [], top, "gemini", intent);

            var imgExpires = DateTimeOffset.UtcNow + DocumentLinkService.ImageLifetime;
            var answerImages = BuildAnswerImages(a, intent, candidateImages, usedChunks, anchor.ActiveModuleId,
                m => links.CreateImageUrl(project.ProjectId, m.ModuleId, m.ImageId, imgExpires));
            return await Finish(project, dto, routePath, current, question, intent == KnowledgeIntents.Clarify ? "clarify" : "answered",
                a.Answer, a.Steps, used, top, "gemini", intent, images: answerImages);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            await Reset();                                                    // partial model text is not the reply any more
            if (explicitDoc) return await DeliverMatch(top, "gemini");        // finding the file needs no model
            // Model unavailable: never invent; fall back to the best matching passage.
            logger.LogWarning("Process guide answer failed ({Msg}); returning the best passage", ex.Message);
            var best = ranked[0];
            var passage = await GetSectionPassageAsync(best, retrieval.AllSqlChunks);
            var fallbackImgs = await CollectFallbackPassageImagesAsync(project, best, ct);
            return await Finish(project, dto, routePath, current, question, "answered",
                $"I couldn't write a step-by-step answer right now. This part of the {best.ModuleName} documentation looks relevant:\n{passage}",
                [], [Source(best)], top, "gemini", images: fallbackImgs);
        }
    }

    private async Task<RetrievalOutcome> RetrieveViaQdrantAsync(
        Project project, IReadOnlyList<ProjectModule> projectModules, string question, IReadOnlyList<KnowledgeTurnDto> rawHistory,
        ProjectModule? current, CancellationToken embedToken, CancellationToken ct)
    {
        var meta = await searchMeta.GetProjectMetaAsync(project.ProjectId, ct);
        if (!meta.HasChunks)
            return new(false, [], question, "", false, EmptyAnchor, [], null, 0, 0, "", null);

        var (asked, docs, explicitDoc, docContext, anchor, searchTexts) =
            PrepareSearch(question, rawHistory, projectModules, current, meta.Vocabulary, meta.Documents, meta.ModuleTitleTerms, _o.OutOfScopeMessage);
        var limit = Math.Max(40, _o.TopK * 5);
        var geminiDims = gemini.EmbeddingDimensions;
        var mockDims = GeminiClientService.MockDimensions;
        var candidates = new Dictionary<int, ScoredCandidate>();

        void MergeSpace(Dictionary<int, ScoredCandidate> spaceHits)
        {
            foreach (var (id, hit) in spaceHits)
            {
                if (!candidates.TryGetValue(id, out var existing) || hit.Margin > existing.Margin)
                    candidates[id] = hit;
            }
        }

        if (!gemini.IsMock)
        {
            var qGemini = await gemini.EmbedQueriesAsync(searchTexts, geminiDims, embedToken);
            ct.ThrowIfCancellationRequested();

            if (qGemini.Count == searchTexts.Count && qGemini.All(v => v.Length == geminiDims))
            {
                var qMock = searchTexts.Select(GeminiClientService.MockEmbed).ToList();
                var geminiTask = QueryQdrantCandidatesAsync(qdrant, project.ProjectId, anchor.ActiveModuleId, qGemini, QdrantVectorService.GeminiVectorName, geminiDims, limit, hasGemini: null, _o.FollowUpPenalty, Scaled, ct);
                var mockOnlyTask = QueryQdrantCandidatesAsync(qdrant, project.ProjectId, anchor.ActiveModuleId, qMock, QdrantVectorService.MockVectorName, mockDims, limit, hasGemini: false, _o.FollowUpPenalty, Scaled, ct);
                await Task.WhenAll(geminiTask, mockOnlyTask);
                MergeSpace(geminiTask.Result);
                MergeSpace(mockOnlyTask.Result);

                if (candidates.Count == 0)
                    MergeSpace(await QueryQdrantCandidatesAsync(qdrant, project.ProjectId, anchor.ActiveModuleId, qMock, QdrantVectorService.MockVectorName, mockDims, limit, hasGemini: null, _o.FollowUpPenalty, Scaled, ct));
            }
            else
            {
                logger.LogWarning("Process guide: no {Dims}-d query embedding for {Project} (Gemini quota or outage); searching Qdrant mock space for this question", geminiDims, project.ProjectCode);
                var qMock = qGemini.Count == searchTexts.Count && qGemini.All(v => v.Length == mockDims)
                    ? qGemini
                    : searchTexts.Select(GeminiClientService.MockEmbed).ToList();
                MergeSpace(await QueryQdrantCandidatesAsync(qdrant, project.ProjectId, anchor.ActiveModuleId, qMock, QdrantVectorService.MockVectorName, mockDims, limit, hasGemini: null, _o.FollowUpPenalty, Scaled, ct));
            }
        }
        else
        {
            var qMock = searchTexts.Select(GeminiClientService.MockEmbed).ToList();
            MergeSpace(await QueryQdrantCandidatesAsync(qdrant, project.ProjectId, anchor.ActiveModuleId, qMock, QdrantVectorService.MockVectorName, mockDims, limit, hasGemini: null, _o.FollowUpPenalty, Scaled, ct));
        }

        if (candidates.Count == 0)
            throw new InvalidOperationException($"Qdrant returned 0 points for project {project.ProjectCode} while SQL has chunks.");

        var titleBonus = ProjectSearchMetaCache.TitleBonusFor(meta, asked, _o.TitleMatchWeight);
        var (gateChunk, withNext) = RankCandidates(candidates.Values, _o, current?.ModuleId, anchor, titleBonus, asked);
        var topK = Math.Max(1, _o.TopK);

        string Label(RankedCandidate r) =>
            $"{r.ModuleName}/{RagDocumentService.DocumentTitle(r.DocumentName)}/{r.SectionTitle} {r.Margin:F2}";
        logger.LogInformation("Process guide excerpts: {Excerpts} || next: {Next}",
            string.Join(" | ", withNext.Take(topK).Select(Label)), string.Join(" | ", withNext.Skip(topK).Select(Label)));

        var winners = withNext.Take(topK).ToList();
        if (gateChunk is null)
            return new(true, docs, asked, docContext, explicitDoc, anchor, [], null, 0, 0, "", null);

        if (gateChunk.Gated < 0)
        {
            // Out of scope: no need to hydrate ChunkText from SQL.
            return new(true, docs, asked, docContext, explicitDoc, anchor,
                [new ProjectChunk { ChunkId = gateChunk.ChunkId, ModuleId = gateChunk.ModuleId, ModuleName = gateChunk.ModuleName }],
                gateChunk.RawCosine, gateChunk.Dims, gateChunk.Gated, gateChunk.ModuleName, null);
        }

        var winnerIds = winners.Select(w => w.ChunkId).ToList();
        var byId = (await modules.GetChunksByIdsAsync(winnerIds)).ToDictionary(c => c.ChunkId);
        var hydrated = winnerIds.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
        if (hydrated.Count == 0)
            throw new InvalidOperationException($"Qdrant returned ChunkIds that no longer exist in SQL for project {project.ProjectCode}.");

        return new(true, docs, asked, docContext, explicitDoc, anchor, hydrated, gateChunk.RawCosine, gateChunk.Dims, gateChunk.Gated, gateChunk.ModuleName, null);
    }

    private async Task<RetrievalOutcome> RetrieveViaSqlAsync(
        Project project, IReadOnlyList<ProjectModule> projectModules, string question, IReadOnlyList<KnowledgeTurnDto> rawHistory,
        ProjectModule? current)
    {
        var chunks = await modules.GetProjectChunksAsync(project.ProjectId);
        if (chunks.Count == 0)
            return new(false, [], question, "", false, EmptyAnchor, [], null, 0, 0, "", null);

        var vocabulary = QuerySpelling.Vocabulary(chunks.SelectMany(c => new[] { c.ModuleName, c.SectionTitle, c.ChunkText }));
        var docs = chunks.Where(c => !string.IsNullOrWhiteSpace(c.DocumentName))
            .Select(c => new DocumentMatcher.Doc(c.ModuleId, c.ModuleName, c.DocumentName!)).Distinct().ToList();
        var moduleTerms = chunks.Select(c => c.ModuleName).Distinct().SelectMany(ProjectSearchMetaCache.TitleTerms).ToHashSet(StringComparer.Ordinal);
        var (asked, _, explicitDoc, docContext, anchor, searchTexts) =
            PrepareSearch(question, rawHistory, projectModules, current, vocabulary, docs, moduleTerms, _o.OutOfScopeMessage);

        // SQL fallback (Qdrant disabled or unreachable) searches with local lexical MockEmbed vectors computed from chunk text.
        var mock = GeminiClientService.MockDimensions;
        var q = searchTexts.Select(GeminiClientService.MockEmbed).ToList();
        var scored = chunks.Select(c =>
        {
            var vec = GeminiClientService.MockEmbed(RagDocumentService.Embeddable(c.SectionTitle, c.ChunkText));
            double raw0 = GeminiClientService.Cosine(q[0], vec);
            var margin0 = Scaled(raw0, mock);
            var raw = raw0;
            var margin = margin0;
            if (q.Count > 1)
            {
                double rawFollow = GeminiClientService.Cosine(q[1], vec);
                var followMargin = Scaled(rawFollow, mock) - _o.FollowUpPenalty;
                if (followMargin > margin) { raw = rawFollow; margin = followMargin; }
            }
            return new ScoredCandidate(c.ChunkId, c.ModuleId, c.ModuleName, c.DocumentName, c.SectionTitle, mock, raw, margin, raw0, margin0);
        }).ToList();

        var chunkById = chunks.ToDictionary(c => c.ChunkId);
        var titleBonus = TitleBonus(chunks, asked, _o.TitleMatchWeight);
        var (gateChunk, withNext) = RankCandidates(scored, _o, current?.ModuleId, anchor, titleBonus, asked);
        if (gateChunk is null)
            return new(true, docs, asked, docContext, explicitDoc, anchor, [], null, 0, 0, "", chunks);

        var topK = Math.Max(1, _o.TopK);
        string Label(RankedCandidate r) =>
            $"{r.ModuleName}/{RagDocumentService.DocumentTitle(r.DocumentName)}/{r.SectionTitle} {r.Margin:F2}";
        logger.LogInformation("Process guide excerpts: {Excerpts} || next: {Next}",
            string.Join(" | ", withNext.Take(topK).Select(Label)), string.Join(" | ", withNext.Skip(topK).Select(Label)));

        var winners = withNext.Take(topK).Select(r => chunkById[r.ChunkId]).ToList();
        return new(true, docs, asked, docContext, explicitDoc, anchor, winners, gateChunk.RawCosine, gateChunk.Dims, gateChunk.Gated, gateChunk.ModuleName, chunks);
    }

    private (string Asked, IReadOnlyList<DocumentMatcher.Doc> Docs, bool ExplicitDoc, string DocContext, ConversationAnchor Anchor, List<string> SearchTexts) PrepareSearch(
        string question, IReadOnlyList<KnowledgeTurnDto> rawHistory, IReadOnlyList<ProjectModule> projectModules, ProjectModule? current,
        IReadOnlyDictionary<string, int> vocabulary, IReadOnlyList<DocumentMatcher.Doc> docs, IReadOnlySet<string> moduleTerms, string outOfScopeMessage)
    {
        var asked = QuerySpelling.Correct(question, vocabulary);
        if (asked != question)
            logger.LogInformation("Process guide: using the spelling-corrected text '{Corrected}'", Trunc(asked, 120));

        var explicitDoc = DocumentMatcher.LooksLikeDocumentRequest(question);
        var anchor = ResolveConversationAnchor(asked, rawHistory, projectModules, docs, outOfScopeMessage);
        var docContext = anchor.ActiveModuleId is int aid && current is not null && current.ModuleId != aid
            ? (anchor.LastValidUser ?? "")
            : $"{anchor.LastValidUser}\n{current?.ModuleName}";
        var searchTexts = BuildSearchTexts(asked, anchor, vocabulary, moduleTerms);
        return (asked, docs, explicitDoc, docContext, anchor, searchTexts);
    }

    // ===================== Deterministic anchoring, query building & ranking =====================

    private static readonly ConversationAnchor EmptyAnchor =
        new(null, null, null, new HashSet<string>(StringComparer.OrdinalIgnoreCase), null, false);

    private static readonly HashSet<string> TopicSwitchGenericWords =
    [
        "master", "masters", "screen", "page", "list", "module", "form", "management", "report", "reports", "details", "detail",
        "setup", "settings", "entry", "view", "requisition", "requisitions", "approval", "approvals", "approve", "status", "statuses",
        "depot", "depots", "region", "regions", "edit", "save", "search", "sop", "sops", "brd", "brds", "prd", "prds",
        "pdf", "manual", "document", "documents", "guide", "process", "flow"
    ];

    private static readonly HashSet<string> TrivialFillerWords =
    [
        "ok", "okay", "k", "kk", "yes", "yep", "yeah", "yup", "no", "nope", "hi", "hii", "hello", "hey",
        "thanks", "thank", "thankyou", "thx", "ty", "cool", "great", "good", "nice", "sure", "fine",
        "alright", "gotcha", "understood", "noted", "done", "please", "pls", "hmm", "hm", "wow", "oh", "ah"
    ];

    [GeneratedRegex("[a-z0-9]+")]
    private static partial Regex AlphaNum();

    private static List<string> Words(string? s) =>
        AlphaNum().Matches((s ?? "").ToLowerInvariant()).Select(m => m.Value).Where(w => w.Length >= 3).ToList();

    private static bool SameWord(string a, string b)
    {
        if (a == b || a.TrimEnd('s') == b.TrimEnd('s')) return true;
        if (Math.Min(a.Length, b.Length) < 5 || Math.Abs(a.Length - b.Length) > 1) return false;
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
            for (var j = 1; j <= b.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length] <= 1;
    }

    public static bool IsTrivialFiller(string? text)
    {
        var words = Words(text);
        if (words.Count == 0) return true;
        if (words.Count == 1) return TrivialFillerWords.Contains(words[0]) || words[0].Length < 3;
        if (words.Count == 2) return $"{words[0]} {words[1]}" is "thank you" or "got it" or "sounds good" or "makes sense" or "all good" or "no problem";
        return false;
    }

    private static bool[] OutOfScopeTurnFlags(IReadOnlyList<KnowledgeTurnDto> turns, string? outOfScopeMessage)
    {
        var flags = new bool[turns.Count];
        for (var i = 0; i < turns.Count; i++)
        {
            if (turns[i].OutOfScope || (turns[i].Role == "assistant" && !string.IsNullOrWhiteSpace(outOfScopeMessage)
                && string.Equals(turns[i].Text.Trim(), outOfScopeMessage.Trim(), StringComparison.Ordinal)))
            {
                flags[i] = true;
                if (i > 0 && turns[i].Role == "assistant" && turns[i - 1].Role == "user")
                    flags[i - 1] = true;
            }
        }
        return flags;
    }

    private static List<KnowledgeTurnDto> FilterInScopeTurns(IReadOnlyList<KnowledgeTurnDto> turns, string? outOfScopeMessage)
    {
        var flags = OutOfScopeTurnFlags(turns, outOfScopeMessage);
        var kept = new List<KnowledgeTurnDto>(turns.Count);
        for (var i = 0; i < turns.Count; i++)
            if (!flags[i]) kept.Add(turns[i]);
        return kept;
    }

    /// Detects whether text explicitly names a project module (excluding generic words shared across modules).
    public static ProjectModule? DetectExplicitModule(
        string? text, IReadOnlyList<ProjectModule> projectModules, IReadOnlyList<DocumentMatcher.Doc> docs)
    {
        var qWords = Words(text);
        if (qWords.Count == 0 || projectModules.Count == 0) return null;

        var sharedModuleWords = projectModules.SelectMany(m => Words(m.ModuleName).Distinct())
            .GroupBy(w => w).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();

        bool HasDistinctiveModuleMatch(ProjectModule m)
        {
            var distinctive = Words(m.ModuleName).Where(w => !TopicSwitchGenericWords.Contains(w) && !sharedModuleWords.Contains(w)).ToList();
            return distinctive.Count > 0 && distinctive.Any(n => qWords.Any(w => SameWord(w, n)));
        }

        var named = ModuleNameMatcher.NamedIn(text, projectModules);
        if (named is not null && HasDistinctiveModuleMatch(named))
            return named;

        // Check distinctive document filename words when each matching word maps to one module.
        var docWordsByModule = docs.GroupBy(d => d.ModuleId)
            .ToDictionary(g => g.Key, g => g.SelectMany(d => Words(Path.GetFileNameWithoutExtension(d.FileName))).Distinct().ToList());
        var sharedDocWords = docWordsByModule.Values.SelectMany(ws => ws).GroupBy(w => w).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();

        var docScored = projectModules.Select(m =>
        {
            var ws = docWordsByModule.GetValueOrDefault(m.ModuleId) ?? [];
            var distinctive = ws.Where(w => !TopicSwitchGenericWords.Contains(w) && !sharedModuleWords.Contains(w) && !sharedDocWords.Contains(w)).ToList();
            var hits = distinctive.Count(n => qWords.Any(w => SameWord(w, n)));
            return (Module: m, Hits: hits);
        }).Where(x => x.Hits > 0).OrderByDescending(x => x.Hits).ToList();

        if (docScored.Count == 1 || (docScored.Count > 1 && docScored[0].Hits > docScored[1].Hits))
            return docScored[0].Module;
        return null;
    }

    public static ConversationAnchor ResolveConversationAnchor(
        string question,
        IReadOnlyList<KnowledgeTurnDto>? history,
        IReadOnlyList<ProjectModule> projectModules,
        IReadOnlyList<DocumentMatcher.Doc> docs,
        string? outOfScopeMessage = null)
    {
        var turns = (history ?? []).Where(h => !string.IsNullOrWhiteSpace(h.Text)).TakeLast(10).ToList();
        var oos = OutOfScopeTurnFlags(turns, outOfScopeMessage);

        string? lastValidUser = null;
        for (var i = turns.Count - 1; i >= 0; i--)
        {
            if (turns[i].Role == "user" && !oos[i] && !IsTrivialFiller(turns[i].Text))
            {
                lastValidUser = TextNormalizer.Normalize(turns[i].Text);
                break;
            }
        }

        var explicitMod = DetectExplicitModule(question, projectModules, docs);
        if (explicitMod is not null)
        {
            return new ConversationAnchor(
                ExplicitModuleId: explicitMod.ModuleId,
                AnchoredModuleId: null,
                ActiveModuleName: explicitMod.ModuleName,
                AnchoredDocuments: new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                LastValidUser: lastValidUser,
                IsExplicitSwitch: true);
        }

        // Priority 1: structured ModuleName / Documents metadata on recent in-scope assistant turns.
        for (var i = turns.Count - 1; i >= 0; i--)
        {
            if (oos[i] || turns[i].Role != "assistant") continue;
            ProjectModule? mod = null;
            if (!string.IsNullOrWhiteSpace(turns[i].ModuleName))
                mod = projectModules.FirstOrDefault(m => string.Equals(m.ModuleName, turns[i].ModuleName!.Trim(), StringComparison.OrdinalIgnoreCase));

            var turnDocs = (turns[i].Documents ?? []).Where(d => !string.IsNullOrWhiteSpace(d)).Select(d => d.Trim()).ToList();
            if (mod is null && turnDocs.Count > 0)
            {
                var docMods = docs.Where(d => turnDocs.Contains(d.FileName, StringComparer.OrdinalIgnoreCase)).Select(d => d.ModuleId).Distinct().ToList();
                if (docMods.Count == 1)
                    mod = projectModules.FirstOrDefault(m => m.ModuleId == docMods[0]);
            }

            if (mod is not null)
            {
                var anchoredDocs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (var j = i; j >= 0; j--)
                {
                    if (oos[j] || turns[j].Role != "assistant") continue;
                    if (!string.IsNullOrWhiteSpace(turns[j].ModuleName)
                        && !string.Equals(turns[j].ModuleName!.Trim(), mod.ModuleName, StringComparison.OrdinalIgnoreCase))
                        break;
                    foreach (var td in (turns[j].Documents ?? []).Where(d => !string.IsNullOrWhiteSpace(d)).Select(d => d.Trim()))
                    {
                        if (docs.Count == 0 || docs.Any(d => d.ModuleId == mod.ModuleId && string.Equals(d.FileName, td, StringComparison.OrdinalIgnoreCase)))
                            anchoredDocs.Add(td);
                    }
                }
                return new ConversationAnchor(null, mod.ModuleId, mod.ModuleName, anchoredDocs, lastValidUser, IsExplicitSwitch: false);
            }
        }

        // Priority 2: fallback text scan for older clients that do not send turn metadata.
        for (var i = turns.Count - 1; i >= 0; i--)
        {
            if (oos[i]) continue;
            var hit = DetectExplicitModule(turns[i].Text, projectModules, docs);
            if (hit is not null)
                return new ConversationAnchor(null, hit.ModuleId, hit.ModuleName, new HashSet<string>(StringComparer.OrdinalIgnoreCase), lastValidUser, IsExplicitSwitch: false);

            var docMatches = DocumentMatcher.Match(turns[i].Text, docs);
            var matchedModuleIds = docMatches.Select(d => d.ModuleId).Distinct().ToList();
            if (matchedModuleIds.Count == 1)
            {
                var docMod = projectModules.FirstOrDefault(m => m.ModuleId == matchedModuleIds[0]);
                if (docMod is not null)
                    return new ConversationAnchor(null, docMod.ModuleId, docMod.ModuleName,
                        docMatches.Select(d => d.FileName).ToHashSet(StringComparer.OrdinalIgnoreCase), lastValidUser, IsExplicitSwitch: false);
            }
        }

        return new ConversationAnchor(null, null, null, new HashSet<string>(StringComparer.OrdinalIgnoreCase), lastValidUser, IsExplicitSwitch: false);
    }

    public static List<string> BuildSearchTexts(
        string asked, ConversationAnchor anchor, IReadOnlyDictionary<string, int> vocabulary, IReadOnlySet<string> moduleTerms)
    {
        var searchTexts = new List<string> { asked };
        if (anchor.IsExplicitSwitch) return searchTexts;

        if (!string.IsNullOrWhiteSpace(anchor.ActiveModuleName))
        {
            var lastUser = anchor.LastValidUser;
            var repeatsModule = string.IsNullOrWhiteSpace(lastUser)
                || lastUser.Contains(anchor.ActiveModuleName, StringComparison.OrdinalIgnoreCase);
            var followUp = repeatsModule
                ? $"{anchor.ActiveModuleName}: {asked}"
                : $"{anchor.ActiveModuleName}: {lastUser}\n{asked}";
            searchTexts.Add(QuerySpelling.Correct(followUp, vocabulary));
            return searchTexts;
        }

        var namesModule = ProjectSearchMetaCache.TitleTerms(asked).Intersect(moduleTerms).Any();
        if (!string.IsNullOrWhiteSpace(anchor.LastValidUser) && !namesModule)
            searchTexts.Add(QuerySpelling.Correct($"{anchor.LastValidUser}\n{asked}", vocabulary));
        return searchTexts;
    }

    public static async Task<Dictionary<int, ScoredCandidate>> QueryQdrantCandidatesAsync(
        QdrantVectorService qdrant,
        int projectId,
        int? activeModuleId,
        IReadOnlyList<float[]> vectors,
        string vectorName,
        int dims,
        int limit,
        bool? hasGemini,
        double followUpPenalty,
        Func<double, int, double> scaled,
        CancellationToken ct)
    {
        var tasks0 = new List<Task<List<QdrantScoredPoint>>>(2)
        {
            qdrant.QueryAsync(vectors[0], vectorName, projectId, moduleId: null, limit, hasGemini, ct)
        };
        var tasks1 = new List<Task<List<QdrantScoredPoint>>>(2);
        if (vectors.Count > 1)
            tasks1.Add(qdrant.QueryAsync(vectors[1], vectorName, projectId, moduleId: null, limit, hasGemini, ct));

        if (activeModuleId is int mid)
        {
            tasks0.Add(qdrant.QueryAsync(vectors[0], vectorName, projectId, moduleId: mid, limit, hasGemini, ct));
            if (vectors.Count > 1)
                tasks1.Add(qdrant.QueryAsync(vectors[1], vectorName, projectId, moduleId: mid, limit, hasGemini, ct));
        }

        await Task.WhenAll(tasks0.Concat(tasks1));

        var merged = new Dictionary<int, ScoredCandidate>();
        foreach (var t in tasks0)
        {
            foreach (var h in t.Result)
            {
                var margin = scaled(h.Score, dims);
                if (!merged.TryGetValue(h.ChunkId, out var cur) || margin > cur.StandaloneMargin)
                    merged[h.ChunkId] = new ScoredCandidate(h.ChunkId, h.ModuleId, h.ModuleName, h.DocumentName, h.SectionTitle, dims, h.Score, margin, h.Score, margin);
            }
        }
        foreach (var t in tasks1)
        {
            foreach (var h in t.Result)
            {
                var fm = scaled(h.Score, dims) - followUpPenalty;
                if (!merged.TryGetValue(h.ChunkId, out var cur))
                {
                    var sMargin = scaled(0, dims);
                    merged[h.ChunkId] = new ScoredCandidate(h.ChunkId, h.ModuleId, h.ModuleName, h.DocumentName, h.SectionTitle, dims, h.Score, fm, 0, sMargin);
                }
                else if (fm > cur.Margin)
                {
                    merged[h.ChunkId] = cur with { RawCosine = h.Score, Margin = fm };
                }
            }
        }
        return merged;
    }

    public static (RankedCandidate? GateChunk, List<RankedCandidate> TopWithNext) RankCandidates(
        IEnumerable<ScoredCandidate> candidates,
        KnowledgeOptions opts,
        int? currentModuleId,
        ConversationAnchor anchor,
        Func<string?, string?, double> titleBonus,
        string? question = null)
    {
        var activeId = anchor.ActiveModuleId;
        var substantiveTerms = string.IsNullOrWhiteSpace(question) ? 0 : ProjectSearchMetaCache.TitleTerms(question).Count;
        var scored = new List<RankedCandidate>();
        foreach (var c in candidates)
        {
            double boost;
            double gateBoost;
            // Do not allow an injected follow-up topic prefix to rescue a multi-word off-topic question whose standalone similarity is below the near-gate band.
            var usedFollowUpOnly = c.Margin > c.StandaloneMargin + 1e-9;
            var gateMargin = usedFollowUpOnly && substantiveTerms >= 3 && c.StandaloneMargin <= -0.05
                ? c.StandaloneMargin
                : c.Margin;

            if (activeId is int aid)
            {
                if (c.ModuleId == aid)
                {
                    boost = opts.ConversationTopicBoost
                        + (!string.IsNullOrWhiteSpace(c.DocumentName) && anchor.AnchoredDocuments.Contains(c.DocumentName) ? opts.AnchoredDocumentBoost : 0);
                    gateBoost = gateMargin > -0.05 ? Math.Min(opts.CurrentModuleBoost, boost) : 0;
                }
                else
                {
                    boost = 0;
                    gateBoost = 0;
                }
            }
            else
            {
                boost = currentModuleId is int cid && c.ModuleId == cid ? opts.CurrentModuleBoost : 0;
                gateBoost = boost;
            }
            scored.Add(new RankedCandidate(
                c.ChunkId, c.ModuleId, c.ModuleName, c.DocumentName, c.SectionTitle, c.Dims, c.RawCosine,
                Gated: gateMargin + gateBoost,
                Margin: c.Margin + boost + titleBonus(c.DocumentName, c.SectionTitle)));
        }
        if (scored.Count == 0) return (null, []);

        // Out-of-knowledge gate uses vector margin + capped module boost only (never TitleBonus).
        var gateChunk = scored.MaxBy(x => x.Gated);
        var topK = Math.Max(1, opts.TopK);
        var withNext = scored
            .OrderByDescending(x => x.Margin)
            .ThenByDescending(x => activeId is int aid && x.ModuleId == aid ? 1 : 0)
            .Take(topK + 4)
            .ToList();
        return (gateChunk, withNext);
    }

    private double Gate(int dims) => dims == GeminiClientService.MockDimensions ? _o.MinScoreMock : _o.MinScore;
    private static string Space(int dims) => dims == GeminiClientService.MockDimensions ? "mock" : "gemini";
    private double Scaled(double cosine, int dims)
    {
        var gate = Gate(dims);
        return (cosine - gate) / Math.Max(0.05, 1 - gate);
    }

    private async Task<KnowledgeAnswerDto> Finish(Project project, KnowledgeAskDto dto, string? routePath, ProjectModule? current, string question,
        string reason, string answer, List<string> steps, List<KnowledgeSourceDto> sources, double? topScore, string mode, string? intent = null,
        List<KnowledgeAttachmentDto>? attachments = null, List<KnowledgeCandidateDto>? candidates = null, List<KnowledgeImageDto>? images = null)
    {
        // "answered" = a reply the user can act on: an answer, a document, the can't-do-that reply or a which-one question.
        var answered = reason is "answered" or "document" or "actionUnsupported" or "clarify";
        var logged = answered ? JoinAnswer(answer, steps) + string.Concat((attachments ?? []).Select(x => $"\n[attachment: {x.DocumentName}]")) : null;
        var id = await log.LogAsync(project.ProjectId, current?.ModuleName ?? dto.ModuleName, routePath, question, answered, reason == "outOfScope", reason,
            logged, sources.Count > 0 ? JsonSerializer.Serialize(sources, JsonDefaults.Web) : null, topScore, mode, dto.ReporterEmail, intent);
        return new KnowledgeAnswerDto(id, answered, reason == "outOfScope", reason, answer, steps, sources, mode, intent, attachments ?? [], candidates ?? [], images ?? []);
    }

    private const string ActionStatusMessage =
        "No. I can't perform actions in the HRMS, so I haven't created or changed anything there. I can walk you through doing it yourself from the official process documents — would you like the steps?";

    private const string ActionUnsupportedMessage =
        "I can't perform actions in the HRMS myself. I can explain how to do it from the official process documents — would you like the steps?";

    /// Hands out the original uploaded file (AC-4): one match → signed download link; several → ask which; none → say so.
    /// A failure to read the file store is "unavailable", never "not found" (AC-7).
    private async Task<KnowledgeAnswerDto> DocumentReply(Project project, KnowledgeAskDto dto, string? routePath, ProjectModule? current, string question,
        List<DocumentMatcher.Doc> matches, double? topScore, string mode)
    {
        const string intent = KnowledgeIntents.DocumentRequest;
        if (matches.Count == 0)
            return await Finish(project, dto, routePath, current, question, "documentNotFound",
                "I couldn't find that document among the uploaded documents. I can guide you through the process using the official documentation instead.",
                [], [], topScore, mode, intent);
        if (matches.Count > 1)
            return await Finish(project, dto, routePath, current, question, "clarify", "I found more than one document that fits. Which one do you need?",
                [], [], topScore, mode, intent, candidates: matches.Select(m => new KnowledgeCandidateDto(m.FileName, m.ModuleName)).ToList());

        var d = matches[0];
        Dictionary<(int, string), long> stored;
        try { stored = await files.ListAsync(project.ProjectId); }
        catch (Exception ex)
        {
            logger.LogWarning("Document store unavailable for {Project}: {Msg}", project.ProjectCode, ex.Message);
            return await Finish(project, dto, routePath, current, question, "documentUnavailable",
                "I couldn't fetch that document right now. Please try again in a moment.", [], [], topScore, mode, intent);
        }
        var title = Path.GetFileNameWithoutExtension(d.FileName);
        if (!stored.TryGetValue((d.ModuleId, d.FileName.ToLowerInvariant()), out var size))
            return await Finish(project, dto, routePath, current, question, "documentNotFound",
                $"The {title} document is used for answers, but its original file was uploaded before TARS started keeping files, so I can't send it. " +
                "Ask your HRMS support team to upload it again in TARS. Meanwhile I can guide you through the process.", [], [], topScore, mode, intent);

        var expires = DateTimeOffset.UtcNow + DocumentLinkService.Lifetime;
        var attachment = new KnowledgeAttachmentDto(d.FileName, d.ModuleName, DocumentFileRepository.ContentTypeFor(d.FileName), size,
            links.CreateUrl(project.ProjectId, d.ModuleId, d.FileName, expires), expires.UtcDateTime);
        return await Finish(project, dto, routePath, current, question, "document", $"Here is the official {title}. You can open or download the attached file.",
            [], [], topScore, mode, intent, [attachment]);
    }

    /// "(Cluster Master · Cluster Master - SOP.pdf · 04 Procedure 2 — Create a cluster › B. Cluster details · p. 6)" + text: the model sees which document a passage is from.
    private static string Excerpt(ProjectChunk c)
    {
        var where = string.Join(" · ", new[] { c.ModuleName, RagDocumentService.DocumentTitle(c.DocumentName), c.SectionTitle, Pages(c.StartPage, c.EndPage) }
            .Where(s => !string.IsNullOrWhiteSpace(s)));
        return $"({where})\n{c.ChunkText}";
    }

    /// Top-level part of a section title: "04 Procedure 2 — Create a cluster › C. Store mapping" → "04 Procedure 2 — Create a cluster".
    private static string Family(ProjectChunk c) => QdrantVectorService.SectionFamilyOf(c.SectionTitle);

    /// A procedure spans sub-sections ("… › A. Open the form", "B.", "C.", "D. Save"); embedding scores can leave one out
    /// ("C. Store mapping" ranked 10th of 8). When at least two excerpts belong to the best excerpt's section family and that
    /// family is small (≤ 10 chunks of one document), its missing chunks are added, at most 6 (spec knowledge-accuracy.md AC-16).
    private async Task<List<ProjectChunk>> WithSectionFamilyAsync(List<ProjectChunk> excerpts, int? activeModuleId, List<ProjectChunk>? allSqlChunks)
    {
        if (excerpts.Count == 0) return excerpts;
        var lead = excerpts[0];
        if (activeModuleId is int aid && lead.ModuleId != aid) return excerpts;
        var family = Family(lead);
        if (family.Length == 0) return excerpts;
        bool InFamily(ProjectChunk c) => c.ModuleId == lead.ModuleId && c.DocumentName == lead.DocumentName && Family(c) == family;
        if (excerpts.Count(InFamily) < 2) return excerpts;

        var members = allSqlChunks is not null
            ? allSqlChunks
            : await modules.GetSectionFamilyChunksAsync(lead.ModuleId, lead.DocumentName, family);
        return StitchSectionFamily(excerpts, activeModuleId, members);
    }

    public static List<ProjectChunk> StitchSectionFamily(List<ProjectChunk> excerpts, int? activeModuleId, IReadOnlyList<ProjectChunk> candidates)
    {
        if (excerpts.Count == 0) return excerpts;
        var lead = excerpts[0];
        if (activeModuleId is int aid && lead.ModuleId != aid) return excerpts;
        var family = Family(lead);
        if (family.Length == 0) return excerpts;
        bool InFamily(ProjectChunk c) => c.ModuleId == lead.ModuleId && c.DocumentName == lead.DocumentName && Family(c) == family;
        if (excerpts.Count(InFamily) < 2) return excerpts;

        var members = candidates.Where(InFamily).ToList();
        if (members.Count > 12) return excerpts;
        var existingIds = excerpts.Select(e => e.ChunkId).ToHashSet();
        return excerpts.Concat(members.Where(m => !existingIds.Contains(m.ChunkId)).Take(8)).ToList();
    }

    private async Task<List<DocImageMeta>> CollectCandidateImagesAsync(List<ProjectChunk> excerptChunks, int? activeModuleId, CancellationToken ct)
    {
        if (excerptChunks.Count == 0) return [];
        var eligible = activeModuleId is int aid ? excerptChunks.Where(c => c.ModuleId == aid).ToList() : excerptChunks;
        if (eligible.Count == 0) eligible = excerptChunks;
        var lead = eligible[0];

        try
        {
            var directIds = eligible.SelectMany(c => DocumentImageRepository.ParseIds(c.ImageIdsJson)).Distinct().ToList();
            var byId = new Dictionary<int, DocImageMeta>();
            if (directIds.Count > 0)
            {
                foreach (var m in await docImages.GetMetadataByIdsAsync(directIds))
                    byId[m.ImageId] = m;
            }
            if (!string.IsNullOrWhiteSpace(lead.DocumentName))
            {
                foreach (var m in await docImages.GetMetadataBySectionFamilyAsync(lead.ModuleId, lead.DocumentName!, Family(lead)))
                    byId.TryAdd(m.ImageId, m);
            }
            ct.ThrowIfCancellationRequested();

            var directSet = directIds.ToHashSet();
            var allowedModules = activeModuleId is int mid ? new HashSet<int> { mid } : eligible.Select(c => c.ModuleId).ToHashSet();
            return byId.Values
                .Where(m => allowedModules.Contains(m.ModuleId))
                .OrderBy(m => directSet.Contains(m.ImageId) ? 0 : 1)
                .ThenBy(m => string.Equals(m.DocumentName, lead.DocumentName, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(m => m.DocumentName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(m => m.PageNumber)
                .ThenBy(m => m.FigureOrder)
                .Take(12)
                .ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning("Could not load candidate document images ({Msg}); continuing with text only.", ex.Message);
            return [];
        }
    }

    private async Task<List<KnowledgeImageDto>> CollectFallbackPassageImagesAsync(Project project, ProjectChunk best, CancellationToken ct)
    {
        try
        {
            var directIds = DocumentImageRepository.ParseIds(best.ImageIdsJson);
            var byId = new Dictionary<int, DocImageMeta>();
            if (directIds.Count > 0)
                foreach (var m in await docImages.GetMetadataByIdsAsync(directIds))
                    byId[m.ImageId] = m;
            if (!string.IsNullOrWhiteSpace(best.DocumentName))
                foreach (var m in await docImages.GetMetadataBySectionFamilyAsync(best.ModuleId, best.DocumentName!, Family(best)))
                    byId.TryAdd(m.ImageId, m);
            ct.ThrowIfCancellationRequested();
            var exp = DateTimeOffset.UtcNow + DocumentLinkService.ImageLifetime;
            return byId.Values
                .OrderBy(m => m.PageNumber).ThenBy(m => m.FigureOrder)
                .Take(3)
                .Select(m => new KnowledgeImageDto(
                    m.ImageId,
                    links.CreateImageUrl(project.ProjectId, m.ModuleId, m.ImageId, exp),
                    m.Caption ?? $"{m.DocumentName} (p. {m.PageNumber})",
                    m.DocumentName,
                    m.PageNumber,
                    StepIndex: null))
                .ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning("Could not load fallback passage images ({Msg}).", ex.Message);
            return [];
        }
    }

    private static string FormatPromptImage(DocImageMeta m)
    {
        var sec = string.IsNullOrWhiteSpace(m.SectionTitle) ? "Overview" : m.SectionTitle;
        var cap = string.IsNullOrWhiteSpace(m.Caption) ? $"Figure {m.FigureOrder}" : m.Caption;
        return $"[{m.DocumentName} · p. {m.PageNumber} · {sec}] {cap}";
    }

    [GeneratedRegex(@"\b(diagram|flowchart|flow\s*chart|workflow|flow|chart|overview|architecture|process\s*map)\b", RegexOptions.IgnoreCase)]
    private static partial Regex DiagramKeyword();

    private static bool IsDiagramLike(DocImageMeta m) =>
        (!string.IsNullOrWhiteSpace(m.Caption) && DiagramKeyword().IsMatch(m.Caption)) ||
        (!string.IsNullOrWhiteSpace(m.SectionTitle) && DiagramKeyword().IsMatch(m.SectionTitle));

    public static List<KnowledgeImageDto> BuildAnswerImages(
        GeminiClientService.GuideAnswer answer,
        string resolvedIntent,
        IReadOnlyList<DocImageMeta> candidates,
        IReadOnlyList<ProjectChunk> usedChunks,
        int? activeModuleId,
        Func<DocImageMeta, string> urlFor)
    {
        if (candidates.Count == 0) return [];
        var allowedModules = activeModuleId is int aid
            ? new HashSet<int> { aid }
            : usedChunks.Select(c => c.ModuleId).Distinct().ToHashSet();

        var result = new List<KnowledgeImageDto>();
        var seen = new HashSet<int>();
        foreach (var imgRef in answer.Images ?? [])
        {
            if (imgRef.Image < 1 || imgRef.Image > candidates.Count) continue;
            var meta = candidates[imgRef.Image - 1];
            if (allowedModules.Count > 0 && !allowedModules.Contains(meta.ModuleId)) continue;
            if (!seen.Add(meta.ImageId)) continue;
            var step = imgRef.Step is >= 1 && imgRef.Step <= answer.Steps.Count ? imgRef.Step : null;
            var caption = !string.IsNullOrWhiteSpace(imgRef.Caption)
                ? imgRef.Caption.Trim()
                : meta.Caption ?? $"{meta.DocumentName} (p. {meta.PageNumber})";
            result.Add(new KnowledgeImageDto(meta.ImageId, urlFor(meta), caption, meta.DocumentName, meta.PageNumber, step));
            if (result.Count >= 6) return result;
        }

        // Deterministic safety fallback: attach directly linked diagram/figure images when Gemini leaves "images" empty on a how-to flow.
        if (resolvedIntent == KnowledgeIntents.HowTo && answer.InScope && answer.Steps.Count > 0 && result.Count == 0)
        {
            var winningDirectIds = usedChunks.SelectMany(c => DocumentImageRepository.ParseIds(c.ImageIdsJson)).ToHashSet();
            var fallbackMetas = candidates
                .Where(m => winningDirectIds.Contains(m.ImageId) && (allowedModules.Count == 0 || allowedModules.Contains(m.ModuleId)))
                .OrderBy(m => IsDiagramLike(m) ? 0 : 1)
                .ThenBy(m => m.PageNumber)
                .ThenBy(m => m.FigureOrder)
                .Take(3)
                .ToList();

            var nonDiag = fallbackMetas.Where(m => !IsDiagramLike(m)).OrderBy(m => m.PageNumber).ThenBy(m => m.FigureOrder).ToList();
            var nonDiagSteps = new Dictionary<int, int>();
            for (var idx = 0; idx < nonDiag.Count; idx++)
                nonDiagSteps[nonDiag[idx].ImageId] = Math.Clamp((int)Math.Floor((idx + 0.5) * answer.Steps.Count / Math.Max(1, nonDiag.Count)) + 1, 1, answer.Steps.Count);

            foreach (var meta in fallbackMetas)
            {
                int? step = IsDiagramLike(meta) ? null : nonDiagSteps.GetValueOrDefault(meta.ImageId);
                var caption = meta.Caption ?? $"{meta.DocumentName} (p. {meta.PageNumber})";
                result.Add(new KnowledgeImageDto(meta.ImageId, urlFor(meta), caption, meta.DocumentName, meta.PageNumber, step));
            }
        }
        return result;
    }

    private async Task<string> GetSectionPassageAsync(ProjectChunk best, List<ProjectChunk>? allSqlChunks)
    {
        var source = allSqlChunks ?? await modules.GetSectionFamilyChunksAsync(best.ModuleId, best.DocumentName, Family(best));
        return SectionPassage(source, best);
    }

    private static KnowledgeSourceDto Source(ProjectChunk c) =>
        new(c.ModuleName, c.SectionTitle, c.StartPage, c.EndPage, RagDocumentService.DocumentTitle(c.DocumentName));

    private static string? Pages(int? start, int? end) => start is null ? null : end is null || end == start ? $"p. {start}" : $"p. {start}–{end}";

    private static string JoinAnswer(string answer, List<string> steps) =>
        steps.Count == 0 ? answer : answer + "\n" + string.Join("\n", steps.Select((s, i) => $"{i + 1}. {s}"));

    private static string Trunc(string s, int n) => s.Length <= n ? s : s[..n] + "…";

    /// Bonus per chunk = weight × (IDF of the question's words found in the chunk's section title) / (IDF of all its words).
    /// Used by the SQL fallback path; the Qdrant path uses ProjectSearchMetaCache.TitleBonusFor with identical math.
    private static Func<string?, string?, double> TitleBonus(List<ProjectChunk> chunks, string question, double weight)
    {
        var words = ProjectSearchMetaCache.TitleTerms(question);
        if (words.Count == 0 || weight <= 0) return (_, _) => 0;
        var titles = chunks.Select(c => (c.DocumentName, c.SectionTitle)).Distinct()
            .ToDictionary(t => t, t => ProjectSearchMetaCache.TitleTerms(t.SectionTitle).ToHashSet(StringComparer.Ordinal));
        var idf = words.ToDictionary(w => w, w => Math.Log((titles.Count + 1.0) / (titles.Values.Count(s => s.Contains(w)) + 0.5)));
        var total = idf.Values.Sum();
        if (total <= 0) return (_, _) => 0;
        var bonus = titles.ToDictionary(kv => kv.Key, kv => weight * words.Where(kv.Value.Contains).Sum(w => idf[w]) / total);
        return (docName, sectionTitle) => bonus.TryGetValue((docName, sectionTitle), out var b) ? b : 0;
    }

    private const int MaxPassageChars = 4000;

    /// The whole section the best chunk belongs to, rebuilt from its consecutive chunks (chunks arrive in document order
    /// and overlap by ~120 chars, which is removed). Very long sections stop at a line or sentence end, never mid-word,
    /// and say where the rest is.
    private static string SectionPassage(List<ProjectChunk> chunks, ProjectChunk best)
    {
        var i = chunks.FindIndex(c => c.ChunkId == best.ChunkId);
        if (i < 0) i = chunks.IndexOf(best);
        if (i < 0) return best.ChunkText;
        bool Same(ProjectChunk c) => c.ModuleId == best.ModuleId && string.Equals(c.DocumentName, best.DocumentName, StringComparison.Ordinal)
                                     && string.Equals(c.SectionTitle, best.SectionTitle, StringComparison.Ordinal);
        var start = i;
        while (start > 0 && Same(chunks[start - 1])) start--;
        var end = i;
        while (end + 1 < chunks.Count && Same(chunks[end + 1])) end++;

        var text = chunks[start].ChunkText.TrimEnd();
        for (var k = start + 1; k <= end; k++) text = MergeOverlap(text, chunks[k].ChunkText.Trim());
        if (text.Length <= MaxPassageChars) return text;

        var cut = text.LastIndexOf('\n', MaxPassageChars);
        if (cut < MaxPassageChars / 2) cut = text.LastIndexOf(". ", MaxPassageChars, StringComparison.Ordinal) + 1;
        if (cut < MaxPassageChars / 2) cut = text.LastIndexOf(' ', MaxPassageChars);
        var where = string.Join(", ", new[] { best.SectionTitle, Pages(chunks[start].StartPage, chunks[end].EndPage) }.Where(s => !string.IsNullOrWhiteSpace(s)));
        return text[..cut].TrimEnd() + $"\n\n(The rest of this section continues in the documentation{(where.Length > 0 ? $": {where}" : "")}.)";
    }

    /// Appends next to text, dropping the longest prefix of next that repeats the end of text.
    private static string MergeOverlap(string text, string next)
    {
        for (var k = Math.Min(400, Math.Min(text.Length, next.Length)); k >= 20; k--)
            if (text.EndsWith(next[..k], StringComparison.Ordinal))
                return text + next[k..];
        return text + "\n" + next;
    }
}
