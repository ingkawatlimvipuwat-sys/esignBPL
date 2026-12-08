using BplDocs.Api.Auth;
using BplDocs.Api.Errors;
using BplDocs.Domain.Access;
using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Audit;
using BplDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Api.Endpoints;

public static class ExclusionRequestEndpoints
{
    public sealed record CreateRequest(Guid TargetUserId, string? Reason);
    public sealed record DeclineRequest(string? Note);
    public sealed record ExclusionRequestDto(Guid Id, Guid DocumentId, Guid TargetUserId, string TargetDisplayName, string Reason,
        Guid RequestedBy, string RequestedByDisplayName, DateTimeOffset RequestedAt, ExclusionRequestStatus Status,
        Guid? DecidedBy, DateTimeOffset? DecidedAt, string? DecisionNote);
    public sealed record Decided(Guid Id, ExclusionRequestStatus Status, Guid? EntryId);

    public static void MapExclusionRequestEndpoints(this RouteGroupBuilder g)
    {
        g.MapPost("/documents/{id:guid}/exclusion-requests", CreateAsync);
        g.MapGet("/documents/{id:guid}/exclusion-requests", ListAsync);
        g.MapPost("/exclusion-requests/{rid:guid}/apply", ApplyAsync);
        g.MapPost("/exclusion-requests/{rid:guid}/decline", DeclineAsync);
    }

    private static async Task<IResult> CreateAsync(Guid id, CreateRequest? req, HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        var actor = c.Actor();
        var facts = await db.LoadFactsAsync(id, ct);
        if (facts is null || !DocumentAccessPolicy.CanView(actor, facts)) return Problems.DocumentNotFound();
        if (!DocumentAccessPolicy.CanRequestExclusion(actor, facts)) return Problems.Forbidden("forbidden");

        var reason = req?.Reason?.Trim();
        var errors = new List<(string, string)>();
        if (req is null || req.TargetUserId == Guid.Empty) errors.Add(("targetUserId", "required"));
        if (string.IsNullOrEmpty(reason)) errors.Add(("reason", "required")); else if (reason.Length > AccessRules.MaxReason) errors.Add(("reason", "too_long"));
        if (errors.Count > 0) return Problems.Validation(errors.ToArray());

        var target = await AccessRules.ResolveAsync(db, PrincipalKind.User, req!.TargetUserId, ct);
        if (target is null) return Problems.Validation(("targetUserId", "unknown_principal"));
        if (target.HoldsViewAllNoExclusions) return Problems.Conflict("md_cannot_be_excluded", "A principal with unrestricted view cannot be excluded.");
        if (await db.ExclusionRequests.AnyAsync(r => r.DocumentId == id && r.TargetUserId == req.TargetUserId && r.Status == ExclusionRequestStatus.Pending, ct))
            return Problems.Conflict("duplicate", "A pending request for this person already exists.");

        var er = new ExclusionRequest { Id = Guid.NewGuid(), DocumentId = id, TargetUserId = req.TargetUserId, Reason = reason!, RequestedBy = actor.UserId };
        db.ExclusionRequests.Add(er);
        AuditWriter.Record(db, actor.UserId, "exclusion.requested", id, c.CorrelationId(),
            new { requestId = er.Id, targetUserId = er.TargetUserId, reason = er.Reason }, "AccessChanged");
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (AccessRules.IsUniqueViolation(ex)) { return Problems.Conflict("duplicate", "A pending request for this person already exists."); }
        return Results.Created($"/api/v1/documents/{id}/exclusion-requests", new { id = er.Id });
    }

    private static async Task<IResult> ListAsync(Guid id, HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        var actor = c.Actor();
        var facts = await db.LoadFactsAsync(id, ct);
        if (facts is null) return Problems.DocumentNotFound();
        var manage = DocumentAccessPolicy.CanManageAccess(actor, facts);
        if (!manage && !DocumentAccessPolicy.CanView(actor, facts)) return Problems.DocumentNotFound();

        // Managers see all requests; anyone else who can view sees only their own.
        var q = db.ExclusionRequests.AsNoTracking().Where(r => r.DocumentId == id && r.TargetUserId != actor.UserId);   // never visible to the target
        if (!manage) q = q.Where(r => r.RequestedBy == actor.UserId);
        var rows = await q.OrderByDescending(r => r.RequestedAt).Take(200).ToListAsync(ct);
        var ids = rows.SelectMany(r => new[] { r.TargetUserId, r.RequestedBy }).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        return Results.Ok(rows.Select(r => new ExclusionRequestDto(r.Id, r.DocumentId, r.TargetUserId, names.GetValueOrDefault(r.TargetUserId) ?? "?", r.Reason,
            r.RequestedBy, names.GetValueOrDefault(r.RequestedBy) ?? "?", r.RequestedAt, r.Status, r.DecidedBy, r.DecidedAt, r.DecisionNote)).ToList());
    }

