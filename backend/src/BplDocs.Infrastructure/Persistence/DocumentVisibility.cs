using BplDocs.Domain.Access;
using BplDocs.Domain.Documents;
using BplDocs.Domain.Organization;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Infrastructure.Persistence;

/// SQL form of DocumentAccessPolicy.CanView. Every list, count, search and export query MUST start here.
/// Keep in lock-step with the domain policy; VisibilityParityTests enforces equivalence.
public static class DocumentVisibility
{
    /// Same set as RouteRules.IsActive: a person holding one of these on any route of the document is a signatory.
    public static readonly AssignmentStatus[] ActiveAssignment = [AssignmentStatus.Assigned, AssignmentStatus.Signed, AssignmentStatus.Paused, AssignmentStatus.Returned];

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
            d.Assignments.Any(s => s.UserId == userId && ActiveAssignment.Contains(s.Status)) ||
            d.AccessEntries.Any(a => a.RevokedAt == null && a.Effect == AccessEffect.Grant &&
                ((a.PrincipalKind == PrincipalKind.User && a.PrincipalId == userId) ||
                 (a.PrincipalKind == PrincipalKind.Group && groupIds.Contains(a.PrincipalId)) ||
                 (a.PrincipalKind == PrincipalKind.Role && roleIds.Contains(a.PrincipalId)))));
    }

    /// Loads the facts for one document straight from the database (never from a possibly partially
    /// loaded entity, which would silently drop exclusions). Returns null when the document does not exist.
    public static async Task<DocumentAccessFacts?> LoadFactsAsync(this BplDocsDbContext ctx, Guid documentId, CancellationToken ct)
    {
        var head = await ctx.Documents.AsNoTracking().Where(d => d.Id == documentId)
            .Select(d => new { d.DepartmentId, d.CreatorId }).SingleOrDefaultAsync(ct);
        if (head is null) return null;
        var entries = await ctx.AccessEntries.AsNoTracking()
            .Where(a => a.DocumentId == documentId && a.RevokedAt == null)
            .Select(a => new AccessEntryFact(a.PrincipalKind, a.PrincipalId, a.Effect)).ToListAsync(ct);
        var signatories = await ctx.SignatoryAssignments.AsNoTracking()
            .Where(s => s.DocumentId == documentId && ActiveAssignment.Contains(s.Status)).Select(s => s.UserId).Distinct().ToListAsync(ct);
        return new DocumentAccessFacts(head.DepartmentId, head.CreatorId, entries, signatories.ToHashSet());
    }
}
