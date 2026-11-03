using UglyToad.PdfPig;

namespace BplDocs.Infrastructure.Text;

public static class PdfTextExtractor
{
    /// Per-page text for pages that have any. NUL characters are removed because PostgreSQL text cannot store them.
    public static IReadOnlyList<(int Page, string Text)> Extract(byte[] pdf)
    {
        using var doc = PdfDocument.Open(pdf);
        return doc.GetPages()
            .Select(p => (p.Number, Text: (p.Text ?? "").Replace("\0", "")))
            .Where(t => t.Text.Length > 0)
            .ToList();
    }
}
