using BplDocs.Api.Auth;
using BplDocs.Api.Errors;
using BplDocs.Domain.Access;
using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Audit;
using BplDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace BplDocs.Api.Endpoints;

/// Stage 3 signing route (plan docs/superpowers/plans/2026-11-04-stage-3-electronic.md, D-039): who signs, in which stage,
/// where on the page. Every change runs in one transaction that first locks the document row, so route edits, signatures
/// and access changes on one document happen one after another; the admin's `expectedVersion` (the route's token) detects
/// a stale screen (409 `concurrency`). Non-viewers always get the neutral 404.
public static class RouteEndpoints
{
    public const int MaxStages = 20, MaxSigners = 50, MaxReason = 1000, MaxStageName = 100;

    public sealed record SignerInput(Guid UserId, bool? Required);
    public sealed record StageInput(string? Name, List<SignerInput>? Signers);
    public sealed record PutRouteRequest(RouteMode? Mode, bool? IsFinal, List<StageInput>? Stages, uint? ExpectedVersion);
    public sealed record TokenRequest(uint ExpectedVersion);
    public sealed record FinalRequest(bool? IsFinal, uint ExpectedVersion);
    public sealed record AddAssignmentRequest(Guid UserId, Guid? StageId, bool? Required, uint ExpectedVersion);
    public sealed record ReplaceRequest(Guid UserId, string? Reason, uint ExpectedVersion);
    public sealed record RemoveRequest(string? Reason, uint ExpectedVersion);
    public sealed record FieldRequest(int Page, double X, double Y, double W, double H, uint ExpectedVersion);
    public sealed record NewRevisionRequest(List<SignerInput>? Signers);
    public sealed record ReasonRequest(string? Reason);
    public sealed record HandOverRequest(Guid UserId, string? Reason);

    public sealed record FieldDto(int Page, double X, double Y, double W, double H, bool Confirmed);
    /// State: signed | to_sign (stage open) | waiting (stage not open yet) | paused | returned | removed | replaced | handed_over | rejected.
    public sealed record AssignmentDto(Guid Id, Guid UserId, string DisplayName, bool Required, AssignmentStatus Status, string State, FieldDto? Field,
        DateTimeOffset? SignedAt, string? ChangeReason, string? HandedOverFromDisplayName, string? ReplacedByDisplayName);
    public sealed record StageDto(Guid Id, int Order, string? Name, bool Released, DateTimeOffset? ReleasedAt, List<AssignmentDto> Assignments);
    public sealed record RevisionDto(Guid Id, int Number, Guid VersionId, int VersionNumber, string? ManifestSha256, Guid? BasePdfFileId, string? BasePdfSha256, int? PageCount,
        RouteMode Mode, bool IsFinal, bool Open, DateTimeOffset? ClosedAt, string? ClosedReason, uint ConcurrencyToken, bool AllCurrentSigned, List<StageDto> Stages);
    public sealed record MyAssignmentDto(Guid Id, bool CanSign, string? SignBlockedReason, bool CanHandOver, bool CanReject, bool CanReturn);
    public sealed record RoutePermissions(bool CanEdit, bool CanSuggest, bool CanRelease, bool CanFinalise, bool CanReturn, bool CanResume, bool CanStartNewRevision);
    public sealed record RouteView(DocumentStatus Status, SignatureMethod SignatureMethod, RevisionDto? Current, List<RevisionDto> History,
        MyAssignmentDto? MyAssignment, RoutePermissions Permissions);

    public static void MapRouteEndpoints(this RouteGroupBuilder g)
    {
        g.MapGet("/documents/{id:guid}/route", GetAsync);
        g.MapPost("/documents/{id:guid}/route", PutAsync);
        g.MapPut("/documents/{id:guid}/route", PutAsync);
        g.MapPost("/documents/{id:guid}/route/stages/{sid:guid}/release", ReleaseAsync);
        g.MapPost("/documents/{id:guid}/route/assignments", AddAssignmentAsync);
        g.MapPost("/documents/{id:guid}/route/assignments/{aid:guid}/replace", ReplaceAsync);
        g.MapPost("/documents/{id:guid}/route/assignments/{aid:guid}/remove", RemoveAsync);
        g.MapPut("/documents/{id:guid}/route/assignments/{aid:guid}/field", FieldAsync);
        g.MapPost("/documents/{id:guid}/route/finalise", FinaliseAsync);
        g.MapPost("/documents/{id:guid}/route/revisions", NewRevisionAsync);
        g.MapPost("/documents/{id:guid}/route/assignments/{aid:guid}/hand-over", HandOverAsync);
        g.MapPost("/documents/{id:guid}/return", ReturnAsync);
        g.MapPost("/documents/{id:guid}/reject", RejectAsync);
        g.MapPost("/documents/{id:guid}/resume", ResumeAsync);
    }

    // ---- shared state -------------------------------------------------------------------------------------------

    /// The open route of a document, loaded tracked inside the document lock.
    internal sealed class RouteState(WorkflowRevision revision, List<RouteStage> stages, List<SignatoryAssignment> assignments)
    {
        public WorkflowRevision Revision { get; } = revision;
        public List<RouteStage> Stages { get; } = stages;
        public List<SignatoryAssignment> Assignments { get; } = assignments;

        public RouteFacts Facts() => new(Revision.Mode, Revision.IsFinal, Revision.ClosedAt is null,
            Stages.Select(s => new StageFacts(s.Id, s.Order, s.ReleasedAt is not null)).ToList(),
            Assignments.Select(Fact).ToList());

        public static AssignmentFacts Fact(SignatoryAssignment a) => new(a.Id, a.StageId, a.UserId, a.Required, a.Status, a.FieldConfirmed);
    }

    /// Starts the transaction every route, signing and access change on a document runs in, and takes the document row lock.
    internal static async Task<IDbContextTransaction> LockDocumentAsync(BplDocsDbContext db, Guid documentId, CancellationToken ct)
    {
        var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT 1 FROM documents WHERE id = {documentId} FOR UPDATE", ct);
        return tx;
    }

