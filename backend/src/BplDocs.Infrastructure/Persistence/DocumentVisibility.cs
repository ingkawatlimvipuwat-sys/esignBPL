using BplDocs.Domain.Access;
using BplDocs.Domain.Documents;
using BplDocs.Domain.Organization;

namespace BplDocs.Infrastructure.Persistence;

/// SQL form of DocumentAccessPolicy.CanView. Every list, count, search and export query MUST start here.
/// Keep in lock-step with the domain policy; VisibilityParityTests enforces equivalence.
public static class DocumentVisibility
{
    public static IQueryable<Document> VisibleTo(this IQueryable<Document> docs, Actor actor)
    {
        if (!actor.IsActive) return docs.Where(_ => false);
        if (actor.Has(Capability.ViewAllNoExclusions)) return docs;

        var userId = actor.UserId;
        var groupIds = actor.GroupIds.ToList();
        var roleIds = actor.RoleIds.ToList();                   // enabled roles: used for grants
        var exclusionRoleIds = actor.ExclusionRoleIds.ToList(); // all held roles: used for exclusions (fail closed)
        var adminDepts = actor.AdminDepartmentIds.ToList();
        var viewAll = actor.Has(Capability.ViewAllUnlessExcluded);

        var notExcluded = docs.Where(d => !d.AccessEntries.Any(a => a.RevokedAt == null && a.Effect == AccessEffect.Exclude &&
            ((a.PrincipalKind == PrincipalKind.User && a.PrincipalId == userId) ||
             (a.PrincipalKind == PrincipalKind.Group && groupIds.Contains(a.PrincipalId)) ||
             (a.PrincipalKind == PrincipalKind.Role && exclusionRoleIds.Contains(a.PrincipalId)) ||
             (a.PrincipalKind != PrincipalKind.User && a.PrincipalKind != PrincipalKind.Group && a.PrincipalKind != PrincipalKind.Role))));

        if (viewAll) return notExcluded;

        return notExcluded.Where(d =>
            adminDepts.Contains(d.DepartmentId) ||
            d.CreatorId == userId ||
            // Stage 3: || signatory assignments for userId
            d.AccessEntries.Any(a => a.RevokedAt == null && a.Effect == AccessEffect.Grant &&
                ((a.PrincipalKind == PrincipalKind.User && a.PrincipalId == userId) ||
                 (a.PrincipalKind == PrincipalKind.Group && groupIds.Contains(a.PrincipalId)) ||
                 (a.PrincipalKind == PrincipalKind.Role && roleIds.Contains(a.PrincipalId)))));
    }

    public static DocumentAccessFacts ToFacts(this Document d) => new(
        d.DepartmentId, d.CreatorId,
        d.AccessEntries.Where(a => a.RevokedAt == null).Select(a => new AccessEntryFact(a.PrincipalKind, a.PrincipalId, a.Effect)).ToList(),
        new HashSet<Guid>());
}
