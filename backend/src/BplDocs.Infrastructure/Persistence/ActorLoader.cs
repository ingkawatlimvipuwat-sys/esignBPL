using BplDocs.Domain.Access;
using Microsoft.EntityFrameworkCore;

namespace BplDocs.Infrastructure.Persistence;

/// Loads the actor fresh from the database (no long-lived authorization cache, handoff §2).
public static class ActorLoader
{
    public static async Task<Actor?> LoadAsync(BplDocsDbContext ctx, Guid userId, CancellationToken ct)
    {
        var user = await ctx.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null) return null;
        var memberships = await ctx.Memberships.AsNoTracking().Where(m => m.UserId == userId).ToListAsync(ct);
        var roleIds = memberships.Select(m => m.RoleId).Distinct().ToList();
        var roles = await ctx.Roles.AsNoTracking().Where(r => roleIds.Contains(r.Id)).ToListAsync(ct);
        var groups = await ctx.GroupMembers.AsNoTracking().Where(g => g.UserId == userId).Select(g => g.GroupId).ToListAsync(ct);
        return Actor.From(user, memberships, roles, groups);
    }

    public static async Task<Actor?> LoadBySubjectAsync(BplDocsDbContext ctx, string issuer, string subject, CancellationToken ct)
    {
        var id = await ctx.Users.AsNoTracking().Where(u => u.Issuer == issuer && u.Subject == subject).Select(u => (Guid?)u.Id).SingleOrDefaultAsync(ct);
        return id is null ? null : await LoadAsync(ctx, id.Value, ct);
    }
}
