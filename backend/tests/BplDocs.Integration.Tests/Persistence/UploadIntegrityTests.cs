using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Infrastructure.Storage;
using BplDocs.Infrastructure.Uploads;
using BplDocs.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Shouldly;

namespace BplDocs.Integration.Tests.Persistence;

public class UploadIntegrityTests(PostgresDatabase db) : IClassFixture<PostgresDatabase>, IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "bpldocs-int-" + Guid.NewGuid().ToString("N"));

    private async Task<(BplDocsDbContext ctx, Guid versionId, Guid fileId, Seed s, Guid uid)> RegisteredAsync(CancellationToken ct)
    {
        var ctx = BplDocsDbContext.Create(db.ConnectionString);
        var s = new Seed(ctx); await s.BaseAsync(ct);
        var uid = (await s.UserAsync("integrity", s.EmployeeRole, s.Finance, ct: ct)).Id;
        var svc = new UploadService(ctx, new LocalFileStore(_root), new DevSignatureScanner(), new PdfInspector(5 * 1024 * 1024), TimeProvider.System);
        var r = await svc.RegisterAsync(uid, new RegisterCommand("k", "Integrity", null, s.Finance, s.MemoType, null, null,
            Classification.GeneralInternal, SignatureMethod.None, Provenance.Registered, [], "a.pdf", TestPdfs.WithText("integrity")), "c", ct);
        var file = await ctx.FileArtifacts.AsNoTracking().SingleAsync(f => f.VersionId == r.VersionId, ct);
        return (ctx, r.VersionId!.Value, file.Id, s, uid);
    }

    [Fact]
    public async Task Document_with_unknown_department_type_or_user_is_rejected_by_foreign_keys()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = BplDocsDbContext.Create(db.ConnectionString);
        var s = new Seed(ctx); await s.BaseAsync(ct);
        var uid = (await s.UserAsync("fk", s.EmployeeRole, s.Finance, ct: ct)).Id;
        async Task Insert(Guid dept, Guid type, Guid user, string tag)
        {
            ctx.Documents.Add(new Document { Id = Guid.NewGuid(), Reference = "FK-" + tag + Guid.NewGuid().ToString("N")[..6], Title = "x",
                DepartmentId = dept, TypeId = type, CreatorId = user, OwnerId = user });
            try { await Should.ThrowAsync<DbUpdateException>(() => ctx.SaveChangesAsync(ct)); }
            finally { ctx.ChangeTracker.Clear(); }
        }
        await Insert(Guid.NewGuid(), s.MemoType, uid, "d");
        await Insert(s.Finance, Guid.NewGuid(), uid, "t");
        await Insert(s.Finance, s.MemoType, Guid.NewGuid(), "u");
    }

    [Fact]
    public async Task Page_text_for_an_unknown_file_is_rejected()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = BplDocsDbContext.Create(db.ConnectionString);
        ctx.DocumentPageTexts.Add(new DocumentPageText { FileId = Guid.NewGuid(), Page = 1, Text = "orphan" });
        await Should.ThrowAsync<DbUpdateException>(() => ctx.SaveChangesAsync(ct));
    }

    [Fact]
    public async Task Document_versions_cannot_be_updated_or_deleted()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ctx, versionId, _, _, _) = await RegisteredAsync(ct);
        await using var _ = ctx;
        await Should.ThrowAsync<PostgresException>(() => ctx.Database.ExecuteSqlAsync($"UPDATE document_versions SET manifest_sha256 = 'x' WHERE id = {versionId}", ct));
        await Should.ThrowAsync<PostgresException>(() => ctx.Database.ExecuteSqlAsync($"DELETE FROM document_versions WHERE id = {versionId}", ct));
    }

    [Fact]
    public async Task File_artifacts_cannot_be_deleted_or_have_identity_columns_changed_but_status_can_move()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ctx, versionId, fileId, _, _) = await RegisteredAsync(ct);
        await using var _ = ctx;
        await Should.ThrowAsync<PostgresException>(() => ctx.Database.ExecuteSqlAsync($"DELETE FROM file_artifacts WHERE id = {fileId}", ct));
        await Should.ThrowAsync<PostgresException>(() => ctx.Database.ExecuteSqlAsync($"UPDATE file_artifacts SET storage_key = 'documents/other' WHERE id = {fileId}", ct));
        await Should.ThrowAsync<PostgresException>(() => ctx.Database.ExecuteSqlAsync($"UPDATE file_artifacts SET sha256 = 'beef' WHERE id = {fileId}", ct));
        await Should.ThrowAsync<PostgresException>(() => ctx.Database.ExecuteSqlAsync($"UPDATE file_artifacts SET size_bytes = size_bytes + 1 WHERE id = {fileId}", ct));
        await Should.ThrowAsync<PostgresException>(() => ctx.Database.ExecuteSqlAsync($"UPDATE file_artifacts SET original_filename = 'z.pdf' WHERE id = {fileId}", ct));
        await Should.ThrowAsync<PostgresException>(() => ctx.Database.ExecuteSqlAsync($"UPDATE file_artifacts SET role = 1 WHERE id = {fileId}", ct));
        await Should.ThrowAsync<PostgresException>(() => ctx.Database.ExecuteSqlAsync($"UPDATE file_artifacts SET version_id = {Guid.NewGuid()} WHERE id = {fileId}", ct));
        (await ctx.Database.ExecuteSqlAsync($"UPDATE file_artifacts SET page_count = 9 WHERE id = {fileId}", ct)).ShouldBe(1);
    }

    public void Dispose() { if (Directory.Exists(_root)) Directory.Delete(_root, true); }
}
