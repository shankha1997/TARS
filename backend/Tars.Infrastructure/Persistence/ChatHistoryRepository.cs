using Dapper;
using Tars.Application.DTOs.Chat;
using Tars.Application.Interfaces.Repositories;
using Tars.Domain.Entities;

namespace Tars.Infrastructure.Persistence;

public sealed class ChatHistoryRepository(IDbConnectionFactory db) : IChatHistoryRepository
{
    public async Task<ChatSession?> GetSessionAsync(Guid sessionId)
    {
        const string sql = """
            SELECT session_id AS "SessionId",
                   project_id AS "ProjectId",
                   module_id AS "ModuleId",
                   title AS "Title",
                   source AS "Source",
                   model_used AS "ModelUsed",
                   analysis_mode AS "AnalysisMode",
                   message_count AS "MessageCount",
                   total_tokens AS "TotalTokens",
                   created_at AS "CreatedAt",
                   updated_at AS "UpdatedAt"
            FROM public.chat_sessions
            WHERE session_id = @SessionId;
            """;

        using var c = await db.OpenAsync();
        return await c.QuerySingleOrDefaultAsync<ChatSession>(sql, new { SessionId = sessionId });
    }

    public async Task<List<ChatMessage>> GetMessagesAsync(Guid sessionId)
    {
        const string sql = """
            SELECT message_id AS "MessageId",
                   session_id AS "SessionId",
                   role AS "Role",
                   content AS "Content",
                   steps_json AS "StepsJson",
                   images_json AS "ImagesJson",
                   sources_json AS "SourcesJson",
                   documents_json AS "DocumentsJson",
                   in_scope AS "InScope",
                   reason AS "Reason",
                   top_score AS "TopScore",
                   model_used AS "ModelUsed",
                   analysis_mode AS "AnalysisMode",
                   prompt_tokens AS "PromptTokens",
                   output_tokens AS "OutputTokens",
                   total_tokens AS "TotalTokens",
                   latency_ms AS "LatencyMs",
                   created_at AS "CreatedAt"
            FROM public.chat_messages
            WHERE session_id = @SessionId
            ORDER BY created_at ASC, message_id ASC;
            """;

        using var c = await db.OpenAsync();
        return (await c.QueryAsync<ChatMessage>(sql, new { SessionId = sessionId })).ToList();
    }

