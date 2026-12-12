namespace Tars.Api.Models;

public sealed class GeminiOptions
{
    public const string Section = "Gemini";
    public string ApiKey { get; set; } = "";
    public bool MockGemini { get; set; }
    public string EmbeddingModel { get; set; } = "gemini-embedding-001";
    public int EmbeddingDimensions { get; set; } = 768;
    public string DefaultModel { get; set; } = "gemini-3.8-flash";
    public string[] FallbackModels { get; set; } = ["gemini-3.5-flash-lite", "gemini-3.6-flash"];
    public int RetryDelaySeconds { get; set; } = 10;
    public int RequestTimeoutSeconds { get; set; } = 90;

    /// BRD/SOP OCR: model for scanned/garbled PDF pages. Empty = DefaultModel or gemini-3.5-flash-lite.
    public string OcrModel { get; set; } = "gemini-3.5-flash-lite";
    /// Pages sent per OCR request as one mini-PDF.
    public int OcrPagesPerRequest { get; set; } = 4;
    /// Upper bound of OCR pages per upload, so one upload cannot exhaust the daily quota.
    public int MaxOcrPagesPerUpload { get; set; } = 40;
    /// Gemini inline limit is 20 MB; larger batches are split in half.
    public int OcrMaxBatchBytes { get; set; } = 15_000_000;

    /// Mock mode is used when explicitly enabled or when no API key is configured.
    public bool UseMock => MockGemini || string.IsNullOrWhiteSpace(ApiKey);
}

public sealed class KnowledgeOptions
{
    public const string Section = "Knowledge";
    public int TopK { get; set; } = 8;
    public double FollowUpPenalty { get; set; } = 0.05;
    public double TitleMatchWeight { get; set; } = 0.08;
    public double MinScore { get; set; } = 0.55;
    public double MinScoreMock { get; set; } = 0.12;
    public double CurrentModuleBoost { get; set; } = 0.05;
    public double ConversationTopicBoost { get; set; } = 0.08;
    public double AnchoredDocumentBoost { get; set; } = 0.03;
    public string AnswerModel { get; set; } = "";
    public int AnswerTimeoutSeconds { get; set; } = 30;
    public int RateLimitPerMinute { get; set; } = 30;
    public string OutOfScopeMessage { get; set; } =
        "This question cannot be answered from the uploaded documents for this project. " +
        "I only answer strictly from your indexed SOPs, BRDs, PRDs, and guides—never from guesswork or outside knowledge.";
    public string NoDocumentsMessage { get; set; } =
        "No documents have been indexed for this project yet. Upload a PDF, DOCX, Markdown, or TXT file in Knowledge Base to enable grounded answers.";
}

public sealed class AppOptions
{
    public const string Section = "App";
    public string ApiBaseUrl { get; set; } = "http://localhost:5055";
    public string FrontendBaseUrl { get; set; } = "http://localhost:4200";
    public string HmacSecret { get; set; } = "";
    public string[] AllowedCorsOrigins { get; set; } = [];

    public string Api => ApiBaseUrl.TrimEnd('/');
    public string Frontend => FrontendBaseUrl.TrimEnd('/');
}

public sealed class QdrantOptions
{
    public const string Section = "Qdrant";
    public bool Enabled { get; set; } = true;
    public string Url { get; set; } = "https://e82dd7b8-84e5-464d-ae27-effbfe886c02.ap-northeast-2-0.aws.cloud.qdrant.io";
    public string ApiKey { get; set; } = "";
    public string CollectionName { get; set; } = "tars_brd_chunks";
    public int TimeoutSeconds { get; set; } = 10;

    /// Resolves effective settings from DPAPI/user-secrets/configuration, falling back to QDRANT_* environment variables.
    public (bool Enabled, string Url, string ApiKey, string CollectionName, int TimeoutSeconds) Resolve(IConfiguration? cfg = null)
    {
        var ep = FirstNonEmpty(Environment.GetEnvironmentVariable("QDRANT_URL"), cfg?["Qdrant:Url"], Url)
            .Trim().TrimEnd('/');
        var key = FirstNonEmpty(cfg?["Qdrant:ApiKey"], Environment.GetEnvironmentVariable("QDRANT_API_KEY"), ApiKey)
            .Trim();
        var col = string.IsNullOrWhiteSpace(CollectionName) ? "tars_brd_chunks" : CollectionName.Trim();
        var timeout = TimeoutSeconds > 0 ? TimeoutSeconds : 10;
        return (Enabled, ep, key, col, timeout);
    }

    private static string FirstNonEmpty(params string?[] values)
    {
        foreach (var v in values)
            if (!string.IsNullOrWhiteSpace(v)) return v;
        return "";
    }
}
