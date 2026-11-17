using System.Net;
using System.Net.Http.Json;
using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Shouldly;
using static BplDocs.Integration.Tests.Api.RouteKit;

namespace BplDocs.Integration.Tests.Api;

/// Stage 3 task 7: the signing transaction.
public class SigningApiTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private Task<Guid> U(string key) => UserAsync(api, key);

    [Fact]
    public async Task Signer_signs_and_the_record_binds_person_version_time_and_intent()
    {
        var id = await StartedAsync(api, "Sign happy", "Ordered", [["employee"], ["vp"]]);
        var signer = await api.ClientAsAsync("employee");
        var before = DateTimeOffset.UtcNow.AddSeconds(-2);
        var r = await Sign(signer, id);
        r.StatusCode.ShouldBe(HttpStatusCode.Created, await r.Content.ReadAsStringAsync(Ct));
        var signed = (await r.Content.ReadFromJsonAsync<Signed>(Json, Ct))!;
        signed.Replayed.ShouldBeFalse(); signed.Status.ShouldBe("InProgress");
        signed.SignedAt.ShouldBeInRange(before, DateTimeOffset.UtcNow.AddSeconds(2));

        var route = await GetRoute(signer, id);
        route.Current!.Of(await U("employee")).State.ShouldBe("signed");
        route.Current.Of(await U("employee")).SignedAt.ShouldBe(signed.SignedAt);
        route.MyAssignment!.CanSign.ShouldBeFalse(); route.MyAssignment.SignBlockedReason.ShouldBe("already_signed");
        route.Current.Stages[1].Released.ShouldBeTrue();                        // ordered: next stage opens by itself

        var list = await EvidenceAsync(signer, id);
        list.ChainIntact.ShouldBeTrue();
        var e = list.Items.Single();
        e.SignerDisplayName.ShouldBe("Krit W."); e.VersionNumber.ShouldBe(1); e.RevisionNumber.ShouldBe(1); e.Stage.ShouldBe(1);
        e.Source.ShouldBe("Drawn"); e.IntentText.ShouldBe("I intend to sign this document."); e.AuthMethod.ShouldBe("dev");
        e.EvidenceSha256.ShouldBe(signed.EvidenceSha256); e.Field.ShouldNotBeNull();
        e.Strokes.GetProperty("strokes")[0].GetArrayLength().ShouldBe(24);

        await using var db = BplDocsDbContext.Create(api.ConnectionString);
        var row = await db.SignatureEvidence.AsNoTracking().SingleAsync(x => x.Id == signed.EvidenceId, Ct);
        row.EvidenceSha256.ShouldBe(EvidenceHasher.Hash(row.ToFacts()));       // recomputable from the stored row
        var version = await db.DocumentVersions.AsNoTracking().SingleAsync(v => v.Id == row.VersionId, Ct);
        row.ManifestSha256.ShouldBe(version.ManifestSha256);
        row.BasePdfSha256.ShouldBe((await db.FileArtifacts.AsNoTracking().SingleAsync(f => f.VersionId == version.Id, Ct)).Sha256);
        (await db.AuditEvents.AsNoTracking().CountAsync(a => a.DocumentId == id && a.EventType == "signature.recorded", Ct)).ShouldBe(1);
        (await db.OutboxMessages.AsNoTracking().Where(o => o.Type == "SignatureRecorded").ToListAsync(Ct)).Count(o => o.PayloadJson.Contains(id.ToString())).ShouldBe(1);
        (await EventsAsync(signer, id)).ShouldContain("signature.recorded");
    }

    [Fact]
    public async Task Retrying_with_the_same_key_returns_the_same_record_and_signs_once()
    {
        var id = await StartedAsync(api, "Sign replay", "Ordered", [["employee"]], isFinal: false);
        var signer = await api.ClientAsAsync("employee");
        await Reauth(signer);
        var route = await GetRoute(signer, id);
        var body = new { assignmentId = route.MyAssignment!.Id, versionId = route.Current!.VersionId, revisionId = route.Current.Id, manifestSha256 = route.Current.ManifestSha256,
            strokes = Strokes(), useStored = false, intentConfirmed = true, intentLanguage = "th" };
        var first = await SendSign(signer, id, body, "retry-key");
        first.StatusCode.ShouldBe(HttpStatusCode.Created);
        var again = await SendSign(signer, id, body, "retry-key");
        again.StatusCode.ShouldBe(HttpStatusCode.OK);
        var a = (await first.Content.ReadFromJsonAsync<Signed>(Json, Ct))!; var b = (await again.Content.ReadFromJsonAsync<Signed>(Json, Ct))!;
        b.Replayed.ShouldBeTrue(); b.EvidenceId.ShouldBe(a.EvidenceId); b.EvidenceSha256.ShouldBe(a.EvidenceSha256); b.SignedAt.ShouldBe(a.SignedAt);
        (await EvidenceAsync(signer, id)).Items.Count.ShouldBe(1);
        (await EvidenceAsync(signer, id)).Items[0].IntentText.ShouldBe(SigningIntentTh);

        // the same key with different content is refused; a new key cannot sign the same place twice
        await SendSign(signer, id, body with { strokes = Strokes(1) }, "retry-key").ShouldBeProblem(HttpStatusCode.Conflict, "idempotency_key_reused");
        await SendSign(signer, id, body, "another-key").ShouldBeProblem(HttpStatusCode.Conflict, "already_signed");
        (await EvidenceAsync(signer, id)).Items.Count.ShouldBe(1);
    }
    private const string SigningIntentTh = "ข้าพเจ้ามีเจตนาลงนามในเอกสารนี้";

    [Fact]
    public async Task Nobody_signs_before_their_stage_is_open_not_even_the_md()
    {
        var id = await StartedAsync(api, "Sign gate 2", "Ordered", [["employee"], ["md"]]);
        var md = await api.ClientAsAsync("md");
        await Sign(md, id).ShouldBeProblem(HttpStatusCode.Conflict, "not_released");
        (await EvidenceAsync(md, id)).Items.ShouldBeEmpty();
        await SignOk(api, "employee", id);
        await SignOk(api, "md", id);
    }

    [Fact]
    public async Task People_who_can_see_the_document_but_hold_no_place_cannot_sign()
    {
        var id = await StartedAsync(api, "Sign not assignee", "Ordered", [["employee"]]);
        var signer = await api.ClientAsAsync("employee");
        var theirs = (await GetRoute(signer, id)).MyAssignment!.Id;
        foreach (var key in new[] { "md", "vp", "fin-admin", "creator" })
        {
            var c = await api.ClientAsAsync(key);
            await Sign(c, id).ShouldBeProblem(HttpStatusCode.Forbidden, "forbidden");
            await Sign(c, id, change: b => { b["assignmentId"] = theirs; return b; }).ShouldBeProblem(HttpStatusCode.Forbidden, "forbidden");   // someone else's place
        }
        await SendSign(await api.ClientAsAsync("legal-employee"), id, new { assignmentId = theirs, versionId = Guid.NewGuid(), revisionId = Guid.NewGuid(), intentConfirmed = true })
            .ShouldBeProblem(HttpStatusCode.NotFound, "not_found");
        (await EvidenceAsync(signer, id)).Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task One_signer_cannot_use_another_signers_place()
    {
        var id = await StartedAsync(api, "Sign other place", "AnyOrder", [["employee", "vp"]]);
        var vpPlace = (await GetRoute(await api.ClientAsAsync("vp"), id)).MyAssignment!.Id;
        await Sign(await api.ClientAsAsync("employee"), id, change: b => { b["assignmentId"] = vpPlace; return b; }).ShouldBeProblem(HttpStatusCode.Forbidden, "not_assignee");
    }

    [Fact]
    public async Task Identity_must_have_been_confirmed_within_the_last_five_minutes()
    {
        var id = await StartedAsync(api, "Sign reauth", "Ordered", [["employee"]]);
        var signer = await api.ClientAsAsync("employee");
        await Sign(signer, id, reauth: false).ShouldBeProblem(HttpStatusCode.Unauthorized, "reauthentication_required");   // never confirmed
        await Reauth(signer, ageSeconds: 301);
        await Sign(signer, id, reauth: false).ShouldBeProblem(HttpStatusCode.Unauthorized, "reauthentication_required");   // too old
        (await EvidenceAsync(signer, id)).Items.ShouldBeEmpty();
        await Reauth(signer, ageSeconds: 290);
        (await Sign(signer, id, reauth: false)).StatusCode.ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task A_confirmation_made_as_one_user_does_not_carry_over_to_another()
    {
        var id = await StartedAsync(api, "Sign reauth user", "Ordered", [["employee"]]);
        var c = await api.ClientAsAsync("vp");
        await Reauth(c);
        // switch the same browser to the signer: the earlier confirmation must not count
        (await c.PostAsJsonAsync("/api/v1/dev/login", new { userId = await U("employee") }, Ct)).EnsureSuccessStatusCode();
        c.DefaultRequestHeaders.Remove("X-XSRF-TOKEN");
        c.DefaultRequestHeaders.Add("X-XSRF-TOKEN", (await c.GetFromJsonAsync<ApiFactory.Antiforgery>("/api/v1/antiforgery", Ct))!.Token);
        await Sign(c, id, reauth: false).ShouldBeProblem(HttpStatusCode.Unauthorized, "reauthentication_required");
    }

    [Fact]
    public async Task Intent_and_a_real_signature_are_required()
    {
        var id = await StartedAsync(api, "Sign input", "Ordered", [["employee"]]);
        var signer = await api.ClientAsAsync("employee");
        await Sign(signer, id, change: b => { b["intentConfirmed"] = false; return b; }).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "validation_error");
        await Sign(signer, id, change: b => { b["intentLanguage"] = "fr"; return b; }).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "validation_error");
        await Sign(signer, id, change: b => { b["strokes"] = null; return b; }).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "signature_invalid");
        await Sign(signer, id, change: b => { b["strokes"] = new { aspect = 3, strokes = new[] { new[] { new[] { 0.5, 0.5 } } } }; return b; }).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "signature_empty");
        await Sign(signer, id, change: b => { b["strokes"] = new { aspect = 3, strokes = new[] { new[] { new[] { 0.5, 1.5 }, new[] { 0.6, 0.5 } } } }; return b; }).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "signature_invalid");
        await Sign(signer, id, change: b => { b["useStored"] = true; b["strokes"] = null; return b; }).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "stored_signature_missing");
        using var noKey = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/documents/{id}/signatures") { Content = JsonContent.Create(new { assignmentId = Guid.NewGuid() }) };
        (await signer.SendAsync(noKey, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await EvidenceAsync(signer, id)).Items.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_stale_screen_signs_nothing()
    {
        var id = await StartedAsync(api, "Sign gate 4", "Ordered", [["employee"]]);
        var signer = await api.ClientAsAsync("employee");
        await Sign(signer, id, change: b => { b["manifestSha256"] = new string('0', 64); return b; }).ShouldBeProblem(HttpStatusCode.Conflict, "stale_version");
        await Sign(signer, id, change: b => { b["versionId"] = Guid.NewGuid(); return b; }).ShouldBeProblem(HttpStatusCode.Conflict, "stale_version");
        await Sign(signer, id, change: b => { b["revisionId"] = Guid.NewGuid(); return b; }).ShouldBeProblem(HttpStatusCode.Conflict, "stale_version");
        (await EvidenceAsync(signer, id)).Items.ShouldBeEmpty();
        (await GetRoute(signer, id)).Current!.Of(await U("employee")).State.ShouldBe("to_sign");
    }

    [Fact]
    public async Task Two_signers_of_one_stage_signing_at_the_same_moment_are_both_recorded()
    {
        var id = await StartedAsync(api, "Sign gate 1", "AnyOrder", [["employee", "vp", "md"]], isFinal: false);
        var clients = new[] { await api.ClientAsAsync("employee"), await api.ClientAsAsync("vp"), await api.ClientAsAsync("md") };
        var results = await Task.WhenAll(clients.Select(c => Task.Run(() => Sign(c, id), Ct)));
        results.ShouldAllBe(r => r.StatusCode == HttpStatusCode.Created);
        var list = await EvidenceAsync(clients[0], id);
        list.Items.Count.ShouldBe(3);
        list.ChainIntact.ShouldBeTrue();                                        // one unbroken chain, no fork
        list.Items.Select(e => e.SignerDisplayName).ShouldBe(["Krit W.", "Wipa K. (VP)", "Prasert W. (MD)"], ignoreOrder: true);
        (await GetRoute(clients[0], id)).Current!.All.ShouldAllBe(a => a.State == "signed");
    }

    [Fact]
    public async Task The_evidence_chain_links_each_record_to_the_one_before_and_detects_tampering()
    {
        var id = await StartedAsync(api, "Sign chain", "Ordered", [["employee"], ["vp"]], isFinal: false);
        var first = await SignOk(api, "employee", id);
        var second = await SignOk(api, "vp", id);
        await using var db = BplDocsDbContext.Create(api.ConnectionString);
        var rows = await db.SignatureEvidence.AsNoTracking().Where(e => e.DocumentId == id).ToListAsync(Ct);
        rows.Single(r => r.Id == first.EvidenceId).PreviousEvidenceSha256.ShouldBeNull();
        rows.Single(r => r.Id == second.EvidenceId).PreviousEvidenceSha256.ShouldBe(first.EvidenceSha256);

        // A privileged edit (trigger switched off, as a database owner could) is reported as a broken chain.
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE signature_evidence DISABLE TRIGGER signature_evidence_no_update_delete", Ct);
        await db.Database.ExecuteSqlAsync($"UPDATE signature_evidence SET intent_text = 'something else' WHERE id = {first.EvidenceId}", Ct);
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE signature_evidence ENABLE TRIGGER signature_evidence_no_update_delete", Ct);
        (await EvidenceAsync(await api.ClientAsAsync("fin-admin"), id)).ChainIntact.ShouldBeFalse();
    }

    [Fact]
    public async Task All_signed_but_not_final_stays_in_progress_and_final_moves_to_finalising()
    {
        var id = await StartedAsync(api, "Sign completion", "Ordered", [["employee"]], isFinal: false);
        (await SignOk(api, "employee", id)).Status.ShouldBe("InProgress");
        var admin = await api.ClientAsAsync("fin-admin");
        var route = await GetRoute(admin, id);
        route.Status.ShouldBe("InProgress"); route.Current!.AllCurrentSigned.ShouldBeTrue(); route.Current.IsFinal.ShouldBeFalse();
        (await admin.PostAsJsonAsync($"/api/v1/documents/{id}/route/finalise", new { expectedVersion = route.Current.ConcurrencyToken }, Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await GetRoute(admin, id)).Status.ShouldBe("Finalising");
        await using var db = BplDocsDbContext.Create(api.ConnectionString);
        (await db.FinalisationJobs.AsNoTracking().SingleAsync(j => j.DocumentId == id, Ct)).Status.ShouldBe(FinalisationStatus.Pending);
        (await EventsAsync(admin, id)).ShouldContain("route.finalising");

        // nothing more can be signed or changed while finalising
        await Sign(await api.ClientAsAsync("employee"), id).ShouldBeProblem(HttpStatusCode.Conflict, "invalid_state");
        await admin.PostAsJsonAsync($"/api/v1/documents/{id}/route/assignments", new { userId = await U("vp"), expectedVersion = 1 }, Ct).ShouldBeProblem(HttpStatusCode.Conflict, "invalid_state");
    }

    [Fact]
    public async Task The_last_signature_on_a_final_route_starts_finalising()
    {
        var id = await StartedAsync(api, "Sign last", "Ordered", [["employee"], ["vp", "legal-employee?"]]);
        (await SignOk(api, "employee", id)).Status.ShouldBe("InProgress");
        (await SignOk(api, "vp", id)).Status.ShouldBe("Finalising");            // the optional signer does not hold it back
    }

    [Fact]
    public async Task Saved_signature_can_be_stored_used_replaced_and_removed()
    {
        var id = await StartedAsync(api, "Sign stored", "Ordered", [["employee"]], isFinal: false);
        var signer = await api.ClientAsAsync("employee");
        (await signer.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/v1/me/signature", Ct)).GetProperty("hasSignature").GetBoolean().ShouldBeFalse();
        await signer.PutAsJsonAsync("/api/v1/me/signature", new { strokes = new { aspect = 3, strokes = Array.Empty<object>() } }, Ct).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "signature_empty");
        (await signer.PutAsJsonAsync("/api/v1/me/signature", new { strokes = Strokes(2) }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await signer.PutAsJsonAsync("/api/v1/me/signature", new { strokes = Strokes(3) }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var stored = await signer.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/v1/me/signature", Ct);
        stored.GetProperty("hasSignature").GetBoolean().ShouldBeTrue();
        // someone else's saved signature is never visible or usable
        (await (await api.ClientAsAsync("vp")).GetFromJsonAsync<System.Text.Json.JsonElement>("/api/v1/me/signature", Ct)).GetProperty("hasSignature").GetBoolean().ShouldBeFalse();

        // using it still needs the intent tick and a fresh identity confirmation
        await Sign(signer, id, reauth: false, change: b => { b["useStored"] = true; b["strokes"] = null; return b; }).ShouldBeProblem(HttpStatusCode.Unauthorized, "reauthentication_required");
        await Sign(signer, id, change: b => { b["useStored"] = true; b["strokes"] = null; b["intentConfirmed"] = false; return b; }).ShouldBeProblem(HttpStatusCode.UnprocessableEntity, "validation_error");
        (await Sign(signer, id, change: b => { b["useStored"] = true; b["strokes"] = null; return b; })).StatusCode.ShouldBe(HttpStatusCode.Created);
        var e = (await EvidenceAsync(signer, id)).Items.Single();
        e.Source.ShouldBe("Stored");
        e.Strokes.GetRawText().ShouldBe(stored.GetProperty("strokes").GetRawText());

        (await signer.DeleteAsync("/api/v1/me/signature", Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await signer.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/v1/me/signature", Ct)).GetProperty("hasSignature").GetBoolean().ShouldBeFalse();
        await using var db = BplDocsDbContext.Create(api.ConnectionString);
        (await db.StoredSignatures.AsNoTracking().CountAsync(s => s.UserId == e.SignerId, Ct)).ShouldBe(2);   // history kept
    }

    [Fact]
    public async Task Paper_documents_cannot_be_signed_electronically()
    {
        var id = await SignedScanApiTests.PaperDocAsync(api, "Sign paper");
        await Sign(await api.ClientAsAsync("fin-admin"), id).ShouldBeProblem(HttpStatusCode.Forbidden, "forbidden");
    }

    [Fact]
    public async Task My_actions_show_what_to_sign_what_is_coming_and_what_the_admin_must_finish()
    {
        var id = await StartedAsync(api, "Sign my actions", "Ordered", [["employee"], ["vp"]], isFinal: false);
        async Task<List<string>> Kinds(string user) =>
            (await (await api.ClientAsAsync(user)).GetFromJsonAsync<System.Text.Json.JsonElement>("/api/v1/my/actions", Ct)).GetProperty("items").EnumerateArray()
                .Where(a => a.GetProperty("documentId").GetGuid() == id).Select(a => a.GetProperty("kind").GetString()!).ToList();
        (await Kinds("employee")).ShouldBe(["to_sign"]);
        (await Kinds("vp")).ShouldBe(["assigned_not_released"]);
        (await Kinds("md")).ShouldBeEmpty();
        (await Kinds("fin-admin")).ShouldBeEmpty();
        await SignOk(api, "employee", id);
        (await Kinds("employee")).ShouldBeEmpty();
        (await Kinds("vp")).ShouldBe(["to_sign"]);
        await SignOk(api, "vp", id);
        (await Kinds("fin-admin")).ShouldBe(["route_not_final"]);
        // the creator sees it under "not finished" until it is completed
        var requests = await (await api.ClientAsAsync("creator")).GetFromJsonAsync<System.Text.Json.JsonElement>("/api/v1/my/requests?status=notFinished&pageSize=100", Ct);
        requests.GetProperty("items").EnumerateArray().ShouldContain(d => d.GetProperty("id").GetGuid() == id);
    }
}
