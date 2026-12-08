namespace BplDocs.Domain.Documents;

/// One upload of a signed scan for a version. Never overwritten: a correction is a new submission.
public sealed class PhysicalSubmission
{
    public Guid Id { get; init; }
    public Guid DocumentId { get; init; }
    public Guid VersionId { get; init; }
    public Guid ScanFileId { get; init; }
    public Guid SubmittedBy { get; init; }
    public DateTimeOffset SubmittedAt { get; init; } = DateTimeOffset.UtcNow;   // received by the system; never a signing date (I5)
    public string IdempotencyKey { get; init; } = "";
}
