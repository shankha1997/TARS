/* =====================================================================================
   TARS Studio — Chat History Stored Procedures
   ===================================================================================== */
USE TarsChatbotStudioDb;
GO

CREATE OR ALTER PROCEDURE dbo.usp_ChatSessions_Get
    @SessionId UNIQUEIDENTIFIER
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT SessionId, ProjectId, ModuleId, Title, Source, ModelUsed, AnalysisMode,
           MessageCount, TotalTokens, CreatedAt, UpdatedAt
    FROM dbo.ChatSessions
    WHERE SessionId = @SessionId;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_ChatMessages_GetBySession
    @SessionId UNIQUEIDENTIFIER
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT MessageId, SessionId, Role, Content, StepsJson, ImagesJson, SourcesJson, DocumentsJson,
           InScope, Reason, TopScore, ModelUsed, AnalysisMode, PromptTokens, OutputTokens, TotalTokens, LatencyMs, CreatedAt
    FROM dbo.ChatMessages
    WHERE SessionId = @SessionId
    ORDER BY CreatedAt ASC, MessageId ASC;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_ChatHistory_SaveExchange
    @RequestedSessionId UNIQUEIDENTIFIER = NULL,
    @ProjectId          INT,
    @ModuleId           INT              = NULL,
    @Source             NVARCHAR(30),
    @ModelUsed          NVARCHAR(100),
    @AnalysisMode       NVARCHAR(40),
    @Title              NVARCHAR(250),
    @UserQuestion       NVARCHAR(MAX),
    @AssistantContent   NVARCHAR(MAX),
    @StepsJson          NVARCHAR(MAX)    = NULL,
    @ImagesJson         NVARCHAR(MAX)    = NULL,
    @SourcesJson        NVARCHAR(MAX)    = NULL,
    @DocumentsJson      NVARCHAR(MAX)    = NULL,
    @InScope            BIT,
    @Reason             NVARCHAR(60),
    @TopScore           FLOAT            = NULL,
    @PromptTokens       INT,
    @OutputTokens       INT,
    @TotalTokens        INT,
    @LatencyMs          INT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @ownTran BIT = CASE WHEN @@TRANCOUNT = 0 THEN 1 ELSE 0 END;
    IF @ownTran = 1 BEGIN TRANSACTION;
    ELSE SAVE TRANSACTION SpChatSaveExchange;

    BEGIN TRY
        DECLARE @sessionId UNIQUEIDENTIFIER;
        DECLARE @exists BIT = 0;

        IF @RequestedSessionId IS NOT NULL AND @RequestedSessionId <> '00000000-0000-0000-0000-000000000000'
        BEGIN
            DECLARE @ownerProject INT;
            SELECT @ownerProject = ProjectId
            FROM dbo.ChatSessions WITH (UPDLOCK, HOLDLOCK)
            WHERE SessionId = @RequestedSessionId;

            IF @ownerProject IS NOT NULL
            BEGIN
                IF @ownerProject <> @ProjectId
                    THROW 50001, N'SessionId belongs to another project.', 1;
                SET @exists = 1;
            END
            SET @sessionId = @RequestedSessionId;
        END
        ELSE
        BEGIN
            SET @sessionId = NEWID();
        END

        IF @exists = 0
        BEGIN
            INSERT INTO dbo.ChatSessions
                (SessionId, ProjectId, ModuleId, Title, Source, ModelUsed, AnalysisMode, MessageCount, TotalTokens)
            VALUES
                (@sessionId, @ProjectId, @ModuleId, @Title, @Source, @ModelUsed, @AnalysisMode, 0, 0);
        END

        INSERT INTO dbo.ChatMessages (SessionId, Role, Content)
        VALUES (@sessionId, N'user', @UserQuestion);

        DECLARE @insertedMsg TABLE (MessageId BIGINT NOT NULL);

        INSERT INTO dbo.ChatMessages
            (SessionId, Role, Content, StepsJson, ImagesJson, SourcesJson, DocumentsJson,
             InScope, Reason, TopScore, ModelUsed, AnalysisMode, PromptTokens, OutputTokens, TotalTokens, LatencyMs)
        OUTPUT INSERTED.MessageId INTO @insertedMsg (MessageId)
        VALUES
            (@sessionId, N'assistant', @AssistantContent, @StepsJson, @ImagesJson, @SourcesJson, @DocumentsJson,
             @InScope, @Reason, @TopScore, @ModelUsed, @AnalysisMode, @PromptTokens, @OutputTokens, @TotalTokens, @LatencyMs);

        DECLARE @assistantMessageId BIGINT = (SELECT TOP 1 MessageId FROM @insertedMsg);

        UPDATE dbo.ChatSessions
        SET MessageCount = MessageCount + 2,
            TotalTokens  = TotalTokens + @TotalTokens,
            ModelUsed    = @ModelUsed,
            AnalysisMode = @AnalysisMode,
            ModuleId     = COALESCE(@ModuleId, ModuleId),
            UpdatedAt    = SYSUTCDATETIME()
        WHERE SessionId = @sessionId;

        IF @ownTran = 1 COMMIT TRANSACTION;

        SELECT @sessionId AS SessionId, @assistantMessageId AS AssistantMessageId;
    END TRY
    BEGIN CATCH
        IF @ownTran = 1
        BEGIN
            IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        END
        ELSE IF XACT_STATE() = 1
        BEGIN
            ROLLBACK TRANSACTION SpChatSaveExchange;
        END
        ;THROW;
    END CATCH
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_ChatSessions_ListPaged
    @ProjectId INT           = NULL,
    @Source    NVARCHAR(30)  = NULL,
    @Search    NVARCHAR(300) = NULL,
    @Offset    INT           = 0,
    @PageSize  INT           = 30
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT COUNT(*) AS TotalCount
    FROM dbo.ChatSessions s
    WHERE (@ProjectId IS NULL OR s.ProjectId = @ProjectId)
      AND (@Source    IS NULL OR s.Source    = @Source)
      AND (@Search    IS NULL
           OR s.Title LIKE @Search ESCAPE N'\'
           OR EXISTS (SELECT 1 FROM dbo.ChatMessages m WHERE m.SessionId = s.SessionId AND m.Content LIKE @Search ESCAPE N'\'));

    SELECT s.SessionId, s.ProjectId, p.ProjectCode, p.ProjectName, s.ModuleId, pm.ModuleName,
           s.Title, s.Source, s.ModelUsed, s.AnalysisMode, s.MessageCount, s.TotalTokens,
           s.CreatedAt, s.UpdatedAt
    FROM dbo.ChatSessions s
    JOIN dbo.Projects p ON p.ProjectId = s.ProjectId
    LEFT JOIN dbo.ProjectModules pm ON pm.ModuleId = s.ModuleId
    WHERE (@ProjectId IS NULL OR s.ProjectId = @ProjectId)
      AND (@Source    IS NULL OR s.Source    = @Source)
      AND (@Search    IS NULL
           OR s.Title LIKE @Search ESCAPE N'\'
           OR EXISTS (SELECT 1 FROM dbo.ChatMessages m WHERE m.SessionId = s.SessionId AND m.Content LIKE @Search ESCAPE N'\'))
    ORDER BY s.UpdatedAt DESC, s.CreatedAt DESC
    OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_ChatSessions_GetSummary
    @SessionId UNIQUEIDENTIFIER
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT s.SessionId, s.ProjectId, p.ProjectCode, p.ProjectName, s.ModuleId, pm.ModuleName,
           s.Title, s.Source, s.ModelUsed, s.AnalysisMode, s.MessageCount, s.TotalTokens,
           s.CreatedAt, s.UpdatedAt
    FROM dbo.ChatSessions s
    JOIN dbo.Projects p ON p.ProjectId = s.ProjectId
    LEFT JOIN dbo.ProjectModules pm ON pm.ModuleId = s.ModuleId
    WHERE s.SessionId = @SessionId;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_ChatSessions_Rename
    @SessionId UNIQUEIDENTIFIER,
    @Title     NVARCHAR(250)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE dbo.ChatSessions
    SET Title     = @Title,
        UpdatedAt = SYSUTCDATETIME()
    WHERE SessionId = @SessionId;

    SELECT @@ROWCOUNT AS AffectedRows;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_ChatSessions_Delete
    @SessionId UNIQUEIDENTIFIER
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DELETE FROM dbo.ChatSessions
    WHERE SessionId = @SessionId;

    SELECT @@ROWCOUNT AS AffectedRows;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_ChatSessions_Clear
    @ProjectId INT = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @ProjectId IS NOT NULL
        DELETE FROM dbo.ChatSessions WHERE ProjectId = @ProjectId;
    ELSE
        DELETE FROM dbo.ChatSessions;

    SELECT @@ROWCOUNT AS AffectedRows;
END;
GO
