using Dapper;

namespace Tars.Api.Data;

/// Log of process-guide questions (dbo.KnowledgeQueries). No tokens or screenshots are ever stored here.
public sealed class KnowledgeRepository(IDbConnectionFactory db)
{
    public async Task<int> LogAsync(int projectId, string? moduleName, string? routePath, string question, bool answered, bool outOfScope,
                                    string reason, string? answer, string? sourcesJson, double? topScore, string mode, string? reporterEmail, string? intent = null)
    {
        using var c = db.Create();
        return await c.ExecuteScalarAsync<int>(
            "INSERT INTO dbo.KnowledgeQueries(ProjectId,ModuleName,RoutePath,Question,Answered,OutOfScope,Reason,Answer,SourcesJson,TopScore,Mode,ReporterEmail,Intent) " +
            "OUTPUT INSERTED.QueryId VALUES(@projectId,@moduleName,@routePath,@question,@answered,@outOfScope,@reason,@answer,@sourcesJson,@topScore,@mode,@reporterEmail,@intent)",
            new
            {
                intent,
                projectId,
                moduleName = Trunc(moduleName, 200),
                routePath = Trunc(routePath, 500),
                question = Trunc(question, 1000),
                answered, outOfScope, reason, answer, sourcesJson, topScore, mode,
                reporterEmail = Trunc(reporterEmail, 255)
            });
    }

    private static string? Trunc(string? s, int n) => s is null ? null : s.Length <= n ? s : s[..n];
}
