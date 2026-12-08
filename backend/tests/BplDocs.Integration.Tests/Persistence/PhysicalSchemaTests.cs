using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Infrastructure.Storage;
using BplDocs.Infrastructure.Uploads;
using BplDocs.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Shouldly;

namespace BplDocs.Integration.Tests.Persistence;

/// Stage 2 tables: verification and custody history are append-only; the database itself refuses malformed rows.
public class PhysicalSchemaTests(PostgresDatabase db) : IClassFixture<PostgresDatabase>, IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bpldocs-phys-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }

    private async Task<(BplDocsDbContext Ctx, Guid Doc, Guid Version, Guid File, Guid User)> DocAsync()
    {
        var ctx = BplDocsDbContext.Create(db.ConnectionString);
        var s = new Seed(ctx); await s.BaseAsync(Ct);
        var uid = (await s.UserAsync("phys" + Guid.NewGuid().ToString("N")[..6], s.EmployeeRole, s.Finance, ct: Ct)).Id;
        var svc = new UploadService(ctx, new LocalFileStore(_root), new DevSignatureScanner(), new PdfInspector(5 * 1024 * 1024), TimeProvider.System);
        var r = await svc.RegisterAsync(uid, new RegisterCommand("k", "Physical", null, s.Finance, s.MemoType, null, null,
            Classification.GeneralInternal, SignatureMethod.None, Provenance.Registered, [], "a.pdf", TestPdfs.WithText("phys")), "c", Ct);
        var file = await ctx.FileArtifacts.AsNoTracking().SingleAsync(f => f.VersionId == r.VersionId, Ct);
        return (ctx, r.DocumentId, r.VersionId!.Value, file.Id, uid);
    }

    [Fact]
    public async Task Verification_and_custody_history_cannot_be_changed_or_deleted()
    {
        var (ctx, doc, version, _, uid) = await DocAsync();
        await using var _ = ctx;
        ctx.PhysicalVerifications.Add(new PhysicalVerification { Id = Guid.NewGuid(), DocumentId = doc, VersionId = version, CheckerId = uid,
            Outcome = VerificationOutcome.Returned, Reason = "page missing" });
        ctx.CustodyEvents.Add(new CustodyEvent { Id = Guid.NewGuid(), DocumentId = doc, Custodian = "Nok", Location = "Cabinet", RecordedBy = uid });
        await ctx.SaveChangesAsync(Ct);
        foreach (var table in new[] { "physical_verifications", "custody_events" })   // fixed table names, not input
        {
            string update = "UPDATE " + table + " SET document_id = document_id", delete = "DELETE FROM " + table, truncate = "TRUNCATE " + table;
            (await Should.ThrowAsync<PostgresException>(() => ctx.Database.ExecuteSqlRawAsync(update, Ct))).MessageText.ShouldContain("append-only");
            await Should.ThrowAsync<PostgresException>(() => ctx.Database.ExecuteSqlRawAsync(delete, Ct));
            await Should.ThrowAsync<PostgresException>(() => ctx.Database.ExecuteSqlRawAsync(truncate, Ct));
        }
    }

    [Fact]
    public async Task Expected_signatory_is_exactly_one_of_person_or_outsider()
    {
        var (ctx, doc, _, _, uid) = await DocAsync();
        await using var _ = ctx;
        async Task Rejects(ExpectedSignatory e)
        {
            ctx.ExpectedSignatories.Add(e);
            try { await Should.ThrowAsync<DbUpdateException>(() => ctx.SaveChangesAsync(Ct)); } finally { ctx.ChangeTracker.Clear(); }
        }
        await Rejects(new ExpectedSignatory { Id = Guid.NewGuid(), DocumentId = doc, CreatedBy = uid });
        await Rejects(new ExpectedSignatory { Id = Guid.NewGuid(), DocumentId = doc, CreatedBy = uid, UserId = uid, ExternalName = "Someone" });
        await Rejects(new ExpectedSignatory { Id = Guid.NewGuid(), DocumentId = doc, CreatedBy = uid, ExternalName = "  " });
        ctx.ExpectedSignatories.Add(new ExpectedSignatory { Id = Guid.NewGuid(), DocumentId = doc, CreatedBy = uid, UserId = uid });
        ctx.ExpectedSignatories.Add(new ExpectedSignatory { Id = Guid.NewGuid(), DocumentId = doc, CreatedBy = uid, ExternalName = "Acme Co. signatory", ExternalOrganisation = "Acme" });
        await ctx.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task Same_idempotency_key_cannot_create_two_submissions()
    {
        var (ctx, doc, version, file, uid) = await DocAsync();
        await using var _ = ctx;
        ctx.PhysicalSubmissions.Add(new PhysicalSubmission { Id = Guid.NewGuid(), DocumentId = doc, VersionId = version, ScanFileId = file, SubmittedBy = uid, IdempotencyKey = "k1" });
        await ctx.SaveChangesAsync(Ct);
        ctx.PhysicalSubmissions.Add(new PhysicalSubmission { Id = Guid.NewGuid(), DocumentId = doc, VersionId = version, ScanFileId = file, SubmittedBy = uid, IdempotencyKey = "k1" });
        var ex = await Should.ThrowAsync<DbUpdateException>(() => ctx.SaveChangesAsync(Ct));
        (ex.InnerException as PostgresException)!.SqlState.ShouldBe("23505");
    }

    [Fact]
    public async Task Import_signing_date_is_either_known_or_explicitly_unknown()
    {
        var (ctx, doc, _, _, _) = await DocAsync();
        await using var _ = ctx;
        foreach (var bad in new[]
                 {
                     new ImportFacts { DocumentId = doc, SigningDate = null, SigningDateUnknown = false, Custodian = "a", Location = "b" },
                     new ImportFacts { DocumentId = doc, SigningDate = new DateOnly(2020, 1, 1), SigningDateUnknown = true, Custodian = "a", Location = "b" },
                     new ImportFacts { DocumentId = doc, SignatoriesUnknown = true, StatedSignatories = ["X"], SigningDateUnknown = true, Custodian = "a", Location = "b" },
                 })
        {
            ctx.ImportFacts.Add(bad);
            try { await Should.ThrowAsync<DbUpdateException>(() => ctx.SaveChangesAsync(Ct)); } finally { ctx.ChangeTracker.Clear(); }
        }
        ctx.ImportFacts.Add(new ImportFacts { DocumentId = doc, SigningDateUnknown = true, SignatoriesUnknown = true, Custodian = "Records room", Location = "Box 12" });
        await ctx.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task New_rows_must_point_at_an_existing_document()
    {
        await using var ctx = BplDocsDbContext.Create(db.ConnectionString);
        ctx.CustodyEvents.Add(new CustodyEvent { Id = Guid.NewGuid(), DocumentId = Guid.NewGuid(), Custodian = "a", Location = "b", RecordedBy = Guid.NewGuid() });
        await Should.ThrowAsync<DbUpdateException>(() => ctx.SaveChangesAsync(Ct));
    }
}
