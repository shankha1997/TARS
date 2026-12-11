/* =====================================================================================
   Autonomous Support, BRD/PRD RAG Triage & QA Verification Platform
   SQL Server 2019 / 2022 / 2025 — pure DDL, idempotent, NO seed data.

   • Fresh server  : creates SupportAgentDb and all tables (empty).
   • Existing DB   : creates only missing tables and adds missing columns; never drops data.
   Run:  sqlcmd -S <server> -E -C -b -i database\schema.sql
   ===================================================================================== */
IF DB_ID(N'SupportAgentDb') IS NULL CREATE DATABASE SupportAgentDb;
GO
USE SupportAgentDb;
GO

/* ------------------------------------------------------------------ Tables */
IF OBJECT_ID(N'dbo.Teams', N'U') IS NULL
CREATE TABLE dbo.Teams (
    TeamId     INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Teams PRIMARY KEY,
    TeamName   NVARCHAR(150) NOT NULL,
    LeadName   NVARCHAR(150) NOT NULL,
    LeadEmail  NVARCHAR(255) NOT NULL,
    CreatedAt  DATETIME2 NOT NULL CONSTRAINT DF_Teams_CreatedAt DEFAULT SYSUTCDATETIME()
);

IF OBJECT_ID(N'dbo.TeamMembers', N'U') IS NULL
CREATE TABLE dbo.TeamMembers (
    MemberId   INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_TeamMembers PRIMARY KEY,
    TeamId     INT NOT NULL CONSTRAINT FK_TeamMembers_Teams REFERENCES dbo.Teams(TeamId) ON DELETE CASCADE,
    MemberName NVARCHAR(150) NOT NULL,
    Email      NVARCHAR(255) NOT NULL,
    Role       NVARCHAR(100) NOT NULL CONSTRAINT DF_TeamMembers_Role DEFAULT N'Developer'
);

IF OBJECT_ID(N'dbo.Projects', N'U') IS NULL
CREATE TABLE dbo.Projects (
    ProjectId            INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Projects PRIMARY KEY,
    ProjectCode          NVARCHAR(50)  NOT NULL CONSTRAINT UQ_Projects_Code UNIQUE,
    ProjectName          NVARCHAR(200) NOT NULL,
    BaseUrl              NVARCHAR(500) NOT NULL,
    LoginUrl             NVARCHAR(500) NULL,
    TestUsername         NVARCHAR(200) NULL,
    TestPassword         NVARCHAR(200) NULL,
    AuthStorageStatePath NVARCHAR(500) NULL,
    TeamId               INT NULL CONSTRAINT FK_Projects_Teams REFERENCES dbo.Teams(TeamId),
    IsActive             BIT NOT NULL CONSTRAINT DF_Projects_IsActive DEFAULT 1,
    CreatedAt            DATETIME2 NOT NULL CONSTRAINT DF_Projects_CreatedAt DEFAULT SYSUTCDATETIME(),
    UpdatedAt            DATETIME2 NOT NULL CONSTRAINT DF_Projects_UpdatedAt DEFAULT SYSUTCDATETIME()
);

