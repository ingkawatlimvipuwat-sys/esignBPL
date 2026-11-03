using BplDocs.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;

namespace BplDocs.Api.Auth;

public static class AuthSetup
{
    public const string UserIdClaim = "bpl_uid";
    private const string ChallengeScheme = "BplChallenge";

    public static void AddBplAuthentication(this WebApplicationBuilder b)
    {
        if (b.Environment.IsDevelopment())
        {
            b.Services.AddAuthentication(DevAuthenticationHandler.Scheme)
                .AddScheme<AuthenticationSchemeOptions, DevAuthenticationHandler>(DevAuthenticationHandler.Scheme, _ => { });
        }
        else
        {
            var oidc = b.Configuration.GetSection("Auth:Oidc");
            if (string.IsNullOrWhiteSpace(oidc["Authority"]) || string.IsNullOrWhiteSpace(oidc["ClientId"]) || string.IsNullOrWhiteSpace(oidc["ClientSecret"]))
                throw new InvalidOperationException("OIDC is not configured (Auth:Oidc:Authority/ClientId/ClientSecret). Refusing to start.");
            b.Services.AddAuthentication(o => { o.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme; o.DefaultChallengeScheme = ChallengeScheme; })
                // API callers are challenged with a plain 401 (cookie scheme) without contacting the identity provider;
                // browser navigation is sent to OIDC.
                .AddPolicyScheme(ChallengeScheme, null, o => o.ForwardDefaultSelector = ctx =>
                    ctx.Request.Path.StartsWithSegments("/api") ? CookieAuthenticationDefaults.AuthenticationScheme : OpenIdConnectDefaults.AuthenticationScheme)
                .AddCookie(o =>
                {
                    o.Cookie.HttpOnly = true; o.Cookie.SecurePolicy = CookieSecurePolicy.Always; o.Cookie.SameSite = SameSiteMode.Lax;
                    o.ExpireTimeSpan = TimeSpan.FromHours(8); o.SlidingExpiration = false;
                    o.Events.OnRedirectToLogin = ctx => { if (ctx.Request.Path.StartsWithSegments("/api")) ctx.Response.StatusCode = 401; else ctx.Response.Redirect(ctx.RedirectUri); return Task.CompletedTask; };
                })
                .AddOpenIdConnect(o =>
                {
                    o.Authority = oidc["Authority"]; o.ClientId = oidc["ClientId"]; o.ClientSecret = oidc["ClientSecret"];
                    o.ResponseType = "code"; o.UsePkce = true; o.SaveTokens = false;
                    o.Events.OnTokenValidated = async ctx =>
                    {
                        var iss = ctx.Principal!.FindFirst("iss")?.Value ?? ""; var sub = ctx.Principal.FindFirst("sub")?.Value ?? "";
                        var db = ctx.HttpContext.RequestServices.GetRequiredService<BplDocsDbContext>();
                        var actor = await ActorLoader.LoadBySubjectAsync(db, iss, sub, ctx.HttpContext.RequestAborted);
                        if (actor is null) { ctx.Fail("Unknown account"); return; }          // no auto-link by email
                        ((System.Security.Claims.ClaimsIdentity)ctx.Principal.Identity!).AddClaim(new(UserIdClaim, actor.UserId.ToString()));
                    };
                });
        }
        b.Services.AddAuthorization();
        b.Services.AddAntiforgery(o =>
        {
            o.HeaderName = "X-XSRF-TOKEN"; o.Cookie.Name = "bpl_af"; o.Cookie.HttpOnly = true; o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.SecurePolicy = b.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
        });
    }
}