    internal static async Task<RouteState?> LoadOpenAsync(BplDocsDbContext db, Guid documentId, CancellationToken ct)
    {
        var revision = await db.WorkflowRevisions.SingleOrDefaultAsync(r => r.DocumentId == documentId && r.ClosedAt == null, ct);
        if (revision is null) return null;
        var stages = await db.RouteStages.Where(s => s.RevisionId == revision.Id).OrderBy(s => s.Order).ToListAsync(ct);
        var assignments = await db.SignatoryAssignments.Where(a => a.RevisionId == revision.Id).OrderBy(a => a.CreatedAt).ThenBy(a => a.Id).ToListAsync(ct);
        return new RouteState(revision, stages, assignments);
    }

    /// Marks the route row as changed so its token moves with every route change (stale admin screens get 409).
    internal static void Touch(BplDocsDbContext db, WorkflowRevision revision) => db.Entry(revision).Property(r => r.IsFinal).IsModified = true;

    /// After any change: open the stages that are due and, when a final route is fully signed, hand over to finalisation.
    internal static void Advance(BplDocsDbContext db, Document doc, RouteState state, string correlationId, DateTimeOffset now)
    {
        if (doc.Status != DocumentStatus.InProgress) return;
        foreach (var stageId in RouteRules.ReleaseAfterChange(state.Facts()))
            Release(db, doc, state, state.Stages.Single(s => s.Id == stageId), null, correlationId, now);
        if (!RouteRules.IsComplete(state.Facts())) return;
        doc.Status = ElectronicWorkflow.Next(doc.Status, ElectronicAction.BeginFinalising).Status;
        db.FinalisationJobs.Add(new FinalisationJob { Id = Guid.NewGuid(), DocumentId = doc.Id, RevisionId = state.Revision.Id, NextAttemptAt = now, CreatedAt = now });
        AuditWriter.Record(db, null, "route.finalising", doc.Id, correlationId, new { revision = state.Revision.Number, status = doc.Status.ToString() },
            "FinalisationRequested", state.Revision.VersionId);
    }

    private static void Release(BplDocsDbContext db, Document doc, RouteState state, RouteStage stage, Guid? by, string correlationId, DateTimeOffset now)
    {
        stage.ReleasedAt = now; stage.ReleasedBy = by;
        AuditWriter.Record(db, by, "route.stage_released", doc.Id, correlationId, new { stage = stage.Order, stageName = stage.Name, revision = state.Revision.Number },
            "StageReleased", state.Revision.VersionId);
    }

    private sealed class Scope(IDbContextTransaction tx, Actor actor, DocumentAccessFacts facts, Document doc, RouteState? route) : IAsyncDisposable
    {
        public IDbContextTransaction Tx { get; } = tx;
        public Actor Actor { get; } = actor;
        public DocumentAccessFacts Facts { get; } = facts;
        public Document Doc { get; } = doc;
        public RouteState? Route { get; } = route;
        public ValueTask DisposeAsync() => Tx.DisposeAsync();
    }

    /// Locks the document, then checks view (404) and the given right (403) on fresh data.
    private static async Task<(Scope? Scope, IResult? Error)> BeginAsync(Guid id, HttpContext c, BplDocsDbContext db, Func<Actor, DocumentAccessFacts, Document, bool> allowed, CancellationToken ct)
    {
        var actor = c.Actor();
        var tx = await LockDocumentAsync(db, id, ct);
        var facts = await db.LoadFactsAsync(id, ct);
        if (facts is null || !DocumentAccessPolicy.CanView(actor, facts)) { await tx.DisposeAsync(); return (null, Problems.DocumentNotFound()); }
        var doc = await db.Documents.SingleAsync(d => d.Id == id, ct);
        if (!allowed(actor, facts, doc)) { await tx.DisposeAsync(); return (null, Problems.Forbidden("forbidden")); }
        return (new Scope(tx, actor, facts, doc, await LoadOpenAsync(db, id, ct)), null);
    }

    private static IResult Stale() => Problems.Conflict("concurrency", "The route was changed by someone else. Reload and try again.");
    private static IResult WrongState() => Problems.Conflict("invalid_state", "The route cannot be changed at this stage.");
    private static readonly DocumentStatus[] Editable = [DocumentStatus.InProgress, DocumentStatus.ReturnedForCorrection];

    /// A started route that the admin may still change; Completed asks for an explicit new revision (gate 3).
    private static IResult? RequireStarted(Scope s, uint expectedVersion)
    {
        if (s.Doc.SignatureMethod == SignatureMethod.Electronic && s.Doc.Status == DocumentStatus.Completed)
            return Problems.Conflict("new_revision_required", "This document is completed. Start a new route revision to add a signer.");
        if (s.Doc.SignatureMethod != SignatureMethod.Electronic || !Editable.Contains(s.Doc.Status) || s.Route is null) return WrongState();
        return s.Route.Revision.Version != expectedVersion ? Stale() : null;
    }

    private static string? Reason(string? value, List<(string, string)> errors)
    {
        var v = value?.Trim();
        if (string.IsNullOrEmpty(v)) { errors.Add(("reason", "required")); return null; }
        if (v.Length > MaxReason) { errors.Add(("reason", "too_long")); return null; }
        if (v.Any(ch => char.IsControl(ch) && ch is not '\n' and not '\r')) { errors.Add(("reason", "invalid_characters")); return null; }
        return v;
    }

