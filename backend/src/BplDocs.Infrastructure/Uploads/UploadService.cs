using System.Security.Cryptography;
using System.Text;
using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Audit;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Infrastructure.Storage;
using BplDocs.Infrastructure.Text;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace BplDocs.Infrastructure.Uploads;

public enum UploadOutcome { Created, Replayed, KeyConflict, Rejected }

/// Reason is a stable code. For metadata problems Reason is "invalid_metadata" and Field names the offending input.
public sealed record UploadResult(UploadOutcome Outcome, Guid DocumentId, Guid? VersionId, string? Reason, string? Field = null);
public sealed record SignedScanResult(UploadOutcome Outcome, Guid? SubmissionId, Guid? ScanFileId, string? Reason);

public sealed record RegisterCommand(
    string IdempotencyKey, string Title, string? Description, Guid DepartmentId, Guid TypeId,
    DateOnly? DocumentDate, DateOnly? DueDate, Classification Classification, SignatureMethod SignatureMethod,
    Provenance Provenance, IReadOnlyList<string> Tags, string OriginalFilename, byte[] Pdf, ImportInput? Import = null);

/// Validated import facts (Stage 2). SigningDate null means explicitly unknown; an empty name list means signers unknown.
public sealed record ImportInput(bool SignatoriesUnknown, IReadOnlyList<string> StatedSignatories, DateOnly? SigningDate, string Custodian, string Location);

/// Authorization is checked by the caller (API layer) BEFORE calling this service.
///
/// Protocol (handoff section 6): validate metadata -> quarantine write -> scan + inspect -> promote to final key
/// (never overwrite) -> extract text -> ONE database transaction (rows, text, idempotency record, audit/outbox) ->
/// delete quarantine. A database row is only written after its file is durable. If the transaction fails after
/// promotion, the final object is an orphan that UploadReconciler reports; final objects are never deleted here.
public sealed class UploadService(BplDocsDbContext ctx, IFileStore store, IMalwareScanner scanner, PdfInspector inspector, TimeProvider clock)
{
    public const int MaxTitleLength = 300, MaxDescriptionLength = 4000, MaxTags = 20, MaxTagLength = 40, MaxFilenameLength = 255;

