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
        g.MapGet("/documents/{id:guid}/physical", PhysicalAsync);
        g.MapPost("/documents/{id:guid}/verifications", VerifyAsync);
        g.MapPost("/documents/{id:guid}/custody", CustodyAsync);
    }

    public sealed record SignatoryAnswerRequest(Guid ExpectedSignatoryId, bool Present, DateOnly? StatedDate);
    public sealed record VerifyRequest(Guid? SubmissionId, Dictionary<string, bool>? Checks, List<SignatoryAnswerRequest>? Signatories,
        string? Custodian, string? Location, VerificationOutcome? Outcome, string? Reason, uint ExpectedVersion);
    public sealed record CustodyRequest(string? Custodian, string? Location);

    public sealed record SubmissionDto(Guid Id, Guid VersionId, int VersionNumber, Guid ScanFileId, string OriginalFilename, string? Sha256,
        long SizeBytes, Guid SubmittedBy, string SubmittedByDisplayName, DateTimeOffset SubmittedAt);
    public sealed record SignatoryAnswerDto(Guid ExpectedSignatoryId, string DisplayName, bool Present, DateOnly? StatedDate);
    public sealed record VerificationDto(Guid Id, Guid? SubmissionId, Guid CheckerId, string CheckerDisplayName, DateTimeOffset CheckedAt,
        VerificationOutcome Outcome, Dictionary<string, bool> Checks, List<SignatoryAnswerDto> Signatories, string? Custodian, string? Location,
        string? Reason, bool VerifiedByUploader);
    public sealed record ImportFactsDto(bool SignatoriesUnknown, List<string> StatedSignatories, DateOnly? SigningDate, bool SigningDateUnknown,
        string Custodian, string Location);
    public sealed record CustodyDto(string Custodian, string Location, string RecordedByDisplayName, DateTimeOffset RecordedAt, CustodySource Source);
    public sealed record PhysicalView(List<SignerDto> ExpectedSignatories, List<SubmissionDto> Submissions, List<VerificationDto> Verifications,
        ImportFactsDto? ImportFacts, List<CustodyDto> Custody, bool CanEditSignatories, bool CanSubmit, bool CanVerify, string? VerifyBlockedReason, bool CanRecordCustody,
        IReadOnlyList<string> CheckKeys);

    private static readonly System.Text.Json.JsonSerializerOptions Json = new(System.Text.Json.JsonSerializerDefaults.Web);

    // ---- physical record (read) ---------------------------------------------------------------------------------

    private static async Task<IResult> PhysicalAsync(Guid id, HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        var actor = c.Actor();
        var facts = await db.LoadFactsAsync(id, ct);
        if (facts is null || !DocumentAccessPolicy.CanView(actor, facts)) return Problems.DocumentNotFound();
        var doc = await db.Documents.AsNoTracking().SingleAsync(d => d.Id == id, ct);

        var signers = await SignersAsync(db, id, ct);
        var allSigners = await db.ExpectedSignatories.AsNoTracking().Where(s => s.DocumentId == id).ToListAsync(ct);   // incl. removed, for old attempts
        var subs = await (from s in db.PhysicalSubmissions.AsNoTracking().Where(s => s.DocumentId == id)
                          join f in db.FileArtifacts.AsNoTracking() on s.ScanFileId equals f.Id
                          join v in db.DocumentVersions.AsNoTracking() on s.VersionId equals v.Id
                          orderby s.SubmittedAt, s.Id
                          select new { s, f.OriginalFilename, f.Sha256, f.SizeBytes, v.Number }).ToListAsync(ct);
        var checks = await db.PhysicalVerifications.AsNoTracking().Where(v => v.DocumentId == id).OrderBy(v => v.CheckedAt).ThenBy(v => v.Id).ToListAsync(ct);
        var custody = await db.CustodyEvents.AsNoTracking().Where(e => e.DocumentId == id).OrderBy(e => e.RecordedAt).ThenBy(e => e.Id).ToListAsync(ct);
        var import = await db.ImportFacts.AsNoTracking().SingleOrDefaultAsync(f => f.DocumentId == id, ct);

        var userIds = subs.Select(x => x.s.SubmittedBy).Concat(checks.Select(v => v.CheckerId)).Concat(custody.Select(e => e.RecordedBy))
            .Concat(allSigners.Where(s => s.UserId != null).Select(s => s.UserId!.Value)).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        string Name(Guid u) => names.GetValueOrDefault(u, "?");
        string SignerName(Guid sid) => allSigners.FirstOrDefault(s => s.Id == sid) is { } s ? (s.UserId is { } u ? Name(u) : s.ExternalName!) : "?";

        var (canVerify, blocked) = await VerifyStateAsync(db, actor, facts, doc, ct);
        return Results.Ok(new PhysicalView(
            signers,
            subs.Select(x => new SubmissionDto(x.s.Id, x.s.VersionId, x.Number, x.s.ScanFileId, x.OriginalFilename, x.Sha256, x.SizeBytes,
                x.s.SubmittedBy, Name(x.s.SubmittedBy), x.s.SubmittedAt)).ToList(),
            checks.Select(v => new VerificationDto(v.Id, v.SubmissionId, v.CheckerId, Name(v.CheckerId), v.CheckedAt, v.Outcome,
                System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, bool>>(v.ChecksJson, Json) ?? [],
                (System.Text.Json.JsonSerializer.Deserialize<List<SignatoryAnswerRequest>>(v.SignatoriesJson, Json) ?? [])
                    .Select(a => new SignatoryAnswerDto(a.ExpectedSignatoryId, SignerName(a.ExpectedSignatoryId), a.Present, a.StatedDate)).ToList(),
                v.Custodian, v.Location, v.Reason, v.VerifiedByUploader)).ToList(),
            import is null ? null : new ImportFactsDto(import.SignatoriesUnknown, import.StatedSignatories, import.SigningDate, import.SigningDateUnknown, import.Custodian, import.Location),
            custody.Select(e => new CustodyDto(e.Custodian, e.Location, Name(e.RecordedBy), e.RecordedAt, e.Source)).ToList(),
            DocumentAccessPolicy.CanEditExpectedSignatories(actor, facts, doc.Status),
            DocumentAccessPolicy.CanSubmitSignedScan(actor, facts) && PhysicalWorkflow.Next(doc.Status, doc.VerificationState, PhysicalAction.SubmitScan).Error is null,
            canVerify, blocked, DocumentAccessPolicy.CanSubmitSignedScan(actor, facts) && doc.Status != DocumentStatus.Draft, VerificationRules.CheckKeys));
    }

    /// Whether the actor may verify now. D-037 Q1: the uploader of the latest scan may verify it only when nobody else is eligible.
    private static async Task<(bool CanVerify, string? Blocked)> VerifyStateAsync(BplDocsDbContext db, Actor actor, DocumentAccessFacts facts, Document doc, CancellationToken ct)
    {
        if (!DocumentAccessPolicy.CanVerifyPhysical(actor, facts)) return (false, null);
        if (PhysicalWorkflow.Next(doc.Status, doc.VerificationState, PhysicalAction.VerifyPass).Error is not null) return (false, null);
        var latest = await db.PhysicalSubmissions.AsNoTracking().Where(s => s.DocumentId == doc.Id).OrderByDescending(s => s.SubmittedAt).ThenByDescending(s => s.Id).FirstOrDefaultAsync(ct);
        if (doc.Status == DocumentStatus.AwaitingVerification && latest?.SubmittedBy == actor.UserId && await OtherCheckerExistsAsync(db, actor.UserId, facts, ct))
            return (false, "second_checker_required");
        return (true, null);
    }

    internal static async Task<bool> OtherCheckerExistsAsync(BplDocsDbContext db, Guid except, DocumentAccessFacts facts, CancellationToken ct)
    {
        var roles = await db.Roles.AsNoTracking().Where(r => r.IsEnabled).ToListAsync(ct);
        var deptAdminRoles = roles.Where(r => r.Capabilities.Contains(BplDocs.Domain.Organization.Capability.AdministerDepartment)).Select(r => r.Id).ToList();
        var recordsRoles = roles.Where(r => r.Capabilities.Contains(BplDocs.Domain.Organization.Capability.RecordsAdministration)).Select(r => r.Id).ToList();
        var candidates = await db.Memberships.AsNoTracking()
            .Where(m => m.UserId != except && ((m.DepartmentId == facts.DepartmentId && deptAdminRoles.Contains(m.RoleId)) || (m.DepartmentId == null && recordsRoles.Contains(m.RoleId))))
            .Select(m => m.UserId).Distinct().ToListAsync(ct);
        foreach (var uid in candidates)
            if (await ActorLoader.LoadAsync(db, uid, ct) is { } other && DocumentAccessPolicy.CanVerifyPhysical(other, facts)) return true;
        return false;
    }

    // ---- verify -------------------------------------------------------------------------------------------------

    private static async Task<IResult> VerifyAsync(Guid id, VerifyRequest? req, HttpContext c, BplDocsDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var actor = c.Actor();
        var facts = await db.LoadFactsAsync(id, ct);
        if (facts is null || !DocumentAccessPolicy.CanView(actor, facts)) return Problems.DocumentNotFound();
        if (!DocumentAccessPolicy.CanVerifyPhysical(actor, facts)) return Problems.Forbidden("forbidden");
        if (req?.Outcome is not { } outcome || !Enum.IsDefined(outcome)) return Problems.Validation(("outcome", "required"));

        var doc = await db.Documents.SingleAsync(d => d.Id == id, ct);
        var next = PhysicalWorkflow.Next(doc.Status, doc.VerificationState, outcome == VerificationOutcome.Verified ? PhysicalAction.VerifyPass : PhysicalAction.VerifyReturn);
        if (next.Error is not null) return Problems.Conflict(next.Error, "This document cannot be verified at its current stage.");

        PhysicalSubmission? submission = null;
        if (doc.Status == DocumentStatus.AwaitingVerification)
        {
            submission = await db.PhysicalSubmissions.AsNoTracking().Where(s => s.DocumentId == id).OrderByDescending(s => s.SubmittedAt).ThenByDescending(s => s.Id).FirstOrDefaultAsync(ct);
            if (submission is null || submission.Id != req.SubmissionId) return Problems.Conflict("stale_submission", "A newer scan exists, or the scan is unknown. Reload.");
        }
        else if (req.SubmissionId is not null) return Problems.Conflict("stale_submission", "There is no scan waiting for verification.");

        var expected = await db.ExpectedSignatories.AsNoTracking().Where(s => s.DocumentId == id && s.RemovedAt == null).Select(s => s.Id).ToListAsync(ct);
        var answers = (req.Signatories ?? []).Select(a => new SignatoryCheck(a.ExpectedSignatoryId, a.Present, a.StatedDate)).ToList();
        var custodian = req.Custodian?.Trim(); var location = req.Location?.Trim(); var reason = req.Reason?.Trim();
        if (new[] { custodian, location, reason }.Any(t => t is not null && t.Any(ch => char.IsControl(ch) && ch is not '\n' and not '\r')))
            return Problems.Invalid("invalid_characters", "Text contains control characters.");
        var today = DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).DateTime);   // company time zone (ICT)
        var invalid = VerificationRules.Validate(outcome, req.Checks ?? [], answers, expected, custodian, location, reason, today);
        if (invalid is not null) return Problems.Invalid(invalid, "The verification is incomplete or invalid.");

        var byUploader = submission?.SubmittedBy == actor.UserId;
        if (outcome == VerificationOutcome.Verified && byUploader && await OtherCheckerExistsAsync(db, actor.UserId, facts, ct))
            return Problems.Conflict("second_checker_required", "Another administrator must verify a scan you uploaded.");

        db.Entry(doc).Property(d => d.Version).OriginalValue = req.ExpectedVersion;
        var row = new PhysicalVerification
        {
            Id = Guid.NewGuid(), DocumentId = id, VersionId = submission?.VersionId ?? await db.DocumentVersions.Where(v => v.DocumentId == id).OrderByDescending(v => v.Number).Select(v => v.Id).FirstAsync(ct),
            SubmissionId = submission?.Id, CheckerId = actor.UserId, CheckedAt = clock.GetUtcNow(), Outcome = outcome,
            ChecksJson = System.Text.Json.JsonSerializer.Serialize(VerificationRules.CheckKeys.ToDictionary(k => k, k => (req.Checks ?? []).GetValueOrDefault(k)), Json),
            SignatoriesJson = System.Text.Json.JsonSerializer.Serialize(answers.Select(a => new SignatoryAnswerRequest(a.ExpectedSignatoryId, a.Present, a.StatedDate)), Json),
            Custodian = string.IsNullOrEmpty(custodian) ? null : custodian, Location = string.IsNullOrEmpty(location) ? null : location,
            Reason = string.IsNullOrEmpty(reason) ? null : reason, VerifiedByUploader = outcome == VerificationOutcome.Verified && byUploader,
        };
        db.PhysicalVerifications.Add(row);
        doc.Status = next.Status; doc.VerificationState = next.Verification;
        if (outcome == VerificationOutcome.Verified)
        {
            db.CustodyEvents.Add(new CustodyEvent { Id = Guid.NewGuid(), DocumentId = id, Custodian = custodian!, Location = location!, RecordedBy = actor.UserId,
                RecordedAt = clock.GetUtcNow(), Source = CustodySource.Verification });
            doc.CurrentCustodian = custodian; doc.CurrentPaperLocation = location;
        }
        AuditWriter.Record(db, actor.UserId, outcome == VerificationOutcome.Verified ? "physical.verified" : "physical.returned", id, c.CorrelationId(),
            new { verificationId = row.Id, submissionId = row.SubmissionId, outcome = outcome.ToString(), reason = row.Reason, custodian = row.Custodian,
                  location = row.Location, verifiedByUploader = row.VerifiedByUploader, status = next.Status.ToString() },
            outcome == VerificationOutcome.Verified ? "PhysicalScanVerified" : "PhysicalReturned", row.VersionId);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Problems.Conflict("concurrency", "The document was changed by someone else. Reload and try again."); }
        return Results.Ok(new { verificationId = row.Id, status = doc.Status, verificationState = doc.VerificationState });
    }

    // ---- custody ------------------------------------------------------------------------------------------------

    private static async Task<IResult> CustodyAsync(Guid id, CustodyRequest? req, HttpContext c, BplDocsDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var actor = c.Actor();
        var facts = await db.LoadFactsAsync(id, ct);
        if (facts is null || !DocumentAccessPolicy.CanView(actor, facts)) return Problems.DocumentNotFound();
        if (!DocumentAccessPolicy.CanSubmitSignedScan(actor, facts)) return Problems.Forbidden("forbidden");
        var errors = new List<(string, string)>();
        var custodian = Text(req?.Custodian, VerificationRules.MaxCustody, true, "custodian", errors);
        var location = Text(req?.Location, VerificationRules.MaxCustody, true, "location", errors);
        if (errors.Count > 0) return Problems.Validation(errors.ToArray());
        var doc = await db.Documents.SingleAsync(d => d.Id == id, ct);
        if (doc.Status == DocumentStatus.Draft) return Problems.Conflict("invalid_state", "Record custody after the draft is confirmed.");
        db.CustodyEvents.Add(new CustodyEvent { Id = Guid.NewGuid(), DocumentId = id, Custodian = custodian!, Location = location!, RecordedBy = actor.UserId,
            RecordedAt = clock.GetUtcNow(), Source = CustodySource.Manual });
        doc.CurrentCustodian = custodian; doc.CurrentPaperLocation = location;
        AuditWriter.Record(db, actor.UserId, "physical.custody_recorded", id, c.CorrelationId(), new { custodian, location });
        await db.SaveChangesAsync(ct);
        return Results.Ok(new { custodian, location });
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
