using System.Text.Json;
using BplDocs.Api.Auth;
using BplDocs.Api.Errors;
using BplDocs.Domain.Access;
using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Audit;
using BplDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Api.Endpoints;

/// Stage 3 signing transaction (handoff §3 "Signing transaction", plan Task 7). One signature = one append-only evidence
/// record bound to the exact content version, written in the same transaction as the assignment change, the audit event
/// and the outbox message. Nothing is "signed" unless that transaction committed; a retry with the same Idempotency-Key
/// returns the same record.
public static class SigningEndpoints
{
    /// The statement the signer agrees to. Fixed by the server so the evidence says exactly what was shown.
    public static readonly IReadOnlyDictionary<string, string> IntentTexts = new Dictionary<string, string>
    {
        ["en"] = "I intend to sign this document.",
        ["th"] = "ข้าพเจ้ามีเจตนาลงนามในเอกสารนี้",
    };

    public sealed record SignRequest(Guid AssignmentId, Guid VersionId, Guid RevisionId, string? ManifestSha256, JsonElement? Strokes, bool UseStored,
        bool IntentConfirmed, string? IntentLanguage);
    public sealed record SignedDto(Guid EvidenceId, DateTimeOffset SignedAt, string EvidenceSha256, DocumentStatus Status, bool Replayed);
    public sealed record StoreSignatureRequest(JsonElement? Strokes);
    public sealed record StoredSignatureDto(bool HasSignature, JsonElement? Strokes, DateTimeOffset? CreatedAt);
    public sealed record EvidenceDto(Guid Id, Guid AssignmentId, Guid SignerId, string SignerDisplayName, DateTimeOffset SignedAt, Guid VersionId, int VersionNumber,
        int RevisionNumber, int Stage, SignatureSource Source, string IntentText, string AuthMethod, DateTimeOffset AuthTime, string EvidenceSha256,
        JsonElement Strokes, RouteEndpoints.FieldDto? Field, string? HandedOverFromDisplayName);
    public sealed record EvidenceList(List<EvidenceDto> Items, bool ChainIntact);

    public static void MapSigningEndpoints(this RouteGroupBuilder g)
    {
        g.MapPost("/documents/{id:guid}/signatures", SignAsync);
        g.MapGet("/documents/{id:guid}/signatures", ListAsync);
        g.MapGet("/me/signature", GetStoredAsync);
        g.MapPut("/me/signature", PutStoredAsync);
        g.MapDelete("/me/signature", DeleteStoredAsync);
        g.MapGet("/signing/intent", () => Results.Ok(IntentTexts));
    }

    private static DateTimeOffset Micros(DateTimeOffset t) => new(t.UtcTicks - t.UtcTicks % 10, TimeSpan.Zero);   // what PostgreSQL keeps

