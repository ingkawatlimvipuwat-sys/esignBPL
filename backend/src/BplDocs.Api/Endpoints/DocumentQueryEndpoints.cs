using System.Text;
using System.Text.Json;
using BplDocs.Api.Auth;
using BplDocs.Api.Contracts;
using BplDocs.Api.Errors;
using BplDocs.Domain.Access;
using BplDocs.Domain.Audit;
using BplDocs.Domain.Documents;
using BplDocs.Domain.Organization;
using BplDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Api.Endpoints;

/// Read side of the document API. Every list starts from VisibleTo(actor); every single-document read starts from
/// LoadFactsAsync + DocumentAccessPolicy and answers unknown and not-visible identically (neutral 404).
public static class DocumentQueryEndpoints
{
    public const int MaxQueryLength = 200, MaxPageSize = 100, MaxPage = 10_000, ActionCandidateLimit = 200, ExcerptContext = 60, ActivityLimit = 500;
    private static readonly string[] Sorts = ["documentDate_desc", "documentDate_asc", "createdAt_desc", "reference_asc"];
    // Summary keys that may be shown to any viewer of the document. Access/exclusion events are shown (in full) only to managers.
    private static readonly HashSet<string> SummaryAllowList = ["reference", "version", "sha256", "bytes", "provenance", "classification", "status", "from", "to", "signatureMethod", "signatory", "verificationState"];

    public static void MapDocumentQueryEndpoints(this RouteGroupBuilder g)
    {
        g.MapGet("/documents", async (HttpContext c, [AsParameters] DocumentListQuery q, BplDocsDbContext db, CancellationToken ct) =>
            ToResult(await ListAsync(db, db.Documents.AsNoTracking().VisibleTo(c.Actor()), q, ct, applyFilters: true)));

        g.MapGet("/documents/{id:guid}", async (Guid id, HttpContext c, BplDocsDbContext db, CancellationToken ct) =>
        {
            var actor = c.Actor();
            var facts = await db.LoadFactsAsync(id, ct);
            if (facts is null || !DocumentAccessPolicy.CanView(actor, facts)) return Problems.DocumentNotFound();
            return await DetailAsync(db, actor, facts, id, ct);
        });

        g.MapGet("/documents/{id:guid}/activity", async (Guid id, HttpContext c, BplDocsDbContext db, CancellationToken ct) =>
        {
            var actor = c.Actor();
            var facts = await db.LoadFactsAsync(id, ct);
            if (facts is null || !DocumentAccessPolicy.CanView(actor, facts)) return Problems.DocumentNotFound();
            return Results.Ok(await ActivityAsync(db, id, DocumentAccessPolicy.CanManageAccess(actor, facts), actor.UserId, ct));
        });

        g.MapGet("/my/requests", async (HttpContext c, string? status, [AsParameters] PagingQuery p, BplDocsDbContext db, CancellationToken ct) =>
        {
            var actor = c.Actor();
            var mine = db.Documents.AsNoTracking().VisibleTo(actor).Where(d => d.CreatorId == actor.UserId);
            IQueryable<Document> filtered;
            switch (status)
            {
                case null or "" or "all": filtered = mine; break;
                case "notFinished": filtered = mine.Where(d => NotFinished.Contains(d.Status)); break;
                case "finished": filtered = mine.Where(d => !NotFinished.Contains(d.Status)); break;
                default:
                    if (!Enum.TryParse<DocumentStatus>(status, ignoreCase: false, out var st) || !Enum.IsDefined(st))
                        return Problems.BadRequest("invalid_status", "Unknown status filter.");
                    filtered = mine.Where(d => d.Status == st); break;
            }
            var (page, error) = await ListAsync(db, filtered, new DocumentListQuery(null, null, null, null, null, null, null, null, null, null, null, p.Page, p.PageSize, "createdAt_desc"), ct, applyFilters: false);
            if (error is not null) return error;
            var notFinished = await mine.CountAsync(d => NotFinished.Contains(d.Status), ct);
            var all = await mine.CountAsync(ct);
            // Stage 3: for documents being signed, whose signature is awaited right now (their stage is open).
            var signing = page!.Items.Where(i => i.Status == DocumentStatus.InProgress).Select(i => i.Id).ToList();
            var waiting = signing.Count == 0 ? [] : await (from a in db.SignatoryAssignments.AsNoTracking()
                                                           join st in db.RouteStages.AsNoTracking() on a.StageId equals st.Id
                                                           join r in db.WorkflowRevisions.AsNoTracking() on a.RevisionId equals r.Id
                                                           join u in db.Users.AsNoTracking() on a.UserId equals u.Id
                                                           where signing.Contains(a.DocumentId) && a.Status == AssignmentStatus.Assigned && st.ReleasedAt != null && r.ClosedAt == null
                                                           orderby st.Order, a.CreatedAt
                                                           select new { a.DocumentId, u.DisplayName }).ToListAsync(ct);
            return Results.Ok(new MyRequestsPage(page.Items, page.Total, page.Page, page.PageSize, new RequestCounts(notFinished, all - notFinished, all),
                waiting.GroupBy(w => w.DocumentId).ToDictionary(g => g.Key, g => g.Select(w => w.DisplayName).ToList())));
        });

        g.MapGet("/my/actions", async (HttpContext c, BplDocsDbContext db, CancellationToken ct) =>
            Results.Ok(await ActionsAsync(db, c.Actor(), ct)));

        // Cover-sheet QR target: the reference resolves only for people who may view; everything else is the same neutral 404.
        g.MapGet("/documents/by-reference/{reference}", async (string reference, HttpContext c, BplDocsDbContext db, CancellationToken ct) =>
        {
            if (reference.Length > 40) return Problems.DocumentNotFound();
            var norm = reference.Trim().ToUpperInvariant();
            var id = await db.Documents.AsNoTracking().Where(d => d.Reference == norm).Select(d => (Guid?)d.Id).SingleOrDefaultAsync(ct);
            if (id is null || await db.LoadFactsAsync(id.Value, ct) is not { } facts || !DocumentAccessPolicy.CanView(c.Actor(), facts))
                return Problems.DocumentNotFound();
            return Results.Ok(new { id });
        });
    }

