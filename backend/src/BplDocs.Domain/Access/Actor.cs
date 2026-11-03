using BplDocs.Domain.Organization;

namespace BplDocs.Domain.Access;

/// The authenticated person as seen by authorization. Built fresh per request from the database.
public sealed record Actor(
    Guid UserId,
    bool IsActive,
    IReadOnlySet<Capability> Capabilities,
    IReadOnlySet<Guid> AdminDepartmentIds,
    IReadOnlySet<Guid> MemberDepartmentIds,
    IReadOnlySet<Guid> RoleIds,
    IReadOnlySet<Guid> GroupIds)
{
    public bool Has(Capability c) => Capabilities.Contains(c);

    public static Actor From(User user, IEnumerable<Membership> memberships, IEnumerable<Role> roles, IEnumerable<Guid> groupIds)
    {
        var roleById = roles.Where(r => r.IsEnabled).ToDictionary(r => r.Id);
        var global = new HashSet<Capability>();
        var adminDepts = new HashSet<Guid>();
        var memberDepts = new HashSet<Guid>();
        var roleIds = new HashSet<Guid>();
        foreach (var m in memberships.Where(m => m.UserId == user.Id))
        {
            if (!roleById.TryGetValue(m.RoleId, out var role)) continue;
            roleIds.Add(role.Id);
            if (m.DepartmentId is { } dept)
            {
                memberDepts.Add(dept);
                if (role.Capabilities.Contains(Capability.AdministerDepartment)) adminDepts.Add(dept);
                foreach (var c in role.Capabilities.Where(c => c != Capability.AdministerDepartment)) global.Add(c);
            }
            else
            {
                foreach (var c in role.Capabilities.Where(c => c != Capability.AdministerDepartment)) global.Add(c);
            }
        }
        return new Actor(user.Id, user.IsActive, global, adminDepts, memberDepts, roleIds, groupIds.ToHashSet());
    }
}
