using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tars.Application.Common;
using Tars.Application.DTOs.Chat;
using Tars.Application.DTOs.Documents;
using Tars.Application.DTOs.Settings;
using Tars.Application.DTOs.Vector;
using Tars.Application.Interfaces.Repositories;
using Tars.Application.Interfaces.Services;
using Tars.Application.Options;
using Tars.Domain.Catalog;
using Tars.Domain.Common;
using Tars.Domain.Entities;

namespace Tars.Application.Services;

/// <summary>Zero-hallucination RAG + Visual Evidence engine for multi-project Chatbot APIs and Playground.</summary>
public sealed partial class ChatRagService(
    IModuleRepository modules,
    IChatHistoryRepository historyRepo,
    IDocumentFileRepository files,
    IDocumentImageRepository docImages,
    IDocumentLinkService links,
    IGeminiClientService gemini,
    IAiSettingsService aiSettings,
    IVectorStoreService vectorStore,
    IProjectSearchMetaCache searchMeta,
    IUsageRepository usageRepo,
    IOptions<KnowledgeOptions> options,
    ILogger<ChatRagService> logger) : IChatRagService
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
        Dictionary<int, double> ChunkScores,
        double? GateRaw,
        int GateDims,
        double GateMargin,
        string GateModuleName,
        List<ProjectChunk>? AllSqlChunks);

    public async Task<ChatResponseDto> AskAsync(
        Project project,
        ChatRequestDto dto,
        string source = "Playground",
        CancellationToken ct = default,
        Func<ChatStreamEvent, Task>? emit = null)
    {
        var sw = Stopwatch.StartNew();
        var streaming = emit is not null;
        emit ??= _ => Task.CompletedTask;
        await emit(ChatStreamEvent.Status("searching"));

        var rt = await aiSettings.GetRuntimeAsync(ct);
        var effectiveMode = AnalysisModes.Normalize(dto.AnalysisMode ?? project.DefaultAnalysisMode ?? rt.DefaultAnalysisMode);
        var modeProfile = AnalysisModes.GetProfile(effectiveMode);
        var requestedModel = !string.IsNullOrWhiteSpace(dto.ModelOverride) ? dto.ModelOverride.Trim()
            : !string.IsNullOrWhiteSpace(dto.AnalysisMode) ? modeProfile.DefaultModel
            : !string.IsNullOrWhiteSpace(project.DefaultModel) ? project.DefaultModel.Trim()
            : rt.DefaultModel;
        var question = TextNormalizer.Normalize(dto.Question);
        // Auto picks the effort (retrieval depth) here and the model after retrieval; the request's analysisMode is ignored.
        var autoModel = AutoModelRouter.IsAuto(requestedModel);
        var autoTier = AutoModelRouter.Classify(question, StepSeekingHint().IsMatch(question));
        if (autoModel)
        {
            effectiveMode = AutoModelRouter.EffortFor(autoTier);
            modeProfile = AnalysisModes.GetProfile(effectiveMode);
            requestedModel = modeProfile.DefaultModel; // label for replies that skip the LLM
        }
        var includeImages = dto.IncludeImages ?? project.IncludeVisualExamples;
        var strictGate = Math.Clamp(project.StrictnessThreshold + modeProfile.StrictnessAdjustment, 0.35, 0.88);
        var strictMockGate = Math.Clamp(_o.MinScoreMock + 0.08 + (strictGate - 0.55) * 0.40, 0.16, 0.45);
        var effectiveOpts = new KnowledgeOptions
        {
            TopK = modeProfile.TopK,
            FollowUpPenalty = _o.FollowUpPenalty,
            TitleMatchWeight = _o.TitleMatchWeight,
            MinScore = strictGate,
            MinScoreMock = strictMockGate,
            CurrentModuleBoost = _o.CurrentModuleBoost,
            ConversationTopicBoost = _o.ConversationTopicBoost,
            AnchoredDocumentBoost = _o.AnchoredDocumentBoost,
            AnswerTimeoutSeconds = _o.AnswerTimeoutSeconds
        };

        var projectModulesTask = modules.GetByProjectAsync(project.ProjectId);
        var storedTurnsTask = dto.SessionId is Guid sid && sid != Guid.Empty && (dto.History is null || dto.History.Count == 0)
            ? LoadHistoryFromSessionAsync(sid, project.ProjectId)
            : Task.FromResult(new List<KnowledgeTurnDto>());

        await Task.WhenAll(projectModulesTask, storedTurnsTask);
        var projectModules = projectModulesTask.Result;
        var current = dto.ModuleId is int scopedId
            ? projectModules.FirstOrDefault(m => m.ModuleId == scopedId)
            : null;
        if (dto.ModuleId is not null && current is null)
            throw new KeyNotFoundException($"Module {dto.ModuleId} was not found in project '{project.ProjectCode}'.");

        var rawSourceHistory = dto.History is { Count: > 0 } ? dto.History : storedTurnsTask.Result;
        var rawHistory = rawSourceHistory.Where(h => !string.IsNullOrWhiteSpace(h.Text)).TakeLast(10)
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

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(Math.Max(10, _o.AnswerTimeoutSeconds)));
        using var embedBudget = CancellationTokenSource.CreateLinkedTokenSource(budget.Token);
        embedBudget.CancelAfter(TimeSpan.FromSeconds(Math.Min(15, Math.Max(8, _o.AnswerTimeoutSeconds))));

        var isMock = await gemini.IsMockAsync(ct);
        var scopedDocument = string.IsNullOrWhiteSpace(dto.DocumentName) ? null : dto.DocumentName.Trim();
        RetrievalOutcome retrieval;
        if (await vectorStore.IsConfiguredAsync(ct))
        {
            try
            {
                retrieval = await RetrieveViaVectorStoreAsync(project, projectModules, question, rawHistory, current, scopedDocument, effectiveOpts, isMock, dto.SessionId, embedBudget.Token, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                logger.LogWarning("pgvector retrieval for {Project} failed ({Msg}); falling back to SQL lexical search", project.ProjectCode, ex.Message);
                retrieval = await RetrieveViaSqlAsync(project, projectModules, question, rawHistory, current, scopedDocument, effectiveOpts);
            }
        }
        else
        {
            retrieval = await RetrieveViaSqlAsync(project, projectModules, question, rawHistory, current, scopedDocument, effectiveOpts);
        }

        if (!retrieval.HasDocuments)
        {
            return await PersistAndFinishAsync(
                project, dto, source, requestedModel, effectiveMode, question,
                inScope: false, reason: "NoMatchingEvidence", answer: _o.NoDocumentsMessage,
                steps: [], images: [], sources: [], documents: [], topScore: null,
                usage: new(0, 0, 0), sw: sw, intent: null);
        }

        var asked = retrieval.Asked;
        var docs = retrieval.Docs;
        var explicitDoc = retrieval.ExplicitDoc;
        var docContext = retrieval.DocContext;
        var anchor = retrieval.Anchor;
        var ranked = retrieval.Ranked;
        var scores = retrieval.ChunkScores;

        Task<ChatResponseDto> DeliverMatch(double? score, string modelUsed) =>
            DocumentReplyAsync(
                project, dto, source, modelUsed, effectiveMode, question,
                DocumentMatcher.Match(asked, docs, docContext, anchor.ActiveModuleId ?? current?.ModuleId, anchor.AnchoredDocuments),
                score, sw);

        if (ranked.Count == 0)
        {
            return explicitDoc
                ? await DeliverMatch(null, isMock ? "mock" : requestedModel)
                : await PersistAndFinishAsync(
                    project, dto, source, isMock ? "mock" : requestedModel, effectiveMode, question,
                    inScope: false, reason: "OutOfScope", answer: _o.OutOfScopeMessage,
                    steps: [], images: [], sources: [], documents: [], topScore: null,
                    usage: new(0, 0, 0), sw: sw, intent: null);
        }

        var top = retrieval.GateRaw!.Value;
        logger.LogInformation("Chat RAG '{Question}' for {Project}: score {Score:F3} (gate {Gate:F2}, margin {Margin:F3}, module {Module}, mode {Mode})",
            Trunc(question, 80), project.ProjectCode, top, Gate(retrieval.GateDims, effectiveOpts), retrieval.GateMargin, retrieval.GateModuleName, effectiveMode);

        var mockHashCollision = !explicitDoc
            && retrieval.GateDims == VectorMath.MockDimensions
            && top < 0.35
            && !HasMockLexicalEvidence(asked, anchor, ranked);
        if (retrieval.GateMargin < 0 || mockHashCollision)
        {
            return explicitDoc
                ? await DeliverMatch(top, isMock ? "mock" : requestedModel)
                : await PersistAndFinishAsync(
                    project, dto, source, isMock ? "mock" : requestedModel, effectiveMode, question,
                    inScope: false, reason: "OutOfScope", answer: _o.OutOfScopeMessage,
                    steps: [], images: [], sources: [], documents: [], topScore: Math.Round(top, 4),
                    usage: new(0, 0, 0), sw: sw, intent: null);
        }

        if (isMock)
        {
            if (explicitDoc) return await DeliverMatch(top, "mock");
            var best = ranked[0];
            var passage = await GetSectionPassageAsync(best, retrieval.AllSqlChunks);
            var mockSteps = ExtractPassageSteps(passage);
            var mockImgs = includeImages ? await CollectFallbackPassageImagesAsync(project, best, modeProfile.MaxVisuals, ct) : [];
            var mockSources = new List<ChatSourceDto> { Source(best, scores) };
            var docTitle = RagDocumentService.DocumentTitle(best.DocumentName);
            var sourcePrefix = string.IsNullOrWhiteSpace(best.ModuleName)
                || string.Equals(best.ModuleName, "Project Knowledge", StringComparison.OrdinalIgnoreCase)
                || string.Equals(best.ModuleName, project.ProjectName, StringComparison.OrdinalIgnoreCase)
                ? docTitle
                : $"{best.ModuleName} ({docTitle})";
            var mockAnswer = $"From {sourcePrefix}:\n{passage}";
            if (streaming)
            {
                await emit(ChatStreamEvent.Status("synthesizing"));
                await emit(ChatStreamEvent.Delta(mockAnswer));
                for (var si = 0; si < mockSteps.Count; si++) await emit(ChatStreamEvent.Step(si, mockSteps[si]));
                if (mockImgs.Count > 0) await emit(ChatStreamEvent.Images(mockImgs));
                await emit(ChatStreamEvent.Sources(mockSources));
            }
            return await PersistAndFinishAsync(
                project, dto, source, "mock", effectiveMode, question,
                inScope: true, reason: "Answered",
                answer: mockAnswer,
                steps: mockSteps, images: mockImgs, sources: mockSources, documents: [], topScore: Math.Round(top, 4),
                usage: new(0, 0, 0), sw: sw, intent: mockSteps.Count > 0 ? KnowledgeIntents.HowTo : KnowledgeIntents.Information);
        }

        await emit(ChatStreamEvent.Status("synthesizing"));
        var mayStream = streaming && !explicitDoc && !IntentRules.LooksLikeActionStatus(question) && !IntentRules.LooksLikeActionRequest(question);
        int sentChars = 0, sentSteps = 0;

        async Task Reset()
        {
            if (sentChars > 0 || sentSteps > 0) await emit(ChatStreamEvent.Reset());
            sentChars = 0; sentSteps = 0;
        }

        async Task OnPartial(GuidePartial p)
        {
            if (p.Restart) { await Reset(); return; }
            if (!mayStream || p.InScope != true || p.Intent is not (KnowledgeIntents.HowTo or KnowledgeIntents.Information or KnowledgeIntents.Clarify)) return;
            if (p.Answer.Length > sentChars) { await emit(ChatStreamEvent.Delta(p.Answer[sentChars..])); sentChars = p.Answer.Length; }
            for (; sentSteps < Math.Min(20, p.Steps.Count); sentSteps++) await emit(ChatStreamEvent.Step(sentSteps, p.Steps[sentSteps]));
        }

        try
        {
            var effectiveModuleScope = current?.ModuleId ?? anchor.ActiveModuleId;
            var expandDocument = ShouldExpandDocument(asked, question, effectiveMode, includeImages);
            var preferProcedural = StepSeekingHint().IsMatch(asked) || StepSeekingHint().IsMatch(question);
            var excerptChunks = await WithSectionFamilyAsync(
                project.ProjectId, ranked, effectiveModuleScope, retrieval.AllSqlChunks,
                modeProfile.SectionFamilyMaxExtra, expandDocument, ct, preferProcedural);
            var excerpts = excerptChunks.Select(Excerpt).ToList();
            var candidateImages = includeImages
                ? await CollectCandidateImagesAsync(project.ProjectId, excerptChunks, effectiveModuleScope, expandVisuals: true, ct)
                : [];
            var promptImages = candidateImages.Select(FormatPromptImage).ToList();

            if (autoModel && !isMock)
                requestedModel = await PickAutoModelAsync(rt, autoTier, ct);

            var a = await gemini.AnswerFromDocumentsAsync(
                project.ProjectName,
                asked,
                history,
                excerpts,
                requestedModel,
                effectiveMode,
                budget.Token,
                docs.Select(d => $"{d.FileName} (module: {d.ModuleName})").ToList(),
                streaming ? OnPartial : null,
                promptImages,
                project.ProjectId,
                dto.SessionId);

            var usedModel = string.IsNullOrWhiteSpace(a.ModelUsed) ? requestedModel : a.ModelUsed;
            var usageDto = new ChatUsageDto(a.PromptTokens, a.OutputTokens, a.TotalTokens);
            var intent = explicitDoc ? KnowledgeIntents.DocumentRequest
                : IntentRules.LooksLikeActionStatus(question) ? KnowledgeIntents.ActionStatus
                : IntentRules.LooksLikeActionRequest(question) ? KnowledgeIntents.ExecuteAction
                : a.Intent;

            if (intent == KnowledgeIntents.DocumentRequest && (a.InScope || explicitDoc))
            {
                var picked = (a.Documents ?? []).Select(n => docs[n - 1]).ToList();
                var matched = DocumentMatcher.Match(asked, docs, docContext, effectiveModuleScope, anchor.AnchoredDocuments);
                if (DocumentMatcher.RequestedType(question) is null && matched.Count > 1 && picked.All(matched.Contains)) picked = matched;
                if (effectiveModuleScope is int aid && matched.Any(m => m.ModuleId == aid) && picked.All(p => p.ModuleId != aid))
                    picked = matched;
                return await DocumentReplyAsync(project, dto, source, usedModel, effectiveMode, question, picked.Count > 0 ? picked : matched, top, sw, usageDto);
            }

            var usedChunks = (a.UsedSources.Count > 0 ? a.UsedSources.Select(n => excerptChunks[n - 1]) : excerptChunks.Take(1)).ToList();
            var usedSources = usedChunks.Select(c => Source(c, scores))
                .GroupBy(s => (s.DocumentName, s.ModuleName, s.SectionTitle, s.StartPage, s.EndPage))
                .Select(g => g.OrderByDescending(x => x.Score).First())
                .ToList();

            if (intent == KnowledgeIntents.ActionStatus)
            {
                return await PersistAndFinishAsync(
                    project, dto, source, usedModel, effectiveMode, question,
                    inScope: true, reason: "ActionUnsupported", answer: ActionStatusMessage,
                    steps: [], images: [], sources: [], documents: [], topScore: Math.Round(top, 4),
                    usage: usageDto, sw: sw, intent: intent);
            }
            if (intent == KnowledgeIntents.ExecuteAction)
            {
                var text = a.Intent == KnowledgeIntents.ExecuteAction && a.InScope && a.Answer.Length > 0 ? a.Answer : ActionUnsupportedMessage;
                return await PersistAndFinishAsync(
                    project, dto, source, usedModel, effectiveMode, question,
                    inScope: true, reason: "ActionUnsupported", answer: text,
                    steps: [], images: [], sources: a.InScope ? usedSources : [], documents: [], topScore: Math.Round(top, 4),
                    usage: usageDto, sw: sw, intent: intent);
            }
            if (!a.InScope)
            {
                await Reset();
                return await PersistAndFinishAsync(
                    project, dto, source, usedModel, effectiveMode, question,
                    inScope: false, reason: "OutOfScope", answer: _o.OutOfScopeMessage,
                    steps: [], images: [], sources: [], documents: [], topScore: Math.Round(top, 4),
                    usage: usageDto, sw: sw, intent: intent);
            }

            var imgExpires = DateTimeOffset.UtcNow + DocumentLinkDefaults.ImageLifetime;
            var answerImages = includeImages
                ? BuildAnswerImages(a, intent, candidateImages, usedChunks, effectiveModuleScope,
                    m => links.CreateImageUrl(project.ProjectId, m.ModuleId, m.ImageId, imgExpires),
                    modeProfile.MaxVisuals)
                : [];

            var attachedDocs = await BuildReferencedDocumentsAsync(project.ProjectId, usedChunks);

            if (streaming)
            {
                if (answerImages.Count > 0) await emit(ChatStreamEvent.Images(answerImages));
                if (usedSources.Count > 0) await emit(ChatStreamEvent.Sources(usedSources));
            }

            return await PersistAndFinishAsync(
                project, dto, source, usedModel, effectiveMode, question,
                inScope: true, reason: intent == KnowledgeIntents.Clarify ? "Clarify" : "Answered",
                answer: a.Answer, steps: a.Steps, images: answerImages, sources: usedSources, documents: attachedDocs,
                topScore: Math.Round(top, 4), usage: usageDto, sw: sw, intent: intent);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            await Reset();
            if (explicitDoc) return await DeliverMatch(top, requestedModel);
            logger.LogWarning("Grounded generation failed ({Msg}); returning best matching excerpt", ex.Message);
            var best = ranked[0];
            var passage = await GetSectionPassageAsync(best, retrieval.AllSqlChunks);
            var fallbackImgs = includeImages ? await CollectFallbackPassageImagesAsync(project, best, modeProfile.MaxVisuals, ct) : [];
            var fallbackSources = new List<ChatSourceDto> { Source(best, scores) };
            if (streaming)
            {
                await emit(ChatStreamEvent.Delta($"From {best.ModuleName} ({RagDocumentService.DocumentTitle(best.DocumentName)}):\n{passage}"));
                if (fallbackImgs.Count > 0) await emit(ChatStreamEvent.Images(fallbackImgs));
                await emit(ChatStreamEvent.Sources(fallbackSources));
            }
            return await PersistAndFinishAsync(
                project, dto, source, requestedModel, effectiveMode, question,
                inScope: true, reason: "FallbackExcerpt",
                answer: $"The AI model is temporarily busy. Here is the directly matching excerpt from {best.ModuleName}:\n{passage}",
                steps: [], images: fallbackImgs, sources: fallbackSources, documents: [], topScore: Math.Round(top, 4),
                usage: new(0, 0, 0), sw: sw, intent: KnowledgeIntents.Information);
        }
    }

    public async Task<ChatSessionDetailDto?> GetSessionDetailAsync(Guid sessionId)
    {
        var summary = await historyRepo.GetSessionSummaryAsync(sessionId);
        if (summary is null) return null;

        var rows = await historyRepo.GetMessagesAsync(sessionId);
        var imgExp = DateTimeOffset.UtcNow + DocumentLinkDefaults.ImageLifetime;
        var docExp = DateTimeOffset.UtcNow + DocumentLinkDefaults.Lifetime;

        var messages = new List<ChatMessageDto>(rows.Count);
        foreach (var m in rows)
        {
            var steps = DeserializeOrEmpty<string>(m.StepsJson);
            var sources = DeserializeOrEmpty<ChatSourceDto>(m.SourcesJson);
            var storedImages = DeserializeOrEmpty<StoredChatImageRef>(m.ImagesJson);
            var storedDocs = DeserializeOrEmpty<StoredChatDocRef>(m.DocumentsJson);

            var images = storedImages.Select(img => new ChatImageDto(
                img.ImageId,
                links.CreateImageUrl(summary.ProjectId, img.ModuleId, img.ImageId, imgExp),
                img.Caption,
                img.DocumentName,
                img.PageNumber,
                img.SectionTitle,
                img.StepNumber)).ToList();

            var docs = storedDocs.Select(d => new ChatDocumentDto(
                d.FileName,
                links.CreateUrl(summary.ProjectId, d.ModuleId, d.FileName, docExp),
                d.ModuleName,
                d.ContentType,
                d.SizeBytes,
                docExp.UtcDateTime)).ToList();

            messages.Add(new ChatMessageDto
            {
                MessageId = m.MessageId,
                SessionId = m.SessionId,
                Role = m.Role,
                Content = m.Content,
                Steps = steps,
                Images = images,
                Sources = sources,
                Documents = docs,
                InScope = m.InScope,
                Reason = m.Reason,
                TopScore = m.TopScore,
                ModelUsed = m.ModelUsed,
                AnalysisMode = m.AnalysisMode,
                Usage = m.TotalTokens is not null || m.PromptTokens is not null
                    ? new ChatUsageDto(m.PromptTokens ?? 0, m.OutputTokens ?? 0, m.TotalTokens ?? 0)
                    : null,
                LatencyMs = m.LatencyMs,
                CreatedAt = m.CreatedAt
            });
        }

        return new ChatSessionDetailDto(summary, messages);
    }

    private async Task<List<KnowledgeTurnDto>> LoadHistoryFromSessionAsync(Guid sessionId, int projectId)
    {
        var session = await historyRepo.GetSessionAsync(sessionId);
        if (session is null || session.ProjectId != projectId) return [];
        var rows = await historyRepo.GetMessagesAsync(sessionId);
        return rows.TakeLast(10).Select(m =>
        {
            var sources = DeserializeOrEmpty<ChatSourceDto>(m.SourcesJson);
            var docs = DeserializeOrEmpty<StoredChatDocRef>(m.DocumentsJson);
            var steps = m.Role == "assistant" ? DeserializeOrEmpty<string>(m.StepsJson) : [];
            var text = steps.Count > 0
                ? $"{m.Content}\nSteps:\n{string.Join("\n", steps.Select((s, idx) => $"{idx + 1}. {s}"))}"
                : m.Content;
            var docNames = docs.Select(d => d.FileName)
                .Concat(sources.Select(s => s.DocumentName))
                .Where(d => !string.IsNullOrWhiteSpace(d))
                .Select(d => d!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            return new KnowledgeTurnDto
            {
                Role = m.Role,
                Text = text,
                ModuleName = sources.FirstOrDefault()?.ModuleName ?? docs.FirstOrDefault()?.ModuleName,
                Documents = docNames,
                OutOfScope = m.InScope == false
            };
        }).ToList();
    }

    private async Task<RetrievalOutcome> RetrieveViaVectorStoreAsync(
        Project project,
        IReadOnlyList<ProjectModule> projectModules,
        string question,
        IReadOnlyList<KnowledgeTurnDto> rawHistory,
        ProjectModule? current,
        string? documentName,
        KnowledgeOptions opts,
        bool isMock,
        Guid? sessionId,
        CancellationToken embedToken,
        CancellationToken ct)
    {
        var meta = await searchMeta.GetProjectMetaAsync(project.ProjectId, ct);
        if (!meta.HasChunks)
            return new(false, [], question, "", false, EmptyAnchor, [], new(), null, 0, 0, "", null);

        var (asked, docs, explicitDoc, docContext, anchor, searchTexts) =
            PrepareSearch(question, rawHistory, projectModules, current, meta.Vocabulary, meta.Documents, meta.ModuleTitleTerms, _o.OutOfScopeMessage);
        var branchTexts = anchor.IsExplicitSwitch ? [] : ExpandComparativeQueries(asked, docs);
        var allSearchTexts = branchTexts.Count == 0 ? searchTexts : [.. searchTexts, .. branchTexts];
        var branchStartIndex = searchTexts.Count;
        var limit = Math.Max(64, opts.TopK * 8);
        var geminiDims = gemini.EmbeddingDimensions;
        var mockDims = VectorMath.MockDimensions;
        var candidates = new Dictionary<int, ScoredCandidate>();
        var effectiveModuleId = current?.ModuleId ?? anchor.ActiveModuleId;

        void MergeSpace(Dictionary<int, ScoredCandidate> spaceHits)
        {
            foreach (var (id, hit) in spaceHits)
            {
                if (!candidates.TryGetValue(id, out var existing) || hit.Margin > existing.Margin)
                    candidates[id] = hit;
            }
        }

        var anchoredDocs = !anchor.IsExplicitSwitch && string.IsNullOrWhiteSpace(documentName) && anchor.AnchoredDocuments.Count > 0
            ? anchor.AnchoredDocuments
            : null;
        if (!isMock)
        {
            var qGemini = await gemini.EmbedQueriesAsync(allSearchTexts, geminiDims, embedToken, project.ProjectId, sessionId);
            ct.ThrowIfCancellationRequested();

            if (qGemini.Count == allSearchTexts.Count && qGemini.All(v => v.Length == geminiDims))
            {
                var qMock = allSearchTexts.Select(VectorMath.MockEmbed).ToList();
                var geminiTask = QueryVectorCandidatesAsync(vectorStore, project.ProjectId, effectiveModuleId, qGemini, "gemini", geminiDims, limit, hasGemini: true, opts.FollowUpPenalty, (c, d) => Scaled(c, d, opts), ct, documentName, anchoredDocs, branchStartIndex);
                var mockOnlyTask = QueryVectorCandidatesAsync(vectorStore, project.ProjectId, effectiveModuleId, qMock, "mock", mockDims, limit, hasGemini: false, opts.FollowUpPenalty, (c, d) => Scaled(c, d, opts), ct, documentName, anchoredDocs, branchStartIndex);
                await Task.WhenAll(geminiTask, mockOnlyTask);
                MergeSpace(geminiTask.Result);
                MergeSpace(mockOnlyTask.Result);

                if (candidates.Count == 0)
                    MergeSpace(await QueryVectorCandidatesAsync(vectorStore, project.ProjectId, effectiveModuleId, qMock, "mock", mockDims, limit, hasGemini: null, opts.FollowUpPenalty, (c, d) => Scaled(c, d, opts), ct, documentName, anchoredDocs, branchStartIndex));
            }
            else
            {
                var qMock = qGemini.Count == allSearchTexts.Count && qGemini.All(v => v.Length == mockDims)
                    ? qGemini
                    : allSearchTexts.Select(VectorMath.MockEmbed).ToList();
                MergeSpace(await QueryVectorCandidatesAsync(vectorStore, project.ProjectId, effectiveModuleId, qMock, "mock", mockDims, limit, hasGemini: null, opts.FollowUpPenalty, (c, d) => Scaled(c, d, opts), ct, documentName, anchoredDocs, branchStartIndex));
            }
        }
        else
        {
            var qMock = allSearchTexts.Select(VectorMath.MockEmbed).ToList();
            MergeSpace(await QueryVectorCandidatesAsync(vectorStore, project.ProjectId, effectiveModuleId, qMock, "mock", mockDims, limit, hasGemini: null, opts.FollowUpPenalty, (c, d) => Scaled(c, d, opts), ct, documentName, anchoredDocs, branchStartIndex));
        }

        if (candidates.Count == 0)
            throw new InvalidOperationException($"Vector store returned 0 points for project {project.ProjectCode} while database has chunks.");

        var filtered = current is not null
            ? candidates.Values.Where(c => c.ModuleId == current.ModuleId)
            : candidates.Values;
        if (!string.IsNullOrWhiteSpace(documentName))
            filtered = filtered.Where(c => string.Equals(c.DocumentName, documentName, StringComparison.OrdinalIgnoreCase));
        var titleBonus = ProjectSearchMetaCache.TitleBonusFor(meta, asked, opts.TitleMatchWeight);
        var (gateChunk, withNext) = RankCandidates(filtered, opts, current?.ModuleId, anchor, titleBonus, asked);
        if (gateChunk is null)
            return new(true, docs, asked, docContext, explicitDoc, anchor, [], new(), null, 0, 0, "", null);

        var scoreMap = withNext.ToDictionary(w => w.ChunkId, w => Math.Round(w.RawCosine, 4));
        if (gateChunk.Gated < 0)
        {
            return new(true, docs, asked, docContext, explicitDoc, anchor,
                [new ProjectChunk { ChunkId = gateChunk.ChunkId, ModuleId = gateChunk.ModuleId, ModuleName = gateChunk.ModuleName }],
                scoreMap, gateChunk.RawCosine, gateChunk.Dims, gateChunk.Gated, gateChunk.ModuleName, null);
        }

        var winners = withNext.Take(Math.Max(1, opts.TopK)).ToList();
        var winnerIds = winners.Select(w => w.ChunkId).ToList();
        var byId = (await modules.GetChunksByIdsAsync(winnerIds)).ToDictionary(c => c.ChunkId);
        var hydrated = winnerIds.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
        if (hydrated.Count == 0)
            throw new InvalidOperationException($"Vector store returned ChunkIds that no longer exist in database for project {project.ProjectCode}.");

        return new(true, docs, asked, docContext, explicitDoc, anchor, hydrated, scoreMap, gateChunk.RawCosine, gateChunk.Dims, gateChunk.Gated, gateChunk.ModuleName, null);
    }

    private async Task<RetrievalOutcome> RetrieveViaSqlAsync(
        Project project,
        IReadOnlyList<ProjectModule> projectModules,
        string question,
        IReadOnlyList<KnowledgeTurnDto> rawHistory,
        ProjectModule? current,
        string? documentName,
        KnowledgeOptions opts)
    {
        var chunks = await modules.GetProjectChunksAsync(project.ProjectId, current?.ModuleId);
        if (!string.IsNullOrWhiteSpace(documentName))
            chunks = chunks.Where(c => string.Equals(c.DocumentName, documentName, StringComparison.OrdinalIgnoreCase)).ToList();
        if (chunks.Count == 0)
            return new(false, [], question, "", false, EmptyAnchor, [], new(), null, 0, 0, "", null);

        var vocabulary = QuerySpelling.Vocabulary(chunks.SelectMany(c => new[] { c.ModuleName, c.SectionTitle, c.ChunkText }));
        var docs = chunks.Where(c => !string.IsNullOrWhiteSpace(c.DocumentName))
            .Select(c => new DocumentMatcher.Doc(c.ModuleId, c.ModuleName, c.DocumentName!)).Distinct().ToList();
        var moduleTerms = chunks.Select(c => c.ModuleName).Distinct().SelectMany(ProjectSearchMetaCache.TitleTerms).ToHashSet(StringComparer.Ordinal);
        var (asked, _, explicitDoc, docContext, anchor, searchTexts) =
            PrepareSearch(question, rawHistory, projectModules, current, vocabulary, docs, moduleTerms, _o.OutOfScopeMessage);
        var branchTexts = anchor.IsExplicitSwitch ? [] : ExpandComparativeQueries(asked, docs);
        var allSearchTexts = branchTexts.Count == 0 ? searchTexts : [.. searchTexts, .. branchTexts];
        var branchStartIndex = searchTexts.Count;

        var mock = VectorMath.MockDimensions;
        var q = allSearchTexts.Select(VectorMath.MockEmbed).ToList();
        var scored = chunks.Select(c =>
        {
            var vec = VectorMath.MockEmbed(RagDocumentService.Embeddable(c.SectionTitle, c.ChunkText));
            double raw0 = VectorMath.Cosine(q[0], vec);
            var margin0 = Scaled(raw0, mock, opts);
            var raw = raw0;
            var margin = margin0;
            for (var qi = 1; qi < q.Count; qi++)
            {
                double rawQi = VectorMath.Cosine(q[qi], vec);
                if (qi < branchStartIndex)
                {
                    var followMargin = Scaled(rawQi, mock, opts) - opts.FollowUpPenalty;
                    if (followMargin > margin) { raw = rawQi; margin = followMargin; }
                }
                else
                {
                    var branchMargin = Scaled(rawQi, mock, opts);
                    if (branchMargin > margin0) { raw0 = rawQi; margin0 = branchMargin; }
                    if (branchMargin > margin) { raw = rawQi; margin = branchMargin; }
                }
            }
            return new ScoredCandidate(c.ChunkId, c.ModuleId, c.ModuleName, c.DocumentName, c.SectionTitle, mock, raw, margin, raw0, margin0);
        }).ToList();

        var chunkById = chunks.ToDictionary(c => c.ChunkId);
        var titleBonus = TitleBonus(chunks, asked, opts.TitleMatchWeight);
        var (gateChunk, withNext) = RankCandidates(scored, opts, current?.ModuleId, anchor, titleBonus, asked);
        if (gateChunk is null)
            return new(true, docs, asked, docContext, explicitDoc, anchor, [], new(), null, 0, 0, "", chunks);

        var scoreMap = withNext.ToDictionary(w => w.ChunkId, w => Math.Round(w.RawCosine, 4));
        var winners = withNext.Take(Math.Max(1, opts.TopK)).Select(r => chunkById[r.ChunkId]).ToList();
        return new(true, docs, asked, docContext, explicitDoc, anchor, winners, scoreMap, gateChunk.RawCosine, gateChunk.Dims, gateChunk.Gated, gateChunk.ModuleName, chunks);
    }

    private (string Asked, IReadOnlyList<DocumentMatcher.Doc> Docs, bool ExplicitDoc, string DocContext, ConversationAnchor Anchor, List<string> SearchTexts) PrepareSearch(
        string question, IReadOnlyList<KnowledgeTurnDto> rawHistory, IReadOnlyList<ProjectModule> projectModules, ProjectModule? current,
        IReadOnlyDictionary<string, int> vocabulary, IReadOnlyList<DocumentMatcher.Doc> docs, IReadOnlySet<string> moduleTerms, string outOfScopeMessage)
    {
        var asked = QuerySpelling.Correct(question, vocabulary);
        if (asked != question)
            logger.LogInformation("Query spelling corrected to '{Corrected}'", Trunc(asked, 120));

        var explicitDoc = DocumentMatcher.LooksLikeDocumentRequest(question);
        var anchor = ResolveConversationAnchor(asked, rawHistory, projectModules, docs, outOfScopeMessage);
        var docContext = anchor.ActiveModuleId is int aid && current is not null && current.ModuleId != aid
            ? (anchor.LastValidUser ?? "")
            : $"{anchor.LastValidUser}\n{current?.ModuleName}";
        var searchTexts = BuildSearchTexts(asked, anchor, vocabulary, moduleTerms);
        return (asked, docs, explicitDoc, docContext, anchor, searchTexts);
    }

    private async Task<ChatResponseDto> PersistAndFinishAsync(
        Project project,
        ChatRequestDto dto,
        string source,
        string modelUsed,
        string analysisMode,
        string question,
        bool inScope,
        string reason,
        string answer,
        List<string> steps,
        List<ChatImageDto> images,
        List<ChatSourceDto> sources,
        List<ChatDocumentDto> documents,
        double? topScore,
        ChatUsageDto usage,
        Stopwatch sw,
        string? intent = null,
        List<KnowledgeCandidateDto>? candidates = null)
    {
        sw.Stop();
        var latencyMs = (int)sw.ElapsedMilliseconds;
        var moduleIdMap = await modules.GetByProjectAsync(project.ProjectId);
        var byModuleName = moduleIdMap.ToDictionary(m => m.ModuleName, m => m.ModuleId, StringComparer.OrdinalIgnoreCase);

        var storedImages = new List<StoredChatImageRef>(images.Count);
        foreach (var img in images)
        {
            var modId = dto.ModuleId ?? ResolveModuleIdForImage(img, sources, byModuleName);
            storedImages.Add(new StoredChatImageRef(img.ImageId, modId, img.Caption, img.DocumentName, img.PageNumber, img.SectionTitle, img.StepNumber));
        }

        var storedDocs = documents.Select(d =>
        {
            var modId = dto.ModuleId ?? (byModuleName.TryGetValue(d.ModuleName, out var mid) ? mid : 0);
            return new StoredChatDocRef(modId, d.FileName, d.ModuleName, d.ContentType, d.SizeBytes);
        }).ToList();

        var (sessionId, messageId) = await historyRepo.SaveExchangeAsync(
            dto.SessionId,
            project.ProjectId,
            dto.ModuleId,
            source,
            modelUsed,
            analysisMode,
            question,
            answer,
            steps.Count > 0 ? JsonSerializer.Serialize(steps, JsonDefaults.Web) : null,
            storedImages.Count > 0 ? JsonSerializer.Serialize(storedImages, JsonDefaults.Web) : null,
            sources.Count > 0 ? JsonSerializer.Serialize(sources, JsonDefaults.Web) : null,
            storedDocs.Count > 0 ? JsonSerializer.Serialize(storedDocs, JsonDefaults.Web) : null,
            inScope,
            reason,
            topScore,
            usage.PromptTokens,
            usage.OutputTokens,
            usage.TotalTokens,
            latencyMs);

        return new ChatResponseDto(
            SessionId: sessionId,
            MessageId: messageId,
            InScope: inScope,
            Reason: reason,
            Answer: answer,
            Steps: steps,
            Images: images,
            Sources: sources,
            Documents: documents,
            ModelUsed: modelUsed,
            AnalysisMode: analysisMode,
            Usage: usage,
            LatencyMs: latencyMs,
            TopScore: topScore,
            Intent: intent,
            Candidates: candidates);
    }

    private async Task<ChatResponseDto> DocumentReplyAsync(
        Project project,
        ChatRequestDto dto,
        string source,
        string modelUsed,
        string analysisMode,
        string question,
        List<DocumentMatcher.Doc> matches,
        double? topScore,
        Stopwatch sw,
        ChatUsageDto? usage = null)
    {
        usage ??= new ChatUsageDto(0, 0, 0);
        const string intent = KnowledgeIntents.DocumentRequest;
        if (matches.Count == 0)
        {
            return await PersistAndFinishAsync(
                project, dto, source, modelUsed, analysisMode, question,
                inScope: false, reason: "DocumentNotFound",
                answer: "I could not find that document among the uploaded project files. You can ask a specific question about the process instead.",
                steps: [], images: [], sources: [], documents: [], topScore: topScore, usage: usage, sw: sw, intent: intent);
        }
        if (matches.Count > 1)
        {
            return await PersistAndFinishAsync(
                project, dto, source, modelUsed, analysisMode, question,
                inScope: true, reason: "Clarify",
                answer: "I found multiple matching documents. Which one do you need?",
                steps: [], images: [], sources: [], documents: [], topScore: topScore, usage: usage, sw: sw, intent: intent,
                candidates: matches.Select(m => new KnowledgeCandidateDto(m.FileName, m.ModuleName)).ToList());
        }

        var d = matches[0];
        Dictionary<(int, string), long> stored;
        try { stored = await files.ListAsync(project.ProjectId); }
        catch (Exception ex)
        {
            logger.LogWarning("Document store unavailable for {Project}: {Msg}", project.ProjectCode, ex.Message);
            return await PersistAndFinishAsync(
                project, dto, source, modelUsed, analysisMode, question,
                inScope: false, reason: "DocumentUnavailable",
                answer: "I could not fetch that document right now. Please try again in a moment.",
                steps: [], images: [], sources: [], documents: [], topScore: topScore, usage: usage, sw: sw, intent: intent);
        }

        var title = Path.GetFileNameWithoutExtension(d.FileName);
        if (!stored.TryGetValue((d.ModuleId, d.FileName.ToLowerInvariant()), out var size))
        {
            return await PersistAndFinishAsync(
                project, dto, source, modelUsed, analysisMode, question,
                inScope: false, reason: "DocumentNotFound",
                answer: $"The {title} file binary is not stored. Re-upload it in Knowledge Base to enable direct file downloads.",
                steps: [], images: [], sources: [], documents: [], topScore: topScore, usage: usage, sw: sw, intent: intent);
        }

        var expires = DateTimeOffset.UtcNow + DocumentLinkDefaults.Lifetime;
        var docDto = new ChatDocumentDto(
            d.FileName,
            links.CreateUrl(project.ProjectId, d.ModuleId, d.FileName, expires),
            d.ModuleName,
            DocumentHelper.ContentTypeFor(d.FileName),
            size,
            expires.UtcDateTime);

        return await PersistAndFinishAsync(
            project, dto, source, modelUsed, analysisMode, question,
            inScope: true, reason: "Document",
            answer: $"Here is the official {title} document. You can open or download it below.",
            steps: [], images: [], sources: [], documents: [docDto], topScore: topScore, usage: usage, sw: sw, intent: intent);
    }

    private async Task<List<ChatDocumentDto>> BuildReferencedDocumentsAsync(int projectId, IReadOnlyList<ProjectChunk> usedChunks)
    {
        var distinct = usedChunks
            .Where(c => !string.IsNullOrWhiteSpace(c.DocumentName))
            .Select(c => (c.ModuleId, c.ModuleName, FileName: c.DocumentName!))
            .Distinct()
            .Take(3)
            .ToList();
        if (distinct.Count == 0) return [];

        Dictionary<(int, string), long> stored;
        try { stored = await files.ListAsync(projectId); }
        catch { return []; }

        var exp = DateTimeOffset.UtcNow + DocumentLinkDefaults.Lifetime;
        var list = new List<ChatDocumentDto>();
        foreach (var d in distinct)
        {
            if (!stored.TryGetValue((d.ModuleId, d.FileName.ToLowerInvariant()), out var size)) continue;
            list.Add(new ChatDocumentDto(
                d.FileName,
                links.CreateUrl(projectId, d.ModuleId, d.FileName, exp),
                d.ModuleName,
                DocumentHelper.ContentTypeFor(d.FileName),
                size,
                exp.UtcDateTime));
        }
        return list;
    }

    private static int ResolveModuleIdForImage(ChatImageDto img, List<ChatSourceDto> sources, Dictionary<string, int> byModuleName)
    {
        var src = sources.FirstOrDefault(s => string.Equals(s.DocumentName, img.DocumentName, StringComparison.OrdinalIgnoreCase));
        if (src is not null && byModuleName.TryGetValue(src.ModuleName, out var id)) return id;
        return byModuleName.Values.FirstOrDefault();
    }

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

    private static readonly HashSet<string> MetaFollowUpStems =
    [
        "pleas", "plz", "kindl", "elabo", "detai", "overv", "expla", "summa", "more", "brief",
        "image", "figur", "diagr", "scree", "visua", "examp", "again", "conti", "furth", "clari"
    ];

    private async Task<string> PickAutoModelAsync(
        AiRuntimeConfig rt, AutoModelRouter.Tier tier, CancellationToken ct)
    {

        Dictionary<string, int> usedToday = new(StringComparer.OrdinalIgnoreCase);
        try
        {
            usedToday = (await usageRepo.GetModelWindowsAsync())
                .ToDictionary(w => w.ModelId, w => w.UsedTodayRequests, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("Auto model: usage lookup failed ({Msg}); routing on cooldowns only", ex.Message);
        }

        bool Available(string modelId)
        {
            if (UsageTrackingService.IsInCooldown(modelId)) return false;
            var rpd = ModelCatalog.LimitsFor(modelId, rt.QuotaTier, rt.CustomLimits).Rpd;
            return rpd <= 0 || rpd - usedToday.GetValueOrDefault(modelId) >= rpd * 0.10;
        }

        var picked = AutoModelRouter.Pick(tier, Available);
        logger.LogInformation("Auto model: {Tier} question -> {Model}", tier, picked);
        return picked;
    }

    [GeneratedRegex(@"\b(detail\w*|elaborat\w*|overview|explain\w*|comprehensive|complete|full|step|steps|repro\w*|walkthrough\w*|workflow\w*|operation\w*|process\w*|procedure\w*|image\w*|diagram\w*|screenshot\w*|visual\w*|example\w*)\b", RegexOptions.IgnoreCase)]
    private static partial Regex DetailExpansionHint();

    [GeneratedRegex(@"\b(step|steps|repro\w*|how\s+to|walkthrough\w*|procedure\w*|workflow\w*|navigat\w*)\b", RegexOptions.IgnoreCase)]
    private static partial Regex StepSeekingHint();

    [GeneratedRegex(@"\b([a-z0-9]{3,})(?:\s+(?:or|and|vs|versus)\s+|\/)([a-z0-9]{3,})\b", RegexOptions.IgnoreCase)]
    private static partial Regex ComparativePairRx();

    private static bool IsContainerModule(string? moduleName) =>
        string.Equals(moduleName?.Trim(), "Project Knowledge", StringComparison.OrdinalIgnoreCase);

    private static List<string> TopicTerms(string? text) =>
        ProjectSearchMetaCache.TitleTerms(text).Where(t => !MetaFollowUpStems.Contains(t)).ToList();

    private static bool IsPureFollowUp(string? text) =>
        !IsTrivialFiller(text)
        && ProjectSearchMetaCache.TitleTerms(text).Count > 0
        && TopicTerms(text).Count == 0;

    private static bool ShouldExpandDocument(string asked, string rawQuestion, string effectiveMode, bool includeImages) =>
        effectiveMode is AnalysisModes.Deep or AnalysisModes.StrictVisual
        || IsPureFollowUp(asked)
        || DetailExpansionHint().IsMatch(asked)
        || DetailExpansionHint().IsMatch(rawQuestion)
        || (includeImages && (asked.Contains("image", StringComparison.OrdinalIgnoreCase) || rawQuestion.Contains("image", StringComparison.OrdinalIgnoreCase)));

    private static bool MatchesDocReference(DocumentMatcher.Doc doc, string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference)) return false;
        var trimmed = reference.Trim();
        return string.Equals(doc.FileName, trimmed, StringComparison.OrdinalIgnoreCase)
            || string.Equals(Path.GetFileNameWithoutExtension(doc.FileName), trimmed, StringComparison.OrdinalIgnoreCase)
            || string.Equals(RagDocumentService.DocumentTitle(doc.FileName), trimmed, StringComparison.OrdinalIgnoreCase);
    }

    private static HashSet<string> ResolveTurnDocNames(KnowledgeTurnDto turn, int moduleId, IReadOnlyList<DocumentMatcher.Doc> docs)
    {
        var resolved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var td in (turn.Documents ?? []).Where(d => !string.IsNullOrWhiteSpace(d)).Select(d => d.Trim()))
        {
            if (docs.Count == 0)
            {
                resolved.Add(td);
                continue;
            }
            var hit = docs.FirstOrDefault(d => d.ModuleId == moduleId && MatchesDocReference(d, td));
            if (hit is not null) resolved.Add(hit.FileName);
        }
        return resolved;
    }

    private static bool IsBroadClarifyTurn(string? assistantText) =>
        !string.IsNullOrWhiteSpace(assistantText)
        && (assistantText.Contains("please specify which", StringComparison.OrdinalIgnoreCase)
            || assistantText.Contains("cover different modules", StringComparison.OrdinalIgnoreCase));

    private static string? FormatAnchoredDocLabel(IReadOnlySet<string> anchoredDocuments)
    {
        if (anchoredDocuments.Count == 0) return null;
        return string.Join(", ", anchoredDocuments
            .Take(2)
            .Select(d => Path.GetFileNameWithoutExtension(d).Replace('_', ' ').Trim())
            .Where(t => t.Length > 0));
    }

    public static ProjectModule? DetectExplicitModule(
        string? text, IReadOnlyList<ProjectModule> projectModules, IReadOnlyList<DocumentMatcher.Doc> docs)
    {
        var qWords = Words(text);
        if (qWords.Count == 0 || projectModules.Count <= 1) return null;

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

        string? lastNonTrivialUser = null;
        string? lastSubstantiveUser = null;
        for (var i = turns.Count - 1; i >= 0; i--)
        {
            if (turns[i].Role != "user" || oos[i] || IsTrivialFiller(turns[i].Text)) continue;
            var normalized = TextNormalizer.Normalize(turns[i].Text);
            lastNonTrivialUser ??= normalized;
            if (!IsPureFollowUp(normalized))
            {
                lastSubstantiveUser = normalized;
                break;
            }
        }
        var lastValidUser = lastSubstantiveUser ?? lastNonTrivialUser;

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

        for (var i = turns.Count - 1; i >= 0; i--)
        {
            if (oos[i] || turns[i].Role != "assistant") continue;
            ProjectModule? mod = null;
            if (!string.IsNullOrWhiteSpace(turns[i].ModuleName))
                mod = projectModules.FirstOrDefault(m => string.Equals(m.ModuleName, turns[i].ModuleName!.Trim(), StringComparison.OrdinalIgnoreCase));

            var turnDocs = (turns[i].Documents ?? []).Where(d => !string.IsNullOrWhiteSpace(d)).Select(d => d.Trim()).ToList();
            if (mod is null && turnDocs.Count > 0)
            {
                var docMods = docs.Where(d => turnDocs.Any(td => MatchesDocReference(d, td))).Select(d => d.ModuleId).Distinct().ToList();
                if (docMods.Count == 1)
                    mod = projectModules.FirstOrDefault(m => m.ModuleId == docMods[0]);
            }

            if (mod is not null)
            {
                var isContainerProject = projectModules.Count <= 1 || IsContainerModule(mod.ModuleName);
                var anchoredDocs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (var j = i; j >= 0; j--)
                {
                    if (oos[j] || turns[j].Role != "assistant") continue;
                    if (!string.IsNullOrWhiteSpace(turns[j].ModuleName)
                        && !string.Equals(turns[j].ModuleName!.Trim(), mod.ModuleName, StringComparison.OrdinalIgnoreCase))
                        break;

                    var resolvedTurnDocs = ResolveTurnDocNames(turns[j], mod.ModuleId, docs);
                    if (!isContainerProject)
                    {
                        foreach (var docName in resolvedTurnDocs) anchoredDocs.Add(docName);
                        continue;
                    }

                    if (j < i && IsBroadClarifyTurn(turns[j].Text)) break;
                    if (resolvedTurnDocs.Count == 0) continue;
                    if (anchoredDocs.Count > 0 && !resolvedTurnDocs.Overlaps(anchoredDocs)) break;
                    if (j < i && resolvedTurnDocs.Count > 3 && !resolvedTurnDocs.All(anchoredDocs.Contains)) break;
                    foreach (var docName in resolvedTurnDocs) anchoredDocs.Add(docName);
                }
                if (isContainerProject && ShouldReleaseAnchoredDocuments(question, mod.ModuleId, anchoredDocs, docs))
                {
                    // A new topic: searching it together with the previous question would bring the old topic's chunks back.
                    anchoredDocs.Clear();
                    lastValidUser = null;
                }
                return new ConversationAnchor(null, mod.ModuleId, mod.ModuleName, anchoredDocs, lastValidUser, IsExplicitSwitch: false);
            }
        }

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
            var topicLabel = !IsContainerModule(anchor.ActiveModuleName)
                ? anchor.ActiveModuleName
                : FormatAnchoredDocLabel(anchor.AnchoredDocuments);
            if (!string.IsNullOrWhiteSpace(topicLabel))
            {
                var repeatsTopic = string.IsNullOrWhiteSpace(lastUser)
                    || lastUser.Contains(topicLabel, StringComparison.OrdinalIgnoreCase);
                var followUp = repeatsTopic
                    ? $"{topicLabel}: {asked}"
                    : $"{topicLabel}: {lastUser}\n{asked}";
                searchTexts.Add(QuerySpelling.Correct(followUp, vocabulary));
                return searchTexts;
            }
            if (!string.IsNullOrWhiteSpace(lastUser) && !string.Equals(lastUser, asked, StringComparison.OrdinalIgnoreCase))
                searchTexts.Add(QuerySpelling.Correct($"{lastUser}\n{asked}", vocabulary));
            return searchTexts;
        }

        var namesModule = ProjectSearchMetaCache.TitleTerms(asked).Intersect(moduleTerms).Any();
        if (!string.IsNullOrWhiteSpace(anchor.LastValidUser) && !namesModule)
            searchTexts.Add(QuerySpelling.Correct($"{anchor.LastValidUser}\n{asked}", vocabulary));
        return searchTexts;
    }

    public static List<string> ExpandComparativeQueries(string asked, IReadOnlyList<DocumentMatcher.Doc> docs)
    {
        if (string.IsNullOrWhiteSpace(asked) || docs.Count < 2) return [];
        var docTermsMap = docs.ToDictionary(
            d => d.FileName,
            d => ProjectSearchMetaCache.TitleTerms(Path.GetFileNameWithoutExtension(d.FileName)).ToHashSet(StringComparer.Ordinal),
            StringComparer.OrdinalIgnoreCase);

        foreach (Match m in ComparativePairRx().Matches(asked))
        {
            var left = m.Groups[1].Value;
            var right = m.Groups[2].Value;
            if (TopicSwitchGenericWords.Contains(left.ToLowerInvariant()) || TopicSwitchGenericWords.Contains(right.ToLowerInvariant()))
                continue;
            var leftTerms = ProjectSearchMetaCache.TitleTerms(left);
            var rightTerms = ProjectSearchMetaCache.TitleTerms(right);
            if (leftTerms.Count == 0 || rightTerms.Count == 0 || leftTerms.Intersect(rightTerms).Any())
                continue;

            var leftDocs = docTermsMap.Where(kv => leftTerms.Any(kv.Value.Contains)).Select(kv => kv.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var rightDocs = docTermsMap.Where(kv => rightTerms.Any(kv.Value.Contains)).Select(kv => kv.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (leftDocs.Count == 0 || rightDocs.Count == 0 || leftDocs.SetEquals(rightDocs))
                continue;

            var prefix = asked[..m.Index];
            var suffix = asked[(m.Index + m.Length)..];
            return [$"{prefix}{left}{suffix}".Trim(), $"{prefix}{right}{suffix}".Trim()];
        }
        return [];
    }

    private static bool ShouldReleaseAnchoredDocuments(
        string question,
        int moduleId,
        IReadOnlySet<string> anchoredDocs,
        IReadOnlyList<DocumentMatcher.Doc> docs)
    {
        if (anchoredDocs.Count == 0 || docs.Count == 0 || IsPureFollowUp(question)) return false;
        if (TopicTerms(question).Count < 3) return false;

        var anchoredStems = docs
            .Where(d => anchoredDocs.Contains(d.FileName))
            .SelectMany(d => ProjectSearchMetaCache.TitleTerms(Path.GetFileNameWithoutExtension(d.FileName)))
            .ToHashSet(StringComparer.Ordinal);
        if (anchoredStems.Count == 0) return false;

        var otherDocStems = docs
            .Where(d => d.ModuleId == moduleId && !anchoredDocs.Contains(d.FileName))
            .SelectMany(d => ProjectSearchMetaCache.TitleTerms(Path.GetFileNameWithoutExtension(d.FileName)))
            .ToHashSet(StringComparer.Ordinal);
        if (otherDocStems.Count == 0) return false;

        foreach (var rawWord in Words(question))
        {
            if (TopicSwitchGenericWords.Contains(rawWord)) continue;
            foreach (var stem in ProjectSearchMetaCache.TitleTerms(rawWord))
            {
                if (MetaFollowUpStems.Contains(stem)) continue;
                if (otherDocStems.Contains(stem) && !anchoredStems.Contains(stem))
                    return true;
            }
        }
        return false;
    }

    public static async Task<Dictionary<int, ScoredCandidate>> QueryVectorCandidatesAsync(
        IVectorStoreService vectorStore,
        int projectId,
        int? activeModuleId,
        IReadOnlyList<float[]> vectors,
        string vectorName,
        int dims,
        int limit,
        bool? hasGemini,
        double followUpPenalty,
        Func<double, int, double> scaled,
        CancellationToken ct,
        string? documentName = null,
        IReadOnlyCollection<string>? anchoredDocuments = null,
        int branchStartIndex = int.MaxValue)
    {
        var tasks0 = new List<Task<List<VectorScoredPoint>>>(8)
        {
            vectorStore.QueryAsync(vectors[0], vectorName, projectId, moduleId: null, limit, hasGemini, documentName, ct)
        };
        var tasks1 = new List<Task<List<VectorScoredPoint>>>(4);

        var followCount = Math.Min(vectors.Count, branchStartIndex);
        if (followCount > 1)
            tasks1.Add(vectorStore.QueryAsync(vectors[1], vectorName, projectId, moduleId: null, limit, hasGemini, documentName, ct));

        if (activeModuleId is int mid)
        {
            tasks0.Add(vectorStore.QueryAsync(vectors[0], vectorName, projectId, moduleId: mid, limit, hasGemini, documentName, ct));
            if (followCount > 1)
                tasks1.Add(vectorStore.QueryAsync(vectors[1], vectorName, projectId, moduleId: mid, limit, hasGemini, documentName, ct));
        }

        for (var bi = Math.Max(1, branchStartIndex); bi < vectors.Count; bi++)
        {
            tasks0.Add(vectorStore.QueryAsync(vectors[bi], vectorName, projectId, moduleId: null, limit, hasGemini, documentName, ct));
            if (activeModuleId is int bmid)
                tasks0.Add(vectorStore.QueryAsync(vectors[bi], vectorName, projectId, moduleId: bmid, limit, hasGemini, documentName, ct));
        }

        if (string.IsNullOrWhiteSpace(documentName) && anchoredDocuments is { Count: > 0 })
        {
            var docLimit = Math.Max(15, limit / 2);
            foreach (var doc in anchoredDocuments.Where(d => !string.IsNullOrWhiteSpace(d)).Distinct(StringComparer.OrdinalIgnoreCase).Take(2))
            {
                tasks0.Add(vectorStore.QueryAsync(vectors[0], vectorName, projectId, moduleId: null, docLimit, hasGemini, doc, ct));
                if (followCount > 1)
                    tasks1.Add(vectorStore.QueryAsync(vectors[1], vectorName, projectId, moduleId: null, docLimit, hasGemini, doc, ct));
            }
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
        var topicTerms = string.IsNullOrWhiteSpace(question) ? 0 : TopicTerms(question).Count;
        var isPureFollowUp = IsPureFollowUp(question);
        var scored = new List<RankedCandidate>();
        foreach (var c in candidates)
        {
            double boost;
            double gateBoost;
            var usedFollowUpOnly = c.Margin > c.StandaloneMargin + 1e-9;
            var gateMargin = usedFollowUpOnly && topicTerms >= 3 && c.StandaloneMargin <= -0.05
                ? c.StandaloneMargin
                : c.Margin;

            if (activeId is int aid)
            {
                if (c.ModuleId == aid)
                {
                    var isAnchoredDoc = !string.IsNullOrWhiteSpace(c.DocumentName) && anchor.AnchoredDocuments.Contains(c.DocumentName);
                    var docContinuity = isAnchoredDoc ? opts.AnchoredDocumentBoost + (isPureFollowUp ? 0.14 : 0) : 0;
                    boost = opts.ConversationTopicBoost + docContinuity;
                    gateBoost = gateMargin > -0.05
                        ? Math.Min(opts.CurrentModuleBoost, opts.ConversationTopicBoost + (isAnchoredDoc ? opts.AnchoredDocumentBoost : 0))
                        : 0;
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

        // A short follow-up ("How to approve?") stays on the conversation's documents instead of spreading to every doc that matches the verb.
        if (StaysOnAnchoredDocuments(question, anchor, topicTerms, scored))
            scored = scored.Where(x => x.DocumentName is not null && anchor.AnchoredDocuments.Contains(x.DocumentName)).ToList();

        var gateChunk = scored.MaxBy(x => x.Gated);
        var topK = Math.Max(1, opts.TopK);
        var ordered = scored
            .OrderByDescending(x => x.Margin)
            .ThenByDescending(x => activeId is int aid && x.ModuleId == aid ? 1 : 0)
            .ToList();

        var targetCount = Math.Min(ordered.Count, topK + 4);
        var withNext = new List<RankedCandidate>(targetCount);
        var pickedIds = new HashSet<int>();
        var seenDocs = new HashSet<(int ModuleId, string DocumentName)>();

        if (ordered.Count > 0)
        {
            withNext.Add(ordered[0]);
            pickedIds.Add(ordered[0].ChunkId);
            if (!string.IsNullOrWhiteSpace(ordered[0].DocumentName))
                seenDocs.Add((ordered[0].ModuleId, ordered[0].DocumentName!.Trim().ToLowerInvariant()));
        }

        // Pass 1: Spread top slots across distinct matching documents passing the relevance gate.
        foreach (var item in ordered)
        {
            if (withNext.Count >= topK) break;
            if (item.Gated < 0 || string.IsNullOrWhiteSpace(item.DocumentName) || pickedIds.Contains(item.ChunkId)) continue;
            var docKey = (item.ModuleId, item.DocumentName.Trim().ToLowerInvariant());
            if (seenDocs.Add(docKey))
            {
                withNext.Add(item);
                pickedIds.Add(item.ChunkId);
            }
        }

        // Pass 2: Fill remaining capacity in strict descending Margin order.
        foreach (var item in ordered)
        {
            if (withNext.Count >= targetCount) break;
            if (pickedIds.Add(item.ChunkId))
                withNext.Add(item);
        }

        return (gateChunk, withNext);
    }

    private static bool StaysOnAnchoredDocuments(
        string? question, ConversationAnchor anchor, int topicTerms, IReadOnlyList<RankedCandidate> scored)
    {
        if (anchor.IsExplicitSwitch || anchor.AnchoredDocuments.Count == 0 || topicTerms > 2) return false;
        bool IsAnchored(RankedCandidate c) => c.DocumentName is not null && anchor.AnchoredDocuments.Contains(c.DocumentName);
        if (!scored.Any(c => IsAnchored(c) && c.Gated >= 0)) return false;

        // The question names another document ("and head count?"): that is a topic switch, not a follow-up.
        static HashSet<string> DocStems(IEnumerable<RankedCandidate> cs) => cs
            .Where(c => !string.IsNullOrWhiteSpace(c.DocumentName))
            .SelectMany(c => ProjectSearchMetaCache.TitleTerms(Path.GetFileNameWithoutExtension(c.DocumentName)))
            .ToHashSet(StringComparer.Ordinal);
        var anchoredStems = DocStems(scored.Where(IsAnchored));
        var otherStems = DocStems(scored.Where(c => !IsAnchored(c)));
        return !Words(question)
            .Where(w => !TopicSwitchGenericWords.Contains(w))
            .SelectMany(w => ProjectSearchMetaCache.TitleTerms(w))
            .Any(s => !MetaFollowUpStems.Contains(s) && otherStems.Contains(s) && !anchoredStems.Contains(s));
    }

    private double Gate(int dims, KnowledgeOptions opts) => dims == VectorMath.MockDimensions ? opts.MinScoreMock : opts.MinScore;
    private double Scaled(double cosine, int dims, KnowledgeOptions opts)
    {
        var gate = Gate(dims, opts);
        return (cosine - gate) / Math.Max(0.05, 1 - gate);
    }

    private const string ActionStatusMessage =
        "I am a documentation-grounded read-only assistant and cannot perform or verify live actions in the system. I can guide you through the documented steps instead.";

    private const string ActionUnsupportedMessage =
        "I cannot execute actions directly in the application. I can walk you through the documented steps from your project's SOP/BRD files.";

    private static string Excerpt(ProjectChunk c)
    {
        var where = string.Join(" · ", new[] { c.ModuleName, RagDocumentService.DocumentTitle(c.DocumentName), c.SectionTitle, Pages(c.StartPage, c.EndPage) }
            .Where(s => !string.IsNullOrWhiteSpace(s)));
        return $"({where})\n{c.ChunkText}";
    }

    private static string Family(ProjectChunk c) => IVectorStoreService.SectionFamilyOf(c.SectionTitle);

    private async Task<List<ProjectChunk>> WithSectionFamilyAsync(
        int projectId,
        List<ProjectChunk> excerpts,
        int? activeModuleId,
        List<ProjectChunk>? allSqlChunks,
        int maxExtra = 8,
        bool expandDocument = false,
        CancellationToken ct = default,
        bool preferProcedural = false)
    {
        if (excerpts.Count == 0) return excerpts;
        var lead = excerpts[0];
        if (activeModuleId is int aid && lead.ModuleId != aid) return excerpts;

        var stitched = excerpts;
        var family = Family(lead);
        if (family.Length > 0 && !string.IsNullOrWhiteSpace(lead.DocumentName))
        {
            var members = allSqlChunks is not null
                ? allSqlChunks
                : await modules.GetSectionFamilyChunksAsync(lead.ModuleId, lead.DocumentName, family);
            stitched = StitchSectionFamily(excerpts, activeModuleId, members, maxExtra);
        }

        if (!expandDocument)
            return stitched;

        var topDocs = stitched
            .Where(c => !string.IsNullOrWhiteSpace(c.DocumentName) && (activeModuleId is not int scopeAid || c.ModuleId == scopeAid))
            .Select(c => (c.ModuleId, DocumentName: c.DocumentName!, AnchorIndex: c.ChunkIndex))
            .DistinctBy(x => (x.ModuleId, x.DocumentName.Trim().ToLowerInvariant()))
            .Take(8)
            .ToList();
        if (topDocs.Count == 0) return stitched;

        // One process is often split into one SOP per role: leave room for about three step chunks from each.
        var maxTotal = Math.Min(30, Math.Max(stitched.Count, excerpts.Count + Math.Max(Math.Max(maxExtra, 12), topDocs.Count * 3)));
        if (stitched.Count >= maxTotal) return stitched;

        var existingIds = stitched.Select(c => c.ChunkId).ToHashSet();
        Dictionary<string, List<ProjectChunk>> docChunkLookup;
        if (allSqlChunks is not null)
        {
            docChunkLookup = topDocs
                .Select(d => d.DocumentName)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    dn => dn,
                    dn => allSqlChunks.Where(c => string.Equals(c.DocumentName, dn, StringComparison.OrdinalIgnoreCase)).ToList(),
                    StringComparer.OrdinalIgnoreCase);
        }
        else
        {
            var distinctDocNames = topDocs.Select(d => d.DocumentName).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var fetched = await Task.WhenAll(distinctDocNames.Select(dn => modules.GetProjectChunksFilteredAsync(projectId, dn)));
            ct.ThrowIfCancellationRequested();
            docChunkLookup = distinctDocNames.Zip(fetched, (dn, list) => (dn, list))
                .ToDictionary(x => x.dn, x => x.list, StringComparer.OrdinalIgnoreCase);
        }

        static int ProceduralPriority(ProjectChunk c, bool preferSteps)
        {
            if (!preferSteps) return 0;
            var title = c.SectionTitle ?? "";
            if (title.Contains("Step", StringComparison.OrdinalIgnoreCase)
                || title.Contains("Navigation", StringComparison.OrdinalIgnoreCase)
                || title.Contains("Workflow", StringComparison.OrdinalIgnoreCase)
                || title.Contains("Procedure", StringComparison.OrdinalIgnoreCase))
                return 0;
            if (title.Contains("How it works", StringComparison.OrdinalIgnoreCase)
                || title.Contains("Pre-requisite", StringComparison.OrdinalIgnoreCase)
                || title.Contains("Your role", StringComparison.OrdinalIgnoreCase))
                return 1;
            return 2;
        }

        var queues = new List<Queue<ProjectChunk>>(topDocs.Count);
        foreach (var d in topDocs)
        {
            if (!docChunkLookup.TryGetValue(d.DocumentName, out var allForName)) continue;
            var missing = allForName
                .Where(c => c.ModuleId == d.ModuleId && !existingIds.Contains(c.ChunkId))
                .OrderBy(c => ProceduralPriority(c, preferProcedural))
                .ThenBy(c => Math.Abs(c.ChunkIndex - d.AnchorIndex) <= 3 ? 0 : 1)
                .ThenBy(c => DocumentHelper.ParseImageIds(c.ImageIdsJson).Count > 0 ? 0 : 1)
                .ThenBy(c => c.ChunkIndex)
                .ToList();
            if (missing.Count > 0) queues.Add(new Queue<ProjectChunk>(missing));
        }

        if (queues.Count == 0) return stitched;

        var extras = new List<ProjectChunk>(maxTotal - stitched.Count);
        while (stitched.Count + extras.Count < maxTotal && queues.Any(q => q.Count > 0))
        {
            foreach (var q in queues)
            {
                if (stitched.Count + extras.Count >= maxTotal) break;
                if (q.TryDequeue(out var next) && existingIds.Add(next.ChunkId))
                    extras.Add(next);
            }
        }
        return extras.Count == 0 ? stitched : stitched.Concat(extras).ToList();
    }

    public static List<ProjectChunk> StitchSectionFamily(List<ProjectChunk> excerpts, int? activeModuleId, IReadOnlyList<ProjectChunk> candidates, int maxExtra = 8)
    {
        if (excerpts.Count == 0) return excerpts;
        var lead = excerpts[0];
        if (activeModuleId is int aid && lead.ModuleId != aid) return excerpts;
        var family = Family(lead);
        if (family.Length == 0) return excerpts;
        bool InFamily(ProjectChunk c) => c.ModuleId == lead.ModuleId && c.DocumentName == lead.DocumentName && Family(c) == family;

        var members = candidates.Where(InFamily).ToList();
        if (members.Count > 14) return excerpts;
        var existingIds = excerpts.Select(e => e.ChunkId).ToHashSet();
        return excerpts.Concat(members.Where(m => !existingIds.Contains(m.ChunkId)).Take(maxExtra)).ToList();
    }

    private async Task<List<DocImageMeta>> CollectCandidateImagesAsync(
        int projectId,
        List<ProjectChunk> excerptChunks,
        int? activeModuleId,
        bool expandVisuals,
        CancellationToken ct)
    {
        if (excerptChunks.Count == 0) return [];
        var eligible = activeModuleId is int aid ? excerptChunks.Where(c => c.ModuleId == aid).ToList() : excerptChunks;
        if (eligible.Count == 0) eligible = excerptChunks;
        var lead = eligible[0];

        try
        {
            var directIds = eligible.SelectMany(c => DocumentHelper.ParseImageIds(c.ImageIdsJson)).Distinct().ToList();
            var byId = new Dictionary<int, DocImageMeta>();
            if (directIds.Count > 0)
            {
                foreach (var m in await docImages.GetMetadataByIdsAsync(directIds))
                    byId[m.ImageId] = m;
            }

            var topFamilies = eligible
                .Where(c => !string.IsNullOrWhiteSpace(c.DocumentName))
                .Select(c => (c.ModuleId, DocumentName: c.DocumentName!, Family: Family(c)))
                .Distinct()
                .Take(3)
                .ToList();
            foreach (var f in topFamilies)
            {
                foreach (var m in await docImages.GetMetadataBySectionFamilyAsync(f.ModuleId, f.DocumentName, f.Family))
                    byId.TryAdd(m.ImageId, m);
            }

            if (expandVisuals && byId.Count < 8)
            {
                var topDocs = eligible
                    .Where(c => !string.IsNullOrWhiteSpace(c.DocumentName))
                    .Select(c => (c.ModuleId, DocumentName: c.DocumentName!))
                    .Distinct()
                    .Take(2)
                    .ToList();
                foreach (var d in topDocs)
                {
                    foreach (var m in await docImages.GetByProjectAsync(projectId, d.DocumentName))
                    {
                        if (m.ModuleId == d.ModuleId) byId.TryAdd(m.ImageId, m);
                    }
                }
            }
            ct.ThrowIfCancellationRequested();

            var directSet = directIds.ToHashSet();
            var familySet = topFamilies.Select(f => (f.ModuleId, f.DocumentName.ToLowerInvariant(), f.Family)).ToHashSet();
            var allowedModules = activeModuleId is int mid ? new HashSet<int> { mid } : eligible.Select(c => c.ModuleId).ToHashSet();
            return byId.Values
                .Where(m => allowedModules.Contains(m.ModuleId))
                .OrderBy(m => directSet.Contains(m.ImageId) ? 0 : 1)
                .ThenBy(m => familySet.Contains((m.ModuleId, m.DocumentName.ToLowerInvariant(), m.SectionFamily ?? "")) ? 0 : 1)
                .ThenBy(m => string.Equals(m.DocumentName, lead.DocumentName, StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(m => m.DocumentName, StringComparer.OrdinalIgnoreCase)
                .ThenBy(m => m.PageNumber)
                .ThenBy(m => m.FigureOrder)
                .Take(16)
                .ToList();
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning("Could not load candidate document images ({Msg}); continuing with text only.", ex.Message);
            return [];
        }
    }

    private async Task<List<ChatImageDto>> CollectFallbackPassageImagesAsync(Project project, ProjectChunk best, int maxVisuals, CancellationToken ct)
    {
        try
        {
            var directIds = DocumentHelper.ParseImageIds(best.ImageIdsJson);
            var byId = new Dictionary<int, DocImageMeta>();
            if (directIds.Count > 0)
                foreach (var m in await docImages.GetMetadataByIdsAsync(directIds))
                    byId[m.ImageId] = m;
            if (!string.IsNullOrWhiteSpace(best.DocumentName))
                foreach (var m in await docImages.GetMetadataBySectionFamilyAsync(best.ModuleId, best.DocumentName!, Family(best)))
                    byId.TryAdd(m.ImageId, m);
            ct.ThrowIfCancellationRequested();
            var exp = DateTimeOffset.UtcNow + DocumentLinkDefaults.ImageLifetime;
            return byId.Values
                .OrderBy(m => m.PageNumber).ThenBy(m => m.FigureOrder)
                .Take(Math.Clamp(maxVisuals, 1, 6))
                .Select(m => new ChatImageDto(
                    m.ImageId,
                    links.CreateImageUrl(project.ProjectId, m.ModuleId, m.ImageId, exp),
                    m.Caption ?? $"{m.DocumentName} (p. {m.PageNumber})",
                    m.DocumentName,
                    m.PageNumber,
                    m.SectionTitle,
                    StepNumber: null))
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

    public static List<ChatImageDto> BuildAnswerImages(
        GuideAnswer answer,
        string resolvedIntent,
        IReadOnlyList<DocImageMeta> candidates,
        IReadOnlyList<ProjectChunk> usedChunks,
        int? activeModuleId,
        Func<DocImageMeta, string> urlFor,
        int maxVisuals = 6)
    {
        if (candidates.Count == 0 || maxVisuals <= 0) return [];
        var allowedModules = activeModuleId is int aid
            ? new HashSet<int> { aid }
            : usedChunks.Select(c => c.ModuleId).Distinct().ToHashSet();

        var result = new List<ChatImageDto>();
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
            result.Add(new ChatImageDto(meta.ImageId, urlFor(meta), caption, meta.DocumentName, meta.PageNumber, meta.SectionTitle, step));
            if (result.Count >= Math.Min(8, maxVisuals)) return result;
        }

        if ((resolvedIntent == KnowledgeIntents.HowTo || resolvedIntent == KnowledgeIntents.Information) && answer.InScope && result.Count == 0)
        {
            var winningDirectIds = usedChunks.SelectMany(c => DocumentHelper.ParseImageIds(c.ImageIdsJson)).ToHashSet();
            var winningDocNames = usedChunks
                .Where(c => !string.IsNullOrWhiteSpace(c.DocumentName))
                .Select(c => c.DocumentName!)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var fallbackCap = Math.Min(4, maxVisuals);
            var fallbackMetas = candidates
                .Where(m => (allowedModules.Count == 0 || allowedModules.Contains(m.ModuleId))
                    && (winningDirectIds.Contains(m.ImageId) || (winningDirectIds.Count == 0 && winningDocNames.Contains(m.DocumentName))))
                .OrderBy(m => winningDirectIds.Contains(m.ImageId) ? 0 : 1)
                .ThenBy(m => IsDiagramLike(m) ? 0 : 1)
                .ThenBy(m => m.PageNumber)
                .ThenBy(m => m.FigureOrder)
                .Take(fallbackCap)
                .ToList();

            var nonDiag = fallbackMetas.Where(m => !IsDiagramLike(m)).OrderBy(m => m.PageNumber).ThenBy(m => m.FigureOrder).ToList();
            var nonDiagSteps = new Dictionary<int, int>();
            if (answer.Steps.Count > 0)
            {
                for (var idx = 0; idx < nonDiag.Count; idx++)
                    nonDiagSteps[nonDiag[idx].ImageId] = Math.Clamp((int)Math.Floor((idx + 0.5) * answer.Steps.Count / Math.Max(1, nonDiag.Count)) + 1, 1, answer.Steps.Count);
            }

            foreach (var meta in fallbackMetas)
            {
                int? step = IsDiagramLike(meta) || answer.Steps.Count == 0 ? null : nonDiagSteps.GetValueOrDefault(meta.ImageId);
                var caption = meta.Caption ?? $"{meta.DocumentName} (p. {meta.PageNumber})";
                result.Add(new ChatImageDto(meta.ImageId, urlFor(meta), caption, meta.DocumentName, meta.PageNumber, meta.SectionTitle, step));
            }
        }
        return result;
    }

    private async Task<string> GetSectionPassageAsync(ProjectChunk best, List<ProjectChunk>? allSqlChunks)
    {
        var source = allSqlChunks ?? await modules.GetSectionFamilyChunksAsync(best.ModuleId, best.DocumentName, Family(best));
        return SectionPassage(source, best);
    }

    private static ChatSourceDto Source(ProjectChunk c, Dictionary<int, double> scores) =>
        new(RagDocumentService.DocumentTitle(c.DocumentName), c.ModuleName, c.SectionTitle, c.StartPage, c.EndPage,
            scores.TryGetValue(c.ChunkId, out var s) ? s : 0.0);

    private static string? Pages(int? start, int? end) => start is null ? null : end is null || end == start ? $"p. {start}" : $"p. {start}–{end}";
    private static string Trunc(string s, int n) => s.Length <= n ? s : s[..n] + "…";

    private static Func<string?, string?, double> TitleBonus(List<ProjectChunk> chunks, string question, double weight)
    {
        var words = ProjectSearchMetaCache.TitleTerms(question);
        if (words.Count == 0 || weight <= 0) return (_, _) => 0;
        var titles = chunks.Select(c => (c.DocumentName, c.SectionTitle)).Distinct()
            .ToDictionary(
                t => t,
                t => ProjectSearchMetaCache.TitleTerms($"{(string.IsNullOrWhiteSpace(t.DocumentName) ? "" : Path.GetFileNameWithoutExtension(t.DocumentName))} {t.SectionTitle}").ToHashSet(StringComparer.Ordinal));
        var idf = words.ToDictionary(w => w, w => Math.Log((titles.Count + 1.0) / (titles.Values.Count(s => s.Contains(w)) + 0.5)));
        var total = idf.Values.Sum();
        if (total <= 0) return (_, _) => 0;
        var bonus = titles.ToDictionary(kv => kv.Key, kv => weight * words.Where(kv.Value.Contains).Sum(w => idf[w]) / total);
        return (docName, sectionTitle) => bonus.TryGetValue((docName, sectionTitle), out var b) ? b : 0;
    }

    private const int MaxPassageChars = 4000;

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

    private static string MergeOverlap(string text, string next)
    {
        for (var k = Math.Min(400, Math.Min(text.Length, next.Length)); k >= 20; k--)
            if (text.EndsWith(next[..k], StringComparison.Ordinal))
                return text + next[k..];
        return text + "\n" + next;
    }

    private static List<T> DeserializeOrEmpty<T>(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try { return JsonSerializer.Deserialize<List<T>>(json, JsonDefaults.Web) ?? []; }
        catch { return []; }
    }

    private static bool HasMockLexicalEvidence(string asked, ConversationAnchor anchor, IReadOnlyList<ProjectChunk> ranked)
    {
        var queryTerms = ProjectSearchMetaCache.TitleTerms(asked);
        if (queryTerms.Count == 0 && !string.IsNullOrWhiteSpace(anchor.ActiveModuleName))
            return true;
        if (queryTerms.Count < 3 && !string.IsNullOrWhiteSpace(anchor.LastValidUser))
            queryTerms = queryTerms.Concat(ProjectSearchMetaCache.TitleTerms(anchor.LastValidUser)).Distinct().ToList();
        if (queryTerms.Count == 0) return false;

        foreach (var chunk in ranked.Take(3))
        {
            var chunkTerms = ProjectSearchMetaCache.TitleTerms($"{chunk.ModuleName} {chunk.DocumentName} {chunk.SectionTitle} {chunk.ChunkText}")
                .ToHashSet(StringComparer.Ordinal);
            if (queryTerms.Any(qt => chunkTerms.Contains(qt) || chunkTerms.Any(ct => ct.Length >= 4 && qt.Length >= 4 && ct[..4] == qt[..4])))
                return true;
        }
        return false;
    }

    [GeneratedRegex(@"^(?:Step\s+\d+\s*[:.\-–]|\d+[.)])\s+(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex PassageStepLine();

    private static List<string> ExtractPassageSteps(string passage)
    {
        var steps = new List<string>();
        foreach (var raw in passage.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var m = PassageStepLine().Match(raw);
            if (!m.Success) continue;
            var body = m.Groups[1].Value.Trim();
            if (body.Length > 0) steps.Add(body);
            if (steps.Count >= 12) break;
        }
        return steps;
    }
}
