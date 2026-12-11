namespace Tars.Api.Models;

public sealed class Team
{
    public int TeamId { get; set; }
    public string TeamName { get; set; } = "";
    public string LeadName { get; set; } = "";
    public string LeadEmail { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public List<TeamMember> Members { get; set; } = new();
}

public sealed class TeamMember
{
    public int MemberId { get; set; }
    public int TeamId { get; set; }
    public string MemberName { get; set; } = "";
    public string Email { get; set; } = "";
    public string Role { get; set; } = "Developer";
}

public sealed class Project
{
    public int ProjectId { get; set; }
    public string ProjectCode { get; set; } = "";
    public string ProjectName { get; set; } = "";
    public string BaseUrl { get; set; } = "";
    public string? LoginUrl { get; set; }
    public string? TestUsername { get; set; }
    public string? TestPassword { get; set; }
    public string? AuthStorageStatePath { get; set; }
    public int? TeamId { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public string EffectiveAuthStatePath =>
        string.IsNullOrWhiteSpace(AuthStorageStatePath) ? $"auth/{ProjectCode}-auth.json" : AuthStorageStatePath!;
}

public sealed class ProjectModule
{
    public int ModuleId { get; set; }
    public int ProjectId { get; set; }
    public string ModuleName { get; set; } = "";
    public string RoutePattern { get; set; } = "";
    public string? BrdFileName { get; set; }
    public int ChunkCount { get; set; }
    public DateTime? UploadedAt { get; set; }
    public int? BrdPageCount { get; set; }
    public int? BrdOcrPages { get; set; }
    /// Every document indexed for the module (filled by the modules list; not a column).
    public List<ModuleDocumentDto> Documents { get; set; } = new();
}

public sealed class ModuleDocChunk
{
    public int ChunkId { get; set; }
    public int ModuleId { get; set; }
    public int ChunkIndex { get; set; }
    public string? SectionTitle { get; set; }
    public string ChunkText { get; set; } = "";
    public int? StartPage { get; set; }
    public int? EndPage { get; set; }
    /// The uploaded file this chunk came from (NULL only for chunks of a legacy upload without a file name).
    public string? DocumentName { get; set; }
    /// JSON array of dbo.ModuleDocImages.ImageId linked to this chunk.
    public string? ImageIdsJson { get; set; }
}

public sealed class SupportTicket
{
    public int TicketId { get; set; }
    public string TicketCode { get; set; } = "";
    public int ProjectId { get; set; }
    public int? ModuleId { get; set; }
    public string? ModuleName { get; set; }
    public string? RoutePath { get; set; }
    public string? PageUrl { get; set; }
    public string? ReporterEmail { get; set; }
    public string? ReporterRole { get; set; }
    public string Description { get; set; } = "";
    public string? UserScreenshotPath { get; set; }
    public string? ConsoleErrorsJson { get; set; }
    public string? TriageType { get; set; }
    public string? ActionType { get; set; }
    public string Status { get; set; } = TicketStatus.New;
    public string? ViolatedBrdRule { get; set; }
    public string? UserExplanation { get; set; }
    public string? ReproPlanJson { get; set; }
    public string? CapturedCurl { get; set; }
    public string? ResponsePreview { get; set; }
    public string? RecentApiCallsJson { get; set; }
    public string? EmailMessageId { get; set; }
    public string? DevFixNote { get; set; }
    /// Encrypted reporter JWT — never serialized to API responses.
    [System.Text.Json.Serialization.JsonIgnore] public string? ReporterAuthTokenEnc { get; set; }
    public string? ReporterAuthTokenKey { get; set; }
    public string? ReporterAuthTokenStorage { get; set; }
    public DateTime? ReporterAuthTokenExpiresAt { get; set; }
    /// JSON PageContextDto: screen title/breadcrumb and open dialogs when the report was made.
    public string? PageContextJson { get; set; }
    /// JSON list of JourneyEventDto: the reporter's recorded steps before the report (spec user-journey-and-full-storage).
    public string? UserJourneyJson { get; set; }
    /// Not persisted: the screen to reproduce on when the description names another module than the reporting page
    /// (e.g. "unable to raise territory requisition" reported from the Dashboard), and the project's modules with their routes
    /// for the triage prompt (spec targeted-reproduction.md AC-1/AC-2).
    public string? TargetRoute { get; set; }
    public string? ModulesOverview { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public sealed class VerificationRun
{
    public int RunId { get; set; }
    public int TicketId { get; set; }
    public string RunType { get; set; } = "Initial";
    public bool Passed { get; set; }
    public string? Summary { get; set; }
    public string? ConsoleErrors { get; set; }
    public string? ApiCurl { get; set; }
    public string? ResponsePreview { get; set; }
    public string? ScreenshotPath { get; set; }
    /// Per-step log of the replay (action, target, outcome, note, screenshot) as JSON (spec targeted-reproduction.md AC-4).
    public string? StepsJson { get; set; }
    public DateTime ExecutedAt { get; set; }
    /// Not persisted: the agent could not open or sign in to the page, so the run proves nothing either way.
    [System.Text.Json.Serialization.JsonIgnore] public bool Inconclusive { get; set; }
    public const string InconclusivePrefix = "INCONCLUSIVE";
}

public static class TicketStatus
{
    public const string New = "New";
    public const string Analyzing = "Analyzing";
    public const string Reproducing = "Reproducing";
    public const string AwaitingFix = "AwaitingFix";
    public const string RetestQueued = "RetestQueued";
    public const string Retesting = "Retesting";
    public const string PendingUserConfirm = "PendingUserConfirm";
    public const string NeedsMoreInfo = "NeedsMoreInfo";
    public const string ExpectedBehaviorClosed = "ExpectedBehaviorClosed";
    public const string ChangeRequestRouted = "ChangeRequestRouted";
    public const string Closed = "Closed";
    public const string NoIssueFound = "NoIssueFound";
    public const string Escalated = "Escalated";
    public const string WontFix = "WontFix";
    public const string Error = "Error";
    /// The report is about TARS's own support window, not the HRMS page (spec support-tool-issues).
    public const string SupportToolIssue = "SupportToolIssue";

    public static readonly string[] Terminal = [ExpectedBehaviorClosed, ChangeRequestRouted, Closed, NoIssueFound, WontFix, SupportToolIssue];
}

public static class TriageTypes
{
    public const string ExpectedBehavior = "ExpectedBehavior";
    public const string ChangeRequest = "ChangeRequest";
    public const string Bug = "Bug";
    public const string SupportTool = "SupportTool";
    public const string ReadOnly = "ReadOnly";
    public const string WriteDestructive = "WriteDestructive";
}
