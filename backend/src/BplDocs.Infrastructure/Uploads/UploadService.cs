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

public sealed record UploadResult(UploadOutcome Outcome, Guid DocumentId, Guid? VersionId, string? Reason);

public sealed record RegisterCommand(
    string IdempotencyKey, string Title, string? Description, Guid DepartmentId, Guid TypeId,
    DateOnly? DocumentDate, DateOnly? DueDate, Classification Classification, SignatureMethod SignatureMethod,
    Provenance Provenance, IReadOnlyList<string> Tags, string OriginalFilename, byte[] Pdf);

/// Authorization is checked by the caller (API layer) BEFORE calling this service.
///
/// Protocol (handoff section 6): quarantine write -> scan + inspect -> promote to final key (never overwrite)
/// -> ONE database transaction (rows, text, idempotency record, audit/outbox) -> delete quarantine.
/// A database row is only written after its file is durable. If the transaction fails after promotion, the
/// final object is an orphan that UploadReconciler reports; final objects are never deleted here.
public sealed class UploadService(BplDocsDbContext ctx, IFileStore store, IMalwareScanner scanner, PdfInspector inspector, TimeProvider clock)
{
    public async Task<UploadResult> RegisterAsync(Guid userId, RegisterCommand cmd, string correlationId, CancellationToken ct)
    {
        var requestHash = RequestHash("register", cmd.Pdf, cmd.Title.Trim(), cmd.Description, cmd.DepartmentId, cmd.TypeId, cmd.DocumentDate,
            cmd.DueDate, cmd.Classification, cmd.SignatureMethod, cmd.Provenance, string.Join('\u001f', cmd.Tags), cmd.OriginalFilename);
        var replay = await CheckIdempotencyAsync(userId, cmd.IdempotencyKey, requestHash, ct);
        if (replay is not null) return replay;

        var docId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        var fileId = Guid.NewGuid();

        var (inspection, rejection) = await QuarantineAndValidateAsync(fileId, cmd.Pdf, ct);
        if (rejection is not null) return new UploadResult(UploadOutcome.Rejected, Guid.Empty, null, rejection);

        var finalKey = StorageKeys.Final(docId, versionId, fileId, ".pdf");
        var stored = await PromoteAsync(fileId, finalKey, cmd.Pdf, ct);

        await using var tx = await ctx.Database.BeginTransactionAsync(ct);
        try
        {
            var year = clock.GetUtcNow().ToOffset(TimeSpan.FromHours(7)).Year; // reference year in company time zone (ICT)
            var reference = await ReferenceGenerator.NextAsync(ctx, year, ct);
            var doc = new Document
            {
                Id = docId, Reference = reference, Title = cmd.Title.Trim(), Description = cmd.Description,
                DepartmentId = cmd.DepartmentId, TypeId = cmd.TypeId, DocumentDate = cmd.DocumentDate, DueDate = cmd.DueDate,
                Classification = cmd.Classification, SignatureMethod = cmd.SignatureMethod, Provenance = cmd.Provenance,
                Status = DocumentStatus.Draft, Tags = cmd.Tags.ToList(), CreatorId = userId, OwnerId = userId,
                CreatedAt = clock.GetUtcNow(),
            };
            doc.Versions.Add(NewVersion(docId, versionId, 1, userId, fileId, finalKey, cmd.OriginalFilename, stored, inspection));
            ctx.Documents.Add(doc);
            AddText(fileId, cmd.Pdf, inspection);
            ctx.IdempotencyRecords.Add(new IdempotencyRecord { UserId = userId, Key = cmd.IdempotencyKey, RequestHash = requestHash, ResultDocumentId = docId });
            AuditWriter.Record(ctx, userId, "document.registered", docId, correlationId,
                new { reference, version = 1, sha256 = stored.Sha256, bytes = stored.SizeBytes, provenance = cmd.Provenance.ToString() },
                "DocumentRegistered", versionId);
            await ctx.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (IsIdempotencyConflict(ex))
        {
            return await LostRaceAsync(tx, userId, cmd.IdempotencyKey, requestHash, fileId, ex, ct);
        }
        await DeleteQuarantineQuietlyAsync(fileId);
        return new UploadResult(UploadOutcome.Created, docId, versionId, null);
    }

    public async Task<UploadResult> AddVersionAsync(Guid userId, Guid documentId, string idempotencyKey, string filename, byte[] pdf, string correlationId, CancellationToken ct)
    {
        var requestHash = RequestHash("version", pdf, documentId, filename);
        var replay = await CheckIdempotencyAsync(userId, idempotencyKey, requestHash, ct);
        if (replay is not null) return replay;
        if (!await ctx.Documents.AnyAsync(d => d.Id == documentId, ct))
            return new UploadResult(UploadOutcome.Rejected, documentId, null, "document_not_found");

        var fileId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        var (inspection, rejection) = await QuarantineAndValidateAsync(fileId, pdf, ct);
        if (rejection is not null) return new UploadResult(UploadOutcome.Rejected, documentId, null, rejection);
        var finalKey = StorageKeys.Final(documentId, versionId, fileId, ".pdf");
        var stored = await PromoteAsync(fileId, finalKey, pdf, ct);

        await using var tx = await ctx.Database.BeginTransactionAsync(ct);
        int next;
        try
        {
            next = (await ctx.DocumentVersions.Where(v => v.DocumentId == documentId).MaxAsync(v => (int?)v.Number, ct) ?? 0) + 1;
            ctx.DocumentVersions.Add(NewVersion(documentId, versionId, next, userId, fileId, finalKey, filename, stored, inspection));
            AddText(fileId, pdf, inspection);
            ctx.IdempotencyRecords.Add(new IdempotencyRecord { UserId = userId, Key = idempotencyKey, RequestHash = requestHash, ResultDocumentId = documentId });
            AuditWriter.Record(ctx, userId, "document.version_added", documentId, correlationId, new { version = next, sha256 = stored.Sha256 }, "DocumentVersionAdded", versionId);
            await ctx.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (IsIdempotencyConflict(ex))
        {
            return await LostRaceAsync(tx, userId, idempotencyKey, requestHash, fileId, ex, ct);
        }
        catch (DbUpdateException ex) when (IsVersionNumberConflict(ex))
        {
            // Another version was added concurrently; the unique (document_id, number) index protected the sequence.
            await tx.RollbackAsync(ct);
            ctx.ChangeTracker.Clear();
            await DeleteQuarantineQuietlyAsync(fileId);
            return new UploadResult(UploadOutcome.Rejected, documentId, null, "version_conflict");
        }
        await DeleteQuarantineQuietlyAsync(fileId);
        return new UploadResult(UploadOutcome.Created, documentId, versionId, null);
    }

    private async Task<UploadResult?> CheckIdempotencyAsync(Guid userId, string key, string requestHash, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Length > 100) throw new ArgumentException("Idempotency key required (max 100 chars).");
        var existing = await ctx.IdempotencyRecords.AsNoTracking().SingleOrDefaultAsync(r => r.UserId == userId && r.Key == key, ct);
        if (existing is null) return null;
        return existing.RequestHash == requestHash
            ? new UploadResult(UploadOutcome.Replayed, existing.ResultDocumentId!.Value, null, null)
            : new UploadResult(UploadOutcome.KeyConflict, existing.ResultDocumentId!.Value, null, "idempotency_key_reused");
    }

    /// A concurrent identical request committed first. Our transaction is rolled back; the file we promoted is an
    /// orphan for the reconciler to report. Answer from the winner's record.
    private async Task<UploadResult> LostRaceAsync(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction tx, Guid userId, string key,
        string requestHash, Guid fileId, DbUpdateException cause, CancellationToken ct)
    {
        await tx.RollbackAsync(ct);
        ctx.ChangeTracker.Clear();
        await DeleteQuarantineQuietlyAsync(fileId);
        return await CheckIdempotencyAsync(userId, key, requestHash, ct)
            ?? throw new InvalidOperationException("Idempotency record conflicted but could not be read back.", cause);
    }

    private static bool IsIdempotencyConflict(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, TableName: "idempotency_records" };

    private static bool IsVersionNumberConflict(DbUpdateException ex) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, TableName: "document_versions" };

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

