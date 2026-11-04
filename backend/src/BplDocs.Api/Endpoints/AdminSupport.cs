using BplDocs.Api.Errors;
using BplDocs.Domain.Access;
using BplDocs.Domain.Organization;
using BplDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Api.Endpoints;

/// Shared helpers of the admin endpoints (validation, authorization gates, change serialisation).
internal static class AdminSupport
{
    public const int MaxName = 100;

    /// Capabilities that only take effect organisation-wide (D-008): a department-scoped membership would silently do nothing.
    public static readonly Capability[] GlobalCapabilities =
        [Capability.ViewAllNoExclusions, Capability.ViewAllUnlessExcluded, Capability.RecordsAdministration, Capability.AssignRestrictedRoles,
         Capability.SystemAdministration, Capability.ManageAccessExceptions];

    /// Holding these must never drop to zero active people (D-026). RecordsAdministration is included because only its holders can
    /// assign the records-administrator role; since D-033 other people hold AssignRestrictedRoles too, so it is no longer covered by that.
    public static readonly Capability[] ProtectedCapabilities =
        [Capability.ViewAllNoExclusions, Capability.AssignRestrictedRoles, Capability.SystemAdministration, Capability.RecordsAdministration];

    /// Roles with these capabilities cannot be disabled (D-026).
    public static readonly Capability[] UndisableableCapabilities = [Capability.ViewAllNoExclusions, Capability.AssignRestrictedRoles, Capability.RecordsAdministration, Capability.SystemAdministration];

    public static IResult? RequireRecords(Actor a) => a.Has(Capability.RecordsAdministration) ? null : Problems.Forbidden("forbidden");

    public static IResult NotFound() => Results.Problem(statusCode: 404, type: "not_found", title: "Not found.");

    /// Trims; 1-100 characters, no control characters.
    public static string? Name(string? value, string field, List<(string, string)> errors)
    {
        var v = (value ?? "").Trim();
        if (v.Length == 0) { errors.Add((field, "required")); return null; }
        if (v.Length > MaxName) { errors.Add((field, "too_long")); return null; }
        if (v.Any(char.IsControl)) { errors.Add((field, "invalid_characters")); return null; }
        return v;
    }

    /// Codes/keys: restricted character set, 1-40 characters.
    public static string? Code(string? value, string field, bool upper, List<(string, string)> errors)
    {
        var v = (value ?? "").Trim();
        if (v.Length == 0) { errors.Add((field, "required")); return null; }
        if (v.Length > 40 || !v.All(ch => ch is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '-' or '_')) { errors.Add((field, "invalid_format")); return null; }
        return upper ? v.ToUpperInvariant() : v.ToLowerInvariant();
    }

    /// Serialises admin changes that can strand the system (last holder checks): a transaction-scoped advisory lock.
    public static Task LockAsync(BplDocsDbContext db, CancellationToken ct) =>
        db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(81001)", ct);

    /// Number of active people with an organisation-wide membership of an enabled role carrying the capability,
    /// ignoring one membership and/or one user.
    public static async Task<int> ActiveHoldersAsync(BplDocsDbContext db, Capability cap, Guid? exceptMembership, Guid? exceptUser, CancellationToken ct)
    {
        var roleIds = (await db.Roles.AsNoTracking().Where(r => r.IsEnabled).ToListAsync(ct))
            .Where(r => r.Capabilities.Contains(cap)).Select(r => r.Id).ToList();
        var q = db.Memberships.AsNoTracking().Where(m => m.DepartmentId == null && roleIds.Contains(m.RoleId)
            && db.Users.Any(u => u.Id == m.UserId && u.IsActive));
        if (exceptMembership is { } mid) q = q.Where(m => m.Id != mid);
        if (exceptUser is { } uid) q = q.Where(m => m.UserId != uid);
        return await q.Select(m => m.UserId).Distinct().CountAsync(ct);
    }

    /// Assigning, removing, renaming or (en|dis)abling such roles needs AssignRestrictedRoles (D-026).
    public static bool RequiresRestrictedAssigner(Role r) =>
        r.IsRestricted || r.Capabilities.Contains(Capability.ViewAllNoExclusions) || r.Capabilities.Contains(Capability.AssignRestrictedRoles);

    /// Audits a refused restricted-role change in its own save (ids only), then answers 403 `restricted_role` (or `problem`).
    public static async Task<IResult> DenyRestrictedAsync(BplDocsDbContext db, Actor actor, string correlationId, Guid? targetUserId, Guid roleId, string operation,
        string problem = "restricted_role")
    {
        BplDocs.Infrastructure.Audit.AuditWriter.Record(db, actor.UserId, "admin.restricted_role_denied", null, correlationId,
            new { operation, targetUserId, roleId });
        await db.SaveChangesAsync(CancellationToken.None);
        return Problems.Forbidden(problem);
    }

    public static bool IsEmployeeRole(Role r) => r.Capabilities.Count == 0 && !r.IsRestricted;
}
