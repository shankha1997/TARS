namespace Tars.Api.Models;

public sealed class GeminiOptions
{
    public const string Section = "Gemini";
    public string ApiKey { get; set; } = "";
    public bool MockGemini { get; set; }
    public string EmbeddingModel { get; set; } = "gemini-embedding-001";
    public int EmbeddingDimensions { get; set; } = 768;
    public string TriageModel { get; set; } = "gemini-3.8-flash";
    public string[] FallbackModels { get; set; } = [];
    public string EmailClassifierModel { get; set; } = "gemini-3.5-flash-lite";
    public int RetryDelaySeconds { get; set; } = 10;
    public int RequestTimeoutSeconds { get; set; } = 90;

    /// BRD OCR (5th AI touchpoint): model for scanned/garbled PDF pages. Empty = EmailClassifierModel (flash-lite).
    public string OcrModel { get; set; } = "";
    /// Pages sent per OCR request as one mini-PDF (Reader's batch size).
    public int OcrPagesPerRequest { get; set; } = 4;
    /// Upper bound of OCR pages per BRD upload, so one upload can't drain the daily quota.
    public int MaxOcrPagesPerUpload { get; set; } = 40;
    /// Gemini's inline limit is 20 MB; larger batches are split in half.
    public int OcrMaxBatchBytes { get; set; } = 15_000_000;

    /// Mock mode is used when explicitly enabled or when no API key is configured.
    public bool UseMock => MockGemini || string.IsNullOrWhiteSpace(ApiKey);
}

public sealed class MailOptions
{
    public const string Section = "Mail";
    public bool Enabled { get; set; }
    public string SmtpHost { get; set; } = "smtp.gmail.com";
    public int SmtpPort { get; set; } = 587;
    public string ImapHost { get; set; } = "imap.gmail.com";
    public int ImapPort { get; set; } = 993;
    public string AgentEmail { get; set; } = "";
    public string AppPassword { get; set; } = "";
    public int ImapPollIntervalSeconds { get; set; } = 15;
}

/// Process guide ("Ask a question" in the HRMS support window). Spec: docs/sdd/specs/process-guide.md.
public sealed class KnowledgeOptions
{
    public const string Section = "Knowledge";
    /// Excerpts sent to the answer model (8 since modules hold several documents — BRD + SOP; spec knowledge-accuracy.md AC-11).
    public int TopK { get; set; } = 8;
    /// Follow-ups: chunks are also scored against "previous question + this question"; that score is lowered by this much
    /// (on the scaled margin) so the question on its own wins when it is clear by itself.
    public double FollowUpPenalty { get; set; } = 0.05;
    /// Ranking bonus when the question's distinctive words appear in a chunk's section title (0 = off). Never used by the gate.
    public double TitleMatchWeight { get; set; } = 0.08;
    /// Best cosine similarity needed before the model is asked at all (Gemini embeddings). Below it = out of knowledge.
    public double MinScore { get; set; } = 0.55;
    /// Same gate for the local mock embeddings (hashed bag of words, so lexical overlap).
    public double MinScoreMock { get; set; } = 0.12;
    /// Added to chunks of the module the user is asking from.
    public double CurrentModuleBoost { get; set; } = 0.05;
    /// Added to chunks of the active conversation's anchored or explicitly named module.
    public double ConversationTopicBoost { get; set; } = 0.08;
    /// Added to chunks from documents already cited in the active conversation.
    public double AnchoredDocumentBoost { get; set; } = 0.03;
    /// Model for answers. Empty = Gemini:EmailClassifierModel (fast flash-lite), then TriageModel, then FallbackModels.
    public string AnswerModel { get; set; } = "";
    /// Longest wait for a generated answer; after it the best matching passage is returned instead.
    public int AnswerTimeoutSeconds { get; set; } = 25;
    public int RateLimitPerMinute { get; set; } = 20;
    public string OutOfScopeMessage { get; set; } =
        "That question is outside my knowledge. I can only help with HRMS processes described in the uploaded BRD/PRD documents. " +
        "Try asking about a process or a screen, for example \"How do I raise a Territory Requisition?\".";
    public string NoDocumentsMessage { get; set; } =
        "I can't answer questions yet: no BRD/PRD has been uploaded for this application. Please contact your HRMS support team.";
}

public sealed class AppOptions
{
    public const string Section = "App";
    public string ApiBaseUrl { get; set; } = "http://localhost:5055";
    public string FrontendBaseUrl { get; set; } = "http://localhost:4200";
    public string HmacSecret { get; set; } = "";
    public bool MaskAuthHeadersInCurl { get; set; }
    public string[] AllowedCorsOrigins { get; set; } = [];

    public string Api => ApiBaseUrl.TrimEnd('/');
    public string Frontend => FrontendBaseUrl.TrimEnd('/');
}

public sealed class QdrantOptions
{
    public const string Section = "Qdrant";
    public bool Enabled { get; set; }
    public string BaseUrl { get; set; } = "http://localhost:6333";
    public string ApiKey { get; set; } = "";
    public string CollectionName { get; set; } = "tars_brd_chunks";
    public int TimeoutSeconds { get; set; } = 10;
}
