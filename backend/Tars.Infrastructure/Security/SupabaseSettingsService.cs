using System.Net.Sockets;
using Dapper;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using Tars.Application.DTOs.Settings;
using Tars.Application.Interfaces.Services;
using Tars.Application.Options;
using Tars.Domain.Exceptions;
using Tars.Infrastructure.External.Supabase;
using Tars.Infrastructure.Persistence;

namespace Tars.Infrastructure.Security;

/// <summary>Checks, installs and switches the Supabase project at runtime (spec open-source-voice-agent.md AC-4 to AC-6).</summary>
public sealed class SupabaseSettingsService(
    SupabaseConnectionStore store,
    IDbConnectionFactory db,
    IOptions<SupabaseOptions> options,
    IHttpClientFactory http,
    IAiSettingsService ai,
    IVoiceSettingsService voice,
    INarrationService narration,
    IProjectSearchMetaCache searchMeta,
    ILogger<SupabaseSettingsService> log) : ISupabaseSettingsService
{
    private static readonly string[] Tables =
    [
        "ai_provider_settings", "projects", "project_modules", "module_doc_chunks", "module_doc_images",
        "module_document_files", "brd_uploads", "chat_sessions", "chat_messages", "api_usage_logs"
    ];

    private readonly SemaphoreSlim _lock = new(1, 1);

    public SupabaseSettingsDto GetSettings()
    {
        var o = options.Value;
        var key = o.ResolvedServiceKey;
        var connected = db.IsConfigured && o.HasStorageConfig;
        return new(
            connected,
            db.UsesSavedConnection ? "settings" : connected ? "env" : null,
            o.ResolvedUrl is { Length: > 0 } url ? url : null,
            db.IsConfigured ? db.ConnectionHost : null,
            key.Length > 4 ? key[^4..] : null);
    }

    public async Task<SupabaseCheckResultDto> ValidateAsync(CancellationToken ct = default)
    {
        var o = options.Value;
        if (!db.IsConfigured || !o.HasStorageConfig)
            return new(false, "Supabase is not connected yet. Paste your project URL, secret key and connection string.");
        return await CheckAsync(o.ResolvedUrl, o.ResolvedServiceKey, db.Create, install: false, ct);
    }

    public async Task<SupabaseCheckResultDto> ConnectAsync(SupabaseConnectDto dto, CancellationToken ct = default)
    {
        var url = SupabaseConnectionInput.NormalizeProjectUrl(dto.ProjectUrl);
        var key = dto.SecretKey.Trim();
        if (SupabaseConnectionInput.KeyProblem(key) is { } problem) throw new DomainException(problem);
        var cs = SupabaseConnectionInput.NormalizeConnectionString(dto.ConnectionString);

        await _lock.WaitAsync(ct);
        try
        {
            var probe = new NpgsqlConnectionStringBuilder(cs) { Pooling = false, Timeout = 15 }.ConnectionString;
            var result = await CheckAsync(url, key, () => new NpgsqlConnection(probe), install: true, ct);
            if (!result.Valid) return result;

            var saved = new SupabaseConnection(url, key, cs);
            store.Save(saved);
            Apply(saved);
            log.LogInformation("Supabase connected to {Host} (schema installed: {Installed})", db.ConnectionHost, result.SchemaInstalled);
            return result;
        }
        finally { _lock.Release(); }
    }

    public SupabaseSettingsDto Disconnect()
    {
        store.Clear();
        Apply(null);
        log.LogInformation("Saved Supabase connection removed");
        return GetSettings();
    }

    private void Apply(SupabaseConnection? connection)
    {
        options.Value.UseConnection(connection?.ProjectUrl, connection?.SecretKey);
        db.Use(connection?.ConnectionString);
        // Everything cached below is keyed by ids or rows of the previous database.
        ai.InvalidateCache();
        voice.InvalidateCache();
        narration.ClearCache();
        searchMeta.Clear();
    }

    private async Task<SupabaseCheckResultDto> CheckAsync(string url, string key, Func<NpgsqlConnection> connect, bool install, CancellationToken ct)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{url}/storage/v1/bucket");
            SupabaseStorageService.ApplyAuthHeaders(req, key);
            using var res = await http.CreateClient(SupabaseStorageService.HttpClientName).SendAsync(req, ct);
            if (!res.IsSuccessStatusCode)
                return new(false, $"Supabase rejected the secret key for {url} (HTTP {(int)res.StatusCode}).");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            return new(false, $"Could not reach {url}. Check the project URL, and that the project is not paused.");
        }

        try
        {
            await using var conn = connect();
            await conn.OpenAsync(ct);
            var found = (await conn.QueryAsync<string>(new CommandDefinition(
                "SELECT table_name::text FROM information_schema.tables WHERE table_schema = 'public' AND table_name = ANY(@Tables)",
                new { Tables }, cancellationToken: ct))).ToList();

            if (found.Count == Tables.Length) return new(true, "Supabase connected. Database, storage and TARS tables are ready.");
            if (found.Count > 0)
                return new(false, $"This project already has its own table named {string.Join(", ", found)}, so TARS changed nothing. Use a new Supabase project for TARS.");
            if (!install) return new(false, "Connected, but the TARS tables are missing. Connect again to install them.");

            await using var tx = await conn.BeginTransactionAsync(ct);
            await conn.ExecuteAsync(new CommandDefinition(ReadSchema(), transaction: tx, commandTimeout: 60, cancellationToken: ct));
            await tx.CommitAsync(ct);
            return new(true, "Supabase connected. The TARS tables and storage buckets were created.", SchemaInstalled: true);
        }
        catch (PostgresException ex) when (ex.SqlState is "28P01" or "28000")
        {
            return new(false, "Postgres rejected the user name or password in the connection string.");
        }
        catch (PostgresException ex)
        {
            return new(false, $"Postgres error {ex.SqlState}: {ex.MessageText}");
        }
        catch (Exception ex) when (ex is NpgsqlException or SocketException or TimeoutException && !ct.IsCancellationRequested)
        {
            log.LogWarning("Supabase database check failed: {Msg}", ex.Message);
            return new(false, "Could not reach the database. Use the Session pooler string (port 5432); the direct connection needs IPv6.");
        }
    }

    private static string ReadSchema()
    {
        using var stream = typeof(SupabaseSettingsService).Assembly.GetManifestResourceStream("001_schema.sql")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
