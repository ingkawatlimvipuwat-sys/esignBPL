using BplDocs.Domain.Access;
using BplDocs.Api.Errors;
using BplDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Api.Endpoints;

/// Picker lookup: display names only, no document data. Any active actor may call it (the group is `secured`).
public static class PrincipalEndpoints
{
    public const int MinQuery = 2, MaxQuery = 100, MaxResults = 20;
    public sealed record PrincipalDto(Guid Id, PrincipalKind Kind, string DisplayName, string? Key);

    public static void MapPrincipalEndpoints(this RouteGroupBuilder g)
    {
        g.MapGet("/principals", async (string? q, BplDocsDbContext db, CancellationToken ct) =>
        {
            var term = q?.Trim() ?? "";
            if (term.Length < MinQuery) return Problems.BadRequest("query_too_short", $"Type at least {MinQuery} characters.");
            if (term.Length > MaxQuery) return Problems.BadRequest("query_too_long", "Search text is too long.");
            var p = "%" + DocumentQueryEndpoints.EscapeLike(term) + "%";
            var users = await db.Users.AsNoTracking().Where(u => u.IsActive && EF.Functions.ILike(u.DisplayName, p, "\\"))
                .OrderBy(u => u.DisplayName).Take(MaxResults).Select(u => new PrincipalDto(u.Id, PrincipalKind.User, u.DisplayName, null)).ToListAsync(ct);
            var roles = await db.Roles.AsNoTracking().Where(r => r.IsEnabled && (EF.Functions.ILike(r.NameEn, p, "\\") || EF.Functions.ILike(r.NameTh, p, "\\") || EF.Functions.ILike(r.Key, p, "\\")))
                .OrderBy(r => r.NameEn).Take(MaxResults).Select(r => new PrincipalDto(r.Id, PrincipalKind.Role, r.NameEn, r.Key)).ToListAsync(ct);
            var groups = await db.Groups.AsNoTracking().Where(x => EF.Functions.ILike(x.Name, p, "\\"))
                .OrderBy(x => x.Name).Take(MaxResults).Select(x => new PrincipalDto(x.Id, PrincipalKind.Group, x.Name, null)).ToListAsync(ct);
            return Results.Ok(users.Concat(roles).Concat(groups).OrderBy(x => x.DisplayName, StringComparer.Ordinal).Take(MaxResults).ToList());
        });
    }
}
