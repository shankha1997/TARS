namespace Tars.Application.DTOs.Dashboard;

public sealed record DashboardVectorStatusDto(
    string Provider,
    bool Enabled,
    bool HasToken,
    bool Connected,
    long PointCount,
    string Endpoint,
    string CollectionName,
    bool CollectionExists,
    string? ErrorCategory = null,
    string? StatusMessage = null);

public sealed record DashboardAiStatusDto(
    bool HasApiKey,
    bool IsValidated,
    bool IsMock,
    string DefaultModel,
    string DefaultAnalysisMode,
    string QuotaTier,
    bool VoiceEnabled = false);

public sealed record DashboardTodayUsageDto(
    int Requests,
    long Tokens,
    int ActiveModelRemainingRpd,
    int ActiveModelLimitRpd,
    double ActiveModelRemainingPercent);

public sealed record DashboardSummaryDto(
    int Projects,
    int ActiveProjects,
    int Documents,
    int Chunks,
    int Images,
    int ChatSessions,
    int ChatMessages,
    DashboardVectorStatusDto VectorStore,
    DashboardAiStatusDto Ai,
    DashboardTodayUsageDto TodayUsage);

public sealed record DashboardCountsRow(
    int Projects,
    int ActiveProjects,
    int Documents,
    int Chunks,
    int Images,
    int ChatSessions,
    int ChatMessages);
