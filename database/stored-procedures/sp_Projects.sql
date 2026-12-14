/* =====================================================================================
   TARS Studio — Projects Stored Procedures
   Note: List/Summary procedures never project ProjectApiKeyHash or ProjectApiKeyEnc.
   ===================================================================================== */
USE TarsChatbotStudioDb;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Projects_List
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT p.ProjectId,
           p.ProjectCode,
           p.ProjectName,
           p.Description,
           p.ProjectApiKeyPrefix,
           p.DefaultModel,
           p.DefaultAnalysisMode,
           p.StrictnessThreshold,
           p.IncludeVisualExamples,
           p.IsActive,
           p.CreatedAt,
           p.UpdatedAt,
           (SELECT COUNT(DISTINCT d.DocumentName)
            FROM dbo.ModuleDocChunks d
            JOIN dbo.ProjectModules m ON m.ModuleId = d.ModuleId
            WHERE m.ProjectId = p.ProjectId) AS DocumentCount,
           (SELECT COUNT(*)
            FROM dbo.ModuleDocChunks d
            JOIN dbo.ProjectModules m ON m.ModuleId = d.ModuleId
            WHERE m.ProjectId = p.ProjectId) AS ChunkCount,
           (SELECT COUNT(*)
            FROM dbo.ModuleDocImages i
            JOIN dbo.ProjectModules m ON m.ModuleId = i.ModuleId
            WHERE m.ProjectId = p.ProjectId) AS ImageCount,
           (SELECT COUNT(*) FROM dbo.ChatSessions s WHERE s.ProjectId = p.ProjectId) AS ChatSessionCount
    FROM dbo.Projects p
    ORDER BY p.ProjectName;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Projects_GetDtoById
    @ProjectId INT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT p.ProjectId,
           p.ProjectCode,
           p.ProjectName,
           p.Description,
           p.ProjectApiKeyPrefix,
           p.DefaultModel,
           p.DefaultAnalysisMode,
           p.StrictnessThreshold,
           p.IncludeVisualExamples,
           p.IsActive,
           p.CreatedAt,
           p.UpdatedAt,
           (SELECT COUNT(DISTINCT d.DocumentName)
            FROM dbo.ModuleDocChunks d
            JOIN dbo.ProjectModules m ON m.ModuleId = d.ModuleId
            WHERE m.ProjectId = p.ProjectId) AS DocumentCount,
           (SELECT COUNT(*)
            FROM dbo.ModuleDocChunks d
            JOIN dbo.ProjectModules m ON m.ModuleId = d.ModuleId
            WHERE m.ProjectId = p.ProjectId) AS ChunkCount,
           (SELECT COUNT(*)
            FROM dbo.ModuleDocImages i
            JOIN dbo.ProjectModules m ON m.ModuleId = i.ModuleId
            WHERE m.ProjectId = p.ProjectId) AS ImageCount,
           (SELECT COUNT(*) FROM dbo.ChatSessions s WHERE s.ProjectId = p.ProjectId) AS ChatSessionCount
    FROM dbo.Projects p
    WHERE p.ProjectId = @ProjectId;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Projects_GetById
    @ProjectId INT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT ProjectId,
           ProjectCode,
           ProjectName,
           Description,
           ProjectApiKeyHash,
           ProjectApiKeyPrefix,
           ProjectApiKeyEnc,
           DefaultModel,
           DefaultAnalysisMode,
           StrictnessThreshold,
           IncludeVisualExamples,
           IsActive,
           CreatedAt,
           UpdatedAt
    FROM dbo.Projects
    WHERE ProjectId = @ProjectId;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Projects_GetByCode
    @ProjectCode NVARCHAR(80)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT ProjectId,
           ProjectCode,
           ProjectName,
           Description,
           ProjectApiKeyHash,
           ProjectApiKeyPrefix,
           ProjectApiKeyEnc,
           DefaultModel,
           DefaultAnalysisMode,
           StrictnessThreshold,
           IncludeVisualExamples,
           IsActive,
           CreatedAt,
           UpdatedAt
    FROM dbo.Projects
    WHERE ProjectCode = @ProjectCode;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Projects_Create
    @ProjectCode           NVARCHAR(80),
    @ProjectName           NVARCHAR(200),
    @Description           NVARCHAR(1000) = NULL,
    @ApiKeyHash            NVARCHAR(128),
    @ApiKeyPrefix          NVARCHAR(20),
    @ApiKeyEnc             NVARCHAR(MAX)  = NULL,
    @DefaultModel          NVARCHAR(100)  = NULL,
    @DefaultAnalysisMode   NVARCHAR(40),
    @StrictnessThreshold   FLOAT,
    @IncludeVisualExamples BIT,
    @IsActive              BIT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    INSERT INTO dbo.Projects
        (ProjectCode, ProjectName, Description, ProjectApiKeyHash, ProjectApiKeyPrefix, ProjectApiKeyEnc,
         DefaultModel, DefaultAnalysisMode, StrictnessThreshold, IncludeVisualExamples, IsActive)
    OUTPUT INSERTED.ProjectId
    VALUES
        (@ProjectCode, @ProjectName, @Description, @ApiKeyHash, @ApiKeyPrefix, @ApiKeyEnc,
         @DefaultModel, @DefaultAnalysisMode, @StrictnessThreshold, @IncludeVisualExamples, @IsActive);
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Projects_Update
    @ProjectId             INT,
    @ProjectCode           NVARCHAR(80),
    @ProjectName           NVARCHAR(200),
    @Description           NVARCHAR(1000) = NULL,
    @DefaultModel          NVARCHAR(100)  = NULL,
    @DefaultAnalysisMode   NVARCHAR(40),
    @StrictnessThreshold   FLOAT,
    @IncludeVisualExamples BIT,
    @IsActive              BIT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE dbo.Projects
    SET ProjectCode           = @ProjectCode,
        ProjectName           = @ProjectName,
        Description           = @Description,
        DefaultModel          = @DefaultModel,
        DefaultAnalysisMode   = @DefaultAnalysisMode,
        StrictnessThreshold   = @StrictnessThreshold,
        IncludeVisualExamples = @IncludeVisualExamples,
        IsActive              = @IsActive,
        UpdatedAt             = SYSUTCDATETIME()
    WHERE ProjectId = @ProjectId;

    SELECT @@ROWCOUNT AS AffectedRows;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Projects_UpdateApiKey
    @ProjectId    INT,
    @ApiKeyHash   NVARCHAR(128),
    @ApiKeyPrefix NVARCHAR(20),
    @ApiKeyEnc    NVARCHAR(MAX)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE dbo.Projects
    SET ProjectApiKeyHash   = @ApiKeyHash,
        ProjectApiKeyPrefix = @ApiKeyPrefix,
        ProjectApiKeyEnc    = @ApiKeyEnc,
        UpdatedAt           = SYSUTCDATETIME()
    WHERE ProjectId = @ProjectId;

    SELECT @@ROWCOUNT AS AffectedRows;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Projects_Delete
    @ProjectId INT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DELETE FROM dbo.Projects
    WHERE ProjectId = @ProjectId;

    SELECT @@ROWCOUNT AS AffectedRows;
END;
GO
