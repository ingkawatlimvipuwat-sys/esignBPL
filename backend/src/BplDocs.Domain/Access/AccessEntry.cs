namespace BplDocs.Domain.Access;

public enum PrincipalKind { User = 0, Role = 1, Group = 2 }
public enum AccessEffect { Grant = 0, Exclude = 1 }

/// Never deleted: revocation sets RevokedAt so history is preserved (handoff I6).
public sealed class AccessEntry
{
    public Guid Id { get; init; }
    public Guid DocumentId { get; init; }
    public PrincipalKind PrincipalKind { get; init; }
    public Guid PrincipalId { get; init; }
    public AccessEffect Effect { get; init; }
    public string? Reason { get; init; }
    public Guid CreatedBy { get; init; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
    public Guid? RevokedBy { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public bool IsActive => RevokedAt is null;
}
