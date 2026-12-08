using BplDocs.Domain.Access;

namespace BplDocs.Domain.Documents;

public sealed class Document
{
    public Guid Id { get; init; }
    public string Reference { get; init; } = "";
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    public Guid DepartmentId { get; set; }
    public Guid TypeId { get; set; }
    public DateOnly? DocumentDate { get; set; }   // null = unknown (never invent)
    public DateOnly? DueDate { get; set; }
    public Classification Classification { get; set; }
    public SignatureMethod SignatureMethod { get; set; }
    public DocumentStatus Status { get; set; }
    public Provenance Provenance { get; set; }
    public VerificationState VerificationState { get; set; }
    public string? CurrentCustodian { get; set; }      // copy of the latest CustodyEvent (who holds the paper original)
    public string? CurrentPaperLocation { get; set; }
    public List<string> Tags { get; set; } = [];
    public Guid CreatorId { get; init; }
    public Guid OwnerId { get; set; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public uint Version { get; set; }             // mapped to xmin (optimistic concurrency)
    public List<DocumentVersion> Versions { get; init; } = [];
    public List<AccessEntry> AccessEntries { get; init; } = [];
    public List<SignatoryAssignment> Assignments { get; init; } = [];   // every route revision; used by the visibility filter
}
