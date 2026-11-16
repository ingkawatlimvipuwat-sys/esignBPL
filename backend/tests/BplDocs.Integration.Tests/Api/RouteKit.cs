using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;
using static BplDocs.Integration.Tests.Api.DocumentApiTests;

namespace BplDocs.Integration.Tests.Api;

/// Shared steps for Stage 3 API tests: draft a memo, build a route, place spots, confirm as Electronic, read the route.
internal static class RouteKit
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    internal sealed record Field(int Page, double X, double Y, double W, double H, bool Confirmed);
    internal sealed record Assignment(Guid Id, Guid UserId, string DisplayName, bool Required, string Status, string State, Field? Field, DateTimeOffset? SignedAt,
        string? ChangeReason, string? HandedOverFromDisplayName, string? ReplacedByDisplayName);
    internal sealed record Stage(Guid Id, int Order, string? Name, bool Released, DateTimeOffset? ReleasedAt, List<Assignment> Assignments);
    internal sealed record Revision(Guid Id, int Number, Guid VersionId, int VersionNumber, string? ManifestSha256, Guid? BasePdfFileId, string? BasePdfSha256, int? PageCount,
        string Mode, bool IsFinal, bool Open, string? ClosedReason, uint ConcurrencyToken, bool AllCurrentSigned, List<Stage> Stages)
    {
        public Assignment Of(Guid user) => Stages.SelectMany(s => s.Assignments).Single(a => a.UserId == user && a.Status is "Assigned" or "Signed" or "Paused" or "Returned" && a.UserId == user);
        public IEnumerable<Assignment> All => Stages.SelectMany(s => s.Assignments);
    }
    internal sealed record MyAssignment(Guid Id, bool CanSign, string? SignBlockedReason, bool CanHandOver, bool CanReject, bool CanReturn);
    internal sealed record Permissions(bool CanEdit, bool CanSuggest, bool CanRelease, bool CanFinalise, bool CanReturn, bool CanResume, bool CanStartNewRevision);
    internal sealed record Route(string Status, string SignatureMethod, Revision? Current, List<Revision> History, MyAssignment? MyAssignment, Permissions Permissions);
    internal sealed record Detail(uint ConcurrencyToken, string Status);

    internal static async Task<Guid> UserAsync(ApiFactory api, string key) =>
        (await api.CreateClient().GetFromJsonAsync<List<ApiFactory.DevUser>>("/api/v1/dev/users", Ct))!.Single(u => u.Key == key).Id;

    internal static async Task<string> TypeOf(HttpResponseMessage r)
    {
        var text = await r.Content.ReadAsStringAsync(Ct);
        if (text.Length == 0) return "";
        using var d = JsonDocument.Parse(text);
        return d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty("type", out var t) ? t.GetString()! : "";
    }

    internal static async Task ShouldBeProblem(this Task<HttpResponseMessage> call, HttpStatusCode status, string type)
    {
        var r = await call;
        var body = await r.Content.ReadAsStringAsync(Ct);
        r.StatusCode.ShouldBe(status, body);
        (await TypeOf(r)).ShouldBe(type, body);
    }

    internal static async Task<Guid> DraftAsync(ApiFactory api, string title, int pages = 2)
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        return (await RegisterOkAsync(creator, fin, memo, TestPdfs.WithText(Enumerable.Range(1, pages).Select(i => $"{title} page {i}").ToArray()), title)).Id;
    }

    internal static async Task<Route> GetRoute(HttpClient c, Guid id) => (await c.GetFromJsonAsync<Route>($"/api/v1/documents/{id}/route", Json, Ct))!;

    /// stages: each inner array is one stage of user keys; a key ending in '?' is an optional signer.
    internal static async Task<HttpResponseMessage> PutRoute(ApiFactory api, HttpClient c, Guid id, string mode, string[][] stages, bool? isFinal = null, uint? expectedVersion = null)
    {
        var body = new List<object>();
        foreach (var stage in stages)
        {
            var signers = new List<object>();
            foreach (var key in stage) signers.Add(new { userId = await UserAsync(api, key.TrimEnd('?')), required = !key.EndsWith('?') });
            body.Add(new { signers });
        }
        return await c.PutAsJsonAsync($"/api/v1/documents/{id}/route", new { mode, isFinal, stages = body, expectedVersion }, Ct);
    }

    internal static async Task<HttpResponseMessage> PlaceField(HttpClient admin, Guid id, Guid assignmentId, int page = 1, double x = 0.55, double y = 0.8, double w = 0.3, double h = 0.08, uint? expectedVersion = null)
    {
        var token = expectedVersion ?? (await GetRoute(admin, id)).Current!.ConcurrencyToken;
        return await admin.PutAsJsonAsync($"/api/v1/documents/{id}/route/assignments/{assignmentId}/field", new { page, x, y, w, h, expectedVersion = token }, Ct);
    }

    internal static async Task PlaceAllFields(HttpClient admin, Guid id)
    {
        var n = 0;
        foreach (var a in (await GetRoute(admin, id)).Current!.All.Where(a => a.Status is "Assigned" or "Paused" && a.Field is not { Confirmed: true }).ToList())
            (await PlaceField(admin, id, a.Id, y: 0.1 + 0.1 * n++)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    internal static async Task<HttpResponseMessage> Confirm(HttpClient c, Guid id, string method = "Electronic")
    {
        var token = (await c.GetFromJsonAsync<Detail>($"/api/v1/documents/{id}", Ct))!.ConcurrencyToken;
        return await c.PostAsJsonAsync($"/api/v1/documents/{id}/confirm", new { classification = "Confidential", signatureMethod = method, expectedVersion = token }, Ct);
    }

    /// Gives a Finance draft a one-signer route with its spot placed, so it can be confirmed as Electronic.
    internal static async Task ReadyRouteAsync(ApiFactory api, Guid id, string signer = "employee")
    {
        var admin = await api.ClientAsAsync("fin-admin");
        (await PutRoute(api, admin, id, "Ordered", [[signer]])).StatusCode.ShouldBe(HttpStatusCode.OK);
        await PlaceAllFields(admin, id);
    }

    /// A memo confirmed as Electronic with the given route, all spots placed. Returns the document id.
    internal static async Task<Guid> StartedAsync(ApiFactory api, string title, string mode, string[][] stages, bool? isFinal = null, int pages = 2)
    {
        var id = await DraftAsync(api, title, pages);
        var admin = await api.ClientAsAsync("fin-admin");
        (await PutRoute(api, admin, id, mode, stages, isFinal)).StatusCode.ShouldBe(HttpStatusCode.OK);
        await PlaceAllFields(admin, id);
        var confirmed = await Confirm(admin, id);
        confirmed.StatusCode.ShouldBe(HttpStatusCode.OK, await confirmed.Content.ReadAsStringAsync(Ct));
        return id;
    }

    internal static async Task<List<string>> EventsAsync(HttpClient c, Guid id) =>
        (await c.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{id}/activity", Ct)).EnumerateArray().Select(e => e.GetProperty("eventType").GetString()!).ToList();

    // ---- signing ----

    internal sealed record Signed(Guid EvidenceId, DateTimeOffset SignedAt, string EvidenceSha256, string Status, bool Replayed);
    internal sealed record Evidence(Guid Id, Guid AssignmentId, Guid SignerId, string SignerDisplayName, DateTimeOffset SignedAt, Guid VersionId, int VersionNumber,
        int RevisionNumber, int Stage, string Source, string IntentText, string AuthMethod, string EvidenceSha256, JsonElement Strokes, Field? Field, string? HandedOverFromDisplayName);
    internal sealed record EvidenceList(List<Evidence> Items, bool ChainIntact);

    /// A small zig-zag in a 3:1 pad; `seed` moves it so two signatures differ.
    internal static object Strokes(double seed = 0) => new
    {
        aspect = 3.0,
        strokes = new[] { Enumerable.Range(0, 24).Select(i => new[] { Math.Round(0.1 + 0.03 * i, 4), Math.Round(0.5 + 0.3 * Math.Sin(i + seed), 4) }).ToArray() },
    };

    internal static async Task Reauth(HttpClient c, int? ageSeconds = null) =>
        (await c.PostAsJsonAsync("/api/v1/dev/reauth", new { ageSeconds }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

    /// Signs as the client's user with what that user's screen currently shows; `change` edits the request body.
    internal static async Task<HttpResponseMessage> Sign(HttpClient c, Guid id, string? key = null, Func<Dictionary<string, object?>, Dictionary<string, object?>>? change = null, bool reauth = true)
    {
        if (reauth) await Reauth(c);
        var route = await GetRoute(c, id);
        var body = new Dictionary<string, object?>
        {
            ["assignmentId"] = route.MyAssignment?.Id ?? Guid.NewGuid(), ["versionId"] = route.Current?.VersionId ?? Guid.NewGuid(), ["revisionId"] = route.Current?.Id ?? Guid.NewGuid(),
            ["manifestSha256"] = route.Current?.ManifestSha256, ["strokes"] = Strokes(), ["useStored"] = false, ["intentConfirmed"] = true, ["intentLanguage"] = "en",
        };
        return await SendSign(c, id, change?.Invoke(body) ?? body, key);
    }

    internal static async Task<HttpResponseMessage> SendSign(HttpClient c, Guid id, object body, string? key = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/documents/{id}/signatures") { Content = JsonContent.Create(body) };
        req.Headers.Add("Idempotency-Key", key ?? "sig-" + Guid.NewGuid().ToString("N"));
        return await c.SendAsync(req, Ct);
    }

    internal static async Task<Signed> SignOk(ApiFactory api, string userKey, Guid id)
    {
        var r = await Sign(await api.ClientAsAsync(userKey), id);
        r.StatusCode.ShouldBe(HttpStatusCode.Created, await r.Content.ReadAsStringAsync(Ct));
        return (await r.Content.ReadFromJsonAsync<Signed>(Json, Ct))!;
    }

    internal static async Task<EvidenceList> EvidenceAsync(HttpClient c, Guid id) => (await c.GetFromJsonAsync<EvidenceList>($"/api/v1/documents/{id}/signatures", Json, Ct))!;

    internal static Task<HttpResponseMessage> Post(HttpClient c, Guid id, string action, object? body = null) =>
        c.PostAsJsonAsync($"/api/v1/documents/{id}/{action}", body ?? new { }, Ct);

    internal static async Task<HttpResponseMessage> AddVersion(HttpClient c, Guid id, params string[] pages)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/documents/{id}/versions") { Content = DocumentApiTests.Form(TestPdfs.WithText(pages), null) };
        req.Headers.Add("Idempotency-Key", "ver-" + Guid.NewGuid().ToString("N"));
        return await c.SendAsync(req, Ct);
    }
}
