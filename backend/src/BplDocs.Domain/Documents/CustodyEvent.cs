namespace BplDocs.Domain.Documents;

/// Where the paper original is and who holds it, as recorded by a person (append-only). The system cannot confirm it.
public sealed class CustodyEvent
{
    public Guid Id { get; init; }
    public Guid DocumentId { get; init; }
    public string Custodian { get; init; } = "";
    public string Location { get; init; } = "";
    public Guid RecordedBy { get; init; }
    public DateTimeOffset RecordedAt { get; init; } = DateTimeOffset.UtcNow;
    public CustodySource Source { get; init; }
}
