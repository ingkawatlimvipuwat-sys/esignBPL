using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using BplDocs.Domain.Documents;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics.Core;
using UglyToad.PdfPig.Graphics.Operations;
using UglyToad.PdfPig.Graphics.Operations.General;
using UglyToad.PdfPig.Graphics.Operations.PathConstruction;
using UglyToad.PdfPig.Graphics.Operations.PathPainting;
using UglyToad.PdfPig.Graphics.Operations.SpecialGraphicsState;
using UglyToad.PdfPig.Writer;

namespace BplDocs.Infrastructure.Signing;

/// One signature as it goes into the final PDF. Field = where on the original pages (null: evidence page only).
public sealed record FinalSignature(int Number, string SignerName, int Stage, DateTimeOffset SignedAt, SignatureSource Source, DateTimeOffset AuthTime, string AuthMethod,
    string? HandedOverFromName, string EvidenceSha256, SignatureStrokes Strokes, SignatureField? Field);

public sealed record FinalPdfInput(string Reference, string Title, int VersionNumber, string BasePdfSha256, string ManifestSha256, IReadOnlyList<FinalSignature> Signatures);

/// Builds the final PDF of a completed route (plan option A, D-040): the original pages with each signature drawn in
/// its spot, then an evidence page. Pure and deterministic: the same inputs give the same bytes. The result is NOT
/// certificate-signed [IT2]; the evidence is the server's records, which the evidence page summarises.
public static partial class FinalPdfBuilder
{
    private static readonly Lazy<byte[]> Font = new(() =>
    {
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("BplDocs.NotoSansThai.ttf") ?? throw new InvalidOperationException("Embedded font missing.");
        using var ms = new MemoryStream(); s.CopyTo(ms); return ms.ToArray();
    });

    private static readonly TimeSpan CompanyOffset = TimeSpan.FromHours(7);   // ICT
    public const string MeaningEn1 = "What this record means: the system recorded that each account listed above, after confirming its identity at the";
    public const string MeaningEn2 = "stated time, declared its intent to sign exactly this version of the document. It does not prove handwriting.";
    public const string MeaningEn3 = "This PDF carries no certificate-based digital signature; the records are kept in the BPL document system.";
    public const string MeaningTh1 = "ความหมายของบันทึกนี้: ระบบบันทึกว่าบัญชีผู้ใช้แต่ละรายข้างต้นได้ยืนยันตัวตนตามเวลาที่ระบุ";
    public const string MeaningTh2 = "และแสดงเจตนาลงนามในเอกสารฉบับนี้ บันทึกนี้ไม่ได้พิสูจน์ลายมือ และไฟล์นี้ไม่มีลายมือชื่อดิจิทัลแบบใบรับรอง";

