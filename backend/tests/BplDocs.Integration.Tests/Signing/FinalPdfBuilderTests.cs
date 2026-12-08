using System.Text;
using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Signing;
using BplDocs.Infrastructure.Uploads;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;
using UglyToad.PdfPig;

namespace BplDocs.Integration.Tests.Signing;

/// Stage 3 task 10: the final PDF (original pages + signatures in their spots + evidence page). No database needed.
public class FinalPdfBuilderTests
{
    private static readonly DateTimeOffset At = new(2026, 11, 17, 3, 32, 5, TimeSpan.Zero);

    private static SignatureStrokes Zigzag(double aspect = 3) => new(aspect,
        [Enumerable.Range(0, 30).Select(i => new StrokePoint(Math.Round(0.2 + 0.02 * i, 4), Math.Round(0.5 + 0.2 * Math.Sin(i / 2.0), 4))).ToList(), [new StrokePoint(0.85, 0.3)]]);

    private static FinalSignature Sig(int n, string name, SignatureField? field, string? from = null, SignatureSource source = SignatureSource.Drawn) =>
        new(n, name, n, At.AddMinutes(n), source, At.AddMinutes(n - 2), "dev", from, new string((char)('a' + n), 64), Zigzag(), field);

    private static FinalPdfInput Input(params FinalSignature[] signatures) =>
        new("BPL-2026-000123", "Q4 travel budget / งบเดินทางไตรมาสที่ 4", 2, new string('1', 64), new string('2', 64), signatures);

    /// Set BPLDOCS_TEST_PDF_OUT to a directory to keep the generated files for looking at.
    private static void Keep(string name, byte[] pdf)
    {
        if (Environment.GetEnvironmentVariable("BPLDOCS_TEST_PDF_OUT") is { Length: > 0 } dir) File.WriteAllBytes(Path.Combine(dir, name), pdf);
    }

    [Fact]
    public void Original_pages_are_kept_and_an_evidence_page_is_added()
    {
        var source = TestPdfs.RotatedAndCropped();
        var pdf = FinalPdfBuilder.Build(source, Input(
            Sig(1, "Krit W.", new SignatureField(1, 0.55, 0.80, 0.35, 0.10)),
            Sig(2, "วิภา ก. (ที่ปรึกษาฝ่ายการเงิน)", new SignatureField(2, 0.55, 0.80, 0.35, 0.10), from: "สมชาย ใจดี"),
            Sig(3, "Prasert W. (MD)", new SignatureField(3, 0.55, 0.80, 0.35, 0.10), source: SignatureSource.Stored)));
        Keep("final-rotated.pdf", pdf);

        using var doc = PdfDocument.Open(pdf);
        doc.NumberOfPages.ShouldBe(4);
        doc.GetPage(1).Text.ShouldBe("Page one normal");                         // original text untouched
        doc.GetPage(2).Text.ShouldBe("Page two rotated");
        doc.GetPage(2).Rotation.Value.ShouldBe(90);
        doc.GetPage(3).CropBox.Bounds.Left.ShouldBe(50);
        var evidence = doc.GetPage(4).Text;
        foreach (var expected in new[] { "Electronic signature record", "BPL-2026-000123", "1. Krit W.", "3. Prasert W. (MD)", "2026-11-17 10:33:05 (UTC+7)",
                     new string('1', 64), new string('b', 64), "Saved signature used", "It does not prove handwriting", "no certificate-based digital signature" })
            evidence.ShouldContain(expected);
        // Thai is extractable; raised tone marks are drawn separately, so compare without them.
        static string NoTone(string s) => new(s.Where(c => c is < '่' or > '์').ToArray());
        NoTone(evidence).ShouldContain(NoTone("วิภา ก. (ที่ปรึกษาฝ่ายการเงิน)"));
        NoTone(evidence).ShouldContain(NoTone("รับมอบจาก: สมชาย ใจดี"));
        new PdfInspector(25 * 1024 * 1024).Inspect(pdf).Accepted.ShouldBeTrue();   // passes the same checks as an upload
    }