    public async Task<(Guid SessionId, long AssistantMessageId)> SaveExchangeAsync(
        Guid? requestedSessionId,
        int projectId,
        int? moduleId,
        string source,
        string modelUsed,
        string analysisMode,
        string userQuestion,
        string assistantContent,
        string? stepsJson,
        string? imagesJson,
        string? sourcesJson,
        string? documentsJson,
        bool inScope,
        string reason,
        double? topScore,
        int promptTokens,
        int outputTokens,
        int totalTokens,
        int latencyMs)
    {
        using var conn = await db.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync();

        var exists = false;
        Guid sessionId;
        if (requestedSessionId is Guid reqId && reqId != Guid.Empty)
        {
            var ownerProject = await conn.QuerySingleOrDefaultAsync<int?>(
                "SELECT project_id FROM public.chat_sessions WHERE session_id = @SessionId FOR UPDATE;",
                new { SessionId = reqId },
                tx);

            if (ownerProject is int owner)
            {
                if (owner != projectId)
                    throw new InvalidOperationException("SessionId belongs to another project.");
                exists = true;
            }
            sessionId = reqId;
        }
        else
        {
            sessionId = Guid.NewGuid();
        }

        if (!exists)
        {
            const string insertSession = """
                INSERT INTO public.chat_sessions
                    (session_id, project_id, module_id, title, source, model_used, analysis_mode, message_count, total_tokens)
                VALUES
                    (@SessionId, @ProjectId, @ModuleId, @Title, @Source, @ModelUsed, @AnalysisMode, 0, 0);
                """;
            await conn.ExecuteAsync(insertSession, new
            {
                SessionId = sessionId,
                ProjectId = projectId,
                ModuleId = moduleId,
                Title = BuildTitle(userQuestion),
                Source = source,
                ModelUsed = modelUsed,
                AnalysisMode = analysisMode
            }, tx);
        }

        await conn.ExecuteAsync(
            "INSERT INTO public.chat_messages (session_id, role, content) VALUES (@SessionId, 'user', @Content);",
            new { SessionId = sessionId, Content = userQuestion },
            tx);

        const string insertAssistant = """
            INSERT INTO public.chat_messages
                (session_id, role, content, steps_json, images_json, sources_json, documents_json,
                 in_scope, reason, top_score, model_used, analysis_mode, prompt_tokens, output_tokens, total_tokens, latency_ms)
            VALUES
                (@SessionId, 'assistant', @Content, @StepsJson, @ImagesJson, @SourcesJson, @DocumentsJson,
                 @InScope, @Reason, @TopScore, @ModelUsed, @AnalysisMode, @PromptTokens, @OutputTokens, @TotalTokens, @LatencyMs)
            RETURNING message_id;
            """;

        var assistantMessageId = await conn.ExecuteScalarAsync<long>(insertAssistant, new
        {
            SessionId = sessionId,
            Content = assistantContent,
            StepsJson = stepsJson,
            ImagesJson = imagesJson,
            SourcesJson = sourcesJson,
            DocumentsJson = documentsJson,
            InScope = inScope,
            Reason = reason,
            TopScore = topScore,
            ModelUsed = modelUsed,
            AnalysisMode = analysisMode,
            PromptTokens = promptTokens,
            OutputTokens = outputTokens,
            TotalTokens = totalTokens,
            LatencyMs = latencyMs
        }, tx);

        const string updateSession = """
            UPDATE public.chat_sessions
            SET message_count = message_count + 2,
                total_tokens  = total_tokens + @TotalTokens,
                model_used    = @ModelUsed,
                analysis_mode = @AnalysisMode,
                module_id     = COALESCE(@ModuleId, module_id),
                updated_at    = now()
            WHERE session_id = @SessionId;
            """;

        await conn.ExecuteAsync(updateSession, new
        {
            SessionId = sessionId,
            TotalTokens = totalTokens,
            ModelUsed = modelUsed,
            AnalysisMode = analysisMode,
            ModuleId = moduleId
        }, tx);

        await tx.CommitAsync();
        return (sessionId, assistantMessageId);
    }

    public async Task<ChatSessionPageDto> ListSessionsAsync(int? projectId, string? search, string? source, int page, int pageSize)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var offset = (page - 1) * pageSize;
        var q = string.IsNullOrWhiteSpace(search) ? null : $"%{EscapeLike(search.Trim())}%";
        var src = string.IsNullOrWhiteSpace(source) ? null : source.Trim();

        const string sql = """
            SELECT COUNT(*)::int
            FROM public.chat_sessions s
            WHERE (@ProjectId::int IS NULL OR s.project_id = @ProjectId)
              AND (@Source::text IS NULL OR s.source = @Source)
              AND (@Search::text IS NULL
                   OR s.title ILIKE @Search ESCAPE '\'
                   OR EXISTS (SELECT 1 FROM public.chat_messages m WHERE m.session_id = s.session_id AND m.content ILIKE @Search ESCAPE '\'));

            SELECT s.session_id AS "SessionId",
                   s.project_id AS "ProjectId",
                   p.project_code AS "ProjectCode",
                   p.project_name AS "ProjectName",
                   s.module_id AS "ModuleId",
                   pm.module_name AS "ModuleName",
                   s.title AS "Title",
                   s.source AS "Source",
                   s.model_used AS "ModelUsed",
                   s.analysis_mode AS "AnalysisMode",
                   s.message_count AS "MessageCount",
                   s.total_tokens AS "TotalTokens",
                   s.created_at AS "CreatedAt",
                   s.updated_at AS "UpdatedAt"
            FROM public.chat_sessions s
            JOIN public.projects p ON p.project_id = s.project_id
            LEFT JOIN public.project_modules pm ON pm.module_id = s.module_id
            WHERE (@ProjectId::int IS NULL OR s.project_id = @ProjectId)
              AND (@Source::text IS NULL OR s.source = @Source)
              AND (@Search::text IS NULL
                   OR s.title ILIKE @Search ESCAPE '\'
                   OR EXISTS (SELECT 1 FROM public.chat_messages m WHERE m.session_id = s.session_id AND m.content ILIKE @Search ESCAPE '\'))
            ORDER BY s.updated_at DESC, s.created_at DESC
            LIMIT @PageSize OFFSET @Offset;
            """;

