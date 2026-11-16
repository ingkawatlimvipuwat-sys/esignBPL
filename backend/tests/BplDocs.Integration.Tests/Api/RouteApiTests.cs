using System.Net;
using System.Net.Http.Json;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;
using static BplDocs.Integration.Tests.Api.RouteKit;

namespace BplDocs.Integration.Tests.Api;

/// Stage 3 tasks 5, 6 and 9b (backend): building the route, signature spots, confirm-and-release, changes to a started route.
public class RouteApiTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private Task<Guid> U(string key) => UserAsync(api, key);

    // ---- drafting ----

    [Fact]
    public async Task Admin_builds_a_route_in_stages_and_everyone_who_can_view_sees_it()
    {
        var id = await DraftAsync(api, "Route build");
        var admin = await api.ClientAsAsync("fin-admin");
        var r = await PutRoute(api, admin, id, "Ordered", [["employee"], ["vp", "legal-employee?"], ["md"]]);
        r.StatusCode.ShouldBe(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));

        var route = await GetRoute(await api.ClientAsAsync("vp"), id);
        route.Status.ShouldBe("Draft");
        route.Current!.Mode.ShouldBe("Ordered");
        route.Current.IsFinal.ShouldBeTrue();                                   // default: no more signers expected
        route.Current.PageCount.ShouldBe(2);
        route.Current.Stages.Select(s => s.Assignments.Count).ShouldBe([1, 2, 1]);
        route.Current.Stages[1].Assignments.Select(a => (a.DisplayName, a.Required)).ShouldBe([("Wipa K. (VP)", true), ("Ploy R.", false)]);
        route.Current.All.ShouldAllBe(a => a.State == "waiting" && a.Field == null);
        route.Permissions.CanEdit.ShouldBeFalse();
        (await GetRoute(admin, id)).Permissions.CanEdit.ShouldBeTrue();
        (await EventsAsync(admin, id)).ShouldContain("route.drafted");
    }

    [Fact]
    public async Task Being_put_on_a_route_gives_view_access_at_once()
    {
        var id = await DraftAsync(api, "Route access");
        var legal = await api.ClientAsAsync("legal-employee");
        (await legal.GetAsync($"/api/v1/documents/{id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await PutRoute(api, await api.ClientAsAsync("fin-admin"), id, "Ordered", [["legal-employee"]])).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await legal.GetAsync($"/api/v1/documents/{id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var mine = (await GetRoute(legal, id)).MyAssignment!;
        mine.CanSign.ShouldBeFalse(); mine.SignBlockedReason.ShouldBe("invalid_state");   // still a draft
        // taken off the route again: access goes
        (await PutRoute(api, await api.ClientAsAsync("fin-admin"), id, "Ordered", [["employee"]])).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await legal.GetAsync($"/api/v1/documents/{id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Creator_may_suggest_signers_in_the_draft_but_not_place_spots_or_edit_later()
    {
        var id = await DraftAsync(api, "Route suggest");
        var creator = await api.ClientAsAsync("creator");
        (await PutRoute(api, creator, id, "Ordered", [["employee"]])).StatusCode.ShouldBe(HttpStatusCode.OK);
        var a = (await GetRoute(creator, id)).Current!.All.Single();
        await PlaceField(creator, id, a.Id).ShouldBeProblem(HttpStatusCode.Forbidden, "forbidden");
        (await GetRoute(creator, id)).Permissions.ShouldBe(new Permissions(false, true, false, false, false, false, false));
    }

    [Fact]
    public async Task Others_cannot_build_a_route()
    {
        var id = await DraftAsync(api, "Route forbidden");
        foreach (var key in new[] { "vp", "md", "tech" })
        {
            var r = await PutRoute(api, await api.ClientAsAsync(key), id, "Ordered", [["employee"]]);
            r.StatusCode.ShouldBeOneOf(HttpStatusCode.Forbidden, HttpStatusCode.NotFound);
        }
        (await PutRoute(api, await api.ClientAsAsync("legal-employee"), id, "Ordered", [["employee"]])).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Bad_routes_are_refused()
    {
        var id = await DraftAsync(api, "Route bad");
        var admin = await api.ClientAsAsync("fin-admin");
        await PutRoute(api, admin, id, "Ordered", []).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "route_empty");
        await PutRoute(api, admin, id, "Ordered", [["employee?"]]).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "route_empty");
        await PutRoute(api, admin, id, "Ordered", [["employee"], []]).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "stage_empty");
        await PutRoute(api, admin, id, "Ordered", [["employee"], ["employee"]]).ShouldBeProblem(HttpStatusCode.Conflict, "duplicate");
        await PutRoute(api, admin, id, "Ordered", [["disabled"]]).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "validation_error");
        await admin.PutAsJsonAsync($"/api/v1/documents/{id}/route", new { mode = "Sideways", stages = new[] { new { signers = new[] { new { userId = await U("employee") } } } } }, Ct)
            .ShouldBeProblem(HttpStatusCode.BadRequest, "bad_request");
        await admin.PutAsJsonAsync($"/api/v1/documents/{id}/route", new { stages = new[] { new { signers = new[] { new { userId = Guid.NewGuid() } } } } }, Ct)
            .ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "validation_error");
        (await GetRoute(admin, id)).Current.ShouldBeNull();
    }

    [Fact]
    public async Task An_excluded_person_cannot_be_put_on_the_route()
    {
        var id = await DraftAsync(api, "Route excluded");
        var admin = await api.ClientAsAsync("fin-admin");
        (await admin.PostAsJsonAsync($"/api/v1/documents/{id}/access", new { principalKind = "User", principalId = await U("vp-excluded"), effect = "Exclude", reason = "conflict of interest" }, Ct))
            .EnsureSuccessStatusCode();
        await PutRoute(api, admin, id, "Ordered", [["employee"], ["vp-excluded"]]).ShouldBeProblem(HttpStatusCode.Conflict, "principal_excluded");
    }

    [Fact]
    public async Task Rebuilding_a_draft_route_keeps_the_spot_of_a_person_who_stays()
    {
        var id = await DraftAsync(api, "Route rebuild");
        var admin = await api.ClientAsAsync("fin-admin");
        (await PutRoute(api, admin, id, "Ordered", [["employee"], ["vp"]])).EnsureSuccessStatusCode();
        var first = (await GetRoute(admin, id)).Current!;
        (await PlaceField(admin, id, first.Of(await U("vp")).Id, page: 2)).EnsureSuccessStatusCode();
        var stale = first.ConcurrencyToken;
        await PutRoute(api, admin, id, "AnyOrder", [["vp", "md"]], expectedVersion: stale).ShouldBeProblem(HttpStatusCode.Conflict, "concurrency");
        (await PutRoute(api, admin, id, "AnyOrder", [["vp", "md"]], isFinal: false)).EnsureSuccessStatusCode();
        var route = (await GetRoute(admin, id)).Current!;
        route.Mode.ShouldBe("AnyOrder"); route.IsFinal.ShouldBeFalse();
        route.Stages.Count.ShouldBe(1);
        route.All.Select(a => a.DisplayName).ShouldBe(["Wipa K. (VP)", "Prasert W. (MD)"], ignoreOrder: true);
        route.Of(await U("vp")).Field.ShouldBe(new Field(2, 0.55, 0.8, 0.3, 0.08, true));
        route.Of(await U("md")).Field.ShouldBeNull();
    }

    [Fact]
    public async Task A_physical_only_type_cannot_have_a_route()
    {
        var creator = await api.ClientAsAsync("creator");
        var types = await creator.GetFromJsonAsync<List<DocumentApiTests.IdKey>>("/api/v1/document-types", Ct);
        var (fin, _, _) = await DocumentApiTests.LookupsAsync(creator);
        var id = (await DocumentApiTests.RegisterOkAsync(creator, fin, types!.Single(t => t.Key == "contract").Id, TestPdfs.WithText("contract"), "Route contract")).Id;
        await PutRoute(api, await api.ClientAsAsync("fin-admin"), id, "Ordered", [["employee"]]).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "not_eligible");
    }

    // ---- signature spots ----

    [Fact]
    public async Task Spots_must_lie_inside_an_existing_page()
    {
        var id = await DraftAsync(api, "Route spots", pages: 2);
        var admin = await api.ClientAsAsync("fin-admin");
        (await PutRoute(api, admin, id, "Ordered", [["employee"]])).EnsureSuccessStatusCode();
        var a = (await GetRoute(admin, id)).Current!.All.Single();
        await PlaceField(admin, id, a.Id, page: 3).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "field_out_of_page");
        await PlaceField(admin, id, a.Id, page: 0).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "field_out_of_page");
        await PlaceField(admin, id, a.Id, x: 0.8, w: 0.3).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "field_out_of_page");
        await PlaceField(admin, id, a.Id, y: -0.1).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "field_out_of_page");
        await PlaceField(admin, id, a.Id, w: 0.01).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "field_too_small");
        await PlaceField(admin, id, a.Id, expectedVersion: 1).ShouldBeProblem(HttpStatusCode.Conflict, "concurrency");
        await PlaceField(admin, id, Guid.NewGuid()).ShouldBeProblem(HttpStatusCode.NotFound, "not_found");
        (await PlaceField(admin, id, a.Id, page: 2, x: 0.1, y: 0.2, w: 0.4, h: 0.1)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetRoute(admin, id)).Current!.All.Single().Field.ShouldBe(new Field(2, 0.1, 0.2, 0.4, 0.1, true));
        (await EventsAsync(admin, id)).ShouldContain("route.field_placed");
    }

    // ---- confirm and release (task 6) ----

    [Fact]
    public async Task Electronic_confirm_needs_a_route_and_a_spot_for_every_required_signer()
    {
        var id = await DraftAsync(api, "Route confirm checks");
        var admin = await api.ClientAsAsync("fin-admin");
        await Confirm(admin, id).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "route_empty");
        (await PutRoute(api, admin, id, "Ordered", [["employee"], ["vp", "legal-employee?"]])).EnsureSuccessStatusCode();
        await Confirm(admin, id).ShouldBeProblem(HttpStatusCode.Conflict, "field_missing");
        var route = (await GetRoute(admin, id)).Current!;
        (await PlaceField(admin, id, route.Of(await U("employee")).Id)).EnsureSuccessStatusCode();
        await Confirm(admin, id).ShouldBeProblem(HttpStatusCode.Conflict, "field_missing");
        (await PlaceField(admin, id, route.Of(await U("vp")).Id, y: 0.6)).EnsureSuccessStatusCode();
        (await admin.GetFromJsonAsync<Detail>($"/api/v1/documents/{id}", Ct))!.Status.ShouldBe("Draft");

        (await Confirm(admin, id)).StatusCode.ShouldBe(HttpStatusCode.OK);     // the optional signer has no spot yet: allowed
        var started = await GetRoute(admin, id);
        started.Status.ShouldBe("InProgress");
        started.Current!.Stages.Select(s => s.Released).ShouldBe([true, false]);
        started.Current.Of(await U("employee")).State.ShouldBe("to_sign");
        started.Current.Of(await U("vp")).State.ShouldBe("waiting");
        var events = await EventsAsync(admin, id);
        events.ShouldContain("route.started"); events.ShouldContain("route.stage_released"); events.ShouldContain("document.confirmed");
    }

    [Theory]
    [InlineData("Ordered", new[] { true, false, false })]
    [InlineData("Manual", new[] { true, false, false })]
    [InlineData("AnyOrder", new[] { true, true, true })]
    public async Task Stages_open_according_to_the_mode(string mode, bool[] released)
    {
        var id = await StartedAsync(api, "Route mode " + mode, mode, [["employee"], ["vp"], ["md"]]);
        (await GetRoute(await api.ClientAsAsync("fin-admin"), id)).Current!.Stages.Select(s => s.Released).ShouldBe(released);
    }

    [Fact]
    public async Task Signers_see_whether_it_is_their_turn_and_the_md_cannot_sign_early()
    {
        var id = await StartedAsync(api, "Route turn", "Ordered", [["employee"], ["md"]]);
        var first = (await GetRoute(await api.ClientAsAsync("employee"), id)).MyAssignment!;
        first.CanSign.ShouldBeTrue(); first.CanHandOver.ShouldBeTrue(); first.CanReject.ShouldBeTrue(); first.CanReturn.ShouldBeTrue();
        var md = (await GetRoute(await api.ClientAsAsync("md"), id)).MyAssignment!;
        md.CanSign.ShouldBeFalse(); md.SignBlockedReason.ShouldBe("not_released");
        (await GetRoute(await api.ClientAsAsync("vp"), id)).MyAssignment.ShouldBeNull();
    }

    [Fact]
    public async Task New_content_in_the_draft_makes_the_admin_confirm_the_spots_again()
    {
        var id = await DraftAsync(api, "Route new draft content");
        var admin = await api.ClientAsAsync("fin-admin");
        (await PutRoute(api, admin, id, "Ordered", [["employee"]])).EnsureSuccessStatusCode();
        await PlaceAllFields(admin, id);
        using (var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/documents/{id}/versions") { Content = DocumentApiTests.Form(TestPdfs.WithText("new p1", "new p2", "new p3"), null) })
        {
            req.Headers.Add("Idempotency-Key", "v2-" + Guid.NewGuid().ToString("N"));
            (await (await api.ClientAsAsync("creator")).SendAsync(req, Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);
        }
        await Confirm(admin, id).ShouldBeProblem(HttpStatusCode.Conflict, "field_missing");
        var route = (await GetRoute(admin, id)).Current!;
        route.VersionNumber.ShouldBe(2); route.PageCount.ShouldBe(3);
        route.All.Single().Field!.Confirmed.ShouldBeFalse();                    // kept as a suggestion
        await PlaceAllFields(admin, id);
        (await Confirm(admin, id)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Paper_confirmation_is_unchanged_and_ignores_a_drafted_route()
    {
        var id = await DraftAsync(api, "Route then paper");
        var admin = await api.ClientAsAsync("fin-admin");
        (await PutRoute(api, admin, id, "Ordered", [["employee"]])).EnsureSuccessStatusCode();
        (await PhysicalApiTests.AddSigner(admin, id, new { externalName = "Somchai P." })).EnsureSuccessStatusCode();
        (await Confirm(admin, id, "Physical")).StatusCode.ShouldBe(HttpStatusCode.OK);
        var route = await GetRoute(admin, id);
        route.Status.ShouldBe("AwaitingSignatures");
        route.Permissions.CanEdit.ShouldBeFalse();
        await PutRoute(api, admin, id, "Ordered", [["vp"]]).ShouldBeProblem(HttpStatusCode.Conflict, "invalid_state");
    }

    // ---- changes after the start ----

    [Fact]
    public async Task Manual_mode_lets_only_the_admin_open_the_next_stage()
    {
        var id = await StartedAsync(api, "Route manual", "Manual", [["employee"], ["vp"]]);
        var admin = await api.ClientAsAsync("fin-admin");
        var route = (await GetRoute(admin, id)).Current!;
        var body = new { expectedVersion = route.ConcurrencyToken };
        await (await api.ClientAsAsync("vp")).PostAsJsonAsync($"/api/v1/documents/{id}/route/stages/{route.Stages[1].Id}/release", body, Ct).ShouldBeProblem(HttpStatusCode.Forbidden, "forbidden");
        await admin.PostAsJsonAsync($"/api/v1/documents/{id}/route/stages/{route.Stages[0].Id}/release", body, Ct).ShouldBeProblem(HttpStatusCode.Conflict, "invalid_state");
        await admin.PostAsJsonAsync($"/api/v1/documents/{id}/route/stages/{route.Stages[1].Id}/release", new { expectedVersion = 1 }, Ct).ShouldBeProblem(HttpStatusCode.Conflict, "concurrency");
        (await admin.PostAsJsonAsync($"/api/v1/documents/{id}/route/stages/{route.Stages[1].Id}/release", body, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetRoute(admin, id)).Current!.Stages.ShouldAllBe(s => s.Released);
    }

    [Fact]
    public async Task Ordered_mode_has_no_manual_release()
    {
        var id = await StartedAsync(api, "Route ordered no manual", "Ordered", [["employee"], ["vp"]]);
        var admin = await api.ClientAsAsync("fin-admin");
        var route = (await GetRoute(admin, id)).Current!;
        await admin.PostAsJsonAsync($"/api/v1/documents/{id}/route/stages/{route.Stages[1].Id}/release", new { expectedVersion = route.ConcurrencyToken }, Ct)
            .ShouldBeProblem(HttpStatusCode.Conflict, "invalid_state");
    }

    [Fact]
    public async Task Late_addition_to_a_running_route()
    {
        var id = await StartedAsync(api, "Route late add", "AnyOrder", [["employee"]]);
        var admin = await api.ClientAsAsync("fin-admin");
        var token = (await GetRoute(admin, id)).Current!.ConcurrencyToken;
        var url = $"/api/v1/documents/{id}/route/assignments";
        await admin.PostAsJsonAsync(url, new { userId = await U("employee"), expectedVersion = token }, Ct).ShouldBeProblem(HttpStatusCode.Conflict, "duplicate");
        await admin.PostAsJsonAsync(url, new { userId = await U("vp"), expectedVersion = 1u }, Ct).ShouldBeProblem(HttpStatusCode.Conflict, "concurrency");
        await admin.PostAsJsonAsync(url, new { userId = await U("vp"), stageId = Guid.NewGuid(), expectedVersion = token }, Ct).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "validation_error");
        await (await api.ClientAsAsync("creator")).PostAsJsonAsync(url, new { userId = await U("vp"), expectedVersion = token }, Ct).ShouldBeProblem(HttpStatusCode.Forbidden, "forbidden");

        (await admin.PostAsJsonAsync(url, new { userId = await U("vp"), expectedVersion = token }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var route = (await GetRoute(admin, id)).Current!;
        route.Stages.Count.ShouldBe(2);
        route.Stages[1].Released.ShouldBeFalse();                               // no spot yet
        (await PlaceField(admin, id, route.Of(await U("vp")).Id, y: 0.5)).EnsureSuccessStatusCode();
        (await GetRoute(admin, id)).Current!.Stages[1].Released.ShouldBeTrue();  // opens once the spot is placed (any-order)
        (await EventsAsync(admin, id)).ShouldContain("route.signer_added");
    }

    [Fact]
    public async Task Admin_replaces_a_signer_with_a_reason_and_the_place_keeps_its_stage_and_spot()
    {
        var id = await StartedAsync(api, "Route replace", "Ordered", [["employee"], ["vp"]]);
        var admin = await api.ClientAsAsync("fin-admin");
        var route = (await GetRoute(admin, id)).Current!;
        var old = route.Of(await U("employee"));
        var url = $"/api/v1/documents/{id}/route/assignments/{old.Id}/replace";
        await admin.PostAsJsonAsync(url, new { userId = await U("legal-employee"), expectedVersion = route.ConcurrencyToken }, Ct).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "validation_error");
        await admin.PostAsJsonAsync(url, new { userId = await U("vp"), reason = "on leave", expectedVersion = route.ConcurrencyToken }, Ct).ShouldBeProblem(HttpStatusCode.Conflict, "duplicate");
        await admin.PostAsJsonAsync(url, new { userId = await U("disabled"), reason = "on leave", expectedVersion = route.ConcurrencyToken }, Ct).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "validation_error");
        (await admin.PostAsJsonAsync(url, new { userId = await U("legal-employee"), reason = "on leave", expectedVersion = route.ConcurrencyToken }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var after = (await GetRoute(admin, id)).Current!;
        var replacement = after.Of(await U("legal-employee"));
        replacement.State.ShouldBe("to_sign"); replacement.Field.ShouldBe(old.Field);
        var closed = after.All.Single(a => a.Id == old.Id);
        closed.Status.ShouldBe("Replaced"); closed.ChangeReason.ShouldBe("on leave"); closed.ReplacedByDisplayName.ShouldBe("Ploy R.");
        // the replaced person loses the access the route gave; the new one gains it
        (await GetRoute(await api.ClientAsAsync("legal-employee"), id)).MyAssignment!.CanSign.ShouldBeTrue();
        (await (await api.ClientAsAsync("employee")).GetAsync($"/api/v1/documents/{id}/route", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await EventsAsync(admin, id)).ShouldContain("route.signer_replaced");
    }

    [Fact]
    public async Task Removing_a_signer_needs_a_reason_and_cannot_empty_the_route()
    {
        var id = await StartedAsync(api, "Route remove", "Ordered", [["employee", "legal-employee"], ["vp"]]);
        var admin = await api.ClientAsAsync("fin-admin");
        var route = (await GetRoute(admin, id)).Current!;
        string Url(Guid a) => $"/api/v1/documents/{id}/route/assignments/{a}/remove";
        await admin.PostAsJsonAsync(Url(route.Of(await U("vp")).Id), new { reason = " ", expectedVersion = route.ConcurrencyToken }, Ct).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "validation_error");
        await admin.PostAsJsonAsync(Url(route.Of(await U("vp")).Id), new { reason = "not needed", expectedVersion = route.ConcurrencyToken }, Ct).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "stage_empty");
        (await admin.PostAsJsonAsync(Url(route.Of(await U("legal-employee")).Id), new { reason = "not needed", expectedVersion = route.ConcurrencyToken }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var after = (await GetRoute(admin, id)).Current!;
        after.All.Single(a => a.UserId == route.Of(U("legal-employee").Result).UserId).Status.ShouldBe("Removed");
        (await (await api.ClientAsAsync("legal-employee")).GetAsync($"/api/v1/documents/{id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        await admin.PostAsJsonAsync(Url(route.Of(await U("legal-employee")).Id), new { reason = "again", expectedVersion = after.ConcurrencyToken }, Ct).ShouldBeProblem(HttpStatusCode.Conflict, "assignment_inactive");
    }

    [Fact]
    public async Task Non_viewers_get_the_neutral_404_on_every_route_endpoint()
    {
        var id = await StartedAsync(api, "Route 404", "Ordered", [["employee"]]);
        var stranger = await api.ClientAsAsync("legal-employee");
        var a = Guid.NewGuid();
        (await stranger.GetAsync($"/api/v1/documents/{id}/route", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        foreach (var (path, body) in new (string, object)[]
                 {
                     ("route/assignments", new { userId = a, expectedVersion = 1 }), ($"route/assignments/{a}/replace", new { userId = a, reason = "x", expectedVersion = 1 }),
                     ($"route/assignments/{a}/remove", new { reason = "x", expectedVersion = 1 }), ($"route/stages/{a}/release", new { expectedVersion = 1 }),
                     ("route/finalise", new { expectedVersion = 1 }), ("route/revisions", new { signers = Array.Empty<object>() }),
                 })
            await stranger.PostAsJsonAsync($"/api/v1/documents/{id}/{path}", body, Ct).ShouldBeProblem(HttpStatusCode.NotFound, "not_found");
        await stranger.PutAsJsonAsync($"/api/v1/documents/{id}/route/assignments/{a}/field", new { page = 1, x = 0.1, y = 0.1, w = 0.3, h = 0.1, expectedVersion = 1 }, Ct)
            .ShouldBeProblem(HttpStatusCode.NotFound, "not_found");
    }

    [Fact]
    public async Task A_route_that_is_not_final_can_be_marked_final_and_back()
    {
        var id = await StartedAsync(api, "Route final flag", "Ordered", [["employee"]], isFinal: false);
        var admin = await api.ClientAsAsync("fin-admin");
        var route = (await GetRoute(admin, id)).Current!;
        route.IsFinal.ShouldBeFalse();
        (await admin.PostAsJsonAsync($"/api/v1/documents/{id}/route/finalise", new { expectedVersion = route.ConcurrencyToken }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var final = (await GetRoute(admin, id)).Current!;
        final.IsFinal.ShouldBeTrue();
        (await admin.PostAsJsonAsync($"/api/v1/documents/{id}/route/finalise", new { isFinal = false, expectedVersion = final.ConcurrencyToken }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetRoute(admin, id)).Current!.IsFinal.ShouldBeFalse();
        (await GetRoute(admin, id)).Status.ShouldBe("InProgress");
    }
}
