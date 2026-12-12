using Dapper;
using Tars.Api.Models;

namespace Tars.Api.Data;

public sealed class ChatHistoryRepository(IDbConnectionFactory db)
{
    public async Task<ChatSession?> GetSessionAsync(Guid sessionId)
    {
        using var c = db.Create();
        return await c.QuerySingleOrDefaultAsync<ChatSession>(
            "SELECT * FROM dbo.ChatSessions WHERE SessionId = @sessionId",
            new { sessionId });
    }

    public async Task<List<ChatMessage>> GetMessagesAsync(Guid sessionId)
    {
        using var c = db.Create();
        return (await c.QueryAsync<ChatMessage>(
            "SELECT * FROM dbo.ChatMessages WHERE SessionId = @sessionId ORDER BY CreatedAt ASC, MessageId ASC",
            new { sessionId })).ToList();
    }

    public async Task<(Guid SessionId, long AssistantMessageId)> SaveExchangeAsync(
        Guid? requestedSessionId,
        int projectId,
        int? moduleId,
        string source,
        string modelUsed,
        string analysisMode,
        string userQuestion,
        string assistantContent,
        string? stepsJson,
        string? imagesJson,
        string? sourcesJson,
        string? documentsJson,
        bool inScope,
        string reason,
        double? topScore,
        int promptTokens,
        int outputTokens,
        int totalTokens,
        int latencyMs)
    {
        using var c = await db.OpenAsync();
        using var tx = c.BeginTransaction();

        Guid sessionId;
        var exists = false;
        if (requestedSessionId is Guid rid && rid != Guid.Empty)
        {
            var ownerProject = await c.QuerySingleOrDefaultAsync<int?>(
                "SELECT ProjectId FROM dbo.ChatSessions WHERE SessionId = @rid",
                new { rid }, tx);
            if (ownerProject is int op)
            {
                if (op != projectId)
                    throw new InvalidOperationException("SessionId belongs to another project.");
                exists = true;
            }
            sessionId = rid;
        }
        else
        {
            sessionId = Guid.NewGuid();
        }

        if (!exists)
        {
            var title = BuildTitle(userQuestion);
            await c.ExecuteAsync("""
                INSERT INTO dbo.ChatSessions
                    (SessionId, ProjectId, ModuleId, Title, Source, ModelUsed, AnalysisMode, MessageCount, TotalTokens)
                VALUES
                    (@sessionId, @projectId, @moduleId, @title, @source, @modelUsed, @analysisMode, 0, 0)
                """, new { sessionId, projectId, moduleId, title, source, modelUsed, analysisMode }, tx);
        }

        await c.ExecuteAsync("""
            INSERT INTO dbo.ChatMessages (SessionId, Role, Content)
            VALUES (@sessionId, N'user', @userQuestion)
            """, new { sessionId, userQuestion }, tx);

        var assistantMessageId = await c.ExecuteScalarAsync<long>("""
            INSERT INTO dbo.ChatMessages
                (SessionId, Role, Content, StepsJson, ImagesJson, SourcesJson, DocumentsJson,
                 InScope, Reason, TopScore, ModelUsed, AnalysisMode, PromptTokens, OutputTokens, TotalTokens, LatencyMs)
            OUTPUT INSERTED.MessageId
            VALUES
                (@sessionId, N'assistant', @assistantContent, @stepsJson, @imagesJson, @sourcesJson, @documentsJson,
                 @inScope, @reason, @topScore, @modelUsed, @analysisMode, @promptTokens, @outputTokens, @totalTokens, @latencyMs)
            """,
            new
            {
                sessionId,
                assistantContent,
                stepsJson,
                imagesJson,
                sourcesJson,
                documentsJson,
                inScope,
                reason,
                topScore,
                modelUsed,
                analysisMode,
                promptTokens,
                outputTokens,
                totalTokens,
                latencyMs
            }, tx);

        await c.ExecuteAsync("""
            UPDATE dbo.ChatSessions
            SET MessageCount = MessageCount + 2,
                TotalTokens = TotalTokens + @totalTokens,
                ModelUsed = @modelUsed,
                AnalysisMode = @analysisMode,
                ModuleId = COALESCE(@moduleId, ModuleId),
                UpdatedAt = SYSUTCDATETIME()
            WHERE SessionId = @sessionId
            """, new { sessionId, totalTokens, modelUsed, analysisMode, moduleId }, tx);

        tx.Commit();
        return (sessionId, assistantMessageId);
    }

