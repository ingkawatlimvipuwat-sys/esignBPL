using BplDocs.Domain.Audit;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Shouldly;

namespace BplDocs.Integration.Tests.Persistence;

public class AuditAppendOnlyTests(PostgresDatabase db) : IClassFixture<PostgresDatabase>
{
    [Fact]
    public async Task Audit_rows_cannot_be_updated_or_deleted()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = BplDocsDbContext.Create(db.ConnectionString);
        ctx.AuditEvents.Add(new AuditEvent { EventType = "test.event", CorrelationId = "c1" });
        await ctx.SaveChangesAsync(ct);

        var upd = await Should.ThrowAsync<PostgresException>(() =>
            ctx.Database.ExecuteSqlRawAsync("UPDATE audit_events SET event_type='x'", ct));
        upd.MessageText.ShouldContain("append-only");
        await Should.ThrowAsync<PostgresException>(() => ctx.Database.ExecuteSqlRawAsync("DELETE FROM audit_events", ct));
        await Should.ThrowAsync<PostgresException>(() => ctx.Database.ExecuteSqlRawAsync("TRUNCATE audit_events", ct));
    }
}
