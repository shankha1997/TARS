/* =====================================================================================
   TARS Studio — Document Files Stored Procedures
   ===================================================================================== */
USE TarsChatbotStudioDb;
GO

CREATE OR ALTER PROCEDURE dbo.usp_DocumentFiles_Save
    @ModuleId    INT,
    @FileName    NVARCHAR(255),
    @ContentType NVARCHAR(100),
    @SizeBytes   BIGINT,
    @Sha256      CHAR(64),
    @Content     VARBINARY(MAX)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @ownTran BIT = CASE WHEN @@TRANCOUNT = 0 THEN 1 ELSE 0 END;
    IF @ownTran = 1 BEGIN TRANSACTION;
    ELSE SAVE TRANSACTION SpDocFilesSave;

    BEGIN TRY
        DELETE FROM dbo.ModuleDocumentFiles
        WHERE ModuleId = @ModuleId AND FileName = @FileName;

        INSERT INTO dbo.ModuleDocumentFiles
            (ModuleId, FileName, ContentType, SizeBytes, Sha256, Content)
        VALUES
            (@ModuleId, @FileName, @ContentType, @SizeBytes, @Sha256, @Content);

        IF @ownTran = 1 COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF @ownTran = 1
        BEGIN
            IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        END
        ELSE IF XACT_STATE() = 1
        BEGIN
            ROLLBACK TRANSACTION SpDocFilesSave;
        END
        ;THROW;
    END CATCH
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_DocumentFiles_Get
    @ModuleId INT,
    @FileName NVARCHAR(255)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT ModuleId, FileName, ContentType, SizeBytes, Sha256, Content
    FROM dbo.ModuleDocumentFiles
    WHERE ModuleId = @ModuleId AND FileName = @FileName;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_DocumentFiles_ListByProject
    @ProjectId INT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT f.ModuleId, f.FileName, f.SizeBytes
    FROM dbo.ModuleDocumentFiles f
    JOIN dbo.ProjectModules m ON m.ModuleId = f.ModuleId
    WHERE m.ProjectId = @ProjectId
    ORDER BY f.ModuleId, f.FileName;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_DocumentFiles_ListByModule
    @ModuleId INT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT FileName
    FROM dbo.ModuleDocumentFiles
    WHERE ModuleId = @ModuleId
    ORDER BY FileName;
END;
GO
