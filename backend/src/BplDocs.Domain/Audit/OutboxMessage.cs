namespace BplDocs.Domain.Audit;

public sealed class OutboxMessage
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public DateTimeOffset OccurredAt { get; init; } = DateTimeOffset.UtcNow;
    public string Type { get; init; } = "";        // DocumentRegistered, ...
    public int SchemaVersion { get; init; } = 1;
    public string PayloadJson { get; init; } = "{}"; // ids only, no titles (handoff §9)
    public DateTimeOffset? ProcessedAt { get; set; }
    public int Attempts { get; set; }
}