    [Fact]
    public void Signatures_land_inside_their_spots_on_plain_rotated_and_cropped_pages()
    {
        var field = new SignatureField(1, 0.55, 0.80, 0.35, 0.10);
        var pdf = FinalPdfBuilder.Build(TestPdfs.RotatedAndCropped(), Input(
            Sig(1, "A", field), Sig(2, "B", field with { Page = 2 }), Sig(3, "C", field with { Page = 3 })));
        using var doc = PdfDocument.Open(pdf);
        // Expected boxes as PdfPig reports them: plain, rotated 90, crop box inset 50.
        var expected = new Dictionary<int, (double X0, double Y0, double X1, double Y1)>
        {
            [1] = (0.55 * 595, 842 - 0.90 * 842, 0.90 * 595, 842 - 0.80 * 842),
            [2] = (0.55 * 842, 595 - 0.90 * 595, 0.90 * 842, 595 - 0.80 * 595),   // PdfPig reports a rotated page as displayed (842 x 595)
            [3] = (0.55 * 495, 742 - 0.90 * 742, 0.90 * 495, 742 - 0.80 * 742),   // and a cropped page relative to its crop box (495 x 742)
        };
        foreach (var (n, box) in expected)
        {
            // our paths are the dark-blue stroked ones; the original page only has a black frame
            var ours = doc.GetPage(n).Paths.Where(p => p.IsStroked && p.StrokeColor is { } c && c.ToRGBValues().b > 0.3).ToList();
            ours.Count.ShouldBe(2, $"page {n}");
            foreach (var p in ours)
            {
                var r = p.GetBoundingRectangle()!.Value;
                r.Left.ShouldBeGreaterThanOrEqualTo(box.X0 - 0.5, $"page {n}"); r.Right.ShouldBeLessThanOrEqualTo(box.X1 + 0.5, $"page {n}");
                r.Bottom.ShouldBeGreaterThanOrEqualTo(box.Y0 - 0.5, $"page {n}"); r.Top.ShouldBeLessThanOrEqualTo(box.Y1 + 0.5, $"page {n}");
            }
        }
    }

    [Fact]
    public void Same_inputs_give_the_same_bytes()
    {
        var input = Input(Sig(1, "Krit W.", new SignatureField(1, 0.1, 0.1, 0.3, 0.1)));
        var a = FinalPdfBuilder.Build(TestPdfs.WithText("one", "two"), input);
        var b = FinalPdfBuilder.Build(TestPdfs.WithText("one", "two"), input);
        // TestPdfs.WithText itself has a random /ID, so build twice from the same source bytes instead
        var source = TestPdfs.WithText("one", "two");
        FinalPdfBuilder.Build(source, input).ShouldBe(FinalPdfBuilder.Build(source, input));
        FinalPdfBuilder.Build(source, input with { Title = "Other" }).ShouldNotBe(FinalPdfBuilder.Build(source, input));
        a.Length.ShouldBe(b.Length);
    }

    [Fact]
    public void Many_signatures_flow_onto_more_evidence_pages()
    {
        var sigs = Enumerable.Range(1, 14).Select(i => Sig(i, $"Signer {i}", null)).ToArray();
        var pdf = FinalPdfBuilder.Build(TestPdfs.WithText("only page"), Input(sigs));
        Keep("final-many.pdf", pdf);
        using var doc = PdfDocument.Open(pdf);
        doc.NumberOfPages.ShouldBeGreaterThan(2);
        var all = string.Concat(Enumerable.Range(2, doc.NumberOfPages - 1).Select(n => doc.GetPage(n).Text));
        for (var i = 1; i <= 14; i++) all.ShouldContain($"{i}. Signer {i}");
        all.ShouldContain("(continued)");
        doc.GetPage(doc.NumberOfPages).Text.ShouldContain("It does not prove handwriting");
    }

    [Fact]
    public void Odd_text_cannot_break_the_page()
    {
        var name = "名前 😀 \u0007 " + new string('ก', 300);
        var pdf = FinalPdfBuilder.Build(TestPdfs.WithText("p"), Input(Sig(1, name, null)) with { Title = new string('x', 2000) });
        using var doc = PdfDocument.Open(pdf);
        doc.GetPage(2).Text.ShouldContain("1. ??");                               // characters the font lacks become '?'
        doc.GetPage(2).Letters.Max(l => l.EndBaseLine.X).ShouldBeLessThan(560);   // long lines are cut, not run off the page
    }

    [Fact]
    public void Thai_tone_marks_after_an_upper_vowel_are_raised()
    {
        var layout = ThaiText.Split("ที่ปรึกษา เมื่อ น้ำ ผู้ ก็");
        layout.Base.ShouldBe("ทีปรึกษา เมือ นำ ผู้ ก็");                             // ผู้ and ก็ have no upper vowel under the mark: left alone
        layout.Raised.Select(r => r.Mark).ShouldBe(['\u0E48', '\u0E48', '\u0E49']);   // ที่, เมื่อ, น้ำ (before sara am)
        layout.Raised.Select(r => r.PrefixLength).ShouldBe([2, 12, 15]);
    }
}
