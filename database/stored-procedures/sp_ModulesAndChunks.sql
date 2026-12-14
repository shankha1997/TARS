/* =====================================================================================
   TARS Studio — Modules, Documents & Chunks Stored Procedures
   ===================================================================================== */
USE TarsChatbotStudioDb;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Modules_GetByProject
    @ProjectId INT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT m.ModuleId,
           m.ProjectId,
           m.ModuleName,
           m.Description,
           m.Tags,
           m.RoutePattern,
           m.BrdFileName,
           m.ChunkCount,
           m.BrdPageCount,
           m.BrdOcrPages,
           m.UploadedAt,
           (SELECT COUNT(*) FROM dbo.ModuleDocImages i WHERE i.ModuleId = m.ModuleId) AS ImageCount
    FROM dbo.ProjectModules m
    WHERE m.ProjectId = @ProjectId
    ORDER BY m.ModuleName;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Modules_GetById
    @ModuleId INT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT m.ModuleId,
           m.ProjectId,
           m.ModuleName,
           m.Description,
           m.Tags,
           m.RoutePattern,
           m.BrdFileName,
           m.ChunkCount,
           m.BrdPageCount,
           m.BrdOcrPages,
           m.UploadedAt,
           (SELECT COUNT(*) FROM dbo.ModuleDocImages i WHERE i.ModuleId = m.ModuleId) AS ImageCount
    FROM dbo.ProjectModules m
    WHERE m.ModuleId = @ModuleId;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Modules_Create
    @ProjectId    INT,
    @ModuleName   NVARCHAR(200),
    @Description  NVARCHAR(500) = NULL,
    @Tags         NVARCHAR(500) = NULL,
    @RoutePattern NVARCHAR(300) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    INSERT INTO dbo.ProjectModules (ProjectId, ModuleName, Description, Tags, RoutePattern)
    OUTPUT INSERTED.ModuleId
    VALUES (@ProjectId, @ModuleName, @Description, @Tags, @RoutePattern);
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Modules_Update
    @ProjectId    INT,
    @ModuleId     INT,
    @ModuleName   NVARCHAR(200),
    @Description  NVARCHAR(500) = NULL,
    @Tags         NVARCHAR(500) = NULL,
    @RoutePattern NVARCHAR(300) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE dbo.ProjectModules
    SET ModuleName   = @ModuleName,
        Description  = @Description,
        Tags         = @Tags,
        RoutePattern = @RoutePattern
    WHERE ModuleId = @ModuleId AND ProjectId = @ProjectId;

    SELECT @@ROWCOUNT AS AffectedRows;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Modules_Delete
    @ProjectId INT,
    @ModuleId  INT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @ownTran BIT = CASE WHEN @@TRANCOUNT = 0 THEN 1 ELSE 0 END;
    IF @ownTran = 1 BEGIN TRANSACTION;
    ELSE SAVE TRANSACTION SpModulesDelete;

    BEGIN TRY
        UPDATE dbo.ChatSessions
        SET ModuleId = NULL
        WHERE ModuleId = @ModuleId;

        DELETE FROM dbo.ProjectModules
        WHERE ModuleId = @ModuleId AND ProjectId = @ProjectId;

        DECLARE @affected INT = @@ROWCOUNT;

        IF @ownTran = 1 COMMIT TRANSACTION;
        SELECT @affected AS AffectedRows;
    END TRY
    BEGIN CATCH
        IF @ownTran = 1
        BEGIN
            IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        END
        ELSE IF XACT_STATE() = 1
        BEGIN
            ROLLBACK TRANSACTION SpModulesDelete;
        END
        ;THROW;
    END CATCH
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Modules_GetOrCreateDefault
    @ProjectId INT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @ownTran BIT = CASE WHEN @@TRANCOUNT = 0 THEN 1 ELSE 0 END;
    IF @ownTran = 1 BEGIN TRANSACTION;
    ELSE SAVE TRANSACTION SpModulesDefault;

    BEGIN TRY
        DECLARE @lockCheck INT;
        SELECT @lockCheck = ProjectId
        FROM dbo.Projects WITH (UPDLOCK, HOLDLOCK)
        WHERE ProjectId = @ProjectId;

        DECLARE @moduleId INT;
        SELECT TOP 1 @moduleId = ModuleId
        FROM dbo.ProjectModules
        WHERE ProjectId = @ProjectId
        ORDER BY ModuleId;

        IF @moduleId IS NULL
        BEGIN
            INSERT INTO dbo.ProjectModules (ProjectId, ModuleName, Description)
            VALUES (@ProjectId, N'Project Knowledge', N'Default project document library');

            SET @moduleId = SCOPE_IDENTITY();
        END

        IF @ownTran = 1 COMMIT TRANSACTION;
        SELECT @moduleId AS ModuleId;
    END TRY
    BEGIN CATCH
        IF @ownTran = 1
        BEGIN
            IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        END
        ELSE IF XACT_STATE() = 1
        BEGIN
            ROLLBACK TRANSACTION SpModulesDefault;
        END
        ;THROW;
    END CATCH
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Documents_List
    @ProjectId INT = NULL,
    @ModuleId  INT = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT g.ModuleId,
           g.FileName,
           g.ChunkCount,
           (SELECT COUNT(*)
            FROM dbo.ModuleDocImages i
            WHERE i.ModuleId = g.ModuleId AND i.DocumentName = g.FileName) AS ImageCount,
           u.PageCount,
           u.OcrPages,
           u.EmbeddingMode,
           u.UploadedAt
    FROM (
        SELECT d.ModuleId,
               d.DocumentName AS FileName,
               COUNT(*) AS ChunkCount,
               MIN(d.ChunkId) AS FirstChunk
        FROM dbo.ModuleDocChunks d
        JOIN dbo.ProjectModules m ON m.ModuleId = d.ModuleId
        WHERE (@ProjectId IS NULL OR m.ProjectId = @ProjectId)
          AND (@ModuleId  IS NULL OR d.ModuleId  = @ModuleId)
        GROUP BY d.ModuleId, d.DocumentName
    ) g
    OUTER APPLY (
        SELECT TOP 1 b.PageCount, b.OcrPages, b.EmbeddingMode, b.UploadedAt
        FROM dbo.BrdUploads b
        WHERE b.ModuleId = g.ModuleId
          AND b.FileName = g.FileName
          AND b.Status   = N'Indexed'
        ORDER BY b.UploadedAt DESC, b.UploadId DESC
    ) u
    ORDER BY g.ModuleId, g.FirstChunk;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Documents_FindModuleIds
    @ProjectId INT,
    @FileName  NVARCHAR(255)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT DISTINCT m.ModuleId
    FROM dbo.ProjectModules m
    WHERE m.ProjectId = @ProjectId
      AND (
           EXISTS (SELECT 1 FROM dbo.ModuleDocChunks d WHERE d.ModuleId = m.ModuleId AND d.DocumentName = @FileName)
        OR EXISTS (SELECT 1 FROM dbo.ModuleDocImages i WHERE i.ModuleId = m.ModuleId AND i.DocumentName = @FileName)
        OR EXISTS (SELECT 1 FROM dbo.ModuleDocumentFiles f WHERE f.ModuleId = m.ModuleId AND f.FileName = @FileName)
      );
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Documents_GetMatchingNames
    @ModuleId INT,
    @FileName NVARCHAR(255)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT DISTINCT DocumentName
    FROM dbo.ModuleDocChunks
    WHERE ModuleId = @ModuleId
      AND DocumentName = @FileName
      AND DocumentName IS NOT NULL;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Documents_RemoveByModule
    @ModuleId INT,
    @FileName NVARCHAR(255)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @ownTran BIT = CASE WHEN @@TRANCOUNT = 0 THEN 1 ELSE 0 END;
    IF @ownTran = 1 BEGIN TRANSACTION;
    ELSE SAVE TRANSACTION SpDocRemoveMod;

    BEGIN TRY
        DECLARE @lockCheck INT;
        SELECT @lockCheck = ModuleId
        FROM dbo.ProjectModules WITH (UPDLOCK, HOLDLOCK)
        WHERE ModuleId = @ModuleId;

        DELETE FROM dbo.ModuleDocChunks
        WHERE ModuleId = @ModuleId AND DocumentName = @FileName;
        DECLARE @deletedChunks INT = @@ROWCOUNT;

        DELETE FROM dbo.ModuleDocImages
        WHERE ModuleId = @ModuleId AND DocumentName = @FileName;

        DELETE FROM dbo.ModuleDocumentFiles
        WHERE ModuleId = @ModuleId AND FileName = @FileName;

        IF @deletedChunks > 0
        BEGIN
            DECLARE @latestFile       NVARCHAR(255);
            DECLARE @latestUploadedAt DATETIME2;
            DECLARE @totalChunks      INT;
            DECLARE @totalPages       INT;
            DECLARE @totalOcr         INT;

            ;WITH Docs AS (
                SELECT d.DocumentName AS FileName,
                       COUNT(*) AS ChunkCount,
                       u.PageCount,
                       u.OcrPages,
                       u.UploadedAt
                FROM dbo.ModuleDocChunks d
                OUTER APPLY (
                    SELECT TOP 1 b.PageCount, b.OcrPages, b.UploadedAt
                    FROM dbo.BrdUploads b
                    WHERE b.ModuleId = d.ModuleId
                      AND b.FileName = d.DocumentName
                      AND b.Status = N'Indexed'
                    ORDER BY b.UploadedAt DESC, b.UploadId DESC
                ) u
                WHERE d.ModuleId = @ModuleId
                GROUP BY d.DocumentName, u.PageCount, u.OcrPages, u.UploadedAt
            )
            SELECT TOP 1
                @latestFile = FileName,
                @latestUploadedAt = UploadedAt
            FROM Docs
            ORDER BY UploadedAt DESC;

            SELECT @totalChunks = ISNULL(SUM(ChunkCount), 0),
                   @totalPages  = CASE WHEN COUNT(PageCount) > 0 THEN SUM(ISNULL(PageCount, 0)) ELSE NULL END,
                   @totalOcr    = CASE WHEN COUNT(OcrPages) > 0 THEN SUM(ISNULL(OcrPages, 0)) ELSE NULL END
            FROM (
                SELECT d.DocumentName,
                       COUNT(*) AS ChunkCount,
                       u.PageCount,
                       u.OcrPages
                FROM dbo.ModuleDocChunks d
                OUTER APPLY (
                    SELECT TOP 1 b.PageCount, b.OcrPages
                    FROM dbo.BrdUploads b
                    WHERE b.ModuleId = d.ModuleId
                      AND b.FileName = d.DocumentName
                      AND b.Status = N'Indexed'
                    ORDER BY b.UploadedAt DESC, b.UploadId DESC
                ) u
                WHERE d.ModuleId = @ModuleId
                GROUP BY d.DocumentName, u.PageCount, u.OcrPages
            ) s;

            UPDATE dbo.ProjectModules
            SET BrdFileName  = @latestFile,
                ChunkCount   = ISNULL(@totalChunks, 0),
                UploadedAt   = @latestUploadedAt,
                BrdPageCount = @totalPages,
                BrdOcrPages  = @totalOcr
            WHERE ModuleId = @ModuleId;
        END

        IF @ownTran = 1 COMMIT TRANSACTION;
        SELECT @deletedChunks AS DeletedChunks;
    END TRY
    BEGIN CATCH
        IF @ownTran = 1
        BEGIN
            IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        END
        ELSE IF XACT_STATE() = 1
        BEGIN
            ROLLBACK TRANSACTION SpDocRemoveMod;
        END
        ;THROW;
    END CATCH
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Documents_RemoveByProject
    @ProjectId INT,
    @FileName  NVARCHAR(255)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @ownTran BIT = CASE WHEN @@TRANCOUNT = 0 THEN 1 ELSE 0 END;
    IF @ownTran = 1 BEGIN TRANSACTION;
    ELSE SAVE TRANSACTION SpDocRemoveProj;

    BEGIN TRY
        DECLARE @modIds TABLE (ModuleId INT PRIMARY KEY);
        INSERT INTO @modIds (ModuleId)
        SELECT DISTINCT m.ModuleId
        FROM dbo.ProjectModules m
        WHERE m.ProjectId = @ProjectId
          AND (
               EXISTS (SELECT 1 FROM dbo.ModuleDocChunks d WHERE d.ModuleId = m.ModuleId AND d.DocumentName = @FileName)
            OR EXISTS (SELECT 1 FROM dbo.ModuleDocImages i WHERE i.ModuleId = m.ModuleId AND i.DocumentName = @FileName)
            OR EXISTS (SELECT 1 FROM dbo.ModuleDocumentFiles f WHERE f.ModuleId = m.ModuleId AND f.FileName = @FileName)
          );

        DECLARE @anyRemoved BIT = 0;
        DECLARE @mid INT;
        DECLARE cur CURSOR LOCAL FAST_FORWARD FOR SELECT ModuleId FROM @modIds;
        OPEN cur;
        FETCH NEXT FROM cur INTO @mid;
        WHILE @@FETCH_STATUS = 0
        BEGIN
            DECLARE @res TABLE (DeletedChunks INT);
            INSERT INTO @res (DeletedChunks)
            EXEC dbo.usp_Documents_RemoveByModule @ModuleId = @mid, @FileName = @FileName;

            IF EXISTS (SELECT 1 FROM @res WHERE DeletedChunks > 0)
                SET @anyRemoved = 1;

            DELETE FROM @res;
            FETCH NEXT FROM cur INTO @mid;
        END
        CLOSE cur;
        DEALLOCATE cur;

        IF @ownTran = 1 COMMIT TRANSACTION;
        SELECT @anyRemoved AS Removed;
    END TRY
    BEGIN CATCH
        IF CURSOR_STATUS('local', 'cur') >= -1
        BEGIN
            CLOSE cur;
            DEALLOCATE cur;
        END
        IF @ownTran = 1
        BEGIN
            IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        END
        ELSE IF XACT_STATE() = 1
        BEGIN
            ROLLBACK TRANSACTION SpDocRemoveProj;
        END
        ;THROW;
    END CATCH
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Documents_ReplaceChunks
    @ModuleId  INT,
    @FileName  NVARCHAR(255),
    @PageCount INT,
    @OcrPages  INT,
    @Chunks    dbo.ChunkInsertTableType READONLY
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @ownTran BIT = CASE WHEN @@TRANCOUNT = 0 THEN 1 ELSE 0 END;
    IF @ownTran = 1 BEGIN TRANSACTION;
    ELSE SAVE TRANSACTION SpDocReplaceChunks;

    BEGIN TRY
        DECLARE @lockCheck INT;
        SELECT @lockCheck = ModuleId
        FROM dbo.ProjectModules WITH (UPDLOCK, HOLDLOCK)
        WHERE ModuleId = @ModuleId;

        DELETE FROM dbo.ModuleDocChunks
        WHERE ModuleId = @ModuleId AND DocumentName = @FileName;

        DECLARE @insertedIds TABLE (ChunkId INT NOT NULL, ChunkIndex INT NOT NULL);

        INSERT INTO dbo.ModuleDocChunks
            (ModuleId, ChunkIndex, SectionTitle, ChunkText, StartPage, EndPage, DocumentName, ImageIdsJson)
        OUTPUT INSERTED.ChunkId, INSERTED.ChunkIndex INTO @insertedIds (ChunkId, ChunkIndex)
        SELECT @ModuleId, c.ChunkIndex, c.SectionTitle, c.ChunkText, c.StartPage, c.EndPage, @FileName, c.ImageIdsJson
        FROM @Chunks c
        ORDER BY c.ChunkIndex;

        DECLARE @now DATETIME2 = SYSUTCDATETIME();
        DECLARE @newChunkCount INT = (SELECT COUNT(*) FROM @Chunks);

        DECLARE @latestFile       NVARCHAR(255);
        DECLARE @latestUploadedAt DATETIME2;
        DECLARE @totalChunks      INT;
        DECLARE @totalPages       INT;
        DECLARE @totalOcr         INT;

        ;WITH OtherDocs AS (
            SELECT d.DocumentName AS FileName,
                   COUNT(*) AS ChunkCount,
                   u.PageCount,
                   u.OcrPages,
                   u.UploadedAt
            FROM dbo.ModuleDocChunks d
            OUTER APPLY (
                SELECT TOP 1 b.PageCount, b.OcrPages, b.UploadedAt
                FROM dbo.BrdUploads b
                WHERE b.ModuleId = d.ModuleId
                  AND b.FileName = d.DocumentName
                  AND b.Status   = N'Indexed'
                ORDER BY b.UploadedAt DESC, b.UploadId DESC
            ) u
            WHERE d.ModuleId = @ModuleId
              AND d.DocumentName <> @FileName
            GROUP BY d.DocumentName, u.PageCount, u.OcrPages, u.UploadedAt
        ),
        AllDocs AS (
            SELECT FileName, ChunkCount, PageCount, OcrPages, UploadedAt FROM OtherDocs
            UNION ALL
            SELECT @FileName, @newChunkCount, @PageCount, @OcrPages, @now
        )
        SELECT TOP 1
            @latestFile       = FileName,
            @latestUploadedAt = UploadedAt
        FROM AllDocs
        ORDER BY UploadedAt DESC;

        SELECT @totalChunks = ISNULL(SUM(ChunkCount), 0),
               @totalPages  = CASE WHEN COUNT(PageCount) > 0 THEN SUM(ISNULL(PageCount, 0)) ELSE NULL END,
               @totalOcr    = CASE WHEN COUNT(OcrPages)  > 0 THEN SUM(ISNULL(OcrPages, 0))  ELSE NULL END
        FROM (
            SELECT d.DocumentName,
                   COUNT(*) AS ChunkCount,
                   u.PageCount,
                   u.OcrPages
            FROM dbo.ModuleDocChunks d
            OUTER APPLY (
                SELECT TOP 1 b.PageCount, b.OcrPages
                FROM dbo.BrdUploads b
                WHERE b.ModuleId = d.ModuleId
                  AND b.FileName = d.DocumentName
                  AND b.Status   = N'Indexed'
                ORDER BY b.UploadedAt DESC, b.UploadId DESC
            ) u
            WHERE d.ModuleId = @ModuleId
              AND d.DocumentName <> @FileName
            GROUP BY d.DocumentName, u.PageCount, u.OcrPages
            UNION ALL
            SELECT @FileName, @newChunkCount, @PageCount, @OcrPages
        ) s;

        UPDATE dbo.ProjectModules
        SET BrdFileName  = @latestFile,
            ChunkCount   = ISNULL(@totalChunks, 0),
            UploadedAt   = @latestUploadedAt,
            BrdPageCount = @totalPages,
            BrdOcrPages  = @totalOcr
        WHERE ModuleId = @ModuleId;

        IF @ownTran = 1 COMMIT TRANSACTION;

        SELECT ChunkId, ChunkIndex
        FROM @insertedIds
        ORDER BY ChunkIndex;
    END TRY
    BEGIN CATCH
        IF @ownTran = 1
        BEGIN
            IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        END
        ELSE IF XACT_STATE() = 1
        BEGIN
            ROLLBACK TRANSACTION SpDocReplaceChunks;
        END
        ;THROW;
    END CATCH
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Chunks_GetByModule
    @ModuleId INT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT ChunkId, ModuleId, ChunkIndex, SectionTitle, ChunkText, StartPage, EndPage, DocumentName, ImageIdsJson
    FROM dbo.ModuleDocChunks
    WHERE ModuleId = @ModuleId
    ORDER BY DocumentName, ChunkIndex;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Chunks_GetProjectChunks
    @ProjectId INT,
    @ModuleId  INT = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT d.ChunkId, d.ModuleId, m.ModuleName, d.ChunkIndex, d.SectionTitle, d.ChunkText, d.StartPage, d.EndPage, d.DocumentName, d.ImageIdsJson
    FROM dbo.ModuleDocChunks d
    JOIN dbo.ProjectModules m ON m.ModuleId = d.ModuleId
    WHERE m.ProjectId = @ProjectId
      AND (@ModuleId IS NULL OR d.ModuleId = @ModuleId)
    ORDER BY d.ModuleId, d.DocumentName, d.ChunkIndex;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Chunks_GetByIds
    @Ids dbo.IntIdList READONLY
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT d.ChunkId, d.ModuleId, m.ModuleName, d.ChunkIndex, d.SectionTitle, d.ChunkText, d.StartPage, d.EndPage, d.DocumentName, d.ImageIdsJson
    FROM dbo.ModuleDocChunks d
    JOIN dbo.ProjectModules m ON m.ModuleId = d.ModuleId
    JOIN @Ids i ON i.Id = d.ChunkId;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Chunks_GetBySectionFamily
    @ModuleId      INT,
    @DocumentName  NVARCHAR(255) = NULL,
    @SectionFamily NVARCHAR(255) = NULL,
    @FamilyPrefix  NVARCHAR(300) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @SectionFamily IS NULL OR @SectionFamily = N''
    BEGIN
        SELECT d.ChunkId, d.ModuleId, m.ModuleName, d.ChunkIndex, d.SectionTitle, d.ChunkText, d.StartPage, d.EndPage, d.DocumentName, d.ImageIdsJson
        FROM dbo.ModuleDocChunks d
        JOIN dbo.ProjectModules m ON m.ModuleId = d.ModuleId
        WHERE d.ModuleId = @ModuleId
          AND ((@DocumentName IS NULL AND d.DocumentName IS NULL) OR d.DocumentName = @DocumentName)
          AND (d.SectionTitle IS NULL OR d.SectionTitle = N'')
        ORDER BY d.ChunkIndex;
    END
    ELSE
    BEGIN
        SELECT d.ChunkId, d.ModuleId, m.ModuleName, d.ChunkIndex, d.SectionTitle, d.ChunkText, d.StartPage, d.EndPage, d.DocumentName, d.ImageIdsJson
        FROM dbo.ModuleDocChunks d
        JOIN dbo.ProjectModules m ON m.ModuleId = d.ModuleId
        WHERE d.ModuleId = @ModuleId
          AND ((@DocumentName IS NULL AND d.DocumentName IS NULL) OR d.DocumentName = @DocumentName)
          AND (d.SectionTitle = @SectionFamily OR d.SectionTitle LIKE @FamilyPrefix ESCAPE N'\')
        ORDER BY d.ChunkIndex;
    END
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Chunks_GetProjectFiltered
    @ProjectId    INT,
    @DocumentName NVARCHAR(255) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT d.ChunkId, d.ModuleId, m.ModuleName, d.ChunkIndex, d.SectionTitle, d.ChunkText, d.StartPage, d.EndPage, d.DocumentName, d.ImageIdsJson
    FROM dbo.ModuleDocChunks d
    JOIN dbo.ProjectModules m ON m.ModuleId = d.ModuleId
    WHERE m.ProjectId = @ProjectId
      AND (@DocumentName IS NULL OR d.DocumentName = @DocumentName)
    ORDER BY d.DocumentName, d.ChunkIndex;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Chunks_GetProjectSearchMeta
    @ProjectId INT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT d.ModuleId, m.ModuleName, d.DocumentName, d.SectionTitle, d.ChunkText
    FROM dbo.ModuleDocChunks d
    JOIN dbo.ProjectModules m ON m.ModuleId = d.ModuleId
    WHERE m.ProjectId = @ProjectId
    ORDER BY d.ModuleId, d.DocumentName, d.ChunkIndex;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Chunks_GetModuleVocabulary
    @ModuleId INT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT SectionTitle, ChunkText
    FROM dbo.ModuleDocChunks
    WHERE ModuleId = @ModuleId
    ORDER BY DocumentName, ChunkIndex;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Chunks_GetAllForBackfill
    @BatchSize    INT,
    @AfterChunkId INT,
    @ProjectId    INT = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @top INT = CASE WHEN @BatchSize < 1 THEN 1 ELSE @BatchSize END;

    SELECT TOP (@top)
           d.ChunkId, d.ModuleId, m.ProjectId, m.ModuleName, d.ChunkIndex,
           d.SectionTitle, d.ChunkText, d.StartPage, d.EndPage, d.DocumentName, d.ImageIdsJson
    FROM dbo.ModuleDocChunks d
    JOIN dbo.ProjectModules m ON m.ModuleId = d.ModuleId
    WHERE d.ChunkId > @AfterChunkId
      AND (@ProjectId IS NULL OR m.ProjectId = @ProjectId)
    ORDER BY d.ChunkId;
END;
GO
