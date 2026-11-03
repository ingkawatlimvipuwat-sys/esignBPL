using System.Text;

namespace BplDocs.Infrastructure.Uploads;

/// DEVELOPMENT ONLY: detects the EICAR test signature so the rejection path is testable. Not a malware scanner.
public sealed class DevSignatureScanner : IMalwareScanner
{
    private static readonly byte[] Eicar = Encoding.ASCII.GetBytes("EICAR-STANDARD-ANTIVIRUS-TEST-FILE");
    public async Task<ScanResult> ScanAsync(Stream content, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        await content.CopyToAsync(ms, ct);
        return ms.ToArray().AsSpan().IndexOf(Eicar) >= 0
            ? new ScanResult(false, "dev-signature", "EICAR test signature")
            : new ScanResult(true, "dev-signature", null);
    }
}
