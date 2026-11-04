using BplDocs.Api.Auth;
using BplDocs.Api.Errors;
using BplDocs.Domain.Organization;
using BplDocs.Infrastructure.Audit;
using BplDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Api.Endpoints;

/// Departments, roles and memberships. Every change is audited as `admin.*` with ids/names/flags only.
public static class AdminOrganizationEndpoints
{
    public sealed record AdminDepartmentDto(Guid Id, string Code, string NameEn, string NameTh, bool IsActive);
    public sealed record DepartmentRequest(string? Code, string? NameEn, string? NameTh, bool? IsActive);
    public sealed record AdminRoleDto(Guid Id, string Key, string NameEn, string NameTh, List<Capability> Capabilities, bool IsRestricted, bool IsEnabled, int MemberCount);
    public sealed record RoleRequest(string? NameEn, string? NameTh, bool? IsEnabled);
    public sealed record MembershipDto(Guid Id, Guid UserId, string UserDisplayName, Guid RoleId, string RoleKey, Guid? DepartmentId, DateTimeOffset CreatedAt);
    public sealed record MembershipRequest(Guid? UserId, Guid? RoleId, Guid? DepartmentId);

    public static void MapAdminOrganizationEndpoints(this RouteGroupBuilder g)
    {
        g.MapGet("/admin/departments", ListDepartmentsAsync);
        g.MapPost("/admin/departments", CreateDepartmentAsync);
        g.MapPut("/admin/departments/{id:guid}", UpdateDepartmentAsync);
        g.MapGet("/admin/roles", ListRolesAsync);
        g.MapPut("/admin/roles/{id:guid}", UpdateRoleAsync);
        g.MapGet("/admin/memberships", ListMembershipsAsync);
        g.MapPost("/admin/memberships", AddMembershipAsync);
        g.MapDelete("/admin/memberships/{id:guid}", RemoveMembershipAsync);
    }

    private static AdminDepartmentDto Dto(Department d) => new(d.Id, d.Code, d.NameEn, d.NameTh, d.IsActive);
    private static object Snap(Department d) => new { d.Id, d.Code, d.NameEn, d.NameTh, d.IsActive };

    // ---- departments --------------------------------------------------------------------------------------------

    private static async Task<IResult> ListDepartmentsAsync(HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        if (AdminSupport.RequireRecords(c.Actor()) is { } deny) return deny;
        return Results.Ok(await db.Departments.AsNoTracking().OrderBy(d => d.Code).Select(d => new AdminDepartmentDto(d.Id, d.Code, d.NameEn, d.NameTh, d.IsActive)).ToListAsync(ct));
    }

    private static async Task<IResult> CreateDepartmentAsync(DepartmentRequest? req, HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        var actor = c.Actor();
        if (AdminSupport.RequireRecords(actor) is { } deny) return deny;
        var errors = new List<(string, string)>();
        var code = AdminSupport.Code(req?.Code, "code", upper: true, errors);
        var en = AdminSupport.Name(req?.NameEn, "nameEn", errors);
        var th = AdminSupport.Name(req?.NameTh, "nameTh", errors);
        if (errors.Count > 0) return Problems.Validation(errors.ToArray());
        if (await db.Departments.AnyAsync(d => d.Code == code, ct)) return Problems.Conflict("duplicate", "A department with this code already exists.");

        var d = new Department { Id = Guid.NewGuid(), Code = code!, NameEn = en!, NameTh = th!, IsActive = true };
        db.Departments.Add(d);
        AuditWriter.Record(db, actor.UserId, "admin.department_created", null, c.CorrelationId(), new { after = Snap(d) });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (AccessRules.IsUniqueViolation(ex)) { return Problems.Conflict("duplicate", "A department with this code already exists."); }
        return Results.Created($"/api/v1/admin/departments/{d.Id}", Dto(d));
    }

    private static async Task<IResult> UpdateDepartmentAsync(Guid id, DepartmentRequest? req, HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        var actor = c.Actor();
        if (AdminSupport.RequireRecords(actor) is { } deny) return deny;
        var errors = new List<(string, string)>();
        var en = AdminSupport.Name(req?.NameEn, "nameEn", errors);
        var th = AdminSupport.Name(req?.NameTh, "nameTh", errors);
        if (errors.Count > 0) return Problems.Validation(errors.ToArray());
        var d = await db.Departments.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (d is null) return AdminSupport.NotFound();
        var before = Snap(d);
        d.NameEn = en!; d.NameTh = th!;
        if (req!.IsActive is { } active) d.IsActive = active;   // the code is a stable identifier and is not editable
        AuditWriter.Record(db, actor.UserId, "admin.department_updated", null, c.CorrelationId(), new { before, after = Snap(d) });
        await db.SaveChangesAsync(ct);
        return Results.Ok(Dto(d));
    }

    // ---- roles --------------------------------------------------------------------------------------------------

