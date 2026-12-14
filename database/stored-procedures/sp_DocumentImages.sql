/* =====================================================================================
   TARS Studio — Document Images Stored Procedures
   ===================================================================================== */
USE TarsChatbotStudioDb;
GO

CREATE OR ALTER PROCEDURE dbo.usp_DocumentImages_Replace
    @ModuleId     INT,
    @DocumentName NVARCHAR(255),
    @Images       dbo.DocImageInsertTableType READONLY
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @ownTran BIT = CASE WHEN @@TRANCOUNT = 0 THEN 1 ELSE 0 END;
    IF @ownTran = 1 BEGIN TRANSACTION;
    ELSE SAVE TRANSACTION SpDocImagesReplace;

    BEGIN TRY
        DECLARE @lockCheck INT;
        SELECT @lockCheck = ModuleId
        FROM dbo.ProjectModules WITH (UPDLOCK, HOLDLOCK)
        WHERE ModuleId = @ModuleId;

        DELETE FROM dbo.ModuleDocImages
        WHERE ModuleId = @ModuleId AND DocumentName = @DocumentName;

        DECLARE @inserted TABLE (
            SortOrder     INT           NOT NULL,
            ImageId       INT           NOT NULL,
            ModuleId      INT           NOT NULL,
            DocumentName  NVARCHAR(255) NOT NULL,
            PageNumber    INT           NOT NULL,
            FigureOrder   INT           NOT NULL,
            SectionTitle  NVARCHAR(255) NULL,
            SectionFamily NVARCHAR(255) NULL,
            Caption       NVARCHAR(500) NULL,
            ContentType   NVARCHAR(50)  NOT NULL,
            Width         INT           NOT NULL,
            Height        INT           NOT NULL,
            Sha256        CHAR(64)      NOT NULL
        );

        MERGE INTO dbo.ModuleDocImages AS tgt
        USING (
            SELECT SortOrder, PageNumber, FigureOrder, SectionTitle, SectionFamily, Caption, ContentType, Width, Height, Sha256, Content
            FROM @Images
        ) AS src
        ON 1 = 0
        WHEN NOT MATCHED THEN
            INSERT (ModuleId, DocumentName, PageNumber, FigureOrder, SectionTitle, SectionFamily, Caption, ContentType, Width, Height, Sha256, Content)
            VALUES (@ModuleId, @DocumentName, src.PageNumber, src.FigureOrder, src.SectionTitle, src.SectionFamily, src.Caption, src.ContentType, src.Width, src.Height, src.Sha256, src.Content)
        OUTPUT src.SortOrder,
               INSERTED.ImageId,
               INSERTED.ModuleId,
               INSERTED.DocumentName,
               INSERTED.PageNumber,
               INSERTED.FigureOrder,
               INSERTED.SectionTitle,
               INSERTED.SectionFamily,
               INSERTED.Caption,
               INSERTED.ContentType,
               INSERTED.Width,
               INSERTED.Height,
               INSERTED.Sha256
        INTO @inserted (SortOrder, ImageId, ModuleId, DocumentName, PageNumber, FigureOrder, SectionTitle, SectionFamily, Caption, ContentType, Width, Height, Sha256);

        IF @ownTran = 1 COMMIT TRANSACTION;

        SELECT ImageId, ModuleId, DocumentName, PageNumber, FigureOrder,
               SectionTitle, SectionFamily, Caption, ContentType, Width, Height, Sha256
        FROM @inserted
        ORDER BY SortOrder;
    END TRY
    BEGIN CATCH
        IF @ownTran = 1
        BEGIN
            IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        END
        ELSE IF XACT_STATE() = 1
        BEGIN
            ROLLBACK TRANSACTION SpDocImagesReplace;
        END
        ;THROW;
    END CATCH
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_DocumentImages_DeleteByDocument
    @ModuleId     INT,
    @DocumentName NVARCHAR(255)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DELETE FROM dbo.ModuleDocImages
    WHERE ModuleId = @ModuleId AND DocumentName = @DocumentName;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_DocumentImages_GetMetaByIds
    @Ids dbo.IntIdList READONLY
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT img.ImageId, img.ModuleId, img.DocumentName, img.PageNumber, img.FigureOrder,
           img.SectionTitle, img.SectionFamily, img.Caption, img.ContentType, img.Width, img.Height, img.Sha256
    FROM dbo.ModuleDocImages img
    JOIN @Ids ids ON ids.Id = img.ImageId;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_DocumentImages_GetMetaBySectionFamily
    @ModuleId      INT,
    @DocumentName  NVARCHAR(255),
    @SectionFamily NVARCHAR(255) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @SectionFamily IS NULL OR LTRIM(RTRIM(@SectionFamily)) = N''
    BEGIN
        SELECT ImageId, ModuleId, DocumentName, PageNumber, FigureOrder,
               SectionTitle, SectionFamily, Caption, ContentType, Width, Height, Sha256
        FROM dbo.ModuleDocImages
        WHERE ModuleId = @ModuleId
          AND DocumentName = @DocumentName
          AND (SectionFamily IS NULL OR SectionFamily = N'')
        ORDER BY PageNumber, FigureOrder;
    END
    ELSE
    BEGIN
        SELECT ImageId, ModuleId, DocumentName, PageNumber, FigureOrder,
               SectionTitle, SectionFamily, Caption, ContentType, Width, Height, Sha256
        FROM dbo.ModuleDocImages
        WHERE ModuleId = @ModuleId
          AND DocumentName = @DocumentName
          AND SectionFamily = @SectionFamily
        ORDER BY PageNumber, FigureOrder;
    END
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_DocumentImages_GetByModule
    @ModuleId INT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT ImageId, ModuleId, DocumentName, PageNumber, FigureOrder,
           SectionTitle, SectionFamily, Caption, ContentType, Width, Height, Sha256
    FROM dbo.ModuleDocImages
    WHERE ModuleId = @ModuleId
    ORDER BY DocumentName, PageNumber, FigureOrder;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_DocumentImages_GetByProject
    @ProjectId    INT,
    @DocumentName NVARCHAR(255) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT i.ImageId, i.ModuleId, i.DocumentName, i.PageNumber, i.FigureOrder,
           i.SectionTitle, i.SectionFamily, i.Caption, i.ContentType, i.Width, i.Height, i.Sha256
    FROM dbo.ModuleDocImages i
    JOIN dbo.ProjectModules m ON m.ModuleId = i.ModuleId
    WHERE m.ProjectId = @ProjectId
      AND (@DocumentName IS NULL OR i.DocumentName = @DocumentName)
    ORDER BY i.DocumentName, i.PageNumber, i.FigureOrder;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_DocumentImages_GetBinary
    @ImageId INT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT ImageId, ModuleId, DocumentName, ContentType, Content
    FROM dbo.ModuleDocImages
    WHERE ImageId = @ImageId;
END;
GO
