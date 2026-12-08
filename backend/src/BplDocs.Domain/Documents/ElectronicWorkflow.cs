namespace BplDocs.Domain.Documents;

public enum ElectronicAction { ConfirmElectronic, Sign, BeginFinalising, FinalArtifactsStored, Return, NewVersion, Resume, Reject, NewRevision }
public enum RouteMode { Ordered = 0, AnyOrder = 1, Manual = 2 }
public enum AssignmentStatus { Assigned = 0, Signed = 1, Paused = 2, Removed = 3, Replaced = 4, HandedOver = 5, Returned = 6, Rejected = 7 }

public sealed record ElectronicState(DocumentStatus Status, string? Error);

/// Stage 3 electronic-signing state machine (plan 2026-11-04-stage-3-electronic.md). Pure: callers check that the document's
/// method is Electronic and apply the result in the same transaction as the audit event. Any pair not listed answers
/// `invalid_state` and leaves the status unchanged. BeginFinalising additionally needs RouteRules.IsComplete.
public static class ElectronicWorkflow
{
    public static ElectronicState Next(DocumentStatus status, ElectronicAction action) => (status, action) switch
    {
        (DocumentStatus.Draft, ElectronicAction.ConfirmElectronic) => new(DocumentStatus.InProgress, null),
        (DocumentStatus.InProgress, ElectronicAction.Sign) => new(DocumentStatus.InProgress, null),
        (DocumentStatus.InProgress, ElectronicAction.BeginFinalising) => new(DocumentStatus.Finalising, null),
        (DocumentStatus.Finalising, ElectronicAction.FinalArtifactsStored) => new(DocumentStatus.Completed, null),
        (DocumentStatus.InProgress, ElectronicAction.Return) => new(DocumentStatus.ReturnedForCorrection, null),
        (DocumentStatus.ReturnedForCorrection, ElectronicAction.NewVersion or ElectronicAction.Resume) => new(DocumentStatus.InProgress, null),
        (DocumentStatus.InProgress or DocumentStatus.ReturnedForCorrection, ElectronicAction.Reject) => new(DocumentStatus.Rejected, null),
        (DocumentStatus.Completed, ElectronicAction.NewRevision) => new(DocumentStatus.InProgress, null),
        _ => new(status, "invalid_state"),
    };
}

public sealed record StageFacts(Guid Id, int Order, bool Released);
public sealed record AssignmentFacts(Guid Id, Guid StageId, Guid UserId, bool Required, AssignmentStatus Status, bool FieldConfirmed);
/// Snapshot of one workflow revision. Open = not closed (a closed revision is history and can never be signed).
public sealed record RouteFacts(RouteMode Mode, bool IsFinal, bool Open, IReadOnlyList<StageFacts> Stages, IReadOnlyList<AssignmentFacts> Assignments);

/// Pure rules for a signing route. Error strings are the API error codes.
public static class RouteRules
{
    /// Still on the route: holds a place, blocks a duplicate, and (if required) must sign before completion.
    public static bool IsActive(AssignmentStatus s) =>
        s is AssignmentStatus.Assigned or AssignmentStatus.Signed or AssignmentStatus.Paused or AssignmentStatus.Returned;

    public static string? ValidateShape(RouteFacts route)
    {
        var active = route.Assignments.Where(a => IsActive(a.Status)).ToList();
        if (!active.Any(a => a.Required)) return "route_empty";
        if (route.Stages.Select(s => s.Order).Distinct().Count() != route.Stages.Count) return "invalid_stage_order";
        if (active.Any(a => route.Stages.All(s => s.Id != a.StageId))) return "invalid_stage";
        if (route.Stages.Any(s => active.All(a => a.StageId != s.Id))) return "stage_empty";
        if (active.GroupBy(a => a.UserId).Any(g => g.Count() > 1)) return "duplicate";
        return null;
    }

    /// Stages opened when the route starts: the first (Ordered, Manual) or all (AnyOrder). A stage whose required signer
    /// has no confirmed signature spot is never opened.
    public static IReadOnlyList<Guid> InitialRelease(RouteFacts route) => route.Mode == RouteMode.Manual
        ? Ordered(route).Take(1).Where(s => !s.Released && FieldsReady(route, s.Id)).Select(s => s.Id).ToList()
        : ReleaseAfterChange(route);

