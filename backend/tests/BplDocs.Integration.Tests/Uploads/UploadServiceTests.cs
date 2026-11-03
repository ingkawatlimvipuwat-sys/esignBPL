using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Infrastructure.Storage;
using BplDocs.Infrastructure.Uploads;
using BplDocs.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace BplDocs.Integration.Tests.Uploads;

public class UploadServiceTests(PostgresDatabase db) : IClassFixture<PostgresDatabase>, IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bpldocs-up-" + Guid.NewGuid().ToString("N"));

    private UploadService NewService(BplDocsDbContext ctx, IMalwareScanner? scanner = null) =>
        new(ctx, new LocalFileStore(_root), scanner ?? new DevSignatureScanner(), new PdfInspector(5 * 1024 * 1024), TimeProvider.System);

    private async Task<(BplDocsDbContext ctx, Seed seed, UploadService svc, Guid userId)> SetupAsync(CancellationToken ct, IMalwareScanner? scanner = null)
    {
        var ctx = BplDocsDbContext.Create(db.ConnectionString);
        var s = new Seed(ctx);
        await s.BaseAsync(ct);
        var u = await s.UserAsync("uploader", s.EmployeeRole, s.Finance, ct: ct);
        return (ctx, s, NewService(ctx, scanner), u.Id);
    }

    private static RegisterCommand Cmd(Guid dept, Guid type, byte[] pdf, string key = "k1") =>
        new(key, "Q4 travel budget reallocation", null, dept, type, new DateOnly(2026, 10, 31), null,
            Classification.Confidential, SignatureMethod.None, Provenance.Registered, ["budget"], "Q4_final.pdf", pdf);

    private async Task<List<string>> ListAsync(string prefix, CancellationToken ct)
    {
        var keys = new List<string>();
        await foreach (var k in new LocalFileStore(_root).ListAsync(prefix, ct)) keys.Add(k);
        return keys;
    }

    [Fact]
    public async Task Registers_document_with_ready_file_and_text()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ctx, s, svc, uid) = await SetupAsync(ct);
        var r = await svc.RegisterAsync(uid, Cmd(s.Finance, s.MemoType, TestPdfs.WithText("travel allowance")), "corr", ct);
        r.Outcome.ShouldBe(UploadOutcome.Created);
        var doc = await ctx.Documents.Include(d => d.Versions).ThenInclude(v => v.Files).SingleAsync(d => d.Id == r.DocumentId, ct);
        doc.Status.ShouldBe(DocumentStatus.Draft);
        doc.Reference.ShouldStartWith("DOC-2026-");
        var file = doc.Versions.Single().Files.Single();
        file.Status.ShouldBe(FileStatus.Ready);
        file.StorageKey.ShouldStartWith("documents/");
        file.Sha256!.Length.ShouldBe(64);
        doc.Versions.Single().ManifestSha256.ShouldNotBeNull();
        (await ctx.DocumentPageTexts.AnyAsync(t => t.FileId == file.Id && t.Text.Contains("travel"), ct)).ShouldBeTrue();
        (await ctx.AuditEvents.AnyAsync(e => e.DocumentId == doc.Id && e.EventType == "document.registered", ct)).ShouldBeTrue();
        (await new LocalFileStore(_root).ExistsAsync(StorageKeys.Quarantine(file.Id), ct)).ShouldBeFalse();
        (await new LocalFileStore(_root).ExistsAsync(file.StorageKey, ct)).ShouldBeTrue();
    }

    [Fact]
    public async Task Same_idempotency_key_returns_same_document_without_duplicates()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ctx, s, svc, uid) = await SetupAsync(ct);
        var pdf = TestPdfs.WithText("same");
        var a = await svc.RegisterAsync(uid, Cmd(s.Finance, s.MemoType, pdf, "retry-1"), "c", ct);
        var b = await svc.RegisterAsync(uid, Cmd(s.Finance, s.MemoType, pdf, "retry-1"), "c", ct);
        b.Outcome.ShouldBe(UploadOutcome.Replayed);
        b.DocumentId.ShouldBe(a.DocumentId);
        (await ctx.Documents.CountAsync(d => d.CreatorId == uid, ct)).ShouldBe(1);
    }

    [Fact]
    public async Task Same_key_with_different_content_is_rejected()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ctx, s, svc, uid) = await SetupAsync(ct);
        await svc.RegisterAsync(uid, Cmd(s.Finance, s.MemoType, TestPdfs.WithText("one"), "k-x"), "c", ct);
        (await svc.RegisterAsync(uid, Cmd(s.Finance, s.MemoType, TestPdfs.WithText("two"), "k-x"), "c", ct)).Outcome.ShouldBe(UploadOutcome.KeyConflict);
    }

    [Fact]
    public async Task Same_key_with_different_metadata_is_rejected()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ctx, s, svc, uid) = await SetupAsync(ct);
        var pdf = TestPdfs.WithText("meta");
        await svc.RegisterAsync(uid, Cmd(s.Finance, s.MemoType, pdf, "k-meta"), "c", ct);
        var changed = Cmd(s.Finance, s.MemoType, pdf, "k-meta") with { Classification = Classification.GeneralInternal };
        (await svc.RegisterAsync(uid, changed, "c", ct)).Outcome.ShouldBe(UploadOutcome.KeyConflict);
    }

    /// Both requests pass the idempotency pre-check before either commits, forcing the unique-constraint path.
    private sealed class BarrierScanner(int parties) : IMalwareScanner
    {
        private readonly Barrier _barrier = new(parties);
        public Task<ScanResult> ScanAsync(Stream content, CancellationToken ct)
        {
            _barrier.SignalAndWait(TimeSpan.FromSeconds(30), ct);
            return Task.FromResult(new ScanResult(true, "test", null));
        }
    }

    [Fact]
    public async Task Concurrent_identical_requests_create_exactly_one_document()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var setup = BplDocsDbContext.Create(db.ConnectionString);
        var s = new Seed(setup);
        await s.BaseAsync(ct);
        var uid = (await s.UserAsync("racer", s.EmployeeRole, s.Finance, ct: ct)).Id;
        var scanner = new BarrierScanner(2);
        var pdf = TestPdfs.WithText("race");

        async Task<UploadResult> Run()
        {
            await using var ctx = BplDocsDbContext.Create(db.ConnectionString);
            return await NewService(ctx, scanner).RegisterAsync(uid, Cmd(s.Finance, s.MemoType, pdf, "race-1"), "c", ct);
        }
        var results = await Task.WhenAll(Task.Run(Run, ct), Task.Run(Run, ct));

        results.Count(r => r.Outcome == UploadOutcome.Created).ShouldBe(1);
        results.Count(r => r.Outcome == UploadOutcome.Replayed).ShouldBe(1);
        results.Select(r => r.DocumentId).Distinct().Count().ShouldBe(1);
        (await setup.Documents.CountAsync(d => d.CreatorId == uid, ct)).ShouldBe(1);
        (await setup.IdempotencyRecords.CountAsync(r => r.UserId == uid, ct)).ShouldBe(1);
        (await ListAsync("quarantine", ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Malware_is_rejected_and_never_reaches_final_storage()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ctx, s, svc, uid) = await SetupAsync(ct);
        var bad = TestPdfs.WithText("x").Concat(TestPdfs.Eicar).ToArray();
        var r = await svc.RegisterAsync(uid, Cmd(s.Finance, s.MemoType, bad, "mal"), "c", ct);
        r.Outcome.ShouldBe(UploadOutcome.Rejected); r.Reason.ShouldBe("malware");
        (await ListAsync("documents", ct)).ShouldBeEmpty();
        (await ListAsync("quarantine", ct)).ShouldBeEmpty();
        (await ctx.Documents.AnyAsync(d => d.CreatorId == uid, ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task Unconfigured_scanner_fails_closed()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ctx, s, svc, uid) = await SetupAsync(ct, new NotConfiguredScanner());
        var r = await svc.RegisterAsync(uid, Cmd(s.Finance, s.MemoType, TestPdfs.WithText("x"), "nc"), "c", ct);
        r.Reason.ShouldBe("scanner_unavailable");
        (await ListAsync("documents", ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Invalid_pdf_is_rejected_with_reason()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ctx, s, svc, uid) = await SetupAsync(ct);
        (await svc.RegisterAsync(uid, Cmd(s.Finance, s.MemoType, TestPdfs.NotAPdf, "np"), "c", ct)).Reason.ShouldBe("not_pdf");
        (await ListAsync("quarantine", ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Database_failure_after_promotion_leaves_an_orphan_for_the_reconciler_and_no_rows()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ctx, s, svc, uid) = await SetupAsync(ct);
        // A NUL character in the title is rejected by PostgreSQL at SaveChanges, i.e. after the file was promoted.
        var cmd = Cmd(s.Finance, s.MemoType, TestPdfs.WithText("orphan me"), "db-fail") with { Title = "bad\0title" };
        await Should.ThrowAsync<DbUpdateException>(() => svc.RegisterAsync(uid, cmd, "c", ct));

        ctx.ChangeTracker.Clear();
        (await ctx.Documents.AnyAsync(d => d.CreatorId == uid, ct)).ShouldBeFalse();
        (await ctx.IdempotencyRecords.AnyAsync(r => r.UserId == uid && r.Key == "db-fail", ct)).ShouldBeFalse();
        var finals = await ListAsync("documents", ct);
        finals.Count.ShouldBe(1);   // never deleted by the service

        var report = await new UploadReconciler(ctx, new LocalFileStore(_root), TimeProvider.System).RunAsync(TimeSpan.FromHours(1), ct);
        report.OrphanFinalKeys.ShouldBe(finals);
    }

    [Fact]
    public async Task Adding_a_version_never_overwrites_the_previous_file()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ctx, s, svc, uid) = await SetupAsync(ct);
        var first = await svc.RegisterAsync(uid, Cmd(s.Finance, s.MemoType, TestPdfs.WithText("v1"), "v-1"), "c", ct);
        var v2 = TestPdfs.WithText("v2");
        var second = await svc.AddVersionAsync(uid, first.DocumentId, "v-2", "v2.pdf", v2, "c", ct);
        second.Outcome.ShouldBe(UploadOutcome.Created);
        var versions = await ctx.DocumentVersions.Include(v => v.Files).Where(v => v.DocumentId == first.DocumentId).OrderBy(v => v.Number).ToListAsync(ct);
        versions.Select(v => v.Number).ShouldBe([1, 2]);
        versions[0].Files.Single().Sha256.ShouldNotBe(versions[1].Files.Single().Sha256);
        await using var s1 = await new LocalFileStore(_root).OpenReadAsync(versions[0].Files.Single().StorageKey, ct);
        s1.Length.ShouldBeGreaterThan(0);
        (await svc.AddVersionAsync(uid, first.DocumentId, "v-2", "v2.pdf", v2, "c", ct)).Outcome.ShouldBe(UploadOutcome.Replayed);
        (await ctx.DocumentVersions.CountAsync(v => v.DocumentId == first.DocumentId, ct)).ShouldBe(2);
    }

    [Fact]
    public async Task Adding_a_version_to_a_missing_document_is_rejected_without_writing_files()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, _, svc, uid) = await SetupAsync(ct);
        var r = await svc.AddVersionAsync(uid, Guid.NewGuid(), "v-missing", "x.pdf", TestPdfs.WithText("x"), "c", ct);
        r.Reason.ShouldBe("document_not_found");
        (await ListAsync("quarantine", ct)).ShouldBeEmpty();
        (await ListAsync("documents", ct)).ShouldBeEmpty();
    }

    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
}
