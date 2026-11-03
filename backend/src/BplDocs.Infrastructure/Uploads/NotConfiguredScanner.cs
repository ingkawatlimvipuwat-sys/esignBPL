namespace BplDocs.Infrastructure.Uploads;

/// Default outside Development: rejects everything until a real scanner is configured (fail closed).
public sealed class NotConfiguredScanner : IMalwareScanner
{
    public Task<ScanResult> ScanAsync(Stream content, CancellationToken ct) =>
        Task.FromResult(new ScanResult(false, "not-configured", "No malware scanner configured"));
}
