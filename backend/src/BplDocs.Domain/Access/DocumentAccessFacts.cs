namespace BplDocs.Domain.Access;

public sealed record AccessEntryFact(PrincipalKind Kind, Guid PrincipalId, AccessEffect Effect);

public sealed record DocumentAccessFacts(
    Guid DepartmentId,
    Guid CreatorId,
    IReadOnlyCollection<AccessEntryFact> ActiveEntries,
    IReadOnlySet<Guid> SignatoryUserIds);   // empty until Stage 3
