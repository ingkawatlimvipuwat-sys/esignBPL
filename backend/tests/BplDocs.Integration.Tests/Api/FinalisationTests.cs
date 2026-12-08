using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Infrastructure.Signing;
using BplDocs.Infrastructure.Storage;
using BplDocs.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using UglyToad.PdfPig;
using static BplDocs.Integration.Tests.Api.RouteKit;

namespace BplDocs.Integration.Tests.Api;

/// Stage 3 task 10: finalisation (final PDF + evidence file, then Completed) and gate 3 (late addition needs a new revision).
public class FinalisationTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private Task<Guid> U(string key) => UserAsync(api, key);

    internal sealed record FileDto(Guid Id, string OriginalFilename, long SizeBytes, string? Sha256, int? PageCount, string Role);
    internal sealed record VersionDto(Guid Id, int Number, List<FileDto> Files);
    internal sealed record DetailDto(string Status, List<VersionDto> Versions);

    /// Runs every due finalisation job once, the way the background worker does.
    internal static async Task<List<FinalisationResult>> RunWorkerOnceAsync(ApiFactory api, IFileStore? store = null)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var ctx = scope.ServiceProvider.GetRequiredService<BplDocsDbContext>();
        var service = store is null ? scope.ServiceProvider.GetRequiredService<FinalisationService>() : new FinalisationService(ctx, store, TimeProvider.System);
        var results = new List<FinalisationResult>();
        foreach (var id in await service.DueAsync(100, Ct)) results.Add(await service.ProcessAsync(id, Ct));
        return results;
    }

    private async Task<FinalisationJob> JobAsync(Guid documentId)
    {
        await using var db = BplDocsDbContext.Create(api.ConnectionString);
        return await db.FinalisationJobs.AsNoTracking().Where(j => j.DocumentId == documentId).OrderByDescending(j => j.CreatedAt).FirstAsync(Ct);
    }

    private async Task MakeDueAsync(Guid documentId)
    {
        await using var db = BplDocsDbContext.Create(api.ConnectionString);
        await db.FinalisationJobs.Where(j => j.DocumentId == documentId).ExecuteUpdateAsync(u => u.SetProperty(j => j.NextAttemptAt, DateTimeOffset.UtcNow.AddMinutes(-1)), Ct);
    }

    private async Task<Guid> SignedAsync(string title)
    {
        var id = await StartedAsync(api, title, "Ordered", [["employee"], ["vp"]]);
        await SignOk(api, "employee", id);
        (await SignOk(api, "vp", id)).Status.ShouldBe("Finalising");
        return id;
    }

    [Fact]
    public async Task A_fully_signed_final_route_becomes_completed_with_a_final_pdf_and_an_evidence_file()
    {
        var id = await SignedAsync("Finalise happy");
        var admin = await api.ClientAsAsync("fin-admin");
        (await admin.GetFromJsonAsync<DetailDto>($"/api/v1/documents/{id}", Json, Ct))!.Status.ShouldBe("Finalising");

        (await RunWorkerOnceAsync(api)).ShouldContain(r => r.Outcome == FinalisationOutcome.Completed);

        var detail = (await admin.GetFromJsonAsync<DetailDto>($"/api/v1/documents/{id}", Json, Ct))!;
        detail.Status.ShouldBe("Completed");
        var files = detail.Versions.Single().Files;
        files.Select(f => f.Role).ShouldBe(["BasePdf", "FinalPdf", "EvidenceJson"], ignoreOrder: true);
        var final = files.Single(f => f.Role == "FinalPdf"); var evidenceFile = files.Single(f => f.Role == "EvidenceJson");
        final.PageCount.ShouldBe(3);                                             // 2 original pages + the evidence page
        final.OriginalFilename.ShouldEndWith("-signed.pdf");

        var pdfResponse = await admin.GetAsync($"/api/v1/documents/{id}/files/{final.Id}", Ct);
        pdfResponse.Content.Headers.ContentType!.MediaType.ShouldBe("application/pdf");
        var pdf = await pdfResponse.Content.ReadAsByteArrayAsync(Ct);
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(pdf)).ShouldBe(final.Sha256);
        using (var doc = PdfDocument.Open(pdf))
        {
            doc.GetPage(1).Text.ShouldContain("Finalise happy page 1");
            var page = doc.GetPage(3).Text;
            page.ShouldContain("1. Krit W."); page.ShouldContain("2. Wipa K. (VP)"); page.ShouldContain("Electronic signature record");
        }

        var jsonResponse = await admin.GetAsync($"/api/v1/documents/{id}/files/{evidenceFile.Id}", Ct);
        jsonResponse.Content.Headers.ContentType!.MediaType.ShouldBe("application/json");
        var package = JsonDocument.Parse(await jsonResponse.Content.ReadAsStringAsync(Ct)).RootElement;
        package.GetProperty("format").GetString().ShouldBe("bpl-evidence-package-v1");
        package.GetProperty("finalPdfSha256").GetString().ShouldBe(final.Sha256);
        package.GetProperty("signatures").GetArrayLength().ShouldBe(2);
        // each record's hash can be recomputed from the canonical text in the package alone
        foreach (var s in package.GetProperty("signatures").EnumerateArray())
            Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(s.GetProperty("canonicalText").GetString()!)))
                .ShouldBe(s.GetProperty("evidenceSha256").GetString());

        var route = await GetRoute(admin, id);
        route.Current.ShouldBeNull();
        route.History.Single().ClosedReason.ShouldBe("completed");
        route.Permissions.CanStartNewRevision.ShouldBeTrue();
        (await EventsAsync(admin, id)).ShouldContain("route.completed");
        (await JobAsync(id)).Status.ShouldBe(FinalisationStatus.Done);

        // running again changes nothing
        (await RunWorkerOnceAsync(api)).ShouldBeEmpty();
        await using var scope = api.Services.CreateAsyncScope();
        (await scope.ServiceProvider.GetRequiredService<FinalisationService>().ProcessAsync((await JobAsync(id)).Id, Ct)).Outcome.ShouldBe(FinalisationOutcome.AlreadyDone);
        await using var db = BplDocsDbContext.Create(api.ConnectionString);
        (await db.FileArtifacts.CountAsync(f => f.Role == FileRole.FinalPdf && db.DocumentVersions.Any(v => v.Id == f.VersionId && v.DocumentId == id), Ct)).ShouldBe(1);
    }

    /// Wraps the real store; fails once at a chosen point.
    private sealed class FaultyStore(IFileStore inner, Func<string, byte[], byte[]?>? corrupt = null, int failAfterWrites = int.MaxValue) : IFileStore
    {
        private int _writes;
        public async Task<StoredFile> WriteNewAsync(string key, Stream content, CancellationToken ct)
        {
            using var ms = new MemoryStream(); await content.CopyToAsync(ms, ct);
            var bytes = corrupt?.Invoke(key, ms.ToArray()) ?? ms.ToArray();
            var stored = await inner.WriteNewAsync(key, new MemoryStream(bytes), ct);
            if (++_writes >= failAfterWrites) throw new InvalidOperationException("simulated crash after the files were written");   // not an I/O error: the process "died"
            return stored;
        }
        public Task<Stream> OpenReadAsync(string key, CancellationToken ct) => inner.OpenReadAsync(key, ct);
        public Task<bool> ExistsAsync(string key, CancellationToken ct) => inner.ExistsAsync(key, ct);
        public Task<DateTimeOffset?> GetLastModifiedAsync(string key, CancellationToken ct) => inner.GetLastModifiedAsync(key, ct);
        public Task DeleteQuarantineAsync(string key, CancellationToken ct) => inner.DeleteQuarantineAsync(key, ct);
        public IAsyncEnumerable<string> ListAsync(string prefix, CancellationToken ct) => inner.ListAsync(prefix, ct);
        public IAsyncEnumerable<TempFile> ListTempAsync(string prefix, CancellationToken ct) => inner.ListTempAsync(prefix, ct);
        public Task DeleteTempAsync(string tempKey, CancellationToken ct) => inner.DeleteTempAsync(tempKey, ct);
    }

    [Fact]
    public async Task A_crash_after_the_files_are_written_leaves_it_finalising_and_the_retry_completes_once()
    {
        var id = await SignedAsync("Finalise crash");
        var real = api.Services.GetRequiredService<IFileStore>();
        var crashed = await RunWorkerOnceAsync(api, new FaultyStore(real, failAfterWrites: 2));   // both files stored, then "crash" before the commit
        crashed.Single().Outcome.ShouldBe(FinalisationOutcome.Failed);

        var admin = await api.ClientAsAsync("fin-admin");
        var detail = (await admin.GetFromJsonAsync<DetailDto>($"/api/v1/documents/{id}", Json, Ct))!;
        detail.Status.ShouldBe("Finalising");                                    // never "Completed" without the committed record
        detail.Versions.Single().Files.Select(f => f.Role).ShouldBe(["BasePdf"]);
        var job = await JobAsync(id);
        job.Status.ShouldBe(FinalisationStatus.Pending); job.Attempts.ShouldBe(1); job.LastError!.ShouldContain("simulated crash");
        job.NextAttemptAt.ShouldBeGreaterThan(DateTimeOffset.UtcNow);
        (await RunWorkerOnceAsync(api)).ShouldBeEmpty();                         // not due yet (back-off)

        await MakeDueAsync(id);
        (await RunWorkerOnceAsync(api)).Single().Outcome.ShouldBe(FinalisationOutcome.Completed);   // finds its own files from the first attempt and accepts them
        detail = (await admin.GetFromJsonAsync<DetailDto>($"/api/v1/documents/{id}", Json, Ct))!;
        detail.Status.ShouldBe("Completed");
        detail.Versions.Single().Files.Count(f => f.Role == "FinalPdf").ShouldBe(1);
    }

    [Fact]
    public async Task A_different_file_already_at_the_final_location_is_never_replaced_or_accepted()
    {
        var id = await SignedAsync("Finalise foreign file");
        var real = api.Services.GetRequiredService<IFileStore>();
        // First attempt stores a file with different content at the final PDF location, then dies.
        (await RunWorkerOnceAsync(api, new FaultyStore(real, corrupt: (key, bytes) => key.EndsWith(".pdf") ? [.. bytes, 0x0A] : null, failAfterWrites: 1))).Single().Outcome.ShouldBe(FinalisationOutcome.Failed);
        await MakeDueAsync(id);
        var retry = (await RunWorkerOnceAsync(api)).Single();
        retry.Outcome.ShouldBe(FinalisationOutcome.Failed);
        retry.Error!.ShouldContain("refusing to replace");
        (await (await api.ClientAsAsync("fin-admin")).GetFromJsonAsync<DetailDto>($"/api/v1/documents/{id}", Json, Ct))!.Status.ShouldBe("Finalising");
        (await JobAsync(id)).Attempts.ShouldBe(2);
    }

    [Fact]
    public async Task A_missing_or_altered_original_file_never_produces_a_completed_record()
    {
        var id = await SignedAsync("Finalise missing original");
        string key;
        await using (var db = BplDocsDbContext.Create(api.ConnectionString))
            key = await db.FileArtifacts.Where(f => f.Role == FileRole.BasePdf && db.DocumentVersions.Any(v => v.Id == f.VersionId && v.DocumentId == id)).Select(f => f.StorageKey).SingleAsync(Ct);
        var path = Path.Combine(api.StorageRoot, key);
        var original = await File.ReadAllBytesAsync(path, Ct);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        await File.WriteAllBytesAsync(path, [.. original, 0x0A], Ct);            // altered on disk
        (await RunWorkerOnceAsync(api)).Single().Error!.ShouldContain("does not match its recorded fingerprint");
        File.Delete(path);                                                       // gone
        await MakeDueAsync(id);
        (await RunWorkerOnceAsync(api)).Single().Outcome.ShouldBe(FinalisationOutcome.Failed);
        (await (await api.ClientAsAsync("fin-admin")).GetFromJsonAsync<DetailDto>($"/api/v1/documents/{id}", Json, Ct))!.Status.ShouldBe("Finalising");
    }

    [Fact]
    public async Task Adding_a_signer_after_completion_needs_an_explicit_new_revision_and_leaves_the_first_completion_as_it_was()
    {
        var id = await SignedAsync("Finalise gate 3");
        await RunWorkerOnceAsync(api);
        var admin = await api.ClientAsAsync("fin-admin");
        var before = (await admin.GetFromJsonAsync<DetailDto>($"/api/v1/documents/{id}", Json, Ct))!;
        before.Status.ShouldBe("Completed");
        var firstFinal = before.Versions.Single().Files.Single(f => f.Role == "FinalPdf");
        var firstRoute = (await GetRoute(admin, id)).History.Single();

        // the ordinary ways of changing the route are closed
        await admin.PostAsJsonAsync($"/api/v1/documents/{id}/route/assignments", new { userId = await U("md"), expectedVersion = firstRoute.ConcurrencyToken }, Ct)
            .ShouldBeProblem(HttpStatusCode.Conflict, "new_revision_required");
        await PutRoute(api, admin, id, "Ordered", [["md"]]).ShouldBeProblem(HttpStatusCode.Conflict, "invalid_state");
        await AddVersion(admin, id, "v2").ShouldBeProblem(HttpStatusCode.Conflict, "invalid_state");
        await Sign(await api.ClientAsAsync("employee"), id).ShouldBeProblem(HttpStatusCode.Conflict, "invalid_state");

        // explicit new revision
        await Post(await api.ClientAsAsync("creator"), id, "route/revisions", new { signers = new[] { new { userId = await U("md") } } }).ShouldBeProblem(HttpStatusCode.Forbidden, "forbidden");
        await Post(admin, id, "route/revisions", new { signers = Array.Empty<object>() }).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "route_empty");
        await Post(admin, id, "route/revisions", new { signers = new[] { new { userId = await U("employee") } } }).ShouldBeProblem(HttpStatusCode.Conflict, "duplicate");   // already signed this version
        (await Post(admin, id, "route/revisions", new { signers = new[] { new { userId = await U("md") } } })).StatusCode.ShouldBe(HttpStatusCode.OK);

        var route = await GetRoute(admin, id);
        route.Status.ShouldBe("InProgress");
        route.Current!.Number.ShouldBe(2); route.Current.VersionNumber.ShouldBe(1);
        var unchanged = route.History.Single();
        unchanged.Id.ShouldBe(firstRoute.Id); unchanged.ClosedReason.ShouldBe("completed");
        unchanged.All.Select(a => (a.DisplayName, a.Status, a.SignedAt)).ShouldBe(firstRoute.All.Select(a => (a.DisplayName, a.Status, a.SignedAt)));

        await PlaceAllFields(admin, id);
        (await SignOk(api, "md", id)).Status.ShouldBe("Finalising");
        (await RunWorkerOnceAsync(api)).ShouldContain(r => r.Outcome == FinalisationOutcome.Completed);

        var after = (await admin.GetFromJsonAsync<DetailDto>($"/api/v1/documents/{id}", Json, Ct))!;
        after.Status.ShouldBe("Completed");
        var finals = after.Versions.Single().Files.Where(f => f.Role == "FinalPdf").ToList();
        finals.Count.ShouldBe(2);
        finals.ShouldContain(f => f.Id == firstFinal.Id && f.Sha256 == firstFinal.Sha256);       // the earlier final PDF is still there, unchanged
        var newest = finals.Single(f => f.Id != firstFinal.Id);
        using var doc = PdfDocument.Open(await admin.GetByteArrayAsync($"/api/v1/documents/{id}/files/{newest.Id}", Ct));
        var page = doc.GetPage(3).Text;
        page.ShouldContain("1. Krit W."); page.ShouldContain("2. Wipa K. (VP)"); page.ShouldContain("3. Prasert W. (MD)");
        (await EvidenceAsync(admin, id)).ChainIntact.ShouldBeTrue();
    }

    [Fact]
    public async Task Tampered_signature_records_stop_finalisation()
    {
        var id = await SignedAsync("Finalise tampered");
        await using (var db = BplDocsDbContext.Create(api.ConnectionString))
        {
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE signature_evidence DISABLE TRIGGER signature_evidence_no_update_delete", Ct);
            await db.Database.ExecuteSqlAsync($"UPDATE signature_evidence SET auth_method = 'forged' WHERE document_id = {id}", Ct);
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE signature_evidence ENABLE TRIGGER signature_evidence_no_update_delete", Ct);
        }
        var result = (await RunWorkerOnceAsync(api)).Single(r => r.Outcome == FinalisationOutcome.Failed);
        result.Error!.ShouldContain("intact chain");
        (await (await api.ClientAsAsync("fin-admin")).GetFromJsonAsync<DetailDto>($"/api/v1/documents/{id}", Json, Ct))!.Status.ShouldBe("Finalising");
    }
}
