namespace BplDocs.Domain.Audit;

public sealed class AuditEvent
{
    public long Id { get; init; }
    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
    public Guid? ActorUserId { get; init; }
    public string ActorKind { get; init; } = "user";      // user | system
    public string EventType { get; init; } = "";          // e.g. document.registered
    public Guid? DocumentId { get; init; }
    public Guid? VersionId { get; init; }
    public string CorrelationId { get; init; } = "";
    public string SummaryJson { get; init; } = "{}";      // permitted change summary only; no file content
}
