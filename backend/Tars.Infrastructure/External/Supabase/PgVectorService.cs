using System.Globalization;
using System.Net.Sockets;
using System.Text;
using Dapper;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Tars.Application.Common;
using Tars.Application.DTOs.Vector;
using Tars.Application.Interfaces.Services;
using Tars.Application.Options;
using Tars.Infrastructure.Persistence;

namespace Tars.Infrastructure.External.Supabase;

public sealed class PgVectorService(
    IDbConnectionFactory db,
    IOptions<SupabaseOptions> options,
    ILogger<PgVectorService> log) : IVectorStoreService
{
    public const string GeminiVectorName = "gemini";
    public const string MockVectorName = "mock";
    private const int GeminiDimensions = 768;
    private const int MockDimensions = 256;
    private const int UpsertBatchSize = 100;

    private readonly SupabaseOptions _o = options.Value;

    public bool IsEnabled => _o.VectorEnabled;
    public bool IsConfigured => _o.VectorEnabled;
    public string EndpointHost => db.ConnectionHost;

    public Task<bool> IsConfiguredAsync(CancellationToken ct = default) =>
        Task.FromResult(_o.VectorEnabled);

    public async Task<VectorVerifyResultDto> VerifyConnectivityAsync(CancellationToken ct = default)
    {
        if (!_o.VectorEnabled)
        {
            return new VectorVerifyResultDto(
                Connected: false,
                CollectionCount: 0,
                Collections: [],
                CollectionExists: false,
                Endpoint: EndpointHost,
                CollectionName: "public.module_doc_chunks",
                ErrorCategory: "Disabled",
                BlockedStep: "Configuration",
                Message: "Supabase pgvector search is disabled (in-memory lexical RAG fallback active).");
        }

        try
        {
            using var conn = await db.OpenAsync(ct);
            var extVersion = await conn.ExecuteScalarAsync<string?>(
                new CommandDefinition("SELECT extversion FROM pg_extension WHERE extname = 'vector';", cancellationToken: ct));

            var tableExists = await conn.ExecuteScalarAsync<bool>(
                new CommandDefinition("SELECT to_regclass('public.module_doc_chunks') IS NOT NULL;", cancellationToken: ct));

            var vectorCount = tableExists
                ? await conn.ExecuteScalarAsync<long>(
                    new CommandDefinition("SELECT COUNT(*) FROM public.module_doc_chunks WHERE gemini_vec IS NOT NULL OR mock_vec IS NOT NULL;", cancellationToken: ct))
                : 0L;

            if (string.IsNullOrWhiteSpace(extVersion))
            {
                return new VectorVerifyResultDto(
                    Connected: true,
                    CollectionCount: tableExists ? 1 : 0,
                    Collections: tableExists ? ["public.module_doc_chunks"] : [],
                    CollectionExists: false,
                    Endpoint: EndpointHost,
                    CollectionName: "public.module_doc_chunks",
                    ErrorCategory: "ExtensionMissing",
                    BlockedStep: "pgvector check",
                    Message: "Connected to Supabase PostgreSQL, but the pgvector extension is not enabled yet.");
            }

            return new VectorVerifyResultDto(
                Connected: true,
                CollectionCount: tableExists ? 1 : 0,
                Collections: tableExists ? ["public.module_doc_chunks"] : [],
                CollectionExists: tableExists,
                Endpoint: EndpointHost,
                CollectionName: "public.module_doc_chunks",
                Message: $"Supabase PostgreSQL connected (pgvector {extVersion}, {vectorCount} indexed vector chunk(s)).");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            var (_, cat, step, msg) = DescribeFailure(ex);
            log.LogWarning("Supabase pgvector check failed ({Category} at {Step}): {Msg}", cat, step, msg);
            return new VectorVerifyResultDto(
                Connected: false,
                CollectionCount: 0,
                Collections: [],
                CollectionExists: false,
                Endpoint: EndpointHost,
                CollectionName: "public.module_doc_chunks",
                ErrorCategory: cat,
                BlockedStep: step,
                Message: msg);
        }
    }

    public async Task<(bool Connected, bool ExtensionEnabled, long RowCount, string? ErrorCategory, string? Message)> GetReadOnlyStatusAsync(CancellationToken ct = default)
    {
        var v = await VerifyConnectivityAsync(ct);
        if (!v.Connected || !v.CollectionExists)
            return (v.Connected, v.CollectionExists, 0, v.ErrorCategory, v.Message);

        try
        {
            var count = await CountAsync(ct);
            return (true, true, count, null, v.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            var (_, cat, _, msg) = DescribeFailure(ex);
            return (false, false, 0, cat, msg);
        }
    }

    public async Task UpsertChunkVectorsAsync(IReadOnlyList<VectorChunkPoint> points, CancellationToken ct = default)
    {
        if (points.Count == 0 || !_o.VectorEnabled) return;

        using var conn = await db.OpenAsync(ct);
        for (var i = 0; i < points.Count; i += UpsertBatchSize)
        {
            var batch = points.Skip(i).Take(UpsertBatchSize).ToList();
            var ids = batch.Select(p => p.ChunkId).ToArray();
            var mockVecs = batch.Select(p => FormatVector(p.MockVector)).ToArray();
            var geminiVecs = batch.Select(p => p.GeminiVector is { Length: GeminiDimensions } ? FormatVector(p.GeminiVector) : null).ToArray();
            var hasGeminis = batch.Select(p => p.HasGemini).ToArray();

            const string sql = """
                UPDATE public.module_doc_chunks AS d
                SET mock_vec   = v.mock_txt::extensions.vector(256),
                    gemini_vec = CASE WHEN v.gemini_txt IS NULL THEN NULL ELSE v.gemini_txt::extensions.vector(768) END,
                    has_gemini = v.has_gemini
                FROM UNNEST(@Ids, @MockVecs, @GeminiVecs, @HasGeminis) AS v(chunk_id, mock_txt, gemini_txt, has_gemini)
                WHERE d.chunk_id = v.chunk_id;
                """;

            await conn.ExecuteAsync(new CommandDefinition(
                sql,
                new { Ids = ids, MockVecs = mockVecs, GeminiVecs = geminiVecs, HasGeminis = hasGeminis },
                cancellationToken: ct));
        }
    }

    public Task<List<VectorScoredPoint>> QueryAsync(
        float[] vector, string vectorName, int? projectId, int? moduleId, int limit, CancellationToken ct = default) =>
        QueryAsync(vector, vectorName, projectId, moduleId, limit, hasGemini: null, documentNames: null, ct);

    public Task<List<VectorScoredPoint>> QueryAsync(
        float[] vector, string vectorName, int? projectId, int? moduleId, int limit, bool? hasGemini, CancellationToken ct = default) =>
        QueryAsync(vector, vectorName, projectId, moduleId, limit, hasGemini, documentNames: null, ct);

    public Task<List<VectorScoredPoint>> QueryAsync(
        float[] vector, string vectorName, int? projectId, int? moduleId, int limit, bool? hasGemini, string? documentName, CancellationToken ct = default) =>
        QueryAsync(vector, vectorName, projectId, moduleId, limit, hasGemini,
            string.IsNullOrWhiteSpace(documentName) ? null : new[] { documentName.Trim() }, ct);

    public async Task<List<VectorScoredPoint>> QueryAsync(
        float[] vector,
        string vectorName,
        int? projectId,
        int? moduleId,
        int limit,
        bool? hasGemini,
        IReadOnlyList<string>? documentNames,
        CancellationToken ct = default)
    {
        if (!_o.VectorEnabled || vector.Length == 0) return [];

        var useGemini = string.Equals(vectorName, GeminiVectorName, StringComparison.OrdinalIgnoreCase);
        var col = useGemini ? "gemini_vec" : "mock_vec";
        var expectedDims = useGemini ? GeminiDimensions : MockDimensions;
        if (vector.Length != expectedDims) return [];

        var where = new List<string> { $"d.{col} IS NOT NULL" };
        var p = new DynamicParameters();
        p.Add("QueryVec", FormatVector(vector));
        p.Add("Limit", Math.Max(1, limit));

        if (projectId is int pid)
        {
            where.Add("m.project_id = @ProjectId");
            p.Add("ProjectId", pid);
        }
        if (moduleId is int mid)
        {
            where.Add("d.module_id = @ModuleId");
            p.Add("ModuleId", mid);
        }
        if (hasGemini is bool hg)
        {
            where.Add("d.has_gemini = @HasGemini");
            p.Add("HasGemini", hg);
        }
        var docs = documentNames?.Where(d => !string.IsNullOrWhiteSpace(d)).Select(d => d.Trim()).Distinct(StringComparer.Ordinal).ToArray();
        if (docs is { Length: > 0 })
        {
            where.Add("d.document_name = ANY(@DocumentNames)");
            p.Add("DocumentNames", docs);
        }

        var sql = $"""
            SELECT d.chunk_id AS "ChunkId",
                   GREATEST(-1.0, LEAST(1.0, 1.0 - (d.{col} OPERATOR(extensions.<=>) @QueryVec::extensions.vector({expectedDims})))) AS "Score",
                   m.project_id AS "ProjectId",
                   d.module_id AS "ModuleId",
                   m.module_name AS "ModuleName",
                   COALESCE(d.document_name, '') AS "DocumentName",
                   d.section_title AS "SectionTitle",
                   split_part(COALESCE(d.section_title, ''), ' › ', 1) AS "SectionFamily",
                   d.chunk_index AS "ChunkIndex",
                   d.start_page AS "StartPage",
                   d.end_page AS "EndPage",
                   d.has_gemini AS "HasGemini",
                   d.image_ids_json AS "ImageIdsJson"
            FROM public.module_doc_chunks d
            JOIN public.project_modules m ON m.module_id = d.module_id
            WHERE {string.Join(" AND ", where)}
            ORDER BY d.{col} OPERATOR(extensions.<=>) @QueryVec::extensions.vector({expectedDims}) ASC
            LIMIT @Limit;
            """;

        using var conn = await db.OpenAsync(ct);
        var rows = await conn.QueryAsync<VectorQueryRow>(new CommandDefinition(sql, p, cancellationToken: ct));

        return rows.Select(r => new VectorScoredPoint(
            ChunkId: r.ChunkId,
            Score: r.Score,
            ProjectId: r.ProjectId,
            ModuleId: r.ModuleId,
            ModuleName: r.ModuleName,
            DocumentName: r.DocumentName,
            SectionTitle: r.SectionTitle,
            SectionFamily: r.SectionFamily,
            ChunkIndex: r.ChunkIndex,
            StartPage: r.StartPage,
            EndPage: r.EndPage,
            HasGemini: r.HasGemini,
            ImageIds: DocumentHelper.ParseImageIds(r.ImageIdsJson))).ToList();
    }

    public async Task<long> CountAsync(CancellationToken ct = default)
    {
        using var conn = await db.OpenAsync(ct);
        return await conn.ExecuteScalarAsync<long>(
            new CommandDefinition(
                "SELECT COUNT(*) FROM public.module_doc_chunks WHERE gemini_vec IS NOT NULL OR mock_vec IS NOT NULL;",
                cancellationToken: ct));
    }

    public async Task<Dictionary<int, float[]>> GetDocumentGeminiVectorsAsync(int moduleId, string documentName, CancellationToken ct = default)
    {
        if (!_o.VectorEnabled) return [];
        const string sql = """
            SELECT chunk_id AS "ChunkId", gemini_vec::text AS "VecText"
            FROM public.module_doc_chunks
            WHERE module_id = @ModuleId
              AND document_name = @DocumentName
              AND gemini_vec IS NOT NULL;
            """;

        using var conn = await db.OpenAsync(ct);
        var rows = await conn.QueryAsync<(int ChunkId, string VecText)>(
            new CommandDefinition(sql, new { ModuleId = moduleId, DocumentName = documentName }, cancellationToken: ct));

        var result = new Dictionary<int, float[]>();
        foreach (var (chunkId, vecText) in rows)
        {
            var vec = ParseVector(vecText);
            if (vec.Length > 0) result[chunkId] = vec;
        }
        return result;
    }

    public (int HttpStatus, string ErrorCategory, string BlockedStep, string Message) DescribeFailure(Exception ex)
    {
        if (ex is PostgresException pg)
        {
            if (pg.SqlState == "28P01" || pg.SqlState == "28000")
                return (401, "InvalidCredentials", "PostgreSQL authentication", "Supabase PostgreSQL authentication failed. Check CONNECTION_STRING username/password in .env.");
            if (pg.SqlState == "42501")
                return (403, "InsufficientPermission", "PostgreSQL permissions", "PostgreSQL permission denied for the configured role.");
            if (pg.SqlState == "42P01" || pg.SqlState == "42704")
                return (500, "SchemaMissing", "Schema verification", $"Supabase schema or pgvector extension is missing ({pg.MessageText}). Run database/supabase/001_schema.sql.");
            return (502, "PostgresError", "Supabase PostgreSQL", $"Supabase PostgreSQL error ({pg.SqlState}): {pg.MessageText}");
        }
        if (ex is NpgsqlException npg)
        {
            if (npg.InnerException is SocketException)
                return (503, "Unreachable", "Network / DNS connection", $"Cannot reach Supabase PostgreSQL host '{EndpointHost}'. Verify network access and Session Pooler port 5432.");
            return (503, "ConnectionError", "Supabase PostgreSQL", npg.Message);
        }
        return (503, "Error", "Vector store", ex.Message);
    }

    public static string FormatVector(float[] vector)
    {
        var sb = new StringBuilder(vector.Length * 10);
        sb.Append('[');
        for (var i = 0; i < vector.Length; i++)
        {
            if (i > 0) sb.Append(',');
            var v = float.IsFinite(vector[i]) ? vector[i] : 0f;
            sb.Append(v.ToString("R", CultureInfo.InvariantCulture));
        }
        sb.Append(']');
        return sb.ToString();
    }

    public static float[] ParseVector(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var span = text.AsSpan().Trim();
        if (span.Length < 2 || span[0] != '[' || span[^1] != ']') return [];
        var inner = span[1..^1].ToString();
        if (string.IsNullOrWhiteSpace(inner)) return [];
        var parts = inner.Split(',');
        var vec = new float[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out vec[i]))
                return [];
        }
        return vec;
    }

    private sealed class VectorQueryRow
    {
        public int ChunkId { get; set; }
        public double Score { get; set; }
        public int ProjectId { get; set; }
        public int ModuleId { get; set; }
        public string ModuleName { get; set; } = "";
        public string DocumentName { get; set; } = "";
        public string? SectionTitle { get; set; }
        public string SectionFamily { get; set; } = "";
        public int ChunkIndex { get; set; }
        public int? StartPage { get; set; }
        public int? EndPage { get; set; }
        public bool HasGemini { get; set; }
        public string? ImageIdsJson { get; set; }
    }
}
