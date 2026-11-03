using System.Security.Cryptography;
using System.Text;
using BplDocs.Domain.Documents;

namespace BplDocs.Infrastructure.Uploads;

/// Version manifest hash (decision D-014).
/// Canonical text: one line per file, formatted `{role}:{sha256}` followed by a line feed, where role is the lowercase
/// FileRole name (for example `basepdf`) and sha256 is the lowercase hex digest of the stored file. Lines are sorted
/// by ordinal comparison and encoded as UTF-8 without a byte-order mark. The manifest hash is the lowercase hex SHA-256 of that text.
public static class ManifestHasher
{
    public static string Compute(IEnumerable<(FileRole Role, string Sha256)> files)
    {
        var lines = files.Select(f => $"{f.Role.ToString().ToLowerInvariant()}:{f.Sha256}\n").OrderBy(l => l, StringComparer.Ordinal);
        return Convert.ToHexStringLower(SHA256.HashData(new UTF8Encoding(false).GetBytes(string.Concat(lines))));
    }
}
