using System.Net;
using System.Net.Http.Json;
using BplDocs.Domain.Organization;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;

namespace BplDocs.Integration.Tests.Api;

/// A role that carries RecordsAdministration but not AssignRestrictedRoles must not be able to touch roles that
/// carry AssignRestrictedRoles or ViewAllNoExclusions (privilege escalation), and every refusal is audited.
public class AdminRestrictedRoleApiTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private sealed record RoleDto(Guid Id, string Key);
    private sealed record MemDto(Guid Id, string RoleKey);

    private async Task<Guid> UserAsync(string key) =>
        (await api.CreateClient().GetFromJsonAsync<List<ApiFactory.DevUser>>("/api/v1/dev/users", Ct))!.Single(u => u.Key == key).Id;

    [Fact]
    public async Task Records_only_role_cannot_assign_remove_or_edit_privileged_roles_and_is_audited()
    {
        await using (var db = BplDocsDbContext.Create(api.ConnectionString))
        {
            await api.ClientAsAsync("records"); // ensure the database is migrated and seeded
            var role = new Role { Id = Guid.NewGuid(), Key = "records-only", NameEn = "Records only", NameTh = "เฉพาะเอกสาร", Capabilities = [Capability.RecordsAdministration] };
            db.Roles.Add(role);
            db.Memberships.Add(new Membership { UserId = await UserAsync("auditor"), RoleId = role.Id, DepartmentId = null });
            await db.SaveChangesAsync(Ct);
        }
        var records = await api.ClientAsAsync("records");
        var roles = (await records.GetFromJsonAsync<List<RoleDto>>("/api/v1/admin/roles", Ct))!;
        var holder = await api.ClientAsAsync("auditor");
        var creator = await UserAsync("creator");

        foreach (var key in new[] { "records-admin", "md" })
        {
            var r = await holder.PostAsJsonAsync("/api/v1/admin/memberships", new { userId = creator, roleId = roles.Single(x => x.Key == key).Id, departmentId = (Guid?)null }, Ct);
            r.StatusCode.ShouldBe(HttpStatusCode.Forbidden, key);
            (await r.Content.ReadAsStringAsync(Ct)).ShouldContain("restricted_role");
        }
        var mdMembership = (await records.GetFromJsonAsync<List<MemDto>>($"/api/v1/admin/memberships?userId={await UserAsync("md")}", Ct))!.Single();
        var del = await holder.DeleteAsync($"/api/v1/admin/memberships/{mdMembership.Id}", Ct);
        del.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await del.Content.ReadAsStringAsync(Ct)).ShouldContain("restricted_role");
        var edit = await holder.PutAsJsonAsync($"/api/v1/admin/roles/{roles.Single(x => x.Key == "records-admin").Id}", new { nameEn = "Hijacked", nameTh = "x", isEnabled = true }, Ct);
        edit.StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var audit = await records.GetStringAsync("/api/v1/admin/audit?type=admin.restricted_role_denied&pageSize=100", Ct);
        audit.ShouldContain(creator.ToString());
        audit.ShouldContain(roles.Single(x => x.Key == "md").Id.ToString());
        audit.ShouldContain("update_role");
        audit.ShouldContain("\"remove\"");
        audit.ShouldContain("\"assign\"");
        (await records.GetStringAsync("/api/v1/admin/roles", Ct)).ShouldNotContain("Hijacked");
    }
}
