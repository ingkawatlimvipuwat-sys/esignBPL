using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;
using static BplDocs.Integration.Tests.Api.DocumentApiTests;

namespace BplDocs.Integration.Tests.Api;

public class AdminOrganizationApiTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private sealed record RoleDto(Guid Id, string Key, bool IsRestricted, bool IsEnabled, List<string> Capabilities, int MemberCount);
    private sealed record DeptDto(Guid Id, string Code, bool IsActive);
    private sealed record MemDto(Guid Id, Guid UserId, string RoleKey, Guid? DepartmentId);
    private sealed record AuditPage(List<AuditItem> Items, int Total);
    private sealed record AuditItem(string EventType, JsonElement Summary);

    private async Task<Guid> UserAsync(string key) =>
        (await api.CreateClient().GetFromJsonAsync<List<ApiFactory.DevUser>>("/api/v1/dev/users", Ct))!.Single(u => u.Key == key).Id;
    private static async Task<List<RoleDto>> RolesAsync(HttpClient c) => (await c.GetFromJsonAsync<List<RoleDto>>("/api/v1/admin/roles", Ct))!;
    private static async Task<Guid> RoleIdAsync(HttpClient c, string key) => (await RolesAsync(c)).Single(r => r.Key == key).Id;
    private static async Task<Guid> DeptIdAsync(HttpClient c, string code) =>
        (await c.GetFromJsonAsync<List<DeptDto>>("/api/v1/admin/departments", Ct))!.Single(d => d.Code == code).Id;
    private static Task<HttpResponseMessage> AddAsync(HttpClient c, Guid user, Guid role, Guid? dept) =>
        c.PostAsJsonAsync("/api/v1/admin/memberships", new { userId = user, roleId = role, departmentId = dept }, Ct);
    private static async Task<string> Body(HttpResponseMessage r) => await r.Content.ReadAsStringAsync(Ct);

    [Fact]
    public async Task Department_admin_manages_only_employee_memberships_of_own_department()
    {
        var records = await api.ClientAsAsync("records");
        var fin = await DeptIdAsync(records, "FIN"); var leg = await DeptIdAsync(records, "LEG");
        var employeeRole = await RoleIdAsync(records, "employee"); var deptAdminRole = await RoleIdAsync(records, "dept-admin");
        var auditor = await UserAsync("auditor");
        var admin = await api.ClientAsAsync("fin-admin");

        var added = await AddAsync(admin, auditor, employeeRole, fin);
        added.StatusCode.ShouldBe(HttpStatusCode.Created, await Body(added));
        var id = (await added.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        (await AddAsync(admin, auditor, employeeRole, leg)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);           // other department
        (await AddAsync(admin, auditor, deptAdminRole, fin)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);          // role with capabilities
        (await AddAsync(admin, auditor, employeeRole, null)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);         // org-wide

        var visible = await admin.GetFromJsonAsync<List<MemDto>>("/api/v1/admin/memberships", Ct);
        visible.ShouldNotBeNull().ShouldAllBe(m => m.DepartmentId == fin && m.RoleKey == "employee");
        visible!.ShouldContain(m => m.Id == id);

        var own = (await records.GetFromJsonAsync<List<MemDto>>($"/api/v1/admin/memberships?userId={await UserAsync("fin-admin")}", Ct))!.Single();
        (await admin.DeleteAsync($"/api/v1/admin/memberships/{own.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await admin.DeleteAsync($"/api/v1/admin/memberships/{id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var employee = await api.ClientAsAsync("employee");
        (await employee.GetAsync("/api/v1/admin/memberships", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await employee.GetAsync("/api/v1/admin/departments", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await employee.GetAsync("/api/v1/admin/audit", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await employee.GetAsync("/api/v1/admin/users", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Capabilities_that_are_global_cannot_be_department_scoped()
    {
        var records = await api.ClientAsAsync("records");
        var fin = await DeptIdAsync(records, "FIN");
        var creator = await UserAsync("creator");
        foreach (var key in new[] { "vp", "records-admin", "tech-admin", "md" })
        {
            var r = await AddAsync(records, creator, await RoleIdAsync(records, key), fin);
            r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity, key);
            (await Body(r)).ShouldContain("capability_requires_org_wide");
        }
        var adminOrgWide = await AddAsync(records, creator, await RoleIdAsync(records, "dept-admin"), null);
        adminOrgWide.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        // duplicates and unknown references
        var emp = await RoleIdAsync(records, "employee");
        (await AddAsync(records, creator, emp, fin)).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await AddAsync(records, Guid.NewGuid(), emp, fin)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await AddAsync(records, creator, emp, Guid.NewGuid())).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Membership_removal_takes_effect_on_the_next_request()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var doc = await RegisterOkAsync(creator, fin, memo, TestPdfs.WithText("effect"), "Effect document");
        var admin2 = await api.ClientAsAsync("fin-admin-2");
        (await admin2.GetAsync($"/api/v1/documents/{doc.Id}/access/effective", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var records = await api.ClientAsAsync("records");
        var mem = (await records.GetFromJsonAsync<List<MemDto>>($"/api/v1/admin/memberships?userId={await UserAsync("fin-admin-2")}", Ct))!.Single(m => m.RoleKey == "dept-admin");
        (await records.DeleteAsync($"/api/v1/admin/memberships/{mem.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await admin2.GetAsync($"/api/v1/documents/{doc.Id}/access/effective", Ct)).StatusCode.ShouldBeOneOf(HttpStatusCode.NotFound, HttpStatusCode.Forbidden);

        var audit = await records.GetFromJsonAsync<AuditPage>("/api/v1/admin/audit?type=admin.membership_removed", Ct);
        audit!.Items.ShouldContain(i => i.Summary.GetProperty("before").GetProperty("membershipId").GetGuid() == mem.Id);
    }

    [Fact]
    public async Task Departments_and_types_validate_are_unique_audited_and_deactivation_blocks_registration()
    {
        var records = await api.ClientAsAsync("records");
        (await records.PostAsJsonAsync("/api/v1/admin/departments", new { code = "OPS", nameEn = "Operations", nameTh = "ปฏิบัติการ" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await records.PostAsJsonAsync("/api/v1/admin/departments", new { code = "ops", nameEn = "Again", nameTh = "ซ้ำ" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await records.PostAsJsonAsync("/api/v1/admin/departments", new { code = "BAD CODE", nameEn = "x", nameTh = "x" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await records.PostAsJsonAsync("/api/v1/admin/departments", new { code = "NEW", nameEn = new string('a', 101), nameTh = "x" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await records.PostAsJsonAsync("/api/v1/admin/departments", new { code = "NEW", nameEn = "bad\u0007name", nameTh = "x" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        var tech = await api.ClientAsAsync("tech");
        (await tech.PostAsJsonAsync("/api/v1/admin/departments", new { code = "TCH", nameEn = "x", nameTh = "x" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var typeBody = new { key = "form-x", nameEn = "Form X", nameTh = "แบบฟอร์ม", electronicSigningEligible = false, storedSignatureAllowed = true, defaultClassification = "GeneralInternal" };
        var typeRes = await records.PostAsJsonAsync("/api/v1/admin/document-types", typeBody, Ct);
        typeRes.StatusCode.ShouldBe(HttpStatusCode.Created, await Body(typeRes));
        var typeId = (await typeRes.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        (await records.PostAsJsonAsync("/api/v1/admin/document-types", typeBody, Ct)).StatusCode.ShouldBe(HttpStatusCode.Conflict);

        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var types = await creator.GetFromJsonAsync<List<IdKey>>("/api/v1/document-types?activeOnly=true", Ct);
        types!.ShouldContain(t => t.Key == "form-x");
        (await RegisterAsync(creator, fin, typeId, TestPdfs.WithText("a"), "dt-1")).StatusCode.ShouldBe(HttpStatusCode.Created);

        var put = await records.PutAsJsonAsync($"/api/v1/admin/document-types/{typeId}",
            new { nameEn = "Form X2", nameTh = "แบบฟอร์ม", electronicSigningEligible = true, storedSignatureAllowed = true, defaultClassification = "GeneralInternal", isActive = false }, Ct);
        put.StatusCode.ShouldBe(HttpStatusCode.OK, await Body(put));
        (await creator.GetFromJsonAsync<List<IdKey>>("/api/v1/document-types?activeOnly=true", Ct))!.ShouldNotContain(t => t.Key == "form-x");
        var rejected = await RegisterAsync(creator, fin, typeId, TestPdfs.WithText("b"), "dt-2");
        rejected.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await Body(rejected)).ShouldContain("typeId");

        (await creator.GetFromJsonAsync<List<JsonElement>>("/api/v1/document-types", Ct))!.Single(t => t.GetProperty("key").GetString() == "form-x").GetProperty("isActive").GetBoolean().ShouldBeFalse();
        var ops = await DeptIdAsync(records, "OPS");
        (await AddAsync(records, await UserAsync("creator"), await RoleIdAsync(records, "employee"), ops)).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await RegisterAsync(creator, ops, memo, TestPdfs.WithText("c0"), "dt-3a")).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await records.PutAsJsonAsync($"/api/v1/admin/departments/{ops}", new { nameEn = "Operations", nameTh = "ปฏิบัติการ", isActive = false }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await creator.GetFromJsonAsync<List<IdCode>>("/api/v1/departments?activeOnly=true", Ct))!.ShouldNotContain(d => d.Code == "OPS");
        (await RegisterAsync(creator, ops, memo, TestPdfs.WithText("c"), "dt-3")).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await AddAsync(records, await UserAsync("creator"), await RoleIdAsync(records, "employee"), ops)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        var audit = await records.GetStringAsync("/api/v1/admin/audit?pageSize=100", Ct);
        foreach (var t in new[] { "admin.department_created", "admin.department_updated", "admin.document_type_created", "admin.document_type_updated" }) audit.ShouldContain(t);
        audit.ShouldNotContain("document.registered");
    }

    [Fact]
    public async Task Audit_lists_admin_events_only_and_is_paged()
    {
        var records = await api.ClientAsAsync("records");
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        await RegisterOkAsync(creator, fin, memo, TestPdfs.WithText("z"), "Audit doc");
        for (var i = 0; i < 3; i++)
            await records.PostAsJsonAsync("/api/v1/admin/departments", new { code = "A" + i, nameEn = "A", nameTh = "A" }, Ct);
        var page = await records.GetFromJsonAsync<AuditPage>("/api/v1/admin/audit?pageSize=2&page=1", Ct);
        page!.Items.Count.ShouldBe(2);
        page.Total.ShouldBeGreaterThanOrEqualTo(3);
        (await records.GetFromJsonAsync<AuditPage>("/api/v1/admin/audit?pageSize=1000", Ct))!.Items.Count.ShouldBeLessThanOrEqualTo(100);
        (await records.GetFromJsonAsync<AuditPage>("/api/v1/admin/audit?pageSize=100", Ct))!.Items.ShouldAllBe(i => i.EventType.StartsWith("admin."));
        (await records.GetAsync("/api/v1/admin/audit?type=document.registered", Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Role_edit_changes_names_and_enabled_only()
    {
        var records = await api.ClientAsAsync("records");
        var emp = (await RolesAsync(records)).Single(r => r.Key == "employee");
        var res = await records.PutAsJsonAsync($"/api/v1/admin/roles/{emp.Id}", new { nameEn = "Staff", nameTh = "พนักงาน", isEnabled = true, capabilities = new[] { "SystemAdministration" } }, Ct);
        res.StatusCode.ShouldBe(HttpStatusCode.OK);
        var after = (await RolesAsync(records)).Single(r => r.Key == "employee");
        after.Capabilities.ShouldBeEmpty();
        (await records.GetStringAsync("/api/v1/admin/audit?type=admin.role_updated", Ct)).ShouldContain("Staff");
        (await records.PutAsJsonAsync($"/api/v1/admin/roles/{emp.Id}", new { nameEn = "Employee", nameTh = "พนักงาน" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
    }
}
