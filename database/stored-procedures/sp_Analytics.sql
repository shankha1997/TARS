/* =====================================================================================
   TARS Studio — Analytics Stored Procedures (read-only)
   Spec: docs/sdd/specs/analytics-page.md
   ===================================================================================== */
USE TarsChatbotStudioDb;
GO

/* @From/@To/@PrevFrom are UTC (CreatedAt columns are SYSUTCDATETIME()).
   @TzOffsetMinutes shifts timestamps to the server's local time for series and heatmap buckets.
   Result sets, in order:
     1 Overview (one row per period, IsCurrent 1/0)   2 Series        3 Heatmap
     4 Breakdowns (Dimension model|operation|project) 5 ByStatus      6 ChatReasons
     7 ScoreBuckets (raw FLOOR(TopScore*10))          8 ChatByMode    9 ChatBySource
    10 SessionLengths (raw MessageCount)              11 KnowledgeTotals
    12 KnowledgeGroups (Dimension status|embedding)   13 KnowledgePerProject  14 RecentErrors */
CREATE OR ALTER PROCEDURE dbo.usp_Analytics_Get
    @From            DATETIME2,
    @To              DATETIME2,
    @PrevFrom        DATETIME2,
    @ProjectId       INT = NULL,
    @Hourly          BIT = 0,
    @TzOffsetMinutes INT = 0
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @periods TABLE (IsCurrent BIT NOT NULL, F DATETIME2 NOT NULL, T DATETIME2 NOT NULL);
    INSERT INTO @periods VALUES (1, @From, @To), (0, @PrevFrom, @From);

    /* 1 Overview */
    SELECT p.IsCurrent,
           a.Requests, a.PromptTokens, a.OutputTokens, a.TotalTokens, a.FailedRequests, a.AvgLatencyMs,
           ISNULL(p95.P95LatencyMs, 0) AS P95LatencyMs,
           s.Sessions,
           m.Messages, m.GroundedAnswers, m.RefusedAnswers, m.AvgTopScore, m.AvgAnswerTokens, m.AvgAnswerLatencyMs,
           u.Uploads
    FROM @periods p
    CROSS APPLY (
        SELECT COUNT(*) AS Requests,
               ISNULL(SUM(CAST(l.PromptTokens AS BIGINT)), 0) AS PromptTokens,
               ISNULL(SUM(CAST(l.OutputTokens AS BIGINT)), 0) AS OutputTokens,
               ISNULL(SUM(CAST(l.TotalTokens AS BIGINT)), 0) AS TotalTokens,
               ISNULL(SUM(CASE WHEN l.Succeeded = 0 THEN 1 ELSE 0 END), 0) AS FailedRequests,
               ISNULL(AVG(NULLIF(l.LatencyMs, 0)), 0) AS AvgLatencyMs
        FROM dbo.ApiUsageLogs l
        WHERE l.CreatedAt >= p.F AND l.CreatedAt < p.T
          AND (@ProjectId IS NULL OR l.ProjectId = @ProjectId)) a
    OUTER APPLY (
        SELECT TOP 1 PERCENTILE_DISC(0.95) WITHIN GROUP (ORDER BY NULLIF(l.LatencyMs, 0)) OVER () AS P95LatencyMs
        FROM dbo.ApiUsageLogs l
        WHERE l.CreatedAt >= p.F AND l.CreatedAt < p.T
          AND (@ProjectId IS NULL OR l.ProjectId = @ProjectId)) p95
    CROSS APPLY (
        SELECT COUNT(*) AS Sessions
        FROM dbo.ChatSessions cs
        WHERE cs.CreatedAt >= p.F AND cs.CreatedAt < p.T
          AND (@ProjectId IS NULL OR cs.ProjectId = @ProjectId)) s
    CROSS APPLY (
        SELECT COUNT(*) AS Messages,
               ISNULL(SUM(CASE WHEN cm.InScope = 1 THEN 1 ELSE 0 END), 0) AS GroundedAnswers,
               ISNULL(SUM(CASE WHEN cm.InScope = 0 THEN 1 ELSE 0 END), 0) AS RefusedAnswers,
               AVG(cm.TopScore) AS AvgTopScore,
               ISNULL(AVG(CAST(cm.TotalTokens AS BIGINT)), 0) AS AvgAnswerTokens,
               ISNULL(AVG(NULLIF(cm.LatencyMs, 0)), 0) AS AvgAnswerLatencyMs
        FROM dbo.ChatMessages cm
        JOIN dbo.ChatSessions cs ON cs.SessionId = cm.SessionId
        WHERE cm.Role = N'assistant'
          AND cm.CreatedAt >= p.F AND cm.CreatedAt < p.T
          AND (@ProjectId IS NULL OR cs.ProjectId = @ProjectId)) m
    CROSS APPLY (
        SELECT COUNT(*) AS Uploads
        FROM dbo.BrdUploads b
        JOIN dbo.ProjectModules pm ON pm.ModuleId = b.ModuleId
        WHERE b.UploadedAt >= p.F AND b.UploadedAt < p.T
          AND (@ProjectId IS NULL OR pm.ProjectId = @ProjectId)) u;

    /* 2 Series (bucket start in local time) */
    SELECT x.Bucket,
           COUNT(*) AS Requests,
           ISNULL(SUM(CAST(l.PromptTokens AS BIGINT)), 0) AS PromptTokens,
           ISNULL(SUM(CAST(l.OutputTokens AS BIGINT)), 0) AS OutputTokens,
           ISNULL(SUM(CASE WHEN l.Succeeded = 0 THEN 1 ELSE 0 END), 0) AS Errors,
           ISNULL(AVG(NULLIF(l.LatencyMs, 0)), 0) AS AvgLatencyMs
    FROM dbo.ApiUsageLogs l
    CROSS APPLY (SELECT DATEADD(MINUTE, @TzOffsetMinutes, l.CreatedAt) AS LocalAt) t
    CROSS APPLY (SELECT CASE WHEN @Hourly = 1
                             THEN DATEADD(HOUR, DATEDIFF(HOUR, CAST('19000101' AS DATETIME2), t.LocalAt), CAST('19000101' AS DATETIME2))
                             ELSE CAST(CAST(t.LocalAt AS DATE) AS DATETIME2) END AS Bucket) x
    WHERE l.CreatedAt >= @From AND l.CreatedAt < @To
      AND (@ProjectId IS NULL OR l.ProjectId = @ProjectId)
    GROUP BY x.Bucket
    ORDER BY x.Bucket;

    /* 3 Heatmap: weekday 0 = Sunday (1900-01-07 was a Sunday; independent of DATEFIRST) */
    SELECT DATEDIFF(DAY, CAST('19000107' AS DATETIME2), t.LocalAt) % 7 AS Weekday,
           DATEPART(HOUR, t.LocalAt) AS [Hour],
           COUNT(*) AS Requests
    FROM dbo.ApiUsageLogs l
    CROSS APPLY (SELECT DATEADD(MINUTE, @TzOffsetMinutes, l.CreatedAt) AS LocalAt) t
    WHERE l.CreatedAt >= @From AND l.CreatedAt < @To
      AND (@ProjectId IS NULL OR l.ProjectId = @ProjectId)
    GROUP BY DATEDIFF(DAY, CAST('19000107' AS DATETIME2), t.LocalAt) % 7, DATEPART(HOUR, t.LocalAt)
    ORDER BY Weekday, [Hour];

    /* 4 Breakdowns */
    ;WITH b AS (
        SELECT l.ModelId, l.Operation,
               ISNULL(pr.ProjectCode, N'unassigned') AS ProjectCode,
               ISNULL(pr.ProjectName, N'Unassigned') AS ProjectName,
               l.PromptTokens, l.OutputTokens, l.TotalTokens, NULLIF(l.LatencyMs, 0) AS Lat, l.Succeeded
        FROM dbo.ApiUsageLogs l
        LEFT JOIN dbo.Projects pr ON pr.ProjectId = l.ProjectId
        WHERE l.CreatedAt >= @From AND l.CreatedAt < @To
          AND (@ProjectId IS NULL OR l.ProjectId = @ProjectId)
    ), d AS (
        SELECT N'model' AS Dimension, ModelId AS [Key], ModelId AS Label, PromptTokens, OutputTokens, TotalTokens, Lat, Succeeded FROM b
        UNION ALL
        SELECT N'operation', Operation, Operation, PromptTokens, OutputTokens, TotalTokens, Lat, Succeeded FROM b
        UNION ALL
        SELECT N'project', ProjectCode, ProjectName, PromptTokens, OutputTokens, TotalTokens, Lat, Succeeded FROM b
    ), w AS (
        SELECT d.*, PERCENTILE_DISC(0.95) WITHIN GROUP (ORDER BY Lat) OVER (PARTITION BY Dimension, [Key]) AS P95
        FROM d
    )
    SELECT Dimension, [Key], MAX(Label) AS Label,
           COUNT(*) AS Requests,
           SUM(CAST(PromptTokens AS BIGINT)) AS PromptTokens,
           SUM(CAST(OutputTokens AS BIGINT)) AS OutputTokens,
           SUM(CAST(TotalTokens AS BIGINT)) AS TotalTokens,
           ISNULL(AVG(Lat), 0) AS AvgLatencyMs,
           ISNULL(MAX(P95), 0) AS P95LatencyMs,
           SUM(CASE WHEN Succeeded = 0 THEN 1 ELSE 0 END) AS Errors
    FROM w
    GROUP BY Dimension, [Key]
    ORDER BY Dimension, Requests DESC, [Key];

    /* 5 ByStatus */
    SELECT x.[Key], COUNT(*) AS [Count]
    FROM dbo.ApiUsageLogs l
    CROSS APPLY (SELECT CASE WHEN l.ErrorCode IS NULL OR l.ErrorCode = N''
                             THEN CAST(l.HttpStatus AS NVARCHAR(12))
                             ELSE CONCAT(l.HttpStatus, N' ', NCHAR(183), N' ', l.ErrorCode) END AS [Key]) x
    WHERE l.CreatedAt >= @From AND l.CreatedAt < @To
      AND (@ProjectId IS NULL OR l.ProjectId = @ProjectId)
    GROUP BY x.[Key]
    ORDER BY [Count] DESC, x.[Key];

    /* Assistant messages in the current period, scoped to the project through their session */
    DECLARE @answers TABLE (InScope BIT NULL, Reason NVARCHAR(60) NULL, TopScore FLOAT NULL, AnalysisMode NVARCHAR(40) NULL,
                            TotalTokens INT NULL, LatencyMs INT NULL, Source NVARCHAR(30) NOT NULL);
    INSERT INTO @answers
    SELECT cm.InScope, cm.Reason, cm.TopScore, cm.AnalysisMode, cm.TotalTokens, cm.LatencyMs, cs.Source
    FROM dbo.ChatMessages cm
    JOIN dbo.ChatSessions cs ON cs.SessionId = cm.SessionId
    WHERE cm.Role = N'assistant'
      AND cm.CreatedAt >= @From AND cm.CreatedAt < @To
      AND (@ProjectId IS NULL OR cs.ProjectId = @ProjectId);

    /* 6 ChatReasons */
    SELECT ISNULL(NULLIF(Reason, N''), N'unspecified') AS [Key], COUNT(*) AS [Count]
    FROM @answers
    WHERE InScope = 0
    GROUP BY ISNULL(NULLIF(Reason, N''), N'unspecified')
    ORDER BY [Count] DESC, [Key];

    /* 7 ScoreBuckets (index clamped to 0..9 in C#) */
    SELECT CAST(FLOOR(TopScore * 10) AS INT) AS BucketIndex, COUNT(*) AS [Count]
    FROM @answers
    WHERE TopScore IS NOT NULL
    GROUP BY CAST(FLOOR(TopScore * 10) AS INT);

    /* 8 ChatByMode */
    SELECT ISNULL(NULLIF(AnalysisMode, N''), N'unspecified') AS [Key],
           COUNT(*) AS [Count],
           ISNULL(AVG(CAST(TotalTokens AS BIGINT)), 0) AS AvgTokens,
           ISNULL(AVG(NULLIF(LatencyMs, 0)), 0) AS AvgLatencyMs
    FROM @answers
    GROUP BY ISNULL(NULLIF(AnalysisMode, N''), N'unspecified')
    ORDER BY [Count] DESC, [Key];

    /* 9 ChatBySource: sessions created in range, assistant messages in range */
    SELECT [Key], SUM(S) AS Sessions, SUM(M) AS Messages
    FROM (
        SELECT cs.Source AS [Key], 1 AS S, 0 AS M
        FROM dbo.ChatSessions cs
        WHERE cs.CreatedAt >= @From AND cs.CreatedAt < @To
          AND (@ProjectId IS NULL OR cs.ProjectId = @ProjectId)
        UNION ALL
        SELECT Source, 0, 1 FROM @answers
    ) x
    GROUP BY [Key]
    ORDER BY Messages DESC, Sessions DESC, [Key];

    /* 10 SessionLengths (raw MessageCount; labelled in C#) */
    SELECT cs.MessageCount, COUNT(*) AS [Count]
    FROM dbo.ChatSessions cs
    WHERE cs.CreatedAt >= @From AND cs.CreatedAt < @To
      AND (@ProjectId IS NULL OR cs.ProjectId = @ProjectId)
    GROUP BY cs.MessageCount;

    DECLARE @uploads TABLE (Status NVARCHAR(20) NOT NULL, EmbeddingMode NVARCHAR(20) NULL, PageCount INT NULL, OcrPages INT NULL,
                            SkippedPages INT NULL, ChunkCount INT NULL, FileSizeBytes BIGINT NULL);
    INSERT INTO @uploads
    SELECT b.Status, b.EmbeddingMode, b.PageCount, b.OcrPages, b.SkippedPages, b.ChunkCount, b.FileSizeBytes
    FROM dbo.BrdUploads b
    JOIN dbo.ProjectModules pm ON pm.ModuleId = b.ModuleId
    WHERE b.UploadedAt >= @From AND b.UploadedAt < @To
      AND (@ProjectId IS NULL OR pm.ProjectId = @ProjectId);

    /* 11 KnowledgeTotals */
    SELECT COUNT(*) AS Uploads,
           ISNULL(SUM(CAST(PageCount AS BIGINT)), 0) AS Pages,
           ISNULL(SUM(CAST(OcrPages AS BIGINT)), 0) AS OcrPages,
           ISNULL(SUM(CAST(SkippedPages AS BIGINT)), 0) AS SkippedPages,
           ISNULL(SUM(CAST(ChunkCount AS BIGINT)), 0) AS Chunks,
           ISNULL(SUM(FileSizeBytes), 0) AS TotalBytes,
           ISNULL(AVG(FileSizeBytes), 0) AS AvgBytes
    FROM @uploads;

    /* 12 KnowledgeGroups */
    SELECT N'status' AS Dimension, Status AS [Key], COUNT(*) AS [Count] FROM @uploads GROUP BY Status
    UNION ALL
    SELECT N'embedding', ISNULL(NULLIF(EmbeddingMode, N''), N'unspecified'), COUNT(*)
    FROM @uploads GROUP BY ISNULL(NULLIF(EmbeddingMode, N''), N'unspecified')
    ORDER BY Dimension, [Count] DESC, [Key];

    /* 13 KnowledgePerProject (current state, not the period) */
    SELECT pr.ProjectCode AS [Key], pr.ProjectName AS Label,
           ISNULL(dc.Documents, 0) AS Documents,
           ISNULL(dc.Chunks, 0) AS Chunks,
           ISNULL(di.Images, 0) AS Images
    FROM dbo.Projects pr
    OUTER APPLY (
        SELECT COUNT(DISTINCT d.DocumentName) AS Documents, COUNT(*) AS Chunks
        FROM dbo.ModuleDocChunks d
        JOIN dbo.ProjectModules pm ON pm.ModuleId = d.ModuleId
        WHERE pm.ProjectId = pr.ProjectId) dc
    OUTER APPLY (
        SELECT COUNT(*) AS Images
        FROM dbo.ModuleDocImages i
        JOIN dbo.ProjectModules pm ON pm.ModuleId = i.ModuleId
        WHERE pm.ProjectId = pr.ProjectId) di
    WHERE (@ProjectId IS NULL OR pr.ProjectId = @ProjectId)
    ORDER BY Chunks DESC, Documents DESC, pr.ProjectCode;

    /* 14 RecentErrors (latest 50 failed calls in range) */
    SELECT TOP (50) l.CreatedAt, pr.ProjectCode, l.Operation, l.ModelId, l.HttpStatus, l.ErrorCode, l.LatencyMs
    FROM dbo.ApiUsageLogs l
    LEFT JOIN dbo.Projects pr ON pr.ProjectId = l.ProjectId
    WHERE l.Succeeded = 0
      AND l.CreatedAt >= @From AND l.CreatedAt < @To
      AND (@ProjectId IS NULL OR l.ProjectId = @ProjectId)
    ORDER BY l.CreatedAt DESC, l.UsageId DESC;
END;
GO