    public async Task<ChatSessionPageDto> ListSessionsAsync(int? projectId, string? search, string? source, int page, int pageSize)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var offset = (page - 1) * pageSize;
        var q = string.IsNullOrWhiteSpace(search) ? null : $"%{EscapeLike(search.Trim())}%";
        var src = string.IsNullOrWhiteSpace(source) ? null : source.Trim();

        const string where = """
            WHERE (@projectId IS NULL OR s.ProjectId = @projectId)
              AND (@src IS NULL OR s.Source = @src)
              AND (@q IS NULL
                   OR s.Title LIKE @q ESCAPE N'\'
                   OR EXISTS (SELECT 1 FROM dbo.ChatMessages m WHERE m.SessionId = s.SessionId AND m.Content LIKE @q ESCAPE N'\'))
            """;

        using var c = db.Create();
        var total = await c.ExecuteScalarAsync<int>(
            $"SELECT COUNT(*) FROM dbo.ChatSessions s {where}",
            new { projectId, src, q });

        var items = (await c.QueryAsync<ChatSessionSummaryDto>($"""
            SELECT s.SessionId, s.ProjectId, p.ProjectCode, p.ProjectName, s.ModuleId, pm.ModuleName,
                   s.Title, s.Source, s.ModelUsed, s.AnalysisMode, s.MessageCount, s.TotalTokens,
                   s.CreatedAt, s.UpdatedAt
            FROM dbo.ChatSessions s
            JOIN dbo.Projects p ON p.ProjectId = s.ProjectId
            LEFT JOIN dbo.ProjectModules pm ON pm.ModuleId = s.ModuleId
            {where}
            ORDER BY s.UpdatedAt DESC, s.CreatedAt DESC
            OFFSET @offset ROWS FETCH NEXT @pageSize ROWS ONLY
            """, new { projectId, src, q, offset, pageSize })).ToList();

        return new ChatSessionPageDto(items, total, page, pageSize);
    }

    public async Task<ChatSessionSummaryDto?> GetSessionSummaryAsync(Guid sessionId)
    {
        using var c = db.Create();
        return await c.QuerySingleOrDefaultAsync<ChatSessionSummaryDto>("""
            SELECT s.SessionId, s.ProjectId, p.ProjectCode, p.ProjectName, s.ModuleId, pm.ModuleName,
                   s.Title, s.Source, s.ModelUsed, s.AnalysisMode, s.MessageCount, s.TotalTokens,
                   s.CreatedAt, s.UpdatedAt
            FROM dbo.ChatSessions s
            JOIN dbo.Projects p ON p.ProjectId = s.ProjectId
            LEFT JOIN dbo.ProjectModules pm ON pm.ModuleId = s.ModuleId
            WHERE s.SessionId = @sessionId
            """, new { sessionId });
    }

    public async Task<bool> RenameAsync(Guid sessionId, string title)
    {
        using var c = db.Create();
        return await c.ExecuteAsync("""
            UPDATE dbo.ChatSessions
            SET Title = @title, UpdatedAt = SYSUTCDATETIME()
            WHERE SessionId = @sessionId
            """, new { sessionId, title = Cut(title.Trim(), 250) }) > 0;
    }

    public async Task<bool> DeleteAsync(Guid sessionId)
    {
        using var c = db.Create();
        return await c.ExecuteAsync("DELETE FROM dbo.ChatSessions WHERE SessionId = @sessionId", new { sessionId }) > 0;
    }

    public async Task<int> ClearAsync(int? projectId)
    {
        using var c = db.Create();
        return projectId is int pid
            ? await c.ExecuteAsync("DELETE FROM dbo.ChatSessions WHERE ProjectId = @pid", new { pid })
            : await c.ExecuteAsync("DELETE FROM dbo.ChatSessions");
    }

    private static string BuildTitle(string question)
    {
        var clean = string.Join(' ', (question ?? "").Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length == 0) return "New chat";
        return clean.Length <= 80 ? clean : clean[..77].TrimEnd() + "…";
    }

    private static string EscapeLike(string value) =>
        value.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_").Replace("[", @"\[");

    private static string Cut(string s, int n) => s.Length <= n ? s : s[..n];
}
