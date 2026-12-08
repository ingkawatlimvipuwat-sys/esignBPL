using BplDocs.Api.Auth;
using BplDocs.Api.Errors;
using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Audit;
using BplDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Api.Endpoints;

public static class AdminDocumentTypeEndpoints
{
    public sealed record AdminDocumentTypeDto(Guid Id, string Key, string NameEn, string NameTh, bool ElectronicSigningEligible,
        bool StoredSignatureAllowed, Classification DefaultClassification, bool IsActive);
    public sealed record DocumentTypeRequest(string? Key, string? NameEn, string? NameTh, bool? ElectronicSigningEligible,
        bool? StoredSignatureAllowed, Classification? DefaultClassification, bool? IsActive);

    public static void MapAdminDocumentTypeEndpoints(this RouteGroupBuilder g)
    {
        g.MapGet("/admin/document-types", ListAsync);
        g.MapPost("/admin/document-types", CreateAsync);
        g.MapPut("/admin/document-types/{id:guid}", UpdateAsync);
    }

    private static AdminDocumentTypeDto Dto(DocumentType t) => new(t.Id, t.Key, t.NameEn, t.NameTh, t.ElectronicSigningEligible, t.StoredSignatureAllowed, t.DefaultClassification, t.IsActive);
    private static object Snap(DocumentType t) => new { t.Id, t.Key, t.NameEn, t.NameTh, t.ElectronicSigningEligible, t.StoredSignatureAllowed, defaultClassification = t.DefaultClassification.ToString(), t.IsActive };

    private static async Task<IResult> ListAsync(HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        if (AdminSupport.RequireRecords(c.Actor()) is { } deny) return deny;
        return Results.Ok((await db.DocumentTypes.AsNoTracking().OrderBy(t => t.Key).ToListAsync(ct)).Select(Dto).ToList());
    }

    private static void ValidateCommon(DocumentTypeRequest? req, List<(string, string)> errors, out string? en, out string? th)
    {
        en = AdminSupport.Name(req?.NameEn, "nameEn", errors);
        th = AdminSupport.Name(req?.NameTh, "nameTh", errors);
        if (req?.ElectronicSigningEligible is null) errors.Add(("electronicSigningEligible", "required"));
        if (req?.StoredSignatureAllowed is null) errors.Add(("storedSignatureAllowed", "required"));
        if (req?.DefaultClassification is not { } cl) errors.Add(("defaultClassification", "required"));
        else if (!Enum.IsDefined(cl)) errors.Add(("defaultClassification", "invalid"));
    }

    private static async Task<IResult> CreateAsync(DocumentTypeRequest? req, HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        var actor = c.Actor();
        if (AdminSupport.RequireRecords(actor) is { } deny) return deny;
        var errors = new List<(string, string)>();
        var key = AdminSupport.Code(req?.Key, "key", upper: false, errors);
        ValidateCommon(req, errors, out var en, out var th);
        if (errors.Count > 0) return Problems.Validation(errors.ToArray());
        if (await db.DocumentTypes.AnyAsync(t => t.Key == key, ct)) return Problems.Conflict("duplicate", "A document type with this key already exists.");

        var t = new DocumentType
        {
            Id = Guid.NewGuid(), Key = key!, NameEn = en!, NameTh = th!, ElectronicSigningEligible = req!.ElectronicSigningEligible!.Value,
            StoredSignatureAllowed = req.StoredSignatureAllowed!.Value, DefaultClassification = req.DefaultClassification!.Value, IsActive = true,
        };
        db.DocumentTypes.Add(t);
        AuditWriter.Record(db, actor.UserId, "admin.document_type_created", null, c.CorrelationId(), new { after = Snap(t) });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (AccessRules.IsUniqueViolation(ex)) { return Problems.Conflict("duplicate", "A document type with this key already exists."); }
        return Results.Created($"/api/v1/admin/document-types/{t.Id}", Dto(t));
    }

    private static async Task<IResult> UpdateAsync(Guid id, DocumentTypeRequest? req, HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        var actor = c.Actor();
        if (AdminSupport.RequireRecords(actor) is { } deny) return deny;
        var errors = new List<(string, string)>();
        ValidateCommon(req, errors, out var en, out var th);
        if (errors.Count > 0) return Problems.Validation(errors.ToArray());
        var t = await db.DocumentTypes.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return AdminSupport.NotFound();
        var before = Snap(t);
        t.NameEn = en!; t.NameTh = th!; t.ElectronicSigningEligible = req!.ElectronicSigningEligible!.Value;
        t.StoredSignatureAllowed = req.StoredSignatureAllowed!.Value; t.DefaultClassification = req.DefaultClassification!.Value;
        if (req.IsActive is { } active) t.IsActive = active;   // the key is a stable identifier and is not editable
        AuditWriter.Record(db, actor.UserId, "admin.document_type_updated", null, c.CorrelationId(), new { before, after = Snap(t) });
        await db.SaveChangesAsync(ct);
        return Results.Ok(Dto(t));
    }
}
