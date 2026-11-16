using BplDocs.Domain.Access;
using BplDocs.Domain.Audit;
using BplDocs.Domain.Documents;
using BplDocs.Domain.Organization;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Infrastructure.Persistence;

public sealed class BplDocsDbContext(DbContextOptions<BplDocsDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<Group> Groups => Set<Group>();
    public DbSet<GroupMember> GroupMembers => Set<GroupMember>();
    public DbSet<DocumentType> DocumentTypes => Set<DocumentType>();
    public DbSet<Document> Documents => Set<Document>();
    public DbSet<DocumentVersion> DocumentVersions => Set<DocumentVersion>();
    public DbSet<FileArtifact> FileArtifacts => Set<FileArtifact>();
    public DbSet<DocumentPageText> DocumentPageTexts => Set<DocumentPageText>();
    public DbSet<AccessEntry> AccessEntries => Set<AccessEntry>();
    public DbSet<ExclusionRequest> ExclusionRequests => Set<ExclusionRequest>();
    public DbSet<SavedView> SavedViews => Set<SavedView>();
    public DbSet<AuditEvent> AuditEvents => Set<AuditEvent>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();
    public DbSet<ReferenceCounter> ReferenceCounters => Set<ReferenceCounter>();
    public DbSet<ExpectedSignatory> ExpectedSignatories => Set<ExpectedSignatory>();
    public DbSet<PhysicalSubmission> PhysicalSubmissions => Set<PhysicalSubmission>();
    public DbSet<PhysicalVerification> PhysicalVerifications => Set<PhysicalVerification>();
    public DbSet<ImportFacts> ImportFacts => Set<ImportFacts>();
    public DbSet<CustodyEvent> CustodyEvents => Set<CustodyEvent>();
    public DbSet<WorkflowRevision> WorkflowRevisions => Set<WorkflowRevision>();
    public DbSet<RouteStage> RouteStages => Set<RouteStage>();
    public DbSet<SignatoryAssignment> SignatoryAssignments => Set<SignatoryAssignment>();
    public DbSet<SignatureEvidence> SignatureEvidence => Set<SignatureEvidence>();
    public DbSet<StoredSignature> StoredSignatures => Set<StoredSignature>();
    public DbSet<FinalisationJob> FinalisationJobs => Set<FinalisationJob>();

    public static BplDocsDbContext Create(string connectionString) =>
        new((DbContextOptions<BplDocsDbContext>)Configure(new DbContextOptionsBuilder<BplDocsDbContext>(), connectionString).Options);

    /// Single place for provider options; also used by the API's AddDbContext and the design-time factory.
    public static DbContextOptionsBuilder Configure(DbContextOptionsBuilder b, string connectionString) =>
        b.UseNpgsql(connectionString).UseSnakeCaseNamingConvention();

    protected override void OnModelCreating(ModelBuilder b) => ModelConfiguration.Apply(b);
}

public sealed class DocumentPageText
{
    public Guid FileId { get; init; }
    public int Page { get; init; }
    public string Text { get; init; } = "";
}

public sealed class IdempotencyRecord
{
    public Guid UserId { get; init; }
    public string Key { get; init; } = "";
    public string RequestHash { get; init; } = "";
    public Guid? ResultDocumentId { get; set; }
    public Guid? ResultVersionId { get; set; }
    public DateTimeOffset CreatedAt { get; init; } = DateTimeOffset.UtcNow;
}
