using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using BplDocs.Domain.Access;
using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace BplDocs.Integration.Tests.Api;

public class DocumentApiTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static MultipartFormDataContent Form(byte[] pdf, object? metadata, string fileName = "q4.pdf")
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(pdf); file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", fileName);
        if (metadata is not null) form.Add(JsonContent.Create(metadata), "metadata");
        return form;
    }

    internal static object Metadata(Guid deptId, Guid typeId, string title, string[]? tags = null) => new
    {
        title, departmentId = deptId, typeId, documentDate = "2026-10-31", documentDateUnknown = false,
        classification = "Confidential", signatureMethod = "None", provenance = "Registered", tags = tags ?? new[] { "budget" },
    };

    internal static async Task<HttpResponseMessage> RegisterAsync(HttpClient c, Guid deptId, Guid typeId, byte[] pdf, string key,
        string title = "Q4 travel budget reallocation", string[]? tags = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/documents") { Content = Form(pdf, Metadata(deptId, typeId, title, tags)) };
        req.Headers.Add("Idempotency-Key", key);
        return await c.SendAsync(req, Ct);
    }

    internal static async Task<Created> RegisterOkAsync(HttpClient c, Guid deptId, Guid typeId, byte[] pdf, string title, string[]? tags = null)
    {
        var r = await RegisterAsync(c, deptId, typeId, pdf, "k-" + Guid.NewGuid().ToString("N"), title, tags);
        r.StatusCode.ShouldBe(HttpStatusCode.Created, await r.Content.ReadAsStringAsync(Ct));
        return (await r.Content.ReadFromJsonAsync<Created>(Ct))!;
    }

    internal static async Task<(Guid fin, Guid legal, Guid memo)> LookupsAsync(HttpClient c)
    {
        var depts = await c.GetFromJsonAsync<List<IdCode>>("/api/v1/departments", Ct);
        var types = await c.GetFromJsonAsync<List<IdKey>>("/api/v1/document-types", Ct);
        return (depts!.Single(d => d.Code == "FIN").Id, depts!.Single(d => d.Code == "LEG").Id, types!.Single(t => t.Key == "memo").Id);
    }

    internal async Task<Guid> UserIdAsync(string key) =>
        (await api.CreateClient().GetFromJsonAsync<List<ApiFactory.DevUser>>("/api/v1/dev/users", Ct))!.Single(u => u.Key == key).Id;

    internal sealed record IdCode(Guid Id, string Code);
    internal sealed record IdKey(Guid Id, string Key);
    internal sealed record Created(Guid Id, string Reference);
    internal sealed record Page(List<Item> Items, int Total, int PageSize);
    internal sealed record Item(Guid Id, string Reference, string Title, string? Excerpt);

    /// Strips per-request fields so a not-found for a missing document and for a hidden one can be compared byte for byte.
    private static async Task<string> NeutralBodyAsync(HttpResponseMessage r)
    {
        var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(Ct)).RootElement;
        return string.Join("|", doc.EnumerateObject().Where(p => p.Name != "traceId").OrderBy(p => p.Name).Select(p => p.Name + "=" + p.Value));
    }

    [Fact]
    public async Task Creator_registers_and_sees_document_unrelated_employee_gets_neutral_404()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var r = await RegisterAsync(creator, fin, memo, TestPdfs.WithText("hello"), "doc-api-1");
        r.StatusCode.ShouldBe(HttpStatusCode.Created);
        r.Headers.CacheControl!.NoStore.ShouldBeTrue();
        var created = await r.Content.ReadFromJsonAsync<Created>(Ct);
        created!.Reference.ShouldNotBeNullOrWhiteSpace();
        (await creator.GetAsync($"/api/v1/documents/{created.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);

        var stranger = await api.ClientAsAsync("employee");
        var denied = await stranger.GetAsync($"/api/v1/documents/{created.Id}", Ct);
        var missing = await stranger.GetAsync($"/api/v1/documents/{Guid.NewGuid()}", Ct);
        denied.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        missing.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await NeutralBodyAsync(denied)).ShouldBe(await NeutralBodyAsync(missing));
        (await NeutralBodyAsync(denied)).ShouldContain("type=not_found");
    }

    [Fact]
    public async Task Cannot_register_into_department_without_membership()
    {
        var creator = await api.ClientAsAsync("creator");
        var (_, legal, memo) = await LookupsAsync(creator);
        var r = await RegisterAsync(creator, legal, memo, TestPdfs.WithText("x"), "doc-api-2");
        r.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await r.Content.ReadAsStringAsync(Ct)).ShouldContain("forbidden_department");
    }

    [Fact]
    public async Task Retry_with_same_key_returns_same_document_and_different_content_conflicts()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var pdf = TestPdfs.WithText("retry");
        var a = await (await RegisterAsync(creator, fin, memo, pdf, "doc-api-3")).Content.ReadFromJsonAsync<Created>(Ct);
        var second = await RegisterAsync(creator, fin, memo, pdf, "doc-api-3");
        second.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await second.Content.ReadFromJsonAsync<Created>(Ct))!.Id.ShouldBe(a!.Id);
        var other = await RegisterAsync(creator, fin, memo, TestPdfs.WithText("different"), "doc-api-3");
        other.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var body = await other.Content.ReadFromJsonAsync<JsonElement>(Ct);
        body.GetProperty("type").GetString().ShouldBe("idempotency_key_reused");
        body.GetProperty("id").GetGuid().ShouldBe(a.Id);
        body.GetProperty("reference").GetString().ShouldBe(a.Reference);
    }

    [Fact]
    public async Task Rejected_upload_returns_422_with_reason()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var r = await RegisterAsync(creator, fin, memo, TestPdfs.NotAPdf, "doc-api-4");
        r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        var body = await r.Content.ReadAsStringAsync(Ct);
        body.ShouldContain("upload_rejected");
        body.ShouldContain("not_pdf");
    }

    [Fact]
    public async Task Missing_idempotency_key_malformed_metadata_and_missing_file_are_400()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        using (var noKey = new HttpRequestMessage(HttpMethod.Post, "/api/v1/documents") { Content = Form(TestPdfs.WithText("x"), Metadata(fin, memo, "t")) })
        {
            var r = await creator.SendAsync(noKey, Ct);
            r.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await r.Content.ReadAsStringAsync(Ct)).ShouldContain("idempotency_key_required");
        }
        using (var badJson = new HttpRequestMessage(HttpMethod.Post, "/api/v1/documents"))
        {
            var form = Form(TestPdfs.WithText("x"), null);
            form.Add(new StringContent("{not json"), "metadata");
            badJson.Content = form; badJson.Headers.Add("Idempotency-Key", "k-bad-json");
            (await creator.SendAsync(badJson, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }
        using (var notMultipart = new HttpRequestMessage(HttpMethod.Post, "/api/v1/documents") { Content = JsonContent.Create(new { a = 1 }) })
        {
            notMultipart.Headers.Add("Idempotency-Key", "k-json");
            (await creator.SendAsync(notMultipart, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }
        using (var noFile = new HttpRequestMessage(HttpMethod.Post, "/api/v1/documents"))
        {
            var form = new MultipartFormDataContent { { JsonContent.Create(Metadata(fin, memo, "t")), "metadata" } };
            noFile.Content = form; noFile.Headers.Add("Idempotency-Key", "k-nofile");
            (await creator.SendAsync(noFile, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }
    }

    [Fact]
    public async Task Invalid_metadata_returns_422_with_field_errors()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        async Task<JsonElement> Post(object meta, string key)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/documents") { Content = Form(TestPdfs.WithText("x"), meta) };
            req.Headers.Add("Idempotency-Key", key);
            var r = await creator.SendAsync(req, Ct);
            r.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
            return JsonDocument.Parse(await r.Content.ReadAsStringAsync(Ct)).RootElement.GetProperty("errors");
        }
        // date neither given nor declared unknown
        (await Post(new { title = "t", departmentId = fin, typeId = memo, documentDateUnknown = false, classification = "Confidential", signatureMethod = "None" }, "k-v1"))
            .GetProperty("documentDate")[0].GetString().ShouldBe("required_or_unknown");
        // service-level validation: empty title
        (await Post(new { title = "  ", departmentId = fin, typeId = memo, documentDate = "2026-01-01", documentDateUnknown = false, classification = "Confidential", signatureMethod = "None" }, "k-v2"))
            .GetProperty("title")[0].GetString().ShouldBe("invalid");
        // explicitly unknown date is accepted
        using var ok = new HttpRequestMessage(HttpMethod.Post, "/api/v1/documents") { Content = Form(TestPdfs.WithText("x"),
            new { title = "Undated", departmentId = fin, typeId = memo, documentDateUnknown = true, classification = "GeneralInternal", signatureMethod = "AlreadySigned", provenance = "Imported",
                importFacts = new { signatoriesUnknown = true, signingDateUnknown = true, custodian = "Records room", location = "Box 3" } }) };
        ok.Headers.Add("Idempotency-Key", "k-v3");
        (await creator.SendAsync(ok, Ct)).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Theory]
    [InlineData("classification", 2)]
    [InlineData("classification", 99)]
    [InlineData("classification", "99")]
    [InlineData("classification", "Nonsense")]
    [InlineData("signatureMethod", 1)]
    [InlineData("signatureMethod", "Nonsense")]
    [InlineData("provenance", 1)]
    [InlineData("provenance", "Nonsense")]
    public async Task Integer_or_undefined_enum_values_in_metadata_are_rejected(string field, object value)
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var meta = JsonSerializer.SerializeToNode(Metadata(fin, memo, "enum test"))!.AsObject();
        meta[field] = JsonSerializer.SerializeToNode(value);
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/v1/documents") { Content = Form(TestPdfs.WithText("x"), meta) };
        req.Headers.Add("Idempotency-Key", "enum-" + Guid.NewGuid().ToString("N"));
        var status = (await creator.SendAsync(req, Ct)).StatusCode;
        (status is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity).ShouldBeTrue(status.ToString());
    }

    [Fact]
    public async Task Integer_classification_on_confirm_is_rejected()
    {
        var admin = await api.ClientAsAsync("fin-admin");
        var r = await admin.PostAsJsonAsync($"/api/v1/documents/{Guid.NewGuid()}/confirm", new { signatureMethod = "Electronic", classification = 2, expectedVersion = 0 }, Ct);
        (r.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity).ShouldBeTrue(r.StatusCode.ToString());
    }

    [Fact]
    public async Task Owner_change_is_audited_for_managers_only()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var created = await RegisterOkAsync(creator, fin, memo, TestPdfs.WithText("own"), "Owner change");
        var admin = await api.ClientAsAsync("fin-admin");
        var detail = await admin.GetFromJsonAsync<DetailVersion>($"/api/v1/documents/{created.Id}", Ct);
        var newOwner = await UserIdAsync("employee");
        await RouteKit.ReadyRouteAsync(api, created.Id);
        (await admin.PostAsJsonAsync($"/api/v1/documents/{created.Id}/confirm", new { signatureMethod = "Electronic", classification = "Confidential", ownerId = newOwner, expectedVersion = detail!.ConcurrencyToken }, Ct)).EnsureSuccessStatusCode();

        await using (var db = BplDocsDbContext.Create(api.ConnectionString))
        {
            var summary = (await db.AuditEvents.SingleAsync(e => e.DocumentId == created.Id && e.EventType == "document.confirmed", Ct)).SummaryJson;
            summary.ShouldContain("ownerFrom");
            summary.ShouldContain(newOwner.ToString());
        }
        JsonElement Confirmed(JsonElement a) => a.EnumerateArray().First(e => e.GetProperty("eventType").GetString() == "document.confirmed").GetProperty("summary");
        Confirmed(await admin.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{created.Id}/activity", Ct)).TryGetProperty("ownerTo", out _).ShouldBeTrue();
        Confirmed(await creator.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{created.Id}/activity", Ct)).TryGetProperty("ownerTo", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task Oversized_bodies_and_files_get_413()
    {
        await using var small = new ApiFactory { MaxUploadBytes = 1024 };
        await small.InitializeAsync();
        var ct = Ct;
        var c = await small.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(c);
        // body far above the multipart limit
        var huge = await RegisterAsync(c, fin, memo, new byte[2 * 1024 * 1024], "big-1");
        huge.StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
        (await huge.Content.ReadAsStringAsync(ct)).ShouldContain("payload_too_large");
        // file above MaxBytes but body within the framing allowance
        var over = await RegisterAsync(c, fin, memo, new byte[4096], "big-2");
        over.StatusCode.ShouldBe(HttpStatusCode.RequestEntityTooLarge);
    }

    [Fact]
    public async Task Dept_admin_confirms_draft_with_concurrency_check()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var created = await (await RegisterAsync(creator, fin, memo, TestPdfs.WithText("c"), "doc-api-5")).Content.ReadFromJsonAsync<Created>(Ct);
        var admin = await api.ClientAsAsync("fin-admin");
        var detail = await admin.GetFromJsonAsync<DetailVersion>($"/api/v1/documents/{created!.Id}", Ct);
        detail!.Status.ShouldBe("Draft");
        await RouteKit.ReadyRouteAsync(api, created.Id);
        (await admin.PostAsJsonAsync($"/api/v1/documents/{created.Id}/confirm", new { signatureMethod = "Electronic", classification = "Confidential", ownerId = (Guid?)null, expectedVersion = detail.ConcurrencyToken + 1 }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await creator.PostAsJsonAsync($"/api/v1/documents/{created.Id}/confirm", new { signatureMethod = "Electronic", classification = "Confidential", expectedVersion = 0 }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var ok = await admin.PostAsJsonAsync($"/api/v1/documents/{created.Id}/confirm", new { signatureMethod = "Electronic", classification = "HighlyRestricted", ownerId = (Guid?)null, expectedVersion = detail.ConcurrencyToken }, Ct);
        ok.StatusCode.ShouldBe(HttpStatusCode.OK);
        var after = await admin.GetFromJsonAsync<DetailVersion>($"/api/v1/documents/{created.Id}", Ct);
        after!.Status.ShouldBe("InProgress");
        after.Classification.ShouldBe("HighlyRestricted");
        // already confirmed -> not a draft any more
        (await admin.PostAsJsonAsync($"/api/v1/documents/{created.Id}/confirm", new { signatureMethod = "Electronic", classification = "Confidential", expectedVersion = after.ConcurrencyToken }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Conflict);

        await using var db = BplDocsDbContext.Create(api.ConnectionString);
        (await db.AuditEvents.CountAsync(e => e.DocumentId == created.Id && e.EventType == "document.confirmed", Ct)).ShouldBe(1);
        (await db.OutboxMessages.Where(m => m.Type == "DocumentRegistrationConfirmed").ToListAsync(Ct)).Count(m => m.PayloadJson.Contains(created.Id.ToString())).ShouldBe(1);
    }
    internal sealed record DetailVersion(Guid Id, uint ConcurrencyToken, string Status, string Classification);

    [Fact]
    public async Task Detail_lists_versions_and_permission_hints_and_activity_is_newest_first()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var created = await RegisterOkAsync(creator, fin, memo, TestPdfs.WithText("v1 text"), "Versioned memo");
        using var req = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/documents/{created.Id}/versions") { Content = Form(TestPdfs.WithText("v2 text"), null, "v2.pdf") };
        req.Headers.Add("Idempotency-Key", "ver-1");
        var added = await creator.SendAsync(req, Ct);
        added.StatusCode.ShouldBe(HttpStatusCode.Created);
        (await added.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("number").GetInt32().ShouldBe(2);

        var detail = (await creator.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{created.Id}", Ct));
        detail.GetProperty("versions").GetArrayLength().ShouldBe(2);
        var v2 = detail.GetProperty("versions")[0];
        v2.GetProperty("number").GetInt32().ShouldBe(2);
        v2.GetProperty("files")[0].GetProperty("hasExtractableText").GetBoolean().ShouldBeTrue();
        v2.GetProperty("manifestSha256").GetString().ShouldNotBeNullOrEmpty();
        detail.GetProperty("permissions").GetProperty("canAddVersion").GetBoolean().ShouldBeTrue();
        detail.GetProperty("permissions").GetProperty("canConfirm").GetBoolean().ShouldBeFalse();

        var activity = await creator.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{created.Id}/activity", Ct);
        activity[0].GetProperty("eventType").GetString().ShouldBe("document.version_added");
        activity[1].GetProperty("eventType").GetString().ShouldBe("document.registered");
        activity[0].GetProperty("actorDisplayName").GetString().ShouldBe("Pim S.");

        var stranger = await api.ClientAsAsync("employee");
        using var denied = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/documents/{created.Id}/versions") { Content = Form(TestPdfs.WithText("v3"), null) };
        denied.Headers.Add("Idempotency-Key", "ver-2");
        (await stranger.SendAsync(denied, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Excluded_vp_gets_404_on_detail_activity_confirm_and_version_upload_while_md_and_vp_can_read()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var created = await RegisterOkAsync(creator, fin, memo, TestPdfs.WithText("hidden text"), "Hidden from one VP");
        await Exclude(created.Id, "vp-excluded", "creator");

        var excluded = await api.ClientAsAsync("vp-excluded");
        (await excluded.GetAsync($"/api/v1/documents/{created.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await excluded.GetAsync($"/api/v1/documents/{created.Id}/activity", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await excluded.PostAsJsonAsync($"/api/v1/documents/{created.Id}/confirm", new { signatureMethod = "Electronic", classification = "Confidential", expectedVersion = 0 }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        using var upload = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/documents/{created.Id}/versions") { Content = Form(TestPdfs.WithText("excluded v2"), null, "v2.pdf") };
        (await excluded.SendAsync(upload, Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        foreach (var who in new[] { "md", "vp" })
        {
            var c = await api.ClientAsAsync(who);
            (await c.GetAsync($"/api/v1/documents/{created.Id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
            (await c.GetAsync($"/api/v1/documents/{created.Id}/activity", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task Activity_shows_access_changes_to_viewers_hides_exclusion_requests_and_summaries_are_allow_listed()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var created = await RegisterOkAsync(creator, fin, memo, TestPdfs.WithText("a"), "Activity filter");
        var excludedUser = await UserIdAsync("vp-excluded");
        await using (var db = BplDocsDbContext.Create(api.ConnectionString))
        {
            var admin0 = await UserIdAsync("fin-admin");
            BplDocs.Infrastructure.Audit.AuditWriter.Record(db, admin0, "access.excluded", created.Id, "c-test", new { principalId = excludedUser, reason = "secret" });
            BplDocs.Infrastructure.Audit.AuditWriter.Record(db, admin0, "exclusion.requested", created.Id, "c-test", new { targetUserId = excludedUser, reason = "pending" });
            BplDocs.Infrastructure.Audit.AuditWriter.Record(db, admin0, "document.confirmed", created.Id, "c-test", new { reference = created.Reference, secretNote = "x" });
            await db.SaveChangesAsync(Ct);
        }
        // D-022/D-033: every viewer sees access changes in full (who, whom, why); pending exclusion requests stay manager-only (D-023).
        var asCreator = await creator.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{created.Id}/activity", Ct);
        var types = asCreator.EnumerateArray().Select(e => e.GetProperty("eventType").GetString()).ToList();
        types.ShouldContain("access.excluded");
        types.ShouldNotContain("exclusion.requested");
        var excluded = asCreator.EnumerateArray().First(e => e.GetProperty("eventType").GetString() == "access.excluded");
        excluded.GetProperty("summary").GetProperty("reason").GetString().ShouldBe("secret");
        var confirmed = asCreator.EnumerateArray().First(e => e.GetProperty("eventType").GetString() == "document.confirmed");
        confirmed.GetProperty("summary").TryGetProperty("secretNote", out _).ShouldBeFalse();
        confirmed.GetProperty("summary").GetProperty("reference").GetString().ShouldBe(created.Reference);

        var admin = await api.ClientAsAsync("fin-admin");
        var asAdmin = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{created.Id}/activity", Ct);
        asAdmin.EnumerateArray().ShouldContain(e => e.GetProperty("eventType").GetString() == "exclusion.requested");
    }

    [Fact]
    public async Task My_requests_filters_by_status_bucket_with_counts_and_pages()
    {
        var creator = await api.ClientAsAsync("creator");
        var admin = await api.ClientAsAsync("fin-admin");
        var (fin, _, memo) = await LookupsAsync(creator);
        var a = await RegisterOkAsync(creator, fin, memo, TestPdfs.WithText("mr-a"), "Mine A " + Guid.NewGuid().ToString("N")[..6]);
        var b = await RegisterOkAsync(creator, fin, memo, TestPdfs.WithText("mr-b"), "Mine B " + Guid.NewGuid().ToString("N")[..6]);
        await RouteKit.ReadyRouteAsync(api, b.Id);
        var detail = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/documents/{b.Id}", Ct);
        (await admin.PostAsJsonAsync($"/api/v1/documents/{b.Id}/confirm", new { signatureMethod = "Electronic", classification = "GeneralInternal", expectedVersion = detail.GetProperty("concurrencyToken").GetUInt32() }, Ct)).EnsureSuccessStatusCode();
        // In progress counts as not finished (Stage 3); the signer rejecting it makes it finished.
        (await (await api.ClientAsAsync("employee")).PostAsJsonAsync($"/api/v1/documents/{b.Id}/reject", new { reason = "not needed" }, Ct)).EnsureSuccessStatusCode();

        var all = await creator.GetFromJsonAsync<JsonElement>("/api/v1/my/requests", Ct);
        var counts = all.GetProperty("counts");
        counts.GetProperty("all").GetInt32().ShouldBe(all.GetProperty("total").GetInt32());
        counts.GetProperty("notFinished").GetInt32().ShouldBeGreaterThanOrEqualTo(1);
        counts.GetProperty("finished").GetInt32().ShouldBeGreaterThanOrEqualTo(1);
        (counts.GetProperty("notFinished").GetInt32() + counts.GetProperty("finished").GetInt32()).ShouldBe(counts.GetProperty("all").GetInt32());

        var open = await creator.GetFromJsonAsync<JsonElement>("/api/v1/my/requests?status=notFinished", Ct);
        open.GetProperty("items").EnumerateArray().ShouldAllBe(i => i.GetProperty("id").GetGuid() != b.Id);
        open.GetProperty("items").EnumerateArray().ShouldContain(i => i.GetProperty("id").GetGuid() == a.Id);
        open.GetProperty("total").GetInt32().ShouldBe(counts.GetProperty("notFinished").GetInt32());
        open.GetProperty("counts").GetProperty("all").GetInt32().ShouldBe(counts.GetProperty("all").GetInt32());   // counts ignore the filter

        var done = await creator.GetFromJsonAsync<JsonElement>("/api/v1/my/requests?status=finished", Ct);
        done.GetProperty("items").EnumerateArray().ShouldContain(i => i.GetProperty("id").GetGuid() == b.Id);
        done.GetProperty("total").GetInt32().ShouldBe(counts.GetProperty("finished").GetInt32());

        (await creator.GetFromJsonAsync<JsonElement>("/api/v1/my/requests?status=Registered", Ct)).GetProperty("items").EnumerateArray()
            .ShouldAllBe(i => i.GetProperty("status").GetString() == "Registered");
        var paged = await creator.GetFromJsonAsync<JsonElement>("/api/v1/my/requests?pageSize=1&page=2", Ct);
        paged.GetProperty("items").GetArrayLength().ShouldBe(1);
        paged.GetProperty("page").GetInt32().ShouldBe(2);
        (await creator.GetAsync("/api/v1/my/requests?status=bogus", Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var other = await (await api.ClientAsAsync("employee")).GetFromJsonAsync<JsonElement>("/api/v1/my/requests", Ct);
        other.GetProperty("counts").GetProperty("all").GetInt32().ShouldBe(0);
    }

    [Fact]
    public async Task My_requests_and_my_actions()
    {
        var creator = await api.ClientAsAsync("creator");
        var (fin, _, memo) = await LookupsAsync(creator);
        var created = await RegisterOkAsync(creator, fin, memo, TestPdfs.WithText("m"), "My request " + Guid.NewGuid().ToString("N")[..6]);

        var mine = await creator.GetFromJsonAsync<Page>("/api/v1/my/requests", Ct);
        mine!.Items[0].Id.ShouldBe(created.Id);   // newest first
        var employeeMine = await (await api.ClientAsAsync("employee")).GetFromJsonAsync<Page>("/api/v1/my/requests", Ct);
        employeeMine!.Items.ShouldNotContain(i => i.Id == created.Id);

        var admin = await api.ClientAsAsync("fin-admin");
        var actions = await admin.GetFromJsonAsync<JsonElement>("/api/v1/my/actions", Ct);
        actions.GetProperty("items").EnumerateArray().ShouldContain(a => a.GetProperty("kind").GetString() == "confirm_registration" && a.GetProperty("documentId").GetGuid() == created.Id);
        actions.GetProperty("truncated").GetBoolean().ShouldBeFalse();
        var other = await (await api.ClientAsAsync("legal-employee")).GetFromJsonAsync<JsonElement>("/api/v1/my/actions", Ct);
        other.GetProperty("items").GetArrayLength().ShouldBe(0);
        var legalAdminless = await (await api.ClientAsAsync("creator")).GetFromJsonAsync<JsonElement>("/api/v1/my/actions", Ct);
        legalAdminless.GetProperty("items").GetArrayLength().ShouldBe(0);

        // a pending exclusion request on a managed document appears for the department admin only
        await using (var db = BplDocsDbContext.Create(api.ConnectionString))
        {
            db.ExclusionRequests.Add(new ExclusionRequest { Id = Guid.NewGuid(), DocumentId = created.Id, TargetUserId = await UserIdAsync("vp-excluded"),
                Reason = "conflict of interest", RequestedBy = await UserIdAsync("creator") });
            await db.SaveChangesAsync(Ct);
        }
        var again = await admin.GetFromJsonAsync<JsonElement>("/api/v1/my/actions", Ct);
        again.GetProperty("items").EnumerateArray().ShouldContain(a => a.GetProperty("kind").GetString() == "exclusion_request" && a.GetProperty("documentId").GetGuid() == created.Id);
        var creatorActions = await creator.GetFromJsonAsync<JsonElement>("/api/v1/my/actions", Ct);
        creatorActions.GetProperty("items").GetArrayLength().ShouldBe(0);

        // confirming removes the draft from the actions list
        await RouteKit.ReadyRouteAsync(api, created.Id);
        var detail = await admin.GetFromJsonAsync<DetailVersion>($"/api/v1/documents/{created.Id}", Ct);
        (await admin.PostAsJsonAsync($"/api/v1/documents/{created.Id}/confirm", new { signatureMethod = "Electronic", classification = "Confidential", expectedVersion = detail!.ConcurrencyToken }, Ct)).EnsureSuccessStatusCode();
        var final = await admin.GetFromJsonAsync<JsonElement>("/api/v1/my/actions", Ct);
        final.GetProperty("items").EnumerateArray().ShouldNotContain(a => a.GetProperty("kind").GetString() == "confirm_registration" && a.GetProperty("documentId").GetGuid() == created.Id);
    }

    internal async Task Exclude(Guid documentId, string excludedUserKey, string byKey)
    {
        await using var db = BplDocsDbContext.Create(api.ConnectionString);
        db.AccessEntries.Add(new AccessEntry { Id = Guid.NewGuid(), DocumentId = documentId, PrincipalKind = PrincipalKind.User,
            PrincipalId = await UserIdAsync(excludedUserKey), Effect = AccessEffect.Exclude, Reason = "test", CreatedBy = await UserIdAsync(byKey) });
        await db.SaveChangesAsync(Ct);
    }
}
