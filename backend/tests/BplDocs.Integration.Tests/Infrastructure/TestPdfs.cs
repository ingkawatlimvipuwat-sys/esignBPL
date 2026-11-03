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
}
