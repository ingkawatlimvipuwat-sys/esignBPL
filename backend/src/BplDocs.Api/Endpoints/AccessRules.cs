using BplDocs.Api.Auth;
using BplDocs.Api.Errors;
using BplDocs.Domain.Access;
using BplDocs.Domain.Organization;
using BplDocs.Infrastructure.Audit;
using BplDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Api.Endpoints;

/// Rules shared by direct access changes and applied exclusion requests, so both paths enforce exactly the same constraints.
internal static class AccessRules
{
    public const int MaxReason = 500;

    internal sealed record Resolved(string DisplayName, bool HoldsViewAllNoExclusions, bool GroupHasViewAllMember);   // GroupHasViewAllMember is also true for a role held by an MD user
    internal sealed record AddResult(IResult? Error, AccessEntry? Entry, List<string> Warnings);

    /// Manager gate for access changes (D-007: managing does not require being able to view). Not a manager but able to view
    /// answers 403; neither answers the same neutral 404 as an unknown document.
    public static async Task<(DocumentAccessFacts? Facts, IResult? Error)> RequireManageAsync(BplDocsDbContext db, Actor actor, Guid documentId, CancellationToken ct)
    {
        var facts = await db.LoadFactsAsync(documentId, ct);
        if (facts is null) return (null, Problems.DocumentNotFound());
        if (DocumentAccessPolicy.CanManageAccess(actor, facts)) return (facts, null);
        return (null, DocumentAccessPolicy.CanView(actor, facts) ? Problems.Forbidden("forbidden") : Problems.DocumentNotFound());
    }

    /// Only a PostgreSQL unique violation (23505) means "duplicate"; every other database error propagates.
    public static bool IsUniqueViolation(DbUpdateException ex) => ex.InnerException is Npgsql.PostgresException { SqlState: "23505" };

