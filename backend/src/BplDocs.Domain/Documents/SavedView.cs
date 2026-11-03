namespace BplDocs.Domain.Documents;

public sealed class SavedView
{
    public Guid Id { get; init; }
    public Guid UserId { get; init; }
    public string Name { get; set; } = "";
    public string QueryJson { get; set; } = "{}";   // serialized register filter
}
