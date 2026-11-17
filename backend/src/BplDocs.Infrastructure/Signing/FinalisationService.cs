using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Audit;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Infrastructure.Signing;

public enum FinalisationOutcome { Completed, AlreadyDone, NotDue, Failed }
public sealed record FinalisationResult(FinalisationOutcome Outcome, string? Error = null);

/// Turns a fully signed, final route into a completed record (plan Task 10; handoff I3 "never completed before the final
/// artifact is durable"). Order: build both files, store them under keys derived from the job (never overwriting), and
/// only then, in one transaction, register the files, close the route and set Completed. A crash at any point leaves the
/// document "Finalising"; the next attempt finds the same files (same inputs give the same bytes) and carries on.
public sealed class FinalisationService(BplDocsDbContext ctx, IFileStore store, TimeProvider clock)
{
    public const int MaxBackoffMinutes = 60;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// Jobs whose next attempt is due, oldest first.
    public async Task<List<Guid>> DueAsync(int max, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        return await ctx.FinalisationJobs.AsNoTracking().Where(j => j.Status == FinalisationStatus.Pending && j.NextAttemptAt <= now)
            .OrderBy(j => j.NextAttemptAt).ThenBy(j => j.Id).Take(max).Select(j => j.Id).ToListAsync(ct);
    }

