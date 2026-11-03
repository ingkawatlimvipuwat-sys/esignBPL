using System.Net;
using System.Net.Http.Json;
using BplDocs.Integration.Tests.Infrastructure;
using Shouldly;
using static BplDocs.Integration.Tests.Api.DocumentApiTests;

namespace BplDocs.Integration.Tests.Api;

public class SearchApiTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly DocumentApiTests _docs = new(api);

    [Fact]
    public async Task Search_finds_text_inside_pdf_and_returns_excerpt()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        await RegisterAsync(creator, fin, memo, TestPdfs.WithText("We propose to reallocate the remaining travel allowance to training."), "s-1", "Budget memo");
        var page = await creator.GetFromJsonAsync<Page>("/api/v1/documents?q=allowance", Ct);
        var hit = page!.Items.ShouldHaveSingleItem();
        hit.Excerpt.ShouldNotBeNull();
        hit.Excerpt.ShouldContain("allowance");
        hit.Excerpt.Length.ShouldBeLessThanOrEqualTo("allowance".Length + 2 * 60 + 2);
    }

    [Fact]
    public async Task Search_matches_title_reference_and_tags_case_insensitively()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var created = await RegisterOkAsync(creator, fin, memo, TestPdfs.WithText("plain"), "Quokka procurement", ["Marsupial-Tag"]);
        (await creator.GetFromJsonAsync<Page>("/api/v1/documents?q=QUOKKA", Ct))!.Items.ShouldContain(i => i.Id == created.Id);
        (await creator.GetFromJsonAsync<Page>("/api/v1/documents?q=" + created.Reference.ToLowerInvariant(), Ct))!.Items.ShouldContain(i => i.Id == created.Id);
        (await creator.GetFromJsonAsync<Page>("/api/v1/documents?q=marsupial", Ct))!.Items.ShouldContain(i => i.Id == created.Id);
        (await creator.GetFromJsonAsync<Page>("/api/v1/documents?tag=Marsupial-Tag", Ct))!.Items.ShouldContain(i => i.Id == created.Id);
        (await creator.GetFromJsonAsync<Page>("/api/v1/documents?tag=marsupial-tag", Ct))!.Items.ShouldContain(i => i.Id == created.Id);   // case-insensitive exact
        (await creator.GetFromJsonAsync<Page>("/api/v1/documents?tag=marsupial", Ct))!.Total.ShouldBe(0);                                 // exact, not substring
        (await creator.GetFromJsonAsync<Page>("/api/v1/documents?tag=" + Uri.EscapeDataString("marsupial-%"), Ct))!.Total.ShouldBe(0);   // no wildcards
    }

    [Fact]
    public async Task Like_metacharacters_in_the_query_are_literal()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        await RegisterOkAsync(creator, fin, memo, TestPdfs.WithText("plain"), "Plainly titled");
        (await creator.GetFromJsonAsync<Page>("/api/v1/documents?q=Pl_inly", Ct))!.Total.ShouldBe(0);
        (await creator.GetFromJsonAsync<Page>("/api/v1/documents?q=" + Uri.EscapeDataString("%"), Ct))!.Total.ShouldBe(0);
        (await creator.GetFromJsonAsync<Page>("/api/v1/documents?q=" + Uri.EscapeDataString("\\"), Ct))!.Total.ShouldBe(0);
        (await creator.GetFromJsonAsync<Page>("/api/v1/documents?q=Plainly", Ct))!.Total.ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task Counts_and_results_exclude_documents_the_actor_cannot_see()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        await RegisterAsync(creator, fin, memo, TestPdfs.WithText("zebra-unique-term"), "s-2", "Zebra memo");
        var stranger = await api.ClientAsAsync("employee");
        var page = await stranger.GetFromJsonAsync<Page>("/api/v1/documents?q=zebra", Ct);
        page!.Total.ShouldBe(0);
        page.Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task Excluded_vp_cannot_find_a_document_by_title_reference_or_text_but_md_and_other_vp_can()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var created = await RegisterOkAsync(creator, fin, memo, TestPdfs.WithText("narwhal-secret-clause"), "Okapi confidential memo");
        await _docs.Exclude(created.Id, "vp-excluded", "creator");

        var excluded = await api.ClientAsAsync("vp-excluded");
        foreach (var q in new[] { "okapi", created.Reference, "narwhal-secret" })
        {
            var p = await excluded.GetFromJsonAsync<Page>("/api/v1/documents?q=" + Uri.EscapeDataString(q), Ct);
            p!.Total.ShouldBe(0); p.Items.ShouldBeEmpty();
        }
        (await excluded.GetFromJsonAsync<Page>("/api/v1/documents?pageSize=100&sort=createdAt_desc", Ct))!.Items.ShouldNotContain(i => i.Id == created.Id);
        foreach (var who in new[] { "md", "vp" })
        {
            var c = await api.ClientAsAsync(who);
            var p = await c.GetFromJsonAsync<Page>("/api/v1/documents?q=okapi", Ct);
            p!.Items.ShouldContain(i => i.Id == created.Id);
            (await c.GetFromJsonAsync<Page>("/api/v1/documents?q=narwhal-secret", Ct))!.Items.Single(i => i.Id == created.Id).Excerpt!.ShouldContain("narwhal-secret");
        }
    }

    [Fact]
    public async Task Pagination_total_counts_all_visible_matches_and_pages_do_not_overlap()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var tag = "pg" + Guid.NewGuid().ToString("N")[..8];
        var ids = new List<Guid>();
        for (var i = 0; i < 3; i++) ids.Add((await RegisterOkAsync(creator, fin, memo, TestPdfs.WithText("page " + i), "Paged " + i, [tag])).Id);
        var p1 = await creator.GetFromJsonAsync<Page>($"/api/v1/documents?tag={tag}&pageSize=2&page=1&sort=createdAt_desc", Ct);
        var p2 = await creator.GetFromJsonAsync<Page>($"/api/v1/documents?tag={tag}&pageSize=2&page=2&sort=createdAt_desc", Ct);
        p1!.Total.ShouldBe(3); p2!.Total.ShouldBe(3);
        p1.Items.Count.ShouldBe(2); p2.Items.Count.ShouldBe(1);
        p1.Items.Concat(p2.Items).Select(i => i.Id).Distinct().Count().ShouldBe(3);
        p1.Items[0].Id.ShouldBe(ids[2]);   // newest first
        // an unrelated employee sees none of them and a total of 0
        (await (await api.ClientAsAsync("employee")).GetFromJsonAsync<Page>($"/api/v1/documents?tag={tag}", Ct))!.Total.ShouldBe(0);
        // out-of-range page size is clamped, unknown sort is rejected
        (await creator.GetFromJsonAsync<Page>($"/api/v1/documents?tag={tag}&pageSize=1000", Ct))!.PageSize.ShouldBe(100);
        (await creator.GetAsync("/api/v1/documents?sort=title_desc", Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        foreach (var bad in new[] { "0", "-1", "10001", "2147483647" })
        {
            var r = await creator.GetAsync($"/api/v1/documents?page={bad}", Ct);
            r.StatusCode.ShouldBe(HttpStatusCode.BadRequest, bad);
            (await r.Content.ReadAsStringAsync(Ct)).ShouldContain("invalid_page");
        }
        (await creator.GetAsync("/api/v1/my/requests?page=2147483647", Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Filters_narrow_the_result()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, legal, memo) = await LookupsAsync(creator);
        var tag = "flt" + Guid.NewGuid().ToString("N")[..8];
        var created = await RegisterOkAsync(creator, fin, memo, TestPdfs.WithText("f"), "Filtered", [tag]);
        (await creator.GetFromJsonAsync<Page>($"/api/v1/documents?tag={tag}&departmentId={fin}&status=Draft&classification=Confidential&signatureMethod=None&provenance=Registered&dateFrom=2026-10-01&dateTo=2026-10-31", Ct))!
            .Items.ShouldContain(i => i.Id == created.Id);
        (await creator.GetFromJsonAsync<Page>($"/api/v1/documents?tag={tag}&departmentId={legal}", Ct))!.Total.ShouldBe(0);
        (await creator.GetFromJsonAsync<Page>($"/api/v1/documents?tag={tag}&status=Registered", Ct))!.Total.ShouldBe(0);
        (await creator.GetFromJsonAsync<Page>($"/api/v1/documents?tag={tag}&dateFrom=2026-11-01", Ct))!.Total.ShouldBe(0);
    }

    [Fact]
    public async Task Thai_title_is_searchable_by_substring()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        await RegisterAsync(creator, fin, memo, TestPdfs.WithText("x"), "s-3", "ปรับงบประมาณค่าเดินทางไตรมาส 4");
        var page = await creator.GetFromJsonAsync<Page>("/api/v1/documents?q=" + Uri.EscapeDataString("ค่าเดินทาง"), Ct);
        page!.Items.ShouldContain(i => i.Title.Contains("ค่าเดินทาง"));
    }
}
