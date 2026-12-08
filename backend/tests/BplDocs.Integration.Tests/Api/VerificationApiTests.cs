using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Shouldly;
using static BplDocs.Integration.Tests.Api.DocumentApiTests;
using static BplDocs.Integration.Tests.Api.SignedScanApiTests;

namespace BplDocs.Integration.Tests.Api;

/// Stage 2 task 8: verifying a signed scan. Gate 2 (failed check returns for correction) and gate 4 (every attempt kept).
public class VerificationApiTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly string[] Checks = ["all_pages_present", "matches_registered_original", "legible", "no_unexplained_changes"];

    private sealed record PhysicalView(List<SignerRow> ExpectedSignatories, List<SubmissionRow> Submissions, List<VerificationRow> Verifications,
        List<CustodyRow> Custody, bool CanSubmit, bool CanVerify, string? VerifyBlockedReason);
    private sealed record SignerRow(Guid Id, string DisplayName);
    private sealed record SubmissionRow(Guid Id, Guid ScanFileId, int VersionNumber, string SubmittedByDisplayName, DateTimeOffset SubmittedAt);
    private sealed record VerificationRow(Guid Id, Guid? SubmissionId, string CheckerDisplayName, string Outcome, string? Reason, bool VerifiedByUploader,
        List<SignatoryAnswer> Signatories, Dictionary<string, bool> Checks);
    private sealed record SignatoryAnswer(Guid ExpectedSignatoryId, string DisplayName, bool Present, DateOnly? StatedDate);
    private sealed record CustodyRow(string Custodian, string Location, string Source);

    private static Task<PhysicalView?> ViewAsync(HttpClient c, Guid id) => c.GetFromJsonAsync<PhysicalView>($"/api/v1/documents/{id}/physical", Ct);

    private static async Task<HttpResponseMessage> Verify(HttpClient c, Guid id, string outcome, bool allTicked = true, bool allPresent = true,
        string? reason = null, DateOnly? statedDate = null, string? custodian = "Nok T.", string? location = "Finance cabinet 2")
    {
        var view = (await ViewAsync(c, id))!;
        var token = (await c.GetFromJsonAsync<Detail>($"/api/v1/documents/{id}", Ct))!.ConcurrencyToken;
        var checks = Checks.ToDictionary(k => k, k => allTicked || k != "legible");
        var signatories = view.ExpectedSignatories.Select((s, i) => new { expectedSignatoryId = s.Id, present = allPresent || i > 0, statedDate }).ToList();
        return await c.PostAsJsonAsync($"/api/v1/documents/{id}/verifications", new
        {
            submissionId = view.Submissions.LastOrDefault()?.Id, checks, signatories, custodian, location, outcome, reason, expectedVersion = token,
        }, Ct);
    }

    private static async Task<string> TypeOf(HttpResponseMessage r)
    {
        using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync(Ct));
        return d.RootElement.TryGetProperty("type", out var t) ? t.GetString()! : "";
    }

    private async Task<Guid> ScannedAsync(string title)
    {
        var id = await PaperDocAsync(api, title);
        (await SubmitScan(await api.ClientAsAsync("fin-admin"), id, TestPdfs.WithText(title + " scan"), "k-" + Guid.NewGuid().ToString("N"))).EnsureSuccessStatusCode();
        return id;
    }

    [Fact]
    public async Task Second_admin_verifies_when_everything_passes_and_custody_is_recorded()
    {
        var id = await ScannedAsync("Verify pass");
        var checker = await api.ClientAsAsync("fin-admin-2");
        var r = await Verify(checker, id, "Verified", statedDate: new DateOnly(2026, 11, 2));
        r.StatusCode.ShouldBe(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));

        var d = (await checker.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{id}", Ct));
        d.GetProperty("status").GetString().ShouldBe("Completed");
        d.GetProperty("verificationState").GetString().ShouldBe("Verified");
        d.GetProperty("currentPaperLocation").GetString().ShouldBe("Finance cabinet 2");

        var view = (await ViewAsync(await api.ClientAsAsync("creator"), id))!;   // the creator sees the full record
        var v = view.Verifications.Single();
        v.Outcome.ShouldBe("Verified"); v.CheckerDisplayName.ShouldBe("Mai P."); v.VerifiedByUploader.ShouldBeFalse();
        v.Signatories.Single().StatedDate.ShouldBe(new DateOnly(2026, 11, 2));
        v.Checks.Values.ShouldAllBe(x => x);
        view.Custody.Single().Source.ShouldBe("Verification");
        view.CanVerify.ShouldBeFalse();
        // A completed paper record refuses new content versions.
        var admin = await api.ClientAsAsync("fin-admin");
        var form = new MultipartFormDataContent { { new ByteArrayContent(TestPdfs.WithText("v2")), "file", "v2.pdf" } };
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/documents/{id}/versions") { Content = form };
        req.Headers.Add("Idempotency-Key", "after-complete");
        (await TypeOf(await admin.SendAsync(req, Ct))).ShouldBe("invalid_state");
    }

    [Fact]
    public async Task Failed_checks_block_verified_and_returning_needs_a_reason()
    {
        var id = await ScannedAsync("Verify blocked");
        var checker = await api.ClientAsAsync("fin-admin-2");
        var unticked = await Verify(checker, id, "Verified", allTicked: false);
        unticked.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity); (await TypeOf(unticked)).ShouldBe("incomplete_checks");
        (await TypeOf(await Verify(checker, id, "Verified", allPresent: false))).ShouldBe("incomplete_checks");
        (await TypeOf(await Verify(checker, id, "Verified", custodian: null))).ShouldBe("custody_required");
        (await TypeOf(await Verify(checker, id, "Verified", statedDate: DateOnly.FromDateTime(DateTime.UtcNow).AddDays(3)))).ShouldBe("stated_date_in_future");
        (await TypeOf(await Verify(checker, id, "Returned", allPresent: false))).ShouldBe("reason_required");
        (await checker.GetFromJsonAsync<Detail>($"/api/v1/documents/{id}", Ct))!.Status.ShouldBe("AwaitingVerification");
    }

    [Fact]
    public async Task Return_then_correct_then_verify_keeps_every_scan_and_attempt()
    {
        var id = await ScannedAsync("Verify cycle");
        var checker = await api.ClientAsAsync("fin-admin-2");
        var returned = await Verify(checker, id, "Returned", allPresent: false, reason: "Signature on page 2 missing");
        returned.StatusCode.ShouldBe(HttpStatusCode.OK);
        var d = (await checker.GetFromJsonAsync<Detail>($"/api/v1/documents/{id}", Ct))!;
        d.Status.ShouldBe("ReturnedForCorrection");   // gate 2
        d.VerificationState.ShouldBe("None");

        var admin = await api.ClientAsAsync("fin-admin");
        (await SubmitScan(admin, id, TestPdfs.WithText("corrected scan"), "k-corrected")).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await Verify(checker, id, "Verified")).StatusCode.ShouldBe(HttpStatusCode.OK);

        var view = (await ViewAsync(checker, id))!;
        view.Submissions.Count.ShouldBe(2);           // gate 4: both scans kept
        view.Verifications.Select(v => v.Outcome).ShouldBe(["Returned", "Verified"]);
        view.Verifications[0].Reason.ShouldBe("Signature on page 2 missing");
        view.Verifications[0].SubmissionId.ShouldBe(view.Submissions[0].Id);
        view.Verifications[1].SubmissionId.ShouldBe(view.Submissions[1].Id);
        var history = await (await api.ClientAsAsync("creator")).GetStringAsync($"/api/v1/documents/{id}/activity", Ct);
        history.ShouldContain("physical.returned"); history.ShouldContain("Signature on page 2 missing"); history.ShouldContain("physical.verified");
    }

    [Fact]
    public async Task Stale_submission_and_stale_token_are_refused()
    {
        var id = await ScannedAsync("Verify stale");
        var checker = await api.ClientAsAsync("fin-admin-2");
        var view = (await ViewAsync(checker, id))!;
        var token = (await checker.GetFromJsonAsync<Detail>($"/api/v1/documents/{id}", Ct))!.ConcurrencyToken;
        object Body(Guid? sub, uint t) => new
        {
            submissionId = sub, checks = Checks.ToDictionary(k => k, _ => true),
            signatories = view.ExpectedSignatories.Select(s => new { expectedSignatoryId = s.Id, present = true, statedDate = (DateOnly?)null }),
            custodian = "Nok", location = "Cabinet", outcome = "Verified", expectedVersion = t,
        };
        var other = await checker.PostAsJsonAsync($"/api/v1/documents/{id}/verifications", Body(Guid.NewGuid(), token), Ct);
        other.StatusCode.ShouldBe(HttpStatusCode.Conflict); (await TypeOf(other)).ShouldBe("stale_submission");
        var stale = await checker.PostAsJsonAsync($"/api/v1/documents/{id}/verifications", Body(view.Submissions.Single().Id, token + 1), Ct);
        stale.StatusCode.ShouldBe(HttpStatusCode.Conflict); (await TypeOf(stale)).ShouldBe("concurrency");
    }

    [Fact]
    public async Task Uploader_cannot_verify_when_another_checker_exists()
    {
        var id = await ScannedAsync("Verify same person");
        var uploader = await api.ClientAsAsync("fin-admin");
        var view = (await ViewAsync(uploader, id))!;
        view.CanVerify.ShouldBeFalse(); view.VerifyBlockedReason.ShouldBe("second_checker_required");
        var r = await Verify(uploader, id, "Verified");
        r.StatusCode.ShouldBe(HttpStatusCode.Conflict); (await TypeOf(r)).ShouldBe("second_checker_required");
        // ...but the uploader may still return it for correction.
        (await Verify(uploader, id, "Returned", reason: "Wrong scan uploaded")).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Sole_eligible_checker_may_verify_their_own_upload_and_it_is_flagged()
    {
        // Legal has no department admin: the records administrator (granted access) is the only eligible checker.
        var legal = await api.ClientAsAsync("legal-employee");
        var (_, leg, memo) = await LookupsAsync(legal);
        var id = (await RegisterOkAsync(legal, leg, memo, TestPdfs.WithText("legal paper"), "Legal paper")).Id;
        (await PhysicalApiTests.AddSigner(legal, id, new { externalName = "Counterparty" })).EnsureSuccessStatusCode();
        var md = await api.ClientAsAsync("md");
        var token = (await md.GetFromJsonAsync<Detail>($"/api/v1/documents/{id}", Ct))!.ConcurrencyToken;
        (await md.PostAsJsonAsync($"/api/v1/documents/{id}/confirm", new { classification = "Confidential", signatureMethod = "Physical", expectedVersion = token }, Ct)).EnsureSuccessStatusCode();
        var recordsId = (await api.CreateClient().GetFromJsonAsync<List<ApiFactory.DevUser>>("/api/v1/dev/users", Ct))!.Single(u => u.Key == "records").Id;
        (await md.PostAsJsonAsync($"/api/v1/documents/{id}/access", new { principalKind = "User", principalId = recordsId, effect = "Grant", reason = "file paper" }, Ct)).EnsureSuccessStatusCode();

        var records = await api.ClientAsAsync("records");
        (await SubmitScan(records, id, TestPdfs.WithText("legal scan"), "k-legal")).EnsureSuccessStatusCode();
        (await ViewAsync(records, id))!.CanVerify.ShouldBeTrue();
        (await Verify(records, id, "Verified")).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await ViewAsync(records, id))!.Verifications.Single().VerifiedByUploader.ShouldBeTrue();
    }

    [Fact]
    public async Task Non_checkers_cannot_verify_and_non_viewers_get_404()
    {
        var id = await ScannedAsync("Verify rights");
        foreach (var who in new[] { "creator", "vp", "md" })
            (await Verify(await api.ClientAsAsync(who), id, "Verified")).StatusCode.ShouldBe(HttpStatusCode.Forbidden, who);
        var outsider = await api.ClientAsAsync("legal-employee");
        (await outsider.GetAsync($"/api/v1/documents/{id}/physical", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await outsider.PostAsJsonAsync($"/api/v1/documents/{id}/verifications", new { outcome = "Verified" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Custody_can_be_updated_later_and_history_is_kept()
    {
        var id = await ScannedAsync("Custody move");
        (await Verify(await api.ClientAsAsync("fin-admin-2"), id, "Verified")).EnsureSuccessStatusCode();
        var admin = await api.ClientAsAsync("fin-admin");
        (await admin.PostAsJsonAsync($"/api/v1/documents/{id}/custody", new { custodian = "Records room", location = "Archive box 7" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await admin.PostAsJsonAsync($"/api/v1/documents/{id}/custody", new { custodian = "", location = "x" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await (await api.ClientAsAsync("creator")).PostAsJsonAsync($"/api/v1/documents/{id}/custody", new { custodian = "me", location = "desk" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var view = (await ViewAsync(admin, id))!;
        view.Custody.Select(c => c.Location).ShouldBe(["Finance cabinet 2", "Archive box 7"]);
        await using var db = BplDocsDbContext.Create(api.ConnectionString);
        (await db.Documents.AsNoTracking().SingleAsync(d => d.Id == id, Ct)).CurrentPaperLocation.ShouldBe("Archive box 7");
    }
}
