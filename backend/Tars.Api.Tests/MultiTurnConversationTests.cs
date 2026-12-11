using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Tars.Api.Models;
using Tars.Api.Services;

namespace Tars.Api.Tests;

public class MultiTurnConversationTests
{
    private static readonly ProjectModule TerritoryModule = new()
    {
        ModuleId = 4,
        ProjectId = 2,
        ModuleName = "Territory Requisition",
        RoutePattern = "/territory/requisition/territory-requisition"
    };

    private static readonly ProjectModule ClusterModule = new()
    {
        ModuleId = 15,
        ProjectId = 2,
        ModuleName = "Cluster Master",
        RoutePattern = "/masters/business/cluster"
    };

    private static readonly List<ProjectModule> Modules = [TerritoryModule, ClusterModule];

    private static readonly List<DocumentMatcher.Doc> Docs =
    [
        new(4, "Territory Requisition", "Territory Requisition - BRD.pdf"),
        new(4, "Territory Requisition", "Territory Requisition - SOP.pdf"),
        new(15, "Cluster Master", "Cluster Master - BRD.pdf"),
        new(15, "Cluster Master", "Cluster Master - SOP.pdf")
    ];

    private static readonly List<ProjectChunk> Corpus =
    [
        new()
        {
            ChunkId = 101, ModuleId = 4, ModuleName = "Territory Requisition",
            DocumentName = "Territory Requisition - SOP.pdf", ChunkIndex = 0,
            SectionTitle = "06 Procedure 2 — Raise a new territory requisition",
            ChunkText = "Open Territory Requisition and click Add New to raise a territory requisition for a region and depot."
        },
        new()
        {
            ChunkId = 102, ModuleId = 4, ModuleName = "Territory Requisition",
            DocumentName = "Territory Requisition - BRD.pdf", ChunkIndex = 1,
            SectionTitle = "11 Approval screen and review",
            ChunkText = "Territory requisition approval goes to RSM/SM first and then HO Business Head. Only SUBMITTED requisitions can be edited."
        },
        new()
        {
            ChunkId = 103, ModuleId = 4, ModuleName = "Territory Requisition",
            DocumentName = "Territory Requisition - SOP.pdf", ChunkIndex = 2,
            SectionTitle = "06 Procedure 2 — Raise a new territory requisition › Edit a request (only while SUBMITTED)",
            ChunkText = "You can edit a territory requisition only while its status is SUBMITTED before RSM/SM approval."
        },
        new()
        {
            ChunkId = 201, ModuleId = 15, ModuleName = "Cluster Master",
            DocumentName = "Cluster Master - SOP.pdf", ChunkIndex = 0,
            SectionTitle = "04 Procedure 2 — Create a cluster › A. Open the form",
            ChunkText = "Open Masters > Cluster Master and click Add Cluster to create a cluster and map stores."
        },
        new()
        {
            ChunkId = 202, ModuleId = 15, ModuleName = "Cluster Master",
            DocumentName = "Cluster Master - BRD.pdf", ChunkIndex = 1,
            SectionTitle = "06 Manpower types and store mapping rules",
            ChunkText = "If no position is free when creating a cluster, check the manpower type and store mapping; if no free position exists, an automatic head count requisition is raised."
        },
        new()
        {
            ChunkId = 203, ModuleId = 15, ModuleName = "Cluster Master",
            DocumentName = "Cluster Master - BRD.pdf", ChunkIndex = 2,
            SectionTitle = "07 Depot setup check and automatic head count requisition",
            ChunkText = "When no position is free, Cluster Master raises an automatic head count requisition which is approved by the Cluster HR Approver / Head Count Approver."
        },
        new()
        {
            ChunkId = 204, ModuleId = 15, ModuleName = "Cluster Master",
            DocumentName = "Cluster Master - SOP.pdf", ChunkIndex = 3,
            SectionTitle = "06 Procedure 4 — Edit a cluster",
            ChunkText = "To edit a cluster later, open Cluster Master, click Edit on the cluster row, update details or store mapping, and Save."
        }
    ];

