namespace BplDocs.Domain.Organization;

public sealed class Department
{
    public Guid Id { get; init; }
    public string Code { get; set; } = "";
    public string NameEn { get; set; } = "";
    public string NameTh { get; set; } = "";
    public bool IsActive { get; set; } = true;   // inactive departments cannot receive new documents or memberships
}
