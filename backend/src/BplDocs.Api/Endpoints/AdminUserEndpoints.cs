using BplDocs.Api.Auth;
using BplDocs.Api.Errors;
using BplDocs.Domain.Organization;
using BplDocs.Infrastructure.Audit;
using BplDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Api.Endpoints;

public static class AdminUserEndpoints
{
    public const int PageSize = 50;
    public sealed record UserMembership(Guid Id, Guid RoleId, string RoleKey, Guid? DepartmentId);
    public sealed record AdminUserDto(Guid Id, string DisplayName, bool IsActive, List<UserMembership> Memberships);
    public sealed record ActiveRequest(bool? IsActive);

    public static void MapAdminUserEndpoints(this RouteGroupBuilder g)
    {
        g.MapGet("/admin/users", ListAsync);
        g.MapPut("/admin/users/{id:guid}/active", SetActiveAsync);
    }

    private static bool CanAdministerUsers(BplDocs.Domain.Access.Actor a) => a.Has(Capability.SystemAdministration) || a.Has(Capability.RecordsAdministration);

    private static async Task<IResult> ListAsync(string? q, int? page, HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        if (!CanAdministerUsers(c.Actor())) return Problems.Forbidden("forbidden");
        var term = q?.Trim() ?? "";
        if (term.Length > 100) return Problems.BadRequest("query_too_long", "Search text is too long.");
        var users = db.Users.AsNoTracking().AsQueryable();
        if (term.Length > 0) users = users.Where(u => EF.Functions.ILike(u.DisplayName, "%" + DocumentQueryEndpoints.EscapeLike(term) + "%", "\\"));
        var skip = (Math.Clamp(page ?? 1, 1, 100000) - 1) * PageSize;
        var list = await users.OrderBy(u => u.DisplayName).ThenBy(u => u.Id).Skip(skip).Take(PageSize).ToListAsync(ct);
        var ids = list.Select(u => u.Id).ToList();
        var ms = await (from m in db.Memberships.AsNoTracking() join r in db.Roles.AsNoTracking() on m.RoleId equals r.Id
                        where ids.Contains(m.UserId) select new { m.UserId, M = new UserMembership(m.Id, m.RoleId, r.Key, m.DepartmentId) }).ToListAsync(ct);
        return Results.Ok(list.Select(u => new AdminUserDto(u.Id, u.DisplayName, u.IsActive, ms.Where(x => x.UserId == u.Id).Select(x => x.M).OrderBy(x => x.RoleKey).ToList())).ToList());
    }

    private static async Task<IResult> SetActiveAsync(Guid id, ActiveRequest? req, HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        var actor = c.Actor();
        if (!CanAdministerUsers(actor)) return Problems.Forbidden("forbidden");
        if (req?.IsActive is not { } active) return Problems.Validation(("isActive", "required"));

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await AdminSupport.LockAsync(db, ct);
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == id, ct);
        if (user is null) return AdminSupport.NotFound();
        if (user.IsActive == active) return Results.NoContent();
        if (!active)
        {
            if (user.Id == actor.UserId) return Problems.Conflict("self_lockout", "You cannot deactivate yourself.");
            var target = await ActorLoader.LoadAsync(db, id, ct);
            foreach (var cap in AdminSupport.ProtectedCapabilities.Where(cap => target!.Has(cap)))
                if (await AdminSupport.ActiveHoldersAsync(db, cap, exceptMembership: null, exceptUser: id, ct) == 0)
                    return Problems.Conflict("last_holder", "This is the last active holder of a required capability.");
        }
        user.IsActive = active;
        AuditWriter.Record(db, actor.UserId, active ? "admin.user_activated" : "admin.user_deactivated", null, c.CorrelationId(),
            new { userId = id, before = new { isActive = !active }, after = new { isActive = active } });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }
}