    public static byte[] Build(byte[] basePdf, FinalPdfInput input)
    {
        using var source = PdfDocument.Open(basePdf);
        using var builder = new PdfDocumentBuilder();
        for (var n = 1; n <= source.NumberOfPages; n++)
        {
            var original = source.GetPage(n);
            var page = builder.AddPage(source, n);
            var onPage = input.Signatures.Where(s => s.Field?.Page == n).ToList();
            if (onPage.Count == 0) continue;
            // Isolate our drawing from whatever graphics state the original content leaves behind.
            page.NewContentStreamBefore();
            page.CurrentStream.Operations.Add(Push.Value);
            page.NewContentStreamAfter();
            page.CurrentStream.Operations.Add(Pop.Value);
            var map = PageMap.For(original);
            foreach (var s in onPage) DrawStrokes(page, s.Strokes, p => map.ToUser(FitInField(s.Field!, map, s.Strokes, p)), 1.1);
        }

        var font = builder.AddTrueTypeFont(Font.Value);
        var text = new TextWriter(font);
        PdfPageBuilder? ev = null;
        var y = 0.0;
        void NewEvidencePage(bool first)
        {
            ev = builder.AddPage(PageSize.A4);
            y = 792;
            text.Draw(ev, first ? "Electronic signature record" : "Electronic signature record (continued)", 16, 50, y); y -= 20;
            text.Draw(ev, "บันทึกการลงนามอิเล็กทรอนิกส์", 12, 50, y); y -= 24;
            text.Draw(ev, $"Document / เอกสาร: {input.Reference}  {input.Title}", 10, 50, y, 495); y -= 15;
            text.Draw(ev, $"Version / ฉบับที่: {input.VersionNumber.ToString(CultureInfo.InvariantCulture)}", 10, 50, y); y -= 15;
            text.Draw(ev, $"File fingerprint (SHA-256): {input.BasePdfSha256}", 8, 50, y); y -= 12;
            text.Draw(ev, $"Content manifest (SHA-256): {input.ManifestSha256}", 8, 50, y); y -= 10;
            Rule(ev, y); y -= 18;
        }
        NewEvidencePage(true);
        const double blockHeight = 92, footerHeight = 110;
        foreach (var s in input.Signatures)
        {
            if (y - blockHeight < 50) NewEvidencePage(false);
            DrawBlock(ev!, text, s, y);
            y -= blockHeight;
        }
        if (y - footerHeight < 40) NewEvidencePage(false);
        Rule(ev!, 128);
        var fy = 112.0;
        foreach (var line in new[] { MeaningEn1, MeaningEn2, MeaningEn3 }) { text.Draw(ev!, line, 8, 50, fy); fy -= 11; }
        fy -= 3;
        foreach (var line in new[] { MeaningTh1, MeaningTh2 }) { text.Draw(ev!, line, 8.5, 50, fy); fy -= 13; }

        return FixDocumentId(builder.Build(), input);
    }

    private static void DrawBlock(PdfPageBuilder page, TextWriter text, FinalSignature s, double top)
    {
        // Small copy of the signature on the left, the facts on the right.
        const double boxX = 50, boxW = 130, boxH = 56;
        var boxY = top - boxH;
        page.SetStrokeColor(170, 170, 170);
        page.DrawRectangle(new PdfPoint(boxX, boxY), boxW, boxH, 0.5);
        page.ResetColor();
        var ink = InkBounds(s.Strokes);
        DrawStrokes(page, s.Strokes, p =>
        {
            var (fx, fy) = Fit(ink, s.Strokes.Aspect, boxW - 12, boxH - 10, p);
            return new PdfPoint(boxX + 6 + fx, boxY + boxH - 5 - fy);
        }, 0.8);

        const double x = 195;
        var y = top - 11;
        text.Draw(page, $"{s.Number.ToString(CultureInfo.InvariantCulture)}. {s.SignerName}", 11, x, y, 350); y -= 15;
        text.Draw(page, $"Signed / ลงนามเมื่อ: {Time(s.SignedAt)}   Stage / ลำดับ: {s.Stage.ToString(CultureInfo.InvariantCulture)}", 9, x, y, 350); y -= 13;
        text.Draw(page, $"Identity confirmed / ยืนยันตัวตนเมื่อ: {Time(s.AuthTime)} ({s.AuthMethod})", 9, x, y, 350); y -= 13;
        text.Draw(page, s.Source == SignatureSource.Stored ? "Saved signature used / ใช้ลายเซ็นที่บันทึกไว้" : "Signature drawn at signing / เขียนลายเซ็นขณะลงนาม", 9, x, y, 350); y -= 13;
        if (s.HandedOverFromName is { } from) { text.Draw(page, $"Place handed over by / รับมอบจาก: {from}", 9, x, y, 350); y -= 13; }
        text.Draw(page, $"Record / รหัสบันทึก: {s.EvidenceSha256}", 7, x, y, 350);
    }

    private static string Time(DateTimeOffset t) => t.ToOffset(CompanyOffset).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " (UTC+7)";

