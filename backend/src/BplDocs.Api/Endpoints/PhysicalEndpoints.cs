using BplDocs.Api.Auth;
using BplDocs.Api.Errors;
using BplDocs.Domain.Access;
using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Audit;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Infrastructure.Uploads;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Api.Endpoints;

/// Stage 2 paper signing (plan docs/superpowers/plans/2026-11-04-stage-2-physical.md): expected signers, signed scans,
/// verification, custody. Authorization is decided here with DocumentAccessPolicy; non-viewers always get the neutral 404.
public static class PhysicalEndpoints
{
    public const int MaxSigners = 50, MaxName = 200, MaxPosition = 100;

    public sealed record AddSignerRequest(Guid? UserId, string? ExternalName, string? ExternalOrganisation, string? Position);
    public sealed record SignerDto(Guid Id, string Kind, Guid? UserId, string DisplayName, string? ExternalOrganisation, string? Position);

    public static void MapPhysicalEndpoints(this RouteGroupBuilder g)
    {
        g.MapGet("/documents/{id:guid}/expected-signatories", ListSignersAsync);
        g.MapPost("/documents/{id:guid}/expected-signatories", AddSignerAsync);
        g.MapDelete("/documents/{id:guid}/expected-signatories/{sid:guid}", RemoveSignerAsync);
        g.MapPost("/documents/{id:guid}/signed-scans", SubmitScanAsync);
    }

    // ---- signed scan ------------------------------------------------------------------------------------------

    private static async Task<IResult> SubmitScanAsync(Guid id, HttpContext c, UploadService uploads, BplDocsDbContext db, IConfiguration cfg, CancellationToken ct)
    {
        var actor = c.Actor();
        var facts = await db.LoadFactsAsync(id, ct);
        if (facts is null || !DocumentAccessPolicy.CanView(actor, facts)) return Problems.DocumentNotFound();
        if (!DocumentAccessPolicy.CanSubmitSignedScan(actor, facts)) return Problems.Forbidden("forbidden");

        var key = DocumentCommandEndpoints.IdempotencyKey(c); if (key.Error is not null) return key.Error;
        var form = await DocumentCommandEndpoints.ReadFormAsync(c, cfg, ct); if (form.Error is not null) return form.Error;
        var upload = form.Form!.Files.GetFile("file");
        if (upload is null || upload.Length == 0) return Problems.BadRequest("file_required", "A PDF file is required in the 'file' part.");
        if (form.Form.Files.Count != 1) return Problems.BadRequest("single_file_required", "Exactly one file is accepted.");
        if (upload.Length > DocumentCommandEndpoints.MaxBytes(cfg)) return DocumentCommandEndpoints.TooLarge();
        if (!uint.TryParse(form.Form["expectedVersion"].ToString(), out var expectedVersion)) return Problems.Validation(("expectedVersion", "required"));

        var r = await uploads.SubmitSignedScanAsync(actor.UserId, id, expectedVersion, key.Value!, upload.FileName,
            await DocumentCommandEndpoints.ReadAllAsync(upload, ct), c.CorrelationId(), ct);
        var body = new { submissionId = r.SubmissionId, scanFileId = r.ScanFileId };
        return r.Outcome switch
        {
            UploadOutcome.Created => Results.Created($"/api/v1/documents/{id}/physical", body),
            UploadOutcome.Replayed => Results.Ok(body),
            _ when r.Reason == "filename" => Problems.Validation(("file", "invalid")),
            _ => DocumentCommandEndpoints.MapFailure(new UploadResult(r.Outcome, id, null, r.Reason)),
        };
    }

    internal static async Task<List<SignerDto>> SignersAsync(BplDocsDbContext db, Guid documentId, CancellationToken ct)
    {
        var rows = await db.ExpectedSignatories.AsNoTracking().Where(s => s.DocumentId == documentId && s.RemovedAt == null)
            .OrderBy(s => s.Order).ThenBy(s => s.CreatedAt).ToListAsync(ct);
        var ids = rows.Where(r => r.UserId != null).Select(r => r.UserId!.Value).ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        return rows.Select(r => r.UserId is { } u
            ? new SignerDto(r.Id, "User", u, names.GetValueOrDefault(u, "?"), null, r.Position)
            : new SignerDto(r.Id, "External", null, r.ExternalName!, r.ExternalOrganisation, r.Position)).ToList();
    }

    private static async Task<IResult> ListSignersAsync(Guid id, HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        var facts = await db.LoadFactsAsync(id, ct);
        if (facts is null || !DocumentAccessPolicy.CanView(c.Actor(), facts)) return Problems.DocumentNotFound();
        return Results.Ok(await SignersAsync(db, id, ct));
    }

