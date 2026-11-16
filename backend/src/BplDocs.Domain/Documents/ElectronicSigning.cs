namespace BplDocs.Domain.Documents;

/// One signing route for one content version. A document has at most one open revision; closed ones are history
/// (a correction or a late addition after completion opens a new revision, the old one is never edited again).
public sealed class WorkflowRevision
{
    public Guid Id { get; init; }
    public Guid DocumentId { get; init; }
    public Guid VersionId { get; set; }               // fixed once the route has started; a draft route follows the latest draft content
    public int Number { get; init; }
    public RouteMode Mode { get; set; }
    public bool IsFinal { get; set; }                 // the admin's "no more signers" mark; completion needs it
    public Guid CreatedBy { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ClosedAt { get; set; }
    public string? ClosedReason { get; set; }         // completed | superseded_by_version | rejected
    public uint Version { get; set; }                 // xmin: route edits and signatures touch this row so races are detected
}

public sealed class RouteStage
{
    public Guid Id { get; init; }
    public Guid RevisionId { get; init; }
    public int Order { get; set; }
    public string? Name { get; set; }
    public DateTimeOffset? ReleasedAt { get; set; }   // released once, never un-released
    public Guid? ReleasedBy { get; set; }             // null = released by the system (ordered / any-order mode)
}

/// A person's place on a route. Holding an active place gives view access (unless excluded). The signature spot is in
/// fractions (0-1) of the visible page, origin top-left (D-040); null until the admin places it.
public sealed class SignatoryAssignment
{
    public Guid Id { get; init; }
    public Guid DocumentId { get; init; }
    public Guid RevisionId { get; init; }
    public Guid StageId { get; set; }
    public Guid UserId { get; init; }
    public bool Required { get; set; } = true;
    public AssignmentStatus Status { get; set; }
    public Guid? ReplacedById { get; set; }           // the assignment that took this place (replace or hand-over)
    public Guid? HandedOverFromId { get; init; }      // the assignment this one took over from
    public string? ChangeReason { get; set; }
    public int? FieldPage { get; set; }
    public double? FieldX { get; set; }
    public double? FieldY { get; set; }
    public double? FieldW { get; set; }
    public double? FieldH { get; set; }
    public bool FieldConfirmed { get; set; }
    public Guid CreatedBy { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}

/// One recorded signature. Append-only (database trigger); one per assignment; chained per document (D-040, plan option A).
public sealed class SignatureEvidence
{
    public Guid Id { get; init; }
    public Guid AssignmentId { get; init; }
    public Guid DocumentId { get; init; }
    public Guid VersionId { get; init; }
    public Guid RevisionId { get; init; }
    public Guid SignerId { get; init; }
    public DateTimeOffset SignedAt { get; init; }     // server time, whole microseconds
    public string BasePdfSha256 { get; init; } = "";
    public string ManifestSha256 { get; init; } = "";
    public DateTimeOffset AuthTime { get; init; }
    public string AuthMethod { get; init; } = "";
    public string IntentText { get; init; } = "";
    public string IntentLanguage { get; init; } = "";
    public SignatureSource Source { get; init; }
    public string StrokesJson { get; init; } = "";    // canonical form (StrokeRules.Canonical)
    public string StrokesSha256 { get; init; } = "";
    public string IdempotencyKey { get; init; } = "";
    public string? PreviousEvidenceSha256 { get; init; }
    public string EvidenceSha256 { get; init; } = "";

    public EvidenceFacts ToFacts() => new(Id, AssignmentId, DocumentId, VersionId, RevisionId, SignerId, SignedAt, BasePdfSha256, ManifestSha256,
        AuthTime, AuthMethod, IntentText, IntentLanguage, Source, StrokesSha256, IdempotencyKey, PreviousEvidenceSha256);
}

/// A signature a person saved for reuse (D-002). One current per user; replaced ones are kept.
public sealed class StoredSignature
{
    public Guid Id { get; init; }
    public Guid UserId { get; init; }
    public string StrokesJson { get; init; } = "";
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ReplacedAt { get; set; }
}

public enum FinalisationStatus { Pending = 0, Done = 1 }

/// Work order for building the final PDF and evidence file of a completed revision. Retried until it succeeds (I3, I7).
public sealed class FinalisationJob
{
    public Guid Id { get; init; }
    public Guid DocumentId { get; init; }
    public Guid RevisionId { get; init; }
    public FinalisationStatus Status { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedAt { get; set; }
    public Guid? FinalPdfFileId { get; set; }
    public Guid? EvidenceFileId { get; set; }
}
