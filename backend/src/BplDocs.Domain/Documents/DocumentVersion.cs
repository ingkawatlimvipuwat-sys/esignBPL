namespace BplDocs.Domain.Documents;

/// Immutable once created. New content = new version (handoff I2, I4).
public sealed class DocumentVersion
{
    public Guid Id { get; init; }
    public Guid DocumentId { get; init; }
    public int Number { get; init; }
    public string? ManifestSha256 { get; set; }   // set once when all files are Ready
    public Guid CreatedBy { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public List<FileArtifact> Files { get; init; } = [];
}
