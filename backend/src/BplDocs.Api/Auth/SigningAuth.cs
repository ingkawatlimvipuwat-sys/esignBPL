using System.Globalization;
using System.Security.Claims;

namespace BplDocs.Api.Auth;

/// Identity confirmation for signing [IT1]: the server accepts a signature only when the person authenticated again a
/// short while ago. The time comes from the `auth_time` claim: set by the company identity provider in production
/// (requested with OIDC `max_age`), simulated by POST /api/v1/dev/reauth in Development. Not yet tested with a real
/// identity provider or MFA.
public static class SigningAuth
{
    public const string AuthTimeClaim = "auth_time";
    public const int DefaultMaxAgeSeconds = 300, AllowedClockSkewSeconds = 60;

    public static int MaxAgeSeconds(IConfiguration config) => Math.Clamp(config.GetValue("Signing:ReauthMaxAgeSeconds", DefaultMaxAgeSeconds), 30, 3600);

    /// The confirmation time and how it was obtained, or null when there is none, it is too old, or it lies in the future.
    public static (DateTimeOffset AuthTime, string Method)? Fresh(ClaimsPrincipal user, DateTimeOffset now, int maxAgeSeconds)
    {
        if (!long.TryParse(user.FindFirst(AuthTimeClaim)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)) return null;
        DateTimeOffset at;
        try { at = DateTimeOffset.FromUnixTimeSeconds(seconds); } catch (ArgumentOutOfRangeException) { return null; }
        if (at > now.AddSeconds(AllowedClockSkewSeconds) || now - at > TimeSpan.FromSeconds(maxAgeSeconds)) return null;
        var dev = user.Identity?.AuthenticationType == DevAuthenticationHandler.Scheme;
        var amr = string.Join(",", user.FindAll("amr").Select(c => c.Value).Where(v => v.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-')).Order());
        var method = dev ? "dev" : amr.Length > 0 ? "oidc:" + amr : "oidc";
        return (at, method.Length > 50 ? method[..50] : method);
    }
}