    private static async Task<IResult> ListRolesAsync(HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        if (AdminSupport.RequireRecords(c.Actor()) is { } deny) return deny;
        var roles = await db.Roles.AsNoTracking().OrderBy(r => r.Key).ToListAsync(ct);
        var counts = await db.Memberships.AsNoTracking().GroupBy(m => m.RoleId).Select(x => new { x.Key, N = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.N, ct);
        return Results.Ok(roles.Select(r => new AdminRoleDto(r.Id, r.Key, r.NameEn, r.NameTh, r.Capabilities, r.IsRestricted, r.IsEnabled, counts.GetValueOrDefault(r.Id))).ToList());
    }

    private static object Snap(Role r) => new { r.Id, r.Key, r.NameEn, r.NameTh, r.IsEnabled };

    private static async Task<IResult> UpdateRoleAsync(Guid id, RoleRequest? req, HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        var actor = c.Actor();
        if (AdminSupport.RequireRecords(actor) is { } deny) return deny;
        var errors = new List<(string, string)>();
        var en = AdminSupport.Name(req?.NameEn, "nameEn", errors);
        var th = AdminSupport.Name(req?.NameTh, "nameTh", errors);
        if (req?.IsEnabled is null) errors.Add(("isEnabled", "required"));
        if (errors.Count > 0) return Problems.Validation(errors.ToArray());

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await AdminSupport.LockAsync(db, ct);
        var r = await db.Roles.SingleOrDefaultAsync(x => x.Id == id, ct);
        if (r is null) return AdminSupport.NotFound();
        if (AdminSupport.RequiresRestrictedAssigner(r) && !actor.Has(Capability.AssignRestrictedRoles))
        {
            var denied = await AdminSupport.DenyRestrictedAsync(db, actor, c.CorrelationId(), null, r.Id, "update_role");
            await tx.CommitAsync(ct);
            return denied;
        }
        // Disabling a role removes its capabilities from everyone: never for roles the organisation depends on (D-026).
        if (!req!.IsEnabled!.Value && r.IsEnabled && r.Capabilities.Any(AdminSupport.UndisableableCapabilities.Contains))
            return Problems.Conflict("protected_role", "This role carries capabilities the system depends on and cannot be disabled.");
        var before = Snap(r);
        r.NameEn = en!; r.NameTh = th!; r.IsEnabled = req.IsEnabled.Value;   // capabilities are not editable (D-025)
        AuditWriter.Record(db, actor.UserId, "admin.role_updated", null, c.CorrelationId(), new { before, after = Snap(r) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        var n = await db.Memberships.CountAsync(m => m.RoleId == id, ct);
        return Results.Ok(new AdminRoleDto(r.Id, r.Key, r.NameEn, r.NameTh, r.Capabilities, r.IsRestricted, r.IsEnabled, n));
    }

    // ---- memberships --------------------------------------------------------------------------------------------

    /// Records administrators manage everything. Holders of AssignRestrictedRoles without records administration (MD, VP,
    /// technical administrators, D-033) manage only organisation-wide memberships of restricted roles (the MD role). A department
    /// administrator manages only memberships in the departments they administer, and only for roles without any capability (D-025).
    private static bool CanManage(BplDocs.Domain.Access.Actor a, Role role, Guid? departmentId) =>
        a.Has(Capability.RecordsAdministration)
        || (departmentId is null && role.IsRestricted && a.Has(Capability.AssignRestrictedRoles))
        || (departmentId is { } d && a.AdminDepartmentIds.Contains(d) && AdminSupport.IsEmployeeRole(role));

    private static bool CanManageAnyMembership(BplDocs.Domain.Access.Actor a) =>
        a.Has(Capability.RecordsAdministration) || a.Has(Capability.AssignRestrictedRoles) || a.AdminDepartmentIds.Count > 0;

    private static async Task<IResult> ListMembershipsAsync(Guid? userId, Guid? departmentId, HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        var actor = c.Actor();
        if (!CanManageAnyMembership(actor)) return Problems.Forbidden("forbidden");
        var rows = await (from m in db.Memberships.AsNoTracking()
                          join u in db.Users.AsNoTracking() on m.UserId equals u.Id
                          join r in db.Roles.AsNoTracking() on m.RoleId equals r.Id
                          where (userId == null || m.UserId == userId) && (departmentId == null || m.DepartmentId == departmentId)
                          orderby u.DisplayName, r.Key
                          select new { m, u.DisplayName, Role = r }).ToListAsync(ct);
        return Results.Ok(rows.Where(x => CanManage(actor, x.Role, x.m.DepartmentId))
            .Select(x => new MembershipDto(x.m.Id, x.m.UserId, x.DisplayName, x.m.RoleId, x.Role.Key, x.m.DepartmentId, x.m.CreatedAt)).ToList());
    }

    private static object Snap(Membership m, Role r) => new { membershipId = m.Id, m.UserId, m.RoleId, roleKey = r.Key, m.DepartmentId };

    private static async Task<IResult> AddMembershipAsync(MembershipRequest? req, HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        var actor = c.Actor();
        if (!CanManageAnyMembership(actor)) return Problems.Forbidden("forbidden");
        var errors = new List<(string, string)>();
        if (req?.UserId is null || req.UserId == Guid.Empty) errors.Add(("userId", "required"));
        if (req?.RoleId is null || req.RoleId == Guid.Empty) errors.Add(("roleId", "required"));
        if (errors.Count > 0) return Problems.Validation(errors.ToArray());

        var role = await db.Roles.AsNoTracking().SingleOrDefaultAsync(r => r.Id == req!.RoleId, ct);
        if (role is null) return Problems.Validation(("roleId", "unknown"));
        if (AdminSupport.RequiresRestrictedAssigner(role) && !actor.Has(Capability.AssignRestrictedRoles))
            return await AdminSupport.DenyRestrictedAsync(db, actor, c.CorrelationId(), req!.UserId, role.Id, "assign");
        // D-033: nobody gives themselves a restricted role (e.g. MD, which ignores exclusions); someone else must assign it.
        if (AdminSupport.RequiresRestrictedAssigner(role) && req!.UserId == actor.UserId)
            return await AdminSupport.DenyRestrictedAsync(db, actor, c.CorrelationId(), req.UserId, role.Id, "self_assign", "self_assignment");
        if (!CanManage(actor, role, req!.DepartmentId)) return Problems.Forbidden("forbidden");
        if (!role.IsEnabled) return Problems.Invalid("role_disabled", "This role is disabled.");
        if (!await db.Users.AnyAsync(u => u.Id == req.UserId, ct)) return Problems.Validation(("userId", "unknown"));
        if (req.DepartmentId is { } dept)
        {
            if (!await db.Departments.AnyAsync(d => d.Id == dept && d.IsActive, ct)) return Problems.Validation(("departmentId", "unknown"));
            // D-008: global capabilities only take effect organisation-wide.
            if (role.Capabilities.Any(AdminSupport.GlobalCapabilities.Contains)) return Problems.Invalid("capability_requires_org_wide", "This role can only be assigned organisation-wide.");
        }
        else if (role.Capabilities.Contains(Capability.AdministerDepartment))
            return Problems.Invalid("department_required", "A department is required for this role.");

        var m = new Membership { UserId = req.UserId!.Value, RoleId = role.Id, DepartmentId = req.DepartmentId, CreatedBy = actor.UserId };
        if (await db.Memberships.AnyAsync(x => x.UserId == m.UserId && x.RoleId == m.RoleId && x.DepartmentId == m.DepartmentId, ct))
            return Problems.Conflict("duplicate", "The person already holds this role here.");
        db.Memberships.Add(m);
        AuditWriter.Record(db, actor.UserId, "admin.membership_added", null, c.CorrelationId(), new { after = Snap(m, role) });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (AccessRules.IsUniqueViolation(ex)) { return Problems.Conflict("duplicate", "The person already holds this role here."); }
        return Results.Created($"/api/v1/admin/memberships/{m.Id}", new { id = m.Id });
    }

    private static async Task<IResult> RemoveMembershipAsync(Guid id, HttpContext c, BplDocsDbContext db, CancellationToken ct)
    {
        var actor = c.Actor();
        if (!CanManageAnyMembership(actor)) return Problems.Forbidden("forbidden");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await AdminSupport.LockAsync(db, ct);
        var m = await db.Memberships.SingleOrDefaultAsync(x => x.Id == id, ct);
        var role = m is null ? null : await db.Roles.AsNoTracking().SingleAsync(r => r.Id == m.RoleId, ct);
        // Not manageable by this actor looks like "not found" to department administrators (no probing of other departments).
        if (m is null || role is null || (!actor.Has(Capability.RecordsAdministration) && !CanManage(actor, role, m.DepartmentId))) return AdminSupport.NotFound();
        if (AdminSupport.RequiresRestrictedAssigner(role) && !actor.Has(Capability.AssignRestrictedRoles))
        {
            var denied = await AdminSupport.DenyRestrictedAsync(db, actor, c.CorrelationId(), m.UserId, role.Id, "remove");
            await tx.CommitAsync(ct);   // keep the denial record; nothing else changed
            return denied;
        }

        if (m.UserId == actor.UserId && (role.IsRestricted || role.Capabilities.Count > 0))
            return Problems.Conflict("self_lockout", "You cannot remove your own administrative membership.");
        if (m.DepartmentId is null && role.IsEnabled)
            foreach (var cap in AdminSupport.ProtectedCapabilities.Where(role.Capabilities.Contains))
                if (await AdminSupport.ActiveHoldersAsync(db, cap, exceptMembership: m.Id, exceptUser: null, ct) == 0)
                    return Problems.Conflict("last_holder", "This is the last active holder of a required capability.");

        db.Memberships.Remove(m);
        AuditWriter.Record(db, actor.UserId, "admin.membership_removed", null, c.CorrelationId(), new { before = Snap(m, role) });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }
}
