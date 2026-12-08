using UglyToad.PdfPig.Writer;
using UglyToad.PdfPig.Fonts.Standard14Fonts;
using UglyToad.PdfPig.Content;

namespace BplDocs.Integration.Tests.Infrastructure;

public static class TestPdfs
{
    public static byte[] WithText(params string[] pages)
    {
        var builder = new PdfDocumentBuilder();
        var font = builder.AddStandard14Font(Standard14Font.Helvetica);
        foreach (var text in pages)
        {
            var page = builder.AddPage(PageSize.A4);
            page.AddText(text, 12, new UglyToad.PdfPig.Core.PdfPoint(50, 700), font);
        }
        return builder.Build();
    }

    public static byte[] ImageOnly() // a page with no text (simulates a scan)
    {
        var builder = new PdfDocumentBuilder();
        builder.AddPage(PageSize.A4);
        return builder.Build();
    }

    public static byte[] WithJavaScript()
    {
        var pdf = System.Text.Encoding.Latin1.GetString(WithText("hi"));
        // Inject an OpenAction JavaScript dictionary into the catalog; the inspector must reject on the marker.
        var patched = System.Text.RegularExpressions.Regex.Replace(
            pdf, @"/Type\s*/Catalog", "/Type /Catalog /OpenAction << /S /JavaScript /JS (app.alert(1)) >>", System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(5));
        if (patched == pdf || !patched.Contains("/JavaScript", StringComparison.Ordinal))
            throw new InvalidOperationException("Test fixture did not produce a /JavaScript marker.");
        return System.Text.Encoding.Latin1.GetBytes(patched);
    }

    /// Valid PDF with an extra catalog entry (raw text inserted after "/Type /Catalog").
    public static byte[] WithCatalogEntry(string entry)
    {
        var pdf = System.Text.Encoding.Latin1.GetString(WithText("hi"));
        var patched = System.Text.RegularExpressions.Regex.Replace(
            pdf, @"/Type\s*/Catalog", m => m.Value + " " + entry, System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(5));
        if (patched == pdf) throw new InvalidOperationException("Catalog not found in test fixture.");
        return System.Text.Encoding.Latin1.GetBytes(patched);
    }

    /// Valid PDF whose trailer carries an /Encrypt dictionary (the builder cannot encrypt).
    public static byte[] WithEncryptEntry()
    {
        var pdf = System.Text.Encoding.Latin1.GetString(WithText("hi"));
        var patched = System.Text.RegularExpressions.Regex.Replace(
            pdf, @"trailer\s*<<", m => m.Value + " /Encrypt << /Filter /Standard /V 1 /R 2 /Length 40 /P -4 /O (01234567890123456789012345678901) /U (01234567890123456789012345678901) >>",
            System.Text.RegularExpressions.RegexOptions.None, TimeSpan.FromSeconds(5));
        if (patched == pdf) throw new InvalidOperationException("Trailer not found in test fixture.");
        return System.Text.Encoding.Latin1.GetBytes(patched);
    }

    public static byte[] Truncated() { var b = WithText("hi"); return b[..(b.Length * 6 / 10)]; }
    public static byte[] GarbageAfterHeader() => System.Text.Encoding.ASCII.GetBytes("%PDF-1.7\n" + new string('x', 200));

    public static readonly byte[] NotAPdf = "MZ\u0090\u0000 not a pdf"u8.ToArray();
    public static readonly byte[] Eicar = System.Text.Encoding.ASCII.GetBytes(@"X5O!P%@AP[4\PZX54(P^)7CC)7}$EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*");

    /// Hand-written 3-page PDF: page 1 plain A4, page 2 with /Rotate 90, page 3 with a /CropBox inset by 50pt.
    /// Each page has a text label; page 1 ends its content with an unbalanced transform (q + cm, no Q).
    public static byte[] RotatedAndCropped()
    {
        static byte[] Stream(string s) { var b = System.Text.Encoding.Latin1.GetBytes(s); return [.. System.Text.Encoding.Latin1.GetBytes($"<< /Length {b.Length} >>\nstream\n"), .. b, .. System.Text.Encoding.Latin1.GetBytes("\nendstream")]; }
        static byte[] L(string s) => System.Text.Encoding.Latin1.GetBytes(s);
        const string font = "<< /Font << /F1 9 0 R >> >>";
        static string Content(string label, string tail = "") => $"BT /F1 24 Tf 72 700 Td ({label}) Tj ET\n0 0 0 RG 1 w 20 20 555 802 re S{tail}";
        var objects = new List<byte[]>
        {
            L("<< /Type /Catalog /Pages 2 0 R >>"),
            L("<< /Type /Pages /Kids [3 0 R 5 0 R 7 0 R] /Count 3 >>"),
            L($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources {font} /Contents 4 0 R >>"),
            Stream(Content("Page one normal", "\nq 2 0 0 2 100 100 cm")),
            L($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Rotate 90 /Resources {font} /Contents 6 0 R >>"),
            Stream(Content("Page two rotated")),
            L($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /CropBox [50 50 545 792] /Resources {font} /Contents 8 0 R >>"),
            Stream(Content("Page three cropped")),
            L("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>"),
        };
        using var ms = new MemoryStream();
        void W(byte[] b) => ms.Write(b);
        W(L("%PDF-1.7\n"));
        var offsets = new List<long>();
        for (var i = 0; i < objects.Count; i++) { offsets.Add(ms.Position); W(L($"{i + 1} 0 obj\n")); W(objects[i]); W(L("\nendobj\n")); }
        var xref = ms.Position;
        W(L($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n"));
        foreach (var o in offsets) W(L($"{o:D10} 00000 n \n"));
        W(L($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n"));
        return ms.ToArray();
    }
}