    private static void Rule(PdfPageBuilder page, double y)
    {
        page.SetStrokeColor(170, 170, 170);
        page.DrawLine(new PdfPoint(50, y), new PdfPoint(545, y), 0.5);
        page.ResetColor();
    }

    // ---- strokes ------------------------------------------------------------------------------------------------

    private readonly record struct Ink(double MinX, double MinY, double W, double H);

    private static Ink InkBounds(SignatureStrokes s)
    {
        var pts = s.Strokes.SelectMany(p => p).ToList();
        double minX = pts.Min(p => p.X), maxX = pts.Max(p => p.X), minY = pts.Min(p => p.Y), maxY = pts.Max(p => p.Y);
        return new Ink(minX, minY, Math.Max(maxX - minX, 1e-6), Math.Max(maxY - minY, 1e-6));
    }

    /// Scales the ink (cropped to its bounds, true proportions kept) into a w x h box, centred. Returns the offset from
    /// the box's top-left corner, y downwards.
    private static (double X, double Y) Fit(Ink ink, double padAspect, double w, double h, StrokePoint p)
    {
        double inkW = ink.W * padAspect, inkH = ink.H;                 // in pad-height units
        var scale = Math.Min(w / inkW, h / inkH);
        double drawnW = inkW * scale, drawnH = inkH * scale;
        return ((w - drawnW) / 2 + (p.X - ink.MinX) * padAspect * scale, (h - drawnH) / 2 + (p.Y - ink.MinY) * scale);
    }

    /// A pad point as fractions (0-1) of the visible page, inside the signer's field.
    private static (double U, double V) FitInField(SignatureField f, PageMap map, SignatureStrokes strokes, StrokePoint p)
    {
        double boxW = f.W * map.VisibleWidth, boxH = f.H * map.VisibleHeight;
        const double pad = 2;
        var (x, y) = Fit(InkBounds(strokes), strokes.Aspect, Math.Max(boxW - 2 * pad, 1), Math.Max(boxH - 2 * pad, 1), p);
        return ((f.X * map.VisibleWidth + pad + x) / map.VisibleWidth, (f.Y * map.VisibleHeight + pad + y) / map.VisibleHeight);
    }

    private static void DrawStrokes(PdfPageBuilder page, SignatureStrokes strokes, Func<StrokePoint, PdfPoint> place, double width)
    {
        var ops = page.CurrentStream.Operations;
        ops.Add(Push.Value);
        ops.Add(new SetStrokeColorDeviceRgb(0.05, 0.1, 0.4));
        ops.Add(new SetLineWidth(width));
        ops.Add(new SetLineCap(LineCapStyle.Round));
        ops.Add(new SetLineJoin(LineJoinStyle.Round));
        foreach (var stroke in strokes.Strokes)
        {
            var first = place(stroke[0]);
            ops.Add(new BeginNewSubpath(R(first.X), R(first.Y)));
            if (stroke.Count == 1) ops.Add(new AppendStraightLineSegment(R(first.X), R(first.Y)));   // a dot: round caps make it visible
            foreach (var p in stroke.Skip(1)) { var q = place(p); ops.Add(new AppendStraightLineSegment(R(q.X), R(q.Y))); }
            ops.Add(StrokePath.Value);
        }
        ops.Add(Pop.Value);
    }

    private static double R(double v) => Math.Round(v, 2);

    /// Maps fractions of the visible page (crop box as displayed, origin top-left) to PDF user space, for each /Rotate.
    public sealed record PageMap(double Left, double Bottom, double Width, double Height, int Rotation)
    {
        public double VisibleWidth => Rotation is 90 or 270 ? Height : Width;
        public double VisibleHeight => Rotation is 90 or 270 ? Width : Height;

        public static PageMap For(Page page)
        {
            var crop = page.CropBox.Bounds;
            return new PageMap(crop.Left, crop.Bottom, crop.Width, crop.Height, ((page.Rotation.Value % 360) + 360) % 360);
        }