    public async Task<UploadResult> RegisterAsync(Guid userId, RegisterCommand raw, string correlationId, CancellationToken ct)
    {
        RequireKey(raw.IdempotencyKey);
        var (cmd, invalidField) = await ValidateAsync(raw, ct);
        if (invalidField is not null) return Invalid(Guid.Empty, invalidField);

        var requestHash = RequestHash("register", cmd.Pdf, cmd.Title, cmd.Description, cmd.DepartmentId, cmd.TypeId, cmd.DocumentDate,
            cmd.DueDate, cmd.Classification, cmd.SignatureMethod, cmd.Provenance, string.Join('\u001f', cmd.Tags), cmd.OriginalFilename,
            cmd.Import is null ? "" : System.Text.Json.JsonSerializer.Serialize(cmd.Import));
        var replay = await CheckIdempotencyAsync(userId, cmd.IdempotencyKey, requestHash, ct);
        if (replay is not null) return replay;

        var docId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        var fileId = Guid.NewGuid();

        var (inspection, rejection) = await QuarantineAndValidateAsync(fileId, cmd.Pdf, ct);
        if (rejection is not null) return new UploadResult(UploadOutcome.Rejected, Guid.Empty, null, rejection);

        var finalKey = StorageKeys.Final(docId, versionId, fileId, ".pdf");
        var stored = await PromoteAsync(fileId, finalKey, cmd.Pdf, ct);
        var (text, hasText) = ExtractText(cmd.Pdf, inspection);
        inspection = inspection with { HasExtractableText = hasText };

        var before = SnapshotTracked();
        await using var tx = await ctx.Database.BeginTransactionAsync(ct);
        try
        {
            var year = clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).Year; // reference year in company time zone (ICT)
            var reference = await ReferenceGenerator.NextAsync(ctx, year, ct);
            var doc = new Document
            {
                Id = docId, Reference = reference, Title = cmd.Title, Description = cmd.Description,
                DepartmentId = cmd.DepartmentId, TypeId = cmd.TypeId, DocumentDate = cmd.DocumentDate, DueDate = cmd.DueDate,
                Classification = cmd.Classification, SignatureMethod = cmd.SignatureMethod, Provenance = cmd.Provenance,
                Status = DocumentStatus.Draft, Tags = cmd.Tags.ToList(), CreatorId = userId, OwnerId = userId,
                CreatedAt = clock.GetUtcNow(),
            };
            doc.Versions.Add(NewVersion(docId, versionId, 1, userId, fileId, finalKey, cmd.OriginalFilename, stored, inspection));
            ctx.Documents.Add(doc);
            if (cmd.Import is { } imp)
            {
                ctx.ImportFacts.Add(new ImportFacts
                {
                    DocumentId = docId, SignatoriesUnknown = imp.SignatoriesUnknown, StatedSignatories = imp.StatedSignatories.ToList(),
                    SigningDate = imp.SigningDate, SigningDateUnknown = imp.SigningDate is null, Custodian = imp.Custodian, Location = imp.Location,
                });
                ctx.CustodyEvents.Add(new CustodyEvent { Id = Guid.NewGuid(), DocumentId = docId, Custodian = imp.Custodian, Location = imp.Location,
                    RecordedBy = userId, RecordedAt = clock.GetUtcNow(), Source = CustodySource.Import });
                doc.CurrentCustodian = imp.Custodian; doc.CurrentPaperLocation = imp.Location;
            }
            AddText(fileId, text);
            ctx.IdempotencyRecords.Add(new IdempotencyRecord { UserId = userId, Key = cmd.IdempotencyKey, RequestHash = requestHash, ResultDocumentId = docId, ResultVersionId = versionId });
            AuditWriter.Record(ctx, userId, "document.registered", docId, correlationId,
                new { reference, version = 1, sha256 = stored.Sha256, bytes = stored.SizeBytes, provenance = cmd.Provenance.ToString() },
                "DocumentRegistered", versionId);
            await ctx.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (IsIdempotencyConflict(ex))
        {
            await AbortAsync(tx, before);
            await DeleteQuarantineQuietlyAsync(fileId);
            return await ReadBackAsync(userId, cmd.IdempotencyKey, requestHash, ex, ct);
        }
        catch
        {
            await AbortAsync(tx, before);
            throw;
        }
        await DeleteQuarantineQuietlyAsync(fileId);
        return new UploadResult(UploadOutcome.Created, docId, versionId, null);
    }

