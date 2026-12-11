using System.Data;
using Microsoft.Data.SqlClient;

namespace Tars.Api.Data;

public interface IDbConnectionFactory
{
    SqlConnection Create();
}

public sealed class DbConnectionFactory(IConfiguration cfg) : IDbConnectionFactory
{
    private readonly string _cs = cfg.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is not configured.");

    public SqlConnection Create() => new(_cs);
}

public static class DbExtensions
{
    public static async Task<SqlConnection> OpenAsync(this IDbConnectionFactory f)
    {
        var c = f.Create();
        if (c.State != ConnectionState.Open) await c.OpenAsync();
        return c;
    }
}
