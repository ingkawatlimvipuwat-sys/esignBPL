using System.Net;
using System.Net.Http.Json;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;
using static BplDocs.Integration.Tests.Api.RouteKit;

namespace BplDocs.Integration.Tests.Api;

/// Stage 3 task 8: return for correction, resume, reject, and fresh signatures after corrected content (gate 5).
public class CorrectionApiTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private Task<Guid> U(string key) => UserAsync(api, key);

    [Fact]
    public async Task A_signer_returns_the_document_and_signing_pauses_for_everyone()
    {
        var id = await StartedAsync(api, "Return by signer", "AnyOrder", [["employee", "vp", "md"]]);
        await SignOk(api, "employee", id);
        var vp = await api.ClientAsAsync("vp");
        await Post(vp, id, "return", new { reason = "  " }).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "validation_error");
        (await Post(vp, id, "return", new { reason = "Total on page 2 is wrong" })).StatusCode.ShouldBe(HttpStatusCode.OK);

        var route = await GetRoute(vp, id);
        route.Status.ShouldBe("ReturnedForCorrection");
        route.Current!.Of(await U("employee")).State.ShouldBe("signed");        // an earlier signature is not undone
        route.Current.Of(await U("vp")).State.ShouldBe("returned");
        route.Current.Of(await U("vp")).ChangeReason.ShouldBe("Total on page 2 is wrong");
        route.Current.Of(await U("md")).State.ShouldBe("paused");
        route.MyAssignment!.CanSign.ShouldBeFalse();
        await Sign(await api.ClientAsAsync("md"), id).ShouldBeProblem(HttpStatusCode.Conflict, "invalid_state");
        await Post(vp, id, "return", new { reason = "again" }).ShouldBeProblem(HttpStatusCode.Conflict, "invalid_state");
        (await EventsAsync(vp, id)).ShouldContain("route.returned");
    }

    [Fact]
    public async Task Who_may_return()
    {
        var id = await StartedAsync(api, "Return rights", "Ordered", [["employee"], ["vp"]]);
        await Post(await api.ClientAsAsync("md"), id, "return", new { reason = "x" }).ShouldBeProblem(HttpStatusCode.Forbidden, "forbidden");
        await Post(await api.ClientAsAsync("creator"), id, "return", new { reason = "x" }).ShouldBeProblem(HttpStatusCode.Forbidden, "forbidden");
        await Post(await api.ClientAsAsync("legal-employee"), id, "return", new { reason = "x" }).ShouldBeProblem(HttpStatusCode.NotFound, "not_found");
        await SignOk(api, "employee", id);
        await Post(await api.ClientAsAsync("employee"), id, "return", new { reason = "changed my mind" }).ShouldBeProblem(HttpStatusCode.Conflict, "already_signed");
        // a signer whose stage is not open yet may still send it back; so may the admin
        (await Post(await api.ClientAsAsync("fin-admin"), id, "return", new { reason = "typo spotted" })).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Resume_without_a_content_change_keeps_the_signatures_already_given()
    {
        var id = await StartedAsync(api, "Resume", "Ordered", [["employee"], ["vp"]]);
        await SignOk(api, "employee", id);
        var admin = await api.ClientAsAsync("fin-admin");
        (await Post(await api.ClientAsAsync("vp"), id, "return", new { reason = "is the annex missing?" })).EnsureSuccessStatusCode();
        await Post(await api.ClientAsAsync("vp"), id, "resume").ShouldBeProblem(HttpStatusCode.Forbidden, "forbidden");
        (await Post(admin, id, "resume")).StatusCode.ShouldBe(HttpStatusCode.OK);
        var route = await GetRoute(admin, id);
        route.Status.ShouldBe("InProgress");
        route.Current!.Number.ShouldBe(1);
        route.Current.Of(await U("employee")).State.ShouldBe("signed");
        route.Current.Of(await U("vp")).State.ShouldBe("to_sign");
        (await SignOk(api, "vp", id)).Status.ShouldBe("Finalising");
        (await EvidenceAsync(admin, id)).Items.Count.ShouldBe(2);
        await Post(admin, id, "resume").ShouldBeProblem(HttpStatusCode.Conflict, "invalid_state");
    }

    [Fact]
    public async Task Corrected_content_needs_fresh_signatures_and_old_ones_stay_on_the_old_version()
    {
        var id = await StartedAsync(api, "Correction", "Ordered", [["employee"], ["vp"]]);
        var first = await SignOk(api, "employee", id);
        var admin = await api.ClientAsAsync("fin-admin");

        // new content is refused while signing is under way: return it first
        await AddVersion(admin, id, "v2 p1", "v2 p2").ShouldBeProblem(HttpStatusCode.Conflict, "invalid_state");
        (await Post(admin, id, "return", new { reason = "wrong figure" })).EnsureSuccessStatusCode();
        (await AddVersion(admin, id, "v2 p1", "v2 p2", "v2 p3")).StatusCode.ShouldBe(HttpStatusCode.Created);

        var route = await GetRoute(admin, id);
        route.Status.ShouldBe("InProgress");
        route.Current!.Number.ShouldBe(2); route.Current.VersionNumber.ShouldBe(2); route.Current.PageCount.ShouldBe(3);
        route.Current.All.ShouldAllBe(a => a.State == "waiting" && a.Field != null && !a.Field.Confirmed);   // spots copied as suggestions
        route.Current.Stages.ShouldAllBe(s => !s.Released);
        var old = route.History.Single();
        old.Number.ShouldBe(1); old.VersionNumber.ShouldBe(1); old.Open.ShouldBeFalse(); old.ClosedReason.ShouldBe("superseded_by_version");
        old.All.Single(a => a.Status == "Signed").DisplayName.ShouldBe("Krit W.");
        old.All.Single(a => a.Status == "Removed").DisplayName.ShouldBe("Wipa K. (VP)");

        // nobody can sign until the admin has confirmed the spots on the new pages
        var employee = await api.ClientAsAsync("employee");
        await Sign(employee, id).ShouldBeProblem(HttpStatusCode.Conflict, "not_released");
        await PlaceAllFields(admin, id);
        (await GetRoute(admin, id)).Current!.Stages.Select(s => s.Released).ShouldBe([true, false]);

        // a screen still showing version 1 signs nothing (gate 4)
        var oldVersion = old.VersionId; var oldManifest = old.ManifestSha256;
        await Sign(employee, id, change: b => { b["versionId"] = oldVersion; b["manifestSha256"] = oldManifest; return b; }).ShouldBeProblem(HttpStatusCode.Conflict, "stale_version");

        var second = await SignOk(api, "employee", id);
        (await SignOk(api, "vp", id)).Status.ShouldBe("Finalising");
        var evidence = await EvidenceAsync(admin, id);
        evidence.ChainIntact.ShouldBeTrue();
        evidence.Items.Select(e => (e.SignerDisplayName, e.VersionNumber, e.RevisionNumber)).ShouldBe([("Krit W.", 1, 1), ("Krit W.", 2, 2), ("Wipa K. (VP)", 2, 2)]);
        evidence.Items[0].Id.ShouldBe(first.EvidenceId); evidence.Items[1].Id.ShouldBe(second.EvidenceId);
        (await EventsAsync(admin, id)).ShouldContain("route.restarted_for_new_version");
    }

    [Fact]
    public async Task Reject_is_final_and_keeps_the_history()
    {
        var id = await StartedAsync(api, "Reject", "Ordered", [["employee"], ["vp"]]);
        await SignOk(api, "employee", id);
        var vp = await api.ClientAsAsync("vp");
        await Post(await api.ClientAsAsync("fin-admin"), id, "reject", new { reason = "no" }).ShouldBeProblem(HttpStatusCode.Forbidden, "forbidden");
        await Post(await api.ClientAsAsync("employee"), id, "reject", new { reason = "no" }).ShouldBeProblem(HttpStatusCode.Conflict, "already_signed");
        await Post(vp, id, "reject", new { }).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "validation_error");
        (await Post(vp, id, "reject", new { reason = "Not approved by the board" })).StatusCode.ShouldBe(HttpStatusCode.OK);

        var route = await GetRoute(vp, id);
        route.Status.ShouldBe("Rejected");
        route.Current.ShouldBeNull();
        var closed = route.History.Single();
        closed.ClosedReason.ShouldBe("rejected");
        closed.All.Single(a => a.Status == "Rejected").ChangeReason.ShouldBe("Not approved by the board");
        (await EvidenceAsync(vp, id)).Items.Count.ShouldBe(1);                  // the earlier signature is still on record

        var admin = await api.ClientAsAsync("fin-admin");
        await Post(admin, id, "resume").ShouldBeProblem(HttpStatusCode.Conflict, "invalid_state");
        await AddVersion(admin, id, "v2").ShouldBeProblem(HttpStatusCode.Conflict, "invalid_state");
        await Sign(await api.ClientAsAsync("employee"), id).ShouldBeProblem(HttpStatusCode.Conflict, "invalid_state");
        (await EventsAsync(admin, id)).ShouldContain("route.rejected");
    }

    [Fact]
    public async Task A_signer_can_reject_while_the_document_is_returned_for_correction()
    {
        var id = await StartedAsync(api, "Reject while returned", "AnyOrder", [["employee", "vp"]]);
        (await Post(await api.ClientAsAsync("fin-admin"), id, "return", new { reason = "check" })).EnsureSuccessStatusCode();
        var vp = await api.ClientAsAsync("vp");
        (await GetRoute(vp, id)).MyAssignment!.CanReject.ShouldBeTrue();
        (await Post(vp, id, "reject", new { reason = "withdrawn" })).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetRoute(vp, id)).Status.ShouldBe("Rejected");
    }

    [Fact]
    public async Task Paper_documents_are_untouched_by_these_endpoints()
    {
        var id = await SignedScanApiTests.PaperDocAsync(api, "Correction paper");
        var admin = await api.ClientAsAsync("fin-admin");
        await Post(admin, id, "return", new { reason = "x" }).ShouldBeProblem(HttpStatusCode.Conflict, "invalid_state");
        await Post(admin, id, "resume").ShouldBeProblem(HttpStatusCode.Conflict, "invalid_state");
        (await AddVersion(admin, id, "paper v2")).StatusCode.ShouldBe(HttpStatusCode.Created);   // Stage 2 behaviour: restarts paper signing
    }
}
