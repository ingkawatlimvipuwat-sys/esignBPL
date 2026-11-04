using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Shouldly;
using static BplDocs.Integration.Tests.Api.DocumentApiTests;

namespace BplDocs.Integration.Tests.Api;

/// Stage 2 task 6: uploading the signed scan. Upload alone never verifies or completes (gate 1).
public class SignedScanApiTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    internal sealed record Detail(uint ConcurrencyToken, string Status, string VerificationState);

    /// A memo released for paper signing (AwaitingSignatures) with one outside signer.
    internal static async Task<Guid> PaperDocAsync(ApiFactory api, string title)
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var id = (await RegisterOkAsync(creator, fin, memo, TestPdfs.WithText(title), title)).Id;
        (await PhysicalApiTests.AddSigner(creator, id, new { externalName = "Somchai P.", externalOrganisation = "Acme" })).EnsureSuccessStatusCode();
        var admin = await api.ClientAsAsync("fin-admin");
        var token = (await admin.GetFromJsonAsync<Detail>($"/api/v1/documents/{id}", Ct))!.ConcurrencyToken;
        (await admin.PostAsJsonAsync($"/api/v1/documents/{id}/confirm", new { classification = "Confidential", signatureMethod = "Physical", expectedVersion = token }, Ct))
            .EnsureSuccessStatusCode();
        return id;
    }

    internal static async Task<HttpResponseMessage> SubmitScan(HttpClient c, Guid id, byte[] pdf, string key, uint? expectedVersion = null)
    {
        var token = expectedVersion ?? (await c.GetFromJsonAsync<Detail>($"/api/v1/documents/{id}", Ct))!.ConcurrencyToken;
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(pdf); file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", "signed-scan.pdf");
        form.Add(new StringContent(token.ToString()), "expectedVersion");
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/documents/{id}/signed-scans") { Content = form };
        req.Headers.Add("Idempotency-Key", key);
        return await c.SendAsync(req, Ct);
    }

    private static async Task<string> TypeOf(HttpResponseMessage r)
    {
        using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync(Ct));
        return d.RootElement.TryGetProperty("type", out var t) ? t.GetString()! : "";
    }

    [Fact]
    public async Task Upload_moves_to_waiting_for_verification_and_never_verifies()
    {
        var id = await PaperDocAsync(api, "Scan 1");
        var admin = await api.ClientAsAsync("fin-admin");
        var r = await SubmitScan(admin, id, TestPdfs.WithText("signed scan 1"), "scan-1");
        r.StatusCode.ShouldBe(HttpStatusCode.Created, await r.Content.ReadAsStringAsync(Ct));
        var submissionId = (await r.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("submissionId").GetGuid();

        var d = (await admin.GetFromJsonAsync<Detail>($"/api/v1/documents/{id}", Ct))!;
        d.Status.ShouldBe("AwaitingVerification");
        d.VerificationState.ShouldBe("None");   // gate 1: upload alone never verifies or completes

        await using var db = BplDocsDbContext.Create(api.ConnectionString);
        var sub = await db.PhysicalSubmissions.AsNoTracking().SingleAsync(s => s.Id == submissionId, Ct);
        var file = await db.FileArtifacts.AsNoTracking().SingleAsync(f => f.Id == sub.ScanFileId, Ct);
        file.Role.ShouldBe(FileRole.SignedScan);
        file.VersionId.ShouldBe(sub.VersionId);
        var version = await db.DocumentVersions.AsNoTracking().SingleAsync(v => v.Id == sub.VersionId, Ct);
        var basePdf = await db.FileArtifacts.AsNoTracking().SingleAsync(f => f.VersionId == version.Id && f.Role == FileRole.BasePdf, Ct);
        version.ManifestSha256.ShouldBe(BplDocs.Infrastructure.Uploads.ManifestHasher.Compute([(FileRole.BasePdf, basePdf.Sha256!)]));   // I4: the scan is outside the manifest
        (await db.AuditEvents.CountAsync(e => e.DocumentId == id && e.EventType == "physical.scan_submitted", Ct)).ShouldBe(1);
    }

    [Fact]
    public async Task Retry_with_the_same_key_creates_nothing_new()
    {
        var id = await PaperDocAsync(api, "Scan retry");
        var admin = await api.ClientAsAsync("fin-admin");
        var pdf = TestPdfs.WithText("retry scan");
        var token = (await admin.GetFromJsonAsync<Detail>($"/api/v1/documents/{id}", Ct))!.ConcurrencyToken;
        var first = await SubmitScan(admin, id, pdf, "scan-retry", token);
        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        var again = await SubmitScan(admin, id, pdf, "scan-retry", token);
        again.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await again.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("submissionId").GetGuid()
            .ShouldBe((await first.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("submissionId").GetGuid());
        var reused = await SubmitScan(admin, id, TestPdfs.WithText("different"), "scan-retry");
        reused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        await using var db = BplDocsDbContext.Create(api.ConnectionString);
        (await db.PhysicalSubmissions.CountAsync(s => s.DocumentId == id, Ct)).ShouldBe(1);
    }

    [Fact]
    public async Task Wrong_state_stale_token_and_bad_files_change_nothing()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var draft = (await RegisterOkAsync(creator, fin, memo, TestPdfs.WithText("draft"), "Scan draft")).Id;
        var admin = await api.ClientAsAsync("fin-admin");
        var r = await SubmitScan(admin, draft, TestPdfs.WithText("x"), "scan-draft");
        r.StatusCode.ShouldBe(HttpStatusCode.Conflict); (await TypeOf(r)).ShouldBe("invalid_state");

        var id = await PaperDocAsync(api, "Scan bad");
        var token = (await admin.GetFromJsonAsync<Detail>($"/api/v1/documents/{id}", Ct))!.ConcurrencyToken;
        var stale = await SubmitScan(admin, id, TestPdfs.WithText("stale"), "scan-stale", token + 1);
        stale.StatusCode.ShouldBe(HttpStatusCode.Conflict); (await TypeOf(stale)).ShouldBe("concurrency");
        var eicar = await SubmitScan(admin, id, TestPdfs.Eicar, "scan-eicar");
        eicar.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        var notPdf = await SubmitScan(admin, id, TestPdfs.NotAPdf, "scan-text");
        notPdf.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await admin.GetFromJsonAsync<Detail>($"/api/v1/documents/{id}", Ct))!.Status.ShouldBe("AwaitingSignatures");

        (await SubmitScan(admin, id, TestPdfs.WithText("ok"), "scan-ok")).StatusCode.ShouldBe(HttpStatusCode.Created);
        var second = await SubmitScan(admin, id, TestPdfs.WithText("again"), "scan-second");
        second.StatusCode.ShouldBe(HttpStatusCode.Conflict); (await TypeOf(second)).ShouldBe("invalid_state");   // already waiting for verification
    }

    [Fact]
    public async Task Only_paper_admins_may_upload_and_the_scan_follows_view_rules()
    {
        var id = await PaperDocAsync(api, "Scan rights");
        foreach (var who in new[] { "creator", "vp", "md" })
            (await SubmitScan(await api.ClientAsAsync(who), id, TestPdfs.WithText(who), "scan-" + who)).StatusCode.ShouldBe(HttpStatusCode.Forbidden, who);
        (await SubmitScan(await api.ClientAsAsync("legal-employee"), id, TestPdfs.WithText("l"), "scan-l", 0)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var admin = await api.ClientAsAsync("fin-admin");
        var sub = (await (await SubmitScan(admin, id, TestPdfs.WithText("rights scan"), "scan-rights")).Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("scanFileId").GetGuid();
        (await (await api.ClientAsAsync("md")).GetAsync($"/api/v1/documents/{id}/files/{sub}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await (await api.ClientAsAsync("legal-employee")).GetAsync($"/api/v1/documents/{id}/files/{sub}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task New_content_version_sends_the_document_back_to_waiting_for_signatures()
    {
        var id = await PaperDocAsync(api, "Scan new version");
        var admin = await api.ClientAsAsync("fin-admin");
        (await SubmitScan(admin, id, TestPdfs.WithText("v1 scan"), "scan-nv")).StatusCode.ShouldBe(HttpStatusCode.Created);
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(TestPdfs.WithText("v2 content")); file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", "v2.pdf");
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/documents/{id}/versions") { Content = form };
        req.Headers.Add("Idempotency-Key", "nv-2");
        (await admin.SendAsync(req, Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await admin.GetFromJsonAsync<Detail>($"/api/v1/documents/{id}", Ct))!.Status.ShouldBe("AwaitingSignatures");
    }
}
