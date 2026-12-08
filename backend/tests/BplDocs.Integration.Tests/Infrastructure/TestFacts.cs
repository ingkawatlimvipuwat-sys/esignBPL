using BplDocs.Domain.Access;
using BplDocs.Domain.Documents;

namespace BplDocs.Integration.Tests.Infrastructure;

/// Test-only: builds facts from an entity whose AccessEntries and Assignments were explicitly loaded.
public static class TestFacts
{
    public static DocumentAccessFacts From(Document d) => new(
        d.DepartmentId, d.CreatorId,
        d.AccessEntries.Where(a => a.RevokedAt == null).Select(a => new AccessEntryFact(a.PrincipalKind, a.PrincipalId, a.Effect)).ToList(),
        d.Assignments.Where(a => BplDocs.Domain.Documents.RouteRules.IsActive(a.Status)).Select(a => a.UserId).ToHashSet());
}
