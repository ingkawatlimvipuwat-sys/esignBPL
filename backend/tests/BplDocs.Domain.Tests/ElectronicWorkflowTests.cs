using BplDocs.Domain.Documents;
using Shouldly;
using static BplDocs.Domain.Documents.DocumentStatus;
using static BplDocs.Domain.Documents.ElectronicAction;

namespace BplDocs.Domain.Tests;

/// Stage 3 state machine (plan 2026-11-04-stage-3-electronic.md). Every pair not listed as allowed is refused.
public class ElectronicWorkflowTests
{
    public static readonly TheoryData<DocumentStatus, ElectronicAction, DocumentStatus> Allowed = new()
    {
        { Draft, ConfirmElectronic, InProgress },
        { InProgress, Sign, InProgress },
        { InProgress, BeginFinalising, Finalising },
        { Finalising, FinalArtifactsStored, Completed },
        { InProgress, Return, ReturnedForCorrection },
        { ReturnedForCorrection, NewVersion, InProgress },
        { ReturnedForCorrection, Resume, InProgress },
        { InProgress, Reject, Rejected },
        { ReturnedForCorrection, Reject, Rejected },
        { Completed, NewRevision, InProgress },
    };

    [Theory, MemberData(nameof(Allowed))]
    public void Allowed_transitions(DocumentStatus from, ElectronicAction action, DocumentStatus to)
    {
        var r = ElectronicWorkflow.Next(from, action);
        r.Error.ShouldBeNull();
        r.Status.ShouldBe(to);
    }

    [Fact]
    public void Every_other_pair_is_refused_and_leaves_state_unchanged()
    {
        var allowed = Allowed.Select(row => ((ITheoryDataRow)row).GetData()).Select(d => ((DocumentStatus)d[0]!, (ElectronicAction)d[1]!)).ToHashSet();
        foreach (var s in Enum.GetValues<DocumentStatus>())
        foreach (var a in Enum.GetValues<ElectronicAction>())
        {
            if (allowed.Contains((s, a))) continue;
            var r = ElectronicWorkflow.Next(s, a);
            r.Error.ShouldBe("invalid_state", $"{s}/{a}");
            r.Status.ShouldBe(s);
        }
    }

    [Fact]
    public void Rejected_and_finalising_are_dead_ends_for_signing()
    {
        ElectronicWorkflow.Next(Rejected, Sign).Error.ShouldBe("invalid_state");
        ElectronicWorkflow.Next(Finalising, Sign).Error.ShouldBe("invalid_state");
        ElectronicWorkflow.Next(Completed, Sign).Error.ShouldBe("invalid_state");
    }
}

public class RouteRulesTests
{
    private static readonly Guid S1 = Guid.NewGuid(), S2 = Guid.NewGuid(), S3 = Guid.NewGuid();
    private static readonly Guid Manager = Guid.NewGuid(), VpA = Guid.NewGuid(), VpB = Guid.NewGuid(), Md = Guid.NewGuid(), Other = Guid.NewGuid();

    private static AssignmentFacts A(Guid stage, Guid user, AssignmentStatus status = AssignmentStatus.Assigned, bool required = true, bool field = true) =>
        new(Guid.NewGuid(), stage, user, required, status, field);

    /// Stage 1 manager, stage 2 two VPs, stage 3 the MD.
    private static RouteFacts Route(RouteMode mode, bool final = true, bool open = true, int released = 0,
        AssignmentStatus manager = AssignmentStatus.Assigned, AssignmentStatus vpA = AssignmentStatus.Assigned,
        AssignmentStatus vpB = AssignmentStatus.Assigned, AssignmentStatus md = AssignmentStatus.Assigned) =>
        new(mode, final, open,
            [new(S1, 1, released >= 1), new(S2, 2, released >= 2), new(S3, 3, released >= 3)],
            [A(S1, Manager, manager), A(S2, VpA, vpA), A(S2, VpB, vpB), A(S3, Md, md)]);

    private static AssignmentFacts Of(RouteFacts r, Guid user) => r.Assignments.Single(a => a.UserId == user);

    // --- release ---

