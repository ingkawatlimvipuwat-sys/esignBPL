namespace BplDocs.Domain.Documents;

public sealed class ExclusionRequest
{
    public Guid Id { get; init; }
    public Guid DocumentId { get; init; }
    public Guid TargetUserId { get; init; }
    public string Reason { get; init; } = "";
    public Guid RequestedBy { get; init; }
    public DateTimeOffset RequestedAt { get; init; } = DateTimeOffset.UtcNow;
    public ExclusionRequestStatus Status { get; set; }
    public Guid? DecidedBy { get; set; }
    public DateTimeOffset? DecidedAt { get; set; }
    public string? DecisionNote { get; set; }
}
