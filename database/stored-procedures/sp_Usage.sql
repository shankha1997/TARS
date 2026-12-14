/* =====================================================================================
   TARS Studio — API Usage Telemetry Stored Procedures
   ===================================================================================== */
USE TarsChatbotStudioDb;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Usage_Log
    @ProjectId    INT              = NULL,
    @SessionId    UNIQUEIDENTIFIER = NULL,
    @Operation    NVARCHAR(40),
    @ModelId      NVARCHAR(100),
    @PromptTokens INT,
    @OutputTokens INT,
    @TotalTokens  INT,
    @LatencyMs    INT,
    @Succeeded    BIT,
    @HttpStatus   INT,
    @ErrorCode    NVARCHAR(80)     = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    INSERT INTO dbo.ApiUsageLogs
        (ProjectId, SessionId, Operation, ModelId, PromptTokens, OutputTokens, TotalTokens, LatencyMs, Succeeded, HttpStatus, ErrorCode)
    VALUES
        (@ProjectId, @SessionId, @Operation, @ModelId, @PromptTokens, @OutputTokens, @TotalTokens, @LatencyMs, @Succeeded, @HttpStatus, @ErrorCode);
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Usage_GetModelWindows
    @ProjectId INT = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @todayStart DATETIME2 = DATEADD(DAY, DATEDIFF(DAY, 0, SYSUTCDATETIME()), 0);
    DECLARE @minuteAgo  DATETIME2 = DATEADD(MINUTE, -1, SYSUTCDATETIME());

    SELECT ModelId,
           SUM(CASE WHEN CreatedAt >= @todayStart THEN 1 ELSE 0 END) AS UsedTodayRequests,
           SUM(CASE WHEN CreatedAt >= @todayStart THEN CAST(TotalTokens AS BIGINT) ELSE 0 END) AS UsedTodayTokens,
           SUM(CASE WHEN CreatedAt >= @minuteAgo  THEN 1 ELSE 0 END) AS UsedLastMinuteRequests,
           SUM(CASE WHEN CreatedAt >= @minuteAgo  THEN CAST(TotalTokens AS BIGINT) ELSE 0 END) AS UsedLastMinuteTokens
    FROM dbo.ApiUsageLogs
    WHERE CreatedAt >= @todayStart
      AND (@ProjectId IS NULL OR ProjectId = @ProjectId)
    GROUP BY ModelId;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Usage_GetWindowTotals
    @ProjectId INT = NULL,
    @Days      INT = 7
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @d INT = CASE WHEN @Days < 1 THEN 1 WHEN @Days > 90 THEN 90 ELSE @Days END;
    DECLARE @since DATETIME2 = DATEADD(DAY, -(@d - 1), DATEADD(DAY, DATEDIFF(DAY, 0, SYSUTCDATETIME()), 0));

    SELECT COUNT(*) AS TotalRequests,
           ISNULL(SUM(CAST(TotalTokens AS BIGINT)), 0) AS TotalTokens,
           ISNULL(SUM(CASE WHEN Succeeded = 0 THEN 1 ELSE 0 END), 0) AS ErrorCount,
           ISNULL(AVG(CASE WHEN LatencyMs > 0 THEN LatencyMs ELSE NULL END), 0) AS AvgLatencyMs
    FROM dbo.ApiUsageLogs
    WHERE CreatedAt >= @since
      AND (@ProjectId IS NULL OR ProjectId = @ProjectId);
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Usage_GetDailySeries
    @ProjectId INT = NULL,
    @Days      INT = 7
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @d INT = CASE WHEN @Days < 1 THEN 1 WHEN @Days > 90 THEN 90 ELSE @Days END;
    DECLARE @since DATETIME2 = DATEADD(DAY, -(@d - 1), DATEADD(DAY, DATEDIFF(DAY, 0, SYSUTCDATETIME()), 0));

    SELECT CONVERT(VARCHAR(10), CreatedAt, 23) AS [Date],
           COUNT(*) AS Requests,
           ISNULL(SUM(CAST(TotalTokens AS BIGINT)), 0) AS Tokens,
           ISNULL(SUM(CASE WHEN Succeeded = 0 THEN 1 ELSE 0 END), 0) AS Errors,
           ISNULL(AVG(CASE WHEN LatencyMs > 0 THEN LatencyMs ELSE NULL END), 0) AS AvgLatencyMs
    FROM dbo.ApiUsageLogs
    WHERE CreatedAt >= @since
      AND (@ProjectId IS NULL OR ProjectId = @ProjectId)
    GROUP BY CONVERT(VARCHAR(10), CreatedAt, 23)
    ORDER BY [Date] ASC;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Usage_GetByProject
    @ProjectId INT = NULL,
    @Days      INT = 7
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @d INT = CASE WHEN @Days < 1 THEN 1 WHEN @Days > 90 THEN 90 ELSE @Days END;
    DECLARE @since DATETIME2 = DATEADD(DAY, -(@d - 1), DATEADD(DAY, DATEDIFF(DAY, 0, SYSUTCDATETIME()), 0));

    SELECT l.ProjectId,
           ISNULL(p.ProjectCode, N'SYSTEM') AS ProjectCode,
           ISNULL(p.ProjectName, N'System / Indexing') AS ProjectName,
           COUNT(*) AS Requests,
           ISNULL(SUM(CAST(l.TotalTokens AS BIGINT)), 0) AS Tokens,
           ISNULL(AVG(CASE WHEN l.LatencyMs > 0 THEN l.LatencyMs ELSE NULL END), 0) AS AvgLatencyMs
    FROM dbo.ApiUsageLogs l
    LEFT JOIN dbo.Projects p ON p.ProjectId = l.ProjectId
    WHERE l.CreatedAt >= @since
      AND (@ProjectId IS NULL OR l.ProjectId = @ProjectId)
    GROUP BY l.ProjectId, p.ProjectCode, p.ProjectName
    ORDER BY Tokens DESC, Requests DESC;
END;
GO
