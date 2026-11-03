using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Infrastructure.Storage;
using BplDocs.Infrastructure.Uploads;
using BplDocs.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace BplDocs.Integration.Tests.Uploads;

public class UploadReconcilerTests(PostgresDatabase db) : IClassFixture<PostgresDatabase>, IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bpldocs-rec-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task Reports_orphan_final_files_and_clears_only_old_quarantine()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new LocalFileStore(_root);
        await using var ctx = BplDocsDbContext.Create(db.ConnectionString);
        var orphanKey = StorageKeys.Final(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), ".pdf");
        await store.WriteNewAsync(orphanKey, new MemoryStream([1, 2, 3]), ct);
        File.SetLastWriteTimeUtc(Path.Combine(_root, orphanKey), DateTime.UtcNow.AddHours(-1));
        var freshOrphan = StorageKeys.Final(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), ".pdf");
        await store.WriteNewAsync(freshOrphan, new MemoryStream([4]), ct);   // within the grace period: may be an in-flight upload
        var oldQ = StorageKeys.Quarantine(Guid.NewGuid());
        await store.WriteNewAsync(oldQ, new MemoryStream([9]), ct);
        File.SetLastWriteTimeUtc(Path.Combine(_root, oldQ), DateTime.UtcNow.AddHours(-3));
        var freshQ = StorageKeys.Quarantine(Guid.NewGuid());
        await store.WriteNewAsync(freshQ, new MemoryStream([8]), ct);

        var report = await new UploadReconciler(ctx, store, TimeProvider.System).RunAsync(quarantineMaxAge: TimeSpan.FromHours(1), ct);

        report.OrphanFinalKeys.ShouldBe([orphanKey]);
        report.DeletedQuarantineKeys.ShouldBe([oldQ]);
        report.OrphanFinalKeys.ShouldNotContain(freshOrphan);
        (await store.ExistsAsync(orphanKey, ct)).ShouldBeTrue("orphans are reported, never auto-deleted");
        (await store.ExistsAsync(oldQ, ct)).ShouldBeFalse();
        (await store.ExistsAsync(freshQ, ct)).ShouldBeTrue("young quarantine may belong to an in-flight upload");
        (await ctx.AuditEvents.AnyAsync(e => e.EventType == "storage.reconcile_findings", ct)).ShouldBeTrue();
    }

    [Fact]
    public async Task Reports_ready_rows_whose_file_is_missing_and_stays_quiet_when_consistent()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new LocalFileStore(_root);
        await using var ctx = BplDocsDbContext.Create(db.ConnectionString);
        var seed = new Seed(ctx);
        await seed.BaseAsync(ct);
        var uid = (await seed.UserAsync("rec", seed.EmployeeRole, seed.Finance, ct: ct)).Id;
        var svc = new UploadService(ctx, store, new DevSignatureScanner(), new PdfInspector(5 * 1024 * 1024), TimeProvider.System);
        RegisterCommand Cmd(string k, string t) => new(k, "Rec " + t, null, seed.Finance, seed.MemoType, null, null,
            Classification.GeneralInternal, SignatureMethod.None, Provenance.Registered, [], "a.pdf", TestPdfs.WithText(t));
        var good = await svc.RegisterAsync(uid, Cmd("g", "good"), "c", ct);
        var lost = await svc.RegisterAsync(uid, Cmd("l", "lost"), "c", ct);
        var goodFile = (await ctx.FileArtifacts.AsNoTracking().Where(f => f.UploadedBy == uid).ToListAsync(ct));
        var lostFile = goodFile.Single(f => f.Sha256 != null && f.StorageKey.Contains(lost.DocumentId.ToString("N")));
        File.Delete(Path.Combine(_root, lostFile.StorageKey));

        var report = await new UploadReconciler(ctx, store, TimeProvider.System).RunAsync(TimeSpan.FromHours(1), ct);

        report.MissingReadyFiles.ShouldBe([lostFile.Id]);
        report.OrphanFinalKeys.ShouldBeEmpty();
        good.Outcome.ShouldBe(UploadOutcome.Created);
    }

    [Fact]
    public async Task Removes_only_stale_temp_files_and_never_final_objects()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new LocalFileStore(_root);
        await using var ctx = BplDocsDbContext.Create(db.ConnectionString);
        var final = StorageKeys.Final(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), ".pdf");
        await store.WriteNewAsync(final, new MemoryStream([1]), ct);
        File.SetLastWriteTimeUtc(Path.Combine(_root, final), DateTime.UtcNow.AddHours(-2));
        var staleTemp = final + ".tmp-" + Guid.NewGuid().ToString("N");
        var freshTemp = final + ".tmp-" + Guid.NewGuid().ToString("N");
        File.WriteAllBytes(Path.Combine(_root, staleTemp), [2]);
        File.WriteAllBytes(Path.Combine(_root, freshTemp), [3]);
        File.SetLastWriteTimeUtc(Path.Combine(_root, staleTemp), DateTime.UtcNow.AddHours(-2));

        var report = await new UploadReconciler(ctx, store, TimeProvider.System).RunAsync(TimeSpan.FromHours(1), ct);

        report.StaleTempKeys.ShouldBe([staleTemp]);
        File.Exists(Path.Combine(_root, staleTemp)).ShouldBeFalse();
        File.Exists(Path.Combine(_root, freshTemp)).ShouldBeTrue("a young temp file may be a write in progress");
        File.Exists(Path.Combine(_root, final)).ShouldBeTrue();
        await Should.ThrowAsync<ArgumentException>(() => store.DeleteTempAsync(final, ct));
    }

    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
}
