using System.Net;
using System.Net.Http.Json;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;
using static BplDocs.Integration.Tests.Api.DocumentApiTests;

namespace BplDocs.Integration.Tests.Api;

public class Stage1GateTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private sealed record Detail(Guid Id, List<V> Versions);
    private sealed record V(List<F> Files);
    private sealed record F(Guid Id);

    [Fact]
    public async Task Stage1_gate()
    {
        var ct = TestContext.Current.CancellationToken;
        var admin = await api.ClientAsAsync("fin-admin");
        var (fin, _, memo) = await LookupsAsync(admin);
        var created = await (await RegisterAsync(admin, fin, memo, TestPdfs.WithText("gate-term inside"), "gate-1", "Gate document")).Content.ReadFromJsonAsync<Created>(ct);
        var users = await admin.GetFromJsonAsync<List<ApiFactory.DevUser>>("/api/v1/dev/users", ct);
        var vpX = users!.Single(u => u.Key == "vp-excluded").Id;
        var employee = users!.Single(u => u.Key == "employee").Id;
        (await admin.PostAsJsonAsync($"/api/v1/documents/{created!.Id}/access", new { principalKind = "User", principalId = employee, effect = "Grant", reason = (string?)null }, ct)).EnsureSuccessStatusCode();
        (await admin.PostAsJsonAsync($"/api/v1/documents/{created.Id}/access", new { principalKind = "User", principalId = vpX, effect = "Exclude", reason = "gate" }, ct)).EnsureSuccessStatusCode();
        var detail = await admin.GetFromJsonAsync<Detail>($"/api/v1/documents/{created.Id}", ct);
        var fileUrl = $"/api/v1/documents/{created.Id}/files/{detail!.Versions[0].Files[0].Id}";

        // allowed user finds and downloads
        var allowed = await api.ClientAsAsync("employee");
        (await allowed.GetFromJsonAsync<Page>("/api/v1/documents?q=gate-term", ct))!.Items.ShouldContain(i => i.Id == created.Id);
        (await allowed.GetAsync(fileUrl, ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        // excluded VP: every surface
        var vp = await api.ClientAsAsync("vp-excluded");
        var list = await vp.GetFromJsonAsync<Page>("/api/v1/documents?q=gate", ct);
        list!.Items.ShouldNotContain(i => i.Id == created.Id);
        (await vp.GetFromJsonAsync<Page>("/api/v1/documents?q=" + created.Reference, ct))!.Total.ShouldBe(0);
        foreach (var url in new[] { $"/api/v1/documents/{created.Id}", fileUrl, fileUrl + "?disposition=inline",
                     $"/api/v1/documents/{created.Id}/activity", $"/api/v1/documents/{created.Id}/access", $"/api/v1/documents/{created.Id}/access/effective" })
            (await vp.GetAsync(url, ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound, url);
        (await vp.GetStringAsync("/api/v1/my/actions", ct)).ShouldNotContain(created.Reference);

        // MD sees it
        var md = await api.ClientAsAsync("md");
        (await md.GetAsync($"/api/v1/documents/{created.Id}", ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await md.GetAsync(fileUrl, ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
