using System.Text.Json;
using System.Text.Json.Serialization;
using BplDocs.Api.Auth;
using BplDocs.Api.Contracts;
using BplDocs.Api.Errors;
using BplDocs.Domain.Access;
using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Audit;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Infrastructure.Uploads;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Api.Endpoints;

/// Write side of the document API: registration, new versions, confirmation. Authorization is decided here, before the
/// upload service runs; the service itself performs no authorization.
public static class DocumentCommandEndpoints
{
    private static readonly JsonSerializerOptions MetadataJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) },
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static void MapDocumentCommandEndpoints(this RouteGroupBuilder g)
    {
        g.MapPost("/documents", RegisterAsync);
        g.MapPost("/documents/{id:guid}/versions", AddVersionAsync);
        g.MapPost("/documents/{id:guid}/confirm", ConfirmAsync);
    }

    // ---- register ----------------------------------------------------------------------------------------------

    private static async Task<IResult> RegisterAsync(HttpContext c, UploadService uploads, BplDocsDbContext db, IConfiguration cfg, CancellationToken ct)
    {
        var key = IdempotencyKey(c); if (key.Error is not null) return key.Error;
        var form = await ReadFormAsync(c, cfg, ct); if (form.Error is not null) return form.Error;
        var upload = form.Form!.Files.GetFile("file");
        if (upload is null || upload.Length == 0) return Problems.BadRequest("file_required", "A PDF file is required in the 'file' part.");
        if (form.Form.Files.Count != 1) return Problems.BadRequest("single_file_required", "Exactly one file is accepted.");
        if (upload.Length > MaxBytes(cfg)) return TooLarge();
        if (!form.Form.TryGetValue("metadata", out var raw) || raw.Count != 1) return Problems.BadRequest("metadata_required", "The 'metadata' part is required.");
        RegisterDocumentRequest? req;
        try { req = JsonSerializer.Deserialize<RegisterDocumentRequest>(raw[0]!, MetadataJson); }
        catch (JsonException) { return Problems.BadRequest("invalid_metadata_json", "The metadata part is not valid JSON for this request."); }
        if (req is null) return Problems.BadRequest("invalid_metadata_json", "The metadata part is empty.");

        var errors = new List<(string, string)>();
        if (req.DepartmentId == Guid.Empty) errors.Add(("departmentId", "required"));
        if (req.TypeId == Guid.Empty) errors.Add(("typeId", "required"));
        if (errors.Count > 0) return Problems.Validation(errors.ToArray());

        var actor = c.Actor();
        if (!DocumentAccessPolicy.CanRegisterIn(actor, req.DepartmentId)) return Problems.Forbidden("forbidden_department");

        if (req.Classification is not { } cls) errors.Add(("classification", "required"));
        else if (!Enum.IsDefined(cls)) errors.Add(("classification", "invalid"));
        if (req.SignatureMethod is not { } sig) errors.Add(("signatureMethod", "required"));
        else if (!Enum.IsDefined(sig)) errors.Add(("signatureMethod", "invalid"));
        if (req.Provenance is { } prov && !Enum.IsDefined(prov)) errors.Add(("provenance", "invalid"));
        if (req.SignatureMethod == SignatureMethod.Electronic && await db.DocumentTypes.AnyAsync(t => t.Id == req.TypeId && !t.ElectronicSigningEligible, ct))
            errors.Add(("signatureMethod", "not_eligible"));   // D-034
        // Never silently unknown: a missing date must be declared unknown explicitly, and a given date cannot also be unknown.
        if (req.DocumentDate is null && !req.DocumentDateUnknown) errors.Add(("documentDate", "required_or_unknown"));
        if (req.DocumentDate is not null && req.DocumentDateUnknown) errors.Add(("documentDateUnknown", "conflicts_with_date"));
        var import = ValidateImport(req, TimeProvider.System, errors);
        if (errors.Count > 0) return Problems.Validation(errors.ToArray());

        var cmd = new RegisterCommand(key.Value!, req.Title ?? "", req.Description, req.DepartmentId, req.TypeId, req.DocumentDate, req.DueDate,
            req.Classification!.Value, req.SignatureMethod!.Value, req.Provenance ?? Provenance.Registered, req.Tags ?? [],
            upload.FileName, await ReadAllAsync(upload, ct), import);
        var result = await uploads.RegisterAsync(actor.UserId, cmd, c.CorrelationId(), ct);
        if (result.Outcome is UploadOutcome.Created or UploadOutcome.Replayed)
        {
            // A replay is answered only if the caller can still see the document (exclusions may have been added since).
            if (result.Outcome == UploadOutcome.Replayed &&
                (await db.LoadFactsAsync(result.DocumentId, ct) is not { } f || !DocumentAccessPolicy.CanView(actor, f)))
                return Problems.DocumentNotFound();
            var reference = await db.Documents.AsNoTracking().Where(d => d.Id == result.DocumentId).Select(d => d.Reference).SingleAsync(ct);
            var body = new CreatedDocument(result.DocumentId, reference);
            return result.Outcome == UploadOutcome.Created ? Results.Created($"/api/v1/documents/{body.Id}", body) : Results.Ok(body);
        }
        return await MapFailureAsync(result, actor, db, ct);
    }

    // ---- add version -------------------------------------------------------------------------------------------

    private static async Task<IResult> AddVersionAsync(Guid id, HttpContext c, UploadService uploads, BplDocsDbContext db, IConfiguration cfg, CancellationToken ct)
    {
        var actor = c.Actor();
        var facts = await db.LoadFactsAsync(id, ct);
        if (facts is null || !DocumentAccessPolicy.CanView(actor, facts)) return Problems.DocumentNotFound();
        if (!DocumentAccessPolicy.CanAddVersion(actor, facts)) return Problems.Forbidden("forbidden");

        var key = IdempotencyKey(c); if (key.Error is not null) return key.Error;
        var form = await ReadFormAsync(c, cfg, ct); if (form.Error is not null) return form.Error;
        var upload = form.Form!.Files.GetFile("file");
        if (upload is null || upload.Length == 0) return Problems.BadRequest("file_required", "A PDF file is required in the 'file' part.");
        if (form.Form.Files.Count != 1) return Problems.BadRequest("single_file_required", "Exactly one file is accepted.");
        if (upload.Length > MaxBytes(cfg)) return TooLarge();

        var result = await uploads.AddVersionAsync(actor.UserId, id, key.Value!, upload.FileName, await ReadAllAsync(upload, ct), c.CorrelationId(), ct);
        if (result.Outcome is UploadOutcome.Created or UploadOutcome.Replayed)
        {
            var number = await db.DocumentVersions.AsNoTracking().Where(v => v.Id == result.VersionId).Select(v => v.Number).SingleAsync(ct);
            var body = new CreatedVersion(result.VersionId!.Value, number);
            return result.Outcome == UploadOutcome.Created ? Results.Created($"/api/v1/documents/{id}", body) : Results.Ok(body);
        }
        return await MapFailureAsync(result, actor, db, ct);
    }

    // ---- confirm -----------------------------------------------------------------------------------------------

    private static async Task<IResult> ConfirmAsync(Guid id, ConfirmRequest? req, HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        var actor = c.Actor();
        var facts = await db.LoadFactsAsync(id, ct);
        if (facts is null || !DocumentAccessPolicy.CanView(actor, facts)) return Problems.DocumentNotFound();
        if (!DocumentAccessPolicy.CanConfirmRegistration(actor, facts)) return Problems.Forbidden("forbidden");
        if (req?.Classification is not { } classification) return Problems.Validation(("classification", "required"));
        if (!Enum.IsDefined(classification)) return Problems.Validation(("classification", "invalid"));

        // Same lock as route changes, so the route cannot change between this check and the release (Stage 3).
        await using var tx = await RouteEndpoints.LockDocumentAsync(db, id, ct);
        var doc = await db.Documents.SingleOrDefaultAsync(d => d.Id == id, ct);
        if (doc is null) return Problems.DocumentNotFound();
        if (doc.Status != DocumentStatus.Draft) return Problems.Conflict("not_draft", "Only a draft registration can be confirmed.");
        var type = await db.DocumentTypes.AsNoTracking().SingleAsync(t => t.Id == doc.TypeId, ct);
        var (method, methodError) = ChooseSignatureMethod(doc.SignatureMethod, type.ElectronicSigningEligible, req.SignatureMethod);
        if (methodError is not null) return Problems.Validation(("signatureMethod", methodError));
        // Stage 2: a paper document needs at least one expected signer before it is released for signing.
        if (method == SignatureMethod.Physical && !await db.ExpectedSignatories.AnyAsync(s => s.DocumentId == id && s.RemovedAt == null, ct))
            return Problems.Validation(("expectedSignatories", "required"));
        var next = method switch
        {
            SignatureMethod.Physical => PhysicalWorkflow.Next(doc.Status, doc.VerificationState, PhysicalAction.ConfirmPhysical),
            SignatureMethod.AlreadySigned => PhysicalWorkflow.Next(doc.Status, doc.VerificationState, PhysicalAction.ConfirmImported),
            SignatureMethod.Electronic => new PhysicalState(ElectronicWorkflow.Next(doc.Status, ElectronicAction.ConfirmElectronic).Status, doc.VerificationState, null),
            _ => new PhysicalState(DocumentStatus.Registered, doc.VerificationState, null),
        };
        if (next.Error is not null) return Problems.Conflict(next.Error, "This document cannot be confirmed in its current state.");
        Guid? newOwner = null;
        if (req.OwnerId is { } ownerId)
        {
            if (!await db.Users.AnyAsync(u => u.Id == ownerId && u.IsActive, ct)) return Problems.Validation(("ownerId", "unknown_or_inactive"));
            newOwner = ownerId;
        }

        // Stage 3: an electronic document starts its signing route in the same transaction, or is not confirmed at all.
        // Runs before the document itself is touched: on error nothing of the confirmation is pending.
        if (method == SignatureMethod.Electronic &&
            await RouteEndpoints.StartOnConfirmAsync(db, doc, facts, actor.UserId, c.CorrelationId(), DateTimeOffset.UtcNow, ct) is { } routeError)
        {
            await tx.CommitAsync(ct);   // keeps only what StartOnConfirmAsync saved on purpose (spots un-confirmed after a content change)
            return routeError;
        }

        // Optimistic concurrency: the caller's token is compared against the row's xmin when the UPDATE runs.
        db.Entry(doc).Property(d => d.Version).OriginalValue = req.ExpectedVersion;
        var before = new { classification = doc.Classification.ToString(), ownerId = doc.OwnerId };
        var ownerChanged = newOwner is { } no && no != doc.OwnerId;
        doc.Status = next.Status;
        doc.VerificationState = next.Verification;
        doc.Classification = classification;
        doc.SignatureMethod = method;
        if (newOwner is { } o) doc.OwnerId = o;
        AuditWriter.Record(db, actor.UserId, "document.confirmed", id, c.CorrelationId(),
            ownerChanged
                ? new { reference = doc.Reference, status = next.Status.ToString(), from = before.classification, to = classification.ToString(), signatureMethod = method.ToString(), verificationState = next.Verification.ToString(), ownerFrom = (Guid?)before.ownerId, ownerTo = newOwner }
                : new { reference = doc.Reference, status = next.Status.ToString(), from = before.classification, to = classification.ToString(), signatureMethod = method.ToString(), verificationState = next.Verification.ToString(), ownerFrom = (Guid?)null, ownerTo = (Guid?)null },
            "DocumentRegistrationConfirmed");
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Problems.Conflict("concurrency", "The document was changed by someone else. Reload and try again."); }
        await tx.CommitAsync(ct);
        return Results.Ok(new ConfirmedDocument(doc.Id, doc.Status, doc.Version));
    }

    /// Stage 2: an already-signed record states what is known; unknown signing date or signers must be declared, never inferred (I5).
    private static ImportInput? ValidateImport(RegisterDocumentRequest req, TimeProvider clock, List<(string, string)> errors)
    {
        const string P = "importFacts.";
        if (req.SignatureMethod != SignatureMethod.AlreadySigned)
        {
            if (req.ImportFacts is not null) errors.Add(("importFacts", "not_allowed"));
            return null;
        }
        if (req.ImportFacts is not { } f) { errors.Add(("importFacts", "required")); return null; }
        var start = errors.Count;
        var today = DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).DateTime);
        if ((f.SigningDate is null) != f.SigningDateUnknown) errors.Add((P + "signingDate", "date_or_unknown"));
        else if (f.SigningDate > today) errors.Add((P + "signingDate", "in_future"));
        var names = (f.StatedSignatories ?? []).Select(n => n?.Trim() ?? "").ToList();
        if (f.SignatoriesUnknown == (names.Count > 0)) errors.Add((P + "statedSignatories", "names_or_unknown"));
        else if (names.Count > PhysicalEndpoints.MaxSigners || names.Any(n => n.Length is 0 or > PhysicalEndpoints.MaxName || n.Any(char.IsControl)))
            errors.Add((P + "statedSignatories", "invalid"));
        string? Text(string? v, string field)
        {
            var t = v?.Trim();
            if (string.IsNullOrEmpty(t)) { errors.Add((P + field, "required")); return null; }
            if (t.Length > VerificationRules.MaxCustody) { errors.Add((P + field, "too_long")); return null; }
            if (t.Any(char.IsControl)) { errors.Add((P + field, "invalid_characters")); return null; }
            return t;
        }
        var custodian = Text(f.Custodian, "custodian");
        var location = Text(f.Location, "location");
        return errors.Count > start ? null : new ImportInput(f.SignatoriesUnknown, names, f.SigningDate, custodian!, location!);
    }

    /// D-034: the signing method fixed at confirmation. An imported already-signed record keeps AlreadySigned; a type that allows
    /// e-signing needs an explicit Electronic or Physical choice; a physical-only type is Physical (Electronic is refused).
    internal static (SignatureMethod Method, string? Error) ChooseSignatureMethod(SignatureMethod current, bool typeEligible, SignatureMethod? requested)
    {
        if (requested is { } r && !Enum.IsDefined(r)) return (current, "invalid");
        if (current == SignatureMethod.AlreadySigned)
            return requested is null or SignatureMethod.AlreadySigned ? (SignatureMethod.AlreadySigned, null) : (current, "invalid");
        if (typeEligible)
            return requested switch
            {
                null => (current, "required"),
                SignatureMethod.Electronic or SignatureMethod.Physical => (requested.Value, null),
                _ => (current, "invalid"),
            };
        return requested switch
        {
            null or SignatureMethod.Physical => (SignatureMethod.Physical, null),
            SignatureMethod.Electronic => (current, "not_eligible"),
            _ => (current, "invalid"),
        };
    }

    // ---- helpers -----------------------------------------------------------------------------------------------

    internal static (string? Value, IResult? Error) IdempotencyKey(HttpContext c)
    {
        var key = c.Request.Headers["Idempotency-Key"].ToString().Trim();
        if (key.Length == 0) return (null, Problems.BadRequest("idempotency_key_required", "The Idempotency-Key header is required."));
        if (key.Length > 100) return (null, Problems.BadRequest("idempotency_key_invalid", "The Idempotency-Key header is too long."));
        return (key, null);
    }

    internal static async Task<(IFormCollection? Form, IResult? Error)> ReadFormAsync(HttpContext c, IConfiguration cfg, CancellationToken ct)
    {
        if (!c.Request.HasFormContentType) return (null, Problems.BadRequest("multipart_required", "A multipart/form-data body is required."));
        var max = MaxBytes(cfg);
        var limit = c.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (limit is { IsReadOnly: false }) limit.MaxRequestBodySize = max + 1024 * 1024;   // file plus metadata and multipart framing
        try { return (await c.Request.ReadFormAsync(ct), null); }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge) { return (null, TooLarge()); }
        catch (InvalidDataException ex) when (ex.Message.Contains("limit", StringComparison.OrdinalIgnoreCase)) { return (null, TooLarge()); }
        catch (Exception ex) when (ex is InvalidDataException or BadHttpRequestException or IOException)
        {
            return (null, Problems.BadRequest("malformed_multipart", "The multipart body is malformed."));
        }
    }

    /// D-019: uploads are held in memory (limited by Uploads:MaxBytes, at most 25 MB).
    internal static async Task<byte[]> ReadAllAsync(IFormFile f, CancellationToken ct)
    {
        await using var s = f.OpenReadStream();
        using var ms = new MemoryStream((int)Math.Min(f.Length, int.MaxValue));
        await s.CopyToAsync(ms, ct);
        return ms.ToArray();
    }

    internal static long MaxBytes(IConfiguration cfg) => cfg.GetValue("Uploads:MaxBytes", 25L * 1024 * 1024);

    internal static IResult TooLarge() => Results.Problem(statusCode: 413, type: "payload_too_large", title: "The upload is too large.");

    /// A reused key with different content answers 409; when the caller can still see the document that key created, its id and
    /// reference are included so the client can open it instead of registering a duplicate.
    private static async Task<IResult> MapFailureAsync(UploadResult r, Actor actor, BplDocsDbContext db, CancellationToken ct)
    {
        if (r.Outcome != UploadOutcome.KeyConflict) return MapFailure(r);
        if (await db.LoadFactsAsync(r.DocumentId, ct) is not { } facts || !DocumentAccessPolicy.CanView(actor, facts))
            return MapFailure(r);
        var reference = await db.Documents.AsNoTracking().Where(d => d.Id == r.DocumentId).Select(d => d.Reference).SingleAsync(ct);
        return Results.Problem(statusCode: 409, type: "idempotency_key_reused", title: "This Idempotency-Key was already used with different content.",
            extensions: new Dictionary<string, object?> { ["id"] = r.DocumentId, ["reference"] = reference });
    }

    internal static IResult MapFailure(UploadResult r) => (r.Outcome, r.Reason) switch
    {
        (UploadOutcome.KeyConflict, _) => Problems.Conflict("idempotency_key_reused", "This Idempotency-Key was already used with different content."),
        (_, "invalid_metadata") => Problems.Validation((FieldName(r.Field), "invalid")),
        (_, "document_not_found") => Problems.DocumentNotFound(),
        (_, "version_conflict") => Problems.Conflict("version_conflict", "Another version was added at the same time. Retry."),
        (_, "invalid_state") => Problems.Conflict("invalid_state", "This is not possible at the document's current stage."),
        (_, "concurrency") => Problems.Conflict("concurrency", "The document was changed by someone else. Reload and try again."),
        (_, "scanner_unavailable") => Results.Problem(statusCode: 503, type: "scanner_unavailable", title: "File scanning is not available."),
        _ => Results.Problem(statusCode: 422, type: "upload_rejected", title: "The file was rejected.",
                 extensions: new Dictionary<string, object?> { ["reason"] = r.Reason }),
    };

    /// Service field names are snake_case; the API uses camelCase, and `filename` is the `file` part.
    private static string FieldName(string? field) => field switch
    {
        null or "" => "metadata",
        "filename" => "file",
        _ => string.Concat(field.Split('_').Select((p, i) => i == 0 ? p : char.ToUpperInvariant(p[0]) + p[1..])),
    };
}
