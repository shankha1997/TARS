namespace Tars.Domain.Catalog;

public sealed record ModelTierLimits(int Rpm, int Rpd, int Tpm);

public sealed record ModelDefinition(
    string ModelId,
    string DisplayName,
    string RecommendedMode,
    string TierSummary,
    string Description,
    bool IsEmbedding,
    ModelTierLimits FreeLimits,
    ModelTierLimits PaidLimits);

public sealed record AnalysisModeProfile(
    string Mode,
    string Label,
    string DefaultModel,
    int TopK,
    int SectionFamilyMaxExtra,
    int MaxVisuals,
    int MaxOutputTokens,
    double StrictnessAdjustment,
    string PromptInstruction);

public static class AnalysisModes
{
    public const string Fast = "Fast";
    public const string Balanced = "Balanced";
    public const string Deep = "Deep";
    public const string StrictVisual = "StrictVisual";

    public static readonly IReadOnlyDictionary<string, AnalysisModeProfile> Profiles =
        new Dictionary<string, AnalysisModeProfile>(StringComparer.OrdinalIgnoreCase)
        {
            [Fast] = new(
                Mode: Fast,
                Label: "Fast",
                DefaultModel: "gemini-3.5-flash-lite",
                TopK: 6,
                SectionFamilyMaxExtra: 6,
                MaxVisuals: 4,
                MaxOutputTokens: 4096,
                StrictnessAdjustment: 0.0,
                PromptInstruction: "Be crisp, structured, and informative. Give an overview plus clear numbered steps preserving every required role, field name, status transition, and condition from the excerpts."),
            [Balanced] = new(
                Mode: Balanced,
                Label: "Balanced",
                DefaultModel: "gemini-3.8-flash",
                TopK: 8,
                SectionFamilyMaxExtra: 10,
                MaxVisuals: 6,
                MaxOutputTokens: 8192,
                StrictnessAdjustment: 0.0,
                PromptInstruction: "Synthesize thoroughly across all matching sections. Explain actors/roles, preconditions, approval flow, validation rules, and exact UI labels, always providing detailed numbered workflow steps and relevant visual figures when supported by the excerpts."),
            [Deep] = new(
                Mode: Deep,
                Label: "Deep",
                DefaultModel: "gemini-4-hydrogen",
                TopK: 12,
                SectionFamilyMaxExtra: 12,
                MaxVisuals: 8,
                MaxOutputTokens: 12288,
                StrictnessAdjustment: -0.02,
                PromptInstruction: "Perform an exhaustive cross-section synthesis across all retrieved excerpts. Document every role, workflow stage, branch, precondition, status transition, validation rule, edge case, and UI label in full detail alongside ordered steps and matching visual examples."),
            [StrictVisual] = new(
                Mode: StrictVisual,
                Label: "Precision & Visual",
                DefaultModel: "gemini-4-neon",
                TopK: 14,
                SectionFamilyMaxExtra: 12,
                MaxVisuals: 8,
                MaxOutputTokens: 12288,
                StrictnessAdjustment: 0.03,
                PromptInstruction: "Maximum precision mode. Quote exact field names, statuses, rules, thresholds, and screen labels verbatim from the excerpts in thorough detail. Pair every workflow stage with its matching diagram or UI screenshot whenever available.")
        };

    public static string Normalize(string? mode)
    {
        if (string.IsNullOrWhiteSpace(mode)) return Balanced;
        var m = mode.Trim();
        if (m.Equals("Precision", StringComparison.OrdinalIgnoreCase) || m.Equals("Strict", StringComparison.OrdinalIgnoreCase))
            return StrictVisual;
        return Profiles.TryGetValue(m, out var p) ? p.Mode : Balanced;
    }

    public static AnalysisModeProfile GetProfile(string? mode) => Profiles[Normalize(mode)];
}

/// <summary>"Auto" model choice: cheapest model that can answer the question well, skipping models that are cooling down or low on daily quota.</summary>
public static partial class AutoModelRouter
{
    public const string AutoId = "auto";
    public const string Lite = "gemini-3.5-flash-lite";
    public const string Flash = "gemini-3.8-flash";
    public const string FlashFallback = "gemini-3.6-flash";
    public const string Pro = "gemini-4-hydrogen";

    public enum Tier { Simple, Normal, Hard }

    public static bool IsAuto(string? modelId) =>
        string.Equals(modelId?.Trim(), AutoId, StringComparison.OrdinalIgnoreCase);

    // Question wording only (runs before retrieval): retrieval spreads every question over many documents, so doc/excerpt counts don't separate easy from hard.
    public static Tier Classify(string question, bool stepSeeking)
    {
        if (HardHint().IsMatch(question)) return Tier.Hard;

        var words = question.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        return stepSeeking || words > 12 || DetailHint().IsMatch(question) ? Tier.Normal : Tier.Simple;
    }