    public static async Task<Resolved?> ResolveAsync(BplDocsDbContext db, PrincipalKind kind, Guid id, CancellationToken ct)
    {
        switch (kind)
        {
            case PrincipalKind.User:
            {
                var u = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.IsActive, ct);
                if (u is null) return null;
                var actor = await ActorLoader.LoadAsync(db, id, ct);
                return new Resolved(u.DisplayName, actor?.Has(Capability.ViewAllNoExclusions) == true, false);
            }
            case PrincipalKind.Role:
            {
                var r = await db.Roles.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
                if (r is null) return null;
                var holdsCap = r.Capabilities.Contains(Capability.ViewAllNoExclusions);
                // A role without the capability may still be held by an MD (who stays able to view): warn like for groups.
                var mdRoleIds = (await db.Roles.AsNoTracking().Where(x => x.IsEnabled).ToListAsync(ct))
                    .Where(x => x.Capabilities.Contains(Capability.ViewAllNoExclusions)).Select(x => x.Id).ToList();
                var mdHolders = db.Memberships.AsNoTracking().Where(m => m.DepartmentId == null && mdRoleIds.Contains(m.RoleId) && db.Users.Any(u => u.Id == m.UserId && u.IsActive)).Select(m => m.UserId);
                var anyMd = !holdsCap && await db.Memberships.AsNoTracking().AnyAsync(m => m.RoleId == id && mdHolders.Contains(m.UserId), ct);
                return new Resolved(r.NameEn, holdsCap, anyMd);
            }
            case PrincipalKind.Group:
            {
                var g = await db.Groups.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
                if (g is null) return null;
                var mdRoles = (await db.Roles.AsNoTracking().Where(r => r.IsEnabled).ToListAsync(ct))
                    .Where(r => r.Capabilities.Contains(Capability.ViewAllNoExclusions)).Select(r => r.Id).ToList();
                var hasMd = await db.GroupMembers.AsNoTracking().Where(gm => gm.GroupId == id).AnyAsync(gm =>
                    db.Users.Any(u => u.Id == gm.UserId && u.IsActive) &&
                    db.Memberships.Any(m => m.UserId == gm.UserId && m.DepartmentId == null && mdRoles.Contains(m.RoleId)), ct);
                return new Resolved(g.Name, false, hasMd);
            }
            default: return null;
        }
    }

    public static Task<bool> ActiveEntryExistsAsync(BplDocsDbContext db, Guid documentId, PrincipalKind kind, Guid principalId, AccessEffect effect, CancellationToken ct) =>
        db.AccessEntries.AnyAsync(a => a.DocumentId == documentId && a.RevokedAt == null && a.PrincipalKind == kind && a.PrincipalId == principalId && a.Effect == effect, ct);

    /// Validates and adds one entry plus its audit/outbox rows to the unit of work (caller saves). `field` names the principal
    /// field in 422 errors. Order: reason, principal exists, MD protection, duplicate, grant-while-excluded.
    public static async Task<AddResult> AddEntryAsync(BplDocsDbContext db, Actor actor, Guid documentId, PrincipalKind kind, Guid principalId,
        AccessEffect effect, string? reason, string correlationId, string field, CancellationToken ct, bool removeFromRoute = false)
    {
        var trimmed = reason?.Trim();
        if (effect == AccessEffect.Exclude && string.IsNullOrEmpty(trimmed)) return Fail(Problems.Validation(("reason", "required")));
        if (trimmed is { Length: > MaxReason }) return Fail(Problems.Validation(("reason", "too_long")));
        var principal = await ResolveAsync(db, kind, principalId, ct);
        if (principal is null) return Fail(Problems.Validation((field, "unknown_principal")));

        var warnings = new List<string>();
        if (effect == AccessEffect.Exclude)
        {
            if (principal.HoldsViewAllNoExclusions) return Fail(Problems.Conflict("md_cannot_be_excluded", "A principal with unrestricted view cannot be excluded."));
            if (principal.GroupHasViewAllMember) warnings.Add("md_members_unaffected");
            // Stage 2: the paper may already be with them; the admin should fix the signer list.
            if (kind == PrincipalKind.User && await db.ExpectedSignatories.AnyAsync(s => s.DocumentId == documentId && s.UserId == principalId && s.RemovedAt == null, ct))
                warnings.Add("expected_signatory");
        }
        if (await ActiveEntryExistsAsync(db, documentId, kind, principalId, effect, ct)) return Fail(Problems.Conflict("duplicate", "An identical active entry already exists."));
        if (effect == AccessEffect.Exclude && await SignatoryConflictAsync(db, actor, documentId, kind, principalId, trimmed!, removeFromRoute, correlationId, ct) is { } conflict)
            return Fail(conflict);
        if (effect == AccessEffect.Grant && await ActiveEntryExistsAsync(db, documentId, kind, principalId, AccessEffect.Exclude, ct))
            return Fail(Problems.Conflict("principal_excluded", "This principal is excluded; remove the exclusion first."));

        var entry = new AccessEntry
        {
            Id = Guid.NewGuid(), DocumentId = documentId, PrincipalKind = kind, PrincipalId = principalId, Effect = effect,
            Reason = string.IsNullOrEmpty(trimmed) ? null : trimmed, CreatedBy = actor.UserId,
        };
        db.AccessEntries.Add(entry);
        var summary = new Dictionary<string, object?>
        {
            ["entryId"] = entry.Id, ["principalKind"] = kind.ToString(), ["principalId"] = principalId,
            ["effect"] = effect.ToString(), ["reason"] = entry.Reason,
        };
        if (effect == AccessEffect.Grant && TargetsActor(actor, kind, principalId)) summary["selfGrant"] = true;   // D-007
        AuditWriter.Record(db, actor.UserId, effect == AccessEffect.Grant ? "access.granted" : "access.excluded", documentId, correlationId, summary, "AccessChanged");
        return new AddResult(null, entry, warnings);

        static AddResult Fail(IResult e) => new(e, null, []);
    }

    /// Stage 3 (handoff §2 "excluded signatory conflict"): a person holding a place on the open signing route cannot simply
    /// be excluded. Without `removeFromRoute` the answer is 409 `active_signatory`; with it, their unsigned places are
    /// removed in the same transaction (route admins only). A person who has already signed cannot be excluded this way.
    /// Takes the document row lock, so a signature and an exclusion of the same person cannot interleave.
    private static async Task<IResult?> SignatoryConflictAsync(BplDocsDbContext db, Actor actor, Guid documentId, PrincipalKind kind, Guid principalId,
        string reason, bool removeFromRoute, string correlationId, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM documents WHERE id = {documentId} FOR UPDATE", ct);
        var state = await RouteEndpoints.LoadOpenAsync(db, documentId, ct);
        if (state is null) return null;
        var only = new DocumentAccessFacts(Guid.Empty, Guid.Empty, [new AccessEntryFact(kind, principalId, AccessEffect.Exclude)], new HashSet<Guid>());
        var hit = new List<BplDocs.Domain.Documents.SignatoryAssignment>();
        foreach (var a in state.Assignments.Where(a => BplDocs.Domain.Documents.RouteRules.IsActive(a.Status)))
            if (await ActorLoader.LoadAsync(db, a.UserId, ct) is { } target && !target.Has(BplDocs.Domain.Organization.Capability.ViewAllNoExclusions) && DocumentAccessPolicy.IsExcluded(target, only))
                hit.Add(a);
        if (hit.Count == 0) return null;
        if (hit.Any(a => a.Status == BplDocs.Domain.Documents.AssignmentStatus.Signed))
            return Problems.Conflict("active_signatory", "This person has already signed on the current route and cannot be excluded now.");
        if (!removeFromRoute)
            return Problems.Conflict("active_signatory", "This person is on the signing route. Replace or remove them from the route first.");
        var facts = (await db.LoadFactsAsync(documentId, ct))!;
        if (!DocumentAccessPolicy.CanEditRoute(actor, facts)) return Problems.Forbidden("forbidden");
        var doc = await db.Documents.SingleAsync(d => d.Id == documentId, ct);
        foreach (var a in hit)
            if (await RouteEndpoints.RemoveCoreAsync(db, doc, state, a.Id, actor.UserId, "Excluded: " + reason, correlationId, DateTimeOffset.UtcNow, ct) is { } error) return error;
        return null;
    }

    private static bool TargetsActor(Actor actor, PrincipalKind kind, Guid id) => kind switch
    {
        PrincipalKind.User => id == actor.UserId,
        PrincipalKind.Group => actor.GroupIds.Contains(id),
        PrincipalKind.Role => actor.ExclusionRoleIds.Contains(id),
        _ => false,
    };
}
