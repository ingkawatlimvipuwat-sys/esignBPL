using BplDocs.Domain.Access;
using BplDocs.Infrastructure.Persistence;
using Microsoft.AspNetCore.Antiforgery;

namespace BplDocs.Api.Auth;

/// Scoped: loads the actor from the database on first use within a request. Nothing is cached across requests.
public sealed class CurrentActor(IHttpContextAccessor http, BplDocsDbContext db)
{
    private Actor? _actor;
    public async Task<Actor?> GetAsync(CancellationToken ct)
    {
        if (_actor is not null) return _actor;
        var raw = http.HttpContext?.User.FindFirst(AuthSetup.UserIdClaim)?.Value;
        if (!Guid.TryParse(raw, out var id)) return null;
        _actor = await ActorLoader.LoadAsync(db, id, ct);
        return _actor;
    }
}

public sealed class RequireActiveActorFilter(CurrentActor current) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        var actor = await current.GetAsync(ctx.HttpContext.RequestAborted);
        if (actor is null || !actor.IsActive)
            return Results.Problem(statusCode: 403, type: "account_inactive", title: "Account is not active.");
        ctx.HttpContext.Items[typeof(Actor)] = actor;
        return await next(ctx);
    }
}

/// Validates the antiforgery cookie + X-XSRF-TOKEN header on every request that is not GET/HEAD.
public sealed class CsrfFilter(IAntiforgery antiforgery) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        var method = ctx.HttpContext.Request.Method;
        if (!HttpMethods.IsGet(method) && !HttpMethods.IsHead(method))
        {
            try { await antiforgery.ValidateRequestAsync(ctx.HttpContext); }
            catch (AntiforgeryValidationException) { return Results.Problem(statusCode: 400, type: "csrf", title: "Missing or invalid anti-forgery token."); }
        }
        return await next(ctx);
    }
}

public static class ActorHttpExtensions
{
    public static Actor Actor(this HttpContext c) => (Actor)c.Items[typeof(Actor)]!;
    public static string CorrelationId(this HttpContext c) => c.TraceIdentifier;
}
