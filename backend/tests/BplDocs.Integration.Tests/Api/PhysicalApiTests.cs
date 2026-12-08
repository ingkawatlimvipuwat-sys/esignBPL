using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;
using static BplDocs.Integration.Tests.Api.DocumentApiTests;

namespace BplDocs.Integration.Tests.Api;

/// Stage 2 task 4: expected signers (company people or named outsiders), who may edit them and when.
public class PhysicalApiTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    internal sealed record Signer(Guid Id, string Kind, Guid? UserId, string DisplayName, string? ExternalOrganisation, string? Position);

    private async Task<Guid> UserAsync(string key) =>
        (await api.CreateClient().GetFromJsonAsync<List<ApiFactory.DevUser>>("/api/v1/dev/users", Ct))!.Single(u => u.Key == key).Id;

    private async Task<Guid> DraftAsync(string title)
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        return (await RegisterOkAsync(creator, fin, memo, TestPdfs.WithText(title), title)).Id;
    }

    internal static Task<HttpResponseMessage> AddSigner(HttpClient c, Guid doc, object body) =>
        c.PostAsJsonAsync($"/api/v1/documents/{doc}/expected-signatories", body, Ct);

    private static async Task<string> TypeOf(HttpResponseMessage r)
    {
        using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync(Ct));
        return d.RootElement.TryGetProperty("type", out var t) ? t.GetString()! : "";
    }

    [Fact]
    public async Task Creator_lists_a_company_person_and_an_outsider_in_order()
    {
        var doc = await DraftAsync("Signers 1");
        var creator = await api.ClientAsAsync("creator");
        (await AddSigner(creator, doc, new { userId = await UserAsync("fin-admin"), position = "Finance manager" })).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await AddSigner(creator, doc, new { externalName = "Somchai P.", externalOrganisation = "Acme Supplies Co." })).StatusCode.ShouldBe(HttpStatusCode.Created);

        var list = (await creator.GetFromJsonAsync<List<Signer>>($"/api/v1/documents/{doc}/expected-signatories", Ct))!;
        list.Select(s => s.DisplayName).ShouldBe(["Nok T.", "Somchai P."]);
        list[0].Kind.ShouldBe("User"); list[0].Position.ShouldBe("Finance manager");
        list[1].Kind.ShouldBe("External"); list[1].ExternalOrganisation.ShouldBe("Acme Supplies Co.");

        // Everyone who can view sees the list and the change in history.
        var vp = await api.ClientAsAsync("vp");
        (await vp.GetFromJsonAsync<List<Signer>>($"/api/v1/documents/{doc}/expected-signatories", Ct))!.Count.ShouldBe(2);
        var activity = await vp.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{doc}/activity", Ct);
        activity.EnumerateArray().Where(e => e.GetProperty("eventType").GetString() == "physical.signatory_added")
            .Select(e => e.GetProperty("summary").GetProperty("signatory").GetString()).ShouldBe(["Somchai P.", "Nok T."]);
    }

    [Fact]
    public async Task Listing_a_company_person_gives_them_no_access()
    {
        var doc = await DraftAsync("Signers no access");
        var creator = await api.ClientAsAsync("creator");
        (await AddSigner(creator, doc, new { userId = await UserAsync("legal-employee") })).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await (await api.ClientAsAsync("legal-employee")).GetAsync($"/api/v1/documents/{doc}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Bad_input_is_rejected()
    {
        var doc = await DraftAsync("Signers bad input");
        var creator = await api.ClientAsAsync("creator");
        var both = await AddSigner(creator, doc, new { userId = await UserAsync("fin-admin"), externalName = "X" });
        both.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await AddSigner(creator, doc, new { })).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await AddSigner(creator, doc, new { externalName = "   " })).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await AddSigner(creator, doc, new { externalName = new string('x', 201) })).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await AddSigner(creator, doc, new { externalName = "Bad\u0007name" })).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await AddSigner(creator, doc, new { userId = Guid.NewGuid() })).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        (await AddSigner(creator, doc, new { userId = await UserAsync("disabled") })).StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);

        (await AddSigner(creator, doc, new { externalName = "Somchai P." })).StatusCode.ShouldBe(HttpStatusCode.Created);
        var dup = await AddSigner(creator, doc, new { externalName = "somchai p." });
        dup.StatusCode.ShouldBe(HttpStatusCode.Conflict); (await TypeOf(dup)).ShouldBe("duplicate");
        var nok = await UserAsync("fin-admin");
        (await AddSigner(creator, doc, new { userId = nok })).StatusCode.ShouldBe(HttpStatusCode.Created);
        (await TypeOf(await AddSigner(creator, doc, new { userId = nok }))).ShouldBe("duplicate");
    }

    [Fact]
    public async Task Excluded_person_cannot_be_listed_and_excluding_a_listed_signer_warns()
    {
        var doc = await DraftAsync("Signers exclusions");
        var admin = await api.ClientAsAsync("fin-admin");
        var vpX = await UserAsync("vp-excluded");
        var vp = await UserAsync("vp");
        (await admin.PostAsJsonAsync($"/api/v1/documents/{doc}/access", new { principalKind = "User", principalId = vpX, effect = "Exclude", reason = "conflict" }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Created);
        var r = await AddSigner(admin, doc, new { userId = vpX });
        r.StatusCode.ShouldBe(HttpStatusCode.Conflict); (await TypeOf(r)).ShouldBe("principal_excluded");

        (await AddSigner(admin, doc, new { userId = vp })).StatusCode.ShouldBe(HttpStatusCode.Created);
        var ex = await admin.PostAsJsonAsync($"/api/v1/documents/{doc}/access", new { principalKind = "User", principalId = vp, effect = "Exclude", reason = "late conflict" }, Ct);
        ex.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await ex.Content.ReadAsStringAsync(Ct)).ShouldContain("expected_signatory");
    }

    [Fact]
    public async Task Who_may_edit_and_removal_keeps_history()
    {
        var doc = await DraftAsync("Signers edit rights");
        var creator = await api.ClientAsAsync("creator");
        var added = await AddSigner(creator, doc, new { externalName = "To be removed" });
        var sid = (await added.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        (await AddSigner(await api.ClientAsAsync("vp"), doc, new { externalName = "VP try" })).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await AddSigner(await api.ClientAsAsync("employee"), doc, new { externalName = "No view" })).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await (await api.ClientAsAsync("employee")).GetAsync($"/api/v1/documents/{doc}/expected-signatories", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        (await creator.DeleteAsync($"/api/v1/documents/{doc}/expected-signatories/{sid}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await creator.DeleteAsync($"/api/v1/documents/{doc}/expected-signatories/{sid}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await creator.GetFromJsonAsync<List<Signer>>($"/api/v1/documents/{doc}/expected-signatories", Ct))!.ShouldBeEmpty();
        var activity = await creator.GetStringAsync($"/api/v1/documents/{doc}/activity", Ct);
        activity.ShouldContain("physical.signatory_removed");
    }

    [Fact]
    public async Task Creator_cannot_edit_after_confirmation_but_the_admin_can_until_the_scan_is_in()
    {
        var doc = await DraftAsync("Signers after confirm");
        var creator = await api.ClientAsAsync("creator");
        (await AddSigner(creator, doc, new { externalName = "First signer" })).StatusCode.ShouldBe(HttpStatusCode.Created);
        var admin = await api.ClientAsAsync("fin-admin");
        var token = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{doc}", Ct)).GetProperty("concurrencyToken").GetUInt32();
        (await admin.PostAsJsonAsync($"/api/v1/documents/{doc}/confirm", new { classification = "Confidential", signatureMethod = "Physical", expectedVersion = token }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.OK);

        var late = await AddSigner(creator, doc, new { externalName = "Late signer" });
        late.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await AddSigner(admin, doc, new { externalName = "Late signer" })).StatusCode.ShouldBe(HttpStatusCode.Created);
    }
}
