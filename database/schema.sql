/* =====================================================================================
   TARS — Multi-Project AI Chatbot API Studio
   SQL Server 2019 / 2022 / 2025 — pure DDL, 100% idempotent, NO seed data.

   • Fresh server  : creates TarsChatbotStudioDb and all 10 tables (empty).
   • Existing DB   : retires obsolete ticket/team/Playwright tables & columns cleanly,
                     creates missing tables, and adds missing columns without dropping data.
   Run:  sqlcmd -S "<server>" -E -C -b -i database\schema.sql
   ===================================================================================== */
IF DB_ID(N'TarsChatbotStudioDb') IS NULL CREATE DATABASE TarsChatbotStudioDb;
GO
USE TarsChatbotStudioDb;
GO

/* ------------------------------------------------------------------ Retire obsolete tables (FK-safe order) */
IF OBJECT_ID(N'dbo.VerificationRuns', N'U') IS NOT NULL DROP TABLE dbo.VerificationRuns;
IF OBJECT_ID(N'dbo.SupportTickets', N'U') IS NOT NULL DROP TABLE dbo.SupportTickets;
IF OBJECT_ID(N'dbo.KnowledgeQueries', N'U') IS NOT NULL DROP TABLE dbo.KnowledgeQueries;
IF OBJECT_ID(N'dbo.TeamMembers', N'U') IS NOT NULL DROP TABLE dbo.TeamMembers;

-- Looked up by target: databases created before the rename have a system-generated FK name.
DECLARE @dropTeamFks NVARCHAR(MAX) = N'';
SELECT @dropTeamFks += N'ALTER TABLE ' + QUOTENAME(OBJECT_SCHEMA_NAME(parent_object_id)) + N'.' + QUOTENAME(OBJECT_NAME(parent_object_id))
    + N' DROP CONSTRAINT ' + QUOTENAME(name) + N'; '
FROM sys.foreign_keys WHERE referenced_object_id = OBJECT_ID(N'dbo.Teams');
IF LEN(@dropTeamFks) > 0 EXEC sp_executesql @dropTeamFks;

IF OBJECT_ID(N'dbo.Teams', N'U') IS NOT NULL DROP TABLE dbo.Teams;
GO

/* ------------------------------------------------------------------ 1. AiProviderSettings */
IF OBJECT_ID(N'dbo.AiProviderSettings', N'U') IS NULL
CREATE TABLE dbo.AiProviderSettings (
    SettingId           INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_AiProviderSettings PRIMARY KEY,
    Provider            NVARCHAR(50)  NOT NULL CONSTRAINT UQ_AiProviderSettings_Provider UNIQUE CONSTRAINT DF_AiProviderSettings_Provider DEFAULT N'Gemini',
    ApiKeyEnc           NVARCHAR(MAX) NULL,
    ApiKeyLast4         NVARCHAR(10)  NULL,
    DefaultModel        NVARCHAR(100) NOT NULL CONSTRAINT DF_AiProviderSettings_DefaultModel DEFAULT N'gemini-3.8-flash',
    DefaultAnalysisMode NVARCHAR(40)  NOT NULL CONSTRAINT DF_AiProviderSettings_AnalysisMode DEFAULT N'Balanced',
    EmbeddingModel      NVARCHAR(100) NOT NULL CONSTRAINT DF_AiProviderSettings_EmbeddingModel DEFAULT N'gemini-embedding-001',
    QuotaTier           NVARCHAR(40)  NOT NULL CONSTRAINT DF_AiProviderSettings_QuotaTier DEFAULT N'Free',
    ModelLimitsJson     NVARCHAR(MAX) NULL,
    IsValidated         BIT           NOT NULL CONSTRAINT DF_AiProviderSettings_IsValidated DEFAULT 0,
    LastValidatedAt     DATETIME2     NULL,
    UpdatedAt           DATETIME2     NOT NULL CONSTRAINT DF_AiProviderSettings_UpdatedAt DEFAULT SYSUTCDATETIME()
);
GO

