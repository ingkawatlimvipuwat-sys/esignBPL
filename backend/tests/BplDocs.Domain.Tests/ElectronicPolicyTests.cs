using BplDocs.Domain.Access;
using BplDocs.Domain.Documents;
using BplDocs.Domain.Organization;
using Shouldly;
using static BplDocs.Domain.Tests.TestActors;

namespace BplDocs.Domain.Tests;

/// Stage 3 action rights (plan Task 3, D-039). The route is run by department admins of the document's department and
/// records administrators who can view it; signing belongs to the assigned person only, whatever else they may do.
public class ElectronicPolicyTests
{
    private static readonly Guid CreatorId = Guid.NewGuid(), SignerId = Guid.NewGuid();
    private static DocumentAccessFacts OnRoute(Guid user, params AccessEntryFact[] entries) => Doc(CreatorId, Finance, entries, [user]);

    public static readonly TheoryData<string, bool, bool> RouteAdminMatrix = new()
    {
        // actor, expected for a document they can view, expected when excluded
        { "deptAdmin", true, false }, { "recordsWithGrant", true, false }, { "md", false, false }, { "vp", false, false },
        { "exceptionsVp", false, false }, { "techAdmin", false, false }, { "creator", false, false }, { "signer", false, false },
        { "employee", false, false }, { "disabledAdmin", false, false },
    };

    private static Actor Named(string name) => name switch
    {
        "deptAdmin" => FinanceAdmin(), "recordsWithGrant" => RecordsAdmin(), "md" => Md(), "vp" => Vp(), "exceptionsVp" => ExceptionsVp(),
        "techAdmin" => ExceptionsTechAdmin(), "creator" => Employee(CreatorId), "signer" => Employee(SignerId), "employee" => Employee(),
        "disabledAdmin" => FinanceAdmin() with { IsActive = false }, _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    [Theory, MemberData(nameof(RouteAdminMatrix))]
    public void Route_administration_matrix(string name, bool allowed, bool allowedWhenExcluded)
    {
        var a = Named(name);
        var doc = Doc(CreatorId, Finance, [GrantUser(a.UserId)], [SignerId]);
        var excluded = Doc(CreatorId, Finance, [GrantUser(a.UserId), ExcludeUser(a.UserId)], [SignerId]);
        foreach (var (d, expected) in new[] { (doc, allowed), (excluded, allowedWhenExcluded) })
        {
            DocumentAccessPolicy.CanEditRoute(a, d).ShouldBe(expected, name);
            DocumentAccessPolicy.CanReleaseStage(a, d).ShouldBe(expected, name);
            DocumentAccessPolicy.CanReplaceSigner(a, d).ShouldBe(expected, name);
            DocumentAccessPolicy.CanFinaliseRoute(a, d).ShouldBe(expected, name);
        }
    }

    [Fact]
    public void Creator_may_suggest_signers_only_while_draft()
    {
        var doc = Doc(CreatorId, Finance);
        DocumentAccessPolicy.CanSuggestRoute(Employee(CreatorId), doc, DocumentStatus.Draft).ShouldBeTrue();
        DocumentAccessPolicy.CanSuggestRoute(Employee(CreatorId), doc, DocumentStatus.InProgress).ShouldBeFalse();
        DocumentAccessPolicy.CanSuggestRoute(FinanceAdmin(), doc, DocumentStatus.Draft).ShouldBeTrue();    // the admin edits anyway
        DocumentAccessPolicy.CanSuggestRoute(Employee(), doc, DocumentStatus.Draft).ShouldBeFalse();
        DocumentAccessPolicy.CanSuggestRoute(Employee(CreatorId), Doc(CreatorId, Finance, [ExcludeUser(CreatorId)]), DocumentStatus.Draft).ShouldBeFalse();
    }

    [Fact]
    public void Being_on_the_route_gives_view_and_the_right_to_sign_return_reject_and_hand_over()
    {
        var signer = Employee(SignerId);
        var doc = OnRoute(SignerId);
        DocumentAccessPolicy.CanView(signer, doc).ShouldBeTrue();
        DocumentAccessPolicy.CanSign(signer, doc).ShouldBeTrue();
        DocumentAccessPolicy.CanReturn(signer, doc).ShouldBeTrue();
        DocumentAccessPolicy.CanReject(signer, doc).ShouldBeTrue();
        DocumentAccessPolicy.CanHandOver(signer, doc).ShouldBeTrue();
    }

    [Fact]
    public void Seeing_everything_is_not_a_right_to_sign()
    {
        var doc = OnRoute(SignerId);
        foreach (var a in new[] { Md(), Vp(), ExceptionsVp(), FinanceAdmin(), Employee(CreatorId), RecordsAdmin(), Employee() })
        {
            DocumentAccessPolicy.CanSign(a, doc).ShouldBeFalse();
            DocumentAccessPolicy.CanReject(a, doc).ShouldBeFalse();
            DocumentAccessPolicy.CanHandOver(a, doc).ShouldBeFalse();
        }
    }

    [Fact]
    public void An_md_or_vp_who_is_on_the_route_may_sign()
    {
        var md = Md(); var vp = Vp();
        DocumentAccessPolicy.CanSign(md, OnRoute(md.UserId)).ShouldBeTrue();
        DocumentAccessPolicy.CanSign(vp, OnRoute(vp.UserId)).ShouldBeTrue();
    }

    [Fact]
    public void Exclusion_and_deactivation_win_over_an_assignment()
    {
        var vp = Vp();
        DocumentAccessPolicy.CanSign(vp, OnRoute(vp.UserId, ExcludeUser(vp.UserId))).ShouldBeFalse();
        DocumentAccessPolicy.CanView(vp, OnRoute(vp.UserId, ExcludeUser(vp.UserId))).ShouldBeFalse();
        DocumentAccessPolicy.CanSign(Employee(SignerId), OnRoute(SignerId, ExcludeUser(SignerId))).ShouldBeFalse();
        var disabled = Employee(SignerId) with { IsActive = false };
        DocumentAccessPolicy.CanSign(disabled, OnRoute(SignerId)).ShouldBeFalse();
        DocumentAccessPolicy.CanReturn(disabled, OnRoute(SignerId)).ShouldBeFalse();
    }

    [Fact]
    public void Return_for_correction_is_for_signers_and_route_admins_only()
    {
        var doc = OnRoute(SignerId);
        DocumentAccessPolicy.CanReturn(FinanceAdmin(), doc).ShouldBeTrue();
        DocumentAccessPolicy.CanReturn(Md(), doc).ShouldBeFalse();
        DocumentAccessPolicy.CanReturn(Vp(), doc).ShouldBeFalse();
        DocumentAccessPolicy.CanReturn(Employee(CreatorId), doc).ShouldBeFalse();
        DocumentAccessPolicy.CanResume(FinanceAdmin(), doc).ShouldBeTrue();
        DocumentAccessPolicy.CanResume(Employee(SignerId), doc).ShouldBeFalse();
    }

    [Fact]
    public void Records_admin_without_view_access_cannot_run_a_route() =>
        DocumentAccessPolicy.CanEditRoute(RecordsAdmin(), Doc(CreatorId, Legal)).ShouldBeFalse();
}
