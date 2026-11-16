using BplDocs.Api.Auth;
using BplDocs.Api.Errors;
using BplDocs.Domain.Access;
using BplDocs.Domain.Organization;
using BplDocs.Infrastructure.Audit;
using BplDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Api.Endpoints;

public static class AccessEndpoints
{
    public const int EffectiveLimit = 500;

    public sealed record PolicyItem(string Kind, string Label, int Count);
    public sealed record AccessEntryDto(Guid Id, PrincipalKind PrincipalKind, Guid PrincipalId, string DisplayName, string? Reason,
        Guid CreatedBy, string CreatedByDisplayName, DateTimeOffset CreatedAt);
    /// Non-managers receive no exclusion entries, only their number (D-022).
    public sealed record AccessOverview(List<PolicyItem> Policy, List<AccessEntryDto> Grants, List<AccessEntryDto> Exclusions, int ExclusionCount, bool CanManage);
    public sealed record AddAccessRequest(PrincipalKind? PrincipalKind, Guid PrincipalId, AccessEffect? Effect, string? Reason, bool RemoveFromRoute = false);
    public sealed record AccessAdded(Guid Id, List<string> Warnings);
    public sealed record Viewer(Guid UserId, string DisplayName, string Via);
    public sealed record EffectiveViewers(int Count, bool Truncated, List<Viewer> People);

    public static void MapAccessEndpoints(this RouteGroupBuilder g)
    {
        g.MapGet("/documents/{id:guid}/access", OverviewAsync);
        g.MapPost("/documents/{id:guid}/access", AddAsync);
        g.MapDelete("/documents/{id:guid}/access/{entryId:guid}", RevokeAsync);
        g.MapGet("/documents/{id:guid}/access/effective", EffectiveAsync);
    }

    private static async Task<IResult> OverviewAsync(Guid id, HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        var actor = c.Actor();
        var facts = await db.LoadFactsAsync(id, ct);
        // Viewers read the overview; D-007 managers may do so without view access.
        if (facts is null) return Problems.DocumentNotFound();
        var canManage = DocumentAccessPolicy.CanManageAccess(actor, facts);
        if (!canManage && !DocumentAccessPolicy.CanView(actor, facts)) return Problems.DocumentNotFound();

        var entries = await db.AccessEntries.AsNoTracking().Where(a => a.DocumentId == id && a.RevokedAt == null)
            .OrderBy(a => a.CreatedAt).ToListAsync(ct);
        var userIds = entries.Select(e => e.CreatedBy).Concat(entries.Where(e => e.PrincipalKind == PrincipalKind.User).Select(e => e.PrincipalId)).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        var roleIds = entries.Where(e => e.PrincipalKind == PrincipalKind.Role).Select(e => e.PrincipalId).ToList();
        var roles = await db.Roles.AsNoTracking().Where(r => roleIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.NameEn, ct);
        var groupIds = entries.Where(e => e.PrincipalKind == PrincipalKind.Group).Select(e => e.PrincipalId).ToList();
        var groups = await db.Groups.AsNoTracking().Where(x => groupIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);

        AccessEntryDto Dto(AccessEntry e) => new(e.Id, e.PrincipalKind, e.PrincipalId,
            (e.PrincipalKind switch { PrincipalKind.User => users.GetValueOrDefault(e.PrincipalId), PrincipalKind.Role => roles.GetValueOrDefault(e.PrincipalId), _ => groups.GetValueOrDefault(e.PrincipalId) }) ?? "?",
            e.Reason, e.CreatedBy, users.GetValueOrDefault(e.CreatedBy) ?? "?", e.CreatedAt);

        var exclusions = entries.Where(e => e.Effect == AccessEffect.Exclude).ToList();
        var body = new AccessOverview(await PolicyAsync(db, facts, ct),
            entries.Where(e => e.Effect == AccessEffect.Grant).Select(Dto).ToList(),
            exclusions.Select(Dto).ToList(), exclusions.Count, canManage); // D-022: every viewer sees the exclusion list (cross-checking)
        return Results.Ok(body);
    }

    private static async Task<List<PolicyItem>> PolicyAsync(BplDocsDbContext db, DocumentAccessFacts facts, CancellationToken ct)
    {
        var roles = await db.Roles.AsNoTracking().Where(r => r.IsEnabled).ToListAsync(ct);
        List<Guid> With(Capability cap) => roles.Where(r => r.Capabilities.Contains(cap)).Select(r => r.Id).ToList();
        Task<int> Count(List<Guid> roleIds, Guid? dept) => db.Memberships.AsNoTracking()
            .Where(m => roleIds.Contains(m.RoleId) && m.DepartmentId == dept && db.Users.Any(u => u.Id == m.UserId && u.IsActive))
            .Select(m => m.UserId).Distinct().CountAsync(ct);
        return
        [
            new("md", "Managing Director", await Count(With(Capability.ViewAllNoExclusions), null)),
            new("vp", "Vice Presidents (unless excluded)", await Count(With(Capability.ViewAllUnlessExcluded), null)),
            new("deptAdmins", "Department administrators", await Count(With(Capability.AdministerDepartment), facts.DepartmentId)),
            new("creator", "Creator", 1),
            new("signatories", "Signatories", facts.SignatoryUserIds.Count),
        ];
    }

