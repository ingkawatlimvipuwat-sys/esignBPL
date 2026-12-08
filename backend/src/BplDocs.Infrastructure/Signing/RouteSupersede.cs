using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Audit;
using BplDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Infrastructure.Signing;

/// Gate 5: corrected content needs fresh signatures. When a new version arrives for an electronic document that was
/// returned for correction, the open route is closed as history (its signatures stay attached to the old version) and a
/// new route for the new version is opened with the same people. Signature spots are copied as unconfirmed suggestions,
/// because pages may have moved (D-039 Q1); nothing opens for signing until the admin confirms them.
public static class RouteSupersede
{
    /// Whether an electronic document may take a new content version in this status. Draft: free. Returned for
    /// correction: yes, with a new route. While signing, finalising, completed or rejected: no.
    public static bool AllowsNewVersion(SignatureMethod method, DocumentStatus status) =>
        method != SignatureMethod.Electronic || status is DocumentStatus.Draft or DocumentStatus.Registered or DocumentStatus.ReturnedForCorrection;

    /// Call inside the transaction that adds the version, with the document row locked. No-op unless the document is
    /// an electronic one returned for correction.
    public static async Task ApplyAsync(BplDocsDbContext ctx, Document doc, Guid newVersionId, int newVersionNumber, Guid userId, string correlationId, DateTimeOffset now, CancellationToken ct)
    {
        if (doc.SignatureMethod != SignatureMethod.Electronic) return;
        var next = ElectronicWorkflow.Next(doc.Status, ElectronicAction.NewVersion);
        if (next.Error is not null) return;
        var old = await ctx.WorkflowRevisions.SingleOrDefaultAsync(r => r.DocumentId == doc.Id && r.ClosedAt == null, ct);
        if (old is null) return;
        var oldStages = await ctx.RouteStages.Where(s => s.RevisionId == old.Id).OrderBy(s => s.Order).ToListAsync(ct);
        var oldAssignments = await ctx.SignatoryAssignments.Where(a => a.RevisionId == old.Id).OrderBy(a => a.CreatedAt).ThenBy(a => a.Id).ToListAsync(ct);

        old.ClosedAt = now; old.ClosedReason = "superseded_by_version";
        // The partial unique index allows one open route per document: close the old one before the new one is inserted.
        await ctx.SaveChangesAsync(ct);

        var revision = new WorkflowRevision { Id = Guid.NewGuid(), DocumentId = doc.Id, VersionId = newVersionId, Number = old.Number + 1, Mode = old.Mode, IsFinal = old.IsFinal, CreatedBy = userId, CreatedAt = now };
        ctx.WorkflowRevisions.Add(revision);
        var stageMap = new Dictionary<Guid, Guid>();
        foreach (var s in oldStages)
        {
            var stage = new RouteStage { Id = Guid.NewGuid(), RevisionId = revision.Id, Order = s.Order, Name = s.Name };
            ctx.RouteStages.Add(stage); stageMap[s.Id] = stage.Id;
        }
        var i = 0;
        foreach (var a in oldAssignments.Where(a => RouteRules.IsActive(a.Status)))
        {
            ctx.SignatoryAssignments.Add(new SignatoryAssignment
            {
                Id = Guid.NewGuid(), DocumentId = doc.Id, RevisionId = revision.Id, StageId = stageMap[a.StageId], UserId = a.UserId, Required = a.Required,
                Status = AssignmentStatus.Assigned, FieldPage = a.FieldPage, FieldX = a.FieldX, FieldY = a.FieldY, FieldW = a.FieldW, FieldH = a.FieldH, FieldConfirmed = false,
                CreatedBy = userId, CreatedAt = now.AddTicks(10 * i++),
            });
            // Unsigned places on the old route end here; signed ones stay as the record of who signed the old version.
            if (a.Status != AssignmentStatus.Signed) { a.Status = AssignmentStatus.Removed; a.ChangeReason = "superseded_by_version"; }
        }
        doc.Status = next.Status;
        AuditWriter.Record(ctx, userId, "route.restarted_for_new_version", doc.Id, correlationId,
            new { version = newVersionNumber, revision = revision.Number, signers = i, status = doc.Status.ToString() }, "RouteRestarted", newVersionId);
    }
}
