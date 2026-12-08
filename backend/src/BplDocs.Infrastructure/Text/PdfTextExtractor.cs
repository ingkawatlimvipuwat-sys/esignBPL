using UglyToad.PdfPig;

namespace BplDocs.Infrastructure.Text;

public static class PdfTextExtractor
{
    public const int DefaultMaxPages = 500;
    public const int DefaultMaxChars = 2_000_000;

    /// Per-page text for pages that have any. Output is capped (pages beyond maxPages are skipped; text is cut at
    /// maxChars in total). NUL characters are removed because PostgreSQL text cannot store them.
    public static IReadOnlyList<(int Page, string Text)> Extract(byte[] pdf, int maxPages = DefaultMaxPages, int maxChars = DefaultMaxChars)
    {
        using var doc = PdfDocument.Open(pdf);
        var result = new List<(int, string)>();
        var remaining = maxChars;
        foreach (var page in doc.GetPages())
        {
            if (page.Number > maxPages || remaining <= 0) break;
            var text = (page.Text ?? "").Replace("\0", "");
            if (text.Length == 0) continue;
            if (text.Length > remaining)
            {
                text = text[..remaining];
                if (text.Length > 0 && char.IsHighSurrogate(text[^1])) text = text[..^1];   // never split a surrogate pair
            }
            remaining -= text.Length;
            if (text.Length > 0) result.Add((page.Number, text));
        }
        return result;
    }
}
