using System.Runtime.CompilerServices;
using System.Security.Cryptography;

namespace BplDocs.Infrastructure.Storage;

/// Filesystem adapter (local dir in dev; a mounted private SMB share in production — to be validated, handoff Stage 1 gate).
public sealed class LocalFileStore(string root) : IFileStore
{
    private readonly string _root = Path.GetFullPath(root);

    public async Task<StoredFile> WriteNewAsync(string key, Stream content, CancellationToken ct)
    {
        var path = Resolve(key);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path)) throw new IOException($"Object already exists: {key}");
        var temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try
        {
            long size;
            string sha;
            await using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.WriteThrough))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer = new byte[81920];
                int read; size = 0;
                while ((read = await content.ReadAsync(buffer, ct)) > 0)
                {
                    hash.AppendData(buffer, 0, read);
                    await fs.WriteAsync(buffer.AsMemory(0, read), ct);
                    size += read;
                }
                await fs.FlushAsync(ct);
                fs.Flush(flushToDisk: true);
                sha = Convert.ToHexStringLower(hash.GetHashAndReset());
            }
            File.Move(temp, path, overwrite: false);   // atomic on the same volume; throws if target appeared
            return new StoredFile(size, sha);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }

    public Task<Stream> OpenReadAsync(string key, CancellationToken ct) =>
        Task.FromResult<Stream>(new FileStream(Resolve(key), FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true));

    public Task<bool> ExistsAsync(string key, CancellationToken ct) => Task.FromResult(File.Exists(Resolve(key)));

    public Task<DateTimeOffset?> GetLastModifiedAsync(string key, CancellationToken ct)
    {
        var p = Resolve(key);
        return Task.FromResult<DateTimeOffset?>(File.Exists(p) ? new DateTimeOffset(File.GetLastWriteTimeUtc(p), TimeSpan.Zero) : null);
    }

    public Task DeleteQuarantineAsync(string key, CancellationToken ct)
    {
        if (!key.StartsWith("quarantine/", StringComparison.Ordinal)) throw new InvalidOperationException("Only quarantine objects may be deleted.");
        var p = Resolve(key);
        if (File.Exists(p)) File.Delete(p);
        return Task.CompletedTask;
    }

    public async IAsyncEnumerable<string> ListAsync(string prefix, [EnumeratorCancellation] CancellationToken ct)
    {
        var dir = Resolve(prefix.TrimEnd('/'));
        if (!Directory.Exists(dir)) yield break;
        foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            if (Path.GetFileName(f).Contains(".tmp-", StringComparison.Ordinal)) continue;
            yield return Path.GetRelativePath(_root, f).Replace('\\', '/');
            await Task.Yield();
        }
    }

    private string Resolve(string key)
    {
        if (string.IsNullOrWhiteSpace(key) || key.Contains('\\') || key.StartsWith('/') || key.Split('/').Any(s => s is ".." or "." or ""))
            throw new ArgumentException("Unsafe storage key.", nameof(key));
        var full = Path.GetFullPath(Path.Combine(_root, key));
        if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException("Storage key escapes root.", nameof(key));
        return full;
    }
}