    /// Stages to open after a signature, a removal or a newly confirmed spot. Manual mode: none (the admin opens them).
    public static IReadOnlyList<Guid> ReleaseAfterChange(RouteFacts route)
    {
        var release = new List<Guid>();
        if (!route.Open || route.Mode == RouteMode.Manual) return release;
        foreach (var stage in Ordered(route))
        {
            var ready = FieldsReady(route, stage.Id);
            if (!stage.Released && ready) release.Add(stage.Id);
            if (route.Mode == RouteMode.AnyOrder) continue;
            // Ordered: go on to the next stage only when this one is open and fully signed.
            if ((!stage.Released && !ready) || !StageSigned(route, stage.Id)) break;
        }
        return release;
    }

    public static string? CanReleaseStage(RouteFacts route, Guid stageId)
    {
        if (!route.Open) return "revision_closed";
        var stage = route.Stages.FirstOrDefault(s => s.Id == stageId);
        if (stage is null) return "not_found";
        if (stage.Released) return "invalid_state";
        return FieldsReady(route, stageId) ? null : "field_missing";
    }

    /// Gate 2: only the assigned person, only when their stage is open. Capabilities (MD, VP, admin) play no part.
    public static string? CanSign(RouteFacts route, AssignmentFacts assignment, Guid userId)
    {
        if (!route.Open) return "revision_closed";
        if (assignment.UserId != userId) return "not_assignee";
        var status = StatusError(assignment.Status);
        if (status is not null) return status;
        if (route.Stages.FirstOrDefault(s => s.Id == assignment.StageId) is not { Released: true }) return "not_released";
        return assignment.FieldConfirmed ? null : "field_missing";
    }

    /// D-039 Q3: the assignee may pass their place on before signing; the target must not already be on the route.
    public static string? CanHandOver(RouteFacts route, AssignmentFacts assignment, Guid userId, Guid toUserId)
    {
        if (!route.Open) return "revision_closed";
        if (assignment.UserId != userId) return "not_assignee";
        var status = StatusError(assignment.Status);
        if (status is not null) return status;
        return HasActiveAssignment(route, toUserId) ? "duplicate" : null;
    }

    public static bool HasActiveAssignment(RouteFacts route, Guid userId) =>
        route.Assignments.Any(a => a.UserId == userId && IsActive(a.Status));

    /// Every required person still on the route has signed (and at least one signature exists).
    public static bool AllCurrentSigned(RouteFacts route)
    {
        var active = route.Assignments.Where(a => IsActive(a.Status)).ToList();
        return active.Any(a => a.Status == AssignmentStatus.Signed) && active.Where(a => a.Required).All(a => a.Status == AssignmentStatus.Signed);
    }

    /// Completion needs the admin's "final" mark as well (late additions stay possible until then).
    public static bool IsComplete(RouteFacts route) => route.Open && route.IsFinal && AllCurrentSigned(route);

    private static string? StatusError(AssignmentStatus s) => s switch
    {
        AssignmentStatus.Assigned => null,
        AssignmentStatus.Signed => "already_signed",
        AssignmentStatus.Paused or AssignmentStatus.Returned => "assignment_paused",
        _ => "assignment_inactive",
    };

    private static IEnumerable<StageFacts> Ordered(RouteFacts route) => route.Stages.OrderBy(s => s.Order);

    private static bool FieldsReady(RouteFacts route, Guid stageId) =>
        route.Assignments.Where(a => a.StageId == stageId && a.Required && IsActive(a.Status)).All(a => a.FieldConfirmed);

    private static bool StageSigned(RouteFacts route, Guid stageId) =>
        route.Assignments.Where(a => a.StageId == stageId && a.Required && IsActive(a.Status)).All(a => a.Status == AssignmentStatus.Signed);
}

/// Where a signature is drawn: fractions (0-1) of the visible page, origin top-left (D-040). Page is 1-based.
public sealed record SignatureField(int Page, double X, double Y, double W, double H);

public static class SignatureFieldRules
{
    public const double MinW = 0.05, MinH = 0.02;

    public static string? Validate(SignatureField f, int pageCount)
    {
        if (!(double.IsFinite(f.X) && double.IsFinite(f.Y) && double.IsFinite(f.W) && double.IsFinite(f.H))) return "field_out_of_page";
        if (f.Page < 1 || f.Page > pageCount || f.X < 0 || f.Y < 0 || f.W <= 0 || f.H <= 0 || f.X + f.W > 1 || f.Y + f.H > 1) return "field_out_of_page";
        return f.W < MinW || f.H < MinH ? "field_too_small" : null;
    }
}
