namespace BplDocs.Domain.Documents;

public sealed class DocumentType
{
    public Guid Id { get; init; }
    public string Key { get; set; } = "";
    public string NameEn { get; set; } = "";
    public string NameTh { get; set; } = "";
    public bool ElectronicSigningEligible { get; set; }      // used from Stage 3; default false
    public bool StoredSignatureAllowed { get; set; } = true; // D-002
    public bool IsActive { get; set; } = true;               // inactive types cannot be used for new documents
    public Classification DefaultClassification { get; set; } = Classification.DepartmentRestricted;
}
