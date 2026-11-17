using System.Net;
using System.Net.Http.Json;
using BplDocs.Api.Endpoints;
using BplDocs.Integration.Tests.Infrastructure;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Shouldly;

namespace BplDocs.Integration.Tests.Api;

public class SessionApiTests(ApiFactory api) : IClassFixture<ApiFactory>, IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _webRoot = Path.Combine(Path.GetTempPath(), "bpldocs-www-" + Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData(null, "/")]
    [InlineData("", "/")]
    [InlineData("/register", "/register")]
    [InlineData("/documents/123?tab=activity", "/documents/123?tab=activity")]
    [InlineData("//evil.example", "/")]
    [InlineData("/\\evil.example", "/")]
    [InlineData("https://evil.example/", "/")]
    [InlineData("http://evil.example", "/")]
    [InlineData("javascript:alert(1)", "/")]
    [InlineData("register", "/")]
    [InlineData("/ok\r\nSet-Cookie: x=y", "/")]
    public void Return_url_is_local_only(string? input, string expected) => SessionEndpoints.SafeReturnUrl(input).ShouldBe(expected);

    [Fact] public async Task Login_in_development_redirects_home_without_contacting_an_idp()
    {
        var client = api.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var r = await client.GetAsync("/auth/login?returnUrl=/register", Ct);
        r.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        r.Headers.Location!.OriginalString.ShouldBe("/");
    }

    [Fact] public async Task Logout_needs_csrf_and_ends_the_session()
    {
        var c = await api.ClientAsAsync("md");
        (await c.GetAsync("/api/v1/me", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var token = c.DefaultRequestHeaders.GetValues("X-XSRF-TOKEN").Single();
        c.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        (await c.PostAsync("/api/v1/auth/logout", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await c.GetAsync("/api/v1/me", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);   // still signed in

        c.DefaultRequestHeaders.Add("X-XSRF-TOKEN", token);
        var r = await c.PostAsync("/api/v1/auth/logout", null, Ct);
        r.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        r.Headers.GetValues("Set-Cookie").ShouldContain(x => x.StartsWith("bpl_dev_user=;"));
        (await c.GetAsync("/api/v1/me", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact] public async Task Logout_requires_authentication()
    {
        var r = await api.CreateClient().PostAsync("/api/v1/auth/logout", null, Ct);
        r.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    private WebApplicationFactory<Program> Production(RecordingStateFormat? state = null)
    {
        Directory.CreateDirectory(_webRoot);
        File.WriteAllText(Path.Combine(_webRoot, "index.html"), "<!doctype html><title>BPL</title><div id=root></div>");
        return new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseEnvironment("Production").UseSetting("ConnectionStrings:Main", api.ConnectionString)
             .UseSetting("Storage:Root", Path.Combine(Path.GetTempPath(), "bpldocs-prod-check"))
             .UseSetting("Auth:Oidc:Authority", "https://idp.invalid/").UseSetting("Auth:Oidc:ClientId", "fake").UseSetting("Auth:Oidc:ClientSecret", "fake")
             .UseSetting(WebHostDefaults.WebRootKey, _webRoot);
            b.ConfigureServices(s => s.PostConfigure<OpenIdConnectOptions>(OpenIdConnectDefaults.AuthenticationScheme, o =>
            {
                var config = new OpenIdConnectConfiguration { AuthorizationEndpoint = "https://idp.invalid/authorize", Issuer = "https://idp.invalid/" };
                o.Configuration = config;
                o.ConfigurationManager = new Microsoft.IdentityModel.Protocols.StaticConfigurationManager<OpenIdConnectConfiguration>(config);
                if (state is not null) o.StateDataFormat = state;
            }));
        });
    }

    [Fact] public async Task Spa_fallback_serves_index_for_client_routes_with_security_headers_but_not_for_unknown_api_paths()
    {
        using var f = Production();
        var client = f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var page = await client.GetAsync("/register", Ct);
        page.StatusCode.ShouldBe(HttpStatusCode.OK);
        page.Content.Headers.ContentType!.MediaType.ShouldBe("text/html");
        (await page.Content.ReadAsStringAsync(Ct)).ShouldContain("id=root");
        var csp = page.Headers.GetValues("Content-Security-Policy").Single();
        csp.ShouldBe("default-src 'self'; img-src 'self' data:; style-src 'self'; object-src 'self'; worker-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'");
        page.Headers.GetValues("X-Frame-Options").Single().ShouldBe("DENY");
        page.Headers.GetValues("Referrer-Policy").Single().ShouldBe("no-referrer");

        var root = await client.GetAsync("/", Ct);
        root.StatusCode.ShouldBe(HttpStatusCode.OK);
        root.Headers.Contains("Content-Security-Policy").ShouldBeTrue();

        var unknown = await client.GetAsync("/api/v1/unknown", Ct);
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        unknown.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        (await unknown.Content.ReadAsStringAsync(Ct)).ShouldNotContain("id=root");
        var other = await client.GetAsync("/api/other", Ct);   // not under /api/v1: never answered with the SPA shell
        other.StatusCode.ShouldBeOneOf(HttpStatusCode.NotFound, HttpStatusCode.Unauthorized);
        (await other.Content.ReadAsStringAsync(Ct)).ShouldNotContain("id=root");
        (await client.GetAsync("/healthz", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("/documents/abc", "/documents/abc")]
    [InlineData("//evil.example", "/")]
    [InlineData("https://evil.example", "/")]
    public async Task Login_challenges_oidc_with_a_local_only_return_url(string returnUrl, string expectedRedirect)
    {
        var state = new RecordingStateFormat();
        using var f = Production(state);
        var client = f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        var r = await client.GetAsync("/auth/login?returnUrl=" + Uri.EscapeDataString(returnUrl), Ct);
        r.StatusCode.ShouldBe(HttpStatusCode.Redirect);
        r.Headers.Location!.Host.ShouldBe("idp.invalid");
        state.Last!.RedirectUri.ShouldBe(expectedRedirect);
    }

    private sealed class RecordingStateFormat : ISecureDataFormat<AuthenticationProperties>
    {
        public AuthenticationProperties? Last { get; private set; }
        public string Protect(AuthenticationProperties data) { Last = data; return "state"; }
        public string Protect(AuthenticationProperties data, string? purpose) => Protect(data);
        public AuthenticationProperties? Unprotect(string? protectedText) => Last;
        public AuthenticationProperties? Unprotect(string? protectedText, string? purpose) => Last;
    }

    public void Dispose() { if (Directory.Exists(_webRoot)) Directory.Delete(_webRoot, true); }
}