        public PdfPoint ToUser((double U, double V) p) => Rotation switch
        {
            90 => new PdfPoint(Left + p.V * Width, Bottom + p.U * Height),
            180 => new PdfPoint(Left + Width - p.U * Width, Bottom + p.V * Height),
            270 => new PdfPoint(Left + Width - p.V * Width, Bottom + Height - p.U * Height),
            _ => new PdfPoint(Left + p.U * Width, Bottom + Height - p.V * Height),
        };
    }

    // ---- text ---------------------------------------------------------------------------------------------------

    /// Draws one line with the embedded font: characters the font lacks become '?', Thai stacked marks are raised
    /// (ThaiText), and an over-long line is cut with "...".
    private sealed class TextWriter(PdfDocumentBuilder.AddedFont font)
    {
        private readonly Dictionary<char, bool> _known = [];

        public void Draw(PdfPageBuilder page, string value, double size, double x, double y, double maxWidth = 495)
        {
            var clean = Clean(page, value);
            var layout = ThaiText.Split(clean);
            var at = new PdfPoint(x, y);
            var letters = page.MeasureText(layout.Base, size, at, font);
            if (letters.Count > 0 && letters[^1].EndBaseLine.X - x > maxWidth)
            {
                var keep = letters.TakeWhile(l => l.EndBaseLine.X - x <= maxWidth - size * 1.2).Count();
                layout = ThaiText.Split(TrimCombining(clean, layout, keep) + "...");
                letters = page.MeasureText(layout.Base, size, at, font);
            }
            if (layout.Base.Length == 0) return;
            page.AddText(layout.Base, size, at, font);
            foreach (var (prefix, mark) in layout.Raised)
                page.AddText(mark.ToString(), size, new PdfPoint(prefix == 0 ? x : letters[prefix - 1].EndBaseLine.X, y + ThaiText.RaiseEm * size), font);
        }

        /// The original text up to the base character at index `keep` (raised marks before it included).
        private static string TrimCombining(string clean, ThaiText.Layout layout, int keep)
        {
            var raisedBefore = layout.Raised.Count(r => r.PrefixLength <= keep);
            return clean[..Math.Min(clean.Length, keep + raisedBefore)];
        }

        private string Clean(PdfPageBuilder page, string value)
        {
            var sb = new StringBuilder(value.Length);
            foreach (var raw in value.Normalize(NormalizationForm.FormC))
            {
                var c = char.IsControl(raw) || char.IsSurrogate(raw) ? ' ' : raw;
                if (!_known.TryGetValue(c, out var ok))
                {
                    try { page.MeasureText(c.ToString(), 10, new PdfPoint(0, 0), font); ok = true; }
                    catch (InvalidOperationException) { ok = false; }
                    _known[c] = ok;
                }
                sb.Append(ok ? c : '?');
            }
            return sb.ToString();
        }
    }

    // ---- determinism --------------------------------------------------------------------------------------------

    [GeneratedRegex(@"/ID\s*\[\s*<([0-9A-Fa-f]{32})>\s*<([0-9A-Fa-f]{32})>\s*\]")]
    private static partial Regex DocumentId();

    /// PdfPig writes a random trailer /ID; replace it (same length, so no offsets move) with one derived from the inputs.
    private static byte[] FixDocumentId(byte[] pdf, FinalPdfInput input)
    {
        var text = Encoding.Latin1.GetString(pdf);
        var m = DocumentId().Match(text, Math.Max(0, text.Length - 2048));
        if (!m.Success) throw new InvalidOperationException("Final PDF has no trailer /ID to fix.");
        var seed = string.Join('\n', new[] { input.Reference, input.BasePdfSha256, input.ManifestSha256 }.Concat(input.Signatures.Select(s => s.EvidenceSha256)));
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(seed)))[..32];
        foreach (var g in new[] { m.Groups[1], m.Groups[2] }) Encoding.Latin1.GetBytes(id, 0, 32, pdf, g.Index);
        return pdf;
    }
}
