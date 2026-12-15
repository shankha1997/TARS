using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Tars.Application.DTOs.Chat;
using Tars.Application.DTOs.Documents;
using Tars.Application.DTOs.Settings;
using Tars.Application.DTOs.Vector;
using Tars.Application.Interfaces.Services;
using Tars.Application.Options;
using Tars.Application.Services;
using Tars.Domain.Catalog;
using Tars.Domain.Common;
using Tars.Domain.Entities;
using Tars.Domain.Enums;
using Tars.Domain.Exceptions;
using Tars.Infrastructure.DocumentProcessing.Brd;
using Tars.Infrastructure.External.Gemini;
using Tars.Infrastructure.External.Supabase;
using Tars.Infrastructure.Persistence;
using Tars.Infrastructure.Security;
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

    private static (ChatRagService.RankedCandidate? Gate, List<ChatRagService.RankedCandidate> Top) RunMockTurn(
        string question, List<KnowledgeTurnDto> history, ProjectModule backgroundScreen)
    {
        var opts = new KnowledgeOptions();
        var vocab = QuerySpelling.Vocabulary(Corpus.SelectMany(c => new[] { c.ModuleName, c.SectionTitle, c.ChunkText }));
        var moduleTerms = Modules.SelectMany(m => ProjectSearchMetaCache.TitleTerms(m.ModuleName)).ToHashSet(StringComparer.Ordinal);
        var asked = QuerySpelling.Correct(question, vocab);

        var anchor = ChatRagService.ResolveConversationAnchor(asked, history, Modules, Docs, opts.OutOfScopeMessage);
        var searchTexts = ChatRagService.BuildSearchTexts(asked, anchor, vocab, moduleTerms);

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
            return new ChatRagService.ScoredCandidate(c.ChunkId, c.ModuleId, c.ModuleName, c.DocumentName, c.SectionTitle, dims, raw, margin, raw0, margin0);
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
        return ChatRagService.RankCandidates(scored, opts, backgroundScreen.ModuleId, anchor, ProjectSearchMetaCache.TitleBonusFor(meta, asked, opts.TitleMatchWeight), asked);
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

        var anchor = ChatRagService.ResolveConversationAnchor("Who approves the head count requisition?", history, Modules, Docs);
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
        var anchor = new ChatRagService.ConversationAnchor(
            ExplicitModuleId: null,
            AnchoredModuleId: ClusterModule.ModuleId,
            ActiveModuleName: "Cluster Master",
            AnchoredDocuments: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Cluster Master - BRD.pdf" },
            LastValidUser: "What if no position is free?",
            IsExplicitSwitch: false);

        // 1. Multi-word off-topic query inflated only by follow-up history prefix (Margin=+0.15, StandaloneMargin=-0.25) -> stays Gated < 0
        var offTopicCandidates = new[]
        {
            new ChatRagService.ScoredCandidate(
                203, ClusterModule.ModuleId, "Cluster Master", "Cluster Master - BRD.pdf", "07 Depot setup check",
                768, RawCosine: 0.62, Margin: 0.15, StandaloneCosine: 0.44, StandaloneMargin: -0.25)
        };
        var (offTopicGate, _) = ChatRagService.RankCandidates(
            offTopicCandidates, opts, TerritoryModule.ModuleId, anchor, (_, _) => 0,
            "What is the weather forecast tomorrow in Mumbai?");
        Assert.NotNull(offTopicGate);
        Assert.True(offTopicGate!.Gated < 0);

        // 2. Near-gate miss (-0.06 <= -0.05) -> ConversationTopicBoost (+0.08) + AnchoredDocumentBoost (+0.03) cannot rescue Gated >= 0
        var nearMissCandidates = new[]
        {
            new ChatRagService.ScoredCandidate(
                203, ClusterModule.ModuleId, "Cluster Master", "Cluster Master - BRD.pdf", "07 Depot setup check",
                768, RawCosine: 0.523, Margin: -0.06, StandaloneCosine: 0.523, StandaloneMargin: -0.06)
        };
        var (nearMissGate, _) = ChatRagService.RankCandidates(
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

        var anchor = ChatRagService.ResolveConversationAnchor("give me the sop", history, Modules, Docs);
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

        var anchor = ChatRagService.ResolveConversationAnchor("How do I raise a territory requisition?", history, Modules, Docs);
        Assert.True(anchor.IsExplicitSwitch);
        Assert.Equal(TerritoryModule.ModuleId, anchor.ExplicitModuleId);
        Assert.Null(anchor.AnchoredModuleId);
        Assert.Empty(anchor.AnchoredDocuments);

        var vocab = QuerySpelling.Vocabulary(Corpus.SelectMany(c => new[] { c.ModuleName, c.SectionTitle, c.ChunkText }));
        var modTerms = Modules.SelectMany(m => ProjectSearchMetaCache.TitleTerms(m.ModuleName)).ToHashSet(StringComparer.Ordinal);
        var searchTexts = ChatRagService.BuildSearchTexts("How do I raise a territory requisition?", anchor, vocab, modTerms);
        Assert.Single(searchTexts);

        var (g, top) = RunMockTurn("How do I raise a territory requisition?", history, ClusterModule);
        Assert.NotNull(g);
        Assert.True(g!.Gated >= 0);
        Assert.Equal(TerritoryModule.ModuleId, top[0].ModuleId);
        Assert.Equal(101, top[0].ChunkId);
    }

    [Fact]
    public async Task VectorStore_parallel_module_query_prevents_large_rival_module_crowd_out()
    {
        var requests = new List<int?>();
        var vectorStore = new StubVectorStoreService((vectorName, projectId, moduleId, limit, hasGemini, docNames) =>
        {
            requests.Add(moduleId);
            // Simulate project-wide query crowded out by Territory Requisition chunks (score 0.72),
            // while module-filtered query (moduleId = 15) rescues Cluster Master chunks (score 0.71).
            return moduleId == ClusterModule.ModuleId
                ? [new VectorScoredPoint(203, 0.71, 2, 15, "Cluster Master", "Cluster Master - BRD.pdf", "07 Depot setup check and automatic head count requisition", "07 Depot setup check and automatic head count requisition", 2, 1, 1, true)]
                : [new VectorScoredPoint(102, 0.72, 2, 4, "Territory Requisition", "Territory Requisition - BRD.pdf", "11 Approval screen and review", "11 Approval screen and review", 1, 1, 1, true)];
        });

        var opts = new KnowledgeOptions();
        double Scaled(double cos, int dims) => (cos - opts.MinScore) / Math.Max(0.05, 1 - opts.MinScore);
        var anchor = new ChatRagService.ConversationAnchor(
            ExplicitModuleId: null,
            AnchoredModuleId: ClusterModule.ModuleId,
            ActiveModuleName: ClusterModule.ModuleName,
            AnchoredDocuments: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Cluster Master - BRD.pdf" },
            LastValidUser: "What if no position is free?",
            IsExplicitSwitch: false);

        var candidates = await ChatRagService.QueryVectorCandidatesAsync(
            vectorStore, projectId: 2, activeModuleId: anchor.ActiveModuleId,
            vectors: [[0.1f, 0.2f], [0.3f, 0.4f]],
            vectorName: "gemini", dims: 768, limit: 40, hasGemini: null,
            followUpPenalty: opts.FollowUpPenalty, scaled: Scaled, ct: CancellationToken.None);

        // Both project-wide (null moduleId) and anchored module (15) queries ran for q[0] and q[1] = 4 requests
        Assert.Equal(4, requests.Count);
        Assert.Equal(2, requests.Count(m => m == null));
        Assert.Equal(2, requests.Count(m => m == ClusterModule.ModuleId));

        var (gate, top) = ChatRagService.RankCandidates(candidates.Values, opts, TerritoryModule.ModuleId, anchor, (_, _) => 0);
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
        var locked = ChatRagService.StitchSectionFamily(excerpts, activeModuleId: 15, candidates);
        Assert.Equal(2, locked.Count);

        // Anchored to Territory Requisition (4), stitching proceeds within (4, Territory Requisition - SOP.pdf)
        var stitched = ChatRagService.StitchSectionFamily(excerpts, activeModuleId: 4, candidates);
        Assert.Equal(3, stitched.Count);

        // Single-chunk lead also stitches its remaining section family chunks (important when only chunk 1 ranked in top-K)
        var singleStitched = ChatRagService.StitchSectionFamily([excerpts[0]], activeModuleId: 4, candidates);
        Assert.Equal(3, singleStitched.Count);
    }

    [Fact]
    public void Container_module_elaborations_stay_anchored_to_active_doc_and_normalize_compounds()
    {
        var container = new ProjectModule { ModuleId = 1, ProjectId = 7, ModuleName = "Project Knowledge" };
        List<ProjectModule> singleModule = [container];
        List<DocumentMatcher.Doc> containerDocs =
        [
            new(1, "Project Knowledge", "Territory_Requisition_SOP_Depot_Admin.docx"),
            new(1, "Project Knowledge", "HEAD_COUNT_REQUISITION_MANUAL_SOP_Sub_Function_Head.docx"),
            new(1, "Project Knowledge", "HEAD_COUNT_REQUISITION_MANUAL_SOP_HR_SPOC_(Off-roll).docx"),
            new(1, "Project Knowledge", "SOP_Function_Head.pdf")
        ];

        List<ProjectChunk> containerCorpus =
        [
            new()
            {
                ChunkId = 1, ModuleId = 1, ModuleName = "Project Knowledge",
                DocumentName = "Territory_Requisition_SOP_Depot_Admin.docx", ChunkIndex = 0,
                SectionTitle = "01 Raise Territory Requisition",
                ChunkText = "Open Recruitment > Requisition (On role) > Territory Requisition and click Add New."
            },
            new()
            {
                ChunkId = 2, ModuleId = 1, ModuleName = "Project Knowledge",
                DocumentName = "HEAD_COUNT_REQUISITION_MANUAL_SOP_Sub_Function_Head.docx", ChunkIndex = 0,
                SectionTitle = "02 Off-role Head Count Requisition Workflow",
                ChunkText = "For off-role operations, HR SPOC (Off-roll) raises a manual head count requisition routed to Sub Function Head for review, edit, approve, or reject."
            },
            new()
            {
                ChunkId = 3, ModuleId = 1, ModuleName = "Project Knowledge",
                DocumentName = "HEAD_COUNT_REQUISITION_MANUAL_SOP_HR_SPOC_(Off-roll).docx", ChunkIndex = 1,
                SectionTitle = "03 Edit and Track Manual Requisition",
                ChunkText = "HR SPOC (Off-roll) can edit a manual head count requisition while its status is SUBMITTED; approval creates a position automatically."
            },
            new()
            {
                ChunkId = 4, ModuleId = 1, ModuleName = "Project Knowledge",
                DocumentName = "SOP_Function_Head.pdf", ChunkIndex = 0,
                SectionTitle = "05 Overview of Outside-Depot Transfers",
                ChunkText = "Detailed overview of outside-depot department transfers for on-role associates."
            }
        ];

        var vocab = QuerySpelling.Vocabulary(containerCorpus.SelectMany(c => new[] { c.SectionTitle, c.ChunkText }));
        Assert.Equal("Tell me about off-role operations", QuerySpelling.Correct("Tell me about offrole operations", vocab));

        // History spans two unrelated topics inside the same "Project Knowledge" container;
        // also uses extension-less DocumentTitle strings as saved in ChatMessages.SourcesJson.
        var history = new List<KnowledgeTurnDto>
        {
            new() { Role = "user", Text = "How to raise territory requisition?" },
            new()
            {
                Role = "assistant",
                Text = "Open Territory Requisition and click Add New.",
                ModuleName = "Project Knowledge",
                Documents = ["Territory_Requisition_SOP_Depot_Admin"]
            },
            new() { Role = "user", Text = "Tell me about offrole operations" },
            new()
            {
                Role = "assistant",
                Text = "HR SPOC (Off-roll) raises a manual head count requisition.",
                ModuleName = "Project Knowledge",
                Documents = ["HEAD_COUNT_REQUISITION_MANUAL_SOP_Sub_Function_Head"]
            },
            new() { Role = "user", Text = "Give me a detailed overview with images" },
            new()
            {
                Role = "assistant",
                Text = "The off-role manual head count requisition is reviewed by Sub Function Head.",
                ModuleName = "Project Knowledge",
                Documents = ["HEAD_COUNT_REQUISITION_MANUAL_SOP_Sub_Function_Head", "HEAD_COUNT_REQUISITION_MANUAL_SOP_HR_SPOC_(Off-roll)"]
            }
        };

        var asked = QuerySpelling.Correct("can you please elaborate?", vocab);
        var anchor = ChatRagService.ResolveConversationAnchor(asked, history, singleModule, containerDocs);
        Assert.False(anchor.IsExplicitSwitch);
        Assert.Equal("Tell me about offrole operations", anchor.LastValidUser);
        Assert.Contains("HEAD_COUNT_REQUISITION_MANUAL_SOP_Sub_Function_Head.docx", anchor.AnchoredDocuments);
        Assert.Contains("HEAD_COUNT_REQUISITION_MANUAL_SOP_HR_SPOC_(Off-roll).docx", anchor.AnchoredDocuments);
        Assert.DoesNotContain("Territory_Requisition_SOP_Depot_Admin.docx", anchor.AnchoredDocuments);

        var modTerms = ProjectSearchMetaCache.TitleTerms(container.ModuleName).ToHashSet(StringComparer.Ordinal);
        var searchTexts = ChatRagService.BuildSearchTexts(asked, anchor, vocab, modTerms);
        Assert.Equal(2, searchTexts.Count);
        Assert.DoesNotContain("Project Knowledge:", searchTexts[1], StringComparison.OrdinalIgnoreCase);

        // Even if an unrelated doc matches "detailed overview" on raw cosine, follow-up elaboration stays ranked on the off-role docs
        var opts = new KnowledgeOptions();
        var candidates = new[]
        {
            new ChatRagService.ScoredCandidate(4, 1, "Project Knowledge", "SOP_Function_Head.pdf", "05 Overview", 768, 0.62, 0.15, 0.62, 0.15),
            new ChatRagService.ScoredCandidate(2, 1, "Project Knowledge", "HEAD_COUNT_REQUISITION_MANUAL_SOP_Sub_Function_Head.docx", "02 Off-role Workflow", 768, 0.61, 0.13, 0.45, -0.22)
        };
        var (gate, top) = ChatRagService.RankCandidates(candidates, opts, null, anchor, (_, _) => 0, asked);
        Assert.NotNull(gate);
        Assert.True(gate!.Gated >= 0);
        Assert.Equal("HEAD_COUNT_REQUISITION_MANUAL_SOP_Sub_Function_Head.docx", top[0].DocumentName);

        // Truly off-topic query with >= 3 topic terms must still be rejected by strict gate
        var (oosGate, _) = ChatRagService.RankCandidates(
            [new ChatRagService.ScoredCandidate(2, 1, "Project Knowledge", "HEAD_COUNT_REQUISITION_MANUAL_SOP_Sub_Function_Head.docx", "02 Off-role Workflow", 768, 0.62, 0.15, 0.44, -0.25)],
            opts, null, anchor, (_, _) => 0, "Write a Python quicksort sorting tutorial");
        Assert.NotNull(oosGate);
        Assert.True(oosGate!.Gated < 0);
    }

    [Fact]
    public async Task VectorStore_queries_anchored_documents_when_provided()
    {
        var queriedDocs = new List<string?>();
        var vectorStore = new StubVectorStoreService((_, _, _, _, _, docNames) =>
        {
            queriedDocs.Add(docNames?.FirstOrDefault());
            return [];
        });

        await ChatRagService.QueryVectorCandidatesAsync(
            vectorStore, projectId: 7, activeModuleId: 1,
            vectors: [[0.1f], [0.2f]],
            vectorName: "gemini", dims: 768, limit: 40, hasGemini: true,
            followUpPenalty: 0.05, scaled: (c, _) => c - 0.55, ct: CancellationToken.None,
            documentName: null,
            anchoredDocuments: ["HEAD_COUNT_REQUISITION_MANUAL_SOP_Sub_Function_Head.docx"]);

        Assert.Contains("HEAD_COUNT_REQUISITION_MANUAL_SOP_Sub_Function_Head.docx", queriedDocs);
        Assert.Contains((string?)null, queriedDocs);
    }

    [Fact]
    public void Container_module_releases_narrow_anchor_when_self_contained_question_targets_unanchored_branch()
    {
        var container = new ProjectModule { ModuleId = 5, ProjectId = 3, ModuleName = "Project Knowledge" };
        var modules = new List<ProjectModule> { container };
        var docs = new List<DocumentMatcher.Doc>
        {
            new(5, "Project Knowledge", "Department_Transfer_Outside_Depot_SOP_Function_Head.docx"),
            new(5, "Project Knowledge", "Department_Transfer_Outside_Depot_SOP_HR_SPOC_OnRoll.docx"),
            new(5, "Project Knowledge", "Department_Transfer_Within_Depot_SOP_Depot_Admin.docx"),
            new(5, "Project Knowledge", "Department_Transfer_Within_Depot_SOP_Function_Head.docx")
        };
        var history = new List<KnowledgeTurnDto>
        {
            new() { Role = "user", Text = "Give me detailed repro steps for On Roll department transfer within or outside depot." },
            new()
            {
                Role = "assistant",
                Text = "HR SPOC (On-roll) initiates outside depot transfer and Function Head approves it.",
                ModuleName = "Project Knowledge",
                Documents =
                [
                    "Department_Transfer_Outside_Depot_SOP_Function_Head",
                    "Department_Transfer_Outside_Depot_SOP_HR_SPOC_OnRoll"
                ]
            }
        };

        var expandedAnchor = ChatRagService.ResolveConversationAnchor(
            "Give me detailed repro steps for On Roll department transfer within and outside depot.",
            history, modules, docs);
        Assert.False(expandedAnchor.IsExplicitSwitch);
        Assert.Empty(expandedAnchor.AnchoredDocuments);

        var sameBranchFollowUp = ChatRagService.ResolveConversationAnchor(
            "can you please elaborate?",
            history, modules, docs);
        Assert.NotEmpty(sameBranchFollowUp.AnchoredDocuments);
        Assert.Contains("Department_Transfer_Outside_Depot_SOP_Function_Head.docx", sameBranchFollowUp.AnchoredDocuments);
    }

    [Fact]
    public void New_topic_in_container_module_is_searched_without_the_previous_question()
    {
        var modules = new List<ProjectModule> { new() { ModuleId = 5, ProjectId = 3, ModuleName = "Project Knowledge" } };
        var docs = new List<DocumentMatcher.Doc>
        {
            new(5, "Project Knowledge", "Department_Transfer_Outside_Depot_SOP_HR_SPOC_OnRoll.docx"),
            new(5, "Project Knowledge", "Territory_Requisition_SOP_Depot_Admin.docx")
        };
        var history = new List<KnowledgeTurnDto>
        {
            new() { Role = "user", Text = "Give me detailed repro steps for On Roll department transfer within and outside depot." },
            new()
            {
                Role = "assistant", Text = "Open Administration and click Department Transfer.", ModuleName = "Project Knowledge",
                Documents = ["Department_Transfer_Outside_Depot_SOP_HR_SPOC_OnRoll"]
            }
        };
        var vocab = new Dictionary<string, int>();
        var terms = new HashSet<string>();

        const string newTopic = "Tell me in details about territory requisition for every user groups.";
        var switched = ChatRagService.ResolveConversationAnchor(newTopic, history, modules, docs);
        Assert.Equal([newTopic], ChatRagService.BuildSearchTexts(newTopic, switched, vocab, terms));

        const string followUp = "can you please elaborate?";
        var same = ChatRagService.ResolveConversationAnchor(followUp, history, modules, docs);
        Assert.Contains("department transfer", ChatRagService.BuildSearchTexts(followUp, same, vocab, terms)[1]);
    }

    [Fact]
    public async Task Every_role_document_of_one_process_contributes_its_steps()
    {
        var all = (
            from doc in Enumerable.Range(0, 7)
            from i in Enumerable.Range(0, 5)
            select new ProjectChunk
            {
                ChunkId = doc * 10 + i + 1, ModuleId = 5, ModuleName = "Project Knowledge", DocumentName = $"SOP_Role_{doc}.docx",
                ChunkIndex = i, SectionTitle = i switch { 0 => "How it works", 1 => "Your role", 2 => "Navigation", _ => "Steps" }, ChunkText = "text"
            }).ToList();
        var winners = all.Where(c => c.SectionTitle == "Navigation").ToList();

        // With every chunk passed in, the method needs none of the service's dependencies.
        var service = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(ChatRagService));
        var method = typeof(ChatRagService).GetMethod("WithSectionFamilyAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var excerpts = await (Task<List<ProjectChunk>>)method.Invoke(service, [3, winners, null, all, 10, true, CancellationToken.None, true])!;

        Assert.Equal(14, excerpts.Count(c => c.SectionTitle == "Steps"));
    }

    [Fact]
    public void ExpandComparativeQueries_splits_distinct_doc_branches_only()
    {
        var docs = new List<DocumentMatcher.Doc>
        {
            new(5, "Project Knowledge", "Department_Transfer_Outside_Depot_SOP_HR_SPOC_OnRoll.docx"),
            new(5, "Project Knowledge", "Department_Transfer_Within_Depot_SOP_Depot_Admin.docx")
        };

        var split = ChatRagService.ExpandComparativeQueries(
            "Give me detailed repro steps for On Roll department transfer within or outside depot.",
            docs);
        Assert.Equal(2, split.Count);
        Assert.Contains("within depot", split[0], StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("outside", split[0], StringComparison.OrdinalIgnoreCase);
        Assert.Contains("outside depot", split[1], StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("within", split[1], StringComparison.OrdinalIgnoreCase);

        var offTopic = ChatRagService.ExpandComparativeQueries("Write a Python or Java script.", docs);
        Assert.Empty(offTopic);
    }

    [Fact]
    public void RankCandidates_spreads_top_slots_across_distinct_relevant_documents_preserving_top_and_gate()
    {
        var opts = new KnowledgeOptions { TopK = 4 };
        var anchor = new ChatRagService.ConversationAnchor(null, 5, "Project Knowledge", new HashSet<string>(StringComparer.OrdinalIgnoreCase), null, false);
        var candidates = new[]
        {
            new ChatRagService.ScoredCandidate(1, 5, "Project Knowledge", "Outside_A.docx", "01 How it works", 768, 0.85, 0.30, 0.85, 0.30),
            new ChatRagService.ScoredCandidate(2, 5, "Project Knowledge", "Outside_A.docx", "02 Your role", 768, 0.84, 0.29, 0.84, 0.29),
            new ChatRagService.ScoredCandidate(3, 5, "Project Knowledge", "Outside_A.docx", "03 Navigation", 768, 0.83, 0.28, 0.83, 0.28),
            new ChatRagService.ScoredCandidate(4, 5, "Project Knowledge", "Outside_B.docx", "01 How it works", 768, 0.82, 0.27, 0.82, 0.27),
            new ChatRagService.ScoredCandidate(5, 5, "Project Knowledge", "Within_A.docx", "01 How it works", 768, 0.80, 0.25, 0.80, 0.25),
            new ChatRagService.ScoredCandidate(6, 5, "Project Knowledge", "Within_B.docx", "01 How it works", 768, 0.79, 0.24, 0.79, 0.24)
        };

        var (gate, top) = ChatRagService.RankCandidates(candidates, opts, null, anchor, (_, _) => 0, "within and outside transfer");
        Assert.NotNull(gate);
        Assert.Equal(1, gate!.ChunkId);
        Assert.Equal(1, top[0].ChunkId);

        var topKDocs = top.Take(opts.TopK).Select(c => c.DocumentName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains("Outside_A.docx", topKDocs);
        Assert.Contains("Outside_B.docx", topKDocs);
        Assert.Contains("Within_A.docx", topKDocs);
        Assert.Contains("Within_B.docx", topKDocs);
    }

    [Fact]
    public void RankCandidates_keeps_short_follow_up_on_the_conversation_documents()
    {
        var opts = new KnowledgeOptions { TopK = 4 };
        var anchored = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Territory_Requisition_SOP_RSM_SM.docx", "SOP_RSM_SM.pdf" };
        var anchor = new ChatRagService.ConversationAnchor(null, 5, "Project Knowledge", anchored, "What is territory requisition", false);
        var candidates = new[]
        {
            new ChatRagService.ScoredCandidate(1, 5, "Project Knowledge", "Head_Count_SOP_Sub_Function_Head.docx", "Approve", 768, 0.85, 0.30, 0.85, 0.30),
            new ChatRagService.ScoredCandidate(2, 5, "Project Knowledge", "Department_Transfer_Within_Depot_SOP_L1_Manager.docx", "Approve", 768, 0.84, 0.29, 0.84, 0.29),
            new ChatRagService.ScoredCandidate(3, 5, "Project Knowledge", "SOP_RSM_SM.pdf", "Approve", 768, 0.80, 0.25, 0.80, 0.25),
            new ChatRagService.ScoredCandidate(4, 5, "Project Knowledge", "Territory_Requisition_SOP_RSM_SM.docx", "Steps", 768, 0.78, 0.23, 0.78, 0.23)
        };

        var (_, top) = ChatRagService.RankCandidates(candidates, opts, null, anchor, (_, _) => 0, "How to approve.");
        Assert.All(top, c => Assert.Contains(c.DocumentName!, anchored));

        // Naming another document is a topic switch: other documents stay eligible.
        var (_, switched) = ChatRagService.RankCandidates(candidates, opts, null, anchor, (_, _) => 0, "And head count?");
        Assert.Contains(switched, c => c.DocumentName!.StartsWith("Head_Count", StringComparison.Ordinal));
    }

    [Fact]
    public async Task StreamJsonAsync_retries_fallback_model_when_first_stream_returns_truncated_json()
    {
        var requestedUrls = new List<string>();
        var handler = new StubHttpHandler((req, _) =>
        {
            var url = req.RequestUri?.ToString() ?? "";
            requestedUrls.Add(url);
            if (url.Contains("gemini-3.8-flash:", StringComparison.OrdinalIgnoreCase))
            {
                const string truncatedSse = "data: {\"candidates\":[{\"content\":{\"parts\":[{\"text\":\"{\\\"intent\\\":\\\"how_to\\\",\"}]},\"finishReason\":\"STOP\"}],\"usageMetadata\":{\"promptTokenCount\":100,\"candidatesTokenCount\":15,\"totalTokenCount\":115}}\n\n";
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(truncatedSse, Encoding.UTF8, "text/event-stream")
                };
            }

            const string validJson = "{\\\"intent\\\":\\\"how_to\\\",\\\"inScope\\\":true,\\\"answer\\\":\\\"Within and Outside Depot workflows documented.\\\",\\\"steps\\\":[\\\"Open Within Depot SOP\\\",\\\"Open Outside Depot SOP\\\"],\\\"images\\\":[],\\\"usedSources\\\":[1],\\\"documents\\\":[]}";
            var validSse = $"data: {{\"candidates\":[{{\"content\":{{\"parts\":[{{\"text\":\"{validJson}\"}}]}},\"finishReason\":\"STOP\"}}],\"usageMetadata\":{{\"promptTokenCount\":100,\"candidatesTokenCount\":40,\"totalTokenCount\":140}}}}\n\n";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(validSse, Encoding.UTF8, "text/event-stream")
            };
        });

        var gemini = new GeminiClientService(
            new SingleHttpFactory(new HttpClient(handler)),
            Options.Create(new GeminiOptions
            {
                ApiKey = "test-key",
                MockGemini = false,
                DefaultModel = "gemini-3.8-flash",
                FallbackModels = ["gemini-3.5-flash-lite", "gemini-3.6-flash"]
            }),
            NullLogger<GeminiClientService>.Instance);

        var restarted = false;
        var result = await gemini.AnswerFromDocumentsAsync(
            "HRMS",
            "Give me detailed repro steps for On Roll department transfer within and outside depot.",
            [],
            ["(Project Knowledge · Within Depot)\nSteps...", "(Project Knowledge · Outside Depot)\nSteps..."],
            "gemini-3.8-flash",
            AnalysisModes.Balanced,
            CancellationToken.None,
            ["Department_Transfer_Within_Depot_SOP_Depot_Admin.docx"],
            partial =>
            {
                if (partial.Restart) restarted = true;
                return Task.CompletedTask;
            });

        Assert.True(restarted);
        Assert.Equal("gemini-3.5-flash-lite", result.ModelUsed);
        Assert.True(result.InScope);
        Assert.Equal(2, result.Steps.Count);
        Assert.Contains(requestedUrls, u => u.Contains("gemini-3.8-flash:", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(requestedUrls, u => u.Contains("gemini-3.5-flash-lite:", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Answer_retries_once_when_every_model_is_busy_and_limits_thinking_where_supported(bool streaming)
    {
        var calls = new List<(string Url, string? Thinking)>();
        var handler = new StubHttpHandler((req, body) =>
        {
            calls.Add((req.RequestUri!.ToString(), JsonNode.Parse(body)?["generationConfig"]?["thinkingConfig"]?["thinkingLevel"]?.GetValue<string>()));
            if (calls.Count <= 3)
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("{}") };
            var answer = new JsonObject { ["intent"] = "information", ["inScope"] = true, ["answer"] = "Documented.", ["usedSources"] = new JsonArray(1) };
            var json = new JsonObject
            {
                ["candidates"] = new JsonArray(new JsonObject { ["content"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = answer.ToJsonString() }) } })
            }.ToJsonString();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(streaming ? $"data: {json}\n\n" : json) };
        });
        var gemini = new GeminiClientService(
            new SingleHttpFactory(new HttpClient(handler)),
            Options.Create(new GeminiOptions { ApiKey = "test-key", DefaultModel = "gemini-3.8-flash", FallbackModels = ["gemini-3.5-flash-lite"] }),
            NullLogger<GeminiClientService>.Instance);

        var result = await gemini.AnswerFromDocumentsAsync(
            "HRMS", "What is documented?", [], ["(Doc)\nText"], "gemini-2.5-flash", AnalysisModes.Balanced,
            onPartial: streaming ? _ => Task.CompletedTask : null);

        Assert.True(result.InScope);
        Assert.Equal(4, calls.Count);
        Assert.All(calls, c => Assert.Equal(c.Url.Contains("gemini-3.8-flash") ? "LOW" : null, c.Thinking));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Stalled_models_are_skipped_in_the_retry_and_in_the_next_question(bool streaming)
    {
        const string slow = "gemini-3.8-flash", fast = "gemini-3.5-flash-lite";
        UsageTrackingService.ClearCooldown(slow);
        var calls = new List<string>();
        var handler = new StubHttpHandler((req, _) =>
        {
            calls.Add(req.RequestUri!.ToString().Contains(slow) ? slow : fast);
            if (calls[^1] == slow) throw new TimeoutException("stalled");
            var answer = new JsonObject { ["inScope"] = true, ["answer"] = "Documented.", ["usedSources"] = new JsonArray(1) }.ToJsonString();
            if (calls.Count <= 3) answer = answer[..20]; // stream cut off mid-answer, twice
            var json = new JsonObject
            {
                ["candidates"] = new JsonArray(new JsonObject { ["content"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = answer }) } })
            }.ToJsonString();
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(streaming ? $"data: {json}\n\n" : json) };
        });
        var gemini = new GeminiClientService(
            new SingleHttpFactory(new HttpClient(handler)),
            Options.Create(new GeminiOptions { ApiKey = "test-key", DefaultModel = slow, FallbackModels = [fast] }),
            NullLogger<GeminiClientService>.Instance);
        Task<GuideAnswer> Ask() => gemini.AnswerFromDocumentsAsync(
            "HRMS", "What is documented?", [], ["(Doc)\nText"], slow, AnalysisModes.Balanced,
            onPartial: streaming ? _ => Task.CompletedTask : null);

        try
        {
            Assert.True((await Ask()).InScope);
            Assert.True((await Ask()).InScope);
            Assert.Equal([slow, fast, fast, fast, fast], calls);
        }
        finally
        {
            UsageTrackingService.ClearCooldown(slow);
        }
    }

    private sealed class StubHttpHandler(Func<HttpRequestMessage, string, HttpResponseMessage> fn) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct);
            return fn(request, body);
        }
    }

    private sealed class SingleHttpFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }

    private sealed class StubVectorStoreService(
        Func<string, int?, int?, int, bool?, IReadOnlyList<string>?, List<VectorScoredPoint>> queryFn) : IVectorStoreService
    {
        public bool IsEnabled => true;
        public bool IsConfigured => true;
        public string EndpointHost => "test.supabase.co";
        public Task<bool> IsConfiguredAsync(CancellationToken ct = default) => Task.FromResult(true);
        public Task<VectorVerifyResultDto> VerifyConnectivityAsync(CancellationToken ct = default) =>
            throw new NotImplementedException();
        public Task<(bool Connected, bool ExtensionEnabled, long RowCount, string? ErrorCategory, string? Message)> GetReadOnlyStatusAsync(CancellationToken ct = default) =>
            throw new NotImplementedException();
        public Task UpsertChunkVectorsAsync(IReadOnlyList<VectorChunkPoint> points, CancellationToken ct = default) =>
            Task.CompletedTask;
        public Task<List<VectorScoredPoint>> QueryAsync(float[] vector, string vectorName, int? projectId, int? moduleId, int limit, CancellationToken ct = default) =>
            Task.FromResult(queryFn(vectorName, projectId, moduleId, limit, null, null));
        public Task<List<VectorScoredPoint>> QueryAsync(float[] vector, string vectorName, int? projectId, int? moduleId, int limit, bool? hasGemini, CancellationToken ct = default) =>
            Task.FromResult(queryFn(vectorName, projectId, moduleId, limit, hasGemini, null));
        public Task<List<VectorScoredPoint>> QueryAsync(float[] vector, string vectorName, int? projectId, int? moduleId, int limit, bool? hasGemini, string? documentName, CancellationToken ct = default) =>
            Task.FromResult(queryFn(vectorName, projectId, moduleId, limit, hasGemini,
                string.IsNullOrWhiteSpace(documentName) ? null : [documentName]));
        public Task<List<VectorScoredPoint>> QueryAsync(float[] vector, string vectorName, int? projectId, int? moduleId, int limit, bool? hasGemini, IReadOnlyList<string>? documentNames, CancellationToken ct = default) =>
            Task.FromResult(queryFn(vectorName, projectId, moduleId, limit, hasGemini, documentNames));
        public Task<long> CountAsync(CancellationToken ct = default) => Task.FromResult(0L);
        public Task<Dictionary<int, float[]>> GetDocumentGeminiVectorsAsync(int moduleId, string documentName, CancellationToken ct = default) =>
            Task.FromResult(new Dictionary<int, float[]>());
        public (int HttpStatus, string ErrorCategory, string BlockedStep, string Message) DescribeFailure(Exception ex) =>
            (500, "Error", "Test", ex.Message);
    }
}
