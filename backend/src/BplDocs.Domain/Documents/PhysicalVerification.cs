namespace BplDocs.Domain.Documents;

/// One verification attempt (append-only). Records exactly what the checker ticked; a visual check, not proof of identity.
public sealed class PhysicalVerification
{
    public Guid Id { get; init; }
    public Guid DocumentId { get; init; }
    public Guid VersionId { get; init; }
    public Guid? SubmissionId { get; init; }          // null when an imported record is checked without a new scan
    public Guid CheckerId { get; init; }
    public DateTimeOffset CheckedAt { get; init; } = DateTimeOffset.UtcNow;
    public VerificationOutcome Outcome { get; init; }
    public string ChecksJson { get; init; } = "{}";        // check key -> ticked
    public string SignatoriesJson { get; init; } = "[]";   // [{expectedSignatoryId, present, statedDate|null}]
    public string? Custodian { get; init; }
    public string? Location { get; init; }
    public string? Reason { get; init; }
    public bool VerifiedByUploader { get; init; }      // D-037 Q1: allowed only when no other eligible checker exists
}
