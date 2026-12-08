using BplDocs.Domain.Access;
using BplDocs.Domain.Documents;
using BplDocs.Domain.Organization;
using BplDocs.Infrastructure.Persistence;

namespace BplDocs.Integration.Tests.Infrastructure;

/// Each Seed instance uses a unique suffix for unique columns (role keys, department codes, type keys),
/// so several tests can seed the same class-fixture database without collisions.
public sealed class Seed
{
    private readonly BplDocsDbContext ctx;
    private readonly string _sfx = Guid.NewGuid().ToString("N")[..6];
    public Guid Finance { get; } = Guid.NewGuid();
    public Guid Legal { get; } = Guid.NewGuid();
    public Guid MemoType { get; } = Guid.NewGuid();
    public Role MdRole { get; }
    public Role VpRole { get; }
    public Role AdminRole { get; }
    public Role RecordsRole { get; }
    public Role TechRole { get; }
    public Role EmployeeRole { get; }

    public Seed(BplDocsDbContext context)
    {
        ctx = context;
        MdRole = R("md", "MD", "กรรมการผู้จัดการ", [Capability.ViewAllNoExclusions], restricted: true);
        VpRole = R("vp", "VP", "รองกรรมการผู้จัดการ", [Capability.ViewAllUnlessExcluded]);
        AdminRole = R("dept-admin", "Department admin", "ผู้ดูแลฝ่าย", [Capability.AdministerDepartment]);
        RecordsRole = R("records-admin", "Records administrator", "ผู้ดูแลระบบเอกสาร", [Capability.RecordsAdministration, Capability.AssignRestrictedRoles]);
        TechRole = R("tech-admin", "Technical administrator", "ผู้ดูแลระบบเทคนิค", [Capability.SystemAdministration]);
        EmployeeRole = R("employee", "Employee", "พนักงาน", []);
    }

    /// Builds (does not save) a role with a suffixed unique key.
    public Role R(string key, string en, string th, Capability[] caps, bool restricted = false, bool enabled = true) =>
        new() { Id = Guid.NewGuid(), Key = $"{key}-{_sfx}", NameEn = en, NameTh = th, Capabilities = caps.ToList(), IsRestricted = restricted, IsEnabled = enabled };

    public async Task BaseAsync(CancellationToken ct)
    {
        ctx.Departments.AddRange(new Department { Id = Finance, Code = "FIN-" + _sfx, NameEn = "Finance", NameTh = "การเงิน" },
                                 new Department { Id = Legal, Code = "LEG-" + _sfx, NameEn = "Legal", NameTh = "กฎหมาย" });
        ctx.Roles.AddRange(MdRole, VpRole, AdminRole, RecordsRole, TechRole, EmployeeRole);
        ctx.DocumentTypes.Add(new DocumentType { Id = MemoType, Key = "memo-" + _sfx, NameEn = "Internal memo", NameTh = "บันทึกข้อความ" });
        await ctx.SaveChangesAsync(ct);
    }

    public async Task<Role> AddRoleAsync(Role role, CancellationToken ct = default)
    {
        ctx.Roles.Add(role);
        await ctx.SaveChangesAsync(ct);
        return role;
    }

    public async Task AddMembershipAsync(User user, Role role, Guid? dept, CancellationToken ct = default)
    {
        ctx.Memberships.Add(new Membership { UserId = user.Id, RoleId = role.Id, DepartmentId = dept });
        await ctx.SaveChangesAsync(ct);
    }

    public async Task<User> UserAsync(string name, Role role, Guid? dept, bool active = true, Guid[]? groups = null, CancellationToken ct = default)
    {
        var u = new User { Id = Guid.NewGuid(), Issuer = "dev", Subject = name + "-" + Guid.NewGuid().ToString("N")[..6], DisplayName = name, IsActive = active };
        ctx.Users.Add(u);
        ctx.Memberships.Add(new Membership { UserId = u.Id, RoleId = role.Id, DepartmentId = dept });
        foreach (var g in groups ?? []) ctx.GroupMembers.Add(new GroupMember { GroupId = g, UserId = u.Id });
        await ctx.SaveChangesAsync(ct);
        return u;
    }

    public async Task<Document> DocumentAsync(string title, Guid creator, Guid dept, CancellationToken ct = default, params (PrincipalKind kind, Guid id, AccessEffect effect)[] entries)
    {
        var d = new Document { Id = Guid.NewGuid(), Reference = "T-" + Guid.NewGuid().ToString("N")[..10], Title = title,
            DepartmentId = dept, TypeId = MemoType, CreatorId = creator, OwnerId = creator, Status = DocumentStatus.Registered };
        foreach (var (kind, id, effect) in entries)
            d.AccessEntries.Add(new AccessEntry { Id = Guid.NewGuid(), DocumentId = d.Id, PrincipalKind = kind, PrincipalId = id, Effect = effect, CreatedBy = creator });
        ctx.Documents.Add(d);
        await ctx.SaveChangesAsync(ct);
        return d;
    }

    /// A one-stage route on a new empty version of the document, with one assignment per (user, status).
    public async Task<(WorkflowRevision Revision, RouteStage Stage, List<SignatoryAssignment> Assignments)> RouteAsync(Document d, CancellationToken ct = default,
        params (Guid user, AssignmentStatus status)[] people)
    {
        var number = ctx.DocumentVersions.Count(v => v.DocumentId == d.Id) + 1;
        var version = new DocumentVersion { Id = Guid.NewGuid(), DocumentId = d.Id, Number = number, CreatedBy = d.CreatorId };
        ctx.DocumentVersions.Add(version);
        await ctx.SaveChangesAsync(ct);
        var revision = new WorkflowRevision { Id = Guid.NewGuid(), DocumentId = d.Id, VersionId = version.Id, Number = ctx.WorkflowRevisions.Count(r => r.DocumentId == d.Id) + 1, CreatedBy = d.CreatorId };
        var stage = new RouteStage { Id = Guid.NewGuid(), RevisionId = revision.Id, Order = 1 };
        ctx.WorkflowRevisions.Add(revision);
        await ctx.SaveChangesAsync(ct);
        ctx.RouteStages.Add(stage);
        await ctx.SaveChangesAsync(ct);
        var assignments = people.Select(p => new SignatoryAssignment { Id = Guid.NewGuid(), DocumentId = d.Id, RevisionId = revision.Id, StageId = stage.Id,
            UserId = p.user, Status = p.status, CreatedBy = d.CreatorId }).ToList();
        ctx.SignatoryAssignments.AddRange(assignments);
        await ctx.SaveChangesAsync(ct);
        return (revision, stage, assignments);
    }
}
