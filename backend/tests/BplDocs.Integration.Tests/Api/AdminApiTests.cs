using System.Net;
using System.Net.Http.Json;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;

namespace BplDocs.Integration.Tests.Api;

public class AdminApiTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private sealed record RoleDto(Guid Id, string Key, bool IsRestricted);

    [Fact]
    public async Task Only_records_admin_with_restricted_capability_can_assign_md()
    {
        var records = await api.ClientAsAsync("records");
        var roles = await records.GetFromJsonAsync<List<RoleDto>>("/api/v1/admin/roles", Ct);
        var md = roles!.Single(r => r.Key == "md");
        var users = await records.GetFromJsonAsync<List<ApiFactory.DevUser>>("/api/v1/dev/users", Ct);
        var target = users!.Single(u => u.Key == "employee").Id;

        var finAdmin = await api.ClientAsAsync("fin-admin");
        var denied = await finAdmin.PostAsJsonAsync("/api/v1/admin/memberships", new { userId = target, roleId = md.Id, departmentId = (Guid?)null }, Ct);
        denied.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await denied.Content.ReadAsStringAsync(Ct)).ShouldContain("restricted_role");

        (await records.PostAsJsonAsync("/api/v1/admin/memberships", new { userId = target, roleId = md.Id, departmentId = (Guid?)null }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Created);
        var activity = await records.GetStringAsync("/api/v1/admin/audit?type=admin.membership_added", Ct);
        activity.ShouldContain(target.ToString());
    }

    [Fact]
    public async Task Tech_admin_cannot_change_document_types_or_see_documents()
    {
        var tech = await api.ClientAsAsync("tech");
        (await tech.GetAsync("/api/v1/admin/document-types", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var page = await tech.GetFromJsonAsync<DocumentApiTests.Page>("/api/v1/documents", Ct);
        page!.Total.ShouldBe(0);
    }

    [Fact]
    public async Task Disabling_a_user_takes_effect_on_their_next_request()
    {
        var victim = await api.ClientAsAsync("legal-employee");
        (await victim.GetAsync("/api/v1/me", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var records = await api.ClientAsAsync("records");
        var id = (await records.GetFromJsonAsync<List<ApiFactory.DevUser>>("/api/v1/dev/users", Ct))!.Single(u => u.Key == "legal-employee").Id;
        (await records.PutAsJsonAsync($"/api/v1/admin/users/{id}/active", new { isActive = false }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await victim.GetAsync("/api/v1/me", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }
}
