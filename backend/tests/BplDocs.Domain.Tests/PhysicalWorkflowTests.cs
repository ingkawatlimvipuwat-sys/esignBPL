using BplDocs.Domain.Documents;
using Shouldly;
using static BplDocs.Domain.Documents.DocumentStatus;
using static BplDocs.Domain.Documents.PhysicalAction;
using static BplDocs.Domain.Documents.VerificationState;

namespace BplDocs.Domain.Tests;

/// Stage 2 state machine (plan 2026-11-04-stage-2-physical.md). Every pair not listed as allowed is refused.
public class PhysicalWorkflowTests
{
    public static readonly TheoryData<DocumentStatus, VerificationState, PhysicalAction, DocumentStatus, VerificationState> Allowed = new()
    {
        { Draft, None, ConfirmPhysical, AwaitingSignatures, None },
        { Draft, None, ConfirmImported, Completed, NotVerified },
        { AwaitingSignatures, None, SubmitScan, AwaitingVerification, None },
        { ReturnedForCorrection, None, SubmitScan, AwaitingVerification, None },
        { AwaitingVerification, None, VerifyPass, Completed, Verified },
        { AwaitingVerification, None, VerifyReturn, ReturnedForCorrection, None },
        { Completed, NotVerified, VerifyPass, Completed, Verified },
        { AwaitingSignatures, None, NewVersion, AwaitingSignatures, None },
        { AwaitingVerification, None, NewVersion, AwaitingSignatures, None },
        { ReturnedForCorrection, None, NewVersion, AwaitingSignatures, None },
    };

    [Theory, MemberData(nameof(Allowed))]
    public void Allowed_transitions(DocumentStatus s, VerificationState v, PhysicalAction a, DocumentStatus to, VerificationState toV)
    {
        var r = PhysicalWorkflow.Next(s, v, a);
        r.Error.ShouldBeNull();
        r.Status.ShouldBe(to);
        r.Verification.ShouldBe(toV);
    }

    [Fact]
    public void Every_other_pair_is_refused_and_leaves_state_unchanged()
    {
        var allowed = Allowed.Select(row => ((ITheoryDataRow)row).GetData()).Select(d => ((DocumentStatus)d[0]!, (VerificationState)d[1]!, (PhysicalAction)d[2]!)).ToHashSet();
        foreach (var s in Enum.GetValues<DocumentStatus>())
        foreach (var v in Enum.GetValues<VerificationState>())
        foreach (var a in Enum.GetValues<PhysicalAction>())
        {
            if (allowed.Contains((s, v, a))) continue;
            var r = PhysicalWorkflow.Next(s, v, a);
            r.Error.ShouldBe("invalid_state", $"{s}/{v}/{a}");
            r.Status.ShouldBe(s);
            r.Verification.ShouldBe(v);
        }
    }

    [Fact]
    public void Imported_record_that_is_already_verified_cannot_be_verified_again() =>
        PhysicalWorkflow.Next(Completed, Verified, VerifyPass).Error.ShouldBe("invalid_state");
}

public class VerificationRulesTests
{
    private static readonly Guid A = Guid.NewGuid(), B = Guid.NewGuid();
    private static readonly DateOnly Today = new(2026, 11, 4);
    private static Dictionary<string, bool> AllTicked() => VerificationRules.CheckKeys.ToDictionary(k => k, _ => true);
    private static List<SignatoryCheck> AllPresent() => [new(A, true, new DateOnly(2026, 11, 1)), new(B, true, null)];

    private static string? Validate(VerificationOutcome o, Dictionary<string, bool>? checks = null, List<SignatoryCheck>? sigs = null,
        string? custodian = "Nok T.", string? location = "Finance cabinet 2", string? reason = null) =>
        VerificationRules.Validate(o, checks ?? AllTicked(), sigs ?? AllPresent(), [A, B], custodian, location, reason, Today);

    [Fact] public void Everything_ticked_and_present_passes() => Validate(VerificationOutcome.Verified).ShouldBeNull();

    [Fact]
    public void Any_unticked_or_missing_check_blocks_verified()
    {
        foreach (var key in VerificationRules.CheckKeys)
        {
            var unticked = AllTicked(); unticked[key] = false;
            Validate(VerificationOutcome.Verified, unticked).ShouldBe("incomplete_checks", key);
            var missing = AllTicked(); missing.Remove(key);
            Validate(VerificationOutcome.Verified, missing).ShouldBe("incomplete_checks", key);
        }
    }

    [Fact] public void A_missing_signer_blocks_verified() =>
        Validate(VerificationOutcome.Verified, sigs: [new(A, true, null), new(B, false, null)]).ShouldBe("incomplete_checks");

    [Fact] public void Custody_is_required_to_verify()
    {
        Validate(VerificationOutcome.Verified, custodian: " ").ShouldBe("custody_required");
        Validate(VerificationOutcome.Verified, location: null).ShouldBe("custody_required");
    }

    [Fact] public void Every_expected_signer_needs_an_answer_and_no_strangers()
    {
        Validate(VerificationOutcome.Verified, sigs: [new(A, true, null)]).ShouldBe("signatories_mismatch");
        Validate(VerificationOutcome.Returned, sigs: [new(A, true, null), new(B, true, null), new(Guid.NewGuid(), true, null)], reason: "x").ShouldBe("signatories_mismatch");
    }

    [Fact] public void Unknown_check_key_is_invalid()
    {
        var checks = AllTicked(); checks["looks_fine"] = true;
        Validate(VerificationOutcome.Verified, checks).ShouldBe("invalid_check");
    }

    [Fact] public void Returning_needs_a_reason_but_not_complete_checks()
    {
        Validate(VerificationOutcome.Returned, sigs: [new(A, true, null), new(B, false, null)]).ShouldBe("reason_required");
        Validate(VerificationOutcome.Returned, checks: new(), sigs: [new(A, false, null), new(B, false, null)], custodian: null, location: null, reason: "Page 2 missing").ShouldBeNull();
        Validate(VerificationOutcome.Returned, reason: new string('x', VerificationRules.MaxReason + 1)).ShouldBe("too_long");
    }

    [Fact] public void Stated_signing_date_cannot_be_in_the_future() =>
        Validate(VerificationOutcome.Verified, sigs: [new(A, true, Today.AddDays(1)), new(B, true, null)]).ShouldBe("stated_date_in_future");

    [Fact] public void Text_limits_apply() =>
        Validate(VerificationOutcome.Verified, custodian: new string('x', VerificationRules.MaxCustody + 1)).ShouldBe("too_long");
}
