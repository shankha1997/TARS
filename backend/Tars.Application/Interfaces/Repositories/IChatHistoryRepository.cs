using Tars.Application.DTOs.Chat;
using Tars.Domain.Entities;

namespace Tars.Application.Interfaces.Repositories;

public interface IChatHistoryRepository
{
    Task<ChatSession?> GetSessionAsync(Guid sessionId);
    Task<List<ChatMessage>> GetMessagesAsync(Guid sessionId);
    Task<(Guid SessionId, long AssistantMessageId)> SaveExchangeAsync(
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
        int latencyMs);
    Task<ChatSessionPageDto> ListSessionsAsync(int? projectId, string? search, string? source, int page, int pageSize);
    Task<ChatSessionSummaryDto?> GetSessionSummaryAsync(Guid sessionId);
    Task<bool> RenameAsync(Guid sessionId, string title);
    Task<bool> DeleteAsync(Guid sessionId);
    Task<int> ClearAsync(int? projectId);
}
