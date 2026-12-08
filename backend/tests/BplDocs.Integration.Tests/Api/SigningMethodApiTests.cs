using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;
using static BplDocs.Integration.Tests.Api.DocumentApiTests;

namespace BplDocs.Integration.Tests.Api;

/// D-034: when confirming a draft whose type allows e-signing, the department admin must choose Electronic or Physical;
/// a physical-only type gets Physical and refuses Electronic; an imported already-signed record keeps AlreadySigned.
public class SigningMethodApiTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private sealed record TypeRow(Guid Id, string Key);
    private sealed record Detail(uint ConcurrencyToken, string Status, string SignatureMethod, bool TypeElectronicSigningEligible, string VerificationState);

    private async Task AddSignerAsync(Guid id) =>
        (await PhysicalApiTests.AddSigner(await api.ClientAsAsync("creator"), id, new { externalName = "Somchai P." })).EnsureSuccessStatusCode();

    private async Task<Guid> TypeAsync(HttpClient c, string key) =>
        (await c.GetFromJsonAsync<List<TypeRow>>("/api/v1/document-types", Ct))!.Single(t => t.Key == key).Id;

    private static async Task<HttpResponseMessage> RegisterWith(HttpClient c, Guid dept, Guid type, string method, string provenance, string title)
    {
        var meta = new
        {
            title, departmentId = dept, typeId = type, documentDate = (string?)null, documentDateUnknown = true,
            classification = "Confidential", signatureMethod = method, provenance, tags = new[] { "d034" },
            importFacts = method == "AlreadySigned"
                ? new { signatoriesUnknown = true, statedSignatories = Array.Empty<string>(), signingDate = (string?)null, signingDateUnknown = true, custodian = "Records room", location = "Box 1" }
                : null,
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/documents") { Content = Form(TestPdfs.WithText(title), meta) };
        req.Headers.Add("Idempotency-Key", "sm-" + Guid.NewGuid().ToString("N"));
        return await c.SendAsync(req, Ct);
    }

    private async Task<Guid> DraftAsync(string typeKey, string method = "None", string provenance = "Registered")
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, _) = await LookupsAsync(creator);
        var r = await RegisterWith(creator, fin, await TypeAsync(creator, typeKey), method, provenance, $"{typeKey} {method}");
        r.StatusCode.ShouldBe(HttpStatusCode.Created, await r.Content.ReadAsStringAsync(Ct));
        return (await r.Content.ReadFromJsonAsync<Created>(Ct))!.Id;
    }

    private static async Task<HttpResponseMessage> Confirm(HttpClient admin, Guid id, string? method)
    {
        var d = (await admin.GetFromJsonAsync<Detail>($"/api/v1/documents/{id}", Ct))!;
        return method is null
            ? await admin.PostAsJsonAsync($"/api/v1/documents/{id}/confirm", new { classification = "Confidential", expectedVersion = d.ConcurrencyToken }, Ct)
            : await admin.PostAsJsonAsync($"/api/v1/documents/{id}/confirm", new { classification = "Confidential", signatureMethod = method, expectedVersion = d.ConcurrencyToken }, Ct);
    }

    private static async Task<string> FieldError(HttpResponseMessage r, string field)
    {
        using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync(Ct));
        return d.RootElement.GetProperty("errors").GetProperty(field)[0].GetString()!;
    }

    [Fact]
    public async Task Eligible_type_requires_an_explicit_electronic_or_physical_choice()
    {
        var id = await DraftAsync("memo");
        var admin = await api.ClientAsAsync("fin-admin");
        (await admin.GetFromJsonAsync<Detail>($"/api/v1/documents/{id}", Ct))!.TypeElectronicSigningEligible.ShouldBeTrue();

        var missing = await Confirm(admin, id, null);
        missing.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await FieldError(missing, "signatureMethod")).ShouldBe("required");
        foreach (var bad in new[] { "None", "AlreadySigned" })
        {
            var r = await Confirm(admin, id, bad);
            r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity, bad);
            (await FieldError(r, "signatureMethod")).ShouldBe("invalid", bad);
        }

        await RouteKit.Confirm(admin, id).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "route_empty");   // Stage 3: needs a signing route
        await RouteKit.ReadyRouteAsync(api, id);
        (await Confirm(admin, id, "Electronic")).StatusCode.ShouldBe(HttpStatusCode.OK);
        var after = (await admin.GetFromJsonAsync<Detail>($"/api/v1/documents/{id}", Ct))!;
        after.Status.ShouldBe("InProgress");        // the signing route has started
        after.SignatureMethod.ShouldBe("Electronic");

        // The creator (viewer) sees the chosen method in the history, and can filter the register by it.
        var creator = await api.ClientAsAsync("creator");
        var activity = await creator.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{id}/activity", Ct);
        activity.EnumerateArray().First(e => e.GetProperty("eventType").GetString() == "document.confirmed")
            .GetProperty("summary").GetProperty("signatureMethod").GetString().ShouldBe("Electronic");
        var page = await creator.GetFromJsonAsync<JsonElement>("/api/v1/documents?signatureMethod=Electronic&q=memo", Ct);
        page.GetProperty("items").EnumerateArray().ShouldContain(i => i.GetProperty("id").GetGuid() == id);
    }

    [Fact]
    public async Task Physical_choice_is_recorded_for_an_eligible_type()
    {
        var id = await DraftAsync("report-monthly");
        var admin = await api.ClientAsAsync("fin-admin");
        var noSigner = await Confirm(admin, id, "Physical");
        noSigner.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await FieldError(noSigner, "expectedSignatories")).ShouldBe("required");
        await AddSignerAsync(id);
        (await Confirm(admin, id, "Physical")).StatusCode.ShouldBe(HttpStatusCode.OK);
        var d = (await admin.GetFromJsonAsync<Detail>($"/api/v1/documents/{id}", Ct))!;
        d.SignatureMethod.ShouldBe("Physical");
        d.Status.ShouldBe("AwaitingSignatures");   // Stage 2: released for paper signing
        d.VerificationState.ShouldBe("None");
    }

    [Fact]
    public async Task Physical_only_type_becomes_physical_and_refuses_electronic()
    {
        var id = await DraftAsync("contract");
        var admin = await api.ClientAsAsync("fin-admin");
        (await admin.GetFromJsonAsync<Detail>($"/api/v1/documents/{id}", Ct))!.TypeElectronicSigningEligible.ShouldBeFalse();
        var electronic = await Confirm(admin, id, "Electronic");
        electronic.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await FieldError(electronic, "signatureMethod")).ShouldBe("not_eligible");

        await AddSignerAsync(id);
        (await Confirm(admin, id, null)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await admin.GetFromJsonAsync<Detail>($"/api/v1/documents/{id}", Ct))!.SignatureMethod.ShouldBe("Physical");
    }

    [Fact]
    public async Task Imported_already_signed_record_keeps_its_method()
    {
        var id = await DraftAsync("memo", "AlreadySigned", "Imported");
        var admin = await api.ClientAsAsync("fin-admin");
        var electronic = await Confirm(admin, id, "Electronic");
        electronic.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await FieldError(electronic, "signatureMethod")).ShouldBe("invalid");
        (await Confirm(admin, id, null)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var d = (await admin.GetFromJsonAsync<Detail>($"/api/v1/documents/{id}", Ct))!;
        d.SignatureMethod.ShouldBe("AlreadySigned");
        d.Status.ShouldBe("Completed");            // D-037 Q2: filed as imported, not verified
        d.VerificationState.ShouldBe("NotVerified");
    }

    [Fact]
    public async Task Registering_electronic_for_a_physical_only_type_is_rejected()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, _) = await LookupsAsync(creator);
        var r = await RegisterWith(creator, fin, await TypeAsync(creator, "contract"), "Electronic", "Registered", "Electronic contract");
        r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await FieldError(r, "signatureMethod")).ShouldBe("not_eligible");
    }
}
