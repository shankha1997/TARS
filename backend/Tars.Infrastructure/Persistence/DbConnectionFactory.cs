using System.Data;
using Dapper;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Npgsql;
using Tars.Application.Options;
using Tars.Domain.Exceptions;
using Tars.Infrastructure.External.Supabase;
using Tars.Infrastructure.Security;

namespace Tars.Infrastructure.Persistence;

public interface IDbConnectionFactory
{
    NpgsqlConnection Create();
    string ConnectionHost { get; }
    bool IsConfigured { get; }
    bool UsesSavedConnection { get; }

    /// <summary>Switches to a connection saved in Setup, or back to .env when null.</summary>
    void Use(string? savedConnectionString);
}

public sealed class DbConnectionFactory : IDbConnectionFactory, IDisposable
{
    public const int DefaultMaxPoolSize = 5;
    private const string NotConnected = "Supabase is not connected. Open Setup and paste your Supabase keys.";

    private readonly string? _envConnectionString;
    private volatile Target _target = new(null, "not connected", false, NotConnected);

    private sealed record Target(NpgsqlDataSource? Source, string Host, bool Saved, string? Problem);

    static DbConnectionFactory()
    {
        DefaultTypeMap.MatchNamesWithUnderscores = true;
    }

    public DbConnectionFactory(IConfiguration cfg, SupabaseConnectionStore? store = null, IOptions<SupabaseOptions>? supabase = null)
    {
        _envConnectionString = FirstNonEmpty(
            cfg.GetConnectionString("DefaultConnection"),
            Environment.GetEnvironmentVariable("CONNECTION_STRING"));

        var saved = store?.Load();
        supabase?.Value.UseConnection(saved?.ProjectUrl, saved?.SecretKey);
        Use(saved?.ConnectionString);
    }

    public string ConnectionHost => _target.Host;
    public bool IsConfigured => _target.Source is not null;
    public bool UsesSavedConnection => _target.Saved;

    public NpgsqlConnection Create()
    {
        var target = _target;
        return target.Source?.CreateConnection() ?? throw new DomainException(target.Problem!, 503);
    }

    public void Use(string? savedConnectionString)
    {
        var previous = _target;
        _target = Build(savedConnectionString ?? _envConnectionString, savedConnectionString is not null);
        previous.Source?.Dispose();
    }

    public void Dispose() => _target.Source?.Dispose();

    private static Target Build(string? connectionString, bool saved)
    {
        if (string.IsNullOrWhiteSpace(connectionString)) return new(null, "not connected", false, NotConnected);
        try
        {
            var builder = new NpgsqlDataSourceBuilder(SupabaseConnectionInput.NormalizeConnectionString(connectionString));
            // Supabase's Session Pooler allows 15 clients; Npgsql's default pool (100) let the parallel
            // pgvector queries of one chat hit EMAXCONNSESSION, so retrieval fell back to lexical search.
            // A small cap (other clients share the 15 slots) makes extra opens queue instead. An explicit
            // "Maximum Pool Size" in the connection string still wins.
            if (builder.ConnectionStringBuilder.MaxPoolSize == new NpgsqlConnectionStringBuilder().MaxPoolSize)
                builder.ConnectionStringBuilder.MaxPoolSize = DefaultMaxPoolSize;
            return new(builder.Build(), builder.ConnectionStringBuilder.Host!, saved, null);
        }
        catch (DomainException ex)
        {
            // A typo in .env must not stop the API: Setup is where it gets fixed.
            return new(null, "not connected", false, ex.Message);
        }
    }

    private static string? FirstNonEmpty(params string?[] values)
    {
        foreach (var v in values)
            if (!string.IsNullOrWhiteSpace(v)) return v;
        return null;
    }
}

public static class DbExtensions
{
    public static async Task<NpgsqlConnection> OpenAsync(this IDbConnectionFactory factory, CancellationToken ct = default)
    {
        var conn = factory.Create();
        if (conn.State != ConnectionState.Open)
            await conn.OpenAsync(ct);
        return conn;
    }
}