    private static DocumentVersion NewVersion(Guid docId, Guid versionId, int number, Guid userId, Guid fileId, string key, string filename, StoredFile stored, PdfInspection inspection) => new()
    {
        Id = versionId, DocumentId = docId, Number = number, CreatedBy = userId,
        ManifestSha256 = Hex(Encoding.UTF8.GetBytes($"base:{stored.Sha256}")),
        Files =
        [
            new FileArtifact
            {
                Id = fileId, VersionId = versionId, Role = FileRole.BasePdf, StorageKey = key,
                OriginalFilename = Path.GetFileName(filename), SizeBytes = stored.SizeBytes, Sha256 = stored.Sha256,
                Status = FileStatus.Ready, PageCount = inspection.PageCount, HasExtractableText = inspection.HasExtractableText, UploadedBy = userId,
            },
        ],
    };

    private void AddText(Guid fileId, byte[] pdf, PdfInspection inspection)
    {
        if (!inspection.HasExtractableText) return;   // scans: OCR is a later background job
        foreach (var (page, text) in PdfTextExtractor.Extract(pdf))
            ctx.DocumentPageTexts.Add(new DocumentPageText { FileId = fileId, Page = page, Text = text });
    }

    private static string RequestHash(string kind, byte[] bytes, params object?[] fields)
    {
        using var h = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        h.AppendData(bytes);
        h.AppendData(Encoding.UTF8.GetBytes("|" + kind));
        foreach (var f in fields) h.AppendData(Encoding.UTF8.GetBytes("|" + Convert.ToString(f, System.Globalization.CultureInfo.InvariantCulture)));
        return Convert.ToHexStringLower(h.GetHashAndReset());
    }

    private static string Hex(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
