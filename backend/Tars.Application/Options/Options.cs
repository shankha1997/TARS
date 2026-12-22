namespace Tars.Application.Options;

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

    /// <summary>BRD/SOP OCR: model for scanned/garbled PDF pages. Empty = DefaultModel or gemini-3.5-flash-lite.</summary>
    public string OcrModel { get; set; } = "gemini-3.5-flash-lite";
    /// <summary>Pages sent per OCR request as one mini-PDF.</summary>
    public int OcrPagesPerRequest { get; set; } = 4;
    /// <summary>Upper bound of OCR pages per upload, so one upload cannot exhaust the daily quota.</summary>
    public int MaxOcrPagesPerUpload { get; set; } = 40;
    /// <summary>Gemini inline limit is 20 MB; larger batches are split in half.</summary>
    public int OcrMaxBatchBytes { get; set; } = 15_000_000;

    /// <summary>Mock mode is used when explicitly enabled or when no API key is configured.</summary>
    public bool UseMock => MockGemini || string.IsNullOrWhiteSpace(ApiKey);
}

/// <summary>ElevenLabs text-to-speech for answer narration (spec answer-narration.md). Key from ELEVENLABS_API_KEY only.</summary>
public sealed class ElevenLabsOptions
{
    public const string Section = "ElevenLabs";
    public string ApiKey { get; set; } = "";
    /// <summary>Premade "George" voice (usable on the free plan via API; library voices such as "Rachel" are not). Override with ELEVENLABS_VOICE_ID.</summary>
    public string VoiceId { get; set; } = "JBFqnCBsd6RMkjVDRZzb";
    public string ModelId { get; set; } = "eleven_flash_v2_5";
    public string OutputFormat { get; set; } = "mp3_44100_128";
    public int TimeoutSeconds { get; set; } = 90;
    public int MaxCharacters { get; set; } = 5000;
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
    public int AnswerTimeoutSeconds { get; set; } = 60;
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
    /// <summary>Lets other machines use the studio routes, which have no login. Only for a trusted network.</summary>
    public bool AllowRemoteStudio { get; set; }

    public string Api => ApiBaseUrl.TrimEnd('/');
    public string Frontend => FrontendBaseUrl.TrimEnd('/');
}

public sealed class SupabaseOptions
{
    public const string Section = "Supabase";
    public string Url { get; set; } = "";
    public string ServiceRoleKey { get; set; } = "";
    public string PublishableKey { get; set; } = "";
    public string FilesBucket { get; set; } = "tars-files";
    public string ImagesBucket { get; set; } = "tars-images";
    public bool VectorEnabled { get; set; } = true;
    public int TimeoutSeconds { get; set; } = 30;

    private string? _savedUrl;
    private string? _savedKey;

    /// <summary>Connection saved in Setup; wins over .env. Nulls return to .env.</summary>
    public void UseConnection(string? url, string? serviceKey) => (_savedUrl, _savedKey) = (url, serviceKey);

    public string ResolvedUrl => FirstNonEmpty(_savedUrl, Environment.GetEnvironmentVariable("SUPABASE_URL"), Url).Trim().TrimEnd('/');
    public string ResolvedServiceKey => FirstNonEmpty(_savedKey, Environment.GetEnvironmentVariable("SUPABASE_SERVICE_ROLE_KEY"), ServiceRoleKey).Trim();
    public string ResolvedFilesBucket => FirstNonEmpty(Environment.GetEnvironmentVariable("SUPABASE_FILES_BUCKET"), FilesBucket, "tars-files").Trim();
    public string ResolvedImagesBucket => FirstNonEmpty(Environment.GetEnvironmentVariable("SUPABASE_IMAGES_BUCKET"), ImagesBucket, "tars-images").Trim();
    public bool HasStorageConfig => Uri.TryCreate(ResolvedUrl, UriKind.Absolute, out _) && !string.IsNullOrWhiteSpace(ResolvedServiceKey);

    private static string FirstNonEmpty(params string?[] values)
    {
        foreach (var v in values)
            if (!string.IsNullOrWhiteSpace(v)) return v;
        return "";
    }
}
