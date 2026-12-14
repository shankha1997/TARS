using Tars.Application.DTOs.Usage;

namespace Tars.Application.Interfaces.Services;

public interface IUsageTrackingService
{
    Task RecordAsync(
        int? projectId,
        Guid? sessionId,
        string operation,
        string modelId,
        int promptTokens,
        int outputTokens,
        int totalTokens,
        int latencyMs,
        bool succeeded,
        int httpStatus = 200,
        string? errorCode = null);

    Task<UsageSummaryDto> GetSummaryAsync(int? projectId = null, int days = 7, CancellationToken ct = default);
}
