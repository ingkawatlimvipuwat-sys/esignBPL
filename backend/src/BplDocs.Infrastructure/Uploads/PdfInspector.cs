using System.Text;
using UglyToad.PdfPig;

namespace BplDocs.Infrastructure.Uploads;

public sealed record PdfInspection(bool Accepted, string? Reason, int PageCount, bool HasExtractableText);

public sealed class PdfInspector(long maxBytes)
{
    // Conservative: any of these name tokens anywhere in the file rejects it (handoff §7 "disable active content").
    private static readonly string[] ActiveMarkers = ["/JavaScript", "/JS", "/Launch", "/EmbeddedFile", "/RichMedia", "/XFA", "/SubmitForm"];

    public PdfInspection Inspect(byte[] bytes)
    {
        if (bytes.LongLength > maxBytes) return new(false, "too_large", 0, false);
        if (bytes.Length < 5 || !bytes.AsSpan(0, 5).SequenceEqual("%PDF-"u8)) return new(false, "not_pdf", 0, false);
        var latin = Encoding.Latin1.GetString(bytes);
        if (ActiveMarkers.Any(m => latin.Contains(m, StringComparison.Ordinal))) return new(false, "active_content", 0, false);
        try
        {
            using var doc = PdfDocument.Open(bytes);
            if (doc.IsEncrypted) return new(false, "encrypted", 0, false);
            var pages = doc.NumberOfPages;
            var hasText = doc.GetPages().Any(p => !string.IsNullOrWhiteSpace(p.Text));
            return new(true, null, pages, hasText);
        }
        catch (Exception)
        {
            return new(false, "malformed", 0, false);
        }
    }
}
