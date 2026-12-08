using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BplDocs.Domain.Documents;

public enum SignatureSource { Drawn = 0, Stored = 1 }

public sealed record StrokePoint(double X, double Y);
/// A drawn signature as pen strokes: numbers only, never an uploaded image. Aspect = pad width / height.
public sealed record SignatureStrokes(double Aspect, IReadOnlyList<IReadOnlyList<StrokePoint>> Strokes);
public sealed record StrokeParseResult(SignatureStrokes? Strokes, string? Error);

/// Limits and canonical form of a drawn signature (fail closed). Canonical JSON:
/// {"aspect":a,"strokes":[[[x,y],...],...]} with numbers rounded to 4 decimals, invariant culture, no spaces.
public static class StrokeRules
{
    public const int MaxStrokes = 50, MaxPoints = 5000, MinPoints = 8, MaxJsonChars = 200_000;
    public const double MinAspect = 0.5, MaxAspect = 8, MinExtent = 0.05;

    public static StrokeParseResult Parse(string? json)
    {
        if (json is null) return Bad("signature_invalid");
        if (json.Length > MaxJsonChars) return Bad("signature_too_large");
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 8 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("aspect", out var a) || !root.TryGetProperty("strokes", out var s)
                || a.ValueKind != JsonValueKind.Number || s.ValueKind != JsonValueKind.Array) return Bad("signature_invalid");
            var aspect = a.GetDouble();
            if (!double.IsFinite(aspect) || aspect < MinAspect || aspect > MaxAspect) return Bad("signature_invalid");
            if (s.GetArrayLength() > MaxStrokes) return Bad("signature_too_large");
            var strokes = new List<IReadOnlyList<StrokePoint>>();
            var total = 0;
            foreach (var stroke in s.EnumerateArray())
            {
                if (stroke.ValueKind != JsonValueKind.Array || stroke.GetArrayLength() == 0) return Bad("signature_invalid");
                total += stroke.GetArrayLength();
                if (total > MaxPoints) return Bad("signature_too_large");
                var points = new List<StrokePoint>(stroke.GetArrayLength());
                foreach (var p in stroke.EnumerateArray())
                {
                    if (p.ValueKind != JsonValueKind.Array || p.GetArrayLength() != 2 || p[0].ValueKind != JsonValueKind.Number || p[1].ValueKind != JsonValueKind.Number)
                        return Bad("signature_invalid");
                    double x = p[0].GetDouble(), y = p[1].GetDouble();
                    if (!double.IsFinite(x) || !double.IsFinite(y) || x < 0 || x > 1 || y < 0 || y > 1) return Bad("signature_invalid");
                    points.Add(new StrokePoint(Math.Round(x, 4), Math.Round(y, 4)));
                }
                strokes.Add(points);
            }
            var all = strokes.SelectMany(p => p).ToList();
            if (all.Count < MinPoints) return Bad("signature_empty");
            if (all.Max(p => p.X) - all.Min(p => p.X) < MinExtent && all.Max(p => p.Y) - all.Min(p => p.Y) < MinExtent) return Bad("signature_empty");
            return new StrokeParseResult(new SignatureStrokes(Math.Round(aspect, 4), strokes), null);
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException)
        {
            return Bad("signature_invalid");
        }
    }

    public static string Canonical(SignatureStrokes s)
    {
        var sb = new StringBuilder("{\"aspect\":").Append(Num(s.Aspect)).Append(",\"strokes\":[");
        for (var i = 0; i < s.Strokes.Count; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append('[').AppendJoin(',', s.Strokes[i].Select(p => $"[{Num(p.X)},{Num(p.Y)}]")).Append(']');
        }
        return sb.Append("]}").ToString();
    }

    public static string Sha256(SignatureStrokes s) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Canonical(s))));

    private static string Num(double d) => Math.Round(d, 4).ToString("0.####", CultureInfo.InvariantCulture);
    private static StrokeParseResult Bad(string error) => new(null, error);
}

/// Everything one signature record asserts. The hash is computed by the server from the stored values only.
public sealed record EvidenceFacts(
    Guid Id, Guid AssignmentId, Guid DocumentId, Guid VersionId, Guid RevisionId, Guid SignerId, DateTimeOffset SignedAt,
    string BasePdfSha256, string ManifestSha256, DateTimeOffset AuthTime, string AuthMethod, string IntentText, string IntentLanguage,
    SignatureSource Source, string StrokesSha256, string IdempotencyKey, string? PreviousEvidenceSha256);

/// Canonical text: a version line, then one `name:<utf8 byte length>:<value>\n` line per field in a fixed order. The length
/// prefix means a value containing line breaks cannot imitate another field. Times are whole microseconds since the Unix
/// epoch (what PostgreSQL stores). Records are chained per document: each one carries the hash of the one before.
/// Changing this format makes stored evidence unverifiable: add a new version line instead.
public static class EvidenceHasher
{
    public const string FormatVersion = "bpl-evidence-v1";

    public static string Canonical(EvidenceFacts f)
    {
        var sb = new StringBuilder(FormatVersion).Append('\n');
        void Add(string name, string value) => sb.Append(name).Append(':').Append(Encoding.UTF8.GetByteCount(value)).Append(':').Append(value).Append('\n');
        Add("id", f.Id.ToString("D"));
        Add("assignmentId", f.AssignmentId.ToString("D"));
        Add("documentId", f.DocumentId.ToString("D"));
        Add("versionId", f.VersionId.ToString("D"));
        Add("revisionId", f.RevisionId.ToString("D"));
        Add("signerId", f.SignerId.ToString("D"));
        Add("signedAtMicros", Micros(f.SignedAt));
        Add("basePdfSha256", f.BasePdfSha256);
        Add("manifestSha256", f.ManifestSha256);
        Add("authTimeMicros", Micros(f.AuthTime));
        Add("authMethod", f.AuthMethod);
        Add("intentText", f.IntentText);
        Add("intentLanguage", f.IntentLanguage);
        Add("source", f.Source.ToString().ToLowerInvariant());
        Add("strokesSha256", f.StrokesSha256);
        Add("idempotencyKey", f.IdempotencyKey);
        Add("previous", f.PreviousEvidenceSha256 ?? "");
        return sb.ToString();
    }

    public static string Hash(EvidenceFacts f) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Canonical(f))));

    /// Checks a document's records in signing order. Returns the index of the first record that does not fit
    /// (wrong link to the previous record, or content that no longer matches its stored hash); null when intact.
    public static int? VerifyChain(IReadOnlyList<(EvidenceFacts Facts, string StoredHash)> chain)
    {
        string? previous = null;
        for (var i = 0; i < chain.Count; i++)
        {
            if (chain[i].Facts.PreviousEvidenceSha256 != previous || Hash(chain[i].Facts) != chain[i].StoredHash) return i;
            previous = chain[i].StoredHash;
        }
        return null;
    }

    private static string Micros(DateTimeOffset t) => ((t.UtcTicks - DateTimeOffset.UnixEpoch.UtcTicks) / 10).ToString(CultureInfo.InvariantCulture);
}