    private static (KnowledgeService.RankedCandidate? Gate, List<KnowledgeService.RankedCandidate> Top) RunMockTurn(
        string question, List<KnowledgeTurnDto> history, ProjectModule backgroundScreen)
    {
        var opts = new KnowledgeOptions();
        var vocab = QuerySpelling.Vocabulary(Corpus.SelectMany(c => new[] { c.ModuleName, c.SectionTitle, c.ChunkText }));
        var moduleTerms = Modules.SelectMany(m => ProjectSearchMetaCache.TitleTerms(m.ModuleName)).ToHashSet(StringComparer.Ordinal);
        var asked = QuerySpelling.Correct(question, vocab);

        var anchor = KnowledgeService.ResolveConversationAnchor(asked, history, Modules, Docs, opts.OutOfScopeMessage);
        var searchTexts = KnowledgeService.BuildSearchTexts(asked, anchor, vocab, moduleTerms);

        const int dims = GeminiClientService.MockDimensions;
        double Scaled(double cos) => (cos - opts.MinScoreMock) / Math.Max(0.05, 1 - opts.MinScoreMock);
        var q = searchTexts.Select(GeminiClientService.MockEmbed).ToList();

        var scored = Corpus.Select(c =>
        {
            var vec = GeminiClientService.MockEmbed(RagDocumentService.Embeddable(c.SectionTitle, c.ChunkText));
            var raw0 = GeminiClientService.Cosine(q[0], vec);
            var margin0 = Scaled(raw0);
            var raw = raw0;
            var margin = margin0;
            if (q.Count > 1)
            {
                var rawFollow = GeminiClientService.Cosine(q[1], vec);
                var followMargin = Scaled(rawFollow) - opts.FollowUpPenalty;
                if (followMargin > margin) { raw = rawFollow; margin = followMargin; }
            }
            return new KnowledgeService.ScoredCandidate(c.ChunkId, c.ModuleId, c.ModuleName, c.DocumentName, c.SectionTitle, dims, raw, margin, raw0, margin0);
        });

        var sectionTitleTerms = Corpus.Select(c => (c.DocumentName, c.SectionTitle)).Distinct()
            .ToDictionary(t => t, t => ProjectSearchMetaCache.TitleTerms(t.SectionTitle).ToHashSet(StringComparer.Ordinal));
        var titleDf = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var terms in sectionTitleTerms.Values)
            foreach (var w in terms)
                titleDf[w] = titleDf.GetValueOrDefault(w) + 1;

