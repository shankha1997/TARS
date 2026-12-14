/* =====================================================================================
   TARS Studio — User-Defined Table Types (Idempotent)
   ===================================================================================== */
USE TarsChatbotStudioDb;
GO

IF TYPE_ID(N'dbo.IntIdList') IS NULL
CREATE TYPE dbo.IntIdList AS TABLE
(
    Id INT NOT NULL PRIMARY KEY
);
GO

IF TYPE_ID(N'dbo.ChunkInsertTableType') IS NULL
CREATE TYPE dbo.ChunkInsertTableType AS TABLE
(
    ChunkIndex   INT           NOT NULL,
    SectionTitle NVARCHAR(255) NULL,
    ChunkText    NVARCHAR(MAX) NOT NULL,
    StartPage    INT           NULL,
    EndPage      INT           NULL,
    ImageIdsJson NVARCHAR(500) NULL
);
GO

IF TYPE_ID(N'dbo.DocImageInsertTableType') IS NULL
CREATE TYPE dbo.DocImageInsertTableType AS TABLE
(
    SortOrder     INT            NOT NULL,
    PageNumber    INT            NOT NULL,
    FigureOrder   INT            NOT NULL,
    SectionTitle  NVARCHAR(255)  NULL,
    SectionFamily NVARCHAR(255)  NULL,
    Caption       NVARCHAR(500)  NULL,
    ContentType   NVARCHAR(50)   NOT NULL,
    Width         INT            NOT NULL,
    Height        INT            NOT NULL,
    Sha256        CHAR(64)       NOT NULL,
    Content       VARBINARY(MAX) NOT NULL
);
GO
