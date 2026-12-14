/* =====================================================================================
   TARS Studio — BRD Uploads Audit Log Stored Procedures
   ===================================================================================== */
USE TarsChatbotStudioDb;
GO

CREATE OR ALTER PROCEDURE dbo.usp_BrdUploads_AddIndexed
    @ModuleId      INT,
    @FileName      NVARCHAR(255),
    @FileSizeBytes BIGINT,
    @PageCount     INT,
    @OcrPages      INT,
    @SkippedPages  INT,
    @ChunkCount    INT,
    @EmbeddingMode NVARCHAR(20)  = NULL,
    @WarningsJson  NVARCHAR(MAX) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    INSERT INTO dbo.BrdUploads
        (ModuleId, FileName, FileSizeBytes, Status, PageCount, OcrPages, SkippedPages, ChunkCount, EmbeddingMode, WarningsJson)
    VALUES
        (@ModuleId, @FileName, @FileSizeBytes, N'Indexed', @PageCount, @OcrPages, @SkippedPages, @ChunkCount, @EmbeddingMode, @WarningsJson);
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_BrdUploads_AddFailed
    @ModuleId      INT,
    @FileName      NVARCHAR(255),
    @FileSizeBytes BIGINT,
    @Error         NVARCHAR(500)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    INSERT INTO dbo.BrdUploads
        (ModuleId, FileName, FileSizeBytes, Status, Error)
    VALUES
        (@ModuleId, @FileName, @FileSizeBytes, N'Failed', @Error);
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_BrdUploads_ListByProject
    @ProjectId INT,
    @ModuleId  INT = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT u.UploadId,
           u.ModuleId,
           m.ModuleName,
           u.FileName,
           u.FileSizeBytes,
           u.Status,
           u.Error,
           u.PageCount,
           u.OcrPages,
           u.SkippedPages,
           u.ChunkCount,
           u.EmbeddingMode,
           u.WarningsJson,
           u.UploadedAt,
           CAST(CASE WHEN u.Status = N'Indexed' AND latest.UploadId = u.UploadId
                     AND EXISTS (SELECT 1 FROM dbo.ModuleDocChunks d WHERE d.ModuleId = u.ModuleId AND d.DocumentName = u.FileName)
                     THEN 1 ELSE 0 END AS BIT) AS IsCurrent,
           CAST(CASE WHEN u.Status = N'Indexed' AND latest.UploadId <> u.UploadId THEN 1 ELSE 0 END AS BIT) AS IsReplaced
    FROM dbo.BrdUploads u
    JOIN dbo.ProjectModules m ON m.ModuleId = u.ModuleId
    OUTER APPLY (
        SELECT TOP 1 x.UploadId
        FROM dbo.BrdUploads x
        WHERE x.ModuleId = u.ModuleId
          AND x.FileName = u.FileName
          AND x.Status = N'Indexed'
        ORDER BY x.UploadedAt DESC, x.UploadId DESC
    ) latest
    WHERE m.ProjectId = @ProjectId
      AND (@ModuleId IS NULL OR u.ModuleId = @ModuleId)
    ORDER BY u.UploadedAt DESC, u.UploadId DESC;
END;
GO
