namespace BplDocs.Domain.Organization;

public sealed class Role
{
    public Guid Id { get; init; }
    public string Key { get; set; } = "";
    public string NameEn { get; set; } = "";
    public string NameTh { get; set; } = "";
    public List<Capability> Capabilities { get; set; } = [];
    public bool IsRestricted { get; set; }   // assignment needs Capability.AssignRestrictedRoles
    public bool IsEnabled { get; set; } = true;
}
