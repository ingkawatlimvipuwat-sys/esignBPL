using BplDocs.Infrastructure.Uploads;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;

namespace BplDocs.Integration.Tests.Uploads;

public class PdfInspectorTests
{
    private static readonly PdfInspector Inspector = new(maxBytes: 5 * 1024 * 1024);

    [Fact] public void Accepts_valid_pdf_and_counts_pages()
    {
        var r = Inspector.Inspect(TestPdfs.WithText("one", "two"));
        r.Accepted.ShouldBeTrue(); r.PageCount.ShouldBe(2); r.HasExtractableText.ShouldBeTrue();
    }
    [Fact] public void Flags_image_only_pdf_as_no_text() => Inspector.Inspect(TestPdfs.ImageOnly()).HasExtractableText.ShouldBeFalse();
    [Fact] public void Rejects_non_pdf() => Inspector.Inspect(TestPdfs.NotAPdf).Reason.ShouldBe("not_pdf");
    [Fact] public void Rejects_active_content() => Inspector.Inspect(TestPdfs.WithJavaScript()).Reason.ShouldBe("active_content");
    [Fact] public void Rejects_hex_escaped_javascript_name() => Inspector.Inspect(TestPdfs.WithCatalogEntry("/X /J#61vaScript")).Reason.ShouldBe("active_content");
    [Fact] public void Rejects_additional_actions_key_found_only_structurally() => Inspector.Inspect(TestPdfs.WithCatalogEntry("/AA << >>")).Reason.ShouldBe("active_content");
    [Fact] public void Rejects_hex_escaped_launch_in_nested_dictionary() => Inspector.Inspect(TestPdfs.WithCatalogEntry("/X [ << /S /L#61unch >> ]")).Reason.ShouldBe("active_content");
    [Fact] public void Rejects_truncated_pdf_as_malformed() => Inspector.Inspect(TestPdfs.Truncated()).Reason.ShouldBe("malformed");
    [Fact] public void Rejects_garbage_after_header_as_malformed() => Inspector.Inspect(TestPdfs.GarbageAfterHeader()).Reason.ShouldBe("malformed");
    [Fact] public void Rejects_encrypted_pdf() => Inspector.Inspect(TestPdfs.WithEncryptEntry()).Reason.ShouldBe("encrypted");
    [Fact] public void Rejects_oversized() => new PdfInspector(maxBytes: 10).Inspect(TestPdfs.WithText("x")).Reason.ShouldBe("too_large");

    [Fact] public async Task Dev_scanner_flags_eicar()
    {
        var s = new DevSignatureScanner();
        (await s.ScanAsync(new MemoryStream(TestPdfs.Eicar), TestContext.Current.CancellationToken)).Clean.ShouldBeFalse();
        (await s.ScanAsync(new MemoryStream(TestPdfs.WithText("ok")), TestContext.Current.CancellationToken)).Clean.ShouldBeTrue();
    }
    [Fact] public async Task Not_configured_scanner_fails_closed() =>
        (await new NotConfiguredScanner().ScanAsync(new MemoryStream([1]), TestContext.Current.CancellationToken)).Clean.ShouldBeFalse();
}