    private static async Task<IResult> ApplyAsync(Guid rid, HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        var actor = c.Actor();
        var req = await db.ExclusionRequests.AsNoTracking().SingleOrDefaultAsync(r => r.Id == rid, ct);
        if (req is null) return Problems.DocumentNotFound();
        var gate = await AccessRules.RequireManageAsync(db, actor, req.DocumentId, ct); if (gate.Error is not null) return gate.Error;
        if (req.TargetUserId == actor.UserId) return Problems.Forbidden("conflict_of_interest");
        if (req.Status != ExclusionRequestStatus.Pending) return Problems.Conflict("not_pending", "The request was already decided.");

        // A target who became MD (or inactive) since the request cannot be excluded: close the request as declined by the system.
        var target = await AccessRules.ResolveAsync(db, PrincipalKind.User, req.TargetUserId, ct);
        if (target is null || target.HoldsViewAllNoExclusions)
        {
            await using var dtx = await db.Database.BeginTransactionAsync(ct);
            if (await Claim(db, rid, ExclusionRequestStatus.Declined, actor.UserId, "target_no_longer_eligible", ct) == 0) return Problems.Conflict("not_pending", "The request was already decided.");
            AuditWriter.Record(db, null, "exclusion.declined", req.DocumentId, c.CorrelationId(),
                new { requestId = rid, targetUserId = req.TargetUserId, note = "target_no_longer_eligible", decidedBy = actor.UserId }, "AccessChanged");
            await db.SaveChangesAsync(ct);
            await dtx.CommitAsync(ct);
            return Problems.Conflict("target_no_longer_eligible", "The target can no longer be excluded; the request was closed.");
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var claimed = await Claim(db, rid, ExclusionRequestStatus.Applied, actor.UserId, null, ct);
        if (claimed == 0) return Problems.Conflict("not_pending", "The request was already decided.");

        Guid? entryId = null;
        // An identical active exclusion already in place is not duplicated; the request is simply marked applied.
        if (!await AccessRules.ActiveEntryExistsAsync(db, req.DocumentId, PrincipalKind.User, req.TargetUserId, AccessEffect.Exclude, ct))
        {
            var add = await AccessRules.AddEntryAsync(db, actor, req.DocumentId, PrincipalKind.User, req.TargetUserId, AccessEffect.Exclude, req.Reason, c.CorrelationId(), "targetUserId", ct);
            if (add.Error is not null) return add.Error;   // transaction rolls back: the request stays pending
            entryId = add.Entry!.Id;
        }
        AuditWriter.Record(db, actor.UserId, "exclusion.applied", req.DocumentId, c.CorrelationId(),
            new { requestId = rid, targetUserId = req.TargetUserId, entryId }, "AccessChanged");
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (AccessRules.IsUniqueViolation(ex)) { return Problems.Conflict("duplicate", "An identical active entry already exists."); }
        await tx.CommitAsync(ct);
        return Results.Ok(new Decided(rid, ExclusionRequestStatus.Applied, entryId));
    }

    private static async Task<IResult> DeclineAsync(Guid rid, DeclineRequest? body, HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        var actor = c.Actor();
        var req = await db.ExclusionRequests.AsNoTracking().SingleOrDefaultAsync(r => r.Id == rid, ct);
        if (req is null) return Problems.DocumentNotFound();
        var gate = await AccessRules.RequireManageAsync(db, actor, req.DocumentId, ct); if (gate.Error is not null) return gate.Error;
        if (req.TargetUserId == actor.UserId) return Problems.Forbidden("conflict_of_interest");
        var note = body?.Note?.Trim();
        if (string.IsNullOrEmpty(note)) return Problems.Validation(("note", "required"));
        if (note.Length > AccessRules.MaxReason) return Problems.Validation(("note", "too_long"));
        if (req.Status != ExclusionRequestStatus.Pending) return Problems.Conflict("not_pending", "The request was already decided.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await Claim(db, rid, ExclusionRequestStatus.Declined, actor.UserId, note, ct) == 0) return Problems.Conflict("not_pending", "The request was already decided.");
        AuditWriter.Record(db, actor.UserId, "exclusion.declined", req.DocumentId, c.CorrelationId(),
            new { requestId = rid, targetUserId = req.TargetUserId, note }, "AccessChanged");
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new Decided(rid, ExclusionRequestStatus.Declined, null));
    }

    /// Pending -> decided, guarded so two concurrent decisions cannot both succeed.
    private static Task<int> Claim(BplDocsDbContext db, Guid rid, ExclusionRequestStatus to, Guid by, string? note, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        return db.ExclusionRequests.Where(r => r.Id == rid && r.Status == ExclusionRequestStatus.Pending)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Status, to).SetProperty(r => r.DecidedBy, by).SetProperty(r => r.DecidedAt, now).SetProperty(r => r.DecisionNote, note), ct);
    }
}