    [Fact]
    public void Ordered_and_manual_release_only_the_first_stage_at_the_start()
    {
        RouteRules.InitialRelease(Route(RouteMode.Ordered)).ShouldBe([S1]);
        RouteRules.InitialRelease(Route(RouteMode.Manual)).ShouldBe([S1]);
    }

    [Fact]
    public void Any_order_releases_every_stage_at_the_start() =>
        RouteRules.InitialRelease(Route(RouteMode.AnyOrder)).ShouldBe([S1, S2, S3]);

    [Fact]
    public void Ordered_releases_the_next_stage_only_when_the_current_one_is_fully_signed()
    {
        RouteRules.ReleaseAfterChange(Route(RouteMode.Ordered, released: 1)).ShouldBeEmpty();
        RouteRules.ReleaseAfterChange(Route(RouteMode.Ordered, released: 1, manager: AssignmentStatus.Signed)).ShouldBe([S2]);
        RouteRules.ReleaseAfterChange(Route(RouteMode.Ordered, released: 2, manager: AssignmentStatus.Signed, vpA: AssignmentStatus.Signed)).ShouldBeEmpty();
        RouteRules.ReleaseAfterChange(Route(RouteMode.Ordered, released: 2, manager: AssignmentStatus.Signed, vpA: AssignmentStatus.Signed, vpB: AssignmentStatus.Signed)).ShouldBe([S3]);
    }

    [Fact]
    public void Manual_never_releases_by_itself_after_the_start() =>
        RouteRules.ReleaseAfterChange(Route(RouteMode.Manual, released: 1, manager: AssignmentStatus.Signed)).ShouldBeEmpty();

    [Fact]
    public void Removed_replaced_and_handed_over_signers_do_not_hold_a_stage_back() =>
        RouteRules.ReleaseAfterChange(Route(RouteMode.Ordered, released: 2, manager: AssignmentStatus.Signed, vpA: AssignmentStatus.Signed, vpB: AssignmentStatus.Removed)).ShouldBe([S3]);

    [Fact]
    public void An_optional_signer_does_not_hold_a_stage_back()
    {
        var r = Route(RouteMode.Ordered, released: 1, manager: AssignmentStatus.Signed);
        r = r with { Assignments = [.. r.Assignments.Where(a => a.UserId != VpB), A(S2, VpB, required: false)] };
        r = r with { Stages = [new(S1, 1, true), new(S2, 2, true), new(S3, 3, false)], Assignments = [.. r.Assignments.Select(a => a.UserId == VpA ? a with { Status = AssignmentStatus.Signed } : a)] };
        RouteRules.ReleaseAfterChange(r).ShouldBe([S3]);
    }

    [Fact]
    public void A_stage_whose_required_signer_has_no_confirmed_spot_is_not_released()
    {
        var r = Route(RouteMode.Ordered, released: 1, manager: AssignmentStatus.Signed);
        r = r with { Assignments = [.. r.Assignments.Select(a => a.UserId == VpA ? a with { FieldConfirmed = false } : a)] };
        RouteRules.ReleaseAfterChange(r).ShouldBeEmpty();
        RouteRules.CanReleaseStage(r, S2).ShouldBe("field_missing");
        RouteRules.InitialRelease(r with { Mode = RouteMode.AnyOrder, Stages = [new(S1, 1, false), new(S2, 2, false), new(S3, 3, false)] }).ShouldBe([S1, S3]);
    }

    [Fact]
    public void Manual_release_rules()
    {
        RouteRules.CanReleaseStage(Route(RouteMode.Manual, released: 1), S2).ShouldBeNull();
        RouteRules.CanReleaseStage(Route(RouteMode.Manual, released: 1), S1).ShouldBe("invalid_state");        // already released
        RouteRules.CanReleaseStage(Route(RouteMode.Manual, released: 1), Guid.NewGuid()).ShouldBe("not_found");
        RouteRules.CanReleaseStage(Route(RouteMode.Manual, released: 1, open: false), S2).ShouldBe("revision_closed");
    }

    // --- who may sign (gate 2) ---

    [Fact]
    public void The_assigned_signer_of_a_released_stage_may_sign()
    {
        var r = Route(RouteMode.Ordered, released: 1);
        RouteRules.CanSign(r, Of(r, Manager), Manager).ShouldBeNull();
    }