    public sealed record PagingQuery(int Page = 1, int PageSize = 25);
    /// Still needs someone's work. Registered (Stage 1 records; Electronic until Stage 3), Completed and Cancelled count as finished.
    private static readonly DocumentStatus[] NotFinished =
        [DocumentStatus.Draft, DocumentStatus.AwaitingSignatures, DocumentStatus.AwaitingVerification, DocumentStatus.ReturnedForCorrection,
         DocumentStatus.InProgress, DocumentStatus.Finalising];
    /// notFinished = NotFinished statuses; finished = everything else. Counts ignore the status filter.
    public sealed record RequestCounts(int NotFinished, int Finished, int All);
    public sealed record MyRequestsPage(List<DocumentListItem> Items, int Total, int Page, int PageSize, RequestCounts Counts, Dictionary<Guid, List<string>> WaitingOn);

    private static IResult ToResult((DocumentPage? Page, IResult? Error) r) => r.Error ?? Results.Ok(r.Page);

    // ---- list / search ----------------------------------------------------------------------------------------

    /// `visible` MUST already be restricted with VisibleTo(actor). Filters, count, page and excerpts all derive from it.
    private static async Task<(DocumentPage? Page, IResult? Error)> ListAsync(BplDocsDbContext db, IQueryable<Document> visible, DocumentListQuery q, CancellationToken ct, bool applyFilters)
    {
        var sort = string.IsNullOrEmpty(q.Sort) ? Sorts[0] : q.Sort;
        if (!Sorts.Contains(sort)) return (null, Problems.BadRequest("invalid_sort", "Unknown sort order."));
        var term = q.Q?.Trim();
        if (term is { Length: > MaxQueryLength }) return (null, Problems.BadRequest("query_too_long", "Search text is too long."));
        if (q.Page is < 1 or > MaxPage) return (null, Problems.BadRequest("invalid_page", $"Page must be between 1 and {MaxPage}."));
        var page = q.Page;
        var pageSize = Math.Clamp(q.PageSize, 1, MaxPageSize);

        var docs = visible;
        string? pattern = null;
        if (applyFilters)
        {
            if (q.DepartmentId is { } dep) docs = docs.Where(d => d.DepartmentId == dep);
            if (q.TypeId is { } type) docs = docs.Where(d => d.TypeId == type);
            if (q.Status is { } st) docs = docs.Where(d => d.Status == st);
            if (q.SignatureMethod is { } sm) docs = docs.Where(d => d.SignatureMethod == sm);
            if (q.Classification is { } cl) docs = docs.Where(d => d.Classification == cl);
            if (q.Provenance is { } pv) docs = docs.Where(d => d.Provenance == pv);
            if (q.OwnerId is { } owner) docs = docs.Where(d => d.OwnerId == owner);
            if (q.DateFrom is { } from) docs = docs.Where(d => d.DocumentDate >= from);
            if (q.DateTo is { } to) docs = docs.Where(d => d.DocumentDate <= to);
            if (!string.IsNullOrWhiteSpace(q.Tag)) { var tag = EscapeLike(q.Tag.Trim()); docs = docs.Where(d => d.Tags.Any(t => EF.Functions.ILike(t, tag, "\\"))); }   // case-insensitive, exact (no wildcards)
            if (!string.IsNullOrEmpty(term))
            {
                // D-020: substring, case-insensitive match on title, reference, any tag and the page text of any file of any version.
                pattern = "%" + EscapeLike(term) + "%";
                var p = pattern;
                docs = docs.Where(d =>
                    EF.Functions.ILike(d.Title, p, "\\") ||
                    EF.Functions.ILike(d.Reference, p, "\\") ||
                    d.Tags.Any(t => EF.Functions.ILike(t, p, "\\")) ||
                    d.Versions.Any(v => v.Files.Any(f => db.DocumentPageTexts.Any(pt => pt.FileId == f.Id && EF.Functions.ILike(pt.Text, p, "\\")))));
            }
        }

        var total = await docs.CountAsync(ct);
        var ordered = sort switch
        {
            "documentDate_asc" => docs.OrderBy(d => d.DocumentDate == null).ThenBy(d => d.DocumentDate).ThenByDescending(d => d.CreatedAt).ThenBy(d => d.Id),
            "createdAt_desc" => docs.OrderByDescending(d => d.CreatedAt).ThenBy(d => d.Id),
            "reference_asc" => docs.OrderBy(d => d.Reference).ThenBy(d => d.Id),
            _ => docs.OrderBy(d => d.DocumentDate == null).ThenByDescending(d => d.DocumentDate).ThenByDescending(d => d.CreatedAt).ThenBy(d => d.Id),
        };
        var rows = await ordered.Skip((int)((long)(page - 1) * pageSize)).Take(pageSize).Select(d => new
        {
            d.Id, d.Reference, d.Title, d.DepartmentId, d.TypeId, d.Status, d.Classification, d.SignatureMethod, d.Provenance,
            d.DocumentDate, d.DueDate, d.CreatedAt, d.OwnerId, d.Tags,
        }).ToListAsync(ct);

        var depts = await db.Departments.AsNoTracking().ToDictionaryAsync(x => x.Id, ct);
        var types = await db.DocumentTypes.AsNoTracking().ToDictionaryAsync(x => x.Id, ct);
        var ownerIds = rows.Select(r => r.OwnerId).Distinct().ToList();
        var owners = await db.Users.AsNoTracking().Where(u => ownerIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);

        var items = new List<DocumentListItem>(rows.Count);
        foreach (var r in rows)
        {
            // Excerpts are computed only for rows that survived VisibleTo, paging and filtering. This is one small query per
            // returned row, so the cost is bounded by MaxPageSize (100); batching is a possible later optimisation.
            var excerpt = pattern is null ? null : await ExcerptAsync(db, r.Id, pattern, term!, ct);
            var dept = depts[r.DepartmentId]; var type = types[r.TypeId];
            items.Add(new DocumentListItem(r.Id, r.Reference, r.Title, r.DepartmentId, dept.NameEn, dept.NameTh, r.TypeId, type.NameEn, type.NameTh,
                r.Status, r.Classification, r.SignatureMethod, r.Provenance, r.DocumentDate, r.DueDate, r.CreatedAt,
                r.OwnerId, owners.GetValueOrDefault(r.OwnerId, ""), r.Tags, excerpt));
        }
        return (new DocumentPage(items, total, page, pageSize), null);
    }

