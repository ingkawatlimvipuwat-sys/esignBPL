using BplDocs.Domain.Access;
using BplDocs.Domain.Organization;

namespace BplDocs.Domain.Tests;

public static class TestActors
{
    public static readonly Guid Finance = Guid.Parse("00000000-0000-0000-0000-00000000f001");
    public static readonly Guid Legal = Guid.Parse("00000000-0000-0000-0000-00000000f002");
    public static readonly Guid AuditGroup = Guid.Parse("00000000-0000-0000-0000-00000000a001");
    public static readonly Guid VpRole = Guid.Parse("00000000-0000-0000-0000-00000000b002");

    public static Actor Make(Guid? id = null, bool active = true, Capability[]? caps = null,
        Guid[]? adminOf = null, Guid[]? memberOf = null, Guid[]? roles = null, Guid[]? groups = null) =>
        new(id ?? Guid.NewGuid(), active, (caps ?? []).ToHashSet(), (adminOf ?? []).ToHashSet(),
            (memberOf ?? adminOf ?? []).ToHashSet(), (roles ?? []).ToHashSet(), (groups ?? []).ToHashSet(), (roles ?? []).ToHashSet());

    public static Actor Md(Guid? id = null, bool active = true) => Make(id, active, [Capability.ViewAllNoExclusions]);
    public static Actor Vp(Guid? id = null) => Make(id, caps: [Capability.ViewAllUnlessExcluded], roles: [VpRole]);
    public static Actor FinanceAdmin(Guid? id = null) => Make(id, adminOf: [Finance]);
    public static Actor Employee(Guid? id = null, Guid[]? groups = null) => Make(id, memberOf: [Finance], groups: groups);
    public static Actor TechAdmin() => Make(caps: [Capability.SystemAdministration]);
    public static Actor RecordsAdmin() => Make(caps: [Capability.RecordsAdministration]);
    /// D-033: MD, VP and technical administrators also hold ManageAccessExceptions.
    public static Actor ExceptionsVp(Guid? id = null) => Make(id, caps: [Capability.ViewAllUnlessExcluded, Capability.ManageAccessExceptions], roles: [VpRole]);
    public static Actor ExceptionsTechAdmin(Guid? id = null) => Make(id, caps: [Capability.SystemAdministration, Capability.ManageAccessExceptions]);

    public static DocumentAccessFacts Doc(Guid creator, Guid? dept = null, AccessEntryFact[]? entries = null, Guid[]? signatories = null) =>
        new(dept ?? Finance, creator, entries ?? [], (signatories ?? []).ToHashSet());

    public static AccessEntryFact ExcludeUser(Guid u) => new(PrincipalKind.User, u, AccessEffect.Exclude);
    public static AccessEntryFact GrantUser(Guid u) => new(PrincipalKind.User, u, AccessEffect.Grant);
    public static AccessEntryFact ExcludeGroup(Guid g) => new(PrincipalKind.Group, g, AccessEffect.Exclude);
    public static AccessEntryFact GrantGroup(Guid g) => new(PrincipalKind.Group, g, AccessEffect.Grant);
    public static AccessEntryFact GrantRole(Guid r) => new(PrincipalKind.Role, r, AccessEffect.Grant);
    public static AccessEntryFact ExcludeRole(Guid r) => new(PrincipalKind.Role, r, AccessEffect.Exclude);
}