    [Fact]
    public void An_unreleased_assignment_cannot_be_signed_even_by_the_md()
    {
        var r = Route(RouteMode.Ordered, released: 1);
        RouteRules.CanSign(r, Of(r, Md), Md).ShouldBe("not_released");
    }

    [Fact]
    public void Nobody_signs_another_persons_assignment()
    {
        var r = Route(RouteMode.Ordered, released: 1);
        RouteRules.CanSign(r, Of(r, Manager), Md).ShouldBe("not_assignee");
        RouteRules.CanSign(r, Of(r, Manager), Other).ShouldBe("not_assignee");
    }

    [Theory]
    [InlineData(AssignmentStatus.Paused, "assignment_paused")]
    [InlineData(AssignmentStatus.Returned, "assignment_paused")]
    [InlineData(AssignmentStatus.Signed, "already_signed")]
    [InlineData(AssignmentStatus.Removed, "assignment_inactive")]
    [InlineData(AssignmentStatus.Replaced, "assignment_inactive")]
    [InlineData(AssignmentStatus.HandedOver, "assignment_inactive")]
    [InlineData(AssignmentStatus.Rejected, "assignment_inactive")]
    public void Only_an_assigned_status_can_sign(AssignmentStatus status, string error)
    {
        var r = Route(RouteMode.Ordered, released: 1, manager: status);
        RouteRules.CanSign(r, Of(r, Manager), Manager).ShouldBe(error);
    }

    [Fact]
    public void A_closed_revision_or_a_missing_spot_cannot_be_signed()
    {
        var closed = Route(RouteMode.Ordered, released: 1, open: false);
        RouteRules.CanSign(closed, Of(closed, Manager), Manager).ShouldBe("revision_closed");
        var r = Route(RouteMode.Ordered, released: 1);
        RouteRules.CanSign(r, Of(r, Manager) with { FieldConfirmed = false }, Manager).ShouldBe("field_missing");
    }

    // --- completion ---

    private static RouteFacts AllSigned(bool final) => Route(RouteMode.Ordered, final, released: 3,
        manager: AssignmentStatus.Signed, vpA: AssignmentStatus.Signed, vpB: AssignmentStatus.Signed, md: AssignmentStatus.Signed);

    [Fact]
    public void Complete_only_when_final_and_every_required_active_signer_has_signed()
    {
        RouteRules.IsComplete(AllSigned(final: true)).ShouldBeTrue();
        RouteRules.IsComplete(AllSigned(final: false)).ShouldBeFalse();
        RouteRules.AllCurrentSigned(AllSigned(final: false)).ShouldBeTrue();
        RouteRules.IsComplete(AllSigned(true) with { Open = false }).ShouldBeFalse();
        var oneLeft = Route(RouteMode.Ordered, released: 3, manager: AssignmentStatus.Signed, vpA: AssignmentStatus.Signed, vpB: AssignmentStatus.Signed);
        RouteRules.IsComplete(oneLeft).ShouldBeFalse();
        RouteRules.AllCurrentSigned(oneLeft).ShouldBeFalse();
    }

    [Fact]
    public void Paused_signers_block_completion_and_removed_ones_do_not()
    {
        RouteRules.IsComplete(AllSigned(true) with { Assignments = [.. AllSigned(true).Assignments.Take(3), A(S3, Md, AssignmentStatus.Paused)] }).ShouldBeFalse();
        RouteRules.IsComplete(AllSigned(true) with { Assignments = [.. AllSigned(true).Assignments.Take(3), A(S3, Md, AssignmentStatus.Removed)] }).ShouldBeTrue();
    }

    [Fact]
    public void A_route_with_nobody_signed_is_never_complete()
    {
        var r = new RouteFacts(RouteMode.AnyOrder, true, true, [new(S1, 1, true)], [A(S1, Manager, AssignmentStatus.Removed), A(S1, Other, required: false)]);
        RouteRules.IsComplete(r).ShouldBeFalse();
        RouteRules.AllCurrentSigned(r).ShouldBeFalse();
    }

    // --- route shape, hand over ---

