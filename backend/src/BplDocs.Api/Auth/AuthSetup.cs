using BplDocs.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;

namespace BplDocs.Api.Auth;

public static class AuthSetup
{
    public const string UserIdClaim = "bpl_uid";
    private const string ChallengeScheme = "BplChallenge";

    /// Dev login needs BOTH the Development environment and an explicit Auth:DevLogin:Enabled=true (second guard).
    public static bool DevLoginEnabled(IConfiguration config, IHostEnvironment env) =>
        env.IsDevelopment() && config.GetValue<bool>("Auth:DevLogin:Enabled");

    public static void AddBplAuthentication(this WebApplicationBuilder b)
    {
        var oidcSection = b.Configuration.GetSection("Auth:Oidc");
        var oidcConfigured = !string.IsNullOrWhiteSpace(oidcSection["Authority"]) && !string.IsNullOrWhiteSpace(oidcSection["ClientId"]) && !string.IsNullOrWhiteSpace(oidcSection["ClientSecret"]);
        if (DevLoginEnabled(b.Configuration, b.Environment))
        {
            b.Services.AddAuthentication(DevAuthenticationHandler.Scheme)
                .AddScheme<AuthenticationSchemeOptions, DevAuthenticationHandler>(DevAuthenticationHandler.Scheme, _ => { });
        }
        else if (!oidcConfigured && b.Environment.IsDevelopment())
        {
            // Development without dev login and without OIDC: the app starts, but nobody can sign in (every API call is 401).
            b.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o => o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = 401; return Task.CompletedTask; });
        }
        else
        {
            var oidc = oidcSection;
            if (!oidcConfigured)
                throw new InvalidOperationException("OIDC is not configured (Auth:Oidc:Authority/ClientId/ClientSecret). Refusing to start.");
            b.Services.AddAuthentication(o => { o.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme; o.DefaultChallengeScheme = ChallengeScheme; })
                // API callers are challenged with a plain 401 (cookie scheme) without contacting the identity provider;
                // browser navigation is sent to OIDC.
                .AddPolicyScheme(ChallengeScheme, null, o => o.ForwardDefaultSelector = ctx =>
                    ctx.Request.Path.StartsWithSegments("/api") ? CookieAuthenticationDefaults.AuthenticationScheme : OpenIdConnectDefaults.AuthenticationScheme)
                .AddCookie(o =>
                {
                    o.Events.OnRedirectToAccessDenied = ctx => { if (ctx.Request.Path.StartsWithSegments("/api")) ctx.Response.StatusCode = 403; else ctx.Response.Redirect(ctx.RedirectUri); return Task.CompletedTask; };
                    o.Cookie.HttpOnly = true; o.Cookie.SecurePolicy = CookieSecurePolicy.Always; o.Cookie.SameSite = SameSiteMode.Lax;
                    o.ExpireTimeSpan = TimeSpan.FromHours(8); o.SlidingExpiration = false;
                    o.Events.OnRedirectToLogin = ctx => { if (ctx.Request.Path.StartsWithSegments("/api")) ctx.Response.StatusCode = 401; else ctx.Response.Redirect(ctx.RedirectUri); return Task.CompletedTask; };
                })
                .AddOpenIdConnect(o =>
                {
                    o.Authority = oidc["Authority"]; o.ClientId = oidc["ClientId"]; o.ClientSecret = oidc["ClientSecret"];
                    o.ResponseType = "code"; o.UsePkce = true; o.SaveTokens = false;
                    o.MapInboundClaims = false;   // keep "iss"/"sub" as issued; identity is (issuer, subject), never email
                    o.Events.OnRemoteFailure = async ctx =>
                    {
                        // Unknown account or failed login: a plain 403, no exception details.
                        ctx.HandleResponse();
                        ctx.Response.StatusCode = 403;
                        await Results.Problem(statusCode: 403, type: "account_not_registered", title: "This account is not registered.").ExecuteAsync(ctx.HttpContext);
                    };
                    o.Events.OnTokenValidated = async ctx =>
                    {
                        var iss = FirstNonEmpty(ctx.SecurityToken?.Issuer, ctx.Principal?.FindFirst("iss")?.Value);
                        var sub = FirstNonEmpty(ctx.SecurityToken?.Subject, ctx.Principal?.FindFirst("sub")?.Value);
                        if (iss.Length == 0 || sub.Length == 0) { ctx.Fail("Token has no issuer or subject"); return; }
                        var db = ctx.HttpContext.RequestServices.GetRequiredService<BplDocsDbContext>();
                        var actor = await ActorLoader.LoadBySubjectAsync(db, iss, sub, ctx.HttpContext.RequestAborted);
                        if (actor is null) { ctx.Fail("Unknown account"); return; }          // no auto-link by email
                        ((System.Security.Claims.ClaimsIdentity)ctx.Principal!.Identity!).AddClaim(new(UserIdClaim, actor.UserId.ToString()));
                    };
                });
        }
        // Fail closed: any endpoint without explicit authorization metadata requires an authenticated user.
        // Anonymous endpoints must say so with AllowAnonymous().
        b.Services.AddAuthorization(o => o.FallbackPolicy = new Microsoft.AspNetCore.Authorization.AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
        // The antiforgery token is bound to the user identity: clients must re-fetch /api/v1/antiforgery after
        // login or after switching user, or mutations fail with 400 csrf.
        b.Services.AddAntiforgery(o =>
        {
            o.HeaderName = "X-XSRF-TOKEN"; o.Cookie.Name = "bpl_af"; o.Cookie.HttpOnly = true; o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.SecurePolicy = b.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        });
    }

    private static string FirstNonEmpty(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v)) ?? "";
}