        var meta = new ProjectSearchMeta
        {
            HasChunks = true,
            Vocabulary = vocab,
            Documents = Docs,
            ModuleTitleTerms = moduleTerms,
            TitleCount = sectionTitleTerms.Count,
            TitleDf = titleDf,
            SectionTitleTerms = sectionTitleTerms
        };
        return KnowledgeService.RankCandidates(scored, opts, backgroundScreen.ModuleId, anchor, ProjectSearchMetaCache.TitleBonusFor(meta, asked, opts.TitleMatchWeight), asked);
    }

    [Fact]
    public void Cross_module_four_turn_chat_from_territory_screen_stays_anchored_to_cluster_master()
    {
        var history = new List<KnowledgeTurnDto>();

        // Turn 1: "How do I create a cluster?" while sitting on Territory Requisition screen
        var (g1, top1) = RunMockTurn("How do I create a cluster?", history, TerritoryModule);
        Assert.NotNull(g1);
        Assert.True(g1!.Gated >= 0);
        Assert.Equal(ClusterModule.ModuleId, top1[0].ModuleId);
        history.Add(new KnowledgeTurnDto { Role = "user", Text = "How do I create a cluster?" });
        history.Add(new KnowledgeTurnDto
        {
            Role = "assistant",
            Text = "Open Masters > Cluster Master and click Add Cluster.",
            ModuleName = "Cluster Master",
            Documents = ["Cluster Master - SOP.pdf"]
        });

        // Turn 2: "What if no position is free?"
        var (g2, top2) = RunMockTurn("What if no position is free?", history, TerritoryModule);
        Assert.NotNull(g2);
        Assert.True(g2!.Gated >= 0);
        Assert.Equal(ClusterModule.ModuleId, top2[0].ModuleId);
        history.Add(new KnowledgeTurnDto { Role = "user", Text = "What if no position is free?" });
        history.Add(new KnowledgeTurnDto
        {
            Role = "assistant",
            Text = "An automatic head count requisition is raised.",
            ModuleName = "Cluster Master",
            Documents = ["Cluster Master - BRD.pdf"]
        });

        // Turn 3: "Who approves the head count requisition?" (must NOT snap to Territory Requisition!)
        var (g3, top3) = RunMockTurn("Who approves the head count requisition?", history, TerritoryModule);
        Assert.NotNull(g3);
        Assert.True(g3!.Gated >= 0);
        Assert.Equal(ClusterModule.ModuleId, top3[0].ModuleId);
        Assert.Equal(203, top3[0].ChunkId);
        history.Add(new KnowledgeTurnDto { Role = "user", Text = "Who approves the head count requisition?" });
        history.Add(new KnowledgeTurnDto
        {
            Role = "assistant",
            Text = "It is approved by the Cluster HR Approver / Head Count Approver.",
            ModuleName = "Cluster Master",
            Documents = ["Cluster Master - BRD.pdf"]
        });

        // Turn 4: "Can I edit it later?"
        var (g4, top4) = RunMockTurn("Can I edit it later?", history, TerritoryModule);
        Assert.NotNull(g4);
        Assert.True(g4!.Gated >= 0);
        Assert.Equal(ClusterModule.ModuleId, top4[0].ModuleId);
        // Must stay anchored to Cluster Master (never snap back to Territory Requisition's Edit chunk 103)
        var editClusterIdx = top4.FindIndex(c => c.ChunkId == 204);
        var editTerritoryIdx = top4.FindIndex(c => c.ChunkId == 103);
        Assert.True(editClusterIdx >= 0);
        Assert.True(editTerritoryIdx < 0 || editClusterIdx < editTerritoryIdx);
    }

    [Fact]
    public void Mid_chat_out_of_scope_and_filler_turns_do_not_break_anchor_or_bypass_gate()
    {
        var history = new List<KnowledgeTurnDto>
        {
            new() { Role = "user", Text = "How do I create a cluster?" },
            new() { Role = "assistant", Text = "Open Cluster Master.", ModuleName = "Cluster Master", Documents = ["Cluster Master - SOP.pdf"] },
            new() { Role = "user", Text = "What if no position is free?" },
            new() { Role = "assistant", Text = "An automatic head count requisition is raised.", ModuleName = "Cluster Master", Documents = ["Cluster Master - BRD.pdf"] },
            new() { Role = "user", Text = "hi" },
            new() { Role = "assistant", Text = "Outside knowledge", OutOfScope = true },
            new() { Role = "user", Text = "thanks" }
        };

        var anchor = KnowledgeService.ResolveConversationAnchor("Who approves the head count requisition?", history, Modules, Docs);
        Assert.Equal(ClusterModule.ModuleId, anchor.ActiveModuleId);
        Assert.Equal("What if no position is free?", anchor.LastValidUser);
        Assert.False(anchor.IsExplicitSwitch);

        var (g3, top3) = RunMockTurn("Who approves the head count requisition?", history, TerritoryModule);
        Assert.NotNull(g3);
        Assert.True(g3!.Gated >= 0);
        Assert.Equal(ClusterModule.ModuleId, top3[0].ModuleId);

        // Truly off-topic question while anchored must still be rejected by Gated < 0
        var (gOos, _) = RunMockTurn("Tell me about pizza pasta recipes and Italian cooking", history, TerritoryModule);
        Assert.NotNull(gOos);
        Assert.True(gOos!.Gated < 0);
    }

    [Fact]
    public void RankCandidates_strict_gate_prevents_anchor_or_followup_from_rescuing_off_topic_queries()
    {
        var opts = new KnowledgeOptions();
        var anchor = new KnowledgeService.ConversationAnchor(
            ExplicitModuleId: null,
            AnchoredModuleId: ClusterModule.ModuleId,
            ActiveModuleName: "Cluster Master",
            AnchoredDocuments: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Cluster Master - BRD.pdf" },
            LastValidUser: "What if no position is free?",
            IsExplicitSwitch: false);

        // 1. Multi-word off-topic query inflated only by follow-up history prefix (Margin=+0.15, StandaloneMargin=-0.25) -> stays Gated < 0
        var offTopicCandidates = new[]
        {
            new KnowledgeService.ScoredCandidate(
                203, ClusterModule.ModuleId, "Cluster Master", "Cluster Master - BRD.pdf", "07 Depot setup check",
                768, RawCosine: 0.62, Margin: 0.15, StandaloneCosine: 0.44, StandaloneMargin: -0.25)
        };
        var (offTopicGate, _) = KnowledgeService.RankCandidates(
            offTopicCandidates, opts, TerritoryModule.ModuleId, anchor, (_, _) => 0,
            "What is the weather forecast tomorrow in Mumbai?");
        Assert.NotNull(offTopicGate);
        Assert.True(offTopicGate!.Gated < 0);

        // 2. Near-gate miss (-0.06 <= -0.05) -> ConversationTopicBoost (+0.08) + AnchoredDocumentBoost (+0.03) cannot rescue Gated >= 0
        var nearMissCandidates = new[]
        {
            new KnowledgeService.ScoredCandidate(
                203, ClusterModule.ModuleId, "Cluster Master", "Cluster Master - BRD.pdf", "07 Depot setup check",
                768, RawCosine: 0.523, Margin: -0.06, StandaloneCosine: 0.523, StandaloneMargin: -0.06)
        };
        var (nearMissGate, _) = KnowledgeService.RankCandidates(
            nearMissCandidates, opts, TerritoryModule.ModuleId, anchor, (_, _) => 0,
            "Can I inspect logs?");
        Assert.NotNull(nearMissGate);
        Assert.True(nearMissGate!.Gated < 0);
    }

    [Fact]
    public void Contextual_sop_request_resolves_to_anchored_module_even_from_other_screen()
    {
        var history = new List<KnowledgeTurnDto>
        {
            new() { Role = "user", Text = "How do I create a cluster?" },
            new() { Role = "assistant", Text = "Open Cluster Master.", ModuleName = "Cluster Master", Documents = ["Cluster Master - BRD.pdf"] }
        };

        var anchor = KnowledgeService.ResolveConversationAnchor("give me the sop", history, Modules, Docs);
        Assert.Equal(ClusterModule.ModuleId, anchor.ActiveModuleId);

        var matches = DocumentMatcher.Match("give me the sop", Docs, "How do I create a cluster?", anchor.ActiveModuleId, anchor.AnchoredDocuments);
        var picked = Assert.Single(matches);
        Assert.Equal("Cluster Master - SOP.pdf", picked.FileName);
        Assert.Equal(ClusterModule.ModuleId, picked.ModuleId);
    }

    [Fact]
    public void Explicit_topic_switch_drops_previous_anchor_and_switches_module()
    {
        var history = new List<KnowledgeTurnDto>
        {
            new() { Role = "user", Text = "How do I create a cluster?" },
            new() { Role = "assistant", Text = "Open Cluster Master.", ModuleName = "Cluster Master", Documents = ["Cluster Master - SOP.pdf"] },
            new() { Role = "user", Text = "What if no position is free?" },
            new() { Role = "assistant", Text = "An automatic head count requisition is raised.", ModuleName = "Cluster Master", Documents = ["Cluster Master - BRD.pdf"] }
        };

        var anchor = KnowledgeService.ResolveConversationAnchor("How do I raise a territory requisition?", history, Modules, Docs);
        Assert.True(anchor.IsExplicitSwitch);
        Assert.Equal(TerritoryModule.ModuleId, anchor.ExplicitModuleId);
        Assert.Null(anchor.AnchoredModuleId);
        Assert.Empty(anchor.AnchoredDocuments);

        var vocab = QuerySpelling.Vocabulary(Corpus.SelectMany(c => new[] { c.ModuleName, c.SectionTitle, c.ChunkText }));
        var modTerms = Modules.SelectMany(m => ProjectSearchMetaCache.TitleTerms(m.ModuleName)).ToHashSet(StringComparer.Ordinal);
        var searchTexts = KnowledgeService.BuildSearchTexts("How do I raise a territory requisition?", anchor, vocab, modTerms);
        Assert.Single(searchTexts);

        var (g, top) = RunMockTurn("How do I raise a territory requisition?", history, ClusterModule);
        Assert.NotNull(g);
        Assert.True(g!.Gated >= 0);
        Assert.Equal(TerritoryModule.ModuleId, top[0].ModuleId);
        Assert.Equal(101, top[0].ChunkId);
    }

    [Fact]
    public async Task Qdrant_parallel_module_query_prevents_large_rival_module_crowd_out()
    {
        var requests = new List<(string? FilterJson, int? ModuleIdFilter)>();
        var handler = new StubHandler((req, body) =>
        {
            var json = JsonNode.Parse(body)!;
            var must = json["filter"]?["must"]?.AsArray();
            var modFilter = must?.FirstOrDefault(m => m?["key"]?.GetValue<string>() == "moduleId")?["match"]?["value"]?.GetValue<int>();
            requests.Add((body, modFilter));

            // Simulate project-wide query crowded out by 40 Territory Requisition chunks (score 0.72),
            // while module-filtered query (moduleId = 15) rescues Cluster Master chunks (score 0.71).
            var reply = modFilter == ClusterModule.ModuleId
                ? """
                  {
                    "result": {
                      "points": [
                        { "id": 203, "score": 0.71, "payload": { "projectId": 2, "moduleId": 15, "moduleName": "Cluster Master", "documentName": "Cluster Master - BRD.pdf", "sectionTitle": "07 Depot setup check and automatic head count requisition", "chunkIndex": 2 } }
                      ]
                    },
                    "status": "ok"
                  }
                  """
                : """
                  {
                    "result": {
                      "points": [
                        { "id": 102, "score": 0.72, "payload": { "projectId": 2, "moduleId": 4, "moduleName": "Territory Requisition", "documentName": "Territory Requisition - BRD.pdf", "sectionTitle": "11 Approval screen and review", "chunkIndex": 1 } }
                      ]
                    },
                    "status": "ok"
                  }
                  """;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(reply, Encoding.UTF8, "application/json") };
        });

        var client = new HttpClient(handler) { BaseAddress = new Uri("http://localhost:6333/") };
        var qdrant = new QdrantVectorService(
            new SingleFactory(client),
            Options.Create(new QdrantOptions { Enabled = true, CollectionName = "tars_brd_chunks" }),
            Options.Create(new GeminiOptions()),
            NullLogger<QdrantVectorService>.Instance);

        var opts = new KnowledgeOptions();
        double Scaled(double cos, int dims) => (cos - opts.MinScore) / Math.Max(0.05, 1 - opts.MinScore);
        var anchor = new KnowledgeService.ConversationAnchor(
            ExplicitModuleId: null,
            AnchoredModuleId: ClusterModule.ModuleId,
            ActiveModuleName: ClusterModule.ModuleName,
            AnchoredDocuments: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Cluster Master - BRD.pdf" },
            LastValidUser: "What if no position is free?",
            IsExplicitSwitch: false);

        var candidates = await KnowledgeService.QueryQdrantCandidatesAsync(
            qdrant, projectId: 2, activeModuleId: anchor.ActiveModuleId,
            vectors: [[0.1f, 0.2f], [0.3f, 0.4f]],
            vectorName: "gemini", dims: 768, limit: 40, hasGemini: null,
            followUpPenalty: opts.FollowUpPenalty, scaled: Scaled, ct: CancellationToken.None);

        // Both project-wide (null moduleId) and anchored module (15) queries ran for q[0] and q[1] = 4 requests
        Assert.Equal(4, requests.Count);
        Assert.Equal(2, requests.Count(r => r.ModuleIdFilter == null));
        Assert.Equal(2, requests.Count(r => r.ModuleIdFilter == ClusterModule.ModuleId));

        var (gate, top) = KnowledgeService.RankCandidates(candidates.Values, opts, TerritoryModule.ModuleId, anchor, (_, _) => 0);
        Assert.NotNull(gate);
        Assert.True(gate!.Gated >= 0);
        Assert.Equal(ClusterModule.ModuleId, top[0].ModuleId);
        Assert.Equal(203, top[0].ChunkId);
    }

    [Fact]
    public void StitchSectionFamily_does_not_expand_rival_module_chunks()
    {
        var excerpts = new List<ProjectChunk>
        {
            new() { ChunkId = 101, ModuleId = 4, ModuleName = "Territory Requisition", DocumentName = "Territory Requisition - SOP.pdf", SectionTitle = "06 Procedure 2 › A. Open" },
            new() { ChunkId = 102, ModuleId = 4, ModuleName = "Territory Requisition", DocumentName = "Territory Requisition - SOP.pdf", SectionTitle = "06 Procedure 2 › B. Details" }
        };
        var candidates = new List<ProjectChunk>
        {
            excerpts[0],
            excerpts[1],
            new() { ChunkId = 103, ModuleId = 4, ModuleName = "Territory Requisition", DocumentName = "Territory Requisition - SOP.pdf", SectionTitle = "06 Procedure 2 › C. Save" }
        };

        // Anchored to Cluster Master (15), so Territory Requisition (4) lead must not stitch sibling chunks
        var locked = KnowledgeService.StitchSectionFamily(excerpts, activeModuleId: 15, candidates);
        Assert.Equal(2, locked.Count);

        // Anchored to Territory Requisition (4), stitching proceeds within (4, Territory Requisition - SOP.pdf)
        var stitched = KnowledgeService.StitchSectionFamily(excerpts, activeModuleId: 4, candidates);
        Assert.Equal(3, stitched.Count);
    }

    private sealed class StubHandler(Func<HttpRequestMessage, string, HttpResponseMessage> fn) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            return fn(request, body);
        }
    }

    private sealed class SingleFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }
}
