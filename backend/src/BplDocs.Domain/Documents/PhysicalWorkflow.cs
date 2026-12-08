namespace BplDocs.Domain.Documents;

public enum PhysicalAction { ConfirmPhysical, ConfirmImported, SubmitScan, VerifyPass, VerifyReturn, NewVersion }
public enum VerificationOutcome { Verified = 1, Returned = 2 }

public sealed record PhysicalState(DocumentStatus Status, VerificationState Verification, string? Error);

/// Stage 2 paper-signing state machine (plan 2026-11-04-stage-2-physical.md). Pure: callers apply the result in the same
/// transaction as the audit event. Any pair not listed answers `invalid_state` and leaves the state unchanged.
public static class PhysicalWorkflow
{
    public static PhysicalState Next(DocumentStatus status, VerificationState verification, PhysicalAction action) =>
        (status, verification, action) switch
        {
            (DocumentStatus.Draft, VerificationState.None, PhysicalAction.ConfirmPhysical) => Ok(DocumentStatus.AwaitingSignatures, VerificationState.None),
            (DocumentStatus.Draft, VerificationState.None, PhysicalAction.ConfirmImported) => Ok(DocumentStatus.Completed, VerificationState.NotVerified),
            (DocumentStatus.AwaitingSignatures or DocumentStatus.ReturnedForCorrection, VerificationState.None, PhysicalAction.SubmitScan)
                => Ok(DocumentStatus.AwaitingVerification, VerificationState.None),
            (DocumentStatus.AwaitingVerification, VerificationState.None, PhysicalAction.VerifyPass) => Ok(DocumentStatus.Completed, VerificationState.Verified),
            (DocumentStatus.AwaitingVerification, VerificationState.None, PhysicalAction.VerifyReturn) => Ok(DocumentStatus.ReturnedForCorrection, VerificationState.None),
            (DocumentStatus.Completed, VerificationState.NotVerified, PhysicalAction.VerifyPass) => Ok(DocumentStatus.Completed, VerificationState.Verified),
            (DocumentStatus.AwaitingSignatures or DocumentStatus.AwaitingVerification or DocumentStatus.ReturnedForCorrection, VerificationState.None, PhysicalAction.NewVersion)
                => Ok(DocumentStatus.AwaitingSignatures, VerificationState.None),
            _ => new PhysicalState(status, verification, "invalid_state"),
        };

    private static PhysicalState Ok(DocumentStatus s, VerificationState v) => new(s, v, null);
}

/// One answer per expected signatory: present on the paper or not, and the date written next to the signature (null = unknown).
public sealed record SignatoryCheck(Guid ExpectedSignatoryId, bool Present, DateOnly? StatedDate);

/// What a checker must have recorded for each outcome. Visual checks only: none of this proves who signed (handoff §3).
public static class VerificationRules
{
    public const int MaxReason = 1000, MaxCustody = 200;

    /// Fixed checklist; the UI translates the keys.
    public static readonly IReadOnlyList<string> CheckKeys = ["all_pages_present", "matches_registered_original", "legible", "no_unexplained_changes"];

    public static string? Validate(VerificationOutcome outcome, IReadOnlyDictionary<string, bool> checks, IReadOnlyCollection<SignatoryCheck> signatories,
        IReadOnlyCollection<Guid> expectedSignatoryIds, string? custodian, string? location, string? reason, DateOnly today)
    {
        if (checks.Keys.Any(k => !CheckKeys.Contains(k))) return "invalid_check";
        var answered = signatories.Select(s => s.ExpectedSignatoryId).ToList();
        if (answered.Count != answered.Distinct().Count() || !answered.ToHashSet().SetEquals(expectedSignatoryIds)) return "signatories_mismatch";
        if (signatories.Any(s => s.StatedDate is { } d && d > today)) return "stated_date_in_future";
        if ((custodian?.Length ?? 0) > MaxCustody || (location?.Length ?? 0) > MaxCustody || (reason?.Trim().Length ?? 0) > MaxReason) return "too_long";
        if (outcome == VerificationOutcome.Returned)
            return string.IsNullOrWhiteSpace(reason) ? "reason_required" : null;
        if (outcome != VerificationOutcome.Verified) return "invalid_outcome";
        if (CheckKeys.Any(k => !checks.TryGetValue(k, out var ticked) || !ticked) || signatories.Any(s => !s.Present)) return "incomplete_checks";
        if (string.IsNullOrWhiteSpace(custodian) || string.IsNullOrWhiteSpace(location)) return "custody_required";
        return null;
    }
}
