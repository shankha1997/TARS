/* =====================================================================================
   TARS Studio — Master Stored Procedure Deployment Script
   Idempotent: executes sp_Types.sql followed by all domain stored procedure files.
   Run from repository root:
     sqlcmd -S "localhost\SQLEXPRESS" -E -C -b -i database\deploy-procedures.sql
   ===================================================================================== */
:r database\stored-procedures\sp_Types.sql
:r database\stored-procedures\sp_AiSettings.sql
:r database\stored-procedures\sp_Projects.sql
:r database\stored-procedures\sp_ModulesAndChunks.sql
:r database\stored-procedures\sp_DocumentFiles.sql
:r database\stored-procedures\sp_DocumentImages.sql
:r database\stored-procedures\sp_BrdUploads.sql
:r database\stored-procedures\sp_ChatHistory.sql
:r database\stored-procedures\sp_Usage.sql
:r database\stored-procedures\sp_Dashboard.sql
:r database\stored-procedures\sp_Analytics.sql
GO

SELECT N'Stored procedures deployed' AS Result,
       (SELECT COUNT(*) FROM sys.procedures WHERE is_ms_shipped = 0 AND name LIKE N'usp_%') AS ProcedureCount,
       (SELECT COUNT(*) FROM sys.table_types WHERE is_user_defined = 1) AS TableTypeCount;
GO