    /// A person who may be put on a route: exists, active, not excluded from the document (handoff §2).
    internal static async Task<(string? Name, IResult? Error)> EligibleAsync(BplDocsDbContext db, DocumentAccessFacts facts, Guid userId, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId && u.IsActive, ct);
        if (user is null) return (null, Problems.Validation(("userId", "unknown_or_inactive")));
        if (await ActorLoader.LoadAsync(db, userId, ct) is { } target && DocumentAccessPolicy.IsExcluded(target, facts))
            return (null, Problems.Conflict("principal_excluded", "This person is excluded from the document."));
        return (user.DisplayName, null);
    }

    private static async Task<IResult> SaveAsync(Scope s, BplDocsDbContext db, HttpContext c, CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { return Stale(); }
        catch (DbUpdateException e) when (e.InnerException is Npgsql.PostgresException { SqlState: "23505" }) { return Problems.Conflict("duplicate", "This person is already on the route."); }
        await s.Tx.CommitAsync(ct);
        db.ChangeTracker.Clear();
        return Results.Ok(await ViewAsync(db, c.Actor(), s.Doc.Id, ct));
    }

    // ---- read ---------------------------------------------------------------------------------------------------

    private static async Task<IResult> GetAsync(Guid id, HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        var facts = await db.LoadFactsAsync(id, ct);
        if (facts is null || !DocumentAccessPolicy.CanView(c.Actor(), facts)) return Problems.DocumentNotFound();
        return Results.Ok(await ViewAsync(db, c.Actor(), id, ct));
    }

    internal static async Task<RouteView> ViewAsync(BplDocsDbContext db, Actor actor, Guid id, CancellationToken ct)
    {
        var facts = (await db.LoadFactsAsync(id, ct))!;
        var doc = await db.Documents.AsNoTracking().SingleAsync(d => d.Id == id, ct);
        var revisions = await db.WorkflowRevisions.AsNoTracking().Where(r => r.DocumentId == id).OrderByDescending(r => r.Number).ToListAsync(ct);
        var revisionIds = revisions.Select(r => r.Id).ToList();
        var stages = await db.RouteStages.AsNoTracking().Where(s => revisionIds.Contains(s.RevisionId)).OrderBy(s => s.Order).ToListAsync(ct);
        var assignments = await db.SignatoryAssignments.AsNoTracking().Where(a => a.DocumentId == id).OrderBy(a => a.CreatedAt).ThenBy(a => a.Id).ToListAsync(ct);
        var signedAt = await db.SignatureEvidence.AsNoTracking().Where(e => e.DocumentId == id).ToDictionaryAsync(e => e.AssignmentId, e => e.SignedAt, ct);
        var versionIds = revisions.Select(r => r.VersionId).Distinct().ToList();
        var versions = await db.DocumentVersions.AsNoTracking().Where(v => versionIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, ct);
        var basePdfs = (await db.FileArtifacts.AsNoTracking().Where(f => versionIds.Contains(f.VersionId) && f.Role == FileRole.BasePdf && f.Status == FileStatus.Ready).ToListAsync(ct))
            .GroupBy(f => f.VersionId).ToDictionary(g => g.Key, g => g.First());
        var userIds = assignments.Select(a => a.UserId).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        var byId = assignments.ToDictionary(a => a.Id);
        string? NameOf(Guid? assignmentId) => assignmentId is { } aid && byId.TryGetValue(aid, out var a) ? names.GetValueOrDefault(a.UserId, "?") : null;

        RevisionDto Dto(WorkflowRevision r)
        {
            var own = assignments.Where(a => a.RevisionId == r.Id).ToList();
            var ownStages = stages.Where(s => s.RevisionId == r.Id).ToList();
            var routeFacts = new RouteState(r, ownStages, own).Facts();
            var file = basePdfs.GetValueOrDefault(r.VersionId);
            return new RevisionDto(r.Id, r.Number, r.VersionId, versions[r.VersionId].Number, versions[r.VersionId].ManifestSha256, file?.Id, file?.Sha256, file?.PageCount,
                r.Mode, r.IsFinal, r.ClosedAt is null, r.ClosedAt, r.ClosedReason, r.Version, RouteRules.AllCurrentSigned(routeFacts),
                ownStages.Select(s => new StageDto(s.Id, s.Order, s.Name, s.ReleasedAt is not null, s.ReleasedAt,
                    own.Where(a => a.StageId == s.Id).Select(a => new AssignmentDto(a.Id, a.UserId, names.GetValueOrDefault(a.UserId, "?"), a.Required, a.Status,
                        StateOf(a, s), a.FieldPage is { } p ? new FieldDto(p, a.FieldX!.Value, a.FieldY!.Value, a.FieldW!.Value, a.FieldH!.Value, a.FieldConfirmed) : null,
                        signedAt.TryGetValue(a.Id, out var at) ? at : null, a.ChangeReason, NameOf(a.HandedOverFromId), NameOf(a.ReplacedById))).ToList())).ToList());
        }

        var current = revisions.FirstOrDefault(r => r.ClosedAt is null);
        MyAssignmentDto? mine = null;
        if (current is not null && assignments.FirstOrDefault(a => a.RevisionId == current.Id && a.UserId == actor.UserId && RouteRules.IsActive(a.Status)) is { } my)
        {
            var routeFacts = new RouteState(current, stages.Where(s => s.RevisionId == current.Id).ToList(), assignments.Where(a => a.RevisionId == current.Id).ToList()).Facts();
            var inProgress = doc.Status == DocumentStatus.InProgress;
            var blocked = !DocumentAccessPolicy.CanSign(actor, facts) ? "forbidden" : !inProgress ? "invalid_state" : RouteRules.CanSign(routeFacts, RouteState.Fact(my), actor.UserId);
            mine = new MyAssignmentDto(my.Id, blocked is null, blocked,
                inProgress && DocumentAccessPolicy.CanHandOver(actor, facts) && my.Status == AssignmentStatus.Assigned,
                DocumentAccessPolicy.CanReject(actor, facts) && ((inProgress && my.Status == AssignmentStatus.Assigned)
                    || (doc.Status == DocumentStatus.ReturnedForCorrection && my.Status is AssignmentStatus.Paused or AssignmentStatus.Returned)),
                inProgress && DocumentAccessPolicy.CanReturn(actor, facts) && my.Status == AssignmentStatus.Assigned);
        }
        var electronic = doc.SignatureMethod == SignatureMethod.Electronic;
        var admin = DocumentAccessPolicy.CanEditRoute(actor, facts);
        return new RouteView(doc.Status, doc.SignatureMethod, current is null ? null : Dto(current), revisions.Where(r => r.ClosedAt is not null).Select(Dto).ToList(), mine,
            new RoutePermissions(
                CanEdit: admin && (doc.Status == DocumentStatus.Draft || (electronic && Editable.Contains(doc.Status))),
                CanSuggest: DocumentAccessPolicy.CanSuggestRoute(actor, facts, doc.Status),
                CanRelease: admin && electronic && doc.Status == DocumentStatus.InProgress && current?.Mode == RouteMode.Manual,
                CanFinalise: admin && electronic && doc.Status == DocumentStatus.InProgress,
                CanReturn: electronic && doc.Status == DocumentStatus.InProgress && admin,
                CanResume: electronic && doc.Status == DocumentStatus.ReturnedForCorrection && DocumentAccessPolicy.CanResume(actor, facts),
                CanStartNewRevision: admin && electronic && doc.Status == DocumentStatus.Completed));
    }

    private static string StateOf(SignatoryAssignment a, RouteStage stage) => a.Status switch
    {
        AssignmentStatus.Assigned => stage.ReleasedAt is null ? "waiting" : "to_sign",
        AssignmentStatus.HandedOver => "handed_over",
        _ => a.Status.ToString().ToLowerInvariant(),
    };

    // ---- build / replace the draft route ------------------------------------------------------------------------

    private static async Task<IResult> PutAsync(Guid id, PutRouteRequest? req, HttpContext c, BplDocsDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var (scope, deny) = await BeginAsync(id, c, db, (a, f, d) => DocumentAccessPolicy.CanSuggestRoute(a, f, DocumentStatus.Draft), ct);
        if (deny is not null) return deny;
        await using var s = scope!;
        if (s.Doc.Status != DocumentStatus.Draft) return WrongState();
        if (!await db.DocumentTypes.AnyAsync(t => t.Id == s.Doc.TypeId && t.ElectronicSigningEligible, ct))
            return Problems.Invalid("not_eligible", "This type of document cannot be signed electronically.");
        if (req?.Mode is { } m && !Enum.IsDefined(m)) return Problems.Validation(("mode", "invalid"));

        var stagesIn = req?.Stages ?? [];
        var people = stagesIn.SelectMany(st => st.Signers ?? []).ToList();
        if (stagesIn.Count == 0 || !people.Any(p => p.Required ?? true)) return Problems.Invalid("route_empty", "A route needs at least one required signer.");
        if (stagesIn.Any(st => (st.Signers?.Count ?? 0) == 0)) return Problems.Invalid("stage_empty", "Every stage needs at least one signer.");
        if (stagesIn.Count > MaxStages || people.Count > MaxSigners) return Problems.Invalid("route_too_large", $"At most {MaxStages} stages and {MaxSigners} signers.");
        if (stagesIn.Any(st => st.Name is { } n && (n.Trim().Length > MaxStageName || n.Any(char.IsControl)))) return Problems.Validation(("name", "invalid"));
        if (people.Select(p => p.UserId).Distinct().Count() != people.Count) return Problems.Conflict("duplicate", "A person can hold only one place on the route.");
        foreach (var p in people)
            if ((await EligibleAsync(db, s.Facts, p.UserId, ct)).Error is { } bad) return bad;

        var now = clock.GetUtcNow();
        var state = s.Route;
        if (state is not null && req?.ExpectedVersion is { } token && token != state.Revision.Version) return Stale();
        var latestVersion = await db.DocumentVersions.Where(v => v.DocumentId == id).OrderByDescending(v => v.Number).Select(v => v.Id).FirstAsync(ct);
        if (state is null)
        {
            var revision = new WorkflowRevision { Id = Guid.NewGuid(), DocumentId = id, VersionId = latestVersion, Number = 1, CreatedBy = s.Actor.UserId, CreatedAt = now, IsFinal = true };
            db.WorkflowRevisions.Add(revision);
            state = new RouteState(revision, [], []);
        }
        else Touch(db, state.Revision);
        state.Revision.Mode = req?.Mode ?? RouteMode.Ordered;
        state.Revision.IsFinal = req?.IsFinal ?? true;

        // Replace the stages; a person who stays keeps their row (and so their signature spot).
        var oldStages = state.Stages.ToList();
        var kept = new HashSet<Guid>();
        for (var i = 0; i < stagesIn.Count; i++)
        {
            var stage = new RouteStage { Id = Guid.NewGuid(), RevisionId = state.Revision.Id, Order = i + 1, Name = string.IsNullOrWhiteSpace(stagesIn[i].Name) ? null : stagesIn[i].Name!.Trim() };
            db.RouteStages.Add(stage);
            foreach (var p in stagesIn[i].Signers!)
            {
                var row = state.Assignments.FirstOrDefault(a => a.UserId == p.UserId);
                if (row is null)
                {
                    row = new SignatoryAssignment { Id = Guid.NewGuid(), DocumentId = id, RevisionId = state.Revision.Id, UserId = p.UserId, CreatedBy = s.Actor.UserId, CreatedAt = now.AddTicks(kept.Count * 10) };
                    db.SignatoryAssignments.Add(row);
                }
                row.StageId = stage.Id; row.Required = p.Required ?? true; row.Status = AssignmentStatus.Assigned;
                kept.Add(p.UserId);
            }
        }
        db.SignatoryAssignments.RemoveRange(state.Assignments.Where(a => !kept.Contains(a.UserId)));   // nothing is signed in a draft
        db.RouteStages.RemoveRange(oldStages);
        AuditWriter.Record(db, s.Actor.UserId, "route.drafted", id, c.CorrelationId(),
            new { mode = state.Revision.Mode.ToString(), isFinal = state.Revision.IsFinal, stages = stagesIn.Count, signers = people.Count, byCreator = s.Doc.CreatorId == s.Actor.UserId });
        return await SaveAsync(s, db, c, ct);
    }

    // ---- start at confirmation (called by DocumentCommandEndpoints.ConfirmAsync inside its transaction) ---------

    /// Checks the drafted route and opens its first stage(s). Returns an error result, or null when the route started.
    internal static async Task<IResult?> StartOnConfirmAsync(BplDocsDbContext db, Document doc, DocumentAccessFacts facts, Guid actorId, string correlationId, DateTimeOffset now, CancellationToken ct)
    {
        var state = await LoadOpenAsync(db, doc.Id, ct);
        if (state is null) return Problems.Invalid("route_empty", "Set up who signs before confirming an electronic document.");
        var latestVersion = await db.DocumentVersions.Where(v => v.DocumentId == doc.Id).OrderByDescending(v => v.Number).Select(v => v.Id).FirstAsync(ct);
        if (state.Revision.VersionId != latestVersion)
        {
            // The content changed after the route was drafted: spots must be looked at again on the new pages.
            state.Revision.VersionId = latestVersion;
            foreach (var a in state.Assignments) a.FieldConfirmed = false;
            await db.SaveChangesAsync(ct);
            return Problems.Conflict("field_missing", "The document content changed. Confirm every signature spot again.");
        }
        if (RouteRules.ValidateShape(state.Facts()) is { } shape) return Problems.Invalid(shape, "The signing route is not valid.");
        foreach (var a in state.Assignments.Where(a => RouteRules.IsActive(a.Status)))
            if ((await EligibleAsync(db, facts, a.UserId, ct)).Error is not null)
                return Problems.Conflict("principal_excluded", "A person on the route is excluded from the document or no longer active.");
        if (state.Assignments.Any(a => RouteRules.IsActive(a.Status) && a.Required && !a.FieldConfirmed))
            return Problems.Conflict("field_missing", "Every required signer needs a signature spot before the route can start.");
        Touch(db, state.Revision);
        foreach (var stageId in RouteRules.InitialRelease(state.Facts()))
            Release(db, doc, state, state.Stages.Single(st => st.Id == stageId), null, correlationId, now);
        AuditWriter.Record(db, actorId, "route.started", doc.Id, correlationId,
            new { mode = state.Revision.Mode.ToString(), isFinal = state.Revision.IsFinal, stages = state.Stages.Count, signers = state.Assignments.Count(a => RouteRules.IsActive(a.Status)) },
            versionId: state.Revision.VersionId);
        return null;
    }

    // ---- changes to a started route -----------------------------------------------------------------------------

    private static async Task<IResult> ReleaseAsync(Guid id, Guid sid, TokenRequest? req, HttpContext c, BplDocsDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var (scope, deny) = await BeginAsync(id, c, db, (a, f, _) => DocumentAccessPolicy.CanReleaseStage(a, f), ct);
        if (deny is not null) return deny;
        await using var s = scope!;
        if (req is null) return Problems.Validation(("expectedVersion", "required"));
        if (RequireStarted(s, req.ExpectedVersion) is { } bad) return bad;
        if (s.Doc.Status != DocumentStatus.InProgress || s.Route!.Revision.Mode != RouteMode.Manual) return WrongState();
        var error = RouteRules.CanReleaseStage(s.Route.Facts(), sid);
        if (error == "not_found") return AdminSupport.NotFound();
        if (error is not null) return Problems.Conflict(error, error == "field_missing" ? "A required signer in this stage has no signature spot yet." : "This stage cannot be opened now.");
        Touch(db, s.Route.Revision);
        Release(db, s.Doc, s.Route, s.Route.Stages.Single(st => st.Id == sid), s.Actor.UserId, c.CorrelationId(), clock.GetUtcNow());
        return await SaveAsync(s, db, c, ct);
    }

    private static async Task<IResult> AddAssignmentAsync(Guid id, AddAssignmentRequest? req, HttpContext c, BplDocsDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var (scope, deny) = await BeginAsync(id, c, db, (a, f, _) => DocumentAccessPolicy.CanEditRoute(a, f), ct);
        if (deny is not null) return deny;
        await using var s = scope!;
        if (req is null || req.UserId == Guid.Empty) return Problems.Validation(("userId", "required"));
        if (RequireStarted(s, req.ExpectedVersion) is { } bad) return bad;
        var state = s.Route!;
        var (name, ineligible) = await EligibleAsync(db, s.Facts, req.UserId, ct);
        if (ineligible is not null) return ineligible;
        if (RouteRules.HasActiveAssignment(state.Facts(), req.UserId)) return Problems.Conflict("duplicate", "This person is already on the route.");
        if (state.Assignments.Count(a => RouteRules.IsActive(a.Status)) >= MaxSigners) return Problems.Invalid("route_too_large", $"At most {MaxSigners} signers.");

        var now = clock.GetUtcNow();
        RouteStage stage;
        if (req.StageId is { } stageId)
        {
            if (state.Stages.FirstOrDefault(st => st.Id == stageId) is not { } found) return Problems.Validation(("stageId", "unknown"));
            stage = found;
        }
        else
        {
            if (state.Stages.Count >= MaxStages) return Problems.Invalid("route_too_large", $"At most {MaxStages} stages.");
            stage = new RouteStage { Id = Guid.NewGuid(), RevisionId = state.Revision.Id, Order = state.Stages.Max(st => st.Order) + 1 };
            db.RouteStages.Add(stage); state.Stages.Add(stage);
        }
        var row = new SignatoryAssignment { Id = Guid.NewGuid(), DocumentId = id, RevisionId = state.Revision.Id, StageId = stage.Id, UserId = req.UserId, Required = req.Required ?? true,
            Status = s.Doc.Status == DocumentStatus.ReturnedForCorrection ? AssignmentStatus.Paused : AssignmentStatus.Assigned, CreatedBy = s.Actor.UserId, CreatedAt = now };
        db.SignatoryAssignments.Add(row); state.Assignments.Add(row);
        Touch(db, state.Revision);
        AuditWriter.Record(db, s.Actor.UserId, "route.signer_added", id, c.CorrelationId(), new { signer = name, userId = req.UserId, stage = stage.Order, required = row.Required },
            versionId: state.Revision.VersionId);
        Advance(db, s.Doc, state, c.CorrelationId(), now);
        return await SaveAsync(s, db, c, ct);
    }

    private static async Task<IResult> ReplaceAsync(Guid id, Guid aid, ReplaceRequest? req, HttpContext c, BplDocsDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var (scope, deny) = await BeginAsync(id, c, db, (a, f, _) => DocumentAccessPolicy.CanReplaceSigner(a, f), ct);
        if (deny is not null) return deny;
        await using var s = scope!;
        var errors = new List<(string, string)>();
        var reason = Reason(req?.Reason, errors);
        if (req is null || req.UserId == Guid.Empty) errors.Add(("userId", "required"));
        if (errors.Count > 0) return Problems.Validation(errors.ToArray());
        if (RequireStarted(s, req!.ExpectedVersion) is { } bad) return bad;
        var state = s.Route!;
        var old = state.Assignments.FirstOrDefault(a => a.Id == aid);
        if (old is null) return AdminSupport.NotFound();
        if (old.Status == AssignmentStatus.Signed) return Problems.Conflict("already_signed", "This person has already signed.");
        if (!RouteRules.IsActive(old.Status)) return Problems.Conflict("assignment_inactive", "This place is no longer on the route.");
        var (name, ineligible) = await EligibleAsync(db, s.Facts, req.UserId, ct);
        if (ineligible is not null) return ineligible;
        if (RouteRules.HasActiveAssignment(state.Facts(), req.UserId)) return Problems.Conflict("duplicate", "This person is already on the route.");

        var now = clock.GetUtcNow();
        var row = TakeOver(db, state, old, req.UserId, s.Actor.UserId, now, AssignmentStatus.Replaced, reason!, handedOver: false);
        var oldName = await db.Users.Where(u => u.Id == old.UserId).Select(u => u.DisplayName).SingleAsync(ct);
        AuditWriter.Record(db, s.Actor.UserId, "route.signer_replaced", id, c.CorrelationId(), new { from = oldName, to = name, fromUserId = old.UserId, toUserId = row.UserId, reason },
            versionId: state.Revision.VersionId);
        return await SaveAsync(s, db, c, ct);
    }

    /// The new person takes the same stage, spot and standing; the old row is closed and points at the new one.
    internal static SignatoryAssignment TakeOver(BplDocsDbContext db, RouteState state, SignatoryAssignment old, Guid toUserId, Guid by, DateTimeOffset now,
        AssignmentStatus closedAs, string reason, bool handedOver)
    {
        var row = new SignatoryAssignment
        {
            Id = Guid.NewGuid(), DocumentId = old.DocumentId, RevisionId = old.RevisionId, StageId = old.StageId, UserId = toUserId, Required = old.Required,
            Status = old.Status == AssignmentStatus.Returned ? AssignmentStatus.Paused : old.Status, HandedOverFromId = handedOver ? old.Id : null,
            FieldPage = old.FieldPage, FieldX = old.FieldX, FieldY = old.FieldY, FieldW = old.FieldW, FieldH = old.FieldH, FieldConfirmed = old.FieldConfirmed,
            CreatedBy = by, CreatedAt = now,
        };
        old.Status = closedAs; old.ReplacedById = row.Id; old.ChangeReason = reason;
        db.SignatoryAssignments.Add(row); state.Assignments.Add(row);
        Touch(db, state.Revision);
        return row;
    }

    private static async Task<IResult> RemoveAsync(Guid id, Guid aid, RemoveRequest? req, HttpContext c, BplDocsDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var (scope, deny) = await BeginAsync(id, c, db, (a, f, _) => DocumentAccessPolicy.CanEditRoute(a, f), ct);
        if (deny is not null) return deny;
        await using var s = scope!;
        var errors = new List<(string, string)>();
        var reason = Reason(req?.Reason, errors);
        if (errors.Count > 0) return Problems.Validation(errors.ToArray());
        if (RequireStarted(s, req!.ExpectedVersion) is { } bad) return bad;
        var removed = await RemoveCoreAsync(db, s.Doc, s.Route!, aid, s.Actor.UserId, reason!, c.CorrelationId(), clock.GetUtcNow(), ct);
        return removed ?? await SaveAsync(s, db, c, ct);
    }

    /// Takes an unsigned person off the route (also used by "remove from route and exclude"). Null = done, not yet saved.
    internal static async Task<IResult?> RemoveCoreAsync(BplDocsDbContext db, Document doc, RouteState state, Guid assignmentId, Guid by, string reason, string correlationId, DateTimeOffset now, CancellationToken ct)
    {
        var row = state.Assignments.FirstOrDefault(a => a.Id == assignmentId);
        if (row is null) return AdminSupport.NotFound();
        if (row.Status == AssignmentStatus.Signed) return Problems.Conflict("already_signed", "This person has already signed; a signature cannot be removed.");
        if (!RouteRules.IsActive(row.Status)) return Problems.Conflict("assignment_inactive", "This place is no longer on the route.");
        row.Status = AssignmentStatus.Removed; row.ChangeReason = reason;
        if (RouteRules.ValidateShape(state.Facts()) is { } shape and ("route_empty" or "stage_empty"))
            return Problems.Invalid(shape == "stage_empty" ? "stage_empty" : "route_empty", "The route would be left without a required signer, or a stage without anyone. Replace the person instead.");
        Touch(db, state.Revision);
        var name = await db.Users.Where(u => u.Id == row.UserId).Select(u => u.DisplayName).SingleAsync(ct);
        AuditWriter.Record(db, by, "route.signer_removed", doc.Id, correlationId, new { signer = name, userId = row.UserId, reason }, versionId: state.Revision.VersionId);
        Advance(db, doc, state, correlationId, now);
        return null;
    }

    private static async Task<IResult> FieldAsync(Guid id, Guid aid, FieldRequest? req, HttpContext c, BplDocsDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var (scope, deny) = await BeginAsync(id, c, db, (a, f, _) => DocumentAccessPolicy.CanEditRoute(a, f), ct);
        if (deny is not null) return deny;
        await using var s = scope!;
        if (req is null) return Problems.Validation(("field", "required"));
        var draft = s.Doc.Status == DocumentStatus.Draft;
        if (s.Route is null || !(draft || (s.Doc.SignatureMethod == SignatureMethod.Electronic && Editable.Contains(s.Doc.Status)))) return WrongState();
        if (s.Route.Revision.Version != req.ExpectedVersion) return Stale();
        var row = s.Route.Assignments.FirstOrDefault(a => a.Id == aid);
        if (row is null) return AdminSupport.NotFound();
        if (row.Status == AssignmentStatus.Signed) return Problems.Conflict("already_signed", "This person has already signed; the spot cannot move.");
        if (!RouteRules.IsActive(row.Status)) return Problems.Conflict("assignment_inactive", "This place is no longer on the route.");
        var pageCount = await db.FileArtifacts.AsNoTracking().Where(f => f.VersionId == s.Route.Revision.VersionId && f.Role == FileRole.BasePdf && f.Status == FileStatus.Ready)
            .Select(f => f.PageCount).FirstOrDefaultAsync(ct);
        var field = new SignatureField(req.Page, req.X, req.Y, req.W, req.H);
        if (SignatureFieldRules.Validate(field, pageCount ?? 0) is { } invalid) return Problems.Invalid(invalid, "The signature spot must lie inside the page and be large enough to sign in.");
        row.FieldPage = field.Page; row.FieldX = Math.Round(field.X, 5); row.FieldY = Math.Round(field.Y, 5);
        row.FieldW = Math.Min(Math.Round(field.W, 5), 1 - row.FieldX.Value); row.FieldH = Math.Min(Math.Round(field.H, 5), 1 - row.FieldY.Value);
        row.FieldConfirmed = true;
        Touch(db, s.Route.Revision);
        var name = await db.Users.Where(u => u.Id == row.UserId).Select(u => u.DisplayName).SingleAsync(ct);
        AuditWriter.Record(db, s.Actor.UserId, "route.field_placed", id, c.CorrelationId(), new { signer = name, page = field.Page }, versionId: s.Route.Revision.VersionId);
        Advance(db, s.Doc, s.Route, c.CorrelationId(), clock.GetUtcNow());
        return await SaveAsync(s, db, c, ct);
    }

    private static async Task<IResult> FinaliseAsync(Guid id, FinalRequest? req, HttpContext c, BplDocsDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var (scope, deny) = await BeginAsync(id, c, db, (a, f, _) => DocumentAccessPolicy.CanFinaliseRoute(a, f), ct);
        if (deny is not null) return deny;
        await using var s = scope!;
        if (req is null) return Problems.Validation(("expectedVersion", "required"));
        if (RequireStarted(s, req.ExpectedVersion) is { } bad) return bad;
        if (s.Doc.Status != DocumentStatus.InProgress) return WrongState();
        s.Route!.Revision.IsFinal = req.IsFinal ?? true;
        Touch(db, s.Route.Revision);
        AuditWriter.Record(db, s.Actor.UserId, s.Route.Revision.IsFinal ? "route.marked_final" : "route.reopened_for_additions", id, c.CorrelationId(),
            new { revision = s.Route.Revision.Number }, versionId: s.Route.Revision.VersionId);
        Advance(db, s.Doc, s.Route, c.CorrelationId(), clock.GetUtcNow());
        return await SaveAsync(s, db, c, ct);
    }

    /// Gate 3: a completed record is never edited. A late signer needs an explicit new revision; the earlier revision,
    /// its signatures and its final PDF stay as they were.
    private static async Task<IResult> NewRevisionAsync(Guid id, NewRevisionRequest? req, HttpContext c, BplDocsDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var (scope, deny) = await BeginAsync(id, c, db, (a, f, _) => DocumentAccessPolicy.CanEditRoute(a, f), ct);
        if (deny is not null) return deny;
        await using var s = scope!;
        var next = ElectronicWorkflow.Next(s.Doc.Status, ElectronicAction.NewRevision);
        if (s.Doc.SignatureMethod != SignatureMethod.Electronic || next.Error is not null || s.Route is not null) return WrongState();
        var people = req?.Signers ?? [];
        if (!people.Any(p => p.Required ?? true)) return Problems.Invalid("route_empty", "A route needs at least one required signer.");
        if (people.Count > MaxSigners) return Problems.Invalid("route_too_large", $"At most {MaxSigners} signers.");
        if (people.Select(p => p.UserId).Distinct().Count() != people.Count) return Problems.Conflict("duplicate", "A person can hold only one place on the route.");
        var versionId = await db.DocumentVersions.Where(v => v.DocumentId == id).OrderByDescending(v => v.Number).Select(v => v.Id).FirstAsync(ct);
        var alreadySigned = await db.SignatureEvidence.AsNoTracking().Where(e => e.DocumentId == id && e.VersionId == versionId).Select(e => e.SignerId).ToListAsync(ct);
        foreach (var p in people)
        {
            if ((await EligibleAsync(db, s.Facts, p.UserId, ct)).Error is { } bad) return bad;
            if (alreadySigned.Contains(p.UserId)) return Problems.Conflict("duplicate", "This person has already signed this version.");
        }
        var now = clock.GetUtcNow();
        var number = await db.WorkflowRevisions.Where(r => r.DocumentId == id).MaxAsync(r => r.Number, ct) + 1;
        var revision = new WorkflowRevision { Id = Guid.NewGuid(), DocumentId = id, VersionId = versionId, Number = number, Mode = RouteMode.AnyOrder, IsFinal = true, CreatedBy = s.Actor.UserId, CreatedAt = now };
        var stage = new RouteStage { Id = Guid.NewGuid(), RevisionId = revision.Id, Order = 1 };
        db.WorkflowRevisions.Add(revision); db.RouteStages.Add(stage);
        var i = 0;
        foreach (var p in people)
            db.SignatoryAssignments.Add(new SignatoryAssignment { Id = Guid.NewGuid(), DocumentId = id, RevisionId = revision.Id, StageId = stage.Id, UserId = p.UserId,
                Required = p.Required ?? true, CreatedBy = s.Actor.UserId, CreatedAt = now.AddTicks(10 * i++) });
        s.Doc.Status = next.Status;
        AuditWriter.Record(db, s.Actor.UserId, "route.revision_started", id, c.CorrelationId(), new { revision = number, signers = people.Count, status = next.Status.ToString() },
            "RouteRevisionStarted", versionId);
        return await SaveAsync(s, db, c, ct);
    }

    // ---- return for correction, reject, resume (D-039 Q4) -------------------------------------------------------

    /// A signer whose turn has not passed, or the route admin, sends the document back with a reason. Signing pauses for
    /// everyone; signatures already given stay valid unless the content is then replaced (gate 5).
    private static async Task<IResult> ReturnAsync(Guid id, ReasonRequest? req, HttpContext c, BplDocsDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var (scope, deny) = await BeginAsync(id, c, db, (a, f, _) => DocumentAccessPolicy.CanReturn(a, f), ct);
        if (deny is not null) return deny;
        await using var s = scope!;
        var errors = new List<(string, string)>();
        var reason = Reason(req?.Reason, errors);
        if (errors.Count > 0) return Problems.Validation(errors.ToArray());
        var next = ElectronicWorkflow.Next(s.Doc.Status, ElectronicAction.Return);
        if (s.Doc.SignatureMethod != SignatureMethod.Electronic || next.Error is not null || s.Route is null) return WrongState();
        var admin = DocumentAccessPolicy.CanEditRoute(s.Actor, s.Facts);
        var mine = s.Route.Assignments.FirstOrDefault(a => a.UserId == s.Actor.UserId && RouteRules.IsActive(a.Status));
        if (!admin && mine?.Status != AssignmentStatus.Assigned) return Problems.Conflict("already_signed", "You have already signed; ask the document administrator to return it.");
        foreach (var a in s.Route.Assignments.Where(a => a.Status == AssignmentStatus.Assigned)) a.Status = AssignmentStatus.Paused;
        if (mine is { Status: AssignmentStatus.Paused }) { mine.Status = AssignmentStatus.Returned; mine.ChangeReason = reason; }
        s.Doc.Status = next.Status;
        Touch(db, s.Route.Revision);
        var name = await db.Users.Where(u => u.Id == s.Actor.UserId).Select(u => u.DisplayName).SingleAsync(ct);
        AuditWriter.Record(db, s.Actor.UserId, "route.returned", id, c.CorrelationId(), new { by = name, reason, status = next.Status.ToString() }, "RouteReturned", s.Route.Revision.VersionId);
        return await SaveAsync(s, db, c, ct);
    }

    /// The admin lets signing continue on the same content: earlier signatures still count.
    private static async Task<IResult> ResumeAsync(Guid id, HttpContext c, BplDocsDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var (scope, deny) = await BeginAsync(id, c, db, (a, f, _) => DocumentAccessPolicy.CanResume(a, f), ct);
        if (deny is not null) return deny;
        await using var s = scope!;
        var next = ElectronicWorkflow.Next(s.Doc.Status, ElectronicAction.Resume);
        if (s.Doc.SignatureMethod != SignatureMethod.Electronic || next.Error is not null || s.Route is null) return WrongState();
        foreach (var a in s.Route.Assignments.Where(a => a.Status is AssignmentStatus.Paused or AssignmentStatus.Returned)) a.Status = AssignmentStatus.Assigned;
        s.Doc.Status = next.Status;
        Touch(db, s.Route.Revision);
        AuditWriter.Record(db, s.Actor.UserId, "route.resumed", id, c.CorrelationId(), new { status = next.Status.ToString() }, "RouteResumed", s.Route.Revision.VersionId);
        Advance(db, s.Doc, s.Route, c.CorrelationId(), clock.GetUtcNow());
        return await SaveAsync(s, db, c, ct);
    }

    /// A signer who has not signed refuses the document. Final: the route is closed and the history kept.
    private static async Task<IResult> RejectAsync(Guid id, ReasonRequest? req, HttpContext c, BplDocsDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var (scope, deny) = await BeginAsync(id, c, db, (a, f, _) => DocumentAccessPolicy.CanReject(a, f), ct);
        if (deny is not null) return deny;
        await using var s = scope!;
        var errors = new List<(string, string)>();
        var reason = Reason(req?.Reason, errors);
        if (errors.Count > 0) return Problems.Validation(errors.ToArray());
        var next = ElectronicWorkflow.Next(s.Doc.Status, ElectronicAction.Reject);
        if (s.Doc.SignatureMethod != SignatureMethod.Electronic || next.Error is not null || s.Route is null) return WrongState();
        var mine = s.Route.Assignments.FirstOrDefault(a => a.UserId == s.Actor.UserId && RouteRules.IsActive(a.Status));
        if (mine is null) return Problems.Forbidden("forbidden");
        if (mine.Status == AssignmentStatus.Signed) return Problems.Conflict("already_signed", "You have already signed this document.");
        var now = clock.GetUtcNow();
        mine.Status = AssignmentStatus.Rejected; mine.ChangeReason = reason;
        s.Route.Revision.ClosedAt = now; s.Route.Revision.ClosedReason = "rejected";
        s.Doc.Status = next.Status;
        var name = await db.Users.Where(u => u.Id == s.Actor.UserId).Select(u => u.DisplayName).SingleAsync(ct);
        AuditWriter.Record(db, s.Actor.UserId, "route.rejected", id, c.CorrelationId(), new { by = name, reason, status = next.Status.ToString() }, "RouteRejected", s.Route.Revision.VersionId);
        return await SaveAsync(s, db, c, ct);
    }

    // ---- hand over (D-039 Q3) -----------------------------------------------------------------------------------

    /// A signer who has not signed passes their place to another company person, with a reason. The new person signs as
    /// themselves in the same stage and spot; route, history and the evidence page show both. Not delegation.
    private static async Task<IResult> HandOverAsync(Guid id, Guid aid, HandOverRequest? req, HttpContext c, BplDocsDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var (scope, deny) = await BeginAsync(id, c, db, (a, f, _) => DocumentAccessPolicy.CanHandOver(a, f), ct);
        if (deny is not null) return deny;
        await using var s = scope!;
        var errors = new List<(string, string)>();
        var reason = Reason(req?.Reason, errors);
        if (req is null || req.UserId == Guid.Empty) errors.Add(("userId", "required"));
        if (errors.Count > 0) return Problems.Validation(errors.ToArray());
        if (s.Doc.SignatureMethod != SignatureMethod.Electronic || s.Doc.Status != DocumentStatus.InProgress || s.Route is null) return WrongState();
        var mine = s.Route.Assignments.FirstOrDefault(a => a.Id == aid);
        if (mine is null || mine.UserId != s.Actor.UserId) return Problems.Forbidden("not_assignee");
        var cannot = RouteRules.CanHandOver(s.Route.Facts(), RouteState.Fact(mine), s.Actor.UserId, req!.UserId);
        if (cannot == "duplicate") return Problems.Conflict("duplicate", "This person is already on the route.");
        if (cannot is not null) return Problems.Conflict(cannot, "This place can no longer be handed over.");
        var (toName, ineligible) = await EligibleAsync(db, s.Facts, req.UserId, ct);
        if (ineligible is not null) return ineligible;
        var row = TakeOver(db, s.Route, mine, req.UserId, s.Actor.UserId, clock.GetUtcNow(), AssignmentStatus.HandedOver, reason!, handedOver: true);
        var fromName = await db.Users.Where(u => u.Id == s.Actor.UserId).Select(u => u.DisplayName).SingleAsync(ct);
        AuditWriter.Record(db, s.Actor.UserId, "route.handed_over", id, c.CorrelationId(), new { from = fromName, to = toName, fromUserId = mine.UserId, toUserId = row.UserId, reason },
            "RouteHandedOver", s.Route.Revision.VersionId);
        // The person who handed over may no longer be able to see the document, so no route view is returned.
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException e) when (e.InnerException is Npgsql.PostgresException { SqlState: "23505" }) { return Problems.Conflict("duplicate", "This person is already on the route."); }
        await s.Tx.CommitAsync(ct);
        return Results.Ok(new { assignmentId = row.Id, toDisplayName = toName });
    }
}
