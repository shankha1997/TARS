using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;

namespace Tars.Infrastructure.Persistence;

public interface IDbConnectionFactory
{
    SqlConnection Create();
}

public sealed class DbConnectionFactory(IConfiguration cfg) : IDbConnectionFactory
{
    private readonly string _cs = FirstNonEmpty(
        cfg.GetConnectionString("DefaultConnection"),
        Environment.GetEnvironmentVariable("CONNECTION_STRING"))
        ?? throw new InvalidOperationException(
            "ConnectionStrings:DefaultConnection (or CONNECTION_STRING in .env) is not configured.");

    public SqlConnection Create() => new(_cs);

    private static string? FirstNonEmpty(params string?[] values)
    {
        foreach (var v in values)
            if (!string.IsNullOrWhiteSpace(v)) return v;
        return null;
    }
}

public static class DbExtensions
{
    public static async Task<SqlConnection> OpenAsync(this IDbConnectionFactory factory)
    {
        var conn = factory.Create();
        if (conn.State != ConnectionState.Open) await conn.OpenAsync();
        return conn;
    }
}
