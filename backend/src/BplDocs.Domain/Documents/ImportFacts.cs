namespace BplDocs.Domain.Documents;

/// What is known about an imported, already-signed document. Unknown stays explicitly unknown (handoff §3, I5).
public sealed class ImportFacts
{
    public Guid DocumentId { get; init; }
    public bool SignatoriesUnknown { get; init; }
    public List<string> StatedSignatories { get; init; } = [];   // empty when unknown
    public DateOnly? SigningDate { get; init; }
    public bool SigningDateUnknown { get; init; }                // true exactly when SigningDate is null
    public string Custodian { get; init; } = "";
    public string Location { get; init; } = "";
}
