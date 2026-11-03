using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Infrastructure.Storage;
using BplDocs.Infrastructure.Uploads;
using BplDocs.Integration.Tests.Infrastructure;
using BplDocs.Infrastructure.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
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

    private sealed class FailOnceInterceptor : SaveChangesInterceptor
    {
        public bool Armed { get; set; } = true;
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken ct = default)
        {
            if (!Armed) return base.SavingChangesAsync(eventData, result, ct);
            Armed = false;
            throw new DbUpdateException("forced failure");
        }
    }

    private async Task<(BplDocsDbContext ctx, Seed seed, UploadService svc, Guid userId, FailOnceInterceptor fail)> SetupFailingAsync(CancellationToken ct)
    {
        var fail = new FailOnceInterceptor { Armed = false };
        var options = BplDocsDbContext.Configure(new DbContextOptionsBuilder<BplDocsDbContext>(), db.ConnectionString).AddInterceptors(fail).Options;
        var ctx = new BplDocsDbContext((DbContextOptions<BplDocsDbContext>)options);
        var s = new Seed(ctx);
        await s.BaseAsync(ct);
        var u = await s.UserAsync("failer", s.EmployeeRole, s.Finance, ct: ct);
        fail.Armed = true;
        return (ctx, s, NewService(ctx), u.Id, fail);
    }

    [Fact]
    public async Task Database_failure_after_promotion_leaves_an_orphan_for_the_reconciler_and_no_rows()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ctx, s, svc, uid, _) = await SetupFailingAsync(ct);
        var cmd = Cmd(s.Finance, s.MemoType, TestPdfs.WithText("orphan me"), "db-fail");
        await Should.ThrowAsync<DbUpdateException>(() => svc.RegisterAsync(uid, cmd, "c", ct));

        (await ctx.Documents.AnyAsync(d => d.CreatorId == uid, ct)).ShouldBeFalse();
        (await ctx.IdempotencyRecords.AnyAsync(r => r.UserId == uid && r.Key == "db-fail", ct)).ShouldBeFalse();
        var finals = await ListAsync("documents", ct);
        finals.Count.ShouldBe(1);   // never deleted by the service

        var report = await new UploadReconciler(ctx, new LocalFileStore(_root), TimeProvider.System, TimeSpan.Zero).RunAsync(TimeSpan.FromHours(1), ct);
        report.OrphanFinalKeys.ShouldBe(finals);
    }

    [Fact]
    public async Task Same_context_is_usable_after_a_failed_registration_and_unrelated_tracked_entities_survive()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ctx, s, svc, uid, _) = await SetupFailingAsync(ct);
        var tracked = await ctx.Departments.FirstAsync(d => d.Id == s.Finance, ct);
        await Should.ThrowAsync<DbUpdateException>(() => svc.RegisterAsync(uid, Cmd(s.Finance, s.MemoType, TestPdfs.WithText("one"), "h-1"), "c", ct));
        ctx.Entry(tracked).State.ShouldBe(EntityState.Unchanged);
        ctx.ChangeTracker.Entries().Count(e => e.State == EntityState.Added).ShouldBe(0);

        var ok = await svc.RegisterAsync(uid, Cmd(s.Finance, s.MemoType, TestPdfs.WithText("two"), "h-2"), "c", ct);
        ok.Outcome.ShouldBe(UploadOutcome.Created);
        (await ctx.Documents.CountAsync(d => d.CreatorId == uid, ct)).ShouldBe(1);
    }

    [Fact]
    public async Task Replay_returns_the_original_version_id()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ctx, s, svc, uid) = await SetupAsync(ct);
        var pdf = TestPdfs.WithText("replay");
        var a = await svc.RegisterAsync(uid, Cmd(s.Finance, s.MemoType, pdf, "rv-1"), "c", ct);
        var b = await svc.RegisterAsync(uid, Cmd(s.Finance, s.MemoType, pdf, "rv-1"), "c", ct);
        b.Outcome.ShouldBe(UploadOutcome.Replayed);
        b.VersionId.ShouldBe(a.VersionId);
        a.VersionId.ShouldNotBeNull();
        var v2 = TestPdfs.WithText("replay v2");
        var c1 = await svc.AddVersionAsync(uid, a.DocumentId, "rv-2", "b.pdf", v2, "c", ct);
        (await svc.AddVersionAsync(uid, a.DocumentId, "rv-2", "b.pdf", v2, "c", ct)).VersionId.ShouldBe(c1.VersionId);
    }

    [Theory]
    [InlineData("title", "")]
    [InlineData("title", "   ")]
    [InlineData("title", "bad\0title")]
    [InlineData("title", "tab\there")]
    [InlineData("description", "nul\0inside")]
    [InlineData("tags", "bad\ntag")]
    [InlineData("filename", "nul\0.pdf")]
    [InlineData("filename", "   ")]
    public async Task Invalid_text_inputs_are_rejected_before_any_storage_write(string field, string value)
    {
        var ct = TestContext.Current.CancellationToken;
        var (ctx, s, svc, uid) = await SetupAsync(ct);
        var cmd = Cmd(s.Finance, s.MemoType, TestPdfs.WithText("v"), "inv-" + field);
        cmd = field switch
        {
            "title" => cmd with { Title = value },
            "description" => cmd with { Description = value },
            "tags" => cmd with { Tags = [value] },
            _ => cmd with { OriginalFilename = value },
        };
        var r = await svc.RegisterAsync(uid, cmd, "c", ct);
        r.Outcome.ShouldBe(UploadOutcome.Rejected);
        r.Reason.ShouldBe("invalid_metadata");
        r.Field.ShouldBe(field);
        (await ListAsync("quarantine", ct)).ShouldBeEmpty();
        (await ListAsync("documents", ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Undefined_enum_values_are_rejected_as_invalid_metadata()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ctx, s, svc, uid) = await SetupAsync(ct);
        async Task<string?> FieldOf(RegisterCommand c) => (await svc.RegisterAsync(uid, c, "c", ct)).Field;
        var ok = Cmd(s.Finance, s.MemoType, TestPdfs.WithText("enum"), "enum");
        (await FieldOf(ok with { Classification = (Classification)99 })).ShouldBe("classification");
        (await FieldOf(ok with { SignatureMethod = (SignatureMethod)99 })).ShouldBe("signature_method");
        (await FieldOf(ok with { Provenance = (Provenance)99 })).ShouldBe("provenance");
        (await ListAsync("documents", ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Limits_and_unknown_references_are_rejected()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ctx, s, svc, uid) = await SetupAsync(ct);
        var pdf = TestPdfs.WithText("limits");
        async Task<string?> FieldOf(RegisterCommand c) => (await svc.RegisterAsync(uid, c, "c", ct)).Field;
        var ok = Cmd(s.Finance, s.MemoType, pdf, "lim");
        (await FieldOf(ok with { Title = new string('t', 301) })).ShouldBe("title");
        (await FieldOf(ok with { Description = new string('d', 4001) })).ShouldBe("description");
        (await FieldOf(ok with { Tags = Enumerable.Range(0, 21).Select(i => "t" + i).ToList() })).ShouldBe("tags");
        (await FieldOf(ok with { Tags = [new string('x', 41)] })).ShouldBe("tags");
        (await FieldOf(ok with { Tags = [" "] })).ShouldBe("tags");
        (await FieldOf(ok with { OriginalFilename = new string('f', 256) })).ShouldBe("filename");
        (await FieldOf(ok with { DepartmentId = Guid.NewGuid() })).ShouldBe("department_id");
        (await FieldOf(ok with { TypeId = Guid.NewGuid() })).ShouldBe("type_id");
        (await ListAsync("documents", ct)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Metadata_is_normalised_trimmed_deduplicated_and_filename_stripped_of_directories()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ctx, s, svc, uid) = await SetupAsync(ct);
        var cmd = Cmd(s.Finance, s.MemoType, TestPdfs.WithText("norm"), "norm") with
        {
            Title = "  Padded title  ", Description = "line1\nline2", Tags = [" a ", "A", "b", "b "], OriginalFilename = "..\\..\\etc/passwd\\report.pdf",
        };
        var r = await svc.RegisterAsync(uid, cmd, "c", ct);
        r.Outcome.ShouldBe(UploadOutcome.Created);
        var doc = await ctx.Documents.Include(d => d.Versions).ThenInclude(v => v.Files).SingleAsync(d => d.Id == r.DocumentId, ct);
        doc.Title.ShouldBe("Padded title");
        doc.Tags.ShouldBe(["a", "b"]);
        doc.Versions.Single().Files.Single().OriginalFilename.ShouldBe("report.pdf");
    }

    [Fact]
    public async Task Add_version_validates_filename()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ctx, s, svc, uid) = await SetupAsync(ct);
        var first = await svc.RegisterAsync(uid, Cmd(s.Finance, s.MemoType, TestPdfs.WithText("fv"), "fv-1"), "c", ct);
        var r = await svc.AddVersionAsync(uid, first.DocumentId, "fv-2", "bad\0.pdf", TestPdfs.WithText("fv2"), "c", ct);
        r.Reason.ShouldBe("invalid_metadata");
        r.Field.ShouldBe("filename");
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider { public override DateTimeOffset GetUtcNow() => now; }

    [Fact]
    public async Task Version_and_file_timestamps_use_the_injected_clock_and_manifest_is_canonical()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = BplDocsDbContext.Create(db.ConnectionString);
        var s = new Seed(ctx); await s.BaseAsync(ct);
        var uid = (await s.UserAsync("clock", s.EmployeeRole, s.Finance, ct: ct)).Id;
        var when = new DateTimeOffset(2026, 11, 3, 1, 2, 3, TimeSpan.Zero);
        var svc = new UploadService(ctx, new LocalFileStore(_root), new DevSignatureScanner(), new PdfInspector(5 * 1024 * 1024), new FixedClock(when));
        var r = await svc.RegisterAsync(uid, Cmd(s.Finance, s.MemoType, TestPdfs.WithText("clock"), "clk"), "c", ct);
        ctx.ChangeTracker.Clear();
        var v = await ctx.DocumentVersions.Include(x => x.Files).SingleAsync(x => x.Id == r.VersionId, ct);
        v.CreatedAt.ShouldBe(when);
        v.Files.Single().ReceivedAt.ShouldBe(when);
        var expected = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes($"basepdf:{v.Files.Single().Sha256}\n")));
        v.ManifestSha256.ShouldBe(expected);
    }

    [Fact]
    public void Manifest_lines_are_sorted_and_role_is_lowercase()
    {
        var a = ManifestHasher.Compute([(FileRole.BasePdf, "aa"), (FileRole.Attachment, "bb")]);
        var b = ManifestHasher.Compute([(FileRole.Attachment, "bb"), (FileRole.BasePdf, "aa")]);
        a.ShouldBe(b);
        a.ShouldBe(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("attachment:bb\nbasepdf:aa\n"))));
    }

    [Fact]
    public void Text_extraction_is_capped_by_pages_and_characters()
    {
        var pdf = TestPdfs.WithText(Enumerable.Range(1, 6).Select(i => new string('a', 100) + i).ToArray());
        PdfTextExtractor.Extract(pdf, maxPages: 3).Select(t => t.Page).ShouldBe([1, 2, 3]);
        var capped = PdfTextExtractor.Extract(pdf, maxPages: 500, maxChars: 250);
        capped.Sum(t => t.Text.Length).ShouldBe(250);
        capped.Count.ShouldBe(3);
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
