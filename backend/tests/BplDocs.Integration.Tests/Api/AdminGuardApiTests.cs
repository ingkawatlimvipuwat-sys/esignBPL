using System.Net;
using System.Net.Http.Json;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;

namespace BplDocs.Integration.Tests.Api;

/// Lock-out protections. Each test mutates the fixture database, so the tests avoid sharing users.
public class AdminGuardApiTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private sealed record RoleDto(Guid Id, string Key);
    private sealed record MemDto(Guid Id, string RoleKey, Guid? DepartmentId);

    private async Task<Guid> UserAsync(string key) =>
        (await api.CreateClient().GetFromJsonAsync<List<ApiFactory.DevUser>>("/api/v1/dev/users", Ct))!.Single(u => u.Key == key).Id;
    private static async Task<string> Body(HttpResponseMessage r) => await r.Content.ReadAsStringAsync(Ct);

    [Fact]
    public async Task Cannot_lock_yourself_out()
    {
        var records = await api.ClientAsAsync("records");
        var me = await UserAsync("records");
        var own = (await records.GetFromJsonAsync<List<MemDto>>($"/api/v1/admin/memberships?userId={me}", Ct))!.Single();
        var removal = await records.DeleteAsync($"/api/v1/admin/memberships/{own.Id}", Ct);
        removal.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await Body(removal)).ShouldContain("self_lockout");
        var off = await records.PutAsJsonAsync($"/api/v1/admin/users/{me}/active", new { isActive = false }, Ct);
        off.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await Body(off)).ShouldContain("self_lockout");
    }

    [Fact]
    public async Task Last_holder_of_md_or_records_administration_cannot_be_removed_or_deactivated()
    {
        var records = await api.ClientAsAsync("records");
        var md = await UserAsync("md");
        var mdMembership = (await records.GetFromJsonAsync<List<MemDto>>($"/api/v1/admin/memberships?userId={md}", Ct))!.Single();
        var removal = await records.DeleteAsync($"/api/v1/admin/memberships/{mdMembership.Id}", Ct);
        removal.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await Body(removal)).ShouldContain("last_holder");

        var tech = await api.ClientAsAsync("tech");   // SystemAdministration may (de)activate users
        foreach (var key in new[] { "md", "records" })
        {
            var r = await tech.PutAsJsonAsync($"/api/v1/admin/users/{await UserAsync(key)}/active", new { isActive = false }, Ct);
            r.StatusCode.ShouldBe(HttpStatusCode.Conflict, key);
            (await Body(r)).ShouldContain("last_holder");
        }
        // a technical administrator sees users and may manage MD memberships (D-033), but the last MD stays protected
        (await tech.GetAsync("/api/v1/admin/users?q=Prasert", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var techRemoval = await tech.DeleteAsync($"/api/v1/admin/memberships/{mdMembership.Id}", Ct);
        techRemoval.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await Body(techRemoval)).ShouldContain("last_holder");
        // ...and cannot touch the records administrator's membership at all (not a restricted role)
        var recordsMembership = (await records.GetFromJsonAsync<List<MemDto>>($"/api/v1/admin/memberships?userId={await UserAsync("records")}", Ct))!.Single();
        (await tech.DeleteAsync($"/api/v1/admin/memberships/{recordsMembership.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Protected_roles_cannot_be_disabled_and_a_second_holder_allows_removal()
    {
        var records = await api.ClientAsAsync("records");
        var roles = await records.GetFromJsonAsync<List<RoleDto>>("/api/v1/admin/roles", Ct);
        var mdRole = roles!.Single(r => r.Key == "md");
        var res = await records.PutAsJsonAsync($"/api/v1/admin/roles/{mdRole.Id}", new { nameEn = "MD", nameTh = "MD", isEnabled = false }, Ct);
        res.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await Body(res)).ShouldContain("protected_role");

        // second MD: the first can then be removed
        var vp = await UserAsync("vp");
        (await records.PostAsJsonAsync("/api/v1/admin/memberships", new { userId = vp, roleId = mdRole.Id, departmentId = (Guid?)null }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);
        var md = await UserAsync("md");
        var m = (await records.GetFromJsonAsync<List<MemDto>>($"/api/v1/admin/memberships?userId={md}", Ct))!.Single();
        (await records.DeleteAsync($"/api/v1/admin/memberships/{m.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact]
    public async Task Last_system_administrator_cannot_be_removed_or_deactivated()
    {
        var records = await api.ClientAsAsync("records");
        var tech = await UserAsync("tech");
        var off = await records.PutAsJsonAsync($"/api/v1/admin/users/{tech}/active", new { isActive = false }, Ct);
        off.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await Body(off)).ShouldContain("last_holder");
        var m = (await records.GetFromJsonAsync<List<MemDto>>($"/api/v1/admin/memberships?userId={tech}", Ct))!.Single();
        var del = await records.DeleteAsync($"/api/v1/admin/memberships/{m.Id}", Ct);
        del.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await Body(del)).ShouldContain("last_holder");
    }

    [Fact]
    public async Task System_administration_role_cannot_be_disabled()
    {
        var records = await api.ClientAsAsync("records");
        var role = (await records.GetFromJsonAsync<List<RoleDto>>("/api/v1/admin/roles", Ct))!.Single(r => r.Key == "tech-admin");
        var res = await records.PutAsJsonAsync($"/api/v1/admin/roles/{role.Id}", new { nameEn = "Technical administrator", nameTh = "x", isEnabled = false }, Ct);
        res.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await Body(res)).ShouldContain("protected_role");
    }
}
