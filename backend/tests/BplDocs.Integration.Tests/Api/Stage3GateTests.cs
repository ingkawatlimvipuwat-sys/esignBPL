using System.Net;
using System.Net.Http.Json;
using BplDocs.Infrastructure.Signing;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;
using static BplDocs.Integration.Tests.Api.RouteKit;

namespace BplDocs.Integration.Tests.Api;

/// Stage 3 gate (handoff §10; plan 2026-11-04-stage-3-electronic.md). One test per gate, each a short end-to-end story
/// through the HTTP API against PostgreSQL. Gate 7 (real devices and VPN) is the manual checklist in
/// docs/operations/DEVICE-TEST-CHECKLIST.md and cannot be automated here.
public class Stage3GateTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Gate_1_two_signers_of_one_stage_signing_at_the_same_moment_are_both_recorded()
    {
        var id = await StartedAsync(api, "Gate 1", "Ordered", [["employee"], ["vp", "md"]]);
        await SignOk(api, "employee", id);
        var vp = await api.ClientAsAsync("vp"); var md = await api.ClientAsAsync("md");
        var both = await Task.WhenAll(Task.Run(() => Sign(vp, id), Ct), Task.Run(() => Sign(md, id), Ct));
        both.ShouldAllBe(r => r.StatusCode == HttpStatusCode.Created);
        var evidence = await EvidenceAsync(vp, id);
        evidence.Items.Select(e => e.SignerDisplayName).ShouldBe(["Krit W.", "Wipa K. (VP)", "Prasert W. (MD)"], ignoreOrder: true);
        evidence.ChainIntact.ShouldBeTrue();                                    // neither overwrote the other; one unbroken chain
        (await GetRoute(vp, id)).Status.ShouldBe("Finalising");
    }

    [Fact]
    public async Task Gate_2_the_md_sees_everything_but_cannot_sign_an_assignment_that_is_not_released()
    {
        var id = await StartedAsync(api, "Gate 2", "Ordered", [["employee"], ["md"]]);
        var md = await api.ClientAsAsync("md");
        (await md.GetAsync($"/api/v1/documents/{id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        await Sign(md, id).ShouldBeProblem(HttpStatusCode.Conflict, "not_released");
        // nor can an MD who is not on the route at all sign someone else's released place
        var other = await StartedAsync(api, "Gate 2b", "Ordered", [["employee"]]);
        var place = (await GetRoute(await api.ClientAsAsync("employee"), other)).MyAssignment!.Id;
        await Sign(md, other, change: b => { b["assignmentId"] = place; return b; }).ShouldBeProblem(HttpStatusCode.Forbidden, "forbidden");
        (await EvidenceAsync(md, id)).Items.ShouldBeEmpty();
        (await EvidenceAsync(md, other)).Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task Gate_3_a_signer_added_after_completion_needs_a_new_revision_and_the_completed_record_is_untouched()
    {
        var id = await StartedAsync(api, "Gate 3", "Ordered", [["employee"]]);
        await SignOk(api, "employee", id);
        (await FinalisationTests.RunWorkerOnceAsync(api)).ShouldContain(r => r.Outcome == FinalisationOutcome.Completed);
        var admin = await api.ClientAsAsync("fin-admin");
        var before = (await admin.GetFromJsonAsync<FinalisationTests.DetailDto>($"/api/v1/documents/{id}", Json, Ct))!;
        before.Status.ShouldBe("Completed");
        var final = before.Versions.Single().Files.Single(f => f.Role == "FinalPdf");
        var completed = (await GetRoute(admin, id)).History.Single();

        await admin.PostAsJsonAsync($"/api/v1/documents/{id}/route/assignments", new { userId = await UserAsync(api, "vp"), expectedVersion = completed.ConcurrencyToken }, Ct)
            .ShouldBeProblem(HttpStatusCode.Conflict, "new_revision_required");                          // no silent change
        (await Post(admin, id, "route/revisions", new { signers = new[] { new { userId = await UserAsync(api, "vp") } } })).StatusCode.ShouldBe(HttpStatusCode.OK);

        var after = await GetRoute(admin, id);
        after.Current!.Number.ShouldBe(2);
        var same = after.History.Single();
        (same.Id, same.ClosedReason, same.ConcurrencyToken).ShouldBe((completed.Id, "completed", completed.ConcurrencyToken));   // the old route row was not written again
        var files = (await admin.GetFromJsonAsync<FinalisationTests.DetailDto>($"/api/v1/documents/{id}", Json, Ct))!.Versions.Single().Files;
        files.Single(f => f.Role == "FinalPdf").ShouldBe(final);                                         // same file, same fingerprint
    }

    [Fact]
    public async Task Gate_4_a_signer_whose_page_is_out_of_date_signs_nothing()
    {
        var id = await StartedAsync(api, "Gate 4", "Ordered", [["employee"]]);
        var signer = await api.ClientAsAsync("employee");
        await Reauth(signer);
        var seen = await GetRoute(signer, id);                                   // what the signer is looking at
        var admin = await api.ClientAsAsync("fin-admin");
        (await Post(admin, id, "return", new { reason = "wrong figure" })).EnsureSuccessStatusCode();
        (await AddVersion(admin, id, "corrected p1", "corrected p2")).StatusCode.ShouldBe(HttpStatusCode.Created);
        await PlaceAllFields(admin, id);                                         // the new version is now open for signing

        await SendSign(signer, id, new { assignmentId = seen.MyAssignment!.Id, versionId = seen.Current!.VersionId, revisionId = seen.Current.Id,
            manifestSha256 = seen.Current.ManifestSha256, strokes = Strokes(), intentConfirmed = true, intentLanguage = "en" }).ShouldBeProblem(HttpStatusCode.Conflict, "stale_version");
        // even with the new place but the old content fingerprint
        var now = await GetRoute(signer, id);
        await SendSign(signer, id, new { assignmentId = now.MyAssignment!.Id, versionId = now.Current!.VersionId, revisionId = now.Current.Id,
            manifestSha256 = seen.Current.ManifestSha256, strokes = Strokes(), intentConfirmed = true, intentLanguage = "en" }).ShouldBeProblem(HttpStatusCode.Conflict, "stale_version");
        (await EvidenceAsync(signer, id)).Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task Gate_5_a_content_correction_needs_fresh_signatures_and_earlier_ones_stay_on_the_earlier_version()
    {
        var id = await StartedAsync(api, "Gate 5", "Ordered", [["employee"], ["vp"]]);
        var first = await SignOk(api, "employee", id);
        var admin = await api.ClientAsAsync("fin-admin");
        (await Post(admin, id, "return", new { reason = "wrong figure" })).EnsureSuccessStatusCode();
        (await AddVersion(admin, id, "corrected")).StatusCode.ShouldBe(HttpStatusCode.Created);
        await PlaceAllFields(admin, id);

        // the earlier signature does not count for the new version: the VP's stage is not open until the first signer signs again
        await Sign(await api.ClientAsAsync("vp"), id).ShouldBeProblem(HttpStatusCode.Conflict, "not_released");
        await SignOk(api, "employee", id);
        (await SignOk(api, "vp", id)).Status.ShouldBe("Finalising");
        var evidence = await EvidenceAsync(admin, id);
        evidence.Items.Select(e => (e.SignerDisplayName, e.VersionNumber)).ShouldBe([("Krit W.", 1), ("Krit W.", 2), ("Wipa K. (VP)", 2)]);
        evidence.Items[0].Id.ShouldBe(first.EvidenceId);                         // still there, still on version 1
        evidence.ChainIntact.ShouldBeTrue();

        // the final PDF carries only the signatures of the version it shows
        (await FinalisationTests.RunWorkerOnceAsync(api)).ShouldContain(r => r.Outcome == FinalisationOutcome.Completed);
        var detail = (await admin.GetFromJsonAsync<FinalisationTests.DetailDto>($"/api/v1/documents/{id}", Json, Ct))!;
        detail.Versions.Single(v => v.Number == 1).Files.ShouldNotContain(f => f.Role == "FinalPdf");
        var final = detail.Versions.Single(v => v.Number == 2).Files.Single(f => f.Role == "FinalPdf");
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(await admin.GetByteArrayAsync($"/api/v1/documents/{id}/files/{final.Id}", Ct));
        var page = pdf.GetPage(pdf.NumberOfPages).Text;
        page.ShouldContain("1. Krit W."); page.ShouldContain("2. Wipa K. (VP)"); page.ShouldNotContain("3. ");
    }

    [Fact]
    public async Task Gate_6_a_lost_answer_never_means_signed_twice_or_falsely_signed()
    {
        var id = await StartedAsync(api, "Gate 6", "Ordered", [["employee"]], isFinal: false);
        var signer = await api.ClientAsAsync("employee");
        await Reauth(signer);
        var route = await GetRoute(signer, id);
        var body = new { assignmentId = route.MyAssignment!.Id, versionId = route.Current!.VersionId, revisionId = route.Current.Id, manifestSha256 = route.Current.ManifestSha256,
            strokes = Strokes(), intentConfirmed = true, intentLanguage = "en" };

        // (a) the request never reached the server: nothing is signed, and the route says so
        (await GetRoute(signer, id)).Current!.All.Single().State.ShouldBe("to_sign");
        // (b) the request arrived but the answer was lost: the client retries with the same key, any number of times
        var first = await SendSign(signer, id, body, "lost-answer");
        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        var retries = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => SendSign(signer, id, body, "lost-answer")));
        retries.ShouldAllBe(r => r.StatusCode == HttpStatusCode.OK);
        var answers = new List<Signed> { (await first.Content.ReadFromJsonAsync<Signed>(Json, Ct))! };
        foreach (var r in retries) answers.Add((await r.Content.ReadFromJsonAsync<Signed>(Json, Ct))!);
        answers.Select(a => (a.EvidenceId, a.SignedAt, a.EvidenceSha256)).Distinct().Count().ShouldBe(1);   // one signature, one time, every answer the same
        (await EvidenceAsync(signer, id)).Items.Count.ShouldBe(1);
    }
}
