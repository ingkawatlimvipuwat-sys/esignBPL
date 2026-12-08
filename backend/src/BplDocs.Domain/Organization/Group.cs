namespace BplDocs.Domain.Organization;

public sealed class Group
{
    public Guid Id { get; init; }
    public string Name { get; set; } = "";
}

public sealed class GroupMember
{
    public Guid GroupId { get; init; }
    public Guid UserId { get; init; }
}
