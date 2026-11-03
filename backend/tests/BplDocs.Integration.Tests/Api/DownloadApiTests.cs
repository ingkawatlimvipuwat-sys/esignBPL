using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;
using static BplDocs.Integration.Tests.Api.DocumentApiTests;

namespace BplDocs.Integration.Tests.Api;

public class DownloadApiTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private sealed record Detail(Guid Id, List<V> Versions);
    private sealed record V(int Number, List<F> Files);
    private sealed record F(Guid Id, string Sha256);

    private async Task<(HttpClient Creator, Guid DocId, Guid FileId)> NewAsync(string key, string text = "x")
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var created = await (await RegisterAsync(creator, fin, memo, TestPdfs.WithText(text), key)).Content.ReadFromJsonAsync<Created>(Ct);
        var detail = await creator.GetFromJsonAsync<Detail>($"/api/v1/documents/{created!.Id}", Ct);
        return (creator, created.Id, detail!.Versions.Single().Files.Single().Id);
    }

    [Fact]
    public async Task Allowed_user_downloads_exact_bytes_with_no_store_and_audit()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var pdf = TestPdfs.WithText("download me");
        var created = await (await RegisterAsync(creator, fin, memo, pdf, "dl-1")).Content.ReadFromJsonAsync<Created>(Ct);
        var detail = await creator.GetFromJsonAsync<Detail>($"/api/v1/documents/{created!.Id}", Ct);
        var file = detail!.Versions.Single().Files.Single();

        var r = await creator.GetAsync($"/api/v1/documents/{created.Id}/files/{file.Id}", Ct);
        r.StatusCode.ShouldBe(HttpStatusCode.OK);
        r.Headers.CacheControl!.NoStore.ShouldBeTrue();
        r.Content.Headers.ContentType!.MediaType.ShouldBe("application/pdf");
        r.Headers.GetValues("X-Content-Type-Options").ShouldContain("nosniff");
        r.Content.Headers.ContentDisposition!.DispositionType.ShouldBe("attachment");
        var bytes = await r.Content.ReadAsByteArrayAsync(Ct);
        Convert.ToHexStringLower(SHA256.HashData(bytes)).ShouldBe(file.Sha256);

        var activity = await creator.GetStringAsync($"/api/v1/documents/{created.Id}/activity", Ct);
        activity.ShouldContain("document.downloaded");
    }

    [Fact]
    public async Task Inline_preview_is_sandboxed_and_audited_separately()
    {
        var (creator, docId, fileId) = await NewAsync("dl-3");
        var r = await creator.GetAsync($"/api/v1/documents/{docId}/files/{fileId}?disposition=inline", Ct);
        r.StatusCode.ShouldBe(HttpStatusCode.OK);
        r.Content.Headers.ContentDisposition!.DispositionType.ShouldBe("inline");
        r.Headers.GetValues("Content-Security-Policy").ShouldContain("sandbox");
        var activity = await creator.GetStringAsync($"/api/v1/documents/{docId}/activity", Ct);
        activity.ShouldContain("document.previewed");
        activity.ShouldNotContain("document.downloaded");
    }

    [Fact]
    public async Task Unknown_disposition_is_400_and_not_audited()
    {
        var (creator, docId, fileId) = await NewAsync("dl-4");
        (await creator.GetAsync($"/api/v1/documents/{docId}/files/{fileId}?disposition=evil", Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await creator.GetStringAsync($"/api/v1/documents/{docId}/activity", Ct)).ShouldNotContain("document.downloaded");
    }

    [Fact]
    public async Task File_of_another_document_or_unknown_file_is_404()
    {
        var (creator, docA, _) = await NewAsync("dl-5");
        var (_, _, fileB) = await NewAsync("dl-6");
        (await creator.GetAsync($"/api/v1/documents/{docA}/files/{fileB}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await creator.GetAsync($"/api/v1/documents/{docA}/files/{Guid.NewGuid()}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Stranger_gets_404_for_file_url()
    {
        var (_, docId, fileId) = await NewAsync("dl-2");
        var stranger = await api.ClientAsAsync("employee");
        (await stranger.GetAsync($"/api/v1/documents/{docId}/files/{fileId}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
