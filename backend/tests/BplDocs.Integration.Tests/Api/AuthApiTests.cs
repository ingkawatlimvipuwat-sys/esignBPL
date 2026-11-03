using System.Net;
using System.Net.Http.Json;
using BplDocs.Api.Auth;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Infrastructure.Seeding;
using BplDocs.Integration.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Configuration;
using Shouldly;

namespace BplDocs.Integration.Tests.Api;

public class AuthApiTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact] public async Task Anonymous_requests_are_rejected() =>
        (await api.CreateClient().GetAsync("/api/v1/me", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

    [Fact] public async Task Me_returns_capabilities_for_md()
    {
        var c = await api.ClientAsAsync("md");
        var me = await c.GetFromJsonAsync<MeDto>("/api/v1/me", Ct);
        me!.Capabilities.ShouldContain("ViewAllNoExclusions");
        me.DisplayName.ShouldBe("Prasert W. (MD)");
    }

    [Fact] public async Task Department_admin_me_lists_admin_and_member_departments()
    {
        var c = await api.ClientAsAsync("fin-admin");
        var me = await c.GetFromJsonAsync<MeDto>("/api/v1/me", Ct);
        me!.AdminDepartmentIds.Count.ShouldBe(1);
        me.MemberDepartmentIds.ShouldBe(me.AdminDepartmentIds);
        me.Capabilities.ShouldBeEmpty();
    }

    [Fact] public async Task Disabled_user_is_forbidden_with_account_inactive()
    {
        var c = await api.ClientAsAsync("disabled");
        foreach (var path in new[] { "/api/v1/me", "/api/v1/departments", "/api/v1/document-types" })
        {
            var r = await c.GetAsync(path, Ct);
            r.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            (await r.Content.ReadAsStringAsync(Ct)).ShouldContain("account_inactive");
        }
    }

    [Fact] public async Task Actor_is_reloaded_per_request()
    {
        var c = await api.ClientAsAsync("employee");
        (await c.GetAsync("/api/v1/me", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        await using var db = BplDocsDbContext.Create(api.ConnectionString);
        await db.Users.Where(u => u.Subject == "employee").ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, false), Ct);
        (await db.Users.Where(u => u.Subject == "employee").Select(u => u.IsActive).SingleAsync(Ct)).ShouldBeFalse();
        try { (await c.GetAsync("/api/v1/me", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden); }
        finally { await db.Users.Where(u => u.Subject == "employee").ExecuteUpdateAsync(s => s.SetProperty(u => u.IsActive, true), Ct); }
    }

    [Fact] public async Task Dev_login_rejects_unknown_user()
    {
        var r = await api.CreateClient().PostAsJsonAsync("/api/v1/dev/login", new { userId = Guid.NewGuid() }, Ct);
        r.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        r.Headers.Contains("Set-Cookie").ShouldBeFalse();
    }

    [Fact] public async Task Dev_login_cookie_is_httponly_and_samesite_lax()
    {
        var client = api.CreateClient();
        var users = await client.GetFromJsonAsync<List<ApiFactory.DevUser>>("/api/v1/dev/users", Ct);
        var r = await client.PostAsJsonAsync("/api/v1/dev/login", new { userId = users!.Single(u => u.Key == "md").Id }, Ct);
        r.StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var cookie = r.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("bpl_dev_user="));
        cookie.ShouldContain("httponly", Case.Insensitive);
        cookie.ShouldContain("samesite=lax", Case.Insensitive);
    }

    [Fact] public async Task Antiforgery_cookie_is_httponly_and_token_is_in_body()
    {
        var r = await api.CreateClient().GetAsync("/api/v1/antiforgery", Ct);
        r.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("bpl_af=")).ShouldContain("httponly", Case.Insensitive);
        (await r.Content.ReadFromJsonAsync<ApiFactory.Antiforgery>(Ct))!.Token.ShouldNotBeNullOrEmpty();
    }

    [Fact] public async Task Api_responses_are_not_cacheable()
    {
        var c = await api.ClientAsAsync("md");
        (await c.GetAsync("/api/v1/me", Ct)).Headers.CacheControl!.NoStore.ShouldBeTrue();
    }

    [Fact] public async Task Lookups_return_seeded_departments_and_types()
    {
        var c = await api.ClientAsAsync("employee");
        var depts = await c.GetFromJsonAsync<List<Lookup>>("/api/v1/departments", Ct);
        depts!.Select(d => d.Code).ShouldBe(["ADM", "FIN", "HR", "LEG"]);
        var types = await c.GetFromJsonAsync<List<TypeLookup>>("/api/v1/document-types", Ct);
        types!.Select(t => t.Key).ShouldBe(["contract", "memo", "policy", "report-audit", "report-monthly"]);
        types!.ShouldAllBe(t => t.NameEn != "" && t.NameTh != "");
    }

    [Fact] public async Task Synthetic_seed_is_idempotent_and_shaped_as_specified()
    {
        await using var db = BplDocsDbContext.Create(api.ConnectionString);
        await SyntheticData.EnsureAsync(db, Ct);
        await SyntheticData.EnsureAsync(db, Ct);
        (await db.Users.CountAsync(u => u.Issuer == "dev", Ct)).ShouldBe(12);
        (await db.Memberships.CountAsync(Ct)).ShouldBe(12);
        (await db.Roles.CountAsync(Ct)).ShouldBe(6);
        (await db.Departments.CountAsync(Ct)).ShouldBe(4);

        var roles = await db.Roles.ToDictionaryAsync(r => r.Key, Ct);
        roles["md"].IsRestricted.ShouldBeTrue();
        roles.Where(r => r.Key != "md").ShouldAllBe(r => !r.Value.IsRestricted);
        foreach (var key in new[] { "md", "vp", "vp-excluded", "records", "tech" })
        {
            var u = await db.Users.SingleAsync(x => x.Subject == key, Ct);
            (await db.Memberships.SingleAsync(m => m.UserId == u.Id, Ct)).DepartmentId.ShouldBeNull();
        }
        var group = await db.Groups.SingleAsync(g => g.Name == "Internal audit", Ct);
        var members = await db.GroupMembers.Where(m => m.GroupId == group.Id).Select(m => m.UserId).ToListAsync(Ct);
        members.ShouldBe([(await db.Users.SingleAsync(u => u.Subject == "auditor", Ct)).Id]);
        (await db.Users.SingleAsync(u => u.Subject == "disabled", Ct)).IsActive.ShouldBeFalse();
        (await db.DocumentTypes.Where(t => t.ElectronicSigningEligible).Select(t => t.Key).OrderBy(k => k).ToListAsync(Ct))
            .ShouldBe(["memo", "report-monthly"]);
    }

    [Fact]
    public async Task Mutations_without_csrf_header_are_rejected()
    {
        var c = await api.ClientAsAsync("fin-admin");
        c.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        var r = await c.PostAsJsonAsync("/api/v1/saved-views", new { name = "x", query = new { } }, Ct);
        r.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    /// Registers a test-only secured POST/GET endpoint with the same filters as the real secured group.
    [Fact] public async Task Csrf_filter_rejects_mutations_without_token()
    {
        using var f = api.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddTransient<IStartupFilter, TestEndpointStartup>()));
        var client = f.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var users = await client.GetFromJsonAsync<List<ApiFactory.DevUser>>("/api/v1/dev/users", Ct);
        (await client.PostAsJsonAsync("/api/v1/dev/login", new { userId = users!.Single(u => u.Key == "md").Id }, Ct)).EnsureSuccessStatusCode();
        var token = (await client.GetFromJsonAsync<ApiFactory.Antiforgery>("/api/v1/antiforgery", Ct))!.Token;

        (await client.GetAsync("/api/v1/test/csrf", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var noToken = await client.PostAsync("/api/v1/test/csrf", null, Ct);
        noToken.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await noToken.Content.ReadAsStringAsync(Ct)).ShouldContain("csrf");

        var bad = new HttpRequestMessage(HttpMethod.Post, "/api/v1/test/csrf");
        bad.Headers.Add("X-XSRF-TOKEN", "not-a-token");
        (await client.SendAsync(bad, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var good = new HttpRequestMessage(HttpMethod.Post, "/api/v1/test/csrf");
        good.Headers.Add("X-XSRF-TOKEN", token);
        (await client.SendAsync(good, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    [Fact] public async Task Endpoint_without_authorization_metadata_requires_authentication()
    {
        using var f = api.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddTransient<IStartupFilter, TestEndpointStartup>()));
        (await f.CreateClient().GetAsync("/api/v1/test/bare", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await f.CreateClient().GetAsync("/healthz", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact] public async Task Multipart_post_needs_csrf_token()
    {
        using var f = api.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddTransient<IStartupFilter, TestEndpointStartup>()));
        var client = f.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var users = await client.GetFromJsonAsync<List<ApiFactory.DevUser>>("/api/v1/dev/users", Ct);
        (await client.PostAsJsonAsync("/api/v1/dev/login", new { userId = users!.Single(u => u.Key == "md").Id }, Ct)).EnsureSuccessStatusCode();
        var token = (await client.GetFromJsonAsync<ApiFactory.Antiforgery>("/api/v1/antiforgery", Ct))!.Token;
        static MultipartFormDataContent Body() => new() { { new ByteArrayContent([1, 2, 3]), "file", "a.pdf" } };

        (await client.PostAsync("/api/v1/test/upload", Body(), Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var ok = new HttpRequestMessage(HttpMethod.Post, "/api/v1/test/upload") { Content = Body() };
        ok.Headers.Add("X-XSRF-TOKEN", token);
        (await client.SendAsync(ok, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact] public void Production_without_oidc_config_fails_to_start()
    {
        using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.UseEnvironment("Production").UseSetting("ConnectionStrings:Main", api.ConnectionString)
             .UseSetting("Storage:Root", Path.Combine(Path.GetTempPath(), "bpldocs-prod-check")));
        Should.Throw<Exception>(() => f.CreateClient()).Message.ShouldContain("OIDC");
    }

    [Fact] public async Task Dev_endpoints_do_not_exist_outside_development()
    {
        using var f = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.UseEnvironment("Production").UseSetting("ConnectionStrings:Main", api.ConnectionString)
             .UseSetting("Storage:Root", Path.Combine(Path.GetTempPath(), "bpldocs-prod-check"))
             .UseSetting("Seed:Synthetic", "true")
             .UseSetting("Auth:Oidc:Authority", "https://idp.invalid/").UseSetting("Auth:Oidc:ClientId", "fake")
             .UseSetting("Auth:Oidc:ClientSecret", "fake"));
        var client = f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        (await client.GetAsync("/api/v1/dev/users", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await client.PostAsJsonAsync("/api/v1/dev/login", new { userId = Guid.NewGuid() }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        // A dev cookie confers nothing outside Development.
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
        req.Headers.Add("Cookie", $"bpl_dev_user={Guid.NewGuid()}");
        (await client.SendAsync(req, Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact] public async Task Development_without_devlogin_flag_has_no_dev_endpoints_and_ignores_dev_cookie()
    {
        using var f = api.WithWebHostBuilder(b => b.UseSetting("Auth:DevLogin:Enabled", "false"));
        var client = f.CreateClient();
        (await client.GetAsync("/api/v1/dev/users", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await client.PostAsJsonAsync("/api/v1/dev/login", new { userId = Guid.NewGuid() }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        await using var db = BplDocsDbContext.Create(api.ConnectionString);
        var md = await db.Users.Where(u => u.Subject == "md").Select(u => u.Id).SingleAsync(Ct);
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/v1/me");
        req.Headers.Add("Cookie", $"bpl_dev_user={md}");
        (await client.SendAsync(req, Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("::1", true)]
    [InlineData("::ffff:127.0.0.1", true)]
    [InlineData("10.1.2.3", false)]
    [InlineData("203.0.113.9", false)]
    [InlineData("2001:db8::1", false)]
    public async Task Dev_authentication_handler_accepts_only_loopback_callers(string ip, bool allowed)
    {
        var uid = Guid.NewGuid();
        var result = await AuthenticateDevAsync(System.Net.IPAddress.Parse(ip), uid, allowNull: false);
        result.Succeeded.ShouldBe(allowed);
    }

    [Fact] public async Task Dev_authentication_handler_treats_missing_remote_ip_as_rejected_unless_explicitly_allowed()
    {
        (await AuthenticateDevAsync(null, Guid.NewGuid(), allowNull: false)).Succeeded.ShouldBeFalse();
        (await AuthenticateDevAsync(null, Guid.NewGuid(), allowNull: true)).Succeeded.ShouldBeTrue();
    }

    private static async Task<Microsoft.AspNetCore.Authentication.AuthenticateResult> AuthenticateDevAsync(System.Net.IPAddress? ip, Guid userId, bool allowNull)
    {
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Auth:DevLogin:AllowNullRemoteIp"] = allowNull.ToString() }).Build();
        var ctx = new DefaultHttpContext();
        ctx.Connection.RemoteIpAddress = ip;
        ctx.Request.Headers.Cookie = $"{DevAuthenticationHandler.Cookie}={userId}";
        var options = new TestOptionsMonitor();
        var handler = new DevAuthenticationHandler(options, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, System.Text.Encodings.Web.UrlEncoder.Default, config);
        await handler.InitializeAsync(new Microsoft.AspNetCore.Authentication.AuthenticationScheme(DevAuthenticationHandler.Scheme, null, typeof(DevAuthenticationHandler)), ctx);
        return await handler.AuthenticateAsync();
    }

    private sealed class TestOptionsMonitor : Microsoft.Extensions.Options.IOptionsMonitor<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions>
    {
        public Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions CurrentValue { get; } = new();
        public Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, string?> listener) => null;
    }

    private sealed class TestEndpointStartup : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.UseRouting();
            next(app);
            app.UseEndpoints(e =>
            {
                var g = e.MapGroup("/api/v1/test").RequireAuthorization().AddEndpointFilter<RequireActiveActorFilter>().AddEndpointFilter<CsrfFilter>();
                g.DisableAntiforgery();
                g.MapPost("/upload", (IFormFile file) => Results.Ok(new { file.Length }));
                // Deliberately NOT on a secured group: only the fallback policy protects it.
                e.MapGet("/api/v1/test/bare", () => Results.Ok());
                g.MapGet("/csrf", () => Results.Ok());
                g.MapPost("/csrf", () => Results.NoContent());
            });
        };
    }

    public sealed record MeDto(Guid Id, string DisplayName, List<string> Capabilities, List<Guid> AdminDepartmentIds, List<Guid> MemberDepartmentIds);
    public sealed record Lookup(Guid Id, string Code, string NameEn, string NameTh);
    public sealed record TypeLookup(Guid Id, string Key, string NameEn, string NameTh);
}
