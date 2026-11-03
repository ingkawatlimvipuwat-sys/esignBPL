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
        b.Entity<ReferenceCounter>(e => { e.HasKey(x => x.Year); e.Property(x => x.Year).ValueGeneratedNever(); });
    }
}

public sealed class ReferenceCounter { public int Year { get; init; } public long LastValue { get; set; } }
