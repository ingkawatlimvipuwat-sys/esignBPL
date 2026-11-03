using BplDocs.Domain.Access;
using BplDocs.Domain.Organization;
using Shouldly;

namespace BplDocs.Domain.Tests;

public class ActorTests
{
    [Fact]
    public void Department_scoped_admin_capability_becomes_admin_department_ids()
    {
        var finance = Guid.NewGuid();
        var adminRole = new Role { Id = Guid.NewGuid(), Key = "dept-admin", NameEn = "Department admin", NameTh = "ผู้ดูแลฝ่าย",
            Capabilities = [Capability.AdministerDepartment] };
        var user = new User { Id = Guid.NewGuid(), DisplayName = "Nok T.", IsActive = true };
        var actor = Actor.From(user, [new Membership { UserId = user.Id, RoleId = adminRole.Id, DepartmentId = finance }],
            [adminRole], groupIds: []);

        actor.AdminDepartmentIds.ShouldBe([finance]);
        actor.MemberDepartmentIds.ShouldBe([finance]);
        actor.Has(Capability.AdministerDepartment).ShouldBeFalse(); // scoped, not global
    }

    [Fact]
    public void Org_wide_role_grants_global_capability()
    {
        var mdRole = new Role { Id = Guid.NewGuid(), Key = "md", NameEn = "MD", NameTh = "กรรมการผู้จัดการ",
            Capabilities = [Capability.ViewAllNoExclusions] };
        var user = new User { Id = Guid.NewGuid(), DisplayName = "MD", IsActive = true };
        var actor = Actor.From(user, [new Membership { UserId = user.Id, RoleId = mdRole.Id, DepartmentId = null }], [mdRole], []);
        actor.Has(Capability.ViewAllNoExclusions).ShouldBeTrue();
        actor.RoleIds.ShouldContain(mdRole.Id);
    }
}
