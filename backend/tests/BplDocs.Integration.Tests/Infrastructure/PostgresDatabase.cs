using Npgsql;

namespace BplDocs.Integration.Tests.Infrastructure;

public sealed class PostgresDatabase : IAsyncLifetime
{
    private static readonly string AdminConnection =
        Environment.GetEnvironmentVariable("BPLDOCS_TEST_PG")
        ?? "Host=localhost;Database=postgres;Username=bpldocs;Password=bpldocs-dev-only";

    private readonly string _name = "bpldocs_test_" + Guid.NewGuid().ToString("N")[..12];
    public string ConnectionString { get; private set; } = "";

    public async ValueTask InitializeAsync()
    {
        await using var conn = new NpgsqlConnection(AdminConnection);
        await conn.OpenAsync();
        await using (var cmd = new NpgsqlCommand($"CREATE DATABASE \"{_name}\"", conn))
            await cmd.ExecuteNonQueryAsync();
        ConnectionString = new NpgsqlConnectionStringBuilder(AdminConnection) { Database = _name }.ConnectionString;
        await OnCreatedAsync();
    }

    // Replaced in Task 6 to run EF migrations.
    private Task OnCreatedAsync() => Task.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        NpgsqlConnection.ClearAllPools();
        await using var conn = new NpgsqlConnection(AdminConnection);
        await conn.OpenAsync();
        await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{_name}\" WITH (FORCE)", conn);
        await cmd.ExecuteNonQueryAsync();
    }
}
