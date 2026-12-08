using BplDocs.Api.Auth;
using BplDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Api.Endpoints;

/// DEVELOPMENT ONLY. Program.cs maps these solely when IsDevelopment() and Auth:DevLogin:Enabled=true, and they answer loopback callers only; in any other environment the routes do not exist (404).
public static class DevEndpoints
{
    public sealed record DevUserDto(Guid Id, string Key, string DisplayName, string RoleSummary);
    public sealed record LoginRequest(Guid UserId);
    public sealed record ReauthRequest(int? AgeSeconds);

    public static void MapDevEndpoints(this RouteGroupBuilder g)
    {
        var dev = g.MapGroup("/dev").AllowAnonymous();
        dev.AddEndpointFilter(async (ctx, next) =>
            LoopbackGuard.IsAllowed(ctx.HttpContext, ctx.HttpContext.RequestServices.GetRequiredService<IConfiguration>())
                ? await next(ctx)
                : Results.Problem(statusCode: 404, type: "not_found", title: "Not found."));

        dev.MapGet("/users", async (BplDocsDbContext db, CancellationToken ct) =>
        {
            var users = await db.Users.AsNoTracking().Where(u => u.Issuer == "dev").OrderBy(u => u.Subject).ToListAsync(ct);
            var roles = await (from m in db.Memberships.AsNoTracking() join r in db.Roles.AsNoTracking() on m.RoleId equals r.Id
                               select new { m.UserId, r.Key }).ToListAsync(ct);
            return Results.Ok(users.Select(u => new DevUserDto(u.Id, u.Subject, u.DisplayName,
                string.Join(", ", roles.Where(r => r.UserId == u.Id).Select(r => r.Key).Order()))));
        });

        // No CSRF check here by design: this endpoint exists only in Development, has no authenticated session to
        // protect yet (it creates the session), and is never mapped in other environments.
        dev.MapPost("/login", async (LoginRequest req, HttpContext c, BplDocsDbContext db, CancellationToken ct) =>
        {
            // Unknown ids are rejected. Inactive users may log in; every secured endpoint then returns 403 account_inactive.
            if (!await db.Users.AsNoTracking().AnyAsync(u => u.Id == req.UserId && u.Issuer == "dev", ct))
                return Results.Problem(statusCode: 404, type: "not_found", title: "Unknown user.");
            c.Response.Cookies.Append(DevAuthenticationHandler.Cookie, req.UserId.ToString(),
                new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Lax, Path = "/", IsEssential = true });
            c.Response.Cookies.Delete(DevAuthenticationHandler.ReauthCookie, new CookieOptions { Path = "/" });   // a new user has not confirmed anything
            return Results.NoContent();
        });

        // Stands in for "sign in again at the company identity provider" before signing [IT1]. ageSeconds lets tests
        // produce a confirmation that is already old.
        dev.MapPost("/reauth", (ReauthRequest? req, HttpContext c, TimeProvider clock) =>
        {
            if (!c.Request.Cookies.TryGetValue(DevAuthenticationHandler.Cookie, out var raw) || !Guid.TryParse(raw, out var userId))
                return Results.Problem(statusCode: 401, type: "unauthenticated", title: "Sign in first.");
            var at = clock.GetUtcNow().ToUnixTimeSeconds() - Math.Clamp(req?.AgeSeconds ?? 0, 0, 86400);
            c.Response.Cookies.Append(DevAuthenticationHandler.ReauthCookie, $"{userId}:{at}",
                new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Lax, Path = "/", IsEssential = true });
            return Results.NoContent();
        });
    }
}
