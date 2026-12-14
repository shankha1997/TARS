/* =====================================================================================
   TARS Studio — AI Provider Settings Stored Procedures
   ===================================================================================== */
USE TarsChatbotStudioDb;
GO

CREATE OR ALTER PROCEDURE dbo.usp_AiSettings_GetByProvider
    @Provider NVARCHAR(50) = N'Gemini'
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT SettingId,
           Provider,
           ApiKeyEnc,
           ApiKeyLast4,
           DefaultModel,
           DefaultAnalysisMode,
           EmbeddingModel,
           QuotaTier,
           ModelLimitsJson,
           IsValidated,
           LastValidatedAt,
           UpdatedAt
    FROM dbo.AiProviderSettings
    WHERE Provider = @Provider;
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_AiSettings_Upsert
    @Provider            NVARCHAR(50),
    @ApiKeyEnc           NVARCHAR(MAX) = NULL,
    @ApiKeyLast4         NVARCHAR(10)  = NULL,
    @DefaultModel        NVARCHAR(100),
    @DefaultAnalysisMode NVARCHAR(40),
    @EmbeddingModel      NVARCHAR(100),
    @QuotaTier           NVARCHAR(40),
    @ModelLimitsJson     NVARCHAR(MAX) = NULL,
    @IsValidated         BIT,
    @LastValidatedAt     DATETIME2     = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    DECLARE @ownTran BIT = CASE WHEN @@TRANCOUNT = 0 THEN 1 ELSE 0 END;
    IF @ownTran = 1 BEGIN TRANSACTION;
    ELSE SAVE TRANSACTION SpAiSettingsUpsert;

    BEGIN TRY
        UPDATE dbo.AiProviderSettings WITH (UPDLOCK, HOLDLOCK)
        SET ApiKeyEnc           = @ApiKeyEnc,
            ApiKeyLast4         = @ApiKeyLast4,
            DefaultModel        = @DefaultModel,
            DefaultAnalysisMode = @DefaultAnalysisMode,
            EmbeddingModel      = @EmbeddingModel,
            QuotaTier           = @QuotaTier,
            ModelLimitsJson     = @ModelLimitsJson,
            IsValidated         = @IsValidated,
            LastValidatedAt     = @LastValidatedAt,
            UpdatedAt           = SYSUTCDATETIME()
        WHERE Provider = @Provider;

        IF @@ROWCOUNT = 0
        BEGIN
            INSERT INTO dbo.AiProviderSettings
                (Provider, ApiKeyEnc, ApiKeyLast4, DefaultModel, DefaultAnalysisMode, EmbeddingModel, QuotaTier, ModelLimitsJson, IsValidated, LastValidatedAt)
            VALUES
                (@Provider, @ApiKeyEnc, @ApiKeyLast4, @DefaultModel, @DefaultAnalysisMode, @EmbeddingModel, @QuotaTier, @ModelLimitsJson, @IsValidated, @LastValidatedAt);
        END

        IF @ownTran = 1 COMMIT TRANSACTION;
    END TRY
    BEGIN CATCH
        IF @ownTran = 1
        BEGIN
            IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
        END
        ELSE IF XACT_STATE() = 1
        BEGIN
            ROLLBACK TRANSACTION SpAiSettingsUpsert;
        END
        ;THROW;
    END CATCH
END;
GO

CREATE OR ALTER PROCEDURE dbo.usp_AiSettings_UpdateValidation
    @Provider    NVARCHAR(50),
    @IsValidated BIT,
    @ValidatedAt DATETIME2 = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    UPDATE dbo.AiProviderSettings
    SET IsValidated     = @IsValidated,
        LastValidatedAt = @ValidatedAt,
        UpdatedAt       = SYSUTCDATETIME()
    WHERE Provider = @Provider;
END;
GO