/* ------------------------------------------------------------------ 2. Projects */
IF OBJECT_ID(N'dbo.Projects', N'U') IS NULL
CREATE TABLE dbo.Projects (
    ProjectId             INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Projects PRIMARY KEY,
    ProjectCode           NVARCHAR(80)   NOT NULL CONSTRAINT UQ_Projects_Code UNIQUE,
    ProjectName           NVARCHAR(200)  NOT NULL,
    Description           NVARCHAR(1000) NULL,
    ProjectApiKeyHash     NVARCHAR(128)  NOT NULL CONSTRAINT DF_Projects_KeyHash DEFAULT N'',
    ProjectApiKeyPrefix   NVARCHAR(20)   NOT NULL CONSTRAINT DF_Projects_KeyPrefix DEFAULT N'',
    ProjectApiKeyEnc      NVARCHAR(MAX)  NULL,
    DefaultModel          NVARCHAR(100)  NULL,
    DefaultAnalysisMode   NVARCHAR(40)   NOT NULL CONSTRAINT DF_Projects_AnalysisMode DEFAULT N'Balanced',
    StrictnessThreshold   FLOAT          NOT NULL CONSTRAINT DF_Projects_Strictness DEFAULT 0.55,
    IncludeVisualExamples BIT            NOT NULL CONSTRAINT DF_Projects_Visuals DEFAULT 1,
    IsActive              BIT            NOT NULL CONSTRAINT DF_Projects_IsActive DEFAULT 1,
    CreatedAt             DATETIME2      NOT NULL CONSTRAINT DF_Projects_CreatedAt DEFAULT SYSUTCDATETIME(),
    UpdatedAt             DATETIME2      NOT NULL CONSTRAINT DF_Projects_UpdatedAt DEFAULT SYSUTCDATETIME()
);
GO

/* Upgrade an older dbo.Projects table if needed (drop legacy Playwright/Team columns, add new chatbot columns) */
DECLARE @dropColSql NVARCHAR(MAX) = N'';
SELECT @dropColSql = @dropColSql +
    CASE WHEN dc.name IS NOT NULL
         THEN N'ALTER TABLE dbo.Projects DROP CONSTRAINT ' + QUOTENAME(dc.name) + N'; '
         ELSE N'' END +
    N'ALTER TABLE dbo.Projects DROP COLUMN ' + QUOTENAME(c.name) + N'; '
FROM sys.columns c
LEFT JOIN sys.default_constraints dc ON dc.parent_object_id = c.object_id AND dc.parent_column_id = c.column_id
WHERE c.object_id = OBJECT_ID(N'dbo.Projects')
  AND c.name IN (N'BaseUrl', N'LoginUrl', N'TestUsername', N'TestPassword', N'AuthStorageStatePath', N'TeamId');
IF LEN(@dropColSql) > 0 EXEC sp_executesql @dropColSql;

IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.Projects') AND name = N'ProjectCode' AND max_length < 160)
BEGIN
    IF EXISTS (SELECT 1 FROM sys.key_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Projects') AND name = N'UQ_Projects_Code')
        ALTER TABLE dbo.Projects DROP CONSTRAINT UQ_Projects_Code;
    ALTER TABLE dbo.Projects ALTER COLUMN ProjectCode NVARCHAR(80) NOT NULL;
    ALTER TABLE dbo.Projects ADD CONSTRAINT UQ_Projects_Code UNIQUE (ProjectCode);
END

IF COL_LENGTH(N'dbo.Projects', N'Description') IS NULL
    ALTER TABLE dbo.Projects ADD Description NVARCHAR(1000) NULL;
IF COL_LENGTH(N'dbo.Projects', N'ProjectApiKeyHash') IS NULL
    ALTER TABLE dbo.Projects ADD ProjectApiKeyHash NVARCHAR(128) NOT NULL CONSTRAINT DF_Projects_KeyHash DEFAULT N'';
IF COL_LENGTH(N'dbo.Projects', N'ProjectApiKeyPrefix') IS NULL
    ALTER TABLE dbo.Projects ADD ProjectApiKeyPrefix NVARCHAR(20) NOT NULL CONSTRAINT DF_Projects_KeyPrefix DEFAULT N'';
IF COL_LENGTH(N'dbo.Projects', N'ProjectApiKeyEnc') IS NULL
    ALTER TABLE dbo.Projects ADD ProjectApiKeyEnc NVARCHAR(MAX) NULL;
IF COL_LENGTH(N'dbo.Projects', N'DefaultModel') IS NULL
    ALTER TABLE dbo.Projects ADD DefaultModel NVARCHAR(100) NULL;
IF COL_LENGTH(N'dbo.Projects', N'DefaultAnalysisMode') IS NULL
    ALTER TABLE dbo.Projects ADD DefaultAnalysisMode NVARCHAR(40) NOT NULL CONSTRAINT DF_Projects_AnalysisMode DEFAULT N'Balanced';
IF COL_LENGTH(N'dbo.Projects', N'StrictnessThreshold') IS NULL
    ALTER TABLE dbo.Projects ADD StrictnessThreshold FLOAT NOT NULL CONSTRAINT DF_Projects_Strictness DEFAULT 0.55;
IF COL_LENGTH(N'dbo.Projects', N'IncludeVisualExamples') IS NULL
    ALTER TABLE dbo.Projects ADD IncludeVisualExamples BIT NOT NULL CONSTRAINT DF_Projects_Visuals DEFAULT 1;
IF COL_LENGTH(N'dbo.Projects', N'CreatedAt') IS NULL
    ALTER TABLE dbo.Projects ADD CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_Projects_CreatedAt DEFAULT SYSUTCDATETIME();
IF COL_LENGTH(N'dbo.Projects', N'UpdatedAt') IS NULL
    ALTER TABLE dbo.Projects ADD UpdatedAt DATETIME2 NOT NULL CONSTRAINT DF_Projects_UpdatedAt DEFAULT SYSUTCDATETIME();
GO

/* ------------------------------------------------------------------ 3. ProjectModules */
IF OBJECT_ID(N'dbo.ProjectModules', N'U') IS NULL
CREATE TABLE dbo.ProjectModules (
    ModuleId     INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ProjectModules PRIMARY KEY,
    ProjectId    INT           NOT NULL CONSTRAINT FK_ProjectModules_Projects REFERENCES dbo.Projects(ProjectId) ON DELETE CASCADE,
    ModuleName   NVARCHAR(200) NOT NULL,
    Description  NVARCHAR(500) NULL,
    Tags         NVARCHAR(500) NULL,
    RoutePattern NVARCHAR(300) NULL,
    BrdFileName  NVARCHAR(255) NULL,
    ChunkCount   INT           NOT NULL CONSTRAINT DF_ProjectModules_ChunkCount DEFAULT 0,
    BrdPageCount INT           NULL,
    BrdOcrPages  INT           NULL,
    UploadedAt   DATETIME2     NULL
);
GO

IF COL_LENGTH(N'dbo.ProjectModules', N'Description') IS NULL
    ALTER TABLE dbo.ProjectModules ADD Description NVARCHAR(500) NULL;
IF COL_LENGTH(N'dbo.ProjectModules', N'Tags') IS NULL
    ALTER TABLE dbo.ProjectModules ADD Tags NVARCHAR(500) NULL;
IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.ProjectModules') AND name = N'RoutePattern' AND is_nullable = 0)
    ALTER TABLE dbo.ProjectModules ALTER COLUMN RoutePattern NVARCHAR(300) NULL;
IF COL_LENGTH(N'dbo.ProjectModules', N'ChunkCount') IS NULL
    ALTER TABLE dbo.ProjectModules ADD ChunkCount INT NOT NULL CONSTRAINT DF_ProjectModules_ChunkCount DEFAULT 0;
IF COL_LENGTH(N'dbo.ProjectModules', N'BrdPageCount') IS NULL
    ALTER TABLE dbo.ProjectModules ADD BrdPageCount INT NULL;
IF COL_LENGTH(N'dbo.ProjectModules', N'BrdOcrPages') IS NULL
    ALTER TABLE dbo.ProjectModules ADD BrdOcrPages INT NULL;
GO

/* ------------------------------------------------------------------ 4. ModuleDocChunks */
IF OBJECT_ID(N'dbo.ModuleDocChunks', N'U') IS NULL
CREATE TABLE dbo.ModuleDocChunks (
    ChunkId      INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ModuleDocChunks PRIMARY KEY,
    ModuleId     INT           NOT NULL CONSTRAINT FK_ModuleDocChunks_Modules REFERENCES dbo.ProjectModules(ModuleId) ON DELETE CASCADE,
    ChunkIndex   INT           NOT NULL,
    SectionTitle NVARCHAR(255) NULL,
    ChunkText    NVARCHAR(MAX) NOT NULL,
    StartPage    INT           NULL,
    EndPage      INT           NULL,
    DocumentName NVARCHAR(255) NULL,
    ImageIdsJson NVARCHAR(500) NULL
);
GO

IF COL_LENGTH(N'dbo.ModuleDocChunks', N'SectionTitle') IS NULL ALTER TABLE dbo.ModuleDocChunks ADD SectionTitle NVARCHAR(255) NULL;
IF COL_LENGTH(N'dbo.ModuleDocChunks', N'StartPage') IS NULL    ALTER TABLE dbo.ModuleDocChunks ADD StartPage INT NULL;
IF COL_LENGTH(N'dbo.ModuleDocChunks', N'EndPage') IS NULL      ALTER TABLE dbo.ModuleDocChunks ADD EndPage INT NULL;
IF COL_LENGTH(N'dbo.ModuleDocChunks', N'DocumentName') IS NULL ALTER TABLE dbo.ModuleDocChunks ADD DocumentName NVARCHAR(255) NULL;
IF COL_LENGTH(N'dbo.ModuleDocChunks', N'ImageIdsJson') IS NULL ALTER TABLE dbo.ModuleDocChunks ADD ImageIdsJson NVARCHAR(500) NULL;
IF COL_LENGTH(N'dbo.ModuleDocChunks', N'EmbeddingJson') IS NOT NULL ALTER TABLE dbo.ModuleDocChunks DROP COLUMN EmbeddingJson;
GO

/* ------------------------------------------------------------------ 5. ModuleDocImages */
IF OBJECT_ID(N'dbo.ModuleDocImages', N'U') IS NULL
CREATE TABLE dbo.ModuleDocImages (
    ImageId       INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ModuleDocImages PRIMARY KEY,
    ModuleId      INT            NOT NULL CONSTRAINT FK_ModuleDocImages_Modules REFERENCES dbo.ProjectModules(ModuleId) ON DELETE CASCADE,
    DocumentName  NVARCHAR(255)  NOT NULL,
    PageNumber    INT            NOT NULL,
    FigureOrder   INT            NOT NULL,
    SectionTitle  NVARCHAR(255)  NULL,
    SectionFamily NVARCHAR(255)  NULL,
    Caption       NVARCHAR(500)  NULL,
    ContentType   NVARCHAR(50)   NOT NULL,
    Width         INT            NOT NULL,
    Height        INT            NOT NULL,
    Sha256        CHAR(64)       NOT NULL,
    Content       VARBINARY(MAX) NOT NULL,
    UploadedAt    DATETIME2      NOT NULL CONSTRAINT DF_ModuleDocImages_UploadedAt DEFAULT SYSUTCDATETIME()
);
GO

/* ------------------------------------------------------------------ 6. ModuleDocumentFiles */
IF OBJECT_ID(N'dbo.ModuleDocumentFiles', N'U') IS NULL
CREATE TABLE dbo.ModuleDocumentFiles (
    FileId      INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ModuleDocumentFiles PRIMARY KEY,
    ModuleId    INT            NOT NULL CONSTRAINT FK_ModuleDocumentFiles_Modules REFERENCES dbo.ProjectModules(ModuleId) ON DELETE CASCADE,
    FileName    NVARCHAR(255)  NOT NULL,
    ContentType NVARCHAR(100)  NOT NULL,
    SizeBytes   BIGINT         NOT NULL,
    Sha256      CHAR(64)       NOT NULL,
    Content     VARBINARY(MAX) NOT NULL,
    UploadedAt  DATETIME2      NOT NULL CONSTRAINT DF_ModuleDocumentFiles_UploadedAt DEFAULT SYSUTCDATETIME(),
    CONSTRAINT UQ_ModuleDocumentFiles_Module_File UNIQUE (ModuleId, FileName)
);
GO

/* ------------------------------------------------------------------ 7. BrdUploads */
IF OBJECT_ID(N'dbo.BrdUploads', N'U') IS NULL
CREATE TABLE dbo.BrdUploads (
    UploadId      INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_BrdUploads PRIMARY KEY,
    ModuleId      INT           NOT NULL CONSTRAINT FK_BrdUploads_Modules REFERENCES dbo.ProjectModules(ModuleId) ON DELETE CASCADE,
    FileName      NVARCHAR(255) NOT NULL,
    FileSizeBytes BIGINT        NULL,
    Status        NVARCHAR(20)  NOT NULL,
    Error         NVARCHAR(500) NULL,
    PageCount     INT           NULL,
    OcrPages      INT           NULL,
    SkippedPages  INT           NULL,
    ChunkCount    INT           NULL,
    EmbeddingMode NVARCHAR(20)  NULL,
    WarningsJson  NVARCHAR(MAX) NULL,
    UploadedAt    DATETIME2     NOT NULL CONSTRAINT DF_BrdUploads_UploadedAt DEFAULT SYSUTCDATETIME()
);
GO

/* ------------------------------------------------------------------ 8. ChatSessions */
IF OBJECT_ID(N'dbo.ChatSessions', N'U') IS NULL
CREATE TABLE dbo.ChatSessions (
    SessionId    UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_ChatSessions PRIMARY KEY CONSTRAINT DF_ChatSessions_Id DEFAULT NEWID(),
    ProjectId    INT              NOT NULL CONSTRAINT FK_ChatSessions_Projects REFERENCES dbo.Projects(ProjectId) ON DELETE CASCADE,
    ModuleId     INT              NULL,
    Title        NVARCHAR(250)    NOT NULL,
    Source       NVARCHAR(30)     NOT NULL CONSTRAINT DF_ChatSessions_Source DEFAULT N'Playground',
    ModelUsed    NVARCHAR(100)    NOT NULL,
    AnalysisMode NVARCHAR(40)     NOT NULL,
    MessageCount INT              NOT NULL CONSTRAINT DF_ChatSessions_MsgCount DEFAULT 0,
    TotalTokens  INT              NOT NULL CONSTRAINT DF_ChatSessions_Tokens DEFAULT 0,
    CreatedAt    DATETIME2        NOT NULL CONSTRAINT DF_ChatSessions_CreatedAt DEFAULT SYSUTCDATETIME(),
    UpdatedAt    DATETIME2        NOT NULL CONSTRAINT DF_ChatSessions_UpdatedAt DEFAULT SYSUTCDATETIME()
);
GO

/* ------------------------------------------------------------------ 9. ChatMessages */
IF OBJECT_ID(N'dbo.ChatMessages', N'U') IS NULL
CREATE TABLE dbo.ChatMessages (
    MessageId     BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ChatMessages PRIMARY KEY,
    SessionId     UNIQUEIDENTIFIER     NOT NULL CONSTRAINT FK_ChatMessages_Sessions REFERENCES dbo.ChatSessions(SessionId) ON DELETE CASCADE,
    Role          NVARCHAR(20)         NOT NULL,
    Content       NVARCHAR(MAX)        NOT NULL,
    StepsJson     NVARCHAR(MAX)        NULL,
    ImagesJson    NVARCHAR(MAX)        NULL,
    SourcesJson   NVARCHAR(MAX)        NULL,
    DocumentsJson NVARCHAR(MAX)        NULL,
    InScope       BIT                  NULL,
    Reason        NVARCHAR(60)         NULL,
    TopScore      FLOAT                NULL,
    ModelUsed     NVARCHAR(100)        NULL,
    AnalysisMode  NVARCHAR(40)         NULL,
    PromptTokens  INT                  NULL,
    OutputTokens  INT                  NULL,
    TotalTokens   INT                  NULL,
    LatencyMs     INT                  NULL,
    CreatedAt     DATETIME2            NOT NULL CONSTRAINT DF_ChatMessages_CreatedAt DEFAULT SYSUTCDATETIME()
);
GO

/* ------------------------------------------------------------------ 10. ApiUsageLogs */
IF OBJECT_ID(N'dbo.ApiUsageLogs', N'U') IS NULL
CREATE TABLE dbo.ApiUsageLogs (
    UsageId      BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ApiUsageLogs PRIMARY KEY,
    ProjectId    INT                  NULL CONSTRAINT FK_ApiUsageLogs_Projects REFERENCES dbo.Projects(ProjectId) ON DELETE SET NULL,
    SessionId    UNIQUEIDENTIFIER     NULL,
    Operation    NVARCHAR(40)         NOT NULL,
    ModelId      NVARCHAR(100)        NOT NULL,
    PromptTokens INT                  NOT NULL CONSTRAINT DF_ApiUsageLogs_PromptTokens DEFAULT 0,
    OutputTokens INT                  NOT NULL CONSTRAINT DF_ApiUsageLogs_OutputTokens DEFAULT 0,
    TotalTokens  INT                  NOT NULL CONSTRAINT DF_ApiUsageLogs_TotalTokens DEFAULT 0,
    LatencyMs    INT                  NOT NULL CONSTRAINT DF_ApiUsageLogs_LatencyMs DEFAULT 0,
    Succeeded    BIT                  NOT NULL CONSTRAINT DF_ApiUsageLogs_Succeeded DEFAULT 1,
    HttpStatus   INT                  NOT NULL CONSTRAINT DF_ApiUsageLogs_HttpStatus DEFAULT 200,
    ErrorCode    NVARCHAR(80)         NULL,
    CreatedAt    DATETIME2            NOT NULL CONSTRAINT DF_ApiUsageLogs_CreatedAt DEFAULT SYSUTCDATETIME()
);
GO

/* ------------------------------------------------------------------ Data hygiene (idempotent) */
UPDATE m SET ChunkCount = c.Cnt
FROM dbo.ProjectModules m
CROSS APPLY (SELECT COUNT(*) AS Cnt FROM dbo.ModuleDocChunks d WHERE d.ModuleId = m.ModuleId) c
WHERE m.ChunkCount <> c.Cnt;

UPDATE d SET DocumentName = m.BrdFileName
FROM dbo.ModuleDocChunks d JOIN dbo.ProjectModules m ON m.ModuleId = d.ModuleId
WHERE d.DocumentName IS NULL AND m.BrdFileName IS NOT NULL;
UPDATE dbo.ModuleDocChunks SET DocumentName = N'Earlier upload' WHERE DocumentName IS NULL;
GO

/* ------------------------------------------------------------------ Indexes */
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ProjectModules_Project')
    CREATE INDEX IX_ProjectModules_Project ON dbo.ProjectModules(ProjectId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ModuleDocChunks_Module')
    CREATE INDEX IX_ModuleDocChunks_Module ON dbo.ModuleDocChunks(ModuleId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ModuleDocChunks_Document')
    CREATE INDEX IX_ModuleDocChunks_Document ON dbo.ModuleDocChunks(ModuleId, DocumentName);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ModuleDocImages_Module_Doc')
    CREATE INDEX IX_ModuleDocImages_Module_Doc ON dbo.ModuleDocImages(ModuleId, DocumentName, PageNumber, FigureOrder);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ModuleDocImages_Family')
    CREATE INDEX IX_ModuleDocImages_Family ON dbo.ModuleDocImages(ModuleId, DocumentName, SectionFamily);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_BrdUploads_Module')
    CREATE INDEX IX_BrdUploads_Module ON dbo.BrdUploads(ModuleId, UploadedAt DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ChatSessions_Project_Updated')
    CREATE INDEX IX_ChatSessions_Project_Updated ON dbo.ChatSessions(ProjectId, UpdatedAt DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ChatMessages_Session')
    CREATE INDEX IX_ChatMessages_Session ON dbo.ChatMessages(SessionId, CreatedAt ASC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ApiUsageLogs_Created_Model')
    CREATE INDEX IX_ApiUsageLogs_Created_Model ON dbo.ApiUsageLogs(CreatedAt DESC, ModelId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ChatMessages_Created')
    CREATE INDEX IX_ChatMessages_Created ON dbo.ChatMessages(CreatedAt) INCLUDE (SessionId, Role);
GO

SELECT N'Schema ready' AS Result,
       (SELECT COUNT(ProjectId) FROM dbo.Projects) AS Projects,
       (SELECT COUNT(*) FROM dbo.ProjectModules) AS Modules,
       (SELECT COUNT(*) FROM dbo.ModuleDocChunks) AS Chunks,
       (SELECT COUNT(*) FROM dbo.ModuleDocImages) AS Images,
       (SELECT COUNT(*) FROM dbo.ChatSessions) AS ChatSessions;
