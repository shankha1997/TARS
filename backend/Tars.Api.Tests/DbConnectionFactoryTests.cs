using Microsoft.Extensions.Configuration;
using Npgsql;
using Tars.Infrastructure.Persistence;
using Xunit;

namespace Tars.Api.Tests;

public sealed class DbConnectionFactoryTests
{
    private static int PoolSizeFor(string cs)
    {
        var cfg = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:DefaultConnection"] = cs })
            .Build();
        using var factory = new DbConnectionFactory(cfg);
        using var conn = factory.Create();
        return new NpgsqlConnectionStringBuilder(conn.ConnectionString).MaxPoolSize;
    }

    [Fact]
    public void Pool_is_capped_below_supabase_session_pooler_limit_by_default() =>
        Assert.Equal(DbConnectionFactory.DefaultMaxPoolSize, PoolSizeFor("Host=localhost;Database=postgres;Username=u"));

    [Fact]
    public void Explicit_pool_size_in_connection_string_wins() =>
        Assert.Equal(4, PoolSizeFor("Host=localhost;Database=postgres;Username=u;Maximum Pool Size=4"));
}