        using var c = await db.OpenAsync();
        using var multi = await c.QueryMultipleAsync(sql, new
        {
            ProjectId = projectId,
            Source = src,
            Search = q,
            Offset = offset,
            PageSize = pageSize
        });

        var total = await multi.ReadSingleAsync<int>();
        var items = (await multi.ReadAsync<ChatSessionSummaryDto>()).ToList();
        return new ChatSessionPageDto(items, total, page, pageSize);
    }

    public async Task<ChatSessionSummaryDto?> GetSessionSummaryAsync(Guid sessionId)
    {
        const string sql = """
            SELECT s.session_id AS "SessionId",
                   s.project_id AS "ProjectId",
                   p.project_code AS "ProjectCode",
                   p.project_name AS "ProjectName",
                   s.module_id AS "ModuleId",
                   pm.module_name AS "ModuleName",
                   s.title AS "Title",
                   s.source AS "Source",
                   s.model_used AS "ModelUsed",
                   s.analysis_mode AS "AnalysisMode",
                   s.message_count AS "MessageCount",
                   s.total_tokens AS "TotalTokens",
                   s.created_at AS "CreatedAt",
                   s.updated_at AS "UpdatedAt"
            FROM public.chat_sessions s
            JOIN public.projects p ON p.project_id = s.project_id
            LEFT JOIN public.project_modules pm ON pm.module_id = s.module_id
            WHERE s.session_id = @SessionId;
            """;

        using var c = await db.OpenAsync();
        return await c.QuerySingleOrDefaultAsync<ChatSessionSummaryDto>(sql, new { SessionId = sessionId });
    }

    public async Task<bool> RenameAsync(Guid sessionId, string title)
    {
        const string sql = """
            UPDATE public.chat_sessions
            SET title      = @Title,
                updated_at = now()
            WHERE session_id = @SessionId;
            """;

        using var c = await db.OpenAsync();
        var affected = await c.ExecuteAsync(sql, new { SessionId = sessionId, Title = Cut(title.Trim(), 250) });
        return affected > 0;
    }

    public async Task<bool> DeleteAsync(Guid sessionId)
    {
        using var c = await db.OpenAsync();
        var affected = await c.ExecuteAsync("DELETE FROM public.chat_sessions WHERE session_id = @SessionId;", new { SessionId = sessionId });
        return affected > 0;
    }

    public async Task<int> ClearAsync(int? projectId)
    {
        using var c = await db.OpenAsync();
        if (projectId is int pid)
            return await c.ExecuteAsync("DELETE FROM public.chat_sessions WHERE project_id = @ProjectId;", new { ProjectId = pid });
        return await c.ExecuteAsync("DELETE FROM public.chat_sessions;");
    }

    private static string BuildTitle(string question)
    {
        var clean = string.Join(' ', (question ?? "").Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length == 0) return "New chat";
        return clean.Length <= 80 ? clean : clean[..77].TrimEnd() + "…";
    }

    private static string EscapeLike(string value) =>
        value.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");

    private static string Cut(string s, int n) => s.Length <= n ? s : s[..n];
}
