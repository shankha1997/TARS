using System.Data;
using Dapper;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Tars.Infrastructure.Persistence;

public interface IDbConnectionFactory
{
    NpgsqlConnection Create();
    string ConnectionHost { get; }
}

public sealed class DbConnectionFactory : IDbConnectionFactory, IDisposable
{
    public const int DefaultMaxPoolSize = 5;
    private readonly NpgsqlDataSource _dataSource;

    static DbConnectionFactory()
    {
        DefaultTypeMap.MatchNamesWithUnderscores = true;
    }

    public DbConnectionFactory(IConfiguration cfg)
    {
        var cs = FirstNonEmpty(
            cfg.GetConnectionString("DefaultConnection"),
            Environment.GetEnvironmentVariable("CONNECTION_STRING"))
            ?? throw new InvalidOperationException(
                "ConnectionStrings:DefaultConnection (or CONNECTION_STRING in .env) is not configured.");

        var builder = new NpgsqlDataSourceBuilder(cs);
        // Supabase's Session Pooler allows 15 clients; Npgsql's default pool (100) let the parallel
        // pgvector queries of one chat hit EMAXCONNSESSION, so retrieval fell back to lexical search.
        // A small cap (other clients share the 15 slots) makes extra opens queue instead. An explicit
        // "Maximum Pool Size" in CONNECTION_STRING still wins.
        if (builder.ConnectionStringBuilder.MaxPoolSize == new NpgsqlConnectionStringBuilder().MaxPoolSize)
            builder.ConnectionStringBuilder.MaxPoolSize = DefaultMaxPoolSize;
        _dataSource = builder.Build();

        var csb = new NpgsqlConnectionStringBuilder(cs);
        ConnectionHost = string.IsNullOrWhiteSpace(csb.Host) ? "supabase-postgres" : csb.Host;
    }

    public string ConnectionHost { get; }

    public NpgsqlConnection Create() => _dataSource.CreateConnection();

    public void Dispose() => _dataSource.Dispose();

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
