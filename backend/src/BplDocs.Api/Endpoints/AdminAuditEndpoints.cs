using System.Text.Json;
using BplDocs.Api.Auth;
using BplDocs.Api.Errors;
using BplDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Api.Endpoints;

public static class AdminAuditEndpoints
{
    public const int PageSize = 50, MaxPageSize = 100;
    public sealed record AdminAuditItem(long Id, DateTimeOffset OccurredAt, Guid? ActorUserId, string? ActorDisplayName, string EventType, JsonElement Summary, string CorrelationId);
    public sealed record AdminAuditPage(List<AdminAuditItem> Items, int Total, int Page, int PageSize);

    public static void MapAdminAuditEndpoints(this RouteGroupBuilder g) => g.MapGet("/admin/audit", async (string? type, int? page, int? pageSize, HttpContext c, BplDocsDbContext db, CancellationToken ct) =>
    {
        if (AdminSupport.RequireRecords(c.Actor()) is { } deny) return deny;
        // Administration events only: document events never appear here.
        if (type is not null && !type.StartsWith("admin.", StringComparison.Ordinal)) return Problems.BadRequest("invalid_type", "Only admin.* event types can be listed.");
        var q = db.AuditEvents.AsNoTracking().Where(e => e.EventType.StartsWith("admin."));
        if (type is not null) q = q.Where(e => e.EventType == type);
        var size = Math.Clamp(pageSize ?? PageSize, 1, MaxPageSize);
        var p = Math.Clamp(page ?? 1, 1, 100000);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(e => e.Id).Skip((p - 1) * size).Take(size).ToListAsync(ct);
        var actors = rows.Where(r => r.ActorUserId != null).Select(r => r.ActorUserId!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => actors.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        return Results.Ok(new AdminAuditPage(rows.Select(r => new AdminAuditItem(r.Id, r.OccurredAt, r.ActorUserId,
            r.ActorUserId is { } a ? names.GetValueOrDefault(a) : null, r.EventType, JsonDocument.Parse(r.SummaryJson).RootElement.Clone(), r.CorrelationId)).ToList(), total, p, size));
    });
}
