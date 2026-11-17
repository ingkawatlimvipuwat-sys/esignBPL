using BplDocs.Api.Auth;
using BplDocs.Api.Endpoints;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Infrastructure.Seeding;
using BplDocs.Infrastructure.Storage;
using BplDocs.Infrastructure.Uploads;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
// Authentication first: a missing OIDC configuration outside Development must be the reported startup failure.
builder.AddBplAuthentication();
var cs = builder.Configuration.GetConnectionString("Main") ?? throw new InvalidOperationException("ConnectionStrings:Main missing");
builder.Services.AddDbContext<BplDocsDbContext>(o => BplDocsDbContext.Configure(o, cs));
builder.Services.AddSingleton<IFileStore>(new LocalFileStore(builder.Configuration["Storage:Root"] ?? throw new InvalidOperationException("Storage:Root missing")));
builder.Services.AddSingleton(new PdfInspector(builder.Configuration.GetValue("Uploads:MaxBytes", 25L * 1024 * 1024)));
if (builder.Environment.IsDevelopment()) builder.Services.AddSingleton<IMalwareScanner, DevSignatureScanner>();
else builder.Services.AddSingleton<IMalwareScanner, NotConfiguredScanner>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddScoped<UploadService>();
builder.Services.AddScoped<BplDocs.Infrastructure.Signing.FinalisationService>();
if (builder.Configuration.GetValue("Finalisation:WorkerEnabled", true)) builder.Services.AddHostedService<BplDocs.Api.FinalisationWorker>();
builder.Services.AddScoped<CurrentActor>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddProblemDetails();
// Enums travel as defined names only (integers are rejected) in JSON requests and responses.
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter(allowIntegerValues: false)));
// D-019: uploads are buffered in memory; multipart bodies are limited to the PDF limit plus 1 MB of framing and metadata.
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o =>
    o.MultipartBodyLengthLimit = builder.Configuration.GetValue("Uploads:MaxBytes", 25L * 1024 * 1024) + 1024 * 1024);
builder.Services.AddOpenApi();

var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<BplDocsDbContext>();
    if (app.Environment.IsDevelopment()) await db.Database.MigrateAsync();
    if (app.Configuration.GetValue<bool>("Seed:Synthetic") && app.Environment.IsDevelopment()) await SyntheticData.EnsureAsync(db, CancellationToken.None);
}
// Client errors raised while binding (malformed JSON, undefined enum names, oversized bodies) keep their 4xx status;
// everything else is a generic 500 without details.
app.UseExceptionHandler(new ExceptionHandlerOptions
{
    ExceptionHandler = async ctx =>
    {
        var ex = ctx.Features.Get<IExceptionHandlerFeature>()?.Error;
        var status = ex is BadHttpRequestException b ? b.StatusCode : StatusCodes.Status500InternalServerError;
        ctx.Response.StatusCode = status;
        var problem = Results.Problem(statusCode: status,
            type: status == 413 ? "payload_too_large" : status < 500 ? "bad_request" : "server_error",
            title: status < 500 ? "The request could not be processed." : "An unexpected error occurred.");
        await problem.ExecuteAsync(ctx);
    },
});
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path.StartsWithSegments("/api"))
        ctx.Response.OnStarting(() => { ctx.Response.Headers.CacheControl = "no-store"; return Task.CompletedTask; });
    await next();
});
if (!app.Environment.IsDevelopment())
{
    // HTML (the SPA shell) carries the browser security headers; API responses are JSON and are not affected.
    app.Use(async (ctx, next) =>
    {
        ctx.Response.OnStarting(() =>
        {
            if (ctx.Response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) == true)
            {
                var h = ctx.Response.Headers;
                h.ContentSecurityPolicy = "default-src 'self'; img-src 'self' data:; style-src 'self'; object-src 'self'; worker-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
                h.XFrameOptions = "DENY";
                h["Referrer-Policy"] = "no-referrer";
            }
            return Task.CompletedTask;
        });
        await next();
    });
    app.UseStaticFiles();
}
app.UseAuthentication();
app.UseAuthorization();
// API documents are published in Development only (D-018).
if (app.Environment.IsDevelopment()) app.MapOpenApi("/api/v1/openapi.json").AllowAnonymous();
app.MapLoginEndpoint();
app.MapGet("/healthz", () => Results.Ok(new { status = "ok" })).AllowAnonymous();

var api = app.MapGroup("/api/v1");
api.MapGet("/antiforgery", (HttpContext c, IAntiforgery af) => Results.Ok(new { token = af.GetAndStoreTokens(c).RequestToken })).AllowAnonymous();
if (AuthSetup.DevLoginEnabled(app.Configuration, app.Environment)) api.MapDevEndpoints();

// ALL business endpoints must be mapped on `secured`: it carries authorization, the active-actor check and CSRF.
// Anything mapped elsewhere is covered only by the fallback policy (authenticated user), not by CSRF or the actor check.
// DisableAntiforgery: the built-in form antiforgery middleware is not used; CsrfFilter is the single enforcement point,
// including for multipart uploads.
var secured = api.MapGroup("").DisableAntiforgery().RequireAuthorization().AddEndpointFilter<RequireActiveActorFilter>().AddEndpointFilter<CsrfFilter>();
secured.MapLogoutEndpoint();
secured.MapMeEndpoints();
secured.MapDocumentEndpoints();
secured.MapFileEndpoints();
secured.MapAccessEndpoints();
secured.MapExclusionRequestEndpoints();
secured.MapPhysicalEndpoints();
secured.MapRouteEndpoints();
secured.MapSigningEndpoints();
secured.MapSavedViewEndpoints();
secured.MapPrincipalEndpoints();
secured.MapAdminOrganizationEndpoints();
secured.MapAdminDocumentTypeEndpoints();
secured.MapAdminUserEndpoints();
secured.MapAdminAuditEndpoints();

// Unknown API routes are a plain 404 for everyone (the fallback policy would otherwise answer 401 and blur
// "route does not exist", e.g. dev endpoints outside Development).
api.MapFallback("{**rest}", () => Results.Problem(statusCode: 404, type: "not_found", title: "Not found.")).AllowAnonymous();

// Same-origin hosting: outside Development the API serves the built SPA (frontend build output in wwwroot).
// Unknown /api paths keep their JSON 404 (mapped above); every other unknown path gets index.html for client-side routing.
if (!app.Environment.IsDevelopment())
{
    app.MapFallbackToFile("/", "index.html").AllowAnonymous();   // the regex route below does not match the empty path
    app.MapFallbackToFile("{**path:regex(^(?!api(/|$)).*$)}", "index.html").AllowAnonymous();
}

app.Run();

public partial class Program;
