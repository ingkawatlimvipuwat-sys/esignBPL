using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;
using static BplDocs.Integration.Tests.Api.DocumentApiTests;

namespace BplDocs.Integration.Tests.Api;

/// Stage 2 task 9 / gate 3: historical imports keep unknown signing facts explicitly unknown, never the upload date.
public class ImportApiTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<HttpResponseMessage> Import(HttpClient c, Guid dept, Guid type, object? importFacts, string method = "AlreadySigned", string title = "Old contract")
    {
        var meta = new
        {
            title, departmentId = dept, typeId = type, documentDate = (string?)null, documentDateUnknown = true, classification = "Confidential",
            signatureMethod = method, provenance = "Imported", tags = new[] { "archive" }, importFacts,
        };
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(TestPdfs.WithText(title + Guid.NewGuid())); file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", "old.pdf");
        form.Add(JsonContent.Create(meta), "metadata");
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/documents") { Content = form };
        req.Headers.Add("Idempotency-Key", "imp-" + Guid.NewGuid().ToString("N"));
        return await c.SendAsync(req, Ct);
    }

    private static object Facts(bool signatoriesUnknown = true, string[]? names = null, string? date = null, bool dateUnknown = true,
        string? custodian = "Records room", string? location = "Archive box 12") =>
        new { signatoriesUnknown, statedSignatories = names ?? [], signingDate = date, signingDateUnknown = dateUnknown, custodian, location };

    private static async Task<string> FieldError(HttpResponseMessage r, string field)
    {
        using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync(Ct));
        return d.RootElement.GetProperty("errors").GetProperty(field)[0].GetString()!;
    }

    [Fact]
    public async Task Unknown_signing_facts_stay_unknown_and_differ_from_the_upload_time()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var r = await Import(creator, fin, memo, Facts());
        r.StatusCode.ShouldBe(HttpStatusCode.Created, await r.Content.ReadAsStringAsync(Ct));
        var id = (await r.Content.ReadFromJsonAsync<Created>(Ct))!.Id;

        var admin = await api.ClientAsAsync("fin-admin");
        var detail = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{id}", Ct);
        (await admin.PostAsJsonAsync($"/api/v1/documents/{id}/confirm", new { classification = "Confidential", expectedVersion = detail.GetProperty("concurrencyToken").GetUInt32() }, Ct))
            .EnsureSuccessStatusCode();
        detail = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{id}", Ct);
        detail.GetProperty("status").GetString().ShouldBe("Completed");
        detail.GetProperty("verificationState").GetString().ShouldBe("NotVerified");
        detail.GetProperty("createdAt").GetDateTimeOffset().ShouldBeGreaterThan(DateTimeOffset.UtcNow.AddMinutes(-5));   // received by the system: known
        detail.GetProperty("currentPaperLocation").GetString().ShouldBe("Archive box 12");

        var physical = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{id}/physical", Ct);
        var facts = physical.GetProperty("importFacts");
        facts.GetProperty("signingDateUnknown").GetBoolean().ShouldBeTrue();
        facts.GetProperty("signingDate").ValueKind.ShouldBe(JsonValueKind.Null);           // never filled from the upload date (I5)
        facts.GetProperty("signatoriesUnknown").GetBoolean().ShouldBeTrue();
        physical.GetProperty("custody")[0].GetProperty("source").GetString().ShouldBe("Import");

        // No invented workflow: only registration and confirmation in the history.
        var types = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{id}/activity", Ct)).EnumerateArray()
            .Select(e => e.GetProperty("eventType").GetString()).ToList();
        types.ShouldBe(["document.confirmed", "document.registered"], ignoreOrder: true);
    }

    [Fact]
    public async Task Known_facts_are_kept_as_stated()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var r = await Import(creator, fin, memo, Facts(signatoriesUnknown: false, names: ["Prasert W.", "Acme Co. director"], date: "2019-05-14", dateUnknown: false));
        r.StatusCode.ShouldBe(HttpStatusCode.Created);
        var id = (await r.Content.ReadFromJsonAsync<Created>(Ct))!.Id;
        var facts = (await creator.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{id}/physical", Ct)).GetProperty("importFacts");
        facts.GetProperty("signingDate").GetString().ShouldBe("2019-05-14");
        facts.GetProperty("statedSignatories").EnumerateArray().Select(x => x.GetString()).ShouldBe(["Prasert W.", "Acme Co. director"]);
    }

    [Fact]
    public async Task Contradictory_or_missing_facts_are_rejected()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        async Task Rejects(object? facts, string field, string code, string method = "AlreadySigned")
        {
            var r = await Import(creator, fin, memo, facts, method);
            r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity, field);
            (await FieldError(r, field)).ShouldBe(code, field);
        }
        await Rejects(null, "importFacts", "required");
        await Rejects(Facts(), "importFacts", "not_allowed", method: "None");
        await Rejects(Facts(date: "2019-05-14", dateUnknown: true), "importFacts.signingDate", "date_or_unknown");
        await Rejects(Facts(date: null, dateUnknown: false), "importFacts.signingDate", "date_or_unknown");
        await Rejects(Facts(date: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)).ToString("yyyy-MM-dd"), dateUnknown: false), "importFacts.signingDate", "in_future");
        await Rejects(Facts(signatoriesUnknown: true, names: ["X"]), "importFacts.statedSignatories", "names_or_unknown");
        await Rejects(Facts(signatoriesUnknown: false, names: []), "importFacts.statedSignatories", "names_or_unknown");
        await Rejects(Facts(signatoriesUnknown: false, names: ["  "]), "importFacts.statedSignatories", "invalid");
        await Rejects(Facts(custodian: " "), "importFacts.custodian", "required");
        await Rejects(Facts(location: new string('x', 201)), "importFacts.location", "too_long");
    }

    [Fact]
    public async Task An_admin_may_verify_an_imported_record_later()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var id = (await (await Import(creator, fin, memo, Facts())).Content.ReadFromJsonAsync<Created>(Ct))!.Id;
        var admin = await api.ClientAsAsync("fin-admin");
        var token = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{id}", Ct)).GetProperty("concurrencyToken").GetUInt32();
        (await admin.PostAsJsonAsync($"/api/v1/documents/{id}/confirm", new { classification = "Confidential", expectedVersion = token }, Ct)).EnsureSuccessStatusCode();

        (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{id}/physical", Ct)).GetProperty("canVerify").GetBoolean().ShouldBeTrue();
        token = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{id}", Ct)).GetProperty("concurrencyToken").GetUInt32();
        var r = await admin.PostAsJsonAsync($"/api/v1/documents/{id}/verifications", new
        {
            submissionId = (Guid?)null, checks = new Dictionary<string, bool> { ["all_pages_present"] = true, ["matches_registered_original"] = true, ["legible"] = true, ["no_unexplained_changes"] = true },
            signatories = Array.Empty<object>(), custodian = "Records room", location = "Archive box 12", outcome = "Verified", expectedVersion = token,
        }, Ct);
        r.StatusCode.ShouldBe(HttpStatusCode.OK, await r.Content.ReadAsStringAsync(Ct));
        (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{id}", Ct)).GetProperty("verificationState").GetString().ShouldBe("Verified");
    }
}
