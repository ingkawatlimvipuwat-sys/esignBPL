using BplDocs.Api.Auth;
using BplDocs.Api.Endpoints;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Infrastructure.Seeding;
using BplDocs.Infrastructure.Storage;
using BplDocs.Infrastructure.Uploads;
using Microsoft.AspNetCore.Antiforgery;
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
builder.Services.AddScoped<CurrentActor>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<BplDocsDbContext>();
    if (app.Environment.IsDevelopment()) await db.Database.MigrateAsync();
    if (app.Configuration.GetValue<bool>("Seed:Synthetic") && app.Environment.IsDevelopment()) await SyntheticData.EnsureAsync(db, CancellationToken.None);
}
app.UseExceptionHandler();
app.Use(async (ctx, next) =>
{
    if (ctx.Request.Path.StartsWithSegments("/api"))
        ctx.Response.OnStarting(() => { ctx.Response.Headers.CacheControl = "no-store"; return Task.CompletedTask; });
    await next();
});
app.UseAuthentication();
app.UseAuthorization();
app.MapOpenApi("/api/v1/openapi.json");
app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }));

var api = app.MapGroup("/api/v1");
api.MapGet("/antiforgery", (HttpContext c, IAntiforgery af) => Results.Ok(new { token = af.GetAndStoreTokens(c).RequestToken }));
if (app.Environment.IsDevelopment()) api.MapDevEndpoints();

var secured = api.MapGroup("").RequireAuthorization().AddEndpointFilter<RequireActiveActorFilter>().AddEndpointFilter<CsrfFilter>();
secured.MapMeEndpoints();
// Later tasks: secured.MapDocumentEndpoints(); MapFileEndpoints(); MapAccessEndpoints(); MapExclusionRequestEndpoints(); MapAdminEndpoints(); MapSavedViewEndpoints();

app.Run();

public partial class Program;
