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

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!LoopbackGuard.IsAllowed(Context, config))
            return Task.FromResult(AuthenticateResult.NoResult());
        if (!Request.Cookies.TryGetValue(Cookie, out var raw) || !Guid.TryParse(raw, out var userId))
            return Task.FromResult(AuthenticateResult.NoResult());
        var identity = new ClaimsIdentity([new Claim(AuthSetup.UserIdClaim, userId.ToString())], Scheme);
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