    public async Task<UploadResult> AddVersionAsync(Guid userId, Guid documentId, string idempotencyKey, string filename, byte[] pdf, string correlationId, CancellationToken ct)
    {
        RequireKey(idempotencyKey);
        var cleanName = CleanFilename(filename);
        if (cleanName is null) return Invalid(documentId, "filename");

        var requestHash = RequestHash("version", pdf, documentId, cleanName);
        var replay = await CheckIdempotencyAsync(userId, idempotencyKey, requestHash, ct);
        if (replay is not null) return replay;
        var head = await ctx.Documents.AsNoTracking().Where(d => d.Id == documentId).Select(d => new { d.Status, d.VerificationState, d.SignatureMethod }).SingleOrDefaultAsync(ct);
        if (head is null) return new UploadResult(UploadOutcome.Rejected, documentId, null, "document_not_found");
        // Stage 3: an electronic document takes new content only as a draft or after it was returned for correction.
        if (!Signing.RouteSupersede.AllowsNewVersion(head.SignatureMethod, head.Status)) return new UploadResult(UploadOutcome.Rejected, documentId, null, "invalid_state");
        // A completed paper record is final: new content needs a new document (Stage 2). Waiting states restart signing.
        if (head.Status == DocumentStatus.Completed) return new UploadResult(UploadOutcome.Rejected, documentId, null, "invalid_state");

        var fileId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        var (inspection, rejection) = await QuarantineAndValidateAsync(fileId, pdf, ct);
        if (rejection is not null) return new UploadResult(UploadOutcome.Rejected, documentId, null, rejection);
        var finalKey = StorageKeys.Final(documentId, versionId, fileId, ".pdf");
        var stored = await PromoteAsync(fileId, finalKey, pdf, ct);
        var (text, hasText) = ExtractText(pdf, inspection);
        inspection = inspection with { HasExtractableText = hasText };

        var before = SnapshotTracked();
        await using var tx = await ctx.Database.BeginTransactionAsync(ct);
        try
        {
            // Same row lock as route and signing changes: the status cannot move between this check and the commit.
            await ctx.Database.ExecuteSqlAsync($"SELECT 1 FROM documents WHERE id = {documentId} FOR UPDATE", ct);
            var doc = await ctx.Documents.SingleAsync(d => d.Id == documentId, ct);
            await ctx.Entry(doc).ReloadAsync(ct);
            if (doc.Status == DocumentStatus.Completed || !Signing.RouteSupersede.AllowsNewVersion(doc.SignatureMethod, doc.Status))
            {
                await AbortAsync(tx, before);
                return new UploadResult(UploadOutcome.Rejected, documentId, null, "invalid_state");
            }
            var next = (await ctx.DocumentVersions.Where(v => v.DocumentId == documentId).MaxAsync(v => (int?)v.Number, ct) ?? 0) + 1;
            ctx.DocumentVersions.Add(NewVersion(documentId, versionId, next, userId, fileId, finalKey, cleanName, stored, inspection));
            AddText(fileId, text);
            await ctx.SaveChangesAsync(ct);   // the new version exists before a new route points at it
            await Signing.RouteSupersede.ApplyAsync(ctx, doc, versionId, next, userId, correlationId, clock.GetUtcNow(), ct);
            var restart = PhysicalWorkflow.Next(doc.Status, doc.VerificationState, PhysicalAction.NewVersion);
            if (restart.Error is null && restart.Status != doc.Status)
            {
                AuditWriter.Record(ctx, userId, "physical.restarted", documentId, correlationId, new { version = next, from = doc.Status.ToString(), to = restart.Status.ToString() });
                doc.Status = restart.Status;
            }
            ctx.IdempotencyRecords.Add(new IdempotencyRecord { UserId = userId, Key = idempotencyKey, RequestHash = requestHash, ResultDocumentId = documentId, ResultVersionId = versionId });
            AuditWriter.Record(ctx, userId, "document.version_added", documentId, correlationId, new { version = next, sha256 = stored.Sha256 }, "DocumentVersionAdded", versionId);
            await ctx.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (IsIdempotencyConflict(ex))
        {
            await AbortAsync(tx, before);
            await DeleteQuarantineQuietlyAsync(fileId);
            return await ReadBackAsync(userId, idempotencyKey, requestHash, ex, ct);
        }
        catch (DbUpdateException ex) when (IsVersionNumberConflict(ex))
        {
            // Another version was added concurrently; the unique (document_id, number) index protected the sequence (D-015).
            await AbortAsync(tx, before);
            await DeleteQuarantineQuietlyAsync(fileId);
            return new UploadResult(UploadOutcome.Rejected, documentId, null, "version_conflict");
        }
        catch
        {
            await AbortAsync(tx, before);
            throw;
        }
        await DeleteQuarantineQuietlyAsync(fileId);
        return new UploadResult(UploadOutcome.Created, documentId, versionId, null);
    }

    // ---- signed scan (Stage 2) ---------------------------------------------------------------------------------

    /// Stores a signed scan of the current version through the same quarantine/scan/validation pipeline and moves the document
    /// to AwaitingVerification in one transaction, guarded by the document's concurrency token. Never verifies anything.
    public async Task<SignedScanResult> SubmitSignedScanAsync(Guid userId, Guid documentId, uint expectedVersion, string idempotencyKey, string filename, byte[] pdf,
        string correlationId, CancellationToken ct)
    {
        RequireKey(idempotencyKey);
        var cleanName = CleanFilename(filename);
        if (cleanName is null) return new SignedScanResult(UploadOutcome.Rejected, null, null, "filename");
        var requestHash = RequestHash("signed-scan", pdf, documentId, cleanName);
        var replay = await CheckIdempotencyAsync(userId, idempotencyKey, requestHash, ct);
        if (replay is not null) return await ScanReplayAsync(userId, idempotencyKey, replay);

        var head = await ctx.Documents.AsNoTracking().Where(d => d.Id == documentId).Select(d => new { d.Status, d.VerificationState }).SingleOrDefaultAsync(ct);
        if (head is null) return new SignedScanResult(UploadOutcome.Rejected, null, null, "document_not_found");
        if (PhysicalWorkflow.Next(head.Status, head.VerificationState, PhysicalAction.SubmitScan).Error is { } early)
            return new SignedScanResult(UploadOutcome.Rejected, null, null, early);   // checked again inside the transaction

        var fileId = Guid.NewGuid();
        var (inspection, rejection) = await QuarantineAndValidateAsync(fileId, pdf, ct);
        if (rejection is not null) return new SignedScanResult(UploadOutcome.Rejected, null, null, rejection);
        var versionId = await ctx.DocumentVersions.AsNoTracking().Where(v => v.DocumentId == documentId)
            .OrderByDescending(v => v.Number).Select(v => v.Id).FirstAsync(ct);
        var finalKey = StorageKeys.Final(documentId, versionId, fileId, ".pdf");
        var stored = await PromoteAsync(fileId, finalKey, pdf, ct);
        var (text, hasText) = ExtractText(pdf, inspection);

        var before = SnapshotTracked();
        await using var tx = await ctx.Database.BeginTransactionAsync(ct);
        var submissionId = Guid.NewGuid();
        try
        {
            var doc = await ctx.Documents.SingleAsync(d => d.Id == documentId, ct);
            ctx.Entry(doc).Property(d => d.Version).OriginalValue = expectedVersion;
            var next = PhysicalWorkflow.Next(doc.Status, doc.VerificationState, PhysicalAction.SubmitScan);
            if (next.Error is not null) { await AbortAsync(tx, before); await DeleteQuarantineQuietlyAsync(fileId); return new SignedScanResult(UploadOutcome.Rejected, null, null, next.Error); }
            doc.Status = next.Status;
            ctx.FileArtifacts.Add(new FileArtifact
            {
                Id = fileId, VersionId = versionId, Role = FileRole.SignedScan, StorageKey = finalKey, OriginalFilename = cleanName,
                SizeBytes = stored.SizeBytes, Sha256 = stored.Sha256, Status = FileStatus.Ready, PageCount = inspection.PageCount,
                HasExtractableText = hasText, UploadedBy = userId, ReceivedAt = clock.GetUtcNow(),
            });
            AddText(fileId, text);
            ctx.PhysicalSubmissions.Add(new PhysicalSubmission
            {
                Id = submissionId, DocumentId = documentId, VersionId = versionId, ScanFileId = fileId, SubmittedBy = userId,
                SubmittedAt = clock.GetUtcNow(), IdempotencyKey = idempotencyKey,
            });
            ctx.IdempotencyRecords.Add(new IdempotencyRecord { UserId = userId, Key = idempotencyKey, RequestHash = requestHash, ResultDocumentId = documentId, ResultVersionId = versionId });
            AuditWriter.Record(ctx, userId, "physical.scan_submitted", documentId, correlationId,
                new { submissionId, sha256 = stored.Sha256, bytes = stored.SizeBytes, status = next.Status.ToString() }, "PhysicalScanSubmitted", versionId);
            await ctx.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            await AbortAsync(tx, before);
            await DeleteQuarantineQuietlyAsync(fileId);
            return new SignedScanResult(UploadOutcome.Rejected, null, null, "concurrency");   // the promoted file is an orphan for the reconciler
        }
        catch (DbUpdateException ex) when (IsIdempotencyConflict(ex))
        {
            await AbortAsync(tx, before);
            await DeleteQuarantineQuietlyAsync(fileId);
            return await ScanReplayAsync(userId, idempotencyKey, await ReadBackAsync(userId, idempotencyKey, requestHash, ex, ct));
        }
        catch
        {
            await AbortAsync(tx, before);
            throw;
        }
        await DeleteQuarantineQuietlyAsync(fileId);
        return new SignedScanResult(UploadOutcome.Created, submissionId, fileId, null);
    }

    private async Task<SignedScanResult> ScanReplayAsync(Guid userId, string key, UploadResult replay)
    {
        if (replay.Outcome != UploadOutcome.Replayed) return new SignedScanResult(replay.Outcome, null, null, replay.Reason);
        var sub = await ctx.PhysicalSubmissions.AsNoTracking().SingleOrDefaultAsync(s => s.SubmittedBy == userId && s.IdempotencyKey == key);
        return sub is null
            ? new SignedScanResult(UploadOutcome.KeyConflict, null, null, "idempotency_key_reused")   // key was used for another kind of upload
            : new SignedScanResult(UploadOutcome.Replayed, sub.Id, sub.ScanFileId, null);
    }

    // ---- validation -------------------------------------------------------------------------------------------

    private static UploadResult Invalid(Guid documentId, string field) =>
        new(UploadOutcome.Rejected, documentId, null, "invalid_metadata", field);

    private static void RequireKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 100) throw new ArgumentException("Idempotency key required (max 100 chars).");
    }

    private static bool HasControl(string s, bool allowLineBreaks = false) =>
        s.Any(c => char.IsControl(c) && !(allowLineBreaks && c is '\n' or '\r' or '\t'));

    /// Returns the file-name part (no directories), or null if empty, too long or containing control characters.
    private static string? CleanFilename(string? filename)
    {
        if (filename is null || HasControl(filename)) return null;
        var name = Path.GetFileName(filename.Replace('\\', '/')).Trim();
        return name.Length is >= 1 and <= MaxFilenameLength ? name : null;
    }

    /// Returns the normalised command, or the name of the first invalid field.
    private async Task<(RegisterCommand Cmd, string? InvalidField)> ValidateAsync(RegisterCommand cmd, CancellationToken ct)
    {
        var title = (cmd.Title ?? "").Trim();
        if (title.Length is < 1 or > MaxTitleLength || HasControl(title)) return (cmd, "title");
        // line breaks and tabs are allowed in the description only
        if (cmd.Description is { } d && (d.Length > MaxDescriptionLength || HasControl(d, allowLineBreaks: true))) return (cmd, "description");
        var rawTags = cmd.Tags ?? [];
        if (rawTags.Count > MaxTags) return (cmd, "tags");
        var tags = new List<string>();
        foreach (var t in rawTags)
        {
            var tag = (t ?? "").Trim();
            if (tag.Length is < 1 or > MaxTagLength || HasControl(tag)) return (cmd, "tags");
            if (!tags.Contains(tag, StringComparer.OrdinalIgnoreCase)) tags.Add(tag);
        }
        // Defence in depth: the API rejects these earlier; any other caller must not persist undefined enum values.
        if (!Enum.IsDefined(cmd.Classification)) return (cmd, "classification");
        if (!Enum.IsDefined(cmd.SignatureMethod)) return (cmd, "signature_method");
        if (!Enum.IsDefined(cmd.Provenance)) return (cmd, "provenance");
        var filename = CleanFilename(cmd.OriginalFilename);
        if (filename is null) return (cmd, "filename");
        if (!await ctx.Departments.AnyAsync(x => x.Id == cmd.DepartmentId && x.IsActive, ct)) return (cmd, "department_id");
        if (!await ctx.DocumentTypes.AnyAsync(x => x.Id == cmd.TypeId && x.IsActive, ct)) return (cmd, "type_id");
        if (cmd.SignatureMethod == SignatureMethod.Electronic && !await ctx.DocumentTypes.AnyAsync(x => x.Id == cmd.TypeId && x.ElectronicSigningEligible, ct))
            return (cmd, "signature_method");   // D-034; the API reports this earlier as not_eligible
        return (cmd with { Title = title, Tags = tags, OriginalFilename = filename }, null);
    }

    // ---- idempotency --------------------------------------------------------------------------------------------

    private async Task<UploadResult?> CheckIdempotencyAsync(Guid userId, string key, string requestHash, CancellationToken ct)
    {
        var existing = await ctx.IdempotencyRecords.AsNoTracking().SingleOrDefaultAsync(r => r.UserId == userId && r.Key == key, ct);
        if (existing is null) return null;
        return existing.RequestHash == requestHash
            ? new UploadResult(UploadOutcome.Replayed, existing.ResultDocumentId!.Value, existing.ResultVersionId, null)
            : new UploadResult(UploadOutcome.KeyConflict, existing.ResultDocumentId!.Value, null, "idempotency_key_reused");
    }

    /// A concurrent identical request committed first: answer from the winner's record. The file we promoted
    /// is an orphan for the reconciler to report.
    private async Task<UploadResult> ReadBackAsync(Guid userId, string key, string requestHash, DbUpdateException cause, CancellationToken ct) =>
        await CheckIdempotencyAsync(userId, key, requestHash, ct)
            ?? throw new InvalidOperationException("Idempotency record conflicted but could not be read back.", cause);

    private static bool IsIdempotencyConflict(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, TableName: "idempotency_records" };

    private static bool IsVersionNumberConflict(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, TableName: "document_versions" };

    // ---- failure hygiene ----------------------------------------------------------------------------------------

    private HashSet<object> SnapshotTracked() => ctx.ChangeTracker.Entries().Select(e => e.Entity).ToHashSet(ReferenceEqualityComparer.Instance);

    /// Rolls back and detaches only what this call added, so the caller's DbContext stays usable and unrelated tracked entities are untouched.
    private async Task AbortAsync(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction tx, HashSet<object> before)
    {
        try { await tx.RollbackAsync(CancellationToken.None); } catch (Exception) { /* connection may already be gone; never mask the original error */ }
        foreach (var entry in ctx.ChangeTracker.Entries().ToList())
            if (!before.Contains(entry.Entity)) entry.State = EntityState.Detached;
    }

    // ---- storage ------------------------------------------------------------------------------------------------

    private async Task<(PdfInspection Inspection, string? Rejection)> QuarantineAndValidateAsync(Guid fileId, byte[] pdf, CancellationToken ct)
    {
        var qKey = StorageKeys.Quarantine(fileId);
        await store.WriteNewAsync(qKey, new MemoryStream(pdf, writable: false), ct);
        var scan = await scanner.ScanAsync(new MemoryStream(pdf, writable: false), ct);
        var inspection = scan.Clean ? inspector.Inspect(pdf) : new PdfInspection(false, null, 0, false);
        string? reason = !scan.Clean ? (scan.Engine == "not-configured" ? "scanner_unavailable" : "malware") : inspection.Reason;
        if (reason is not null) await store.DeleteQuarantineAsync(qKey, ct);
        return (inspection, reason);
    }

    private async Task<StoredFile> PromoteAsync(Guid fileId, string finalKey, byte[] expected, CancellationToken ct)
    {
        await using var q = await store.OpenReadAsync(StorageKeys.Quarantine(fileId), ct);
        var stored = await store.WriteNewAsync(finalKey, q, ct);   // throws if the key exists: never overwrites
        if (stored.SizeBytes != expected.LongLength || stored.Sha256 != Convert.ToHexStringLower(SHA256.HashData(expected)))
            throw new IOException("Promoted object does not match the validated upload.");
        return stored;
    }

    private async Task DeleteQuarantineQuietlyAsync(Guid fileId)
    {
        // The data is committed; a failed cleanup is left to the reconciler and must not fail the request.
        try { await store.DeleteQuarantineAsync(StorageKeys.Quarantine(fileId), CancellationToken.None); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // ---- rows ---------------------------------------------------------------------------------------------------

    private DocumentVersion NewVersion(Guid docId, Guid versionId, int number, Guid userId, Guid fileId, string key, string filename, StoredFile stored, PdfInspection inspection) => new()
    {
        Id = versionId, DocumentId = docId, Number = number, CreatedBy = userId, CreatedAt = clock.GetUtcNow(),
        ManifestSha256 = ManifestHasher.Compute([(FileRole.BasePdf, stored.Sha256)]),
        Files =
        [
            new FileArtifact
            {
                Id = fileId, VersionId = versionId, Role = FileRole.BasePdf, StorageKey = key,
                OriginalFilename = filename, SizeBytes = stored.SizeBytes, Sha256 = stored.Sha256,
                Status = FileStatus.Ready, PageCount = inspection.PageCount, HasExtractableText = inspection.HasExtractableText,
                UploadedBy = userId, ReceivedAt = clock.GetUtcNow(),
            },
        ],
    };

    /// Runs outside the transaction. A parse failure means no searchable text; the file is still registered.
    private static (IReadOnlyList<(int Page, string Text)> Text, bool HasText) ExtractText(byte[] pdf, PdfInspection inspection)
    {
        if (!inspection.HasExtractableText) return ([], false);   // scans: OCR is a later background job
        try
        {
            var text = PdfTextExtractor.Extract(pdf);
            return (text, text.Count > 0);
        }
        catch (Exception)
        {
            return ([], false);
        }
    }

    private void AddText(Guid fileId, IReadOnlyList<(int Page, string Text)> text)
    {
        foreach (var (page, t) in text)
            ctx.DocumentPageTexts.Add(new DocumentPageText { FileId = fileId, Page = page, Text = t });
    }

    private static string RequestHash(string kind, byte[] bytes, params object?[] fields)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        h.AppendData(bytes);
        h.AppendData(Encoding.UTF8.GetBytes("|" + kind));
        foreach (var f in fields) h.AppendData(Encoding.UTF8.GetBytes("|" + Convert.ToString(f, System.Globalization.CultureInfo.InvariantCulture)));
        return Convert.ToHexStringLower(h.GetHashAndReset());
    }
}