    private static async Task<IResult> SignAsync(Guid id, SignRequest? req, HttpContext c, BplDocsDbContext db, TimeProvider clock, IConfiguration config, CancellationToken ct)
    {
        var actor = c.Actor();
        var key = DocumentCommandEndpoints.IdempotencyKey(c); if (key.Error is not null) return key.Error;
        if (req is null) return Problems.Validation(("assignmentId", "required"));

        await using var tx = await RouteEndpoints.LockDocumentAsync(db, id, ct);
        var facts = await db.LoadFactsAsync(id, ct);
        if (facts is null || !DocumentAccessPolicy.CanView(actor, facts)) return Problems.DocumentNotFound();
        var doc = await db.Documents.SingleAsync(d => d.Id == id, ct);

        // Strokes are needed for both the replay comparison and a new record.
        SignatureStrokes? strokes = null; string? strokesError = null;
        if (req.UseStored)
        {
            var stored = await db.StoredSignatures.AsNoTracking().SingleOrDefaultAsync(s => s.UserId == actor.UserId && s.ReplacedAt == null, ct);
            if (stored is null) strokesError = "stored_signature_missing";
            else { var parsed = StrokeRules.Parse(stored.StrokesJson); strokes = parsed.Strokes; strokesError = parsed.Error; }
        }
        else
        {
            var parsed = StrokeRules.Parse(req.Strokes is { ValueKind: JsonValueKind.Object } el ? el.GetRawText() : null);
            strokes = parsed.Strokes; strokesError = parsed.Error;
        }

        // Retry of a request that already succeeded: same answer, nothing new (gate 6). A different request with the same key is refused.
        var earlier = await db.SignatureEvidence.AsNoTracking().SingleOrDefaultAsync(e => e.SignerId == actor.UserId && e.IdempotencyKey == key.Value, ct);
        if (earlier is not null)
        {
            var same = earlier.DocumentId == id && earlier.AssignmentId == req.AssignmentId && earlier.VersionId == req.VersionId && earlier.RevisionId == req.RevisionId
                       && earlier.Source == (req.UseStored ? SignatureSource.Stored : SignatureSource.Drawn)
                       && (req.UseStored || (strokes is not null && StrokeRules.Sha256(strokes) == earlier.StrokesSha256));
            return same
                ? Results.Ok(new SignedDto(earlier.Id, earlier.SignedAt, earlier.EvidenceSha256, doc.Status, true))
                : Problems.Conflict("idempotency_key_reused", "This Idempotency-Key was already used with different content.");
        }

        if (!DocumentAccessPolicy.CanSign(actor, facts)) return Problems.Forbidden("forbidden");
        var next = ElectronicWorkflow.Next(doc.Status, ElectronicAction.Sign);
        if (doc.SignatureMethod != SignatureMethod.Electronic || next.Error is not null)
            return Problems.Conflict("invalid_state", "This document is not open for signing.");
        var state = await RouteEndpoints.LoadOpenAsync(db, id, ct);
        if (state is null) return Problems.Conflict("invalid_state", "This document is not open for signing.");

        // Gate 4: the signer must have been looking at exactly the current route and content.
        var latest = await db.DocumentVersions.AsNoTracking().Where(v => v.DocumentId == id).OrderByDescending(v => v.Number).FirstAsync(ct);
        if (state.Revision.Id != req.RevisionId || state.Revision.VersionId != req.VersionId || latest.Id != req.VersionId
            || latest.ManifestSha256 is null || !string.Equals(latest.ManifestSha256, req.ManifestSha256, StringComparison.Ordinal))
            return Problems.Conflict("stale_version", "The document changed after you opened it. Nothing was signed. Open the current version.");

        var assignment = state.Assignments.FirstOrDefault(a => a.Id == req.AssignmentId);
        if (assignment is null) return Problems.Forbidden("not_assignee");
        var cannot = RouteRules.CanSign(state.Facts(), RouteEndpoints.RouteState.Fact(assignment), actor.UserId);
        if (cannot == "not_assignee") return Problems.Forbidden("not_assignee");
        if (cannot is not null) return Problems.Conflict(cannot, cannot switch
        {
            "not_released" => "It is not your turn to sign yet.",
            "already_signed" => "You have already signed this document.",
            "assignment_paused" => "Signing is paused while the document is being corrected.",
            "field_missing" => "Your signature spot has not been placed yet.",
            _ => "This place on the route can no longer be signed.",
        });

        var now = clock.GetUtcNow();
        if (SigningAuth.Fresh(c.User, now, SigningAuth.MaxAgeSeconds(config)) is not { } auth)
            return Results.Problem(statusCode: 401, type: "reauthentication_required", title: "Confirm your identity again before signing.");
        if (!req.IntentConfirmed) return Problems.Validation(("intentConfirmed", "required"));
        if (!IntentTexts.TryGetValue(req.IntentLanguage ?? "", out var intentText)) return Problems.Validation(("intentLanguage", "invalid"));
        if (strokesError is not null || strokes is null) return Problems.Invalid(strokesError ?? "signature_invalid", "The signature is missing or not valid.");

        var basePdf = await db.FileArtifacts.AsNoTracking().FirstOrDefaultAsync(f => f.VersionId == latest.Id && f.Role == FileRole.BasePdf && f.Status == FileStatus.Ready, ct);
        if (basePdf?.Sha256 is null) return Problems.Conflict("stale_version", "The document file is not available. Nothing was signed.");

        // The chain: this record carries the hash of the document's latest record (the one nothing points at yet).
        var links = await db.SignatureEvidence.AsNoTracking().Where(e => e.DocumentId == id).Select(e => new { e.EvidenceSha256, e.PreviousEvidenceSha256 }).ToListAsync(ct);
        var pointedAt = links.Select(l => l.PreviousEvidenceSha256).ToHashSet();
        var previous = links.Where(l => !pointedAt.Contains(l.EvidenceSha256)).Select(l => l.EvidenceSha256).SingleOrDefault();

        var canonical = StrokeRules.Canonical(strokes);
        var facts0 = new EvidenceFacts(Guid.NewGuid(), assignment.Id, id, latest.Id, state.Revision.Id, actor.UserId, Micros(now), basePdf.Sha256, latest.ManifestSha256,
            Micros(auth.AuthTime), auth.Method, intentText, req.IntentLanguage!, req.UseStored ? SignatureSource.Stored : SignatureSource.Drawn,
            StrokeRules.Sha256(strokes), key.Value!, previous);
        var evidence = new SignatureEvidence
        {
            Id = facts0.Id, AssignmentId = facts0.AssignmentId, DocumentId = id, VersionId = facts0.VersionId, RevisionId = facts0.RevisionId, SignerId = facts0.SignerId,
            SignedAt = facts0.SignedAt, BasePdfSha256 = facts0.BasePdfSha256, ManifestSha256 = facts0.ManifestSha256, AuthTime = facts0.AuthTime, AuthMethod = facts0.AuthMethod,
            IntentText = facts0.IntentText, IntentLanguage = facts0.IntentLanguage, Source = facts0.Source, StrokesJson = canonical, StrokesSha256 = facts0.StrokesSha256,
            IdempotencyKey = facts0.IdempotencyKey, PreviousEvidenceSha256 = previous, EvidenceSha256 = EvidenceHasher.Hash(facts0),
        };
        db.SignatureEvidence.Add(evidence);
        assignment.Status = AssignmentStatus.Signed;
        doc.Status = next.Status;
        RouteEndpoints.Touch(db, state.Revision);
        var stage = state.Stages.Single(s => s.Id == assignment.StageId);
        var signerName = await db.Users.Where(u => u.Id == actor.UserId).Select(u => u.DisplayName).SingleAsync(ct);
        AuditWriter.Record(db, actor.UserId, "signature.recorded", id, c.CorrelationId(),
            new { signer = signerName, stage = stage.Order, revision = state.Revision.Number, source = evidence.Source.ToString(), evidenceId = evidence.Id, evidenceSha256 = evidence.EvidenceSha256 },
            "SignatureRecorded", latest.Id);
        RouteEndpoints.Advance(db, doc, state, c.CorrelationId(), now);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.Created($"/api/v1/documents/{id}/signatures", new SignedDto(evidence.Id, evidence.SignedAt, evidence.EvidenceSha256, doc.Status, false));
    }

