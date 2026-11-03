namespace BplDocs.Domain.Documents;

public sealed class FileArtifact
{
    public Guid Id { get; init; }
    public Guid VersionId { get; init; }
    public FileRole Role { get; init; }
    public string StorageKey { get; set; } = "";       // opaque, server-generated
    public string OriginalFilename { get; init; } = "";
    public string MediaType { get; init; } = "application/pdf";
    public long SizeBytes { get; set; }
    public string? Sha256 { get; set; }
    public FileStatus Status { get; set; }
    public string? RejectionReason { get; set; }
    public int? PageCount { get; set; }
    public bool HasExtractableText { get; set; }
    public DateTimeOffset ReceivedAt { get; init; } = DateTimeOffset.UtcNow;
    public Guid UploadedBy { get; init; }
}