    public async Task<FinalisationResult> ProcessAsync(Guid jobId, CancellationToken ct)
    {
        ctx.ChangeTracker.Clear();
        var job = await ctx.FinalisationJobs.AsNoTracking().SingleOrDefaultAsync(j => j.Id == jobId, ct);
        if (job is null) return new(FinalisationOutcome.NotDue);
        if (job.Status == FinalisationStatus.Done) return new(FinalisationOutcome.AlreadyDone);
        try
        {
            return await RunAsync(job, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            ctx.ChangeTracker.Clear();
            var attempts = job.Attempts + 1;
            var next = clock.GetUtcNow().AddMinutes(Math.Min(MaxBackoffMinutes, Math.Pow(2, Math.Min(attempts, 10)) / 2));   // 1, 2, 4 ... 60 minutes
            var message = e.GetType().Name + ": " + e.Message;
            await ctx.FinalisationJobs.Where(j => j.Id == jobId && j.Status == FinalisationStatus.Pending).ExecuteUpdateAsync(u => u
                .SetProperty(j => j.Attempts, attempts).SetProperty(j => j.LastError, message.Length > 2000 ? message[..2000] : message).SetProperty(j => j.NextAttemptAt, next), CancellationToken.None);
            return new(FinalisationOutcome.Failed, message);
        }
    }

    private async Task<FinalisationResult> RunAsync(FinalisationJob job, CancellationToken ct)
    {
        var doc = await ctx.Documents.AsNoTracking().SingleAsync(d => d.Id == job.DocumentId, ct);
        var revision = await ctx.WorkflowRevisions.AsNoTracking().SingleAsync(r => r.Id == job.RevisionId, ct);
        if (doc.Status != DocumentStatus.Finalising || revision.ClosedAt is not null) throw new InvalidOperationException($"Document is {doc.Status}, not Finalising.");
        var version = await ctx.DocumentVersions.AsNoTracking().SingleAsync(v => v.Id == revision.VersionId, ct);
        var baseFile = await ctx.FileArtifacts.AsNoTracking().SingleAsync(f => f.VersionId == version.Id && f.Role == FileRole.BasePdf && f.Status == FileStatus.Ready, ct);

        // Every signature given on this version (also on earlier routes of the same version), in chain order.
        var all = await ctx.SignatureEvidence.AsNoTracking().Where(e => e.DocumentId == doc.Id).ToListAsync(ct);
        var chain = new List<SignatureEvidence>();
        var byPrevious = all.ToLookup(e => e.PreviousEvidenceSha256);
        for (var at = byPrevious[null].FirstOrDefault(); at is not null && chain.Count < all.Count; at = byPrevious[at.EvidenceSha256].FirstOrDefault()) chain.Add(at);
        if (chain.Count != all.Count || EvidenceHasher.VerifyChain(chain.Select(e => (e.ToFacts(), e.EvidenceSha256)).ToList()) is not null)
            throw new InvalidOperationException("The signature records do not form an intact chain; refusing to finalise.");
        var evidence = chain.Where(e => e.VersionId == version.Id).ToList();
        if (evidence.Count == 0 || evidence.Any(e => e.BasePdfSha256 != baseFile.Sha256 || e.ManifestSha256 != version.ManifestSha256))
            throw new InvalidOperationException("A signature record does not match the content being finalised.");

        var assignments = await ctx.SignatoryAssignments.AsNoTracking().Where(a => a.DocumentId == doc.Id).ToDictionaryAsync(a => a.Id, ct);
        var stageOrder = await ctx.RouteStages.AsNoTracking().Where(s => ctx.WorkflowRevisions.Any(r => r.DocumentId == doc.Id && r.Id == s.RevisionId)).ToDictionaryAsync(s => s.Id, s => s.Order, ct);
        var revisionNumbers = await ctx.WorkflowRevisions.AsNoTracking().Where(r => r.DocumentId == doc.Id).ToDictionaryAsync(r => r.Id, r => r.Number, ct);
        var userIds = assignments.Values.Select(a => a.UserId).Distinct().ToList();
        var names = await ctx.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);

        var signatures = new List<FinalSignature>();
        var package = new List<object>();
        foreach (var (e, i) in evidence.Select((e, i) => (e, i)))
        {
            var a = assignments[e.AssignmentId];
            var strokes = StrokeRules.Parse(e.StrokesJson).Strokes;
            if (strokes is null || StrokeRules.Sha256(strokes) != e.StrokesSha256) throw new InvalidOperationException("A stored signature does not match its recorded fingerprint.");
            var field = a.FieldPage is { } p ? new SignatureField(p, a.FieldX!.Value, a.FieldY!.Value, a.FieldW!.Value, a.FieldH!.Value) : null;
            var from = a.HandedOverFromId is { } fid && assignments.TryGetValue(fid, out var fa) ? names.GetValueOrDefault(fa.UserId, "?") : null;
            signatures.Add(new FinalSignature(i + 1, names.GetValueOrDefault(e.SignerId, "?"), stageOrder.GetValueOrDefault(a.StageId), e.SignedAt, e.Source, e.AuthTime, e.AuthMethod,
                from, e.EvidenceSha256, strokes, field));
            package.Add(new
            {
                number = i + 1, evidenceId = e.Id, evidenceSha256 = e.EvidenceSha256, previousEvidenceSha256 = e.PreviousEvidenceSha256, canonicalText = EvidenceHasher.Canonical(e.ToFacts()),
                signerId = e.SignerId, signerDisplayName = names.GetValueOrDefault(e.SignerId, "?"), handedOverFromDisplayName = from,
                assignmentId = e.AssignmentId, revisionNumber = revisionNumbers[e.RevisionId], stage = stageOrder.GetValueOrDefault(a.StageId),
                signedAt = e.SignedAt.UtcDateTime.ToString("O"), authTime = e.AuthTime.UtcDateTime.ToString("O"), authMethod = e.AuthMethod,
                intentText = e.IntentText, intentLanguage = e.IntentLanguage, source = e.Source.ToString(), strokesSha256 = e.StrokesSha256,
                strokes = JsonSerializer.Deserialize<JsonElement>(e.StrokesJson), field,
            });
        }

        byte[] basePdf;
        await using (var s = await store.OpenReadAsync(baseFile.StorageKey, ct))
        using (var ms = new MemoryStream()) { await s.CopyToAsync(ms, ct); basePdf = ms.ToArray(); }
        if (Convert.ToHexStringLower(SHA256.HashData(basePdf)) != baseFile.Sha256) throw new IOException("The stored document file does not match its recorded fingerprint.");

        var pdf = FinalPdfBuilder.Build(basePdf, new FinalPdfInput(doc.Reference, doc.Title, version.Number, baseFile.Sha256!, version.ManifestSha256!, signatures));
        var pdfSha = Convert.ToHexStringLower(SHA256.HashData(pdf));
        var json = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new
        {
            format = "bpl-evidence-package-v1", hashFormat = EvidenceHasher.FormatVersion,
            document = new { id = doc.Id, reference = doc.Reference, title = doc.Title },
            version = new { id = version.Id, number = version.Number, basePdfSha256 = baseFile.Sha256, manifestSha256 = version.ManifestSha256 },
            route = new { revisionId = revision.Id, revisionNumber = revision.Number },
            finalPdfSha256 = pdfSha,
            meaning = string.Join(' ', FinalPdfBuilder.MeaningEn1, FinalPdfBuilder.MeaningEn2, FinalPdfBuilder.MeaningEn3),
            signatures = package,
        }, Json));

        // Keys derive from the job, so a retry writes to the same place. An object already there must be identical.
        Guid pdfId = Derive(job.Id, "final-pdf"), jsonId = Derive(job.Id, "evidence-json");
        string pdfKey = StorageKeys.Final(doc.Id, version.Id, pdfId, ".pdf"), jsonKey = StorageKeys.Final(doc.Id, version.Id, jsonId, ".json");
        var storedPdf = await StoreAsync(pdfKey, pdf, ct);
        var storedJson = await StoreAsync(jsonKey, json, ct);

        var now = clock.GetUtcNow();
        await using var tx = await ctx.Database.BeginTransactionAsync(ct);
        await ctx.Database.ExecuteSqlAsync($"SELECT 1 FROM documents WHERE id = {doc.Id} FOR UPDATE", ct);
        var liveJob = await ctx.FinalisationJobs.SingleAsync(j => j.Id == job.Id, ct);
        if (liveJob.Status == FinalisationStatus.Done) return new(FinalisationOutcome.AlreadyDone);
        var liveDoc = await ctx.Documents.SingleAsync(d => d.Id == doc.Id, ct);
        var liveRevision = await ctx.WorkflowRevisions.SingleAsync(r => r.Id == revision.Id, ct);
        var next = ElectronicWorkflow.Next(liveDoc.Status, ElectronicAction.FinalArtifactsStored);
        if (next.Error is not null || liveRevision.ClosedAt is not null) throw new InvalidOperationException($"Document is {liveDoc.Status}, not Finalising.");
        if (await ctx.SignatureEvidence.CountAsync(e => e.DocumentId == doc.Id, ct) != all.Count) throw new InvalidOperationException("Signatures changed while finalising.");

        var safeRef = new string(doc.Reference.Where(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_').ToArray());
        ctx.FileArtifacts.Add(new FileArtifact { Id = pdfId, VersionId = version.Id, Role = FileRole.FinalPdf, StorageKey = pdfKey, OriginalFilename = $"{safeRef}-signed.pdf",
            MediaType = "application/pdf", SizeBytes = storedPdf.SizeBytes, Sha256 = storedPdf.Sha256, Status = FileStatus.Ready,
            PageCount = UglyToad.PdfPig.PdfDocument.Open(pdf).NumberOfPages, HasExtractableText = true, ReceivedAt = now, UploadedBy = Guid.Empty });
        ctx.FileArtifacts.Add(new FileArtifact { Id = jsonId, VersionId = version.Id, Role = FileRole.EvidenceJson, StorageKey = jsonKey, OriginalFilename = $"{safeRef}-evidence.json",
            MediaType = "application/json", SizeBytes = storedJson.SizeBytes, Sha256 = storedJson.Sha256, Status = FileStatus.Ready, ReceivedAt = now, UploadedBy = Guid.Empty });
        liveJob.Status = FinalisationStatus.Done; liveJob.CompletedAt = now; liveJob.FinalPdfFileId = pdfId; liveJob.EvidenceFileId = jsonId; liveJob.LastError = null;
        liveRevision.ClosedAt = now; liveRevision.ClosedReason = "completed";
        liveDoc.Status = next.Status;
        AuditWriter.Record(ctx, null, "route.completed", doc.Id, "finalisation:" + job.Id.ToString("N"),
            new { revision = revision.Number, version = version.Number, signatures = signatures.Count, sha256 = storedPdf.Sha256, evidenceSha256 = storedJson.Sha256, status = next.Status.ToString() },
            "DocumentCompleted", version.Id);
        await ctx.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(FinalisationOutcome.Completed);
    }

    private async Task<StoredFile> StoreAsync(string key, byte[] bytes, CancellationToken ct)
    {
        var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
        if (!await store.ExistsAsync(key, ct))
        {
            try
            {
                var stored = await store.WriteNewAsync(key, new MemoryStream(bytes), ct);
                if (stored.Sha256 != sha || stored.SizeBytes != bytes.LongLength) throw new IOException("The stored final file does not match what was built.");
                return stored;
            }
            catch (IOException)
            {
                if (!await store.ExistsAsync(key, CancellationToken.None)) throw;   // a real write failure
                // otherwise another attempt got there first: verify below
            }
        }
        // Left by an earlier attempt: accept only if it is byte-for-byte what we would write now. Never overwrite.
        await using var existing = await store.OpenReadAsync(key, ct);
        var existingSha = Convert.ToHexStringLower(await SHA256.HashDataAsync(existing, ct));
        if (existingSha != sha) throw new IOException("A different final file already exists for this route; refusing to replace it.");
        return new StoredFile(bytes.LongLength, sha);
    }

    private static Guid Derive(Guid jobId, string purpose) => new(SHA256.HashData(Encoding.UTF8.GetBytes($"{jobId:N}:{purpose}")).AsSpan(0, 16));
}
