using BplDocs.Domain.Access;
using BplDocs.Domain.Documents;
using BplDocs.Domain.Organization;
using Shouldly;
using static BplDocs.Domain.Tests.TestActors;

namespace BplDocs.Domain.Tests;

/// Stage 2: uploading signed scans and verifying them belong to department admins (own department) and records
/// administrators who can view the document; MD/VP/IT exception managers do not verify (plan defaults, D-037).
public class PhysicalPolicyTests
{
    private static readonly Guid CreatorId = Guid.NewGuid();
    private static Actor RecordsWithView() => Make(caps: [Capability.RecordsAdministration]);
    private static DocumentAccessFacts Granted(Actor a) => Doc(CreatorId, Finance, [GrantUser(a.UserId)]);

    [Fact]
    public void Dept_admin_of_own_department_submits_and_verifies()
    {
        var a = FinanceAdmin();
        DocumentAccessPolicy.CanSubmitSignedScan(a, Doc(CreatorId, Finance)).ShouldBeTrue();
        DocumentAccessPolicy.CanVerifyPhysical(a, Doc(CreatorId, Finance)).ShouldBeTrue();
    }

    [Fact]
    public void Records_admin_needs_view_access_too()
    {
        var r = RecordsWithView();
        DocumentAccessPolicy.CanVerifyPhysical(r, Doc(CreatorId, Legal)).ShouldBeFalse();   // no automatic view (D-007)
        DocumentAccessPolicy.CanVerifyPhysical(r, Granted(r)).ShouldBeTrue();
        DocumentAccessPolicy.CanSubmitSignedScan(r, Granted(r)).ShouldBeTrue();
    }

    [Fact]
    public void Others_cannot_submit_or_verify()
    {
        var actors = new[] { FinanceAdmin() with { AdminDepartmentIds = new HashSet<Guid> { Legal } }, Employee(CreatorId), Md(), Vp(), ExceptionsVp(), ExceptionsTechAdmin() };
        foreach (var a in actors)
        {
            var doc = Doc(CreatorId, Finance, [GrantUser(a.UserId)]);   // even when they can view
            DocumentAccessPolicy.CanSubmitSignedScan(a, doc).ShouldBeFalse();
            DocumentAccessPolicy.CanVerifyPhysical(a, doc).ShouldBeFalse();
        }
    }

    [Fact]
    public void Excluded_dept_admin_cannot_submit_or_verify()
    {
        var a = FinanceAdmin();
        var doc = Doc(CreatorId, Finance, [ExcludeUser(a.UserId)]);
        DocumentAccessPolicy.CanSubmitSignedScan(a, doc).ShouldBeFalse();
        DocumentAccessPolicy.CanVerifyPhysical(a, doc).ShouldBeFalse();
    }

    [Theory]
    [InlineData(DocumentStatus.Draft, true, true)]
    [InlineData(DocumentStatus.AwaitingSignatures, false, true)]
    [InlineData(DocumentStatus.ReturnedForCorrection, false, true)]
    [InlineData(DocumentStatus.AwaitingVerification, false, false)]
    [InlineData(DocumentStatus.Completed, false, false)]
    [InlineData(DocumentStatus.Registered, false, false)]
    public void Expected_signatories_are_editable_by_creator_in_draft_and_by_admins_until_the_scan_is_in(DocumentStatus status, bool creator, bool admin)
    {
        var doc = Doc(CreatorId, Finance);
        DocumentAccessPolicy.CanEditExpectedSignatories(Employee(CreatorId), doc, status).ShouldBe(creator);
        DocumentAccessPolicy.CanEditExpectedSignatories(FinanceAdmin(), doc, status).ShouldBe(admin);
        DocumentAccessPolicy.CanEditExpectedSignatories(Vp(), doc, status).ShouldBeFalse();
    }

    [Fact]
    public void Excluded_creator_cannot_edit_expected_signatories()
    {
        var doc = Doc(CreatorId, Finance, [ExcludeUser(CreatorId)]);
        DocumentAccessPolicy.CanEditExpectedSignatories(Employee(CreatorId), doc, DocumentStatus.Draft).ShouldBeFalse();
    }
}