    private static async Task<IResult> AddAsync(Guid id, AddAccessRequest? req, HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        var actor = c.Actor();
        var gate = await AccessRules.RequireManageAsync(db, actor, id, ct); if (gate.Error is not null) return gate.Error;
        var errors = new List<(string, string)>();
        if (req?.PrincipalKind is not { } kind) errors.Add(("principalKind", "required")); else if (!Enum.IsDefined(kind)) errors.Add(("principalKind", "invalid"));
        if (req?.Effect is not { } effect) errors.Add(("effect", "required")); else if (!Enum.IsDefined(effect)) errors.Add(("effect", "invalid"));
        if (req is not null && req.PrincipalId == Guid.Empty) errors.Add(("principalId", "required"));
        if (errors.Count > 0 || req is null) return Problems.Validation(errors.ToArray());

        // One transaction: an exclusion and the route change it may need succeed or fail together (Stage 3).
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var r = await AccessRules.AddEntryAsync(db, actor, id, req.PrincipalKind!.Value, req.PrincipalId, req.Effect!.Value, req.Reason, c.CorrelationId(), "principalId", ct, req.RemoveFromRoute);
        if (r.Error is not null) return r.Error;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (AccessRules.IsUniqueViolation(ex)) { return Problems.Conflict("duplicate", "An identical active entry already exists."); }
        await tx.CommitAsync(ct);
        return Results.Created($"/api/v1/documents/{id}/access", new AccessAdded(r.Entry!.Id, r.Warnings));
    }

    private static async Task<IResult> RevokeAsync(Guid id, Guid entryId, HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        var actor = c.Actor();
        var gate = await AccessRules.RequireManageAsync(db, actor, id, ct); if (gate.Error is not null) return gate.Error;
        var entry = await db.AccessEntries.AsNoTracking().SingleOrDefaultAsync(a => a.Id == entryId && a.DocumentId == id && a.RevokedAt == null, ct);
        if (entry is null) return Problems.DocumentNotFound();

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var now = DateTimeOffset.UtcNow;
        // Guarded update: of two concurrent revokes only one wins and is audited.
        var rows = await db.AccessEntries.Where(a => a.Id == entryId && a.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.RevokedAt, now).SetProperty(a => a.RevokedBy, actor.UserId), ct);
        if (rows == 0) return Problems.DocumentNotFound();
        AuditWriter.Record(db, actor.UserId, "access.revoked", id, c.CorrelationId(), new Dictionary<string, object?>
        {
            ["entryId"] = entryId, ["principalKind"] = entry.PrincipalKind.ToString(), ["principalId"] = entry.PrincipalId, ["effect"] = entry.Effect.ToString(),
        }, "AccessChanged");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    // ---- effective viewers -------------------------------------------------------------------------------------

    private static async Task<IResult> EffectiveAsync(Guid id, HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        var gate = await AccessRules.RequireManageAsync(db, c.Actor(), id, ct); if (gate.Error is not null) return gate.Error;
        var facts = gate.Facts!;

        // Batch-load everything once (no per-user queries), then apply the same policy as every other surface.
        var users = await db.Users.AsNoTracking().Where(u => u.IsActive).ToListAsync(ct);
        var memberships = (await db.Memberships.AsNoTracking().ToListAsync(ct)).ToLookup(m => m.UserId);
        var roles = await db.Roles.AsNoTracking().ToListAsync(ct);
        var groups = (await db.GroupMembers.AsNoTracking().ToListAsync(ct)).ToLookup(g => g.UserId, g => g.GroupId);

        var viewers = new List<Viewer>();
        foreach (var u in users)
        {
            var a = Actor.From(u, memberships[u.Id], roles, groups[u.Id]);
            if (!DocumentAccessPolicy.CanView(a, facts)) continue;
            viewers.Add(new Viewer(u.Id, u.DisplayName, Via(a, facts)));
        }
        viewers = viewers.OrderBy(v => v.DisplayName, StringComparer.Ordinal).ThenBy(v => v.UserId).ToList();
        return Results.Ok(new EffectiveViewers(viewers.Count, viewers.Count > EffectiveLimit, viewers.Take(EffectiveLimit).ToList()));
    }

    /// First rule that lets the person in, in the order of the policy. Only called for people CanView accepted.
    private static string Via(Actor a, DocumentAccessFacts f)
    {
        if (a.Has(Capability.ViewAllNoExclusions)) return "md";
        if (a.Has(Capability.ViewAllUnlessExcluded)) return "vp";
        if (a.AdminDepartmentIds.Contains(f.DepartmentId)) return "department_admin";
        if (f.CreatorId == a.UserId) return "creator";
        if (f.SignatoryUserIds.Contains(a.UserId)) return "signatory";
        var grants = f.ActiveEntries.Where(e => e.Effect == AccessEffect.Grant).ToList();
        if (grants.Any(e => e.Kind == PrincipalKind.User && e.PrincipalId == a.UserId)) return "grant_user";
        if (grants.Any(e => e.Kind == PrincipalKind.Group && a.GroupIds.Contains(e.PrincipalId))) return "grant_group";
        return "grant_role";
    }
}
