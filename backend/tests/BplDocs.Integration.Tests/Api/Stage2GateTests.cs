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
using static BplDocs.Integration.Tests.Api.SignedScanApiTests;

namespace BplDocs.Integration.Tests.Api;

/// Handoff §10 Stage 2 gate, end to end through the API:
/// 1 upload alone never verifies; 2 a failed verification returns for correction; 3 imports keep unknown signing dates
/// distinct from the known upload date; 4 the final record keeps the original PDF, every signed scan, every verification and the history.
public class Stage2GateTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly string[] Checks = ["all_pages_present", "matches_registered_original", "legible", "no_unexplained_changes"];

    private static async Task<HttpResponseMessage> Verify(HttpClient c, Guid id, bool pass, string? reason = null)
    {
        var view = await c.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{id}/physical", Ct);
        var token = (await c.GetFromJsonAsync<Detail>($"/api/v1/documents/{id}", Ct))!.ConcurrencyToken;
        return await c.PostAsJsonAsync($"/api/v1/documents/{id}/verifications", new
        {
            submissionId = view.GetProperty("submissions").EnumerateArray().Last().GetProperty("id").GetGuid(),
            checks = Checks.ToDictionary(k => k, _ => pass),
            signatories = view.GetProperty("expectedSignatories").EnumerateArray().Select(s => new { expectedSignatoryId = s.GetProperty("id").GetGuid(), present = pass }),
            custodian = "Nok T.", location = "Finance cabinet 2", outcome = pass ? "Verified" : "Returned", reason, expectedVersion = token,
        }, Ct);
    }

    [Fact]
    public async Task Stage2_gate()
    {
        var id = await PaperDocAsync(api, "Stage 2 gate contract");
        var uploader = await api.ClientAsAsync("fin-admin");
        var checker = await api.ClientAsAsync("fin-admin-2");

        // Gate 1: upload alone never marks the document verified or complete.
        (await SubmitScan(uploader, id, TestPdfs.WithText("first scan"), "gate-1")).StatusCode.ShouldBe(HttpStatusCode.Created);
        var d = (await uploader.GetFromJsonAsync<Detail>($"/api/v1/documents/{id}", Ct))!;
        d.Status.ShouldBe("AwaitingVerification"); d.VerificationState.ShouldBe("None");
        (await Verify(uploader, id, pass: true)).StatusCode.ShouldBe(HttpStatusCode.Conflict);   // nor can the uploader self-verify while a second checker exists

        // Gate 2: a failed verification returns the document for correction.
        (await Verify(checker, id, pass: false, reason: "Second signature missing")).StatusCode.ShouldBe(HttpStatusCode.OK);
        d = (await checker.GetFromJsonAsync<Detail>($"/api/v1/documents/{id}", Ct))!;
        d.Status.ShouldBe("ReturnedForCorrection"); d.VerificationState.ShouldBe("None");

        (await SubmitScan(uploader, id, TestPdfs.WithText("corrected scan"), "gate-2")).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await Verify(checker, id, pass: true)).StatusCode.ShouldBe(HttpStatusCode.OK);
        d = (await checker.GetFromJsonAsync<Detail>($"/api/v1/documents/{id}", Ct))!;
        d.Status.ShouldBe("Completed"); d.VerificationState.ShouldBe("Verified");

        // Gate 4: the final record keeps the original PDF, every signed scan, every verification and the history.
        await using (var db = BplDocsDbContext.Create(api.ConnectionString))
        {
            var files = await db.FileArtifacts.AsNoTracking().Where(f => db.DocumentVersions.Any(v => v.Id == f.VersionId && v.DocumentId == id)).ToListAsync(Ct);
            files.Count(f => f.Role == FileRole.BasePdf).ShouldBe(1);
            files.Count(f => f.Role == FileRole.SignedScan).ShouldBe(2);
            (await db.PhysicalVerifications.CountAsync(v => v.DocumentId == id, Ct)).ShouldBe(2);
            var events = await db.AuditEvents.AsNoTracking().Where(e => e.DocumentId == id).Select(e => e.EventType).ToListAsync(Ct);
            events.ShouldContain("document.registered"); events.ShouldContain("document.confirmed");
            events.Count(e => e == "physical.scan_submitted").ShouldBe(2);
            events.ShouldContain("physical.returned"); events.ShouldContain("physical.verified");
        }
        foreach (var f in (await checker.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{id}", Ct)).GetProperty("versions")[0].GetProperty("files").EnumerateArray())
            (await checker.GetAsync($"/api/v1/documents/{id}/files/{f.GetProperty("id").GetGuid()}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        // Gate 3: an imported record keeps an unknown signing date distinct from its known upload date.
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var meta = new
        {
            title = "Gate import", departmentId = fin, typeId = memo, documentDate = (string?)null, documentDateUnknown = true, classification = "Confidential",
            signatureMethod = "AlreadySigned", provenance = "Imported", tags = new[] { "archive" },
            importFacts = new { signatoriesUnknown = true, statedSignatories = Array.Empty<string>(), signingDate = (string?)null, signingDateUnknown = true, custodian = "Records room", location = "Box 4" },
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/documents") { Content = Form(TestPdfs.WithText("gate import"), meta) };
        req.Headers.Add("Idempotency-Key", "gate-import");
        var imported = (await (await creator.SendAsync(req, Ct)).Content.ReadFromJsonAsync<Created>(Ct))!.Id;
        var detail = await creator.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{imported}", Ct);
        detail.GetProperty("createdAt").ValueKind.ShouldBe(JsonValueKind.String);   // known: when the system received it
        var facts = (await creator.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{imported}/physical", Ct)).GetProperty("importFacts");
        facts.GetProperty("signingDate").ValueKind.ShouldBe(JsonValueKind.Null);     // unknown stays unknown
        facts.GetProperty("signingDateUnknown").GetBoolean().ShouldBeTrue();
    }
}
