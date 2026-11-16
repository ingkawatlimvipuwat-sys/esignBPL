using System.Net;
using System.Net.Http.Json;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;
using static BplDocs.Integration.Tests.Api.RouteKit;

namespace BplDocs.Integration.Tests.Api;

/// Stage 3 tasks 13b (hand over, D-039 Q3) and 14 (excluding a person who is on the route; access changes during signing).
public class HandOverAndExclusionApiTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private Task<Guid> U(string key) => UserAsync(api, key);

    private static Task<HttpResponseMessage> HandOver(HttpClient c, Guid id, Guid assignmentId, Guid to, string? reason = "On leave this week") =>
        c.PostAsJsonAsync($"/api/v1/documents/{id}/route/assignments/{assignmentId}/hand-over", new { userId = to, reason }, Ct);

    private static Task<HttpResponseMessage> Exclude(HttpClient c, Guid id, Guid user, bool removeFromRoute = false) =>
        c.PostAsJsonAsync($"/api/v1/documents/{id}/access", new { principalKind = "User", principalId = user, effect = "Exclude", reason = "conflict of interest", removeFromRoute }, Ct);

    // ---- hand over ----

    [Fact]
    public async Task A_signer_hands_their_place_to_another_person_who_then_signs_as_themselves()
    {
        var id = await StartedAsync(api, "Hand over", "Ordered", [["employee"], ["vp"]]);
        var signer = await api.ClientAsAsync("employee");
        var mine = (await GetRoute(signer, id)).MyAssignment!;
        var spot = (await GetRoute(signer, id)).Current!.Of(await U("employee")).Field;
        (await HandOver(signer, id, mine.Id, await U("legal-employee"))).StatusCode.ShouldBe(HttpStatusCode.OK);

        // the original signer can no longer sign and no longer sees the document through the route
        (await signer.GetAsync($"/api/v1/documents/{id}/route", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        await SendSign(signer, id, new { assignmentId = mine.Id, versionId = Guid.NewGuid(), revisionId = Guid.NewGuid(), intentConfirmed = true }).ShouldBeProblem(HttpStatusCode.NotFound, "not_found");

        var taker = await api.ClientAsAsync("legal-employee");
        var route = await GetRoute(taker, id);
        route.MyAssignment!.CanSign.ShouldBeTrue();
        var place = route.Current!.Of(await U("legal-employee"));
        place.State.ShouldBe("to_sign"); place.Field.ShouldBe(spot); place.HandedOverFromDisplayName.ShouldBe("Krit W.");
        var closed = route.Current.All.Single(a => a.Id == mine.Id);
        closed.Status.ShouldBe("HandedOver"); closed.State.ShouldBe("handed_over"); closed.ChangeReason.ShouldBe("On leave this week"); closed.ReplacedByDisplayName.ShouldBe("Ploy R.");

        (await Sign(taker, id)).StatusCode.ShouldBe(HttpStatusCode.Created);
        var e = (await EvidenceAsync(taker, id)).Items.Single();
        e.SignerDisplayName.ShouldBe("Ploy R."); e.HandedOverFromDisplayName.ShouldBe("Krit W.");   // shown on the evidence page later
        (await GetRoute(taker, id)).Current!.Stages[1].Released.ShouldBeTrue();
        (await EventsAsync(taker, id)).ShouldContain("route.handed_over");
    }

    [Fact]
    public async Task Hand_over_targets_must_be_active_not_excluded_and_not_already_on_the_route()
    {
        var id = await StartedAsync(api, "Hand over targets", "Ordered", [["employee"], ["vp"]]);
        var admin = await api.ClientAsAsync("fin-admin");
        (await Exclude(admin, id, await U("vp-excluded"))).StatusCode.ShouldBe(HttpStatusCode.Created);
        var signer = await api.ClientAsAsync("employee");
        var mine = (await GetRoute(signer, id)).MyAssignment!.Id;
        await HandOver(signer, id, mine, await U("vp")).ShouldBeProblem(HttpStatusCode.Conflict, "duplicate");
        await HandOver(signer, id, mine, await U("employee")).ShouldBeProblem(HttpStatusCode.Conflict, "duplicate");
        await HandOver(signer, id, mine, await U("vp-excluded")).ShouldBeProblem(HttpStatusCode.Conflict, "principal_excluded");
        await HandOver(signer, id, mine, await U("disabled")).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "validation_error");
        await HandOver(signer, id, mine, Guid.NewGuid()).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "validation_error");
        await HandOver(signer, id, mine, await U("legal-employee"), reason: " ").ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "validation_error");
        (await GetRoute(signer, id)).MyAssignment!.CanSign.ShouldBeTrue();
    }

    [Fact]
    public async Task Nobody_hands_over_someone_elses_place_or_a_place_that_is_signed_or_paused()
    {
        var id = await StartedAsync(api, "Hand over rights", "AnyOrder", [["employee", "vp"]]);
        var employee = await api.ClientAsAsync("employee"); var vp = await api.ClientAsAsync("vp");
        var mine = (await GetRoute(employee, id)).MyAssignment!.Id;
        var target = await U("legal-employee");
        await HandOver(vp, id, mine, target).ShouldBeProblem(HttpStatusCode.Forbidden, "not_assignee");                 // another signer
        await HandOver(await api.ClientAsAsync("fin-admin"), id, mine, target).ShouldBeProblem(HttpStatusCode.Forbidden, "forbidden");   // admins replace, they do not hand over
        await HandOver(await api.ClientAsAsync("md"), id, mine, target).ShouldBeProblem(HttpStatusCode.Forbidden, "forbidden");

        await SignOk(api, "employee", id);
        await HandOver(employee, id, mine, target).ShouldBeProblem(HttpStatusCode.Conflict, "already_signed");

        (await Post(await api.ClientAsAsync("fin-admin"), id, "return", new { reason = "check" })).EnsureSuccessStatusCode();
        var vpPlace = (await GetRoute(vp, id)).MyAssignment!.Id;
        await HandOver(vp, id, vpPlace, target).ShouldBeProblem(HttpStatusCode.Conflict, "invalid_state");              // paused
    }

    // ---- excluded-signatory conflict ----

    [Fact]
    public async Task Excluding_a_person_on_the_route_is_refused_until_they_are_taken_off_it()
    {
        var id = await StartedAsync(api, "Exclude signer", "Ordered", [["employee", "legal-employee"], ["vp"]]);
        var admin = await api.ClientAsAsync("fin-admin");
        var legal = await U("legal-employee");
        await Exclude(admin, id, legal).ShouldBeProblem(HttpStatusCode.Conflict, "active_signatory");
        (await GetRoute(admin, id)).Current!.Of(legal).State.ShouldBe("to_sign");                  // nothing changed

        (await Exclude(admin, id, legal, removeFromRoute: true)).StatusCode.ShouldBe(HttpStatusCode.Created);
        var route = await GetRoute(admin, id);
        var removed = route.Current!.All.Single(a => a.UserId == legal);
        removed.Status.ShouldBe("Removed"); removed.ChangeReason.ShouldBe("Excluded: conflict of interest");
        (await (await api.ClientAsAsync("legal-employee")).GetAsync($"/api/v1/documents/{id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var events = await EventsAsync(admin, id);
        events.ShouldContain("route.signer_removed"); events.ShouldContain("access.excluded");
    }

    [Fact]
    public async Task Remove_and_exclude_is_all_or_nothing()
    {
        var id = await StartedAsync(api, "Exclude only signer", "Ordered", [["employee"]]);
        var admin = await api.ClientAsAsync("fin-admin");
        var employee = await U("employee");
        // the only required signer cannot be removed, so the exclusion does not happen either
        await Exclude(admin, id, employee, removeFromRoute: true).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "route_empty");
        (await GetRoute(admin, id)).Current!.Of(employee).State.ShouldBe("to_sign");
        (await (await api.ClientAsAsync("employee")).GetAsync($"/api/v1/documents/{id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await EventsAsync(admin, id)).ShouldNotContain("access.excluded");
    }

    [Fact]
    public async Task A_person_who_already_signed_cannot_be_excluded_from_the_running_route()
    {
        var id = await StartedAsync(api, "Exclude signed", "Ordered", [["employee"], ["vp"]]);
        await SignOk(api, "employee", id);
        var admin = await api.ClientAsAsync("fin-admin");
        await Exclude(admin, id, await U("employee"), removeFromRoute: true).ShouldBeProblem(HttpStatusCode.Conflict, "active_signatory");
    }

    [Fact]
    public async Task Only_route_admins_can_remove_and_exclude_in_one_step()
    {
        var id = await StartedAsync(api, "Exclude by md", "Ordered", [["employee", "legal-employee"]]);
        var md = await api.ClientAsAsync("md");                                  // may manage access (D-033) but does not run routes
        await Exclude(md, id, await U("legal-employee")).ShouldBeProblem(HttpStatusCode.Conflict, "active_signatory");
        await Exclude(md, id, await U("legal-employee"), removeFromRoute: true).ShouldBeProblem(HttpStatusCode.Forbidden, "forbidden");
    }

    [Fact]
    public async Task A_signer_excluded_after_opening_the_page_signs_nothing()
    {
        var id = await StartedAsync(api, "Exclude then sign", "AnyOrder", [["employee", "legal-employee"]]);
        var signer = await api.ClientAsAsync("legal-employee");
        await Reauth(signer);
        var seen = await GetRoute(signer, id);                                   // the page the signer is looking at
        (await Exclude(await api.ClientAsAsync("fin-admin"), id, await U("legal-employee"), removeFromRoute: true)).StatusCode.ShouldBe(HttpStatusCode.Created);
        await SendSign(signer, id, new { assignmentId = seen.MyAssignment!.Id, versionId = seen.Current!.VersionId, revisionId = seen.Current.Id,
            manifestSha256 = seen.Current.ManifestSha256, strokes = Strokes(), intentConfirmed = true, intentLanguage = "en" }).ShouldBeProblem(HttpStatusCode.NotFound, "not_found");
        (await EvidenceAsync(await api.ClientAsAsync("fin-admin"), id)).Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task Excluding_someone_who_is_not_on_the_route_works_as_before()
    {
        var id = await StartedAsync(api, "Exclude other", "Ordered", [["employee"]]);
        (await Exclude(await api.ClientAsAsync("fin-admin"), id, await U("vp-excluded"))).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await (await api.ClientAsAsync("vp-excluded")).GetAsync($"/api/v1/documents/{id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