    private static async Task<IResult> ListAsync(Guid id, HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        var facts = await db.LoadFactsAsync(id, ct);
        if (facts is null || !DocumentAccessPolicy.CanView(c.Actor(), facts)) return Problems.DocumentNotFound();
        return Results.Ok(await EvidenceAsync(db, id, ct));
    }

    /// All signature records of a document in chain order, with what is needed to show or draw them.
    internal static async Task<EvidenceList> EvidenceAsync(BplDocsDbContext db, Guid id, CancellationToken ct)
    {
        var rows = await db.SignatureEvidence.AsNoTracking().Where(e => e.DocumentId == id).ToListAsync(ct);
        var ordered = new List<SignatureEvidence>();
        var byPrevious = rows.ToLookup(r => r.PreviousEvidenceSha256);
        for (var at = byPrevious[null].FirstOrDefault(); at is not null && ordered.Count < rows.Count; at = byPrevious[at.EvidenceSha256].FirstOrDefault()) ordered.Add(at);
        var intact = ordered.Count == rows.Count && EvidenceHasher.VerifyChain(ordered.Select(e => (e.ToFacts(), e.EvidenceSha256)).ToList()) is null
                     && ordered.All(e => StrokeRules.Parse(e.StrokesJson) is { Strokes: { } s } && StrokeRules.Sha256(s) == e.StrokesSha256);
        if (ordered.Count != rows.Count) ordered = rows.OrderBy(r => r.SignedAt).ThenBy(r => r.Id).ToList();   // broken chain: still show everything

        var assignments = await db.SignatoryAssignments.AsNoTracking().Where(a => a.DocumentId == id).ToDictionaryAsync(a => a.Id, ct);
        var stages = await db.RouteStages.AsNoTracking().Where(s => db.WorkflowRevisions.Any(r => r.DocumentId == id && r.Id == s.RevisionId)).ToDictionaryAsync(s => s.Id, s => s.Order, ct);
        var revisions = await db.WorkflowRevisions.AsNoTracking().Where(r => r.DocumentId == id).ToDictionaryAsync(r => r.Id, r => r.Number, ct);
        var versions = await db.DocumentVersions.AsNoTracking().Where(v => v.DocumentId == id).ToDictionaryAsync(v => v.Id, v => v.Number, ct);
        var userIds = assignments.Values.Select(a => a.UserId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        return new EvidenceList(ordered.Select(e =>
        {
            var a = assignments[e.AssignmentId];
            using var strokes = JsonDocument.Parse(e.StrokesJson);
            return new EvidenceDto(e.Id, e.AssignmentId, e.SignerId, names.GetValueOrDefault(e.SignerId, "?"), e.SignedAt, e.VersionId, versions[e.VersionId], revisions[e.RevisionId],
                stages.GetValueOrDefault(a.StageId), e.Source, e.IntentText, e.AuthMethod, e.AuthTime, e.EvidenceSha256, strokes.RootElement.Clone(),
                a.FieldPage is { } p ? new RouteEndpoints.FieldDto(p, a.FieldX!.Value, a.FieldY!.Value, a.FieldW!.Value, a.FieldH!.Value, a.FieldConfirmed) : null,
                a.HandedOverFromId is { } from && assignments.TryGetValue(from, out var fa) ? names.GetValueOrDefault(fa.UserId, "?") : null);
        }).ToList(), intact);
    }

    // ---- saved signature (D-002): reuse still needs the intent tick and identity confirmation every time --------

    private static async Task<IResult> GetStoredAsync(HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        var row = await db.StoredSignatures.AsNoTracking().SingleOrDefaultAsync(s => s.UserId == c.Actor().UserId && s.ReplacedAt == null, ct);
        if (row is null) return Results.Ok(new StoredSignatureDto(false, null, null));
        using var strokes = JsonDocument.Parse(row.StrokesJson);
        return Results.Ok(new StoredSignatureDto(true, strokes.RootElement.Clone(), row.CreatedAt));
    }

    private static async Task<IResult> PutStoredAsync(StoreSignatureRequest? req, HttpContext c, BplDocsDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var parsed = StrokeRules.Parse(req?.Strokes is { ValueKind: JsonValueKind.Object } el ? el.GetRawText() : null);
        if (parsed.Strokes is null) return Problems.Invalid(parsed.Error ?? "signature_invalid", "The signature is missing or not valid.");
        var userId = c.Actor().UserId; var now = clock.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.StoredSignatures.Where(s => s.UserId == userId && s.ReplacedAt == null).ExecuteUpdateAsync(u => u.SetProperty(s => s.ReplacedAt, now), ct);
        db.StoredSignatures.Add(new StoredSignature { Id = Guid.NewGuid(), UserId = userId, StrokesJson = StrokeRules.Canonical(parsed.Strokes), CreatedAt = now });
        AuditWriter.Record(db, userId, "signature.stored_saved", null, c.CorrelationId(), new { strokesSha256 = StrokeRules.Sha256(parsed.Strokes) });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException e) when (e.InnerException is Npgsql.PostgresException { SqlState: "23505" }) { return Problems.Conflict("concurrency", "Your saved signature was changed at the same time. Try again."); }
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteStoredAsync(HttpContext c, BplDocsDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var userId = c.Actor().UserId; var now = clock.GetUtcNow();
        var row = await db.StoredSignatures.SingleOrDefaultAsync(s => s.UserId == userId && s.ReplacedAt == null, ct);
        if (row is null) return Results.NoContent();
        row.ReplacedAt = now;   // kept as history: earlier signatures made with it stay explainable
        AuditWriter.Record(db, userId, "signature.stored_removed", null, c.CorrelationId());
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }
}
