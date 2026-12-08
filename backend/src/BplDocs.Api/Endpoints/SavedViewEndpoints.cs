using System.Text;
using System.Text.Json;
using BplDocs.Api.Auth;
using BplDocs.Api.Errors;
using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Api.Endpoints;

/// Owner-only saved register filters. Every query is scoped to the caller; other people's ids answer 404.
public static class SavedViewEndpoints
{
    public const int MaxPerUser = 30, MaxNameLength = 60, MaxQueryBytes = 4096;

    public sealed record SavedViewRequest(string? Name, JsonElement? Query);
    public sealed record SavedViewDto(Guid Id, string Name, JsonElement Query);

    public static void MapSavedViewEndpoints(this RouteGroupBuilder g)
    {
        g.MapGet("/saved-views", async (HttpContext c, BplDocsDbContext db, CancellationToken ct) =>
        {
            var uid = c.Actor().UserId;
            var rows = await db.SavedViews.AsNoTracking().Where(v => v.UserId == uid).OrderBy(v => v.Name).ThenBy(v => v.Id).ToListAsync(ct);
            return Results.Ok(rows.Select(Dto).ToList());
        });

        g.MapPost("/saved-views", async (SavedViewRequest? req, HttpContext c, BplDocsDbContext db, CancellationToken ct) =>
        {
            var uid = c.Actor().UserId;
            var (name, json, error) = Validate(req); if (error is not null) return error;
            if (await db.SavedViews.CountAsync(v => v.UserId == uid, ct) >= MaxPerUser)
                return Problems.Conflict("limit_reached", $"At most {MaxPerUser} saved views are allowed.");
            var v = new SavedView { Id = Guid.NewGuid(), UserId = uid, Name = name!, QueryJson = json! };
            db.SavedViews.Add(v);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/saved-views/{v.Id}", Dto(v));
        });

        g.MapPut("/saved-views/{id:guid}", async (Guid id, SavedViewRequest? req, HttpContext c, BplDocsDbContext db, CancellationToken ct) =>
        {
            var uid = c.Actor().UserId;
            var v = await db.SavedViews.SingleOrDefaultAsync(x => x.Id == id && x.UserId == uid, ct);
            if (v is null) return Problems.DocumentNotFound();
            var (name, json, error) = Validate(req); if (error is not null) return error;
            v.Name = name!; v.QueryJson = json!;
            await db.SaveChangesAsync(ct);
            return Results.Ok(Dto(v));
        });

        g.MapDelete("/saved-views/{id:guid}", async (Guid id, HttpContext c, BplDocsDbContext db, CancellationToken ct) =>
        {
            var uid = c.Actor().UserId;
            var rows = await db.SavedViews.Where(v => v.Id == id && v.UserId == uid).ExecuteDeleteAsync(ct);
            return rows == 0 ? Problems.DocumentNotFound() : Results.NoContent();
        });
    }

    private static SavedViewDto Dto(SavedView v) => new(v.Id, v.Name, JsonDocument.Parse(v.QueryJson).RootElement.Clone());

    private static (string? Name, string? Json, IResult? Error) Validate(SavedViewRequest? req)
    {
        var errors = new List<(string, string)>();
        var name = req?.Name?.Trim();
        if (string.IsNullOrEmpty(name)) errors.Add(("name", "required"));
        else if (name.Length > MaxNameLength || name.Any(char.IsControl)) errors.Add(("name", "invalid"));
        string? json = null;
        if (req?.Query is not { } q) errors.Add(("query", "required"));
        else if (q.ValueKind != JsonValueKind.Object) errors.Add(("query", "must_be_object"));
        else
        {
            json = q.GetRawText();
            if (Encoding.UTF8.GetByteCount(json) > MaxQueryBytes) errors.Add(("query", "too_large"));
        }
        return errors.Count > 0 ? (null, null, Problems.Validation(errors.ToArray())) : (name, json, null);
    }
}
