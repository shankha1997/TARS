using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using Tars.Application.DTOs.Chat;
using Tars.Application.Interfaces.Repositories;
using Tars.Domain.Entities;

namespace Tars.Infrastructure.Persistence;

public sealed class ChatHistoryRepository(IDbConnectionFactory db) : IChatHistoryRepository
{
    public async Task<ChatSession?> GetSessionAsync(Guid sessionId)
    {
        using var c = db.Create();
        return await c.QuerySingleOrDefaultAsync<ChatSession>(
            "dbo.usp_ChatSessions_Get",
            new { SessionId = sessionId },
            commandType: CommandType.StoredProcedure);
    }

    public async Task<List<ChatMessage>> GetMessagesAsync(Guid sessionId)
    {
        using var c = db.Create();
        return (await c.QueryAsync<ChatMessage>(
            "dbo.usp_ChatMessages_GetBySession",
            new { SessionId = sessionId },
            commandType: CommandType.StoredProcedure)).ToList();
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
        using var c = db.Create();
        try
        {
            return await c.QuerySingleAsync<(Guid SessionId, long AssistantMessageId)>(
                "dbo.usp_ChatHistory_SaveExchange",
                new
                {
                    RequestedSessionId = requestedSessionId,
                    ProjectId = projectId,
                    ModuleId = moduleId,
                    Source = source,
                    ModelUsed = modelUsed,
                    AnalysisMode = analysisMode,
                    Title = BuildTitle(userQuestion),
                    UserQuestion = userQuestion,
                    AssistantContent = assistantContent,
                    StepsJson = stepsJson,
                    ImagesJson = imagesJson,
                    SourcesJson = sourcesJson,
                    DocumentsJson = documentsJson,
                    InScope = inScope,
                    Reason = reason,
                    TopScore = topScore,
                    PromptTokens = promptTokens,
                    OutputTokens = outputTokens,
                    TotalTokens = totalTokens,
                    LatencyMs = latencyMs
                },
                commandType: CommandType.StoredProcedure);
        }
        catch (SqlException ex) when (ex.Number == 50001)
        {
            throw new InvalidOperationException(ex.Message, ex);
        }
    }

    public async Task<ChatSessionPageDto> ListSessionsAsync(int? projectId, string? search, string? source, int page, int pageSize)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var offset = (page - 1) * pageSize;
        var q = string.IsNullOrWhiteSpace(search) ? null : $"%{EscapeLike(search.Trim())}%";
        var src = string.IsNullOrWhiteSpace(source) ? null : source.Trim();

        using var c = db.Create();
        using var multi = await c.QueryMultipleAsync(
            "dbo.usp_ChatSessions_ListPaged",
            new { ProjectId = projectId, Source = src, Search = q, Offset = offset, PageSize = pageSize },
            commandType: CommandType.StoredProcedure);

        var total = await multi.ReadSingleAsync<int>();
        var items = (await multi.ReadAsync<ChatSessionSummaryDto>()).ToList();
        return new ChatSessionPageDto(items, total, page, pageSize);
    }

    public async Task<ChatSessionSummaryDto?> GetSessionSummaryAsync(Guid sessionId)
    {
        using var c = db.Create();
        return await c.QuerySingleOrDefaultAsync<ChatSessionSummaryDto>(
            "dbo.usp_ChatSessions_GetSummary",
            new { SessionId = sessionId },
            commandType: CommandType.StoredProcedure);
    }

    public async Task<bool> RenameAsync(Guid sessionId, string title)
    {
        using var c = db.Create();
        var affected = await c.ExecuteScalarAsync<int>(
            "dbo.usp_ChatSessions_Rename",
            new { SessionId = sessionId, Title = Cut(title.Trim(), 250) },
            commandType: CommandType.StoredProcedure);
        return affected > 0;
    }

    public async Task<bool> DeleteAsync(Guid sessionId)
    {
        using var c = db.Create();
        var affected = await c.ExecuteScalarAsync<int>(
            "dbo.usp_ChatSessions_Delete",
            new { SessionId = sessionId },
            commandType: CommandType.StoredProcedure);
        return affected > 0;
    }

    public async Task<int> ClearAsync(int? projectId)
    {
        using var c = db.Create();
        return await c.ExecuteScalarAsync<int>(
            "dbo.usp_ChatSessions_Clear",
            new { ProjectId = projectId },
            commandType: CommandType.StoredProcedure);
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