    /// Escapes LIKE metacharacters; used with the backslash escape character.
    internal static string EscapeLike(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    /// ±60 characters around the first match, preferring the newest version, then the lowest page. Caller guarantees the document is visible.
    private static async Task<string?> ExcerptAsync(BplDocsDbContext db, Guid documentId, string pattern, string term, CancellationToken ct)
    {
        var text = await (from pt in db.DocumentPageTexts.AsNoTracking()
                          join f in db.FileArtifacts.AsNoTracking() on pt.FileId equals f.Id
                          join v in db.DocumentVersions.AsNoTracking() on f.VersionId equals v.Id
                          where v.DocumentId == documentId && EF.Functions.ILike(pt.Text, pattern, "\\")
                          orderby v.Number descending, pt.Page
                          select pt.Text).FirstOrDefaultAsync(ct);
        if (text is null) return null;
        var idx = text.IndexOf(term, StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return null;
        var start = Math.Max(0, idx - ExcerptContext);
        var end = Math.Min(text.Length, idx + term.Length + ExcerptContext);
        var snippet = new StringBuilder();
        foreach (var ch in text.AsSpan(start, end - start)) snippet.Append(char.IsControl(ch) ? ' ' : ch);
        return (start > 0 ? "…" : "") + snippet.ToString().Trim() + (end < text.Length ? "…" : "");
    }

    // ---- detail ------------------------------------------------------------------------------------------------

    private static async Task<IResult> DetailAsync(BplDocsDbContext db, Actor actor, DocumentAccessFacts facts, Guid id, CancellationToken ct)
    {
        var d = await db.Documents.AsNoTracking().Include(x => x.Versions).ThenInclude(v => v.Files).AsSplitQuery().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (d is null) return Problems.DocumentNotFound();
        var dept = await db.Departments.AsNoTracking().SingleAsync(x => x.Id == d.DepartmentId, ct);
        var type = await db.DocumentTypes.AsNoTracking().SingleAsync(x => x.Id == d.TypeId, ct);
        var userIds = d.Versions.Select(v => v.CreatedBy).Append(d.CreatorId).Append(d.OwnerId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        string Name(Guid u) => names.GetValueOrDefault(u, "");

        var versions = d.Versions.OrderByDescending(v => v.Number).Select(v => new VersionDto(v.Id, v.Number, v.CreatedAt, Name(v.CreatedBy), v.ManifestSha256,
            v.Files.OrderBy(f => f.ReceivedAt).Select(f => new FileInfoDto(f.Id, f.OriginalFilename, f.SizeBytes, f.Sha256, f.PageCount, f.HasExtractableText, f.Role)).ToList())).ToList();
        // Presentation hints only: every action endpoint re-checks authorization itself.
        var hints = new PermissionHints(
            DocumentAccessPolicy.CanManageAccess(actor, facts), DocumentAccessPolicy.CanAddVersion(actor, facts),
            d.Status == DocumentStatus.Draft && DocumentAccessPolicy.CanConfirmRegistration(actor, facts),
            DocumentAccessPolicy.CanRequestExclusion(actor, facts));
        return Results.Ok(new DocumentDetail(d.Id, d.Reference, d.Title, d.Description, d.DepartmentId, dept.NameEn, dept.NameTh,
            d.TypeId, type.NameEn, type.NameTh, d.Status, d.Classification, d.SignatureMethod, d.Provenance, d.DocumentDate, d.DueDate,
            d.CreatedAt, d.CreatorId, Name(d.CreatorId), d.OwnerId, Name(d.OwnerId), d.Tags, d.Version, versions, hints, type.ElectronicSigningEligible,
            d.VerificationState, d.CurrentCustodian, d.CurrentPaperLocation));
    }

    // ---- activity ----------------------------------------------------------------------------------------------

    private static async Task<List<ActivityItem>> ActivityAsync(BplDocsDbContext db, Guid documentId, bool canManage, Guid actorId, CancellationToken ct)
    {
        // Only events recorded against this document. Access changes are shown in full to every viewer, like the exclusion
        // list itself (D-022, D-033); exclusion-request events stay manager-only because a pending request is hidden from its target (D-023).
        var events = db.AuditEvents.AsNoTracking().Where(e => e.DocumentId == documentId);
        if (!canManage) events = events.Where(e => !e.EventType.StartsWith("exclusion"));
        var rows = await events.OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id).Take(ActivityLimit).ToListAsync(ct);
        // A manager never sees exclusion events that name themselves (requests, exclusions, their revocation).
        rows = rows.Where(r => !NamesPrincipal(r, actorId)).ToList();
        var actorIds = rows.Where(r => r.ActorUserId != null).Select(r => r.ActorUserId!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => actorIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        return rows.Select(r => new ActivityItem(r.OccurredAt,
            r.ActorUserId is { } a ? names.GetValueOrDefault(a) : "System", r.EventType,
            // Paper-signing events (signers, scans, checks, custody) are shown in full to every viewer, like access changes.
            SafeSummary(r.SummaryJson, full: r.EventType.StartsWith("access.") || r.EventType.StartsWith("physical.") || r.EventType.StartsWith("route.") || r.EventType.StartsWith("signature.") || (canManage && r.EventType.StartsWith("exclusion")), canManage))).ToList();
    }

    private static bool NamesPrincipal(AuditEvent e, Guid userId)
    {
        if (!e.EventType.StartsWith("exclusion") && !e.EventType.StartsWith("access.")) return false;
        try
        {
            using var d = JsonDocument.Parse(e.SummaryJson);
            if (d.RootElement.ValueKind != JsonValueKind.Object) return false;
            var r = d.RootElement;
            bool Is(string prop) => r.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String && v.GetGuid() == userId;
            if (e.EventType.StartsWith("exclusion")) return Is("targetUserId");
            // access.* : only exclusions of the user themself (a grant to oneself is not hidden)
            var isExclusion = r.TryGetProperty("effect", out var eff) && eff.GetString() == "Exclude";
            var isUser = r.TryGetProperty("principalKind", out var k) && k.GetString() == "User";
            return isExclusion && isUser && Is("principalId");
        }
        catch (Exception ex) when (ex is JsonException or FormatException) { return false; }
    }

    private static JsonElement SafeSummary(string json, bool full, bool canManage)
    {
        using var doc = JsonDocument.Parse(json);
        if (full || doc.RootElement.ValueKind != JsonValueKind.Object) return doc.RootElement.Clone();
        var kept = new Dictionary<string, JsonElement>();
        foreach (var p in doc.RootElement.EnumerateObject())
            {
            // Owner changes are shown only to users who can manage access; null values (no change) are dropped.
            var allowed = SummaryAllowList.Contains(p.Name) || (canManage && p.Name is "ownerFrom" or "ownerTo");
            if (allowed && p.Value.ValueKind != JsonValueKind.Null) kept[p.Name] = p.Value.Clone();
        }
        return JsonSerializer.SerializeToElement(kept);
    }

    // ---- my actions --------------------------------------------------------------------------------------------

    /// Documents the actor may see AND manage (CanConfirmRegistration == CanManageAccess). SQL narrows by scope; for an MD
    /// (whose visibility ignores exclusions) every candidate is confirmed with the central policy.
    private static async Task<(List<Guid> Ids, bool Truncated)> ManageableAsync(BplDocsDbContext db, Actor actor, IQueryable<Document> candidates, CancellationToken ct)
    {
        var records = DocumentAccessPolicy.HandlesExceptions(actor);
        var adminDepts = actor.AdminDepartmentIds.ToList();
        // Oldest first, so the longest-waiting items are never the ones dropped; one extra row detects truncation.
        var ids = await candidates.VisibleTo(actor).Where(d => records || adminDepts.Contains(d.DepartmentId))
            .OrderBy(d => d.CreatedAt).ThenBy(d => d.Id).Select(d => d.Id).Take(ActionCandidateLimit + 1).ToListAsync(ct);
        var truncated = ids.Count > ActionCandidateLimit;
        if (truncated) ids.RemoveAt(ids.Count - 1);
        if (!actor.Has(Capability.ViewAllNoExclusions)) return (ids, truncated);
        var ok = new List<Guid>();
        foreach (var id in ids)
            if (await db.LoadFactsAsync(id, ct) is { } f && DocumentAccessPolicy.CanConfirmRegistration(actor, f)) ok.Add(id);
        return (ok, truncated);
    }

    private static async Task<ActionsResponse> ActionsAsync(BplDocsDbContext db, Actor actor, CancellationToken ct)
    {
        var items = new List<ActionItem>();
        var (draftIds, draftsTruncated) = await ManageableAsync(db, actor, db.Documents.AsNoTracking().Where(d => d.Status == DocumentStatus.Draft), ct);
        var drafts = await db.Documents.AsNoTracking().Where(d => draftIds.Contains(d.Id)).OrderBy(d => d.CreatedAt).Select(d => new { d.Id, d.Reference, d.Title, d.CreatedAt }).ToListAsync(ct);
        items.AddRange(drafts.Select(d => new ActionItem("confirm_registration", d.Id, d.Reference, d.Title, d.CreatedAt, null, null, null, null)));

        var pending = db.ExclusionRequests.AsNoTracking().Where(r => r.Status == ExclusionRequestStatus.Pending && r.TargetUserId != actor.UserId);   // never show a request to its own target
        var (docIds, requestsTruncated) = await ManageableAsync(db, actor, db.Documents.AsNoTracking().Where(d => pending.Any(r => r.DocumentId == d.Id)), ct);
        var requests = await pending.Where(r => docIds.Contains(r.DocumentId)).OrderBy(r => r.RequestedAt).ToListAsync(ct);
        if (requests.Count > 0)
        {
            var docs = await db.Documents.AsNoTracking().Where(d => docIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => new { d.Reference, d.Title }, ct);
            var userIds = requests.SelectMany(r => new[] { r.RequestedBy, r.TargetUserId }).Distinct().ToList();
            var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
            items.AddRange(requests.Select(r => new ActionItem("exclusion_request", r.DocumentId, docs[r.DocumentId].Reference, docs[r.DocumentId].Title,
                r.RequestedAt, r.Id, r.Reason, names.GetValueOrDefault(r.RequestedBy), names.GetValueOrDefault(r.TargetUserId))));
        }
        var paperTruncated = await PaperActionsAsync(db, actor, items, ct);
        var electronicTruncated = await ElectronicActionsAsync(db, actor, items, ct);
        return new ActionsResponse(items, draftsTruncated || requestsTruncated || paperTruncated || electronicTruncated);
    }

    /// Stage 3. For a signer: `to_sign` (their stage is open) and `assigned_not_released` (on the route, not yet their turn).
    /// For route admins: `route_not_final` (everyone signed, route not marked final) and `finalising_failed`.
    private static async Task<bool> ElectronicActionsAsync(BplDocsDbContext db, Actor actor, List<ActionItem> items, CancellationToken ct)
    {
        var truncated = false;
        var mine = await (from a in db.SignatoryAssignments.AsNoTracking()
                          join st in db.RouteStages.AsNoTracking() on a.StageId equals st.Id
                          join r in db.WorkflowRevisions.AsNoTracking() on a.RevisionId equals r.Id
                          join d in db.Documents.AsNoTracking().VisibleTo(actor) on a.DocumentId equals d.Id
                          where a.UserId == actor.UserId && a.Status == AssignmentStatus.Assigned && r.ClosedAt == null
                                && d.Status == DocumentStatus.InProgress && d.SignatureMethod == SignatureMethod.Electronic
                          orderby a.CreatedAt, a.Id
                          select new { d.Id, d.Reference, d.Title, a.CreatedAt, st.ReleasedAt, a.FieldConfirmed }).Take(ActionCandidateLimit + 1).ToListAsync(ct);
        truncated |= mine.Count > ActionCandidateLimit;
        items.AddRange(mine.Take(ActionCandidateLimit).Select(m => m.ReleasedAt is not null && m.FieldConfirmed
            ? new ActionItem("to_sign", m.Id, m.Reference, m.Title, m.ReleasedAt.Value, null, null, null, null)
            : new ActionItem("assigned_not_released", m.Id, m.Reference, m.Title, m.CreatedAt, null, null, null, null)));

        var records = actor.Has(Capability.RecordsAdministration);
        var adminDepts = actor.AdminDepartmentIds.ToList();
        if (!records && adminDepts.Count == 0) return truncated;
        var rows = await db.Documents.AsNoTracking().VisibleTo(actor)
            .Where(d => d.SignatureMethod == SignatureMethod.Electronic && (d.Status == DocumentStatus.InProgress || d.Status == DocumentStatus.Finalising) && (records || adminDepts.Contains(d.DepartmentId)))
            .OrderBy(d => d.CreatedAt).ThenBy(d => d.Id).Take(ActionCandidateLimit + 1).Select(d => new { d.Id, d.Reference, d.Title, d.CreatedAt, d.Status }).ToListAsync(ct);
        truncated |= rows.Count > ActionCandidateLimit;
        foreach (var d in rows.Take(ActionCandidateLimit))
        {
            if (d.Status == DocumentStatus.Finalising)
            {
                var failed = await db.FinalisationJobs.AsNoTracking().Where(j => j.DocumentId == d.Id && j.Status == FinalisationStatus.Pending && j.Attempts > 0).FirstOrDefaultAsync(ct);
                if (failed is not null) items.Add(new ActionItem("finalising_failed", d.Id, d.Reference, d.Title, failed.CreatedAt, null, null, null, null));
                continue;
            }
            if (await RouteEndpoints.LoadOpenAsync(db, d.Id, ct) is { } state && !state.Revision.IsFinal && RouteRules.AllCurrentSigned(state.Facts()))
                items.Add(new ActionItem("route_not_final", d.Id, d.Reference, d.Title, d.CreatedAt, null, null, null, null));
        }
        db.ChangeTracker.Clear();   // LoadOpenAsync tracks; this is a read
        return truncated;
    }

    /// Stage 2 work for paper admins (department admins of the document's department, records administrators who can view):
    /// waiting for signatures, scans to verify (not one's own upload while another checker exists, D-037 Q1), returned for correction.
    private static async Task<bool> PaperActionsAsync(BplDocsDbContext db, Actor actor, List<ActionItem> items, CancellationToken ct)
    {
        var records = actor.Has(Capability.RecordsAdministration);
        var adminDepts = actor.AdminDepartmentIds.ToList();
        if (!records && adminDepts.Count == 0) return false;
        var waiting = new[] { DocumentStatus.AwaitingSignatures, DocumentStatus.AwaitingVerification, DocumentStatus.ReturnedForCorrection };
        var rows = await db.Documents.AsNoTracking().VisibleTo(actor)
            .Where(d => waiting.Contains(d.Status) && (records || adminDepts.Contains(d.DepartmentId)))
            .OrderBy(d => d.CreatedAt).ThenBy(d => d.Id).Take(ActionCandidateLimit + 1)
            .Select(d => new { d.Id, d.Reference, d.Title, d.CreatedAt, d.Status }).ToListAsync(ct);
        var truncated = rows.Count > ActionCandidateLimit;
        foreach (var d in rows.Take(ActionCandidateLimit))
        {
            if (await db.LoadFactsAsync(d.Id, ct) is not { } facts || !DocumentAccessPolicy.CanVerifyPhysical(actor, facts)) continue;
            var kind = d.Status switch
            {
                DocumentStatus.AwaitingSignatures => "awaiting_signatures",
                DocumentStatus.ReturnedForCorrection => "returned_for_correction",
                _ => "verify_scan",
            };
            var since = d.CreatedAt;
            if (kind == "verify_scan")
            {
                var latest = await db.PhysicalSubmissions.AsNoTracking().Where(s => s.DocumentId == d.Id)
                    .OrderByDescending(s => s.SubmittedAt).ThenByDescending(s => s.Id).FirstAsync(ct);
                if (latest.SubmittedBy == actor.UserId && await PhysicalEndpoints.OtherCheckerExistsAsync(db, actor.UserId, facts, ct)) continue;
                since = latest.SubmittedAt;
            }
            items.Add(new ActionItem(kind, d.Id, d.Reference, d.Title, since, null, null, null, null));
        }
        return truncated;
    }
}
