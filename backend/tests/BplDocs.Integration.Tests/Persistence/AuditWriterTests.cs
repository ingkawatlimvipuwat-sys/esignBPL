using BplDocs.Infrastructure.Audit;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace BplDocs.Integration.Tests.Persistence;

public class AuditWriterTests(PostgresDatabase db) : IClassFixture<PostgresDatabase>
{
    [Fact]
    public async Task Audit_and_outbox_roll_back_with_the_business_change()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = BplDocsDbContext.Create(db.ConnectionString);
        var rolledBackDoc = Guid.NewGuid();
        await using (var tx = await ctx.Database.BeginTransactionAsync(ct))
        {
            AuditWriter.Record(ctx, actorUserId: Guid.NewGuid(), "access.excluded", documentId: rolledBackDoc, correlationId: "c-rollback",
                summary: new { principal = "user" }, outboxType: "AccessChanged");
            await ctx.SaveChangesAsync(ct);
            await tx.RollbackAsync(ct);
        }
        ctx.ChangeTracker.Clear();
        (await ctx.AuditEvents.CountAsync(e => e.CorrelationId == "c-rollback", ct)).ShouldBe(0);
        // scoped to this test's document: the class fixture is shared with the committing test below
        (await ctx.OutboxMessages.Select(m => m.PayloadJson).ToListAsync(ct)).Count(j => j.Contains(rolledBackDoc.ToString())).ShouldBe(0);
    }

    [Fact]
    public async Task Outbox_payload_contains_ids_only()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = BplDocsDbContext.Create(db.ConnectionString);
        var doc = Guid.NewGuid();
        AuditWriter.Record(ctx, Guid.NewGuid(), "document.registered", doc, "c2", new { title = "secret title" }, "DocumentRegistered");
        await ctx.SaveChangesAsync(ct);
        var msg = (await ctx.OutboxMessages.ToListAsync(ct)).Single(m => m.PayloadJson.Contains(doc.ToString()));
        msg.PayloadJson.ShouldNotContain("secret title");
        msg.PayloadJson.ShouldContain(doc.ToString());
        System.Text.Json.JsonDocument.Parse(msg.PayloadJson).RootElement.GetProperty("eventId").GetGuid().ShouldBe(msg.Id);
    }
}
