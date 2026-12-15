using Dapper;
using Tars.Application.DTOs.Analytics;
using Tars.Application.Interfaces.Repositories;

namespace Tars.Infrastructure.Persistence;

public sealed class AnalyticsRepository(IDbConnectionFactory db) : IAnalyticsRepository
{
    public async Task<AnalyticsRawData> GetAsync(DateTime fromUtc, DateTime toUtc, DateTime prevFromUtc, int? projectId, bool hourly, int tzOffsetMinutes)
    {
        const string sql = """
            /* 1 Overview */
            WITH periods AS (
                SELECT true  AS is_current, @From::timestamptz AS f, @To::timestamptz   AS t
                UNION ALL
                SELECT false AS is_current, @PrevFrom::timestamptz AS f, @From::timestamptz AS t
            )
            SELECT p.is_current AS "IsCurrent",
                   a.requests AS "Requests",
                   a.prompt_tokens AS "PromptTokens",
                   a.output_tokens AS "OutputTokens",
                   a.total_tokens AS "TotalTokens",
                   a.failed_requests AS "FailedRequests",
                   a.avg_latency_ms AS "AvgLatencyMs",
                   COALESCE(p95.p95_latency_ms, 0)::int AS "P95LatencyMs",
                   s.sessions AS "Sessions",
                   m.messages AS "Messages",
                   m.grounded_answers AS "GroundedAnswers",
                   m.refused_answers AS "RefusedAnswers",
                   m.avg_top_score AS "AvgTopScore",
                   m.avg_answer_tokens AS "AvgAnswerTokens",
                   m.avg_answer_latency_ms AS "AvgAnswerLatencyMs",
                   u.uploads AS "Uploads"
            FROM periods p
            CROSS JOIN LATERAL (
                SELECT COUNT(*)::int AS requests,
                       COALESCE(SUM(l.prompt_tokens::bigint), 0)::bigint AS prompt_tokens,
                       COALESCE(SUM(l.output_tokens::bigint), 0)::bigint AS output_tokens,
                       COALESCE(SUM(l.total_tokens::bigint), 0)::bigint AS total_tokens,
                       COALESCE(SUM(CASE WHEN l.succeeded = false THEN 1 ELSE 0 END), 0)::int AS failed_requests,
                       COALESCE(AVG(NULLIF(l.latency_ms, 0)), 0)::int AS avg_latency_ms
                FROM public.api_usage_logs l
                WHERE l.created_at >= p.f AND l.created_at < p.t
                  AND (@ProjectId::int IS NULL OR l.project_id = @ProjectId)
            ) a
            LEFT JOIN LATERAL (
                SELECT percentile_disc(0.95) WITHIN GROUP (ORDER BY NULLIF(l.latency_ms, 0))::int AS p95_latency_ms
                FROM public.api_usage_logs l
                WHERE l.created_at >= p.f AND l.created_at < p.t
                  AND (@ProjectId::int IS NULL OR l.project_id = @ProjectId)
            ) p95 ON true
            CROSS JOIN LATERAL (
                SELECT COUNT(*)::int AS sessions
                FROM public.chat_sessions cs
                WHERE cs.created_at >= p.f AND cs.created_at < p.t
                  AND (@ProjectId::int IS NULL OR cs.project_id = @ProjectId)
            ) s
            CROSS JOIN LATERAL (
                SELECT COUNT(*)::int AS messages,
                       COALESCE(SUM(CASE WHEN cm.in_scope = true THEN 1 ELSE 0 END), 0)::int AS grounded_answers,
                       COALESCE(SUM(CASE WHEN cm.in_scope = false THEN 1 ELSE 0 END), 0)::int AS refused_answers,
                       AVG(cm.top_score)::double precision AS avg_top_score,
                       COALESCE(AVG(cm.total_tokens::bigint), 0)::bigint AS avg_answer_tokens,
                       COALESCE(AVG(NULLIF(cm.latency_ms, 0)), 0)::int AS avg_answer_latency_ms
                FROM public.chat_messages cm
                JOIN public.chat_sessions cs ON cs.session_id = cm.session_id
                WHERE cm.role = 'assistant'
                  AND cm.created_at >= p.f AND cm.created_at < p.t
                  AND (@ProjectId::int IS NULL OR cs.project_id = @ProjectId)
            ) m
            CROSS JOIN LATERAL (
                SELECT COUNT(*)::int AS uploads
                FROM public.brd_uploads b
                JOIN public.project_modules pm ON pm.module_id = b.module_id
                WHERE b.uploaded_at >= p.f AND b.uploaded_at < p.t
                  AND (@ProjectId::int IS NULL OR pm.project_id = @ProjectId)
            ) u;

            /* 2 Series (timestamp without time zone in server-local offset to preserve DateTimeKind.Unspecified) */
            WITH local_rows AS (
                SELECT CASE WHEN @Hourly
                            THEN date_trunc('hour', (l.created_at AT TIME ZONE 'UTC') + make_interval(mins => @TzOffsetMinutes))
                            ELSE date_trunc('day',  (l.created_at AT TIME ZONE 'UTC') + make_interval(mins => @TzOffsetMinutes))
                       END AS bucket,
                       l.prompt_tokens, l.output_tokens, l.succeeded, l.latency_ms
                FROM public.api_usage_logs l
                WHERE l.created_at >= @From AND l.created_at < @To
                  AND (@ProjectId::int IS NULL OR l.project_id = @ProjectId)
            )
            SELECT bucket AS "Bucket",
                   COUNT(*)::int AS "Requests",
                   COALESCE(SUM(prompt_tokens::bigint), 0)::bigint AS "PromptTokens",
                   COALESCE(SUM(output_tokens::bigint), 0)::bigint AS "OutputTokens",
                   COALESCE(SUM(CASE WHEN succeeded = false THEN 1 ELSE 0 END), 0)::int AS "Errors",
                   COALESCE(AVG(NULLIF(latency_ms, 0)), 0)::int AS "AvgLatencyMs"
            FROM local_rows
            GROUP BY bucket
            ORDER BY bucket;

            /* 3 Heatmap (weekday 0 = Sunday .. 6 = Saturday) */
            WITH local_rows AS (
                SELECT (l.created_at AT TIME ZONE 'UTC') + make_interval(mins => @TzOffsetMinutes) AS local_at
                FROM public.api_usage_logs l
                WHERE l.created_at >= @From AND l.created_at < @To
                  AND (@ProjectId::int IS NULL OR l.project_id = @ProjectId)
            )
            SELECT EXTRACT(DOW FROM local_at)::int AS "Weekday",
                   EXTRACT(HOUR FROM local_at)::int AS "Hour",
                   COUNT(*)::int AS "Requests"
            FROM local_rows
            GROUP BY 1, 2
            ORDER BY 1, 2;

            /* 4 Breakdowns */
            WITH b AS (
                SELECT l.model_id,
                       l.operation,
                       COALESCE(pr.project_code, 'unassigned') AS project_code,
                       COALESCE(pr.project_name, 'Unassigned') AS project_name,
                       l.prompt_tokens, l.output_tokens, l.total_tokens,
                       NULLIF(l.latency_ms, 0) AS lat, l.succeeded
                FROM public.api_usage_logs l
                LEFT JOIN public.projects pr ON pr.project_id = l.project_id
                WHERE l.created_at >= @From AND l.created_at < @To
                  AND (@ProjectId::int IS NULL OR l.project_id = @ProjectId)
            ),
            d AS (
                SELECT 'model'::text AS dimension, model_id AS key, model_id AS label, prompt_tokens, output_tokens, total_tokens, lat, succeeded FROM b
                UNION ALL
                SELECT 'operation'::text, operation, operation, prompt_tokens, output_tokens, total_tokens, lat, succeeded FROM b
                UNION ALL
                SELECT 'project'::text, project_code, project_name, prompt_tokens, output_tokens, total_tokens, lat, succeeded FROM b
            )
            SELECT dimension AS "Dimension",
                   key AS "Key",
                   MAX(label) AS "Label",
                   COUNT(*)::int AS "Requests",
                   COALESCE(SUM(prompt_tokens::bigint), 0)::bigint AS "PromptTokens",
                   COALESCE(SUM(output_tokens::bigint), 0)::bigint AS "OutputTokens",
                   COALESCE(SUM(total_tokens::bigint), 0)::bigint AS "TotalTokens",
                   COALESCE(AVG(lat), 0)::int AS "AvgLatencyMs",
                   COALESCE(percentile_disc(0.95) WITHIN GROUP (ORDER BY lat), 0)::int AS "P95LatencyMs",
                   SUM(CASE WHEN succeeded = false THEN 1 ELSE 0 END)::int AS "Errors"
            FROM d
            GROUP BY dimension, key
            ORDER BY dimension, "Requests" DESC, key;

            /* 5 ByStatus */
            SELECT CASE WHEN l.error_code IS NULL OR l.error_code = ''
                        THEN l.http_status::text
                        ELSE l.http_status::text || ' · ' || l.error_code END AS "Key",
                   COUNT(*)::int AS "Count"
            FROM public.api_usage_logs l
            WHERE l.created_at >= @From AND l.created_at < @To
              AND (@ProjectId::int IS NULL OR l.project_id = @ProjectId)
            GROUP BY 1
            ORDER BY "Count" DESC, "Key";

            /* 6 ChatReasons */
            SELECT COALESCE(NULLIF(cm.reason, ''), 'unspecified') AS "Key",
                   COUNT(*)::int AS "Count"
            FROM public.chat_messages cm
            JOIN public.chat_sessions cs ON cs.session_id = cm.session_id
            WHERE cm.role = 'assistant'
              AND cm.in_scope = false
              AND cm.created_at >= @From AND cm.created_at < @To
              AND (@ProjectId::int IS NULL OR cs.project_id = @ProjectId)
            GROUP BY 1
            ORDER BY "Count" DESC, "Key";

            /* 7 ScoreBuckets */
            SELECT FLOOR(cm.top_score * 10)::int AS "BucketIndex",
                   COUNT(*)::int AS "Count"
            FROM public.chat_messages cm
            JOIN public.chat_sessions cs ON cs.session_id = cm.session_id
            WHERE cm.role = 'assistant'
              AND cm.top_score IS NOT NULL
              AND cm.created_at >= @From AND cm.created_at < @To
              AND (@ProjectId::int IS NULL OR cs.project_id = @ProjectId)
            GROUP BY 1;

            /* 8 ChatByMode */
            SELECT COALESCE(NULLIF(cm.analysis_mode, ''), 'unspecified') AS "Key",
                   COUNT(*)::int AS "Count",
                   COALESCE(AVG(cm.total_tokens::bigint), 0)::bigint AS "AvgTokens",
                   COALESCE(AVG(NULLIF(cm.latency_ms, 0)), 0)::int AS "AvgLatencyMs"
            FROM public.chat_messages cm
            JOIN public.chat_sessions cs ON cs.session_id = cm.session_id
            WHERE cm.role = 'assistant'
              AND cm.created_at >= @From AND cm.created_at < @To
              AND (@ProjectId::int IS NULL OR cs.project_id = @ProjectId)
            GROUP BY 1
            ORDER BY "Count" DESC, "Key";

            /* 9 ChatBySource */
            WITH combined AS (
                SELECT cs.source AS key, 1 AS s, 0 AS m
                FROM public.chat_sessions cs
                WHERE cs.created_at >= @From AND cs.created_at < @To
                  AND (@ProjectId::int IS NULL OR cs.project_id = @ProjectId)
                UNION ALL
                SELECT cs.source AS key, 0 AS s, 1 AS m
                FROM public.chat_messages cm
                JOIN public.chat_sessions cs ON cs.session_id = cm.session_id
                WHERE cm.role = 'assistant'
                  AND cm.created_at >= @From AND cm.created_at < @To
                  AND (@ProjectId::int IS NULL OR cs.project_id = @ProjectId)
            )
            SELECT key AS "Key",
                   SUM(s)::int AS "Sessions",
                   SUM(m)::int AS "Messages"
            FROM combined
            GROUP BY key
            ORDER BY "Messages" DESC, "Sessions" DESC, "Key";

            /* 10 SessionLengths */
            SELECT cs.message_count AS "MessageCount",
                   COUNT(*)::int AS "Count"
            FROM public.chat_sessions cs
            WHERE cs.created_at >= @From AND cs.created_at < @To
              AND (@ProjectId::int IS NULL OR cs.project_id = @ProjectId)
            GROUP BY cs.message_count;

            /* 11 KnowledgeTotals */
            SELECT COUNT(*)::int AS "Uploads",
                   COALESCE(SUM(b.page_count::bigint), 0)::bigint AS "Pages",
                   COALESCE(SUM(b.ocr_pages::bigint), 0)::bigint AS "OcrPages",
                   COALESCE(SUM(b.skipped_pages::bigint), 0)::bigint AS "SkippedPages",
                   COALESCE(SUM(b.chunk_count::bigint), 0)::bigint AS "Chunks",
                   COALESCE(SUM(b.file_size_bytes), 0)::bigint AS "TotalBytes",
                   COALESCE(AVG(b.file_size_bytes), 0)::bigint AS "AvgBytes"
            FROM public.brd_uploads b
            JOIN public.project_modules pm ON pm.module_id = b.module_id
            WHERE b.uploaded_at >= @From AND b.uploaded_at < @To
              AND (@ProjectId::int IS NULL OR pm.project_id = @ProjectId);

            /* 12 KnowledgeGroups */
            WITH uploads AS (
                SELECT b.status, b.embedding_mode
                FROM public.brd_uploads b
                JOIN public.project_modules pm ON pm.module_id = b.module_id
                WHERE b.uploaded_at >= @From AND b.uploaded_at < @To
                  AND (@ProjectId::int IS NULL OR pm.project_id = @ProjectId)
            )
            SELECT 'status'::text AS "Dimension", status AS "Key", COUNT(*)::int AS "Count"
            FROM uploads GROUP BY status
            UNION ALL
            SELECT 'embedding'::text, COALESCE(NULLIF(embedding_mode, ''), 'unspecified'), COUNT(*)::int
            FROM uploads GROUP BY 2
            ORDER BY "Dimension", "Count" DESC, "Key";

            /* 13 KnowledgePerProject */
            SELECT pr.project_code AS "Key",
                   pr.project_name AS "Label",
                   COALESCE(dc.documents, 0)::int AS "Documents",
                   COALESCE(dc.chunks, 0)::int AS "Chunks",
                   COALESCE(di.images, 0)::int AS "Images"
            FROM public.projects pr
            LEFT JOIN LATERAL (
                SELECT COUNT(DISTINCT d.document_name)::int AS documents,
                       COUNT(*)::int AS chunks
                FROM public.module_doc_chunks d
                JOIN public.project_modules pm ON pm.module_id = d.module_id
                WHERE pm.project_id = pr.project_id
            ) dc ON true
            LEFT JOIN LATERAL (
                SELECT COUNT(*)::int AS images
                FROM public.module_doc_images i
                JOIN public.project_modules pm ON pm.module_id = i.module_id
                WHERE pm.project_id = pr.project_id
            ) di ON true
            WHERE (@ProjectId::int IS NULL OR pr.project_id = @ProjectId)
            ORDER BY "Chunks" DESC, "Documents" DESC, pr.project_code;

            /* 14 RecentErrors */
            SELECT l.created_at AS "CreatedAt",
                   pr.project_code AS "ProjectCode",
                   l.operation AS "Operation",
                   l.model_id AS "ModelId",
                   l.http_status AS "HttpStatus",
                   l.error_code AS "ErrorCode",
                   l.latency_ms AS "LatencyMs"
            FROM public.api_usage_logs l
            LEFT JOIN public.projects pr ON pr.project_id = l.project_id
            WHERE l.succeeded = false
              AND l.created_at >= @From AND l.created_at < @To
              AND (@ProjectId::int IS NULL OR l.project_id = @ProjectId)
            ORDER BY l.created_at DESC, l.usage_id DESC
            LIMIT 50;
            """;

        using var c = await db.OpenAsync();
        using var multi = await c.QueryMultipleAsync(sql, new
        {
            From = AsUtc(fromUtc),
            To = AsUtc(toUtc),
            PrevFrom = AsUtc(prevFromUtc),
            ProjectId = projectId,
            Hourly = hourly,
            TzOffsetMinutes = tzOffsetMinutes
        });

        var periods = (await multi.ReadAsync<AnalyticsPeriodRow>()).ToList();
        var series = (await multi.ReadAsync<AnalyticsSeriesRow>()).ToList();
        var heatmap = (await multi.ReadAsync<AnalyticsHeatRow>()).ToList();
        var breakdowns = (await multi.ReadAsync<AnalyticsBreakdownRow>()).ToList();
        var byStatus = (await multi.ReadAsync<AnalyticsCountRow>()).ToList();
        var reasons = (await multi.ReadAsync<AnalyticsCountRow>()).ToList();
        var scoreBuckets = (await multi.ReadAsync<AnalyticsIndexCountRow>()).ToList();
        var byMode = (await multi.ReadAsync<AnalyticsModeRow>()).ToList();
        var bySource = (await multi.ReadAsync<AnalyticsSourceRow>()).ToList();
        var sessionLengths = (await multi.ReadAsync<AnalyticsSessionLengthRow>()).ToList();
        var knowledgeTotals = await multi.ReadSingleAsync<AnalyticsKnowledgeTotalsRow>();
        var knowledgeGroups = (await multi.ReadAsync<AnalyticsDimensionCountRow>()).ToList();
        var perProject = (await multi.ReadAsync<AnalyticsProjectKnowledgeRow>()).ToList();
        var recentErrors = (await multi.ReadAsync<AnalyticsErrorRow>()).ToList();

        return new AnalyticsRawData(periods, series, heatmap, breakdowns, byStatus, reasons, scoreBuckets, byMode, bySource,
            sessionLengths, knowledgeTotals, knowledgeGroups, perProject, recentErrors);
    }

    private static DateTime AsUtc(DateTime dt) =>
        dt.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : dt.ToUniversalTime();
}
