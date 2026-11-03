using BplDocs.Infrastructure.Persistence;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;

namespace BplDocs.Integration.Tests.Persistence;

public class ReferenceGeneratorTests(PostgresDatabase db) : IClassFixture<PostgresDatabase>
{
    [Fact]
    public async Task Parallel_calls_produce_unique_references()
    {
        var ct = TestContext.Current.CancellationToken;
        var refs = await Task.WhenAll(Enumerable.Range(0, 40).Select(async _ =>
        {
            await using var ctx = BplDocsDbContext.Create(db.ConnectionString);
            return await ReferenceGenerator.NextAsync(ctx, 2026, ct);
        }));
        refs.Distinct().Count().ShouldBe(40);
        refs.ShouldAllBe(r => r.StartsWith("DOC-2026-"));
    }

    [Fact]
    public async Task Each_year_has_its_own_sequence()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = BplDocsDbContext.Create(db.ConnectionString);
        (await ReferenceGenerator.NextAsync(ctx, 2031, ct)).ShouldBe("DOC-2031-000001");
    }
}
