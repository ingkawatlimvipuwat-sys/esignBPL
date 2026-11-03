using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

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
            await using (var fs = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.None))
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
            PublishNoReplace(temp, path);   // atomic, never replaces an existing object; throws IOException if the target appeared
            return new StoredFile(size, sha);
        }
        finally
        {
            // best-effort cleanup; must never mask the original exception
            try { if (File.Exists(temp)) File.Delete(temp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }

    // File.Move(overwrite:false) is NOT atomic on Unix (it checks, then rename() replaces silently), so two concurrent writers
    // could both "win" and the first object would be overwritten. link() fails with EEXIST atomically; the temp name is removed
    // by the caller's cleanup. A filesystem without hard links fails closed (IOException) instead of risking an overwrite (D-029).
    private static void PublishNoReplace(string temp, string path)
    {
        if (OperatingSystem.IsWindows()) { File.Move(temp, path, overwrite: false); return; }
        if (link(temp, path) == 0) return;
        var errno = Marshal.GetLastPInvokeError();
        throw new IOException(errno == 17 ? "Object already exists." : $"Cannot publish object without replacing (errno {errno}).");
    }

    [DllImport("libc", EntryPoint = "link", SetLastError = true)]
    private static extern int link(string oldpath, string newpath);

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
        var dir = ResolvePrefix(prefix.TrimEnd('/'));
        if (!Directory.Exists(dir)) yield break;
        foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
        {
            ct.ThrowIfCancellationRequested();
            if (Path.GetFileName(f).Contains(".tmp-", StringComparison.Ordinal)) continue;
            yield return Path.GetRelativePath(_root, f).Replace('\\', '/');
            await Task.Yield();
        }
    }

    // Allowlist of exactly the key shapes StorageKeys produces; anything else is rejected before touching the disk.
    private static readonly Regex ObjectKey = new(
        @"^(quarantine/[0-9a-f]{32}|documents/[0-9a-f]{32}/[0-9a-f]{32}/[0-9a-f]{32}\.(pdf|bin))$", RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex ListPrefix = new(
        @"^(quarantine|documents|documents/[0-9a-f]{32}|documents/[0-9a-f]{32}/[0-9a-f]{32})$", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private string Resolve(string key) => ResolveChecked(key, ObjectKey);
    private string ResolvePrefix(string prefix) => ResolveChecked(prefix, ListPrefix);

    // Symlinks under the root are not resolved: the root is operator-controlled and the app never creates links.
    private string ResolveChecked(string key, Regex allowed)
    {
        if (key is null || !allowed.IsMatch(key)) throw new ArgumentException("Unsafe storage key.", nameof(key));
        var full = Path.GetFullPath(Path.Combine(_root, key));
        if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new ArgumentException("Storage key escapes root.", nameof(key));
        return full;
    }
}
