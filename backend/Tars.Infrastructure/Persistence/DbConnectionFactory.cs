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
