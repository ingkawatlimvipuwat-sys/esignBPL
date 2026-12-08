namespace BplDocs.Domain.Documents;

/// Someone expected to sign the paper document: a company person (UserId) or an outsider by name (D-037 Q3). Listing a
/// person gives no access (D-037 Q4). Removed entries are kept (RemovedAt) so history stays explainable.
public sealed class ExpectedSignatory
{
    public Guid Id { get; init; }
    public Guid DocumentId { get; init; }
    public int Order { get; set; }
    public Guid? UserId { get; init; }
    public string? ExternalName { get; init; }
    public string? ExternalOrganisation { get; init; }
    public string? Position { get; init; }
    public Guid CreatedBy { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? RemovedAt { get; set; }
    public Guid? RemovedBy { get; set; }
}
