using Dapper;
using Tars.Api.Models;

namespace Tars.Api.Data;

public sealed class TicketRepository(IDbConnectionFactory db)
{
    public async Task<SupportTicket> CreateAsync(SupportTicket t)
    {
        using var c = db.Create();
        var row = await c.QuerySingleAsync<(int TicketId, string TicketCode)>(@"
            INSERT INTO dbo.SupportTickets(TicketCode,ProjectId,ModuleId,ModuleName,RoutePath,PageUrl,ReporterEmail,ReporterRole,Description,
                   UserScreenshotPath,ConsoleErrorsJson,Status,RecentApiCallsJson,
                   ReporterAuthTokenEnc,ReporterAuthTokenKey,ReporterAuthTokenStorage,ReporterAuthTokenExpiresAt,PageContextJson,UserJourneyJson)
            VALUES(CONCAT(N'TMP-', LEFT(REPLACE(CONVERT(NVARCHAR(36), NEWID()), N'-', N''), 24)),@ProjectId,@ModuleId,@ModuleName,@RoutePath,@PageUrl,@ReporterEmail,@ReporterRole,@Description,
                   @UserScreenshotPath,@ConsoleErrorsJson,@Status,@RecentApiCallsJson,
                   @ReporterAuthTokenEnc,@ReporterAuthTokenKey,@ReporterAuthTokenStorage,@ReporterAuthTokenExpiresAt,@PageContextJson,@UserJourneyJson);
            DECLARE @id INT = CAST(SCOPE_IDENTITY() AS INT);
            UPDATE dbo.SupportTickets SET TicketCode = CONCAT(N'SUP-', 1000 + @id) WHERE TicketId = @id;
            SELECT TicketId, TicketCode FROM dbo.SupportTickets WHERE TicketId = @id;",
            new { t.ProjectId, t.ModuleId, t.ModuleName, t.RoutePath, t.PageUrl, t.ReporterEmail, t.ReporterRole, t.Description,
                  t.UserScreenshotPath, t.ConsoleErrorsJson, t.Status, t.RecentApiCallsJson,
                  t.ReporterAuthTokenEnc, t.ReporterAuthTokenKey, t.ReporterAuthTokenStorage, t.ReporterAuthTokenExpiresAt, t.PageContextJson, t.UserJourneyJson });
        t.TicketId = row.TicketId;
        t.TicketCode = row.TicketCode;
        return t;
    }

