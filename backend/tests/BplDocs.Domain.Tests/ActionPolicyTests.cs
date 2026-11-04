using BplDocs.Domain.Access;
using Shouldly;
using static BplDocs.Domain.Tests.TestActors;

namespace BplDocs.Domain.Tests;

public class ActionPolicyTests
{
    private static readonly Guid CreatorId = Guid.NewGuid();

    [Fact] public void Dept_admin_manages_access_in_own_department() =>
        DocumentAccessPolicy.CanManageAccess(FinanceAdmin(), Doc(CreatorId, Finance)).ShouldBeTrue();
    [Fact] public void Vp_can_view_but_not_manage_access() =>
        DocumentAccessPolicy.CanManageAccess(Vp(), Doc(CreatorId, Finance)).ShouldBeFalse();
    [Fact] public void Md_can_view_but_not_manage_access_without_capability() =>
        DocumentAccessPolicy.CanManageAccess(Md(), Doc(CreatorId)).ShouldBeFalse();
    [Fact] public void Records_admin_manages_access_across_departments() =>
        DocumentAccessPolicy.CanManageAccess(RecordsAdmin(), Doc(CreatorId, Legal)).ShouldBeTrue();
    [Fact] public void Creator_can_request_exclusion_but_not_manage_access()
    {
        var c = Employee(CreatorId);
        DocumentAccessPolicy.CanRequestExclusion(c, Doc(CreatorId)).ShouldBeTrue();
        DocumentAccessPolicy.CanManageAccess(c, Doc(CreatorId)).ShouldBeFalse();
    }
    [Fact] public void Creator_and_dept_admin_can_add_version_vp_cannot()
    {
        DocumentAccessPolicy.CanAddVersion(Employee(CreatorId), Doc(CreatorId)).ShouldBeTrue();
        DocumentAccessPolicy.CanAddVersion(FinanceAdmin(), Doc(CreatorId)).ShouldBeTrue();
        DocumentAccessPolicy.CanAddVersion(Vp(), Doc(CreatorId)).ShouldBeFalse();
    }
    [Fact] public void Register_requires_membership_or_admin_of_department()
    {
        DocumentAccessPolicy.CanRegisterIn(Employee(), Finance).ShouldBeTrue();
        DocumentAccessPolicy.CanRegisterIn(Employee(), Legal).ShouldBeFalse();
        DocumentAccessPolicy.CanRegisterIn(RecordsAdmin(), Legal).ShouldBeTrue();
        DocumentAccessPolicy.CanRegisterIn(Make(active: false, memberOf: [Finance]), Finance).ShouldBeFalse();
    }
    [Fact] public void Only_dept_admin_or_records_admin_confirms_drafts()
    {
        DocumentAccessPolicy.CanConfirmRegistration(FinanceAdmin(), Doc(CreatorId, Finance)).ShouldBeTrue();
        DocumentAccessPolicy.CanConfirmRegistration(Employee(CreatorId), Doc(CreatorId, Finance)).ShouldBeFalse();
    }
    [Fact] public void Access_exception_manager_manages_and_confirms_across_departments_but_cannot_register_there()
    {
        foreach (var a in new[] { ExceptionsVp(), ExceptionsTechAdmin() })
        {
            DocumentAccessPolicy.CanManageAccess(a, Doc(CreatorId, Legal)).ShouldBeTrue();
            DocumentAccessPolicy.CanConfirmRegistration(a, Doc(CreatorId, Legal)).ShouldBeTrue();
            DocumentAccessPolicy.CanRegisterIn(a, Legal).ShouldBeFalse();
        }
    }
    [Fact] public void Access_exception_manager_without_view_capability_still_cannot_view() =>
        DocumentAccessPolicy.CanView(ExceptionsTechAdmin(), Doc(CreatorId, Legal)).ShouldBeFalse();
    [Fact] public void Excluded_access_exception_manager_cannot_manage()
    {
        var vp = ExceptionsVp();
        DocumentAccessPolicy.CanManageAccess(vp, Doc(CreatorId, Legal, [ExcludeUser(vp.UserId)])).ShouldBeFalse();
    }
    [Fact] public void Excluded_dept_admin_cannot_manage()
    {
        var a = FinanceAdmin();
        DocumentAccessPolicy.CanManageAccess(a, Doc(CreatorId, Finance, [ExcludeUser(a.UserId)])).ShouldBeFalse();
    }

    [Fact] public void Excluded_creator_cannot_add_version_or_request_exclusion()
    {
        var c = Employee(CreatorId); var d = Doc(CreatorId, entries: [ExcludeUser(CreatorId)]);
        DocumentAccessPolicy.CanAddVersion(c, d).ShouldBeFalse();
        DocumentAccessPolicy.CanRequestExclusion(c, d).ShouldBeFalse();
    }
    [Fact] public void Dept_admin_cannot_add_version_in_other_department() =>
        DocumentAccessPolicy.CanAddVersion(FinanceAdmin(), Doc(CreatorId, Legal)).ShouldBeFalse();
    [Fact] public void Md_cannot_add_version_or_register_without_membership()
    {
        DocumentAccessPolicy.CanAddVersion(Md(), Doc(CreatorId)).ShouldBeFalse();
        DocumentAccessPolicy.CanRegisterIn(Md(), Finance).ShouldBeFalse();
    }
}
