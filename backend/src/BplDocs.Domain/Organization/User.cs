namespace BplDocs.Domain.Organization;

public sealed class User
{
    public Guid Id { get; init; }
    public string Issuer { get; set; } = "";   // OIDC issuer (or "dev")
    public string Subject { get; set; } = "";  // OIDC subject; identity = (Issuer, Subject), never email
    public string DisplayName { get; set; } = "";
    public string? Email { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}