    [Fact]
    public void Route_needs_at_least_one_required_signer_and_no_duplicates()
    {
        RouteRules.ValidateShape(Route(RouteMode.Ordered)).ShouldBeNull();
        RouteRules.ValidateShape(new RouteFacts(RouteMode.Ordered, false, true, [], [])).ShouldBe("route_empty");
        RouteRules.ValidateShape(new RouteFacts(RouteMode.Ordered, false, true, [new(S1, 1, false)], [A(S1, Manager, required: false)])).ShouldBe("route_empty");
        RouteRules.ValidateShape(new RouteFacts(RouteMode.Ordered, false, true, [new(S1, 1, false), new(S2, 2, false)], [A(S1, Manager), A(S2, Manager)])).ShouldBe("duplicate");
        // a replaced person may come back; only active assignments count
        RouteRules.ValidateShape(new RouteFacts(RouteMode.Ordered, false, true, [new(S1, 1, false)], [A(S1, Manager, AssignmentStatus.Replaced), A(S1, Manager)])).ShouldBeNull();
        RouteRules.ValidateShape(new RouteFacts(RouteMode.Ordered, false, true, [new(S1, 1, false), new(S2, 1, false)], [A(S1, Manager), A(S2, Other)])).ShouldBe("invalid_stage_order");
        RouteRules.ValidateShape(new RouteFacts(RouteMode.Ordered, false, true, [new(S1, 1, false), new(S2, 2, false)], [A(S1, Manager)])).ShouldBe("stage_empty");
    }

    [Fact]
    public void Hand_over_only_by_the_assignee_before_signing_and_not_while_paused()
    {
        var r = Route(RouteMode.Ordered, released: 1);
        RouteRules.CanHandOver(r, Of(r, Manager), Manager, Other).ShouldBeNull();
        RouteRules.CanHandOver(r, Of(r, Md), Md, Other).ShouldBeNull();                    // not yet released is fine: the place moves
        RouteRules.CanHandOver(r, Of(r, Manager), Other, Other).ShouldBe("not_assignee");
        RouteRules.CanHandOver(r, Of(r, Manager), Manager, Manager).ShouldBe("duplicate");
        RouteRules.CanHandOver(r, Of(r, Manager), Manager, VpA).ShouldBe("duplicate");     // already on the route
        var signed = Route(RouteMode.Ordered, released: 2, manager: AssignmentStatus.Signed);
        RouteRules.CanHandOver(signed, Of(signed, Manager), Manager, Other).ShouldBe("already_signed");
        var paused = Route(RouteMode.Ordered, released: 1, manager: AssignmentStatus.Paused);
        RouteRules.CanHandOver(paused, Of(paused, Manager), Manager, Other).ShouldBe("assignment_paused");
        var closed = Route(RouteMode.Ordered, released: 1, open: false);
        RouteRules.CanHandOver(closed, Of(closed, Manager), Manager, Other).ShouldBe("revision_closed");
    }
}

public class SignatureFieldRulesTests
{
    [Fact]
    public void A_box_inside_the_page_is_accepted() =>
        SignatureFieldRules.Validate(new SignatureField(1, 0.55, 0.8, 0.3, 0.08), pageCount: 3).ShouldBeNull();

    [Theory]
    [InlineData(0, 0.1, 0.1, 0.3, 0.1)]      // page 0
    [InlineData(4, 0.1, 0.1, 0.3, 0.1)]      // beyond the last page
    [InlineData(1, -0.01, 0.1, 0.3, 0.1)]
    [InlineData(1, 0.8, 0.1, 0.3, 0.1)]      // right edge outside
    [InlineData(1, 0.1, 0.95, 0.3, 0.1)]     // bottom edge outside
    [InlineData(1, double.NaN, 0.1, 0.3, 0.1)]
    public void Boxes_outside_the_page_are_refused(int page, double x, double y, double w, double h) =>
        SignatureFieldRules.Validate(new SignatureField(page, x, y, w, h), pageCount: 3).ShouldBe("field_out_of_page");

    [Theory]
    [InlineData(0.04, 0.05)]
    [InlineData(0.2, 0.01)]
    public void Tiny_boxes_are_refused(double w, double h) =>
        SignatureFieldRules.Validate(new SignatureField(1, 0.1, 0.1, w, h), pageCount: 3).ShouldBe("field_too_small");
}
