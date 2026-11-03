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

    private static User U() => new() { Id = Guid.NewGuid(), DisplayName = "U", IsActive = true };
    private static Role R(params Capability[] caps) => new() { Id = Guid.NewGuid(), Key = "r", Capabilities = [.. caps] };

    [Fact]
    public void Department_scoped_membership_never_grants_org_wide_capability()
    {
        var finance = Guid.NewGuid(); var vp = R(Capability.ViewAllUnlessExcluded); var u = U();
        var a = Actor.From(u, [new Membership { UserId = u.Id, RoleId = vp.Id, DepartmentId = finance }], [vp], []);
        a.Has(Capability.ViewAllUnlessExcluded).ShouldBeFalse();
        a.MemberDepartmentIds.ShouldBe([finance]);
    }

    [Fact]
    public void Org_wide_administer_department_grants_nothing()
    {
        var r = R(Capability.AdministerDepartment); var u = U();
        var a = Actor.From(u, [new Membership { UserId = u.Id, RoleId = r.Id }], [r], []);
        a.AdminDepartmentIds.ShouldBeEmpty();
        a.Capabilities.ShouldBeEmpty();
    }

    [Fact]
    public void Disabled_role_grants_nothing_but_still_counts_for_exclusions()
    {
        var finance = Guid.NewGuid(); var r = R(Capability.ViewAllNoExclusions, Capability.AdministerDepartment); r.IsEnabled = false; var u = U();
        var a = Actor.From(u, [new Membership { UserId = u.Id, RoleId = r.Id, DepartmentId = finance },
                               new Membership { UserId = u.Id, RoleId = r.Id }], [r], []);
        a.Capabilities.ShouldBeEmpty();
        a.RoleIds.ShouldBeEmpty();
        a.AdminDepartmentIds.ShouldBeEmpty();
        a.MemberDepartmentIds.ShouldBeEmpty();
        a.ExclusionRoleIds.ShouldBe([r.Id]);
    }

    [Fact]
    public void Membership_with_unknown_role_still_counts_for_exclusions()
    {
        var u = U(); var missing = Guid.NewGuid();
        var a = Actor.From(u, [new Membership { UserId = u.Id, RoleId = missing }], [], []);
        a.RoleIds.ShouldBeEmpty();
        a.ExclusionRoleIds.ShouldBe([missing]);
    }

    [Fact]
    public void Other_users_memberships_are_ignored()
    {
        var r = R(Capability.ViewAllNoExclusions); var u = U();
        var a = Actor.From(u, [new Membership { UserId = Guid.NewGuid(), RoleId = r.Id }], [r], []);
        a.Capabilities.ShouldBeEmpty();
        a.ExclusionRoleIds.ShouldBeEmpty();
    }

    [Fact]
    public void Duplicate_role_ids_do_not_throw()
    {
        var r = R(Capability.ViewAllNoExclusions); var u = U();
        var a = Actor.From(u, [new Membership { UserId = u.Id, RoleId = r.Id }], [r, r], []);
        a.Has(Capability.ViewAllNoExclusions).ShouldBeTrue();
    }
}
