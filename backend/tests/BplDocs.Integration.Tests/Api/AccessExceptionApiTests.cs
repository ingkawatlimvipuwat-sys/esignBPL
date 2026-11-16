using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;
using static BplDocs.Integration.Tests.Api.DocumentApiTests;

namespace BplDocs.Integration.Tests.Api;

/// D-033: MDs, VPs and technical administrators handle cross-department access exceptions (and confirm drafts) and may
/// assign the MD role; nobody may give a restricted role to themselves. Their actions are visible in the document history.
public class AccessExceptionApiTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private sealed record IdOnly(Guid Id);
    private sealed record RoleRow(Guid Id, string Key);
    private sealed record MemRow(Guid Id, Guid UserId, string RoleKey);
    private sealed record Detail(uint ConcurrencyToken, string Status);

    private async Task<Guid> UserAsync(string key) =>
        (await api.CreateClient().GetFromJsonAsync<List<ApiFactory.DevUser>>("/api/v1/dev/users", Ct))!.Single(u => u.Key == key).Id;

    private async Task<Guid> RoleAsync(string key)
    {
        var records = await api.ClientAsAsync("records");
        return (await records.GetFromJsonAsync<List<RoleRow>>("/api/v1/admin/roles", Ct))!.Single(r => r.Key == key).Id;
    }

    /// A draft in the Legal department, registered by a Legal employee.
    private async Task<Guid> LegalDraftAsync(string title)
    {
        var legal = await api.ClientAsAsync("legal-employee");
        var (_, leg, memo) = await LookupsAsync(legal);
        return (await RegisterOkAsync(legal, leg, memo, TestPdfs.WithText(title), title)).Id;
    }

    private static Task<HttpResponseMessage> Grant(HttpClient c, Guid doc, string kind, Guid id) =>
        c.PostAsJsonAsync($"/api/v1/documents/{doc}/access", new { principalKind = kind, principalId = id, effect = "Grant", reason = "cross-check" }, Ct);

    private static async Task<string> TypeOf(HttpResponseMessage r)
    {
        using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync(Ct));
        return d.RootElement.TryGetProperty("type", out var t) ? t.GetString()! : "";
    }

    [Fact]
    public async Task Md_vp_and_tech_admin_manage_access_across_departments_and_viewers_see_it_in_history()
    {
        var docId = await LegalDraftAsync("Cross-department grant");
        var employee = await UserAsync("employee");   // Finance employee, cannot see the Legal draft
        foreach (var who in new[] { "md", "vp", "tech" })
        {
            var c = await api.ClientAsAsync(who);
            var added = await Grant(c, docId, "User", employee);
            added.StatusCode.ShouldBe(HttpStatusCode.Created, who + ": " + await added.Content.ReadAsStringAsync(Ct));
            var entry = (await added.Content.ReadFromJsonAsync<IdOnly>(Ct))!.Id;
            (await c.DeleteAsync($"/api/v1/documents/{docId}/access/{entry}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent, who);
        }

        // The creator (a viewer, not a manager) sees the grants and who made them.
        var creator = await api.ClientAsAsync("legal-employee");
        var activity = await creator.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{docId}/activity", Ct);
        var grants = activity.EnumerateArray().Where(e => e.GetProperty("eventType").GetString() == "access.granted").ToList();
        grants.Select(e => e.GetProperty("actorDisplayName").GetString()).ShouldBe(["Tech admin", "Wipa K. (VP)", "Prasert W. (MD)"], ignoreOrder: true);
        grants.ShouldAllBe(e => e.GetProperty("summary").GetProperty("reason").GetString() == "cross-check");
        activity.EnumerateArray().Count(e => e.GetProperty("eventType").GetString() == "access.revoked").ShouldBe(3);
    }

    [Fact]
    public async Task Employee_cannot_manage_access_and_vp_cannot_register_in_other_departments()
    {
        var docId = await LegalDraftAsync("No manager");
        var employee = await api.ClientAsAsync("employee");
        (await Grant(employee, docId, "User", await UserAsync("creator"))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        // A VP gains no right to register into other departments.
        var vp = await api.ClientAsAsync("vp");
        var (_, leg, memo) = await LookupsAsync(vp);
        (await RegisterAsync(vp, leg, memo, TestPdfs.WithText("vp upload"), "vp-reg-1")).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Tech_admin_cannot_see_documents_but_a_self_grant_works_and_is_flagged_for_everyone()
    {
        var docId = await LegalDraftAsync("Tech self grant");
        var tech = await api.ClientAsAsync("tech");
        (await tech.GetAsync($"/api/v1/documents/{docId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await tech.GetFromJsonAsync<JsonElement>("/api/v1/documents?q=Tech%20self", Ct)).GetProperty("total").GetInt32().ShouldBe(0);
        (await tech.PostAsJsonAsync($"/api/v1/documents/{docId}/confirm", new { classification = "Confidential", signatureMethod = "Electronic", expectedVersion = 0 }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);   // confirming needs view access too

        (await Grant(tech, docId, "User", await UserAsync("tech"))).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await tech.GetAsync($"/api/v1/documents/{docId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var creator = await api.ClientAsAsync("legal-employee");
        var activity = await creator.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{docId}/activity", Ct);
        var grant = activity.EnumerateArray().Single(e => e.GetProperty("eventType").GetString() == "access.granted");
        grant.GetProperty("summary").GetProperty("selfGrant").GetBoolean().ShouldBeTrue();
        grant.GetProperty("actorDisplayName").GetString().ShouldBe("Tech admin");
    }

    [Fact]
    public async Task Vp_confirms_a_draft_in_another_department_and_the_creator_sees_who_did_it()
    {
        var docId = await LegalDraftAsync("VP confirms");
        var vp = await api.ClientAsAsync("vp");
        var actions = await vp.GetFromJsonAsync<JsonElement>("/api/v1/my/actions", Ct);
        actions.GetProperty("items").EnumerateArray().ShouldContain(a => a.GetProperty("kind").GetString() == "confirm_registration" && a.GetProperty("documentId").GetGuid() == docId);
        var detail = (await vp.GetFromJsonAsync<Detail>($"/api/v1/documents/{docId}", Ct))!;
        (await PhysicalApiTests.AddSigner(await api.ClientAsAsync("legal-employee"), docId, new { externalName = "Somchai P." })).EnsureSuccessStatusCode();
        var ok = await vp.PostAsJsonAsync($"/api/v1/documents/{docId}/confirm", new { classification = "Confidential", signatureMethod = "Physical", expectedVersion = detail.ConcurrencyToken }, Ct);
        ok.StatusCode.ShouldBe(HttpStatusCode.OK, await ok.Content.ReadAsStringAsync(Ct));

        var creator = await api.ClientAsAsync("legal-employee");
        var activity = await creator.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{docId}/activity", Ct);
        activity.EnumerateArray().ShouldContain(e => e.GetProperty("eventType").GetString() == "document.confirmed"
                                                     && e.GetProperty("actorDisplayName").GetString() == "Wipa K. (VP)");
    }

    [Fact]
    public async Task Excluded_vp_cannot_manage_or_confirm()
    {
        var docId = await LegalDraftAsync("Excluded VP");
        var md = await api.ClientAsAsync("md");
        (await md.PostAsJsonAsync($"/api/v1/documents/{docId}/access", new { principalKind = "User", principalId = await UserAsync("vp-excluded"), effect = "Exclude", reason = "conflict" }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Created);
        var vpX = await api.ClientAsAsync("vp-excluded");
        (await Grant(vpX, docId, "User", await UserAsync("employee"))).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await vpX.PostAsJsonAsync($"/api/v1/documents/{docId}/confirm", new { classification = "Confidential", signatureMethod = "Electronic", expectedVersion = 0 }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Md_vp_and_tech_admin_assign_and_remove_the_md_role_but_only_that_role()
    {
        var mdRole = await RoleAsync("md");
        var vpRole = await RoleAsync("vp");
        var recordsRole = await RoleAsync("records-admin");
        var target = await UserAsync("auditor");
        foreach (var who in new[] { "vp", "tech", "md" })
        {
            var c = await api.ClientAsAsync(who);
            var add = await c.PostAsJsonAsync("/api/v1/admin/memberships", new { userId = target, roleId = mdRole, departmentId = (Guid?)null }, Ct);
            add.StatusCode.ShouldBe(HttpStatusCode.Created, who + ": " + await add.Content.ReadAsStringAsync(Ct));
            var id = (await add.Content.ReadFromJsonAsync<IdOnly>(Ct))!.Id;
            var listed = (await c.GetFromJsonAsync<List<MemRow>>($"/api/v1/admin/memberships?userId={target}", Ct))!;
            listed.ShouldContain(m => m.Id == id);
            listed.ShouldAllBe(m => m.RoleKey == "md");   // other memberships of the person are not theirs to manage
            (await c.DeleteAsync($"/api/v1/admin/memberships/{id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent, who);

            foreach (var other in new[] { vpRole, recordsRole })
                (await c.PostAsJsonAsync("/api/v1/admin/memberships", new { userId = target, roleId = other, departmentId = (Guid?)null }, Ct))
                    .StatusCode.ShouldBe(HttpStatusCode.Forbidden, who);
        }
        var employee = await api.ClientAsAsync("employee");
        var denied = await employee.PostAsJsonAsync("/api/v1/admin/memberships", new { userId = target, roleId = mdRole, departmentId = (Guid?)null }, Ct);
        denied.StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var records = await api.ClientAsAsync("records");
        var audit = await records.GetStringAsync("/api/v1/admin/audit?type=admin.membership_added&pageSize=100", Ct);
        audit.ShouldContain(target.ToString());
    }

    [Fact]
    public async Task Nobody_can_give_a_restricted_role_to_themselves_and_the_attempt_is_audited()
    {
        var mdRole = await RoleAsync("md");
        foreach (var who in new[] { "vp", "tech", "records" })
        {
            var c = await api.ClientAsAsync(who);
            var self = await UserAsync(who);
            var r = await c.PostAsJsonAsync("/api/v1/admin/memberships", new { userId = self, roleId = mdRole, departmentId = (Guid?)null }, Ct);
            r.StatusCode.ShouldBe(HttpStatusCode.Forbidden, who);
            (await TypeOf(r)).ShouldBe("self_assignment", who);
        }
        var records = await api.ClientAsAsync("records");
        var audit = await records.GetStringAsync("/api/v1/admin/audit?type=admin.restricted_role_denied&pageSize=100", Ct);
        audit.ShouldContain("self_assign");
        audit.ShouldContain((await UserAsync("vp")).ToString());
    }
}
