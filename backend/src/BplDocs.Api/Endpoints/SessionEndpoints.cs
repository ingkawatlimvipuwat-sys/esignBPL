using BplDocs.Api.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;

namespace BplDocs.Api.Endpoints;

/// Browser sign-in entry point and API sign-out.
public static class SessionEndpoints
{
    /// Only same-origin absolute paths are accepted as a post-login target; anything else becomes "/".
    public static string SafeReturnUrl(string? returnUrl)
    {
        if (string.IsNullOrEmpty(returnUrl) || returnUrl.Length > 2048) return "/";
        if (returnUrl[0] != '/') return "/";
        if (returnUrl.Length > 1 && (returnUrl[1] == '/' || returnUrl[1] == '\\')) return "/";
        if (returnUrl.Any(ch => ch == '\\' || char.IsControl(ch))) return "/";
        return returnUrl;
    }

    /// GET /auth/login (outside /api): sends the browser to the identity provider, or home in Development.
    public static void MapLoginEndpoint(this WebApplication app)
    {
        var devSignIn = app.Environment.IsDevelopment();
        app.MapGet("/auth/login", (string? returnUrl) =>
            devSignIn
                // Development users are picked with the switcher, never through an identity provider.
                ? Results.Redirect("/")
                : Results.Challenge(new AuthenticationProperties { RedirectUri = SafeReturnUrl(returnUrl) }, [OpenIdConnectDefaults.AuthenticationScheme]))
            .AllowAnonymous();

        // Identity confirmation before signing [IT1]: asks the identity provider to authenticate the person again
        // (OIDC max_age), which renews the session with a fresh auth_time. Development uses POST /api/v1/dev/reauth.
        var maxAge = SigningAuth.MaxAgeSeconds(app.Configuration);
        app.MapGet("/auth/reauth", (string? returnUrl) =>
        {
            if (devSignIn) return Results.Redirect(SafeReturnUrl(returnUrl));
            var props = new AuthenticationProperties { RedirectUri = SafeReturnUrl(returnUrl) };
            props.SetParameter(Microsoft.IdentityModel.Protocols.OpenIdConnect.OpenIdConnectParameterNames.MaxAge, (TimeSpan?)TimeSpan.FromSeconds(maxAge));
            return Results.Challenge(props, [OpenIdConnectDefaults.AuthenticationScheme]);
        }).AllowAnonymous();
    }

    /// POST /api/v1/auth/logout on the secured group: CSRF-checked, ends the session cookie.
    public static void MapLogoutEndpoint(this RouteGroupBuilder g)
    {
        g.MapPost("/auth/logout", async (HttpContext c, IConfiguration config, IHostEnvironment env) =>
        {
            if (env.IsDevelopment())
                c.Response.Cookies.Delete(DevAuthenticationHandler.Cookie, new CookieOptions { Path = "/", HttpOnly = true, SameSite = SameSiteMode.Lax });
            if (!AuthSetup.DevLoginEnabled(config, env))   // the cookie scheme is registered only when dev login is off
                await c.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.NoContent();
        });
    }
}
