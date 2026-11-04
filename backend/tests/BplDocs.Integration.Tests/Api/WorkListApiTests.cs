using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;
using static BplDocs.Integration.Tests.Api.SignedScanApiTests;

namespace BplDocs.Integration.Tests.Api;

/// Stage 2 task 10 (+ task 7 backend): My actions, My requests and the reference lookup behind the cover-sheet QR code.
public class WorkListApiTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly string[] Checks = ["all_pages_present", "matches_registered_original", "legible", "no_unexplained_changes"];

    private static async Task<List<(string Kind, Guid Doc)>> ActionsAsync(HttpClient c) =>
        (await c.GetFromJsonAsync<JsonElement>("/api/v1/my/actions", Ct)).GetProperty("items").EnumerateArray()
            .Select(i => (i.GetProperty("kind").GetString()!, i.GetProperty("documentId").GetGuid())).ToList();

    private static async Task ReturnAsync(HttpClient checker, Guid id)
    {
        var view = await checker.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{id}/physical", Ct);
        var token = (await checker.GetFromJsonAsync<Detail>($"/api/v1/documents/{id}", Ct))!.ConcurrencyToken;
        (await checker.PostAsJsonAsync($"/api/v1/documents/{id}/verifications", new
        {
            submissionId = view.GetProperty("submissions")[0].GetProperty("id").GetGuid(), checks = Checks.ToDictionary(k => k, _ => false),
            signatories = view.GetProperty("expectedSignatories").EnumerateArray().Select(s => new { expectedSignatoryId = s.GetProperty("id").GetGuid(), present = false }),
            outcome = "Returned", reason = "Missing signature", expectedVersion = token,
        }, Ct)).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task Paper_work_appears_for_the_right_people_at_each_step()
    {
        var id = await PaperDocAsync(api, "Work list paper");
        var nok = await api.ClientAsAsync("fin-admin");
        var mai = await api.ClientAsAsync("fin-admin-2");
        (await ActionsAsync(nok)).ShouldContain(("awaiting_signatures", id));
        (await ActionsAsync(mai)).ShouldContain(("awaiting_signatures", id));
        foreach (var who in new[] { "creator", "vp", "md" })
            (await ActionsAsync(await api.ClientAsAsync(who))).ShouldNotContain(a => a.Doc == id, who);

        (await SubmitScan(nok, id, TestPdfs.WithText("work scan"), "wl-1")).EnsureSuccessStatusCode();
        (await ActionsAsync(mai)).ShouldContain(("verify_scan", id));
        (await ActionsAsync(nok)).ShouldNotContain(a => a.Doc == id);   // D-037 Q1: someone else verifies Nok's upload

        await ReturnAsync(mai, id);
        (await ActionsAsync(nok)).ShouldContain(("returned_for_correction", id));
        (await ActionsAsync(mai)).ShouldContain(("returned_for_correction", id));
    }

    [Fact]
    public async Task Excluded_admin_sees_no_work_for_that_document()
    {
        var id = await PaperDocAsync(api, "Work list excluded");
        var nok = await api.ClientAsAsync("fin-admin");
        var maiId = (await api.CreateClient().GetFromJsonAsync<List<ApiFactory.DevUser>>("/api/v1/dev/users", Ct))!.Single(u => u.Key == "fin-admin-2").Id;
        (await nok.PostAsJsonAsync($"/api/v1/documents/{id}/access", new { principalKind = "User", principalId = maiId, effect = "Exclude", reason = "conflict" }, Ct)).EnsureSuccessStatusCode();
        (await ActionsAsync(await api.ClientAsAsync("fin-admin-2"))).ShouldNotContain(a => a.Doc == id);
    }

    [Fact]
    public async Task My_requests_counts_paper_documents_as_not_finished_until_completed()
    {
        var creator = await api.ClientAsAsync("creator");
        var before = (await creator.GetFromJsonAsync<JsonElement>("/api/v1/my/requests", Ct)).GetProperty("counts");
        var id = await PaperDocAsync(api, "Requests paper");
        var page = await creator.GetFromJsonAsync<JsonElement>("/api/v1/my/requests?status=notFinished&pageSize=100", Ct);
        page.GetProperty("items").EnumerateArray().ShouldContain(i => i.GetProperty("id").GetGuid() == id);
        page.GetProperty("counts").GetProperty("notFinished").GetInt32().ShouldBe(before.GetProperty("notFinished").GetInt32() + 1);
        (await creator.GetFromJsonAsync<JsonElement>("/api/v1/my/requests?status=AwaitingSignatures&pageSize=100", Ct))
            .GetProperty("items").EnumerateArray().ShouldContain(i => i.GetProperty("id").GetGuid() == id);
        (await creator.GetFromJsonAsync<JsonElement>("/api/v1/documents?status=AwaitingSignatures&pageSize=100", Ct))
            .GetProperty("items").EnumerateArray().ShouldContain(i => i.GetProperty("id").GetGuid() == id);
    }

    [Fact]
    public async Task Reference_lookup_answers_only_people_who_may_view()
    {
        var id = await PaperDocAsync(api, "QR lookup");
        var admin = await api.ClientAsAsync("fin-admin");
        var reference = (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{id}", Ct)).GetProperty("reference").GetString()!;
        (await admin.GetFromJsonAsync<JsonElement>($"/api/v1/documents/by-reference/{reference}", Ct)).GetProperty("id").GetGuid().ShouldBe(id);
        (await (await api.ClientAsAsync("md")).GetAsync($"/api/v1/documents/by-reference/{reference.ToLowerInvariant()}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var vpXId = (await api.CreateClient().GetFromJsonAsync<List<ApiFactory.DevUser>>("/api/v1/dev/users", Ct))!.Single(u => u.Key == "vp-excluded").Id;
        (await admin.PostAsJsonAsync($"/api/v1/documents/{id}/access", new { principalKind = "User", principalId = vpXId, effect = "Exclude", reason = "conflict" }, Ct)).EnsureSuccessStatusCode();
        var hidden = await (await api.ClientAsAsync("vp-excluded")).GetAsync($"/api/v1/documents/by-reference/{reference}", Ct);
        var unknown = await admin.GetAsync("/api/v1/documents/by-reference/DOC-1999-999999", Ct);
        var junk = await admin.GetAsync($"/api/v1/documents/by-reference/{new string('x', 60)}", Ct);
        hidden.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        unknown.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        junk.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        static async Task<string> WithoutTrace(HttpResponseMessage r) =>
            System.Text.RegularExpressions.Regex.Replace(await r.Content.ReadAsStringAsync(Ct), "\"traceId\":\"[^\"]*\"", "");
        var body = await WithoutTrace(hidden);
        body.ShouldBe(await WithoutTrace(unknown));   // identical: nothing about the hidden document leaks
        body.ShouldNotContain("QR lookup");
    }
}