IF OBJECT_ID(N'dbo.ProjectModules', N'U') IS NULL
CREATE TABLE dbo.ProjectModules (
    ModuleId     INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ProjectModules PRIMARY KEY,
    ProjectId    INT NOT NULL CONSTRAINT FK_ProjectModules_Projects REFERENCES dbo.Projects(ProjectId) ON DELETE CASCADE,
    ModuleName   NVARCHAR(200) NOT NULL,
    RoutePattern NVARCHAR(300) NOT NULL,          -- supports wildcards, e.g. /hr/employee/*/profile
    BrdFileName  NVARCHAR(255) NULL,
    ChunkCount   INT NOT NULL CONSTRAINT DF_ProjectModules_ChunkCount DEFAULT 0,
    UploadedAt   DATETIME2 NULL,
    BrdPageCount INT NULL,                        -- pages read from the BRD (PDF pages / DOCX rendered pages)
    BrdOcrPages  INT NULL                         -- of those, pages read with Gemini OCR (scanned or garbled)
);

IF OBJECT_ID(N'dbo.ModuleDocChunks', N'U') IS NULL
CREATE TABLE dbo.ModuleDocChunks (
    ChunkId       INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ModuleDocChunks PRIMARY KEY,
    ModuleId      INT NOT NULL CONSTRAINT FK_ModuleDocChunks_Modules REFERENCES dbo.ProjectModules(ModuleId) ON DELETE CASCADE,
    ChunkIndex    INT NOT NULL,
    SectionTitle  NVARCHAR(255) NULL,
    ChunkText     NVARCHAR(MAX) NOT NULL,
    StartPage     INT NULL,                       -- BRD page where the chunk starts (NULL for chunks indexed before 2026-11-28)
    EndPage       INT NULL,
    DocumentName  NVARCHAR(255) NULL,             -- uploaded file the chunk came from; a module can hold several documents (spec knowledge-accuracy.md)
    ImageIdsJson  NVARCHAR(500) NULL              -- JSON array of dbo.ModuleDocImages.ImageId linked to this chunk
);

IF OBJECT_ID(N'dbo.ModuleDocImages', N'U') IS NULL
CREATE TABLE dbo.ModuleDocImages (
    ImageId       INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ModuleDocImages PRIMARY KEY,
    ModuleId      INT NOT NULL CONSTRAINT FK_ModuleDocImages_Modules REFERENCES dbo.ProjectModules(ModuleId) ON DELETE CASCADE,
    DocumentName  NVARCHAR(255) NOT NULL,
    PageNumber    INT NOT NULL,
    FigureOrder   INT NOT NULL,                   -- top-to-bottom order on the page
    SectionTitle  NVARCHAR(255) NULL,
    SectionFamily NVARCHAR(255) NULL,             -- top-level section name ("Parent" of "Parent › Child")
    Caption       NVARCHAR(500) NULL,
    ContentType   NVARCHAR(50) NOT NULL,          -- image/png | image/jpeg
    Width         INT NOT NULL,
    Height        INT NOT NULL,
    Sha256        CHAR(64) NOT NULL,
    Content       VARBINARY(MAX) NOT NULL,
    UploadedAt    DATETIME2 NOT NULL CONSTRAINT DF_ModuleDocImages_UploadedAt DEFAULT SYSUTCDATETIME()
);

IF OBJECT_ID(N'dbo.SupportTickets', N'U') IS NULL
CREATE TABLE dbo.SupportTickets (
    TicketId           INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_SupportTickets PRIMARY KEY,
    TicketCode         NVARCHAR(30)  NOT NULL CONSTRAINT UQ_SupportTickets_Code UNIQUE,   -- SUP-1001
    ProjectId          INT NOT NULL CONSTRAINT FK_SupportTickets_Projects REFERENCES dbo.Projects(ProjectId),
    ModuleId           INT NULL CONSTRAINT FK_SupportTickets_Modules REFERENCES dbo.ProjectModules(ModuleId),
    ModuleName         NVARCHAR(200) NULL,
    RoutePath          NVARCHAR(500) NULL,
    PageUrl            NVARCHAR(1000) NULL,
    ReporterEmail      NVARCHAR(255) NULL,
    ReporterRole       NVARCHAR(100) NULL,
    Description        NVARCHAR(MAX) NOT NULL,
    UserScreenshotPath NVARCHAR(500) NULL,
    ConsoleErrorsJson  NVARCHAR(MAX) NULL,
    TriageType         NVARCHAR(50) NULL,          -- ExpectedBehavior | ChangeRequest | Bug
    ActionType         NVARCHAR(50) NULL,          -- ReadOnly | WriteDestructive
    Status             NVARCHAR(50) NOT NULL CONSTRAINT DF_SupportTickets_Status DEFAULT N'New',
    ViolatedBrdRule    NVARCHAR(MAX) NULL,
    UserExplanation    NVARCHAR(MAX) NULL,
    ReproPlanJson      NVARCHAR(MAX) NULL,
    CapturedCurl       NVARCHAR(MAX) NULL,
    ResponsePreview    NVARCHAR(MAX) NULL,
    RecentApiCallsJson NVARCHAR(MAX) NULL,
    EmailMessageId     NVARCHAR(255) NULL,
    DevFixNote         NVARCHAR(MAX) NULL,
    ReporterAuthTokenEnc       NVARCHAR(MAX) NULL,   -- reporter's HRMS JWT, encrypted (ASP.NET Data Protection); purged when the ticket closes
    ReporterAuthTokenKey       NVARCHAR(200) NULL,   -- storage key the HRMS reads the token from (e.g. 'token')
    ReporterAuthTokenStorage   NVARCHAR(20)  NULL,   -- localStorage | sessionStorage | header
    ReporterAuthTokenExpiresAt DATETIME2 NULL,       -- from the JWT 'exp' claim
    PageContextJson    NVARCHAR(MAX) NULL,           -- screen title/breadcrumb + open dialogs when the report was made (no form values)
    UserJourneyJson    NVARCHAR(MAX) NULL,           -- reporter's recorded clicks/navigations/API calls before the report (values masked)
    CreatedAt          DATETIME2 NOT NULL CONSTRAINT DF_SupportTickets_CreatedAt DEFAULT SYSUTCDATETIME(),
    UpdatedAt          DATETIME2 NOT NULL CONSTRAINT DF_SupportTickets_UpdatedAt DEFAULT SYSUTCDATETIME()
);

IF OBJECT_ID(N'dbo.VerificationRuns', N'U') IS NULL
CREATE TABLE dbo.VerificationRuns (
    RunId           INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_VerificationRuns PRIMARY KEY,
    TicketId        INT NOT NULL CONSTRAINT FK_VerificationRuns_Tickets REFERENCES dbo.SupportTickets(TicketId) ON DELETE CASCADE,
    RunType         NVARCHAR(30) NOT NULL,         -- Initial | Retest | HrmsCapture
    Passed          BIT NOT NULL,
    Summary         NVARCHAR(MAX) NULL,
    ConsoleErrors   NVARCHAR(MAX) NULL,
    ApiCurl         NVARCHAR(MAX) NULL,
    ResponsePreview NVARCHAR(MAX) NULL,
    ScreenshotPath  NVARCHAR(500) NULL,
    ExecutedAt      DATETIME2 NOT NULL CONSTRAINT DF_VerificationRuns_ExecutedAt DEFAULT SYSUTCDATETIME()
);
GO

/* ------------------------------------------------------------------ Upgrade older databases (adds missing columns only) */
IF COL_LENGTH(N'dbo.Teams', N'CreatedAt') IS NULL
    ALTER TABLE dbo.Teams ADD CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_Teams_CreatedAt DEFAULT SYSUTCDATETIME();
IF COL_LENGTH(N'dbo.Projects', N'LoginUrl') IS NULL          ALTER TABLE dbo.Projects ADD LoginUrl NVARCHAR(500) NULL;
IF COL_LENGTH(N'dbo.Projects', N'TestUsername') IS NULL      ALTER TABLE dbo.Projects ADD TestUsername NVARCHAR(200) NULL;
IF COL_LENGTH(N'dbo.Projects', N'TestPassword') IS NULL      ALTER TABLE dbo.Projects ADD TestPassword NVARCHAR(200) NULL;
IF COL_LENGTH(N'dbo.Projects', N'CreatedAt') IS NULL
    ALTER TABLE dbo.Projects ADD CreatedAt DATETIME2 NOT NULL CONSTRAINT DF_Projects_CreatedAt DEFAULT SYSUTCDATETIME();
IF COL_LENGTH(N'dbo.Projects', N'UpdatedAt') IS NULL
    ALTER TABLE dbo.Projects ADD UpdatedAt DATETIME2 NOT NULL CONSTRAINT DF_Projects_UpdatedAt DEFAULT SYSUTCDATETIME();
IF COL_LENGTH(N'dbo.ProjectModules', N'ChunkCount') IS NULL
    ALTER TABLE dbo.ProjectModules ADD ChunkCount INT NOT NULL CONSTRAINT DF_ProjectModules_ChunkCount DEFAULT 0;
IF COL_LENGTH(N'dbo.ModuleDocChunks', N'SectionTitle') IS NULL ALTER TABLE dbo.ModuleDocChunks ADD SectionTitle NVARCHAR(255) NULL;
IF COL_LENGTH(N'dbo.ModuleDocChunks', N'StartPage') IS NULL    ALTER TABLE dbo.ModuleDocChunks ADD StartPage INT NULL;
IF COL_LENGTH(N'dbo.ModuleDocChunks', N'EndPage') IS NULL      ALTER TABLE dbo.ModuleDocChunks ADD EndPage INT NULL;
IF COL_LENGTH(N'dbo.ModuleDocChunks', N'DocumentName') IS NULL ALTER TABLE dbo.ModuleDocChunks ADD DocumentName NVARCHAR(255) NULL;
IF COL_LENGTH(N'dbo.ModuleDocChunks', N'ImageIdsJson') IS NULL ALTER TABLE dbo.ModuleDocChunks ADD ImageIdsJson NVARCHAR(500) NULL;
IF COL_LENGTH(N'dbo.ModuleDocChunks', N'EmbeddingJson') IS NOT NULL ALTER TABLE dbo.ModuleDocChunks DROP COLUMN EmbeddingJson;
IF COL_LENGTH(N'dbo.ProjectModules', N'BrdPageCount') IS NULL  ALTER TABLE dbo.ProjectModules ADD BrdPageCount INT NULL;
IF COL_LENGTH(N'dbo.ProjectModules', N'BrdOcrPages') IS NULL   ALTER TABLE dbo.ProjectModules ADD BrdOcrPages INT NULL;
IF COL_LENGTH(N'dbo.SupportTickets', N'ConsoleErrorsJson') IS NULL ALTER TABLE dbo.SupportTickets ADD ConsoleErrorsJson NVARCHAR(MAX) NULL;
IF COL_LENGTH(N'dbo.SupportTickets', N'UserExplanation') IS NULL   ALTER TABLE dbo.SupportTickets ADD UserExplanation NVARCHAR(MAX) NULL;
IF COL_LENGTH(N'dbo.SupportTickets', N'ResponsePreview') IS NULL   ALTER TABLE dbo.SupportTickets ADD ResponsePreview NVARCHAR(MAX) NULL;
IF COL_LENGTH(N'dbo.SupportTickets', N'ReporterAuthTokenEnc') IS NULL       ALTER TABLE dbo.SupportTickets ADD ReporterAuthTokenEnc NVARCHAR(MAX) NULL;
IF COL_LENGTH(N'dbo.SupportTickets', N'ReporterAuthTokenKey') IS NULL       ALTER TABLE dbo.SupportTickets ADD ReporterAuthTokenKey NVARCHAR(200) NULL;
IF COL_LENGTH(N'dbo.SupportTickets', N'ReporterAuthTokenStorage') IS NULL   ALTER TABLE dbo.SupportTickets ADD ReporterAuthTokenStorage NVARCHAR(20) NULL;
IF COL_LENGTH(N'dbo.SupportTickets', N'ReporterAuthTokenExpiresAt') IS NULL ALTER TABLE dbo.SupportTickets ADD ReporterAuthTokenExpiresAt DATETIME2 NULL;
IF COL_LENGTH(N'dbo.SupportTickets', N'PageContextJson') IS NULL ALTER TABLE dbo.SupportTickets ADD PageContextJson NVARCHAR(MAX) NULL;
IF COL_LENGTH(N'dbo.SupportTickets', N'UserJourneyJson') IS NULL ALTER TABLE dbo.SupportTickets ADD UserJourneyJson NVARCHAR(MAX) NULL;
GO

/* Keep ChunkCount consistent and map legacy status names (no rows are created). */
UPDATE m SET ChunkCount = c.Cnt
FROM dbo.ProjectModules m
CROSS APPLY (SELECT COUNT(*) AS Cnt FROM dbo.ModuleDocChunks d WHERE d.ModuleId = m.ModuleId) c
WHERE m.ChunkCount <> c.Cnt;

/* Chunks indexed when a module held one document belong to that document (derived from existing rows; idempotent). */
UPDATE d SET DocumentName = m.BrdFileName
FROM dbo.ModuleDocChunks d JOIN dbo.ProjectModules m ON m.ModuleId = d.ModuleId
WHERE d.DocumentName IS NULL AND m.BrdFileName IS NOT NULL;
-- A legacy module without a file name still gets a document name, so its chunks can be replaced or removed like any document.
UPDATE dbo.ModuleDocChunks SET DocumentName = N'Earlier upload' WHERE DocumentName IS NULL;

UPDATE dbo.SupportTickets SET Status = CASE Status
        WHEN N'AssignedToDev'   THEN N'AwaitingFix'
        WHEN N'NeedInfo'        THEN N'NeedsMoreInfo'
        WHEN N'DevNeedsInfo'    THEN N'NeedsMoreInfo'
        WHEN N'ForwardedToLead' THEN N'ChangeRequestRouted'
        WHEN N'Triaging'        THEN N'Analyzing'
        WHEN N'Closed'          THEN CASE WHEN TriageType = N'ExpectedBehavior' THEN N'ExpectedBehaviorClosed' ELSE N'Closed' END
        ELSE Status END
WHERE Status IN (N'AssignedToDev', N'NeedInfo', N'DevNeedsInfo', N'ForwardedToLead', N'Triaging')
   OR (Status = N'Closed' AND TriageType = N'ExpectedBehavior');
GO

/* ------------------------------------------------------------------ Indexes */
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_TeamMembers_Team')
    CREATE INDEX IX_TeamMembers_Team ON dbo.TeamMembers(TeamId);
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
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_SupportTickets_Status')
    CREATE INDEX IX_SupportTickets_Status ON dbo.SupportTickets(Status);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_SupportTickets_Project')
    CREATE INDEX IX_SupportTickets_Project ON dbo.SupportTickets(ProjectId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_SupportTickets_MessageId')
    CREATE INDEX IX_SupportTickets_MessageId ON dbo.SupportTickets(EmailMessageId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_VerificationRuns_Ticket')
    CREATE INDEX IX_VerificationRuns_Ticket ON dbo.VerificationRuns(TicketId);
GO

/* Process guide: questions asked from the HRMS support window (spec docs/sdd/specs/process-guide.md). No tokens or screenshots. */
IF OBJECT_ID(N'dbo.KnowledgeQueries', N'U') IS NULL
CREATE TABLE dbo.KnowledgeQueries (
    QueryId       INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_KnowledgeQueries PRIMARY KEY,
    ProjectId     INT NOT NULL CONSTRAINT FK_KnowledgeQueries_Projects REFERENCES dbo.Projects(ProjectId) ON DELETE CASCADE,
    ModuleName    NVARCHAR(200) NULL,          -- module of the page the user asked from
    RoutePath     NVARCHAR(500) NULL,
    Question      NVARCHAR(1000) NOT NULL,
    Answered      BIT NOT NULL,
    OutOfScope    BIT NOT NULL,
    Reason        NVARCHAR(20) NOT NULL,        -- answered | outOfScope | noDocuments | document | documentNotFound | documentUnavailable | actionUnsupported | clarify
    Intent        NVARCHAR(30) NULL,            -- how_to | information | execute_action | document_request | action_status | clarify
    Answer        NVARCHAR(MAX) NULL,
    SourcesJson   NVARCHAR(MAX) NULL,
    TopScore      FLOAT NULL,                   -- best retrieval similarity (for tuning Knowledge:MinScore)
    Mode          NVARCHAR(10) NOT NULL,        -- gemini | mock
    ReporterEmail NVARCHAR(255) NULL,
    CreatedAt     DATETIME2 NOT NULL CONSTRAINT DF_KnowledgeQueries_CreatedAt DEFAULT SYSUTCDATETIME()
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_KnowledgeQueries_Project')
    CREATE INDEX IX_KnowledgeQueries_Project ON dbo.KnowledgeQueries(ProjectId, CreatedAt DESC);
GO

/* BRD/PRD upload log: every upload attempt per module, successful or failed (spec docs/sdd/specs/brd-upload-log.md). No secrets. */
IF OBJECT_ID(N'dbo.BrdUploads', N'U') IS NULL
CREATE TABLE dbo.BrdUploads (
    UploadId      INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_BrdUploads PRIMARY KEY,
    ModuleId      INT NOT NULL CONSTRAINT FK_BrdUploads_Modules REFERENCES dbo.ProjectModules(ModuleId) ON DELETE CASCADE,
    FileName      NVARCHAR(255) NOT NULL,
    FileSizeBytes BIGINT NULL,
    Status        NVARCHAR(20) NOT NULL,        -- Indexed | Failed
    Error         NVARCHAR(500) NULL,           -- why a failed upload was rejected
    PageCount     INT NULL,
    OcrPages      INT NULL,
    SkippedPages  INT NULL,
    ChunkCount    INT NULL,
    EmbeddingMode NVARCHAR(20) NULL,            -- gemini | mock
    WarningsJson  NVARCHAR(MAX) NULL,
    UploadedAt    DATETIME2 NOT NULL CONSTRAINT DF_BrdUploads_UploadedAt DEFAULT SYSUTCDATETIME()
);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_BrdUploads_Module')
    CREATE INDEX IX_BrdUploads_Module ON dbo.BrdUploads(ModuleId, UploadedAt DESC);
GO

/* One-time history for documents indexed before the log existed (derived from existing rows, not demo data; idempotent). */
INSERT INTO dbo.BrdUploads (ModuleId, FileName, Status, PageCount, OcrPages, ChunkCount, EmbeddingMode, UploadedAt)
SELECT m.ModuleId, m.BrdFileName, N'Indexed', m.BrdPageCount, m.BrdOcrPages, m.ChunkCount,
       CAST(NULL AS NVARCHAR(20)),
       COALESCE(m.UploadedAt, SYSUTCDATETIME())
FROM dbo.ProjectModules m
WHERE m.BrdFileName IS NOT NULL
  AND NOT EXISTS (SELECT 1 FROM dbo.BrdUploads u WHERE u.ModuleId = m.ModuleId);
GO

/* Original uploaded documents, byte for byte, so the help assistant can hand out the real SOP/BRD PDF
   (spec docs/sdd/specs/assistant-intents-and-documents.md). One row per module + file name; re-upload replaces it. No secrets. */
IF OBJECT_ID(N'dbo.ModuleDocumentFiles', N'U') IS NULL
CREATE TABLE dbo.ModuleDocumentFiles (
    FileId        INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ModuleDocumentFiles PRIMARY KEY,
    ModuleId      INT NOT NULL CONSTRAINT FK_ModuleDocumentFiles_Modules REFERENCES dbo.ProjectModules(ModuleId) ON DELETE CASCADE,
    FileName      NVARCHAR(255) NOT NULL,
    ContentType   NVARCHAR(100) NOT NULL,
    SizeBytes     BIGINT NOT NULL,
    Sha256        CHAR(64) NOT NULL,
    Content       VARBINARY(MAX) NOT NULL,
    UploadedAt    DATETIME2 NOT NULL CONSTRAINT DF_ModuleDocumentFiles_UploadedAt DEFAULT SYSUTCDATETIME(),
    CONSTRAINT UQ_ModuleDocumentFiles_Module_File UNIQUE (ModuleId, FileName)
);
IF COL_LENGTH(N'dbo.VerificationRuns', N'StepsJson') IS NULL ALTER TABLE dbo.VerificationRuns ADD StepsJson NVARCHAR(MAX) NULL;   -- per-step log + screenshot (spec targeted-reproduction.md)
IF COL_LENGTH(N'dbo.KnowledgeQueries', N'Intent') IS NULL ALTER TABLE dbo.KnowledgeQueries ADD Intent NVARCHAR(30) NULL;
GO

SELECT N'Schema ready' AS Result,
       (SELECT COUNT(*) FROM dbo.Teams) AS Teams, (SELECT COUNT(*) FROM dbo.Projects) AS Projects,
       (SELECT COUNT(*) FROM dbo.ProjectModules) AS Modules, (SELECT COUNT(*) FROM dbo.SupportTickets) AS Tickets;
