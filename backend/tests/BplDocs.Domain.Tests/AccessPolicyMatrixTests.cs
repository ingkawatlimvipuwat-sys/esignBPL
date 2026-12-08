using BplDocs.Domain.Access;
using BplDocs.Domain.Organization;
using Shouldly;
using static BplDocs.Domain.Tests.TestActors;

namespace BplDocs.Domain.Tests;

public class AccessPolicyMatrixTests
{
    private static readonly Guid CreatorId = Guid.NewGuid();

    [Fact] public void Md_sees_everything_even_when_excluded()
    {
        var md = Md();
        DocumentAccessPolicy.CanView(md, Doc(CreatorId, Legal, [ExcludeUser(md.UserId)])).ShouldBeTrue();
    }
    [Fact] public void Disabled_md_sees_nothing() =>
        DocumentAccessPolicy.CanView(Md(active: false), Doc(CreatorId)).ShouldBeFalse();
    [Fact] public void Vp_sees_by_default() =>
        DocumentAccessPolicy.CanView(Vp(), Doc(CreatorId, Legal)).ShouldBeTrue();
    [Fact] public void Excluded_vp_is_denied()
    {
        var vp = Vp();
        DocumentAccessPolicy.CanView(vp, Doc(CreatorId, Legal, [ExcludeUser(vp.UserId)])).ShouldBeFalse();
    }
    [Fact] public void Vp_excluded_by_role_is_denied() =>
        DocumentAccessPolicy.CanView(Vp(), Doc(CreatorId, Legal, [ExcludeRole(VpRole)])).ShouldBeFalse();
    [Fact] public void Department_admin_sees_own_department_only()
    {
        DocumentAccessPolicy.CanView(FinanceAdmin(), Doc(CreatorId, Finance)).ShouldBeTrue();
        DocumentAccessPolicy.CanView(FinanceAdmin(), Doc(CreatorId, Legal)).ShouldBeFalse();
    }
    [Fact] public void Creator_sees_own_document() =>
        DocumentAccessPolicy.CanView(Employee(CreatorId), Doc(CreatorId)).ShouldBeTrue();
    [Fact] public void Excluded_creator_is_denied() =>
        DocumentAccessPolicy.CanView(Employee(CreatorId), Doc(CreatorId, entries: [ExcludeUser(CreatorId)])).ShouldBeFalse();
    [Fact] public void Unrelated_employee_is_denied() =>
        DocumentAccessPolicy.CanView(Employee(), Doc(CreatorId)).ShouldBeFalse();
    [Fact] public void Department_membership_alone_grants_nothing() =>
        DocumentAccessPolicy.CanView(Employee(), Doc(CreatorId, Finance)).ShouldBeFalse();
    [Fact] public void Signatory_sees_assigned_document()
    {
        var s = Employee();
        DocumentAccessPolicy.CanView(s, Doc(CreatorId, signatories: [s.UserId])).ShouldBeTrue();
    }
    [Fact] public void Explicit_user_grant_allows()
    {
        var e = Employee();
        DocumentAccessPolicy.CanView(e, Doc(CreatorId, entries: [GrantUser(e.UserId)])).ShouldBeTrue();
    }
    [Fact] public void Group_grant_allows_member() =>
        DocumentAccessPolicy.CanView(Employee(groups: [AuditGroup]), Doc(CreatorId, entries: [GrantGroup(AuditGroup)])).ShouldBeTrue();
    [Fact] public void Individual_exclusion_overrides_group_grant()
    {
        var e = Employee(groups: [AuditGroup]);
        DocumentAccessPolicy.CanView(e, Doc(CreatorId, entries: [GrantGroup(AuditGroup), ExcludeUser(e.UserId)])).ShouldBeFalse();
    }
    [Fact] public void Group_exclusion_overrides_individual_grant()
    {
        var e = Employee(groups: [AuditGroup]);
        DocumentAccessPolicy.CanView(e, Doc(CreatorId, entries: [GrantUser(e.UserId), ExcludeGroup(AuditGroup)])).ShouldBeFalse();
    }
    [Fact] public void Technical_admin_has_no_business_visibility() =>
        DocumentAccessPolicy.CanView(TechAdmin(), Doc(CreatorId)).ShouldBeFalse();
    [Fact] public void Records_admin_has_no_automatic_visibility() =>
        DocumentAccessPolicy.CanView(RecordsAdmin(), Doc(CreatorId)).ShouldBeFalse();
    [Fact] public void Disabled_creator_is_denied() =>
        DocumentAccessPolicy.CanView(Make(CreatorId, active: false, memberOf: [Finance]), Doc(CreatorId)).ShouldBeFalse();

    [Fact] public void Role_grant_allows_view()
    {
        var role = Guid.NewGuid();
        DocumentAccessPolicy.CanView(Make(memberOf: [Finance], roles: [role]), Doc(CreatorId, entries: [GrantRole(role)])).ShouldBeTrue();
    }
    [Fact] public void Role_exclusion_beats_user_grant()
    {
        var role = Guid.NewGuid(); var e = Make(memberOf: [Finance], roles: [role]);
        DocumentAccessPolicy.CanView(e, Doc(CreatorId, entries: [GrantUser(e.UserId), ExcludeRole(role)])).ShouldBeFalse();
    }
    [Fact] public void Disabled_role_exclusion_still_denies()
    {
        var role = Guid.NewGuid();
        var e = Make(memberOf: [Finance]) with { ExclusionRoleIds = new HashSet<Guid> { role } };
        DocumentAccessPolicy.CanView(e, Doc(CreatorId, entries: [GrantUser(e.UserId), ExcludeRole(role)])).ShouldBeFalse();
    }
    [Fact] public void Disabled_role_grant_does_not_allow()
    {
        var role = Guid.NewGuid();
        var e = Make(memberOf: [Finance]) with { ExclusionRoleIds = new HashSet<Guid> { role } };
        DocumentAccessPolicy.CanView(e, Doc(CreatorId, entries: [GrantRole(role)])).ShouldBeFalse();
    }
    [Fact] public void Disabled_vp_denied() =>
        DocumentAccessPolicy.CanView(Make(active: false, caps: [Capability.ViewAllUnlessExcluded]), Doc(CreatorId)).ShouldBeFalse();
    [Fact] public void Disabled_dept_admin_denied() =>
        DocumentAccessPolicy.CanView(Make(active: false, adminOf: [Finance]), Doc(CreatorId, Finance)).ShouldBeFalse();
    [Fact] public void Excluded_signatory_denied()
    {
        var s = Employee();
        DocumentAccessPolicy.CanView(s, Doc(CreatorId, entries: [ExcludeUser(s.UserId)], signatories: [s.UserId])).ShouldBeFalse();
    }
    [Fact] public void Unknown_principal_kind_exclusion_denies_and_grant_does_not_allow()
    {
        var e = Employee();
        var bad = (PrincipalKind)99;
        DocumentAccessPolicy.CanView(e, Doc(CreatorId, entries: [GrantUser(e.UserId), new AccessEntryFact(bad, Guid.NewGuid(), AccessEffect.Exclude)])).ShouldBeFalse();
        DocumentAccessPolicy.CanView(e, Doc(CreatorId, entries: [new AccessEntryFact(bad, e.UserId, AccessEffect.Grant)])).ShouldBeFalse();
    }
}
