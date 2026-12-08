using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Shouldly;

namespace BplDocs.Integration.Tests.Persistence;

/// Stage 3 tables: the database itself refuses a second open route, a second active place for one person, a second
/// signature for one place, a forked evidence chain, a malformed signature spot, and any change to a signature record.
public class ElectronicSchemaTests(PostgresDatabase db) : IClassFixture<PostgresDatabase>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(BplDocsDbContext Ctx, Seed Seed, Document Doc, Guid User, Guid Other)> DocAsync()
    {
        var ctx = BplDocsDbContext.Create(db.ConnectionString);
        var s = new Seed(ctx); await s.BaseAsync(Ct);
        var u = await s.UserAsync("e1", s.EmployeeRole, s.Finance, ct: Ct);
        var o = await s.UserAsync("e2", s.EmployeeRole, s.Finance, ct: Ct);
        return (ctx, s, await s.DocumentAsync("electronic", u.Id, s.Finance, Ct), u.Id, o.Id);
    }

    private static SignatureEvidence Evidence(SignatoryAssignment a, Guid versionId, string key, string? previous)
    {
        var e = new SignatureEvidence { Id = Guid.NewGuid(), AssignmentId = a.Id, DocumentId = a.DocumentId, VersionId = versionId, RevisionId = a.RevisionId,
            SignerId = a.UserId, SignedAt = DateTimeOffset.UtcNow, AuthTime = DateTimeOffset.UtcNow, AuthMethod = "dev", BasePdfSha256 = new string('a', 64),
            ManifestSha256 = new string('b', 64), IntentText = "I intend to sign", IntentLanguage = "en", StrokesJson = "{}", StrokesSha256 = new string('c', 64),
            IdempotencyKey = key, PreviousEvidenceSha256 = previous, EvidenceSha256 = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N") };
        return e;
    }

    private static async Task<string> RejectedAsync(BplDocsDbContext ctx)
    {
        try
        {
            var ex = await Should.ThrowAsync<DbUpdateException>(() => ctx.SaveChangesAsync(Ct));
            return (ex.InnerException as PostgresException)?.SqlState ?? "";
        }
        finally { ctx.ChangeTracker.Clear(); }
    }

    [Fact]
    public async Task Signature_records_cannot_be_changed_or_deleted()
    {
        var (ctx, s, doc, user, _) = await DocAsync();
        await using var _ = ctx;
        var (rev, _, assignments) = await s.RouteAsync(doc, Ct, (user, AssignmentStatus.Signed));
        ctx.SignatureEvidence.Add(Evidence(assignments[0], rev.VersionId, "k1", null));
        await ctx.SaveChangesAsync(Ct);
        (await Should.ThrowAsync<PostgresException>(() => ctx.Database.ExecuteSqlRawAsync("UPDATE signature_evidence SET intent_text = 'edited'", Ct))).MessageText.ShouldContain("append-only");
        await Should.ThrowAsync<PostgresException>(() => ctx.Database.ExecuteSqlRawAsync("DELETE FROM signature_evidence", Ct));
        await Should.ThrowAsync<PostgresException>(() => ctx.Database.ExecuteSqlRawAsync("TRUNCATE signature_evidence", Ct));
    }

    [Fact]
    public async Task One_signature_per_place_and_no_fork_in_the_chain()
    {
        var (ctx, s, doc, user, other) = await DocAsync();
        await using var _ = ctx;
        var (rev, _, a) = await s.RouteAsync(doc, Ct, (user, AssignmentStatus.Signed), (other, AssignmentStatus.Signed));
        var first = Evidence(a[0], rev.VersionId, "k1", null);
        ctx.SignatureEvidence.Add(first);
        await ctx.SaveChangesAsync(Ct);

        ctx.SignatureEvidence.Add(Evidence(a[0], rev.VersionId, "k2", first.EvidenceSha256));           // same place again
        (await RejectedAsync(ctx)).ShouldBe("23505");
        ctx.SignatureEvidence.Add(Evidence(a[1], rev.VersionId, "k3", null));                            // a second "first" record
        (await RejectedAsync(ctx)).ShouldBe("23505");
        ctx.SignatureEvidence.Add(Evidence(a[1], rev.VersionId, "k4", first.EvidenceSha256));
        await ctx.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task Same_idempotency_key_cannot_record_two_signatures_for_one_signer()
    {
        var (ctx, s, doc, user, _) = await DocAsync();
        await using var _ = ctx;
        var (rev, _, a) = await s.RouteAsync(doc, Ct, (user, AssignmentStatus.Signed));
        var doc2 = await s.DocumentAsync("electronic 2", user, s.Finance, Ct);
        var (rev2, _, a2) = await s.RouteAsync(doc2, Ct, (user, AssignmentStatus.Signed));
        ctx.SignatureEvidence.Add(Evidence(a[0], rev.VersionId, "same", null));
        await ctx.SaveChangesAsync(Ct);
        ctx.SignatureEvidence.Add(Evidence(a2[0], rev2.VersionId, "same", null));
        (await RejectedAsync(ctx)).ShouldBe("23505");
    }

    [Fact]
    public async Task Only_one_open_route_per_document()
    {
        var (ctx, s, doc, user, _) = await DocAsync();
        await using var _ = ctx;
        var (rev, _, _) = await s.RouteAsync(doc, Ct, (user, AssignmentStatus.Assigned));
        ctx.WorkflowRevisions.Add(new WorkflowRevision { Id = Guid.NewGuid(), DocumentId = doc.Id, VersionId = rev.VersionId, Number = 2, CreatedBy = user });
        (await RejectedAsync(ctx)).ShouldBe("23505");
        rev.ClosedAt = DateTimeOffset.UtcNow; rev.ClosedReason = "completed";
        ctx.Attach(rev).State = EntityState.Modified;
        await ctx.SaveChangesAsync(Ct);
        ctx.WorkflowRevisions.Add(new WorkflowRevision { Id = Guid.NewGuid(), DocumentId = doc.Id, VersionId = rev.VersionId, Number = 2, CreatedBy = user });
        await ctx.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task One_active_place_per_person_per_route_but_a_replaced_person_may_return()
    {
        var (ctx, s, doc, user, _) = await DocAsync();
        await using var _ = ctx;
        var (rev, stage, _) = await s.RouteAsync(doc, Ct, (user, AssignmentStatus.Replaced));
        SignatoryAssignment New(AssignmentStatus status) => new() { Id = Guid.NewGuid(), DocumentId = doc.Id, RevisionId = rev.Id, StageId = stage.Id, UserId = user, Status = status, CreatedBy = user };
        ctx.SignatoryAssignments.Add(New(AssignmentStatus.Assigned));
        await ctx.SaveChangesAsync(Ct);
        foreach (var status in new[] { AssignmentStatus.Assigned, AssignmentStatus.Signed, AssignmentStatus.Paused, AssignmentStatus.Returned })
        {
            ctx.SignatoryAssignments.Add(New(status));
            (await RejectedAsync(ctx)).ShouldBe("23505", status.ToString());
        }
        ctx.SignatoryAssignments.Add(New(AssignmentStatus.Removed));
        await ctx.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task Signature_spot_is_complete_inside_the_page_and_confirmed_only_when_placed()
    {
        var (ctx, s, doc, user, other) = await DocAsync();
        await using var _ = ctx;
        var (_, _, a) = await s.RouteAsync(doc, Ct, (user, AssignmentStatus.Assigned), (other, AssignmentStatus.Assigned));
        async Task<string> Try(Action<SignatoryAssignment> change)
        {
            var row = await ctx.SignatoryAssignments.SingleAsync(x => x.Id == a[0].Id, Ct);
            change(row);
            return await RejectedAsync(ctx);
        }
        (await Try(r => r.FieldPage = 1)).ShouldBe("23514");                                                             // incomplete
        (await Try(r => r.FieldConfirmed = true)).ShouldBe("23514");                                                     // confirmed without a spot
        (await Try(r => { r.FieldPage = 1; r.FieldX = 0.8; r.FieldY = 0.1; r.FieldW = 0.3; r.FieldH = 0.1; })).ShouldBe("23514");   // sticks out
        (await Try(r => { r.FieldPage = 0; r.FieldX = 0.1; r.FieldY = 0.1; r.FieldW = 0.3; r.FieldH = 0.1; })).ShouldBe("23514");
        var ok = await ctx.SignatoryAssignments.SingleAsync(x => x.Id == a[1].Id, Ct);
        ok.FieldPage = 2; ok.FieldX = 0.5; ok.FieldY = 0.8; ok.FieldW = 0.3; ok.FieldH = 0.1; ok.FieldConfirmed = true;
        await ctx.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task One_current_stored_signature_per_person_and_one_finalisation_job_per_route()
    {
        var (ctx, s, doc, user, _) = await DocAsync();
        await using var _ = ctx;
        var first = new StoredSignature { Id = Guid.NewGuid(), UserId = user, StrokesJson = "{}" };
        ctx.StoredSignatures.Add(first);
        await ctx.SaveChangesAsync(Ct);
        ctx.StoredSignatures.Add(new StoredSignature { Id = Guid.NewGuid(), UserId = user, StrokesJson = "{}" });
        (await RejectedAsync(ctx)).ShouldBe("23505");
        ctx.Attach(first); first.ReplacedAt = DateTimeOffset.UtcNow;
        ctx.StoredSignatures.Add(new StoredSignature { Id = Guid.NewGuid(), UserId = user, StrokesJson = "{}" });
        await ctx.SaveChangesAsync(Ct);

        var (rev, _, _) = await s.RouteAsync(doc, Ct, (user, AssignmentStatus.Signed));
        ctx.FinalisationJobs.Add(new FinalisationJob { Id = Guid.NewGuid(), DocumentId = doc.Id, RevisionId = rev.Id });
        await ctx.SaveChangesAsync(Ct);
        ctx.FinalisationJobs.Add(new FinalisationJob { Id = Guid.NewGuid(), DocumentId = doc.Id, RevisionId = rev.Id });
        (await RejectedAsync(ctx)).ShouldBe("23505");
    }
}