    public async Task<List<TicketSummaryDto>> GetSummariesAsync(int? projectId, string? status)
    {
        using var c = db.Create();
        return (await c.QueryAsync<TicketSummaryDto>(@"
            SELECT TOP 500 s.TicketId, s.TicketCode, s.ProjectId, p.ProjectCode, s.ModuleName, s.RoutePath, s.Description, s.ReporterEmail,
                   s.TriageType, s.ActionType, s.Status, s.CreatedAt, s.UpdatedAt
            FROM dbo.SupportTickets s JOIN dbo.Projects p ON p.ProjectId = s.ProjectId
            WHERE (@projectId IS NULL OR s.ProjectId = @projectId) AND (@status IS NULL OR s.Status = @status)
            ORDER BY s.TicketId DESC", new { projectId, status })).ToList();
    }

    public async Task<SupportTicket?> GetAsync(string code)
    {
        using var c = db.Create();
        return await c.QuerySingleOrDefaultAsync<SupportTicket>("SELECT * FROM dbo.SupportTickets WHERE TicketCode=@code", new { code });
    }

    public async Task<List<SupportTicket>> GetByStatusAsync(params string[] statuses)
    {
        using var c = db.Create();
        return (await c.QueryAsync<SupportTicket>("SELECT * FROM dbo.SupportTickets WHERE Status IN @statuses ORDER BY TicketId", new { statuses })).ToList();
    }

    public async Task<SupportTicket?> FindByMessageIdsAsync(IEnumerable<string?> messageIds)
    {
        var ids = messageIds.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!.Trim('<', '>', ' ')).Distinct().ToArray();
        if (ids.Length == 0) return null;
        using var c = db.Create();
        return await c.QueryFirstOrDefaultAsync<SupportTicket>(
            "SELECT TOP 1 * FROM dbo.SupportTickets WHERE EmailMessageId IN @ids ORDER BY TicketId DESC", new { ids });
    }

    /// The reporter's session is purged as soon as it can no longer be used: closed tickets and write/destructive
    /// bugs (never replayed live) drop it immediately.
    public async Task UpdateAsync(SupportTicket t)
    {
        // Write tickets keep the session until they close like read tickets: their read-only check up to the save (and Re-run
        // verification) replays as the reporter (spec targeted-reproduction.md AC-3). The token still expires with the JWT.
        var purge = TicketStatus.Terminal.Contains(t.Status);
        if (purge) Services.ReporterTokenService.Clear(t);
        using var c = db.Create();
        await c.ExecuteAsync(@"
            UPDATE dbo.SupportTickets SET ModuleId=@ModuleId, ModuleName=@ModuleName, TriageType=@TriageType, ActionType=@ActionType,
                   Status=@Status, ViolatedBrdRule=@ViolatedBrdRule, UserExplanation=@UserExplanation, ReproPlanJson=@ReproPlanJson,
                   CapturedCurl=@CapturedCurl, ResponsePreview=@ResponsePreview, EmailMessageId=@EmailMessageId, DevFixNote=@DevFixNote,
                   ReporterAuthTokenEnc       = CASE WHEN @purge = 1 THEN NULL ELSE ReporterAuthTokenEnc END,
                   ReporterAuthTokenKey       = CASE WHEN @purge = 1 THEN NULL ELSE ReporterAuthTokenKey END,
                   ReporterAuthTokenStorage   = CASE WHEN @purge = 1 THEN NULL ELSE ReporterAuthTokenStorage END,
                   ReporterAuthTokenExpiresAt = CASE WHEN @purge = 1 THEN NULL ELSE ReporterAuthTokenExpiresAt END,
                   UpdatedAt=SYSUTCDATETIME()
            WHERE TicketId=@TicketId",
            new { t.ModuleId, t.ModuleName, t.TriageType, t.ActionType, t.Status, t.ViolatedBrdRule, t.UserExplanation, t.ReproPlanJson,
                  t.CapturedCurl, t.ResponsePreview, t.EmailMessageId, t.DevFixNote, purge, t.TicketId });
    }

    /// Removes reporter sessions that have expired (called periodically by the triage worker).
    public async Task<int> PurgeExpiredReporterTokensAsync()
    {
        using var c = db.Create();
        return await c.ExecuteAsync(@"
            UPDATE dbo.SupportTickets SET ReporterAuthTokenEnc=NULL, ReporterAuthTokenKey=NULL, ReporterAuthTokenStorage=NULL, ReporterAuthTokenExpiresAt=NULL
            WHERE ReporterAuthTokenEnc IS NOT NULL
              AND ((ReporterAuthTokenExpiresAt IS NOT NULL AND ReporterAuthTokenExpiresAt < SYSUTCDATETIME())
                   OR (ReporterAuthTokenExpiresAt IS NULL AND CreatedAt < DATEADD(HOUR, -24, SYSUTCDATETIME())))");
    }

    public async Task SetStatusAsync(string code, string status)
    {
        using var c = db.Create();
        await c.ExecuteAsync("UPDATE dbo.SupportTickets SET Status=@status, UpdatedAt=SYSUTCDATETIME() WHERE TicketCode=@code", new { code, status });
    }

    public async Task<int> AddRunAsync(VerificationRun r)
    {
        using var c = db.Create();
        return r.RunId = await c.ExecuteScalarAsync<int>(@"
            INSERT INTO dbo.VerificationRuns(TicketId,RunType,Passed,Summary,ConsoleErrors,ApiCurl,ResponsePreview,ScreenshotPath,StepsJson)
            OUTPUT INSERTED.RunId VALUES(@TicketId,@RunType,@Passed,@Summary,@ConsoleErrors,@ApiCurl,@ResponsePreview,@ScreenshotPath,@StepsJson)",
            new { r.TicketId, r.RunType, r.Passed, r.Summary, r.ConsoleErrors, r.ApiCurl, r.ResponsePreview, r.ScreenshotPath, r.StepsJson });
    }

    public async Task<List<VerificationRun>> GetRunsAsync(int ticketId)
    {
        using var c = db.Create();
        return (await c.QueryAsync<VerificationRun>("SELECT * FROM dbo.VerificationRuns WHERE TicketId=@ticketId ORDER BY RunId DESC", new { ticketId })).ToList();
    }

    public async Task<DashboardSummaryDto> GetSummaryAsync()
    {
        using var c = db.Create();
        using var multi = await c.QueryMultipleAsync(@"
            SELECT (SELECT COUNT(*) FROM dbo.Teams) AS Teams, (SELECT COUNT(*) FROM dbo.TeamMembers) AS TeamMembers,
                   (SELECT COUNT(*) FROM dbo.Projects) AS Projects, (SELECT COUNT(*) FROM dbo.ProjectModules) AS Modules,
                   (SELECT COUNT(*) FROM dbo.ProjectModules WHERE ChunkCount > 0) AS ModulesWithBrd,
                   (SELECT COUNT(*) FROM dbo.SupportTickets) AS Tickets;
            SELECT Status, COUNT(*) AS Cnt FROM dbo.SupportTickets GROUP BY Status;");
        var s = await multi.ReadSingleAsync<DashboardSummaryDto>();
        s.TicketsByStatus = (await multi.ReadAsync<(string Status, int Cnt)>()).ToDictionary(x => x.Status, x => x.Cnt);
        s.OpenTickets = s.TicketsByStatus.Where(kv => !TicketStatus.Terminal.Contains(kv.Key)).Sum(kv => kv.Value);
        return s;
    }
}
