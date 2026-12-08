using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Audit;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Infrastructure.Uploads;

public sealed record ReconcileReport(IReadOnlyList<string> OrphanFinalKeys, IReadOnlyList<Guid> MissingReadyFiles, IReadOnlyList<string> DeletedQuarantineKeys, IReadOnlyList<string> StaleTempKeys);

/// Detects inconsistencies between DB and storage. Never deletes final objects (retention deletion is disabled, handoff section 7);
/// only quarantine objects older than the maximum age are removed. Leftover \".tmp-*\" files older than the grace period
/// (crashed writes; never referenced by the database) are reported in StaleTempKeys and removed. A final object that was promoted by an upload
/// still in flight also appears as an orphan until its transaction commits; findings are reports, not actions.
public sealed class UploadReconciler(BplDocsDbContext ctx, IFileStore store, TimeProvider clock, TimeSpan? finalObjectGrace = null)
{
    /// Final objects younger than this are not reported as orphans: an upload may be between promotion and commit.
    public static readonly TimeSpan DefaultFinalObjectGrace = TimeSpan.FromMinutes(15);

    public async Task<ReconcileReport> RunAsync(TimeSpan quarantineMaxAge, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var grace = finalObjectGrace ?? DefaultFinalObjectGrace;

        // Storage is listed BEFORE the database is read: an upload that commits in between then looks "known", never orphaned.
        var listed = new List<string>();
        await foreach (var key in store.ListAsync("documents", ct)) listed.Add(key);

        var known = await ctx.FileArtifacts.AsNoTracking().Select(f => new { f.Id, f.StorageKey, f.Status }).ToListAsync(ct);
        var knownKeys = known.Select(k => k.StorageKey).ToHashSet(StringComparer.Ordinal);

        var orphans = new List<string>();
        foreach (var key in listed.Where(k => !knownKeys.Contains(k)))
        {
            DateTimeOffset? modified;
            try { modified = await store.GetLastModifiedAsync(key, ct); }
            catch (ArgumentException) { orphans.Add(key); continue; }   // stray file that is not a key this system produced
            if (modified is null || now - modified.Value < grace) continue;
            orphans.Add(key);
        }

        var missing = new List<Guid>();
        foreach (var f in known.Where(k => k.Status == FileStatus.Ready))
            if (!await store.ExistsAsync(f.StorageKey, ct)) missing.Add(f.Id);

        var deleted = new List<string>();
        await foreach (var key in store.ListAsync("quarantine", ct))
        {
            DateTimeOffset? modified;
            try { modified = await store.GetLastModifiedAsync(key, ct); }
            catch (ArgumentException) { continue; }   // not a key this system produced: leave it alone
            if (modified is null || now - modified.Value < quarantineMaxAge) continue;
            await store.DeleteQuarantineAsync(key, ct);
            deleted.Add(key);
        }

        var staleTemp = new List<string>();
        foreach (var prefix in new[] { "documents", "quarantine" })
            await foreach (var t in store.ListTempAsync(prefix, ct))
            {
                if (now - t.LastModified < grace) continue;   // may be a write in progress
                await store.DeleteTempAsync(t.Key, ct);
                staleTemp.Add(t.Key);
            }

        if (orphans.Count > 0 || missing.Count > 0 || staleTemp.Count > 0)
        {
            AuditWriter.Record(ctx, null, "storage.reconcile_findings", null, Guid.NewGuid().ToString("N"),
                new { orphanCount = orphans.Count, missingReadyCount = missing.Count, missingFileIds = missing, staleTempCount = staleTemp.Count });
            await ctx.SaveChangesAsync(ct);
        }
        return new ReconcileReport(orphans, missing, deleted, staleTemp);
    }
}
