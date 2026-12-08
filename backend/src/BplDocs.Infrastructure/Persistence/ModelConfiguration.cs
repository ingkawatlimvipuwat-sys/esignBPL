using BplDocs.Domain.Access;
using BplDocs.Domain.Audit;
using BplDocs.Domain.Documents;
using BplDocs.Domain.Organization;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Infrastructure.Persistence;

internal static class ModelConfiguration
{
    public static void Apply(ModelBuilder b)
    {
        b.HasPostgresExtension("pg_trgm");

        b.Entity<User>(e => { e.HasKey(x => x.Id); e.HasIndex(x => new { x.Issuer, x.Subject }).IsUnique(); });
        b.Entity<Department>(e => { e.HasKey(x => x.Id); e.HasIndex(x => x.Code).IsUnique(); });
        b.Entity<Role>(e => { e.HasKey(x => x.Id); e.HasIndex(x => x.Key).IsUnique();
            e.Property(x => x.Capabilities).HasColumnType("integer[]"); });
        b.Entity<Membership>(e => { e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.UserId, x.RoleId, x.DepartmentId }).IsUnique().AreNullsDistinct(false); });
        b.Entity<Group>(e => e.HasKey(x => x.Id));
        b.Entity<GroupMember>(e => e.HasKey(x => new { x.GroupId, x.UserId }));
        b.Entity<DocumentType>(e => { e.HasKey(x => x.Id); e.HasIndex(x => x.Key).IsUnique(); });

        b.Entity<Document>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.Reference).IsUnique();
            e.Property(x => x.Version).IsRowVersion();     // Npgsql maps uint IsRowVersion to xmin
            e.Property(x => x.Tags).HasColumnType("text[]");
            e.HasIndex(x => x.Title).HasMethod("gin").HasOperators("gin_trgm_ops");
            e.HasMany(x => x.Versions).WithOne().HasForeignKey(v => v.DocumentId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.AccessEntries).WithOne().HasForeignKey(a => a.DocumentId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.DepartmentId);
            e.HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<DocumentType>().WithMany().HasForeignKey(x => x.TypeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatorId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<DocumentVersion>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.DocumentId, x.Number }).IsUnique();
            e.HasMany(x => x.Files).WithOne().HasForeignKey(f => f.VersionId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<FileArtifact>(e => { e.HasKey(x => x.Id); e.HasIndex(x => x.StorageKey).IsUnique(); });
        b.Entity<DocumentPageText>(e =>
        {
            e.HasKey(x => new { x.FileId, x.Page });
            e.HasOne<FileArtifact>().WithMany().HasForeignKey(x => x.FileId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.Text).HasMethod("gin").HasOperators("gin_trgm_ops");
        });
        b.Entity<AccessEntry>(e => { e.HasKey(x => x.Id); e.Ignore(x => x.IsActive);
            e.HasIndex(x => new { x.DocumentId, x.PrincipalKind, x.PrincipalId });
            // At most one ACTIVE entry per (document, principal, effect); revoked rows are history.
            e.HasIndex(x => new { x.DocumentId, x.PrincipalKind, x.PrincipalId, x.Effect }).IsUnique().HasDatabaseName("ux_access_entries_active")
                .HasFilter("revoked_at IS NULL"); });
        b.Entity<ExclusionRequest>(e => { e.HasKey(x => x.Id);
            // Status 0 = Pending (enum stored as integer): one pending request per document and target.
            e.HasIndex(x => new { x.DocumentId, x.TargetUserId }).IsUnique().HasDatabaseName("ux_exclusion_requests_pending").HasFilter("status = 0"); });
        b.Entity<SavedView>(e => { e.HasKey(x => x.Id); e.Property(x => x.QueryJson).HasColumnType("jsonb"); });
        b.Entity<AuditEvent>(e => { e.HasKey(x => x.Id); e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.Property(x => x.SummaryJson).HasColumnType("jsonb"); e.HasIndex(x => x.DocumentId); });
        b.Entity<OutboxMessage>(e => { e.HasKey(x => x.Id); e.Property(x => x.PayloadJson).HasColumnType("jsonb");
            e.HasIndex(x => x.ProcessedAt); });
        b.Entity<IdempotencyRecord>(e => e.HasKey(x => new { x.UserId, x.Key }));

        // ---- Stage 2: paper signing -----------------------------------------------------------------------------
        b.Entity<Document>(e => { e.Property(x => x.CurrentCustodian).HasMaxLength(200); e.Property(x => x.CurrentPaperLocation).HasMaxLength(200); });
        b.Entity<ExpectedSignatory>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.DocumentId);
            e.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.ExternalName).HasMaxLength(200);
            e.Property(x => x.ExternalOrganisation).HasMaxLength(200);
            e.Property(x => x.Position).HasMaxLength(100);
            // Exactly one of: a company person, or an outsider with a non-blank name (D-037 Q3).
            e.ToTable(t => t.HasCheckConstraint("ck_expected_signatories_person_xor_name",
                "(user_id IS NOT NULL) <> (external_name IS NOT NULL AND btrim(external_name) <> '')"));
        });
        b.Entity<PhysicalSubmission>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.DocumentId);
            e.HasIndex(x => new { x.SubmittedBy, x.IdempotencyKey }).IsUnique();
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<DocumentVersion>().WithMany().HasForeignKey(x => x.VersionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FileArtifact>().WithMany().HasForeignKey(x => x.ScanFileId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.SubmittedBy).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<PhysicalVerification>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.DocumentId);
            e.Property(x => x.ChecksJson).HasColumnType("jsonb");
            e.Property(x => x.SignatoriesJson).HasColumnType("jsonb");
            e.Property(x => x.Custodian).HasMaxLength(200);
            e.Property(x => x.Location).HasMaxLength(200);
            e.Property(x => x.Reason).HasMaxLength(1000);
            e.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<DocumentVersion>().WithMany().HasForeignKey(x => x.VersionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PhysicalSubmission>().WithMany().HasForeignKey(x => x.SubmissionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CheckerId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<ImportFacts>(e =>
        {
            e.HasKey(x => x.DocumentId);
            e.HasOne<Document>().WithOne().HasForeignKey<ImportFacts>(x => x.DocumentId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.StatedSignatories).HasColumnType("text[]");
            e.Property(x => x.Custodian).HasMaxLength(200);
            e.Property(x => x.Location).HasMaxLength(200);
            // Unknown stays explicitly unknown (I5): a date or the unknown flag, never both or neither; no names when unknown.
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_import_facts_date_xor_unknown", "(signing_date IS NULL) = signing_date_unknown");
                t.HasCheckConstraint("ck_import_facts_signatories_unknown_empty", "NOT (signatories_unknown AND cardinality(stated_signatories) > 0)");
            });
        });
        b.Entity<CustodyEvent>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.DocumentId);
            e.Property(x => x.Custodian).HasMaxLength(200);
            e.Property(x => x.Location).HasMaxLength(200);
            e.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.RecordedBy).OnDelete(DeleteBehavior.Restrict);
        });

        // ---- Stage 3: electronic signing ------------------------------------------------------------------------
        b.Entity<WorkflowRevision>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Version).IsRowVersion();
            e.Property(x => x.ClosedReason).HasMaxLength(50);
            e.HasIndex(x => new { x.DocumentId, x.Number }).IsUnique();
            // One open route per document.
            e.HasIndex(x => x.DocumentId).IsUnique().HasDatabaseName("ux_workflow_revisions_open").HasFilter("closed_at IS NULL");
            e.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<DocumentVersion>().WithMany().HasForeignKey(x => x.VersionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedBy).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<RouteStage>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.Name).HasMaxLength(100);
            e.HasIndex(x => x.RevisionId);
            e.HasOne<WorkflowRevision>().WithMany().HasForeignKey(x => x.RevisionId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<SignatoryAssignment>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.ChangeReason).HasMaxLength(1000);
            e.HasIndex(x => new { x.DocumentId, x.UserId });
            e.HasIndex(x => x.StageId);
            // One active place per person per route. Active = Assigned(0), Signed(1), Paused(2), Returned(6) (RouteRules.IsActive).
            e.HasIndex(x => new { x.RevisionId, x.UserId }).IsUnique().HasDatabaseName("ux_signatory_assignments_active").HasFilter("status IN (0, 1, 2, 6)");
            e.HasOne<Document>().WithMany(d => d.Assignments).HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<WorkflowRevision>().WithMany().HasForeignKey(x => x.RevisionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<RouteStage>().WithMany().HasForeignKey(x => x.StageId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedBy).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t =>
            {
                // The spot is all there or not at all, lies inside the page, and only a placed spot can be confirmed.
                t.HasCheckConstraint("ck_signatory_assignments_field_complete",
                    "num_nulls(field_page, field_x, field_y, field_w, field_h) IN (0, 5)");
                t.HasCheckConstraint("ck_signatory_assignments_field_in_page",
                    "field_page IS NULL OR (field_page >= 1 AND field_x >= 0 AND field_y >= 0 AND field_w > 0 AND field_h > 0 AND field_x + field_w <= 1 AND field_y + field_h <= 1)");
                t.HasCheckConstraint("ck_signatory_assignments_confirmed_has_field", "NOT field_confirmed OR field_page IS NOT NULL");
            });
        });
        b.Entity<SignatureEvidence>(e =>
        {
            e.ToTable("signature_evidence");
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.AssignmentId).IsUnique();                              // no double signing
            e.HasIndex(x => new { x.SignerId, x.IdempotencyKey }).IsUnique();
            // The chain cannot fork: one first record per document, one successor per record.
            e.HasIndex(x => new { x.DocumentId, x.PreviousEvidenceSha256 }).IsUnique().AreNullsDistinct(false);
            e.Property(x => x.StrokesJson).HasColumnType("text");
            e.Property(x => x.IdempotencyKey).HasMaxLength(100);
            e.Property(x => x.AuthMethod).HasMaxLength(50);
            e.Property(x => x.IntentText).HasMaxLength(500);
            e.Property(x => x.IntentLanguage).HasMaxLength(10);
            foreach (var hash in new[] { nameof(SignatureEvidence.BasePdfSha256), nameof(SignatureEvidence.ManifestSha256), nameof(SignatureEvidence.StrokesSha256),
                         nameof(SignatureEvidence.PreviousEvidenceSha256), nameof(SignatureEvidence.EvidenceSha256) })
                e.Property(hash).HasMaxLength(64);
            e.HasOne<SignatoryAssignment>().WithMany().HasForeignKey(x => x.AssignmentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<DocumentVersion>().WithMany().HasForeignKey(x => x.VersionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<WorkflowRevision>().WithMany().HasForeignKey(x => x.RevisionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.SignerId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<StoredSignature>(e =>
        {
            e.HasKey(x => x.Id);
            e.Property(x => x.StrokesJson).HasColumnType("text");
            e.HasIndex(x => x.UserId).IsUnique().HasDatabaseName("ux_stored_signatures_current").HasFilter("replaced_at IS NULL");
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<FinalisationJob>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.RevisionId).IsUnique();                                // one job per completed route
            e.HasIndex(x => new { x.Status, x.NextAttemptAt });
            e.Property(x => x.LastError).HasMaxLength(2000);
            e.HasOne<Document>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<WorkflowRevision>().WithMany().HasForeignKey(x => x.RevisionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FileArtifact>().WithMany().HasForeignKey(x => x.FinalPdfFileId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<FileArtifact>().WithMany().HasForeignKey(x => x.EvidenceFileId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<ReferenceCounter>(e => { e.HasKey(x => x.Year); e.Property(x => x.Year).ValueGeneratedNever(); });
    }
}

public sealed class ReferenceCounter { public int Year { get; init; } public long LastValue { get; set; } }
