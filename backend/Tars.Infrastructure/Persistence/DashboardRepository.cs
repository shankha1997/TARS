using Dapper;
using Tars.Application.DTOs.Dashboard;
using Tars.Application.Interfaces.Repositories;

namespace Tars.Infrastructure.Persistence;

public sealed class DashboardRepository(IDbConnectionFactory db) : IDashboardRepository
{
    public async Task<DashboardCountsRow> GetCountsAsync()
    {
        const string sql = """
            SELECT (SELECT COUNT(*)::int FROM public.projects) AS "Projects",
                   (SELECT COUNT(*)::int FROM public.projects WHERE is_active = true) AS "ActiveProjects",
                   (SELECT COUNT(*)::int FROM (
                       SELECT DISTINCT m.project_id, d.document_name
                       FROM public.module_doc_chunks d
                       JOIN public.project_modules m ON m.module_id = d.module_id
                   ) x) AS "Documents",
                   (SELECT COUNT(*)::int FROM public.module_doc_chunks) AS "Chunks",
                   (SELECT COUNT(*)::int FROM public.module_doc_images) AS "Images",
                   (SELECT COUNT(*)::int FROM public.chat_sessions) AS "ChatSessions",
                   (SELECT COUNT(*)::int FROM public.chat_messages) AS "ChatMessages";
            """;

        using var c = await db.OpenAsync();
        return await c.QuerySingleAsync<DashboardCountsRow>(sql);
    }
}
