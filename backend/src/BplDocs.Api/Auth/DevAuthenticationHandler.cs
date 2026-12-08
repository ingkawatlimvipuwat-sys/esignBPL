using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace BplDocs.Api.Auth;

/// DEVELOPMENT ONLY. Registered solely when IsDevelopment() AND Auth:DevLogin:Enabled=true; serves loopback callers only.
public sealed class DevAuthenticationHandler(IOptionsMonitor<AuthenticationSchemeOptions> o, ILoggerFactory l, UrlEncoder e, IConfiguration config)
    : AuthenticationHandler<AuthenticationSchemeOptions>(o, l, e)
{
    public new const string Scheme = "Dev";
    public const string Cookie = "bpl_dev_user";
    public const string ReauthCookie = "bpl_dev_reauth";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!LoopbackGuard.IsAllowed(Context, config))
            return Task.FromResult(AuthenticateResult.NoResult());
        if (!Request.Cookies.TryGetValue(Cookie, out var raw) || !Guid.TryParse(raw, out var userId))
            return Task.FromResult(AuthenticateResult.NoResult());
        // NameIdentifier keeps the antiforgery token tied to the user only, so adding auth_time below does not invalidate it.
        var identity = new ClaimsIdentity([new Claim(AuthSetup.UserIdClaim, userId.ToString()), new Claim(ClaimTypes.NameIdentifier, userId.ToString())], Scheme);
        // Simulated identity confirmation (POST /dev/reauth): "<user id>:<unix seconds>", valid only for the same user.
        if (Request.Cookies.TryGetValue(ReauthCookie, out var reauth) && reauth.Split(':') is [var who, var when] && who == userId.ToString() && long.TryParse(when, out _))
            identity.AddClaim(new Claim(SigningAuth.AuthTimeClaim, when));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme)));
    }
}

/// Dev login is for the local machine only: the caller's socket address must be loopback. A null address (in-memory
/// TestServer) is accepted only when Auth:DevLogin:AllowNullRemoteIp=true, which only the test host sets.
public static class LoopbackGuard
{
    public static bool IsAllowed(HttpContext ctx, IConfiguration config)
    {
        var ip = ctx.Connection.RemoteIpAddress;
        if (ip is null) return config.GetValue<bool>("Auth:DevLogin:AllowNullRemoteIp");
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        return System.Net.IPAddress.IsLoopback(ip);
    }
}
