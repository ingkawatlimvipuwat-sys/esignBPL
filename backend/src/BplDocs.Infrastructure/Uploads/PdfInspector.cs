using System.Text;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Exceptions;
using UglyToad.PdfPig.Tokens;

namespace BplDocs.Infrastructure.Uploads;

public sealed record PdfInspection(bool Accepted, string? Reason, int PageCount, bool HasExtractableText);

public sealed class PdfInspector(long maxBytes)
{
    // Layer 1: raw byte markers anywhere in the file reject it (handoff §7 "disable active content").
    private static readonly byte[][] RawMarkers =
        new[] { "/JavaScript", "/JS", "/Launch", "/EmbeddedFile", "/RichMedia", "/XFA", "/SubmitForm" }
            .Select(m => Encoding.ASCII.GetBytes(m)).ToArray();

    // Layer 2: decoded names (hex escapes such as /J#61vaScript resolved by the parser) anywhere in the object graph.
    // Names and dictionary keys are compared; stream content is never decoded.
    private static readonly HashSet<string> ActiveNames = new(StringComparer.Ordinal)
    {
        "JavaScript", "JS", "Launch", "EmbeddedFiles", "EmbeddedFile", "RichMedia", "XFA", "SubmitForm", "AA", "GoToR", "ImportData",
    };

    public PdfInspection Inspect(byte[] bytes)
    {
        if (bytes.LongLength > maxBytes) return new(false, "too_large", 0, false);
        if (bytes.Length < 5 || !bytes.AsSpan(0, 5).SequenceEqual("%PDF-"u8)) return new(false, "not_pdf", 0, false);
        foreach (var marker in RawMarkers)
            if (bytes.AsSpan().IndexOf(marker) >= 0) return new(false, "active_content", 0, false);
        try
        {
            using var doc = PdfDocument.Open(bytes, new ParsingOptions { UseLenientParsing = false });
            if (doc.IsEncrypted) return new(false, "encrypted", 0, false);
            if (ContainsActiveContent(doc)) return new(false, "active_content", 0, false);
            var pages = doc.NumberOfPages;
            var hasText = doc.GetPages().Any(p => !string.IsNullOrWhiteSpace(p.Text));
            return new(true, null, pages, hasText);
        }
        catch (PdfDocumentEncryptedException)
        {
            return new(false, "encrypted", 0, false);
        }
        catch (Exception)
        {
            return new(false, "malformed", 0, false);
        }
    }

    /// Walks every object in the cross-reference table (and anything referenced from them) without decoding streams.
    private static bool ContainsActiveContent(PdfDocument doc)
    {
        var structure = doc.Structure;
        var seen = new HashSet<IndirectReference>();
        var pending = new Stack<IToken>();
        foreach (var reference in structure.CrossReferenceTable.ObjectOffsets.Keys)
            pending.Push(new IndirectReferenceToken(reference));

        while (pending.Count > 0)
        {
            switch (pending.Pop())
            {
                case NameToken n when ActiveNames.Contains(n.Data):
                    return true;
                case DictionaryToken d:
                    foreach (var (key, value) in d.Data)
                    {
                        if (ActiveNames.Contains(key)) return true;
                        pending.Push(value);
                    }
                    break;
                case ArrayToken a:
                    foreach (var item in a.Data) pending.Push(item);
                    break;
                case StreamToken s:
                    pending.Push(s.StreamDictionary);   // dictionary only; stream bytes are not decoded
                    break;
                case ObjectToken o:
                    pending.Push(o.Data);
                    break;
                case IndirectReferenceToken r:
                    // each object is visited once; GetObject returns null for missing objects
                    if (seen.Add(r.Data) && structure.GetObject(r.Data) is { } target) pending.Push(target);
                    break;
            }
        }
        return false;
    }
}
