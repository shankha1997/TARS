/* =====================================================================================
   TARS Studio — Dashboard Stored Procedures
   ===================================================================================== */
USE TarsChatbotStudioDb;
GO

CREATE OR ALTER PROCEDURE dbo.usp_Dashboard_GetCounts
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    SELECT (SELECT COUNT(ProjectId) FROM dbo.Projects) AS Projects,
           (SELECT COUNT(ProjectId) FROM dbo.Projects WHERE IsActive = 1) AS ActiveProjects,
           (SELECT COUNT(*) FROM (SELECT DISTINCT m.ProjectId, d.DocumentName FROM dbo.ModuleDocChunks d JOIN dbo.ProjectModules m ON m.ModuleId = d.ModuleId) x) AS Documents,
           (SELECT COUNT(*) FROM dbo.ModuleDocChunks) AS Chunks,
           (SELECT COUNT(*) FROM dbo.ModuleDocImages) AS Images,
           (SELECT COUNT(*) FROM dbo.ChatSessions) AS ChatSessions,
           (SELECT COUNT(*) FROM dbo.ChatMessages) AS ChatMessages;
END;
GO