    /// Viewers who may not edit get 403; a paper admin at the wrong moment gets 409 `invalid_state`.
    private static async Task<(DocumentAccessFacts? Facts, IResult? Error)> RequireEditAsync(BplDocsDbContext db, Actor actor, Guid id, CancellationToken ct)
    {
        var facts = await db.LoadFactsAsync(id, ct);
        if (facts is null || !DocumentAccessPolicy.CanView(actor, facts)) return (null, Problems.DocumentNotFound());
        var status = await db.Documents.AsNoTracking().Where(d => d.Id == id).Select(d => d.Status).SingleAsync(ct);
        if (DocumentAccessPolicy.CanEditExpectedSignatories(actor, facts, status)) return (facts, null);
        return (null, DocumentAccessPolicy.CanSubmitSignedScan(actor, facts)
            ? Problems.Conflict("invalid_state", "Expected signers can no longer be changed at this stage.")
            : Problems.Forbidden("forbidden"));
    }

    private static string? Text(string? value, int max, bool required, string field, List<(string, string)> errors)
    {
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v)) { if (required) errors.Add((field, "required")); return null; }
        if (v.Length > max) { errors.Add((field, "too_long")); return null; }
        if (v.Any(char.IsControl)) { errors.Add((field, "invalid_characters")); return null; }
        return v;
    }

    private static async Task<IResult> AddSignerAsync(Guid id, AddSignerRequest? req, HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        var actor = c.Actor();
        var (facts, deny) = await RequireEditAsync(db, actor, id, ct);
        if (deny is not null) return deny;

        var errors = new List<(string, string)>();
        var hasUser = req?.UserId is { } u0 && u0 != Guid.Empty;
        var hasName = !string.IsNullOrWhiteSpace(req?.ExternalName);
        if (hasUser == hasName) errors.Add(("signatory", hasUser ? "person_or_name_not_both" : "required"));
        var name = hasName ? Text(req!.ExternalName, MaxName, true, "externalName", errors) : null;
        var org = hasName ? Text(req!.ExternalOrganisation, MaxName, false, "externalOrganisation", errors) : null;
        var position = Text(req?.Position, MaxPosition, false, "position", errors);
        if (errors.Count > 0) return Problems.Validation(errors.ToArray());

        var active = await db.ExpectedSignatories.Where(s => s.DocumentId == id && s.RemovedAt == null).ToListAsync(ct);
        if (active.Count >= MaxSigners) return Problems.Invalid("too_many_signatories", $"At most {MaxSigners} expected signers.");
        string display;
        if (hasUser)
        {
            var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(x => x.Id == req!.UserId && x.IsActive, ct);
            if (user is null) return Problems.Validation(("userId", "unknown_or_inactive"));
            if (active.Any(s => s.UserId == user.Id)) return Problems.Conflict("duplicate", "This person is already listed.");
            // An excluded person cannot be expected to sign (handoff §2).
            if (await ActorLoader.LoadAsync(db, user.Id, ct) is { } target && DocumentAccessPolicy.IsExcluded(target, facts!))
                return Problems.Conflict("principal_excluded", "This person is excluded from the document.");
            display = user.DisplayName;
        }
        else
        {
            if (active.Any(s => s.ExternalName != null && string.Equals(s.ExternalName, name, StringComparison.OrdinalIgnoreCase)))
                return Problems.Conflict("duplicate", "This name is already listed.");
            display = name!;
        }

        var row = new ExpectedSignatory
        {
            Id = Guid.NewGuid(), DocumentId = id, Order = active.Count == 0 ? 1 : active.Max(s => s.Order) + 1,
            UserId = hasUser ? req!.UserId : null, ExternalName = name, ExternalOrganisation = org, Position = position, CreatedBy = actor.UserId,
        };
        db.ExpectedSignatories.Add(row);
        AuditWriter.Record(db, actor.UserId, "physical.signatory_added", id, c.CorrelationId(),
            new { expectedSignatoryId = row.Id, signatory = display, userId = row.UserId, organisation = org });
        await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/documents/{id}/expected-signatories/{row.Id}", new { id = row.Id });
    }

    private static async Task<IResult> RemoveSignerAsync(Guid id, Guid sid, HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        var actor = c.Actor();
        var (_, deny) = await RequireEditAsync(db, actor, id, ct);
        if (deny is not null) return deny;
        var row = await db.ExpectedSignatories.SingleOrDefaultAsync(s => s.Id == sid && s.DocumentId == id && s.RemovedAt == null, ct);
        if (row is null) return AdminSupport.NotFound();
        row.RemovedAt = DateTimeOffset.UtcNow; row.RemovedBy = actor.UserId;
        var display = row.UserId is { } u ? await db.Users.Where(x => x.Id == u).Select(x => x.DisplayName).SingleAsync(ct) : row.ExternalName;
        AuditWriter.Record(db, actor.UserId, "physical.signatory_removed", id, c.CorrelationId(), new { expectedSignatoryId = row.Id, signatory = display });
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }
}
