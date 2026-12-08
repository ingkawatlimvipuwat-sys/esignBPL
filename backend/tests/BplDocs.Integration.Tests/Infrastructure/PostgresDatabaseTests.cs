using Npgsql;
using Shouldly;

namespace BplDocs.Integration.Tests.Infrastructure;

public class PostgresDatabaseTests(PostgresDatabase db) : IClassFixture<PostgresDatabase>
{
    [Fact]
    public async Task Creates_a_reachable_database_with_pg_trgm()
    {
        await using var conn = new NpgsqlConnection(db.ConnectionString);
        await conn.OpenAsync(TestContext.Current.CancellationToken);
        await using var cmd = new NpgsqlCommand("SELECT count(*) FROM pg_extension WHERE extname='pg_trgm'", conn);
        ((long)(await cmd.ExecuteScalarAsync(TestContext.Current.CancellationToken))!).ShouldBe(1);
    }
}
