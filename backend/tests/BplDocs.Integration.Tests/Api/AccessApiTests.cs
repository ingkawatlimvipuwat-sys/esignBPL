using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BplDocs.Domain.Organization;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using static BplDocs.Integration.Tests.Api.DocumentApiTests;

namespace BplDocs.Integration.Tests.Api;

public class AccessApiTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private sealed record Principal(Guid Id, string Kind, string DisplayName, string? Key);
    private sealed record IdOnly(Guid Id);

    private async Task<Guid> UserIdAsync(HttpClient c, string key) =>
        (await c.GetFromJsonAsync<List<ApiFactory.DevUser>>("/api/v1/dev/users", Ct))!.Single(u => u.Key == key).Id;

    private async Task<Guid> NewDocAsync(string key)
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        return (await (await RegisterAsync(creator, fin, memo, TestPdfs.WithText("acc"), key)).Content.ReadFromJsonAsync<Created>(Ct))!.Id;
    }

    private static Task<HttpResponseMessage> PostAccess(HttpClient c, Guid doc, string kind, Guid id, string effect, string? reason) =>
        c.PostAsJsonAsync($"/api/v1/documents/{doc}/access", new { principalKind = kind, principalId = id, effect, reason }, Ct);

    private static async Task<string> TypeOf(HttpResponseMessage r)
    {
        using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync(Ct));
        return d.RootElement.TryGetProperty("type", out var t) ? t.GetString()! : "";
    }

    [Fact]
    public async Task Excluded_vp_loses_access_on_every_surface_md_keeps_it()
    {
        var docId = await NewDocAsync("acc-1");
        var admin = await api.ClientAsAsync("fin-admin");
        var vpX = await UserIdAsync(admin, "vp-excluded");
        (await PostAccess(admin, docId, "User", vpX, "Exclude", "conflict of interest")).StatusCode.ShouldBe(HttpStatusCode.Created);

        var vp = await api.ClientAsAsync("vp-excluded");
        (await vp.GetAsync($"/api/v1/documents/{docId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await vp.GetFromJsonAsync<Page>("/api/v1/documents?q=acc", Ct))!.Items.ShouldNotContain(i => i.Id == docId);
        (await vp.GetAsync($"/api/v1/documents/{docId}/activity", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var md = await api.ClientAsAsync("md");
        (await md.GetAsync($"/api/v1/documents/{docId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var otherVp = await api.ClientAsAsync("vp");
        (await otherVp.GetAsync($"/api/v1/documents/{docId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Md_user_and_md_role_cannot_be_excluded()
    {
        var docId = await NewDocAsync("acc-2");
        var admin = await api.ClientAsAsync("fin-admin");
        var md = await UserIdAsync(admin, "md");
        var r = await PostAccess(admin, docId, "User", md, "Exclude", "x");
        r.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TypeOf(r)).ShouldBe("md_cannot_be_excluded");

        var role = (await admin.GetFromJsonAsync<List<Principal>>("/api/v1/principals?q=md", Ct))!.Single(p => p.Kind == "Role" && p.Key == "md");
        var r2 = await PostAccess(admin, docId, "Role", role.Id, "Exclude", "x");
        r2.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await TypeOf(r2)).ShouldBe("md_cannot_be_excluded");
    }

    [Fact]
    public async Task Exclusion_needs_reason_and_existing_principal()
    {
        var docId = await NewDocAsync("acc-6");
        var admin = await api.ClientAsAsync("fin-admin");
        var vp = await UserIdAsync(admin, "vp");
        (await PostAccess(admin, docId, "User", vp, "Exclude", "  ")).StatusCode.ShouldBe((HttpStatusCode)422);
        (await PostAccess(admin, docId, "User", vp, "Exclude", new string('x', 501))).StatusCode.ShouldBe((HttpStatusCode)422);
        (await PostAccess(admin, docId, "User", Guid.NewGuid(), "Grant", null)).StatusCode.ShouldBe((HttpStatusCode)422);
        (await PostAccess(admin, docId, "User", await UserIdAsync(admin, "disabled"), "Grant", null)).StatusCode.ShouldBe((HttpStatusCode)422);
    }

    [Fact]
    public async Task Duplicate_entry_and_grant_while_excluded_are_conflicts_and_revoke_twice_is_404()
    {
        var docId = await NewDocAsync("acc-7");
        var admin = await api.ClientAsAsync("fin-admin");
        var vp = await UserIdAsync(admin, "vp");
        var first = await PostAccess(admin, docId, "User", vp, "Exclude", "r");
        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        var dup = await PostAccess(admin, docId, "User", vp, "Exclude", "r");
        dup.StatusCode.ShouldBe(HttpStatusCode.Conflict); (await TypeOf(dup)).ShouldBe("duplicate");
        var grant = await PostAccess(admin, docId, "User", vp, "Grant", null);
        grant.StatusCode.ShouldBe(HttpStatusCode.Conflict); (await TypeOf(grant)).ShouldBe("principal_excluded");

        var entry = (await first.Content.ReadFromJsonAsync<IdOnly>(Ct))!.Id;
        (await admin.DeleteAsync($"/api/v1/documents/{docId}/access/{entry}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await admin.DeleteAsync($"/api/v1/documents/{docId}/access/{entry}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Creator_cannot_exclude_directly_but_can_request_and_admin_applies()
    {
        var docId = await NewDocAsync("acc-3");
        var creator = await api.ClientAsAsync("creator");
        var target = await UserIdAsync(creator, "vp");
        (await PostAccess(creator, docId, "User", target, "Exclude", "r")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var req = await creator.PostAsJsonAsync($"/api/v1/documents/{docId}/exclusion-requests", new { targetUserId = target, reason = "supplier related" }, Ct);
        req.StatusCode.ShouldBe(HttpStatusCode.Created);
        var rid = (await req.Content.ReadFromJsonAsync<IdOnly>(Ct))!.Id;

        // a second pending request for the same person is a duplicate
        (await creator.PostAsJsonAsync($"/api/v1/documents/{docId}/exclusion-requests", new { targetUserId = target, reason = "again" }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Conflict);
        // the requester cannot decide it
        (await creator.PostAsync($"/api/v1/exclusion-requests/{rid}/apply", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var admin = await api.ClientAsAsync("fin-admin");
        (await admin.PostAsync($"/api/v1/exclusion-requests/{rid}/apply", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await admin.PostAsync($"/api/v1/exclusion-requests/{rid}/apply", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var vp = await api.ClientAsAsync("vp");
        (await vp.GetAsync($"/api/v1/documents/{docId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        var activity = await admin.GetStringAsync($"/api/v1/documents/{docId}/activity", Ct);
        activity.ShouldContain("exclusion.requested"); activity.ShouldContain("exclusion.applied"); activity.ShouldContain("access.excluded");
    }

    [Fact]
    public async Task Exclusion_request_rules_md_target_decline_note_and_non_creator()
    {
        var docId = await NewDocAsync("acc-8");
        var creator = await api.ClientAsAsync("creator");
        var md = await UserIdAsync(creator, "md");
        (await creator.PostAsJsonAsync($"/api/v1/documents/{docId}/exclusion-requests", new { targetUserId = md, reason = "r" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await creator.PostAsJsonAsync($"/api/v1/documents/{docId}/exclusion-requests", new { targetUserId = Guid.NewGuid(), reason = "r" }, Ct)).StatusCode.ShouldBe((HttpStatusCode)422);
        var vp = await UserIdAsync(creator, "vp");
        (await creator.PostAsJsonAsync($"/api/v1/documents/{docId}/exclusion-requests", new { targetUserId = vp, reason = "" }, Ct)).StatusCode.ShouldBe((HttpStatusCode)422);

        var admin = await api.ClientAsAsync("fin-admin");   // can view (dept admin) but is not the creator
        (await admin.PostAsJsonAsync($"/api/v1/documents/{docId}/exclusion-requests", new { targetUserId = vp, reason = "r" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await (await api.ClientAsAsync("employee")).PostAsJsonAsync($"/api/v1/documents/{docId}/exclusion-requests", new { targetUserId = vp, reason = "r" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        var rid = (await (await creator.PostAsJsonAsync($"/api/v1/documents/{docId}/exclusion-requests", new { targetUserId = vp, reason = "r" }, Ct)).Content.ReadFromJsonAsync<IdOnly>(Ct))!.Id;
        (await admin.PostAsJsonAsync($"/api/v1/exclusion-requests/{rid}/decline", new { note = " " }, Ct)).StatusCode.ShouldBe((HttpStatusCode)422);
        (await admin.PostAsJsonAsync($"/api/v1/exclusion-requests/{rid}/decline", new { note = "not warranted" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await (await api.ClientAsAsync("vp")).GetAsync($"/api/v1/documents/{docId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await admin.GetStringAsync($"/api/v1/documents/{docId}/activity", Ct)).ShouldContain("exclusion.declined");
        // the requester sees their own request with its decision; the admin sees all
        (await creator.GetStringAsync($"/api/v1/documents/{docId}/exclusion-requests", Ct)).ShouldContain("not warranted");
    }

    private async Task WithDbAsync(Func<BplDocsDbContext, Task> work)
    {
        using var scope = api.Services.CreateScope();
        await work(scope.ServiceProvider.GetRequiredService<BplDocsDbContext>());
    }

    [Fact]
    public async Task Target_of_an_exclusion_request_cannot_see_or_decide_it_but_another_admin_can()
    {
        var docId = await NewDocAsync("acc-14");
        var creator = await api.ClientAsAsync("creator");
        var nok = await UserIdAsync(creator, "fin-admin");
        var rid = (await (await creator.PostAsJsonAsync($"/api/v1/documents/{docId}/exclusion-requests", new { targetUserId = nok, reason = "conflict" }, Ct)).Content.ReadFromJsonAsync<IdOnly>(Ct))!.Id;

        var target = await api.ClientAsAsync("fin-admin");
        (await target.GetStringAsync($"/api/v1/documents/{docId}/exclusion-requests", Ct)).ShouldNotContain(rid.ToString());
        (await target.GetStringAsync("/api/v1/my/actions", Ct)).ShouldNotContain(rid.ToString());
        var activity = await target.GetStringAsync($"/api/v1/documents/{docId}/activity", Ct);
        activity.ShouldNotContain("exclusion.requested");
        var decline = await target.PostAsJsonAsync($"/api/v1/exclusion-requests/{rid}/decline", new { note = "no" }, Ct);
        decline.StatusCode.ShouldBe(HttpStatusCode.Forbidden); (await TypeOf(decline)).ShouldBe("conflict_of_interest");
        (await target.PostAsync($"/api/v1/exclusion-requests/{rid}/apply", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var other = await api.ClientAsAsync("fin-admin-2");
        (await other.GetStringAsync($"/api/v1/documents/{docId}/exclusion-requests", Ct)).ShouldContain(rid.ToString());
        (await other.GetStringAsync("/api/v1/my/actions", Ct)).ShouldContain(rid.ToString());
        (await other.GetStringAsync($"/api/v1/documents/{docId}/activity", Ct)).ShouldContain("exclusion.requested");
        (await other.PostAsync($"/api/v1/exclusion-requests/{rid}/apply", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await target.GetAsync($"/api/v1/documents/{docId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Concurrent_identical_grants_yield_exactly_one_active_entry()
    {
        var docId = await NewDocAsync("acc-15");
        var admin = await api.ClientAsAsync("fin-admin");
        var target = await UserIdAsync(admin, "legal-employee");
        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => PostAccess(admin, docId, "User", target, "Grant", null)));
        results.Count(r => r.StatusCode == HttpStatusCode.Created).ShouldBe(1);
        results.Count(r => r.StatusCode == HttpStatusCode.Conflict).ShouldBe(7);
        using var d = JsonDocument.Parse(await admin.GetStringAsync($"/api/v1/documents/{docId}/access", Ct));
        d.RootElement.GetProperty("grants").GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task Excluding_a_role_without_md_capability_that_an_md_holds_warns()
    {
        var roleId = Guid.NewGuid();
        await WithDbAsync(async db =>
        {
            db.Roles.Add(new Role { Id = roleId, Key = "ops-test", NameEn = "Ops test role", NameTh = "ops" });
            var md = await db.Users.SingleAsync(u => u.Subject == "md", Ct);
            db.Memberships.Add(new Membership { UserId = md.Id, RoleId = roleId });
            await db.SaveChangesAsync(Ct);
        });
        var docId = await NewDocAsync("acc-16");
        var admin = await api.ClientAsAsync("fin-admin");
        var r = await PostAccess(admin, docId, "Role", roleId, "Exclude", "ops");
        r.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await r.Content.ReadAsStringAsync(Ct)).ShouldContain("md_members_unaffected");
    }

    [Fact]
    public async Task Apply_for_a_target_who_is_no_longer_eligible_is_409_and_declines_the_request()
    {
        var uid = Guid.NewGuid();
        await WithDbAsync(async db =>
        {
            db.Users.Add(new User { Id = uid, Issuer = "dev", Subject = "temp-" + uid, DisplayName = "Temp Target", IsActive = true });
            await db.SaveChangesAsync(Ct);
        });
        var docId = await NewDocAsync("acc-17");
        var creator = await api.ClientAsAsync("creator");
        var rid = (await (await creator.PostAsJsonAsync($"/api/v1/documents/{docId}/exclusion-requests", new { targetUserId = uid, reason = "r" }, Ct)).Content.ReadFromJsonAsync<IdOnly>(Ct))!.Id;
        await WithDbAsync(async db => await db.Users.Where(u => u.Id == uid).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, false), Ct));

        var admin = await api.ClientAsAsync("fin-admin");
        var r = await admin.PostAsync($"/api/v1/exclusion-requests/{rid}/apply", null, Ct);
        r.StatusCode.ShouldBe(HttpStatusCode.Conflict); (await TypeOf(r)).ShouldBe("target_no_longer_eligible");
        var list = await admin.GetStringAsync($"/api/v1/documents/{docId}/exclusion-requests", Ct);
        list.ShouldContain("Declined"); list.ShouldContain("target_no_longer_eligible");
        (await admin.GetStringAsync($"/api/v1/documents/{docId}/activity", Ct)).ShouldContain("exclusion.declined");
        (await admin.PostAsync($"/api/v1/exclusion-requests/{rid}/apply", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Revoking_restores_access_and_history_is_kept()
    {
        var docId = await NewDocAsync("acc-4");
        var admin = await api.ClientAsAsync("fin-admin");
        var vpId = await UserIdAsync(admin, "vp");
        var entry = await (await PostAccess(admin, docId, "User", vpId, "Exclude", "temp")).Content.ReadFromJsonAsync<IdOnly>(Ct);
        (await admin.DeleteAsync($"/api/v1/documents/{docId}/access/{entry!.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var vp = await api.ClientAsAsync("vp");
        (await vp.GetAsync($"/api/v1/documents/{docId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var activity = await admin.GetStringAsync($"/api/v1/documents/{docId}/activity", Ct);
        activity.ShouldContain("access.excluded"); activity.ShouldContain("access.revoked");
    }

    [Fact]
    public async Task Group_grant_lets_auditor_in_and_effective_viewers_lists_them()
    {
        var docId = await NewDocAsync("acc-5");
        var admin = await api.ClientAsAsync("fin-admin");
        var groups = await admin.GetFromJsonAsync<List<Principal>>("/api/v1/principals?q=audit", Ct);
        var g = groups!.First(p => p.Kind == "Group");
        (await PostAccess(admin, docId, "Group", g.Id, "Grant", null)).StatusCode.ShouldBe(HttpStatusCode.Created);
        var auditor = await api.ClientAsAsync("auditor");
        (await auditor.GetAsync($"/api/v1/documents/{docId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var eff = await admin.GetStringAsync($"/api/v1/documents/{docId}/access/effective", Ct);
        eff.ShouldContain("Anan C.");
        eff.ShouldNotContain("Tech admin");
    }

    [Fact]
    public async Task Effective_viewers_apply_exclusions_and_report_the_reason()
    {
        var docId = await NewDocAsync("acc-9");
        var admin = await api.ClientAsAsync("fin-admin");
        (await PostAccess(admin, docId, "User", await UserIdAsync(admin, "vp-excluded"), "Exclude", "r")).EnsureSuccessStatusCode();
        using var d = JsonDocument.Parse(await admin.GetStringAsync($"/api/v1/documents/{docId}/access/effective", Ct));
        var people = d.RootElement.GetProperty("people").EnumerateArray().ToDictionary(p => p.GetProperty("displayName").GetString()!, p => p.GetProperty("via").GetString()!);
        people["Prasert W. (MD)"].ShouldBe("md");
        people["Wipa K. (VP)"].ShouldBe("vp");
        people["Nok T."].ShouldBe("department_admin");
        people["Pim S."].ShouldBe("creator");
        people.ShouldNotContainKey("Kanya R. (VP)");        // excluded VP
        people.ShouldNotContainKey("Tech admin");           // no business visibility
        people.ShouldNotContainKey("Former employee");      // inactive
        people.ShouldNotContainKey("Krit W.");              // plain colleague
        d.RootElement.GetProperty("truncated").GetBoolean().ShouldBeFalse();
        d.RootElement.GetProperty("count").GetInt32().ShouldBe(people.Count);
        // not a manager
        (await (await api.ClientAsAsync("creator")).GetAsync($"/api/v1/documents/{docId}/access/effective", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await (await api.ClientAsAsync("employee")).GetAsync($"/api/v1/documents/{docId}/access/effective", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Viewers_who_cannot_manage_see_policy_grants_and_the_exclusion_list()
    {
        var docId = await NewDocAsync("acc-10");
        var admin = await api.ClientAsAsync("fin-admin");
        (await PostAccess(admin, docId, "User", await UserIdAsync(admin, "vp-excluded"), "Exclude", "secret reason")).EnsureSuccessStatusCode();
        var creator = await api.ClientAsAsync("creator");
        var body = await creator.GetStringAsync($"/api/v1/documents/{docId}/access", Ct);
        using var d = JsonDocument.Parse(body);
        d.RootElement.GetProperty("canManage").GetBoolean().ShouldBeFalse();
        d.RootElement.GetProperty("exclusionCount").GetInt32().ShouldBe(1);
        d.RootElement.GetProperty("exclusions")[0].GetProperty("displayName").GetString().ShouldBe("Kanya R. (VP)");
        body.ShouldContain("secret reason");
        d.RootElement.GetProperty("policy").EnumerateArray().Select(p => p.GetProperty("kind").GetString()).ShouldBe(["md", "vp", "deptAdmins", "creator", "signatories"]);
        // the excluded person still cannot open the access panel at all
        (await (await api.ClientAsAsync("vp-excluded")).GetAsync($"/api/v1/documents/{docId}/access", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        using var m = JsonDocument.Parse(await admin.GetStringAsync($"/api/v1/documents/{docId}/access", Ct));
        m.RootElement.GetProperty("exclusions")[0].GetProperty("displayName").GetString().ShouldBe("Kanya R. (VP)");
        var policy = m.RootElement.GetProperty("policy").EnumerateArray().ToDictionary(p => p.GetProperty("kind").GetString()!, p => p.GetProperty("count").GetInt32());
        policy["md"].ShouldBe(1); policy["vp"].ShouldBe(2); policy["deptAdmins"].ShouldBe(2); policy["creator"].ShouldBe(1); policy["signatories"].ShouldBe(0);

        (await (await api.ClientAsAsync("employee")).GetAsync($"/api/v1/documents/{docId}/access", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Self_grant_is_flagged_in_the_audit_summary()
    {
        var docId = await NewDocAsync("acc-11");
        var records = await api.ClientAsAsync("records");   // D-007: manages access without view access
        (await records.GetAsync($"/api/v1/documents/{docId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await PostAccess(records, docId, "User", await UserIdAsync(records, "records"), "Grant", "needs access")).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await records.GetAsync($"/api/v1/documents/{docId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var activity = await records.GetStringAsync($"/api/v1/documents/{docId}/activity", Ct);
        activity.ShouldContain("\"selfGrant\":true");
        // a grant to somebody else carries no flag
        var docB = await NewDocAsync("acc-12");
        (await PostAccess(records, docB, "User", await UserIdAsync(records, "employee"), "Grant", null)).EnsureSuccessStatusCode();
        (await (await api.ClientAsAsync("employee")).GetAsync($"/api/v1/documents/{docB}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await (await api.ClientAsAsync("fin-admin")).GetStringAsync($"/api/v1/documents/{docB}/activity", Ct)).ShouldNotContain("selfGrant");
    }

    [Fact]
    public async Task Bad_enums_and_unauthorised_callers()
    {
        var docId = await NewDocAsync("acc-13");
        var admin = await api.ClientAsAsync("fin-admin");
        var r = await admin.PostAsJsonAsync($"/api/v1/documents/{docId}/access", new { principalId = Guid.NewGuid(), effect = "Grant" }, Ct);
        r.StatusCode.ShouldBe((HttpStatusCode)422);
        (await admin.PostAsJsonAsync($"/api/v1/documents/{docId}/access", new { principalKind = 0, principalId = Guid.NewGuid(), effect = "Grant" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await PostAccess(await api.ClientAsAsync("employee"), docId, "User", Guid.NewGuid(), "Grant", null)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await (await api.ClientAsAsync("employee")).DeleteAsync($"/api/v1/documents/{docId}/access/{Guid.NewGuid()}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await admin.DeleteAsync($"/api/v1/documents/{docId}/access/{Guid.NewGuid()}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Principal_lookup_requires_two_characters_and_caps_results()
    {
        var c = await api.ClientAsAsync("employee");
        (await c.GetAsync("/api/v1/principals?q=a", Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var found = await c.GetFromJsonAsync<List<Principal>>("/api/v1/principals?q=nok", Ct);
        found!.Single().DisplayName.ShouldBe("Nok T.");
        (await c.GetFromJsonAsync<List<Principal>>("/api/v1/principals?q=%25%25", Ct))!.ShouldBeEmpty();   // LIKE metacharacters are literal
        (await c.GetFromJsonAsync<List<Principal>>("/api/v1/principals?q=former", Ct))!.ShouldBeEmpty();  // inactive users are not offered
        (await c.GetFromJsonAsync<List<Principal>>("/api/v1/principals?q=ad", Ct))!.Count.ShouldBeLessThanOrEqualTo(20);
    }

    [Fact]
    public async Task Saved_views_are_owner_only_bounded_and_validated()
    {
        var a = await api.ClientAsAsync("legal-employee");
        var b = await api.ClientAsAsync("employee");
        var created = await a.PostAsJsonAsync("/api/v1/saved-views", new { name = "My contracts", query = new { q = "contract", status = "Registered" } }, Ct);
        created.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = (await created.Content.ReadFromJsonAsync<IdOnly>(Ct))!.Id;

        (await a.GetStringAsync("/api/v1/saved-views", Ct)).ShouldContain("My contracts");
        (await b.GetStringAsync("/api/v1/saved-views", Ct)).ShouldNotContain("My contracts");
        (await b.DeleteAsync($"/api/v1/saved-views/{id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await b.PutAsJsonAsync($"/api/v1/saved-views/{id}", new { name = "hijack", query = new { } }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await a.PutAsJsonAsync($"/api/v1/saved-views/{id}", new { name = "Renamed", query = new { q = "x" } }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await a.GetStringAsync("/api/v1/saved-views", Ct)).ShouldContain("Renamed");

        (await a.PostAsJsonAsync("/api/v1/saved-views", new { name = "", query = new { } }, Ct)).StatusCode.ShouldBe((HttpStatusCode)422);
        (await a.PostAsJsonAsync("/api/v1/saved-views", new { name = new string('n', 61), query = new { } }, Ct)).StatusCode.ShouldBe((HttpStatusCode)422);
        (await a.PostAsJsonAsync("/api/v1/saved-views", new { name = "arr", query = new[] { 1 } }, Ct)).StatusCode.ShouldBe((HttpStatusCode)422);
        (await a.PostAsJsonAsync("/api/v1/saved-views", new { name = "big", query = new { q = new string('x', 5000) } }, Ct)).StatusCode.ShouldBe((HttpStatusCode)422);

        (await a.DeleteAsync($"/api/v1/saved-views/{id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        for (var i = 0; i < 30; i++) (await a.PostAsJsonAsync("/api/v1/saved-views", new { name = "v" + i, query = new { } }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await a.PostAsJsonAsync("/api/v1/saved-views", new { name = "one too many", query = new { } }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }
}
