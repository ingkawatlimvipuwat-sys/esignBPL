using BplDocs.Api.Auth;
using BplDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Api.Endpoints;

public static class MeEndpoints
{
    public sealed record MeDto(Guid Id, string DisplayName, List<string> Capabilities, List<Guid> AdminDepartmentIds, List<Guid> MemberDepartmentIds);
    public sealed record DepartmentDto(Guid Id, string Code, string NameEn, string NameTh, bool IsActive);
    public sealed record DocumentTypeDto(Guid Id, string Key, string NameEn, string NameTh, bool IsActive);

    public static void MapMeEndpoints(this RouteGroupBuilder g)
    {
        g.MapGet("/me", async (HttpContext c, BplDocsDbContext db, CancellationToken ct) =>
        {
            var actor = c.Actor();
            var name = await db.Users.AsNoTracking().Where(u => u.Id == actor.UserId).Select(u => u.DisplayName).SingleAsync(ct);
            return Results.Ok(new MeDto(actor.UserId, name,
                actor.Capabilities.Select(x => x.ToString()).Order().ToList(),
                actor.AdminDepartmentIds.Order().ToList(), actor.MemberDepartmentIds.Order().ToList()));
        });

        g.MapGet("/departments", async (bool? activeOnly, BplDocsDbContext db, CancellationToken ct) =>
            Results.Ok(await db.Departments.AsNoTracking().Where(d => activeOnly != true || d.IsActive).OrderBy(d => d.Code)
                .Select(d => new DepartmentDto(d.Id, d.Code, d.NameEn, d.NameTh, d.IsActive)).ToListAsync(ct)));

        g.MapGet("/document-types", async (bool? activeOnly, BplDocsDbContext db, CancellationToken ct) =>
            Results.Ok(await db.DocumentTypes.AsNoTracking().Where(t => activeOnly != true || t.IsActive).OrderBy(t => t.Key)
                .Select(t => new DocumentTypeDto(t.Id, t.Key, t.NameEn, t.NameTh, t.IsActive)).ToListAsync(ct)));
    }
}
