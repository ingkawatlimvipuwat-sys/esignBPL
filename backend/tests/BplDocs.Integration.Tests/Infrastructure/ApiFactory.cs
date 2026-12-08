using BplDocs.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using System.Net.Http.Json;

namespace BplDocs.Integration.Tests.Infrastructure;

public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private readonly PostgresDatabase _db = new();
    public string StorageRoot { get; } = Path.Combine(Path.GetTempPath(), "bpldocs-api-" + Guid.NewGuid().ToString("N"));
    public string ConnectionString => _db.ConnectionString;
    /// Overrides Uploads:MaxBytes (tests of size limits).
    public long? MaxUploadBytes { get; init; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        // UseSetting (not ConfigureAppConfiguration): Program.cs reads configuration eagerly at startup, so only
        // host settings reliably override appsettings.Development.json (which points at the developer database).
        builder.UseSetting("ConnectionStrings:Main", _db.ConnectionString);
        builder.UseSetting("Storage:Root", StorageRoot);
        builder.UseSetting("Seed:Synthetic", "true");
        builder.UseSetting("Auth:DevLogin:Enabled", "true");
        builder.UseSetting("Finalisation:WorkerEnabled", "false");       // tests run FinalisationService themselves, so states are predictable
        builder.UseSetting("Auth:DevLogin:AllowNullRemoteIp", "true");   // in-memory TestServer requests have no remote address
        if (MaxUploadBytes is { } max) builder.UseSetting("Uploads:MaxBytes", max.ToString());
    }

    public async ValueTask InitializeAsync() => await _db.InitializeAsync();
    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _db.DisposeAsync();
        if (Directory.Exists(StorageRoot)) Directory.Delete(StorageRoot, true);
    }

    /// Returns a client logged in as the synthetic user with the given key, with CSRF header set.
    public async Task<HttpClient> ClientAsAsync(string userKey)
    {
        var ct = TestContext.Current.CancellationToken;
        var client = CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var users = await client.GetFromJsonAsync<List<DevUser>>("/api/v1/dev/users", ct);
        var user = users!.Single(u => u.Key == userKey);
        (await client.PostAsJsonAsync("/api/v1/dev/login", new { userId = user.Id }, ct)).EnsureSuccessStatusCode();
        var anti = await client.GetFromJsonAsync<Antiforgery>("/api/v1/antiforgery", ct);
        client.DefaultRequestHeaders.Add("X-XSRF-TOKEN", anti!.Token);
        return client;
    }

    public sealed record DevUser(Guid Id, string Key, string DisplayName, string RoleSummary);
    public sealed record Antiforgery(string Token);
}
