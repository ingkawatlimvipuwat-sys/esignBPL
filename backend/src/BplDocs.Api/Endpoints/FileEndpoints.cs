using System.Text;
using BplDocs.Api.Auth;
using BplDocs.Api.Errors;
using BplDocs.Domain.Access;
using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Audit;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Api.Endpoints;

/// Authorized, audited, non-cacheable file delivery. Storage keys never leave the server.
public static class FileEndpoints
{
    public static void MapFileEndpoints(this RouteGroupBuilder g)
    {
        g.MapGet("/documents/{id:guid}/files/{fileId:guid}", DownloadAsync);
    }

    private static async Task<IResult> DownloadAsync(Guid id, Guid fileId, string? disposition, HttpContext c, BplDocsDbContext db, IFileStore store, CancellationToken ct)
    {
        var actor = c.Actor();
        var facts = await db.LoadFactsAsync(id, ct);
        if (facts is null || !DocumentAccessPolicy.CanView(actor, facts)) return Problems.DocumentNotFound();

        bool inline;
        if (disposition is null || disposition == "attachment") inline = false;
        else if (disposition == "inline") inline = true;
        else return Problems.BadRequest("invalid_disposition", "disposition must be 'inline' or 'attachment'.");

        // The file must belong to a version of THIS document and be Ready; anything else is the same neutral 404.
        var file = await db.FileArtifacts.AsNoTracking()
            .Where(f => f.Id == fileId && f.Status == FileStatus.Ready &&
                        db.DocumentVersions.Any(v => v.Id == f.VersionId && v.DocumentId == id))
            .Select(f => new { f.StorageKey, f.OriginalFilename, f.Sha256, f.SizeBytes, VersionId = f.VersionId, f.MediaType })
            .SingleOrDefaultAsync(ct);
        if (file is null) return Problems.DocumentNotFound();

        Stream stream;
        try { stream = await store.OpenReadAsync(file.StorageKey, ct); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return Problems.DocumentNotFound(); }

        // Audit in its own transaction BEFORE any byte is streamed.
        try
        {
            AuditWriter.Record(db, actor.UserId, inline ? "document.previewed" : "document.downloaded", id, c.CorrelationId(),
                new { fileId, sha256 = file.Sha256, bytes = file.SizeBytes }, versionId: file.VersionId);
            await db.SaveChangesAsync(ct);
        }
        catch { await stream.DisposeAsync(); throw; }

        c.Response.Headers["Content-Disposition"] = ContentDisposition(inline ? "inline" : "attachment", file.OriginalFilename);
        c.Response.Headers.CacheControl = "no-store";
        c.Response.Headers["X-Content-Type-Options"] = "nosniff";
        if (inline) c.Response.Headers["Content-Security-Policy"] = "sandbox";
        // Only the two types the system itself produces are ever served; everything else is a PDF that passed inspection.
        return Results.Stream(stream, file.MediaType == "application/json" ? "application/json; charset=utf-8" : "application/pdf", enableRangeProcessing: false);
    }

    /// RFC 5987/6266: ASCII fallback `filename` plus percent-encoded UTF-8 `filename*`; quotes, CR/LF and other control characters removed.
    internal static string ContentDisposition(string type, string name)
    {
        var clean = new string(name.Where(ch => !char.IsControl(ch) && ch is not ('"' or '\\' or '/' or ';')).ToArray()).Trim();
        if (clean.Length == 0) clean = "document.pdf";
        var ascii = new string(clean.Select(ch => ch < 0x20 || ch > 0x7e || ch == '%' ? '_' : ch).ToArray());
        var sb = new StringBuilder();
        foreach (var b in Encoding.UTF8.GetBytes(clean))
        {
            var ch = (char)b;
            if (b < 0x80 && (char.IsAsciiLetterOrDigit(ch) || "!#$&+-.^_`|~".Contains(ch))) sb.Append(ch);
            else sb.Append('%').Append(b.ToString("X2"));
        }
        return $"{type}; filename=\"{ascii}\"; filename*=UTF-8''{sb}";
    }
}