    /// <summary>Effort (retrieval depth) Auto uses for a tier.</summary>
    public static string EffortFor(Tier tier) => tier switch
    {
        Tier.Hard => AnalysisModes.Deep,
        Tier.Normal => AnalysisModes.Balanced,
        _ => AnalysisModes.Fast
    };

    /// <summary>Preferred model for the tier, else the next one in line that <paramref name="isAvailable"/> accepts; never returns null.</summary>
    public static string Pick(Tier tier, Func<string, bool> isAvailable)
    {
        string[] order = tier switch
        {
            Tier.Hard => [Pro, Flash, FlashFallback, Lite],
            Tier.Normal => [Flash, FlashFallback, Lite, Pro],
            _ => [Lite, Flash, FlashFallback]
        };
        return order.FirstOrDefault(isAvailable) ?? order[0];
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"\b(compar\w*|differen\w*|vs|versus|why|edge\s+cases?|exceptions?|all\s+(?:the\s+)?(?:conditions|rules|cases|scenarios|roles)|impact\w*|analy[sz]\w*|audit\w*|trade-?offs?|pros\s+and\s+cons)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex HardHint();

    [System.Text.RegularExpressions.GeneratedRegex(@"\b(detail\w*|elaborat\w*|explain\w*|overview|comprehensive|complete|full)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex DetailHint();
}

public static class QuotaTiers
{
    public const string Free = "Free";
    public const string Paid = "Paid";
    public const string Custom = "Custom";

    public static string Normalize(string? tier) => tier?.Trim().ToLowerInvariant() switch
    {
        "paid" => Paid,
        "custom" => Custom,
        _ => Free
    };
}

public static class ModelCatalog
{
    public static readonly IReadOnlyList<ModelDefinition> BuiltIn =
    [
        new("gemini-3.5-flash-lite", "Gemini 3.5 Flash-Lite", AnalysisModes.Fast, "Fast · High Quota",
            "Ultra-low latency model for direct Q&A, concise SOP steps, and OCR.", false,
            new(15, 1000, 250_000), new(4000, 100_000, 4_000_000)),
        new("gemini-3.8-flash", "Gemini 3.8 Flash", AnalysisModes.Balanced, "Balanced · Recommended",
            "Fast multi-document synthesis with strong numbered steps and image pairing.", false,
            new(10, 250, 250_000), new(2000, 50_000, 4_000_000)),
        new("gemini-3.6-flash", "Gemini 3.6 Flash", AnalysisModes.Balanced, "Balanced · Fallback",
            "Reliable fast flash fallback for steady multi-document grounding.", false,
            new(10, 250, 250_000), new(2000, 50_000, 4_000_000)),
        new("gemini-4-hydrogen", "Gemini 4 Hydrogen", AnalysisModes.Deep, "Deep Analysis",
            "Advanced reasoning across intricate BRDs, cross-section conditions, and workflows.", false,
            new(5, 100, 250_000), new(1000, 25_000, 4_000_000)),
        new("gemini-4-neon", "Gemini 4 Neon", AnalysisModes.StrictVisual, "Frontier · Precision",
            "High-precision synthesis for strict verification and complex visual SOPs.", false,
            new(2, 50, 125_000), new(500, 15_000, 2_000_000)),
        new("gemini-4-carbon", "Gemini 4 Carbon", AnalysisModes.StrictVisual, "Frontier · Deep Audit",
            "Maximum-depth precision model for multi-module policy and SOP compliance.", false,
            new(2, 50, 125_000), new(500, 15_000, 2_000_000)),
        new("gemini-embedding-001", "Gemini Embedding 001", AnalysisModes.Balanced, "Vector Embeddings (768-d)",
            "Generates 768-dimensional semantic retrieval vectors for Supabase pgvector & RAG.", true,
            new(100, 1000, 30_000), new(3000, 100_000, 1_000_000))
    ];

    public static ModelDefinition? Find(string modelId) =>
        BuiltIn.FirstOrDefault(m => string.Equals(m.ModelId, modelId, StringComparison.OrdinalIgnoreCase));

    public static ModelTierLimits LimitsFor(string modelId, string quotaTier, IReadOnlyDictionary<string, ModelTierLimits>? customLimits)
    {
        if (customLimits is not null && customLimits.TryGetValue(modelId, out var custom)
            && (custom.Rpm > 0 || custom.Rpd > 0 || custom.Tpm > 0))
            return custom;

        var tier = QuotaTiers.Normalize(quotaTier);
        var def = Find(modelId);
        if (def is not null)
            return tier == QuotaTiers.Paid ? def.PaidLimits : def.FreeLimits;

        return tier == QuotaTiers.Paid
            ? new(1000, 25_000, 2_000_000)
            : new(10, 250, 250_000);
    }

    public static string DisplayNameFor(string modelId) =>
        Find(modelId)?.DisplayName ?? modelId;

    public static string ModeForModel(string modelId, string fallbackMode)
    {
        var def = Find(modelId);
        return def is { IsEmbedding: false } ? def.RecommendedMode : AnalysisModes.Normalize(fallbackMode);
    }
}
