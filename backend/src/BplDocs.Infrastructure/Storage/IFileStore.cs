namespace BplDocs.Infrastructure.Storage;

public sealed record StoredFile(long SizeBytes, string Sha256);

public interface IFileStore
{
    /// Writes a NEW object. Throws IOException if the key exists. Never exposes partial content.
    Task<StoredFile> WriteNewAsync(string key, Stream content, CancellationToken ct);
    Task<Stream> OpenReadAsync(string key, CancellationToken ct);
    Task<bool> ExistsAsync(string key, CancellationToken ct);
    /// Last-modified time of an object, or null if it does not exist (used by the upload reconciler).
    Task<DateTimeOffset?> GetLastModifiedAsync(string key, CancellationToken ct);
    Task DeleteQuarantineAsync(string key, CancellationToken ct);   // only quarantine/* may be deleted
    /// Lists committed objects under a prefix; never returns in-flight temp files.
    IAsyncEnumerable<string> ListAsync(string prefix, CancellationToken ct);
}
