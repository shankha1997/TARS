using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tars.Api.Models;

public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
}

// ---------------- Teams ----------------
public sealed class TeamUpsertDto
{
    [StringLength(150)] public string? TeamName { get; set; }
    [Required, StringLength(150)] public string LeadName { get; set; } = "";
    [Required, EmailAddress, StringLength(255)] public string LeadEmail { get; set; } = "";
}

public sealed class MemberCreateDto
{
    [Required, StringLength(150)] public string MemberName { get; set; } = "";
    [Required, EmailAddress, StringLength(255)] public string Email { get; set; } = "";
    [StringLength(100)] public string? Role { get; set; }
}

// ---------------- Projects ----------------
public sealed class ProjectUpsertDto
{
    [Required, StringLength(50), RegularExpression(@"^[A-Za-z0-9_\-]+$", ErrorMessage = "Project code may contain letters, digits, '-' and '_' only.")]
    public string ProjectCode { get; set; } = "";
    [Required, StringLength(200)] public string ProjectName { get; set; } = "";
    [Required, Url, StringLength(500)] public string BaseUrl { get; set; } = "";
    [StringLength(500)] public string? LoginUrl { get; set; }
    [StringLength(200)] public string? TestUsername { get; set; }
    /// Write-only. Blank on update keeps the stored password.
    [StringLength(200)] public string? TestPassword { get; set; }
    public bool ClearPassword { get; set; }
    [StringLength(500)] public string? AuthStorageStatePath { get; set; }
    public int? TeamId { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class ProjectDto
{
    public int ProjectId { get; set; }
    public string ProjectCode { get; set; } = "";
    public string ProjectName { get; set; } = "";
    public string BaseUrl { get; set; } = "";
    public string? LoginUrl { get; set; }
    public string? TestUsername { get; set; }
    public bool HasPassword { get; set; }
    public string? AuthStorageStatePath { get; set; }
    public string EffectiveAuthStatePath { get; set; } = "";
    public bool AuthStateExists { get; set; }
    public int? TeamId { get; set; }
    public string? TeamName { get; set; }
    public string? LeadName { get; set; }
    public bool IsActive { get; set; }
    public int ModuleCount { get; set; }
    public int TicketCount { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

// ---------------- Modules / RAG ----------------
public sealed class ModuleUpsertDto
{
    [Required, StringLength(200)] public string ModuleName { get; set; } = "";
    [Required, StringLength(300)] public string RoutePattern { get; set; } = "";
}

public sealed record ChunkDto(int ChunkId, int ChunkIndex, string? SectionTitle, string ChunkText, int WordCount, int? StartPage, int? EndPage, string? DocumentName);

/// One document indexed for a module (a module can hold its BRD, SOP, PRD…; spec knowledge-accuracy.md).
/// Pages, OCR pages, embedding mode and time come from the document's latest indexed upload.
public sealed class ModuleDocumentDto
{
    [JsonIgnore] public int ModuleId { get; set; }
    public string? FileName { get; set; }
    public int ChunkCount { get; set; }
    public int? PageCount { get; set; }
    public int? OcrPages { get; set; }
    public string? EmbeddingMode { get; set; }
    public DateTime? UploadedAt { get; set; }
    /// The original file is stored, so the help assistant can hand it out (uploads before 2026-11-30 need a re-upload).
    public bool HasFile { get; set; }
}
public sealed record BrdUploadResultDto(int ModuleId, string FileName, int ChunkCount, string EmbeddingMode, DateTime UploadedAt,
    int PageCount, int OcrPages, int SkippedPages, IReadOnlyList<string> Warnings, int ImagesExtracted = 0);

public sealed record ReindexDocumentsResultDto(int ReindexedDocuments, int TotalChunks, int TotalImages, IReadOnlyList<string> Warnings);

/// One row of the BRD/PRD upload log (Modules & BRDs → Upload history).
public sealed class BrdUploadLogDto
{
    public int UploadId { get; set; }
    public int ModuleId { get; set; }
    public string ModuleName { get; set; } = "";
    public string FileName { get; set; } = "";
    public long? FileSizeBytes { get; set; }
    public string Status { get; set; } = "";
    public string? Error { get; set; }
    public int? PageCount { get; set; }
    public int? OcrPages { get; set; }
    public int? SkippedPages { get; set; }
    public int? ChunkCount { get; set; }
    public string? EmbeddingMode { get; set; }
    [JsonIgnore] public string? WarningsJson { get; set; }
    public List<string> Warnings { get; set; } = new();
    public DateTime UploadedAt { get; set; }
    /// Latest indexed upload of this file in its module, and its chunks are in use.
    public bool IsCurrent { get; set; }
    /// A newer indexed upload of the same file exists (not current, not removed).
    public bool IsReplaced { get; set; }
}

// ---------------- HRMS intake ----------------
public sealed class RecentApiCallDto
{
    public string? Url { get; set; }
    public string? Method { get; set; }
    public int? Status { get; set; }
    public string? Curl { get; set; }
    public string? ResponsePreview { get; set; }
    public string? Timestamp { get; set; }
    [JsonIgnore] public bool Ok => Status is >= 200 and < 300;
}

public sealed class HrmsIssueDto
{
    [Required, StringLength(50)] public string ProjectCode { get; set; } = "";
    [StringLength(200)] public string? ModuleName { get; set; }
    [StringLength(500)] public string? RoutePath { get; set; }
    [StringLength(1000)] public string? PageUrl { get; set; }
    [Required, StringLength(8000, MinimumLength = 5)] public string Description { get; set; } = "";
    [StringLength(255)] public string? ReporterEmail { get; set; }
    [StringLength(100)] public string? ReporterRole { get; set; }
    public string? ScreenshotBase64 { get; set; }
    public List<string>? ConsoleErrors { get; set; }
    public List<RecentApiCallDto>? RecentApiCalls { get; set; }
    /// Reporter's HRMS JWT (optionally prefixed with "Bearer "). Encrypted at rest, used only for read-only reproduction.
    [StringLength(16000)] public string? AuthToken { get; set; }
    /// Storage key the HRMS reads its token from (e.g. "token", "access_token").
    [StringLength(200)] public string? AuthTokenStorageKey { get; set; }
    /// localStorage | sessionStorage | header (header = inject only as Authorization on API calls).
    [StringLength(20)] public string? AuthTokenStorage { get; set; }
    /// Optional copy of the HRMS web storage (user profile, menus, token…) so the SPA boots exactly as for the reporter.
    public StorageSnapshotDto? AuthStorageSnapshot { get; set; }
    /// Where the report was made: screen title/breadcrumb and open dialogs (titles only, no form values).
    public PageContextDto? PageContext { get; set; }
    /// The reporter's recorded steps before the report, oldest first (spec user-journey-and-full-storage). Values masked by the widget.
    public List<JourneyEventDto>? UserJourney { get; set; }
}

/// One recorded step of the reporter's session: navigate | click | input | select | dialog | api | error | toast.
public sealed class JourneyEventDto
{
    public static readonly string[] Types = ["navigate", "click", "input", "select", "dialog", "api", "error", "toast"];
    public const int MaxEvents = 60;

    public string? At { get; set; }
    public string? Type { get; set; }
    /// Path the user was on when the step happened.
    public string? Route { get; set; }
    /// Visible text of the control / dialog title / toast or error text.
    public string? Label { get; set; }
    /// Most robust CSS selector the widget could build (id, formcontrolname, name, aria-label, :has-text).
    public string? Selector { get; set; }
    public string? Tag { get; set; }
    /// Selected option / checked state / date / search text; other typed text arrives as "[typed N chars]".
    public string? Value { get; set; }
    public string? Method { get; set; }
    public string? Url { get; set; }
    public int? Status { get; set; }
    /// Title of the dialog the step happened in, if any.
    public string? Dialog { get; set; }

    private static readonly System.Text.RegularExpressions.Regex JwtRx =
        new(@"eyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]*", System.Text.RegularExpressions.RegexOptions.Compiled);

    /// Trimmed, size-capped copy (≤ 60 events, oldest first). Unknown types dropped; JWT-looking text masked.
    public static List<JourneyEventDto>? Sanitize(IEnumerable<JourneyEventDto?>? events)
    {
        if (events is null) return null;
        static string? Cut(string? s, int n)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            var v = JwtRx.Replace(s.Trim(), "***jwt***");
            return v.Length <= n ? v : v[..n] + "…";
        }
        var list = events.Where(e => e != null && Types.Contains(e.Type?.Trim().ToLowerInvariant())).TakeLast(MaxEvents)
            .Select(e => new JourneyEventDto
            {
                At = Cut(e!.At, 40), Type = e.Type!.Trim().ToLowerInvariant(), Route = Cut(e.Route, 500), Label = Cut(e.Label, 200),
                Selector = Cut(e.Selector, 400), Tag = Cut(e.Tag, 30), Value = Cut(e.Value, 200), Method = Cut(e.Method, 10)?.ToUpperInvariant(),
                Url = Cut(e.Url, 1000), Status = e.Status, Dialog = Cut(e.Dialog, 200)
            }).ToList();
        return list.Count == 0 ? null : list;
    }
}

public sealed class PageContextDto
{
    public string? ScreenTitle { get; set; }
    public List<string>? Breadcrumb { get; set; }
    public List<DialogContextDto>? Dialogs { get; set; }

    /// Size-capped copy with trimmed strings; null when there is nothing useful.
    public PageContextDto? Sanitized()
    {
        static string? Cut(string? s, int n) => string.IsNullOrWhiteSpace(s) ? null : (s.Trim().Length <= n ? s.Trim() : s.Trim()[..n]);
        var copy = new PageContextDto
        {
            ScreenTitle = Cut(ScreenTitle, 200),
            Breadcrumb = Breadcrumb?.Select(b => Cut(b, 100)).Where(b => b != null).Take(10).Select(b => b!).ToList(),
            Dialogs = Dialogs?.Where(d => d != null && !string.IsNullOrWhiteSpace(d.Title)).TakeLast(5)
                .Select(d => new DialogContextDto { Title = Cut(d.Title, 200), Component = Cut(d.Component, 150), OpenedFrom = Cut(d.OpenedFrom, 500), OpenedBy = Cut(d.OpenedBy, 100) }).ToList()
        };
        if (copy.Breadcrumb is { Count: 0 }) copy.Breadcrumb = null;
        if (copy.Dialogs is { Count: 0 }) copy.Dialogs = null;
        return copy.ScreenTitle is null && copy.Breadcrumb is null && copy.Dialogs is null ? null : copy;
    }
}

public sealed class DialogContextDto
{
    public string? Title { get; set; }
    public string? Component { get; set; }
    public string? OpenedFrom { get; set; }
    /// Visible text of the control that opened the dialog (e.g. "+ Add New"), so the reproduction can open it the same way.
    public string? OpenedBy { get; set; }
}

public sealed class StorageSnapshotDto
{
    public Dictionary<string, string>? LocalStorage { get; set; }
    public Dictionary<string, string>? SessionStorage { get; set; }
}

public sealed record HrmsIssueAcceptedDto(int TicketId, string TicketCode, string Status, string TrackingUrl);
public sealed record HrmsModuleDto(string ModuleName, string RoutePattern);

// ---------------- Tickets ----------------
public sealed class TicketSummaryDto
{
    public int TicketId { get; set; }
    public string TicketCode { get; set; } = "";
    public int ProjectId { get; set; }
    public string ProjectCode { get; set; } = "";
    public string? ModuleName { get; set; }
    public string? RoutePath { get; set; }
    public string Description { get; set; } = "";
    public string? ReporterEmail { get; set; }
    public string? TriageType { get; set; }
    public string? ActionType { get; set; }
    public string Status { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class TicketDetailDto
{
    public SupportTicket Ticket { get; set; } = new();
    public string ProjectCode { get; set; } = "";
    public string ProjectName { get; set; } = "";
    public string? ProjectBaseUrl { get; set; }
    public string? ModuleRoutePattern { get; set; }
    public Team? Team { get; set; }
    public string? UserScreenshotUrl { get; set; }
    public int? CapturedHttpStatus { get; set; }
    public List<ReproStep> ReproSteps { get; set; } = new();
    public List<string> ConsoleErrors { get; set; } = new();
    public List<RecentApiCallDto> RecentApiCalls { get; set; } = new();
    public List<JourneyEventDto> UserJourney { get; set; } = new();
    public List<VerificationRunDto> Runs { get; set; } = new();
    public string DevVerifyUrl { get; set; } = "";
    /// True while an encrypted reporter session is stored (never exposes the token itself).
    public bool HasReporterToken { get; set; }
    public bool ReporterTokenUsable { get; set; }
}

public sealed class VerificationRunDto
{
    public int RunId { get; set; }
    public string RunType { get; set; } = "";
    public bool Passed { get; set; }
    public string? Summary { get; set; }
    public string? ConsoleErrors { get; set; }
    public string? ApiCurl { get; set; }
    public string? ResponsePreview { get; set; }
    public int? HttpStatus { get; set; }
    public string? ScreenshotUrl { get; set; }
    public DateTime ExecutedAt { get; set; }
    /// What each replay step did, with its own screenshot (spec targeted-reproduction.md AC-4/AC-5).
    public List<RunStepDto> Steps { get; set; } = new();
}

/// One replay step: outcome is passed | failed | skipped | blocked (a write control TARS refused to press).
public sealed record RunStepDto(int Index, string Action, string? Target, string Outcome, string? Note, int DurationMs, string? ScreenshotUrl);

public sealed class DevConfirmDto
{
    [Required, EmailAddress] public string DevEmail { get; set; } = "";
    public bool IsFixed { get; set; }
    /// "fixed" (ask the reporter to confirm) or "notBug" (close: access, setup, data, usage). Empty = isFixed decides (spec dev-not-a-bug.md).
    [RegularExpression("^(fixed|notBug)?$", ErrorMessage = "Outcome must be 'fixed' or 'notBug'.")] public string? Outcome { get; set; }
    [Required, StringLength(300, MinimumLength = 5)] public string FixNote { get; set; } = "";
}

/// Support records the reporter's answer on the ticket page (spec write-bug-confirmation-order AC-4).
public sealed class ReporterConfirmDto
{
    [Required, RegularExpression("^(fixed|broken)$", ErrorMessage = "Outcome must be 'fixed' or 'broken'.")] public string Outcome { get; set; } = "";
    [Required, StringLength(200, MinimumLength = 3)] public string RecordedBy { get; set; } = "";
    [Required, StringLength(300, MinimumLength = 5)] public string Note { get; set; } = "";
}

public sealed class SimulateReplyDto
{
    [StringLength(255)] public string? SenderEmail { get; set; }
    [Required, StringLength(4000, MinimumLength = 2)] public string ReplyText { get; set; } = "";
}

public sealed record SimulateReplyResultDto(string TicketCode, string Classification, string Status);

public sealed class DashboardSummaryDto
{
    public int Teams { get; set; }
    public int TeamMembers { get; set; }
    public int Projects { get; set; }
    public int Modules { get; set; }
    public int ModulesWithBrd { get; set; }
    public int Tickets { get; set; }
    public int OpenTickets { get; set; }
    public Dictionary<string, int> TicketsByStatus { get; set; } = new();
    public bool MockGemini { get; set; }
    public bool MailEnabled { get; set; }
}

// ---------------- AI / workflow ----------------
public sealed record ReproStep(string Action, string? Selector = null, string? Value = null, string? Url = null);

public sealed class TriageResult
{
    public string TriageType { get; set; } = TriageTypes.Bug;
    public string ActionType { get; set; } = TriageTypes.ReadOnly;
    public string? ViolatedBrdRule { get; set; }
    public string? UserExplanation { get; set; }
    public List<ReproStep> ReproSteps { get; set; } = new();
    /// Not from the model: true when the offline rules triaged the ticket (mock mode or every model failed),
    /// so an attached screenshot was not read.
    [System.Text.Json.Serialization.JsonIgnore] public bool Offline { get; set; }
}

/// Decrypted reporter session handed to the Playwright runner. AllowedHosts limits where the token may be sent.
/// HeaderName/HeaderPrefix mirror how the HRMS itself sends the token (e.g. "AuthToken" + "" or "Authorization" + "Bearer ").
public sealed record ReporterSession(string Token, string? StorageKey, string Storage, IReadOnlySet<string> AllowedHosts, DateTime? ExpiresAt,
                                     string HeaderName = "Authorization", string HeaderPrefix = "Bearer ",
                                     IReadOnlyDictionary<string, string>? LocalStorage = null, IReadOnlyDictionary<string, string>? SessionStorage = null);

public sealed record TicketJob(string TicketCode, string JobType);
public static class JobTypes { public const string InitialTriage = "InitialTriage"; public const string Retest = "Retest"; public const string Rerun = "Rerun"; }
public sealed record IncomingReply(string From, string Subject, string? InReplyTo, string References, string Text);

// ===================== Process guide (spec docs/sdd/specs/process-guide.md) =====================
public sealed class KnowledgeTurnDto
{
    [Required, RegularExpression("^(user|assistant)$")] public string Role { get; set; } = "user";
    [Required, StringLength(2000)] public string Text { get; set; } = "";
    [StringLength(200)] public string? ModuleName { get; set; }
    public List<string>? Documents { get; set; }
    public bool OutOfScope { get; set; }
}

public sealed class KnowledgeAskDto
{
    [Required, StringLength(50)] public string ProjectCode { get; set; } = "";
    [Required, StringLength(1000, MinimumLength = 3)] public string Question { get; set; } = "";
    [StringLength(200)] public string? ModuleName { get; set; }
    [StringLength(500)] public string? RoutePath { get; set; }
    [StringLength(1000)] public string? PageUrl { get; set; }
    /// Last turns of the conversation, oldest first (≤ 10 are used).
    public List<KnowledgeTurnDto>? History { get; set; }
    [StringLength(255)] public string? ReporterEmail { get; set; }
    [StringLength(100)] public string? ReporterRole { get; set; }
}

/// Where an answer came from. DocumentName was added 2026-11-29 (several documents per module); older widgets ignore it.
public sealed record KnowledgeSourceDto(string ModuleName, string? Section, int? StartPage, int? EndPage, string? DocumentName = null);

/// An inline figure/diagram/screenshot extracted from an uploaded document, served via a signed URL.
public sealed record KnowledgeImageDto(int ImageId, string Url, string Caption, string DocumentName, int PageNumber, int? StepIndex = null);

public sealed record KnowledgeAnswerDto(
    int QueryId, bool Answered, bool OutOfScope, string Reason, string Answer,
    IReadOnlyList<string> Steps, IReadOnlyList<KnowledgeSourceDto> Sources, string Mode,
    string? Intent = null, IReadOnlyList<KnowledgeAttachmentDto>? Attachments = null, IReadOnlyList<KnowledgeCandidateDto>? Candidates = null,
    IReadOnlyList<KnowledgeImageDto>? Images = null);

/// The original uploaded document, handed out through a short-lived signed link (spec assistant-intents-and-documents.md AC-4/AC-6).
public sealed record KnowledgeAttachmentDto(string DocumentName, string ModuleName, string ContentType, long SizeBytes, string DownloadUrl, DateTime ExpiresAt);

/// A document the user can pick when a request matches several equally well (AC-5).
public sealed record KnowledgeCandidateDto(string DocumentName, string ModuleName);

/// One server-sent event of POST /api/hrms/knowledge/ask/stream (spec assistant-streaming.md §5); "done" and "error" are sent by the controller.
public sealed record KnowledgeStreamEvent(string Type, object Data)
{
    public static KnowledgeStreamEvent Status(string phase) => new("status", new { phase });
    public static KnowledgeStreamEvent Delta(string text) => new("delta", new { text });
    public static KnowledgeStreamEvent Step(int index, string text) => new("step", new { index, text });
    public static KnowledgeStreamEvent Reset() => new("reset", new { });
}

/// Help-assistant intents (AC-1).
public static class KnowledgeIntents
{
    public const string HowTo = "how_to", Information = "information", ExecuteAction = "execute_action",
        DocumentRequest = "document_request", ActionStatus = "action_status", Clarify = "clarify";
    public static readonly string[] All = [HowTo, Information, ExecuteAction, DocumentRequest, ActionStatus, Clarify];
}

/// A BRD chunk with the module it belongs to (project-wide retrieval).
public sealed class ProjectChunk
{
    public int ChunkId { get; set; }
    public int ModuleId { get; set; }
    public string ModuleName { get; set; } = "";
    public int ChunkIndex { get; set; }
    public string? SectionTitle { get; set; }
    public string ChunkText { get; set; } = "";
    public int? StartPage { get; set; }
    public int? EndPage { get; set; }
    public string? DocumentName { get; set; }
    public string? ImageIdsJson { get; set; }
}

/// Lightweight projection for building per-project search metadata.
public sealed class ProjectSearchMetaRow
{
    public int ModuleId { get; set; }
    public string ModuleName { get; set; } = "";
    public string? DocumentName { get; set; }
    public string? SectionTitle { get; set; }
    public string ChunkText { get; set; } = "";
}

/// Lightweight projection for building per-module spelling vocabulary.
public sealed class ModuleVocabRow
{
    public string? SectionTitle { get; set; }
    public string ChunkText { get; set; } = "";
}

/// Streamed SQL chunk row used to backfill Qdrant in batches.
public sealed class BackfillChunkRow
{
    public int ChunkId { get; set; }
    public int ModuleId { get; set; }
    public int ProjectId { get; set; }
    public string ModuleName { get; set; } = "";
    public int ChunkIndex { get; set; }
    public string? SectionTitle { get; set; }
    public string ChunkText { get; set; } = "";
    public int? StartPage { get; set; }
    public int? EndPage { get; set; }
    public string? DocumentName { get; set; }
    public string? ImageIdsJson { get; set; }
}

public sealed record QdrantSyncResultDto(bool Enabled, int SyncedChunks, int GeminiChunks, int MockOnlyChunks, long TotalPointsInQdrant);
