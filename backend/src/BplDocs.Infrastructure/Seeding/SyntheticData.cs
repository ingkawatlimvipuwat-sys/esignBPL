using BplDocs.Domain.Documents;
using BplDocs.Domain.Organization;
using BplDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Infrastructure.Seeding;

/// Synthetic identities and reference data for development and tests. Idempotent: existing rows (matched by
/// stable key) are left untouched, except that seeded role capabilities are brought up to date. All names are invented.
public static class SyntheticData
{
    public const string DevIssuer = "dev";

    public static async Task EnsureAsync(BplDocsDbContext db, CancellationToken ct)
    {
        var depts = new Dictionary<string, Department>();
        foreach (var (code, en, th) in new[] { ("FIN", "Finance", "การเงิน"), ("LEG", "Legal", "กฎหมาย"), ("HR", "Human Resources", "ทรัพยากรบุคคล"), ("ADM", "Administration", "ธุรการ") })
        {
            var d = await db.Departments.SingleOrDefaultAsync(x => x.Code == code, ct);
            if (d is null) { d = new Department { Id = Guid.NewGuid(), Code = code, NameEn = en, NameTh = th }; db.Departments.Add(d); }
            depts[code] = d;
        }

        var roles = new Dictionary<string, Role>();
        async Task Role(string key, string en, string th, Capability[] caps, bool restricted = false)
        {
            var r = await db.Roles.SingleOrDefaultAsync(x => x.Key == key, ct);
            if (r is null) { r = new Role { Id = Guid.NewGuid(), Key = key, NameEn = en, NameTh = th, Capabilities = caps.ToList(), IsRestricted = restricted }; db.Roles.Add(r); }
            else if (!r.Capabilities.ToHashSet().SetEquals(caps)) r.Capabilities = caps.ToList();   // synthetic data: keep capabilities current
            roles[key] = r;
        }
        // D-033: MD, VP and technical administrators handle access exceptions and may assign the (restricted) MD role.
        Capability[] exceptions = [Capability.AssignRestrictedRoles, Capability.ManageAccessExceptions];
        await Role("md", "MD", "กรรมการผู้จัดการ", [Capability.ViewAllNoExclusions, .. exceptions], restricted: true);
        await Role("vp", "VP", "รองกรรมการผู้จัดการ", [Capability.ViewAllUnlessExcluded, .. exceptions]);
        await Role("dept-admin", "Department admin", "ผู้ดูแลฝ่าย", [Capability.AdministerDepartment]);
        await Role("records-admin", "Records administrator", "ผู้ดูแลระบบเอกสาร", [Capability.RecordsAdministration, Capability.AssignRestrictedRoles]);
        await Role("tech-admin", "Technical administrator", "ผู้ดูแลระบบเทคนิค", [Capability.SystemAdministration, .. exceptions]);
        await Role("employee", "Employee", "พนักงาน", []);

        foreach (var (key, en, th, eligible) in new[]
        {
            ("memo", "Internal memo", "บันทึกข้อความ", true), ("report-monthly", "Monthly report", "รายงานประจำเดือน", true),
            ("report-audit", "Audit report", "รายงานการตรวจสอบ", false), ("contract", "Contract", "สัญญา", false), ("policy", "Policy", "นโยบาย", false),
        })
            if (!await db.DocumentTypes.AnyAsync(t => t.Key == key, ct))
                db.DocumentTypes.Add(new DocumentType { Id = Guid.NewGuid(), Key = key, NameEn = en, NameTh = th, ElectronicSigningEligible = eligible });

        var group = await db.Groups.FirstOrDefaultAsync(g => g.Name == "Internal audit", ct);
        if (group is null) { group = new Group { Id = Guid.NewGuid(), Name = "Internal audit" }; db.Groups.Add(group); }
        await db.SaveChangesAsync(ct);

        // Executive, records and technical roles are organisation-wide (DepartmentId null); department-scoped
        // memberships contribute department scope only (D-008).
        var users = new (string Key, string Name, string Role, string? Dept, bool Active, bool Audit)[]
        {
            ("md", "Prasert W. (MD)", "md", null, true, false),
            ("vp", "Wipa K. (VP)", "vp", null, true, false),
            ("vp-excluded", "Kanya R. (VP)", "vp", null, true, false),
            ("fin-admin", "Nok T.", "dept-admin", "FIN", true, false),
            ("fin-admin-2", "Mai P.", "dept-admin", "FIN", true, false),
            ("creator", "Pim S.", "employee", "FIN", true, false),
            ("employee", "Krit W.", "employee", "FIN", true, false),
            ("legal-employee", "Ploy R.", "employee", "LEG", true, false),
            ("auditor", "Anan C.", "employee", "LEG", true, true),
            ("records", "Records admin", "records-admin", null, true, false),
            ("tech", "Tech admin", "tech-admin", null, true, false),
            ("disabled", "Former employee", "employee", "FIN", false, false),
        };
        foreach (var (key, name, role, dept, active, audit) in users)
        {
            var u = await db.Users.SingleOrDefaultAsync(x => x.Issuer == DevIssuer && x.Subject == key, ct);
            if (u is null)
            {
                u = new User { Id = Guid.NewGuid(), Issuer = DevIssuer, Subject = key, DisplayName = name, IsActive = active };
                db.Users.Add(u);
                db.Memberships.Add(new Membership { UserId = u.Id, RoleId = roles[role].Id, DepartmentId = dept is null ? null : depts[dept].Id });
                if (audit) db.GroupMembers.Add(new GroupMember { GroupId = group.Id, UserId = u.Id });
            }
        }
        await db.SaveChangesAsync(ct);
    }
}
