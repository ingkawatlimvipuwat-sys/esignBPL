using BplDocs.Domain.Access;
using BplDocs.Domain.Organization;
using BplDocs.Domain.Documents;
using BplDocs.Infrastructure.Persistence;
using BplDocs.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Shouldly;

namespace BplDocs.Integration.Tests.Persistence;

public class VisibilityParityTests(PostgresDatabase db) : IClassFixture<PostgresDatabase>
{
    [Fact]
    public async Task Sql_filter_matches_domain_policy_for_full_matrix()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = BplDocsDbContext.Create(db.ConnectionString);
        var s = new Seed(ctx); await s.BaseAsync(ct);
        var auditGroup = new Group { Id = Guid.NewGuid(), Name = "Internal audit" };
        ctx.Groups.Add(auditGroup); await ctx.SaveChangesAsync(ct);

        // Extra roles: a reviewer role (role-kind grants), and a role that is disabled (role-kind exclusions).
        var reviewer = await s.AddRoleAsync(s.R("reviewer", "Reviewer", "ผู้ตรวจสอบ", []), ct);
        var reviewerOff = await s.AddRoleAsync(s.R("reviewer-off", "Reviewer (disabled)", "ผู้ตรวจสอบ (ปิด)", [], enabled: false), ct);
        var specialOff = await s.AddRoleAsync(s.R("special-off", "Special (disabled)", "พิเศษ (ปิด)", [], enabled: false), ct);

        // MD and VP hold organisation-wide memberships (DepartmentId null).
        var md = await s.UserAsync("md", s.MdRole, null, ct: ct);
        var mdDisabled = await s.UserAsync("md-off", s.MdRole, null, active: false, ct: ct);
        var vp = await s.UserAsync("vp", s.VpRole, null, ct: ct);
        var vpExcluded = await s.UserAsync("vp-x", s.VpRole, null, ct: ct);
        var vpDeptScoped = await s.UserAsync("vp-dept", s.VpRole, s.Finance, ct: ct);   // department scope never lifts to org-wide
        var finAdmin = await s.UserAsync("fin-admin", s.AdminRole, s.Finance, ct: ct);
        var creator = await s.UserAsync("creator", s.EmployeeRole, s.Finance, ct: ct);
        var auditor = await s.UserAsync("auditor", s.EmployeeRole, s.Legal, groups: [auditGroup.Id], ct: ct);
        var auditorExcluded = await s.UserAsync("auditor-x", s.EmployeeRole, s.Legal, groups: [auditGroup.Id], ct: ct);
        var stranger = await s.UserAsync("stranger", s.EmployeeRole, s.Finance, ct: ct);
        var tech = await s.UserAsync("tech", s.TechRole, null, ct: ct);
        var records = await s.UserAsync("records", s.RecordsRole, null, ct: ct);
        var reviewerUser = await s.UserAsync("reviewer", reviewer, s.Legal, ct: ct);
        var reviewerOffUser = await s.UserAsync("reviewer-off", reviewerOff, s.Legal, ct: ct);
        // (a) holds a disabled role that is excluded, and has a direct user grant: exclusion must win.
        var disabledExcluded = await s.UserAsync("disabled-role-excluded", specialOff, s.Legal, ct: ct);

        // (4) group-kind exclusion beats a user grant; revoked grant no longer grants; several memberships.
        var blockedGroup = new Group { Id = Guid.NewGuid(), Name = "Blocked" };
        ctx.Groups.Add(blockedGroup); await ctx.SaveChangesAsync(ct);
        var groupExcluded = await s.UserAsync("group-excluded", s.EmployeeRole, s.Legal, groups: [blockedGroup.Id], ct: ct);
        var revokedGrantee = await s.UserAsync("revoked-grantee", s.EmployeeRole, s.Legal, ct: ct);
        var multi = await s.UserAsync("multi", s.AdminRole, s.Finance, ct: ct);
        await s.AddMembershipAsync(multi, s.EmployeeRole, s.Legal, ct);
        await s.DocumentAsync("group excluded, user granted", creator.Id, s.Legal, ct,
            (PrincipalKind.Group, blockedGroup.Id, AccessEffect.Exclude),
            (PrincipalKind.User, groupExcluded.Id, AccessEffect.Grant));
        var revokedDoc = await s.DocumentAsync("revoked grant", creator.Id, s.Legal, ct,
            (PrincipalKind.User, revokedGrantee.Id, AccessEffect.Grant));
        var revokedEntry = await ctx.AccessEntries.SingleAsync(a => a.DocumentId == revokedDoc.Id, ct);
        revokedEntry.RevokedAt = DateTimeOffset.UtcNow; revokedEntry.RevokedBy = creator.Id; await ctx.SaveChangesAsync(ct);
        await s.DocumentAsync("legal doc", creator.Id, s.Legal, ct);

        await s.DocumentAsync("plain finance", creator.Id, s.Finance, ct);
        await s.DocumentAsync("legal with exclusions", creator.Id, s.Legal, ct,
            (PrincipalKind.User, vpExcluded.Id, AccessEffect.Exclude),
            (PrincipalKind.User, md.Id, AccessEffect.Exclude),
            (PrincipalKind.Group, auditGroup.Id, AccessEffect.Grant),
            (PrincipalKind.User, auditorExcluded.Id, AccessEffect.Exclude));
        await s.DocumentAsync("vp role excluded", creator.Id, s.Finance, ct, (PrincipalKind.Role, s.VpRole.Id, AccessEffect.Exclude));
        await s.DocumentAsync("creator excluded", creator.Id, s.Finance, ct, (PrincipalKind.User, creator.Id, AccessEffect.Exclude));
        // (a) disabled role excluded + user grant
        await s.DocumentAsync("disabled role excluded, user granted", creator.Id, s.Finance, ct,
            (PrincipalKind.Role, specialOff.Id, AccessEffect.Exclude),
            (PrincipalKind.User, disabledExcluded.Id, AccessEffect.Grant));
        // (b) role-kind grants: enabled role matches, disabled role does not
        await s.DocumentAsync("role grant (enabled)", creator.Id, s.Finance, ct, (PrincipalKind.Role, reviewer.Id, AccessEffect.Grant));
        await s.DocumentAsync("role grant (disabled)", creator.Id, s.Finance, ct, (PrincipalKind.Role, reviewerOff.Id, AccessEffect.Grant));
        // Unknown principal kind: exclusion denies everyone (except MD), grant never matches.
        await s.DocumentAsync("unknown-kind exclude", creator.Id, s.Finance, ct, ((PrincipalKind)99, Guid.NewGuid(), AccessEffect.Exclude));
        await s.DocumentAsync("unknown-kind grant", creator.Id, s.Finance, ct, ((PrincipalKind)99, stranger.Id, AccessEffect.Grant));

        // Stage 3: holding an active place on a signing route gives view; inactive places do not; exclusion still wins.
        var signer = await s.UserAsync("signer", s.EmployeeRole, s.Legal, ct: ct);
        var formerSigner = await s.UserAsync("former-signer", s.EmployeeRole, s.Legal, ct: ct);
        var signerExcluded = await s.UserAsync("signer-excluded", s.EmployeeRole, s.Legal, ct: ct);
        foreach (var status in Enum.GetValues<AssignmentStatus>())
            await s.RouteAsync(await s.DocumentAsync($"route {status}", creator.Id, s.Legal, ct), ct, (signer.Id, status));
        await s.RouteAsync(await s.DocumentAsync("route handed over", creator.Id, s.Legal, ct), ct,
            (formerSigner.Id, AssignmentStatus.HandedOver), (signer.Id, AssignmentStatus.Assigned));
        await s.RouteAsync(await s.DocumentAsync("route signer excluded", creator.Id, s.Legal, ct, (PrincipalKind.User, signerExcluded.Id, AccessEffect.Exclude)), ct,
            (signerExcluded.Id, AssignmentStatus.Assigned), (vpExcluded.Id, AssignmentStatus.Signed));
        var twoRoutes = await s.DocumentAsync("route old revision signed", creator.Id, s.Legal, ct);
        var (oldRevision, _, _) = await s.RouteAsync(twoRoutes, ct, (formerSigner.Id, AssignmentStatus.Signed));
        oldRevision.ClosedAt = DateTimeOffset.UtcNow; oldRevision.ClosedReason = "superseded_by_version"; await ctx.SaveChangesAsync(ct);
        await s.RouteAsync(twoRoutes, ct, (signer.Id, AssignmentStatus.Assigned));

        var users = new[] { signer, formerSigner, signerExcluded, md, mdDisabled, vp, vpExcluded, vpDeptScoped, finAdmin, creator, auditor, auditorExcluded, stranger,
                            tech, records, reviewerUser, reviewerOffUser, disabledExcluded, groupExcluded, revokedGrantee, multi };
        var docs = await ctx.Documents.Include(d => d.AccessEntries).Include(d => d.Assignments).AsNoTracking().ToListAsync(ct);

        foreach (var u in users)
        {
            var actor = await ActorLoader.LoadAsync(ctx, u.Id, ct);
            actor.ShouldNotBeNull();
            var sqlVisible = (await ctx.Documents.VisibleTo(actor).Select(d => d.Id).ToListAsync(ct)).ToHashSet();
            foreach (var d in docs)
                sqlVisible.Contains(d.Id).ShouldBe(DocumentAccessPolicy.CanView(actor, TestFacts.From(d)), $"{u.DisplayName} / {d.Title}");
        }

        // Explicit expectations so the parity test cannot pass vacuously.
        async Task<bool> Sees(User u, string title)
        {
            var actor = (await ActorLoader.LoadAsync(ctx, u.Id, ct))!;
            return await ctx.Documents.VisibleTo(actor).AnyAsync(d => d.Title == title, ct);
        }
        (await Sees(signer, "route Assigned")).ShouldBeTrue();
        (await Sees(signer, "route Signed")).ShouldBeTrue();
        (await Sees(signer, "route Paused")).ShouldBeTrue();
        (await Sees(signer, "route Returned")).ShouldBeTrue();
        (await Sees(signer, "route Removed")).ShouldBeFalse();
        (await Sees(signer, "route Replaced")).ShouldBeFalse();
        (await Sees(signer, "route HandedOver")).ShouldBeFalse();
        (await Sees(signer, "route Rejected")).ShouldBeFalse();
        (await Sees(formerSigner, "route handed over")).ShouldBeFalse();
        (await Sees(signerExcluded, "route signer excluded")).ShouldBeFalse();
        (await Sees(vpExcluded, "route signer excluded")).ShouldBeTrue();
        (await Sees(formerSigner, "route old revision signed")).ShouldBeTrue();   // signed an earlier version: keeps seeing the record
        (await Sees(disabledExcluded, "disabled role excluded, user granted")).ShouldBeFalse();
        (await Sees(reviewerUser, "role grant (enabled)")).ShouldBeTrue();
        (await Sees(reviewerOffUser, "role grant (disabled)")).ShouldBeFalse();
        (await Sees(md, "legal with exclusions")).ShouldBeTrue();      // MD ignores exclusions
        (await Sees(vp, "plain finance")).ShouldBeTrue();
        (await Sees(vpExcluded, "legal with exclusions")).ShouldBeFalse();
        (await Sees(vpDeptScoped, "legal with exclusions")).ShouldBeFalse();
        (await Sees(vp, "unknown-kind exclude")).ShouldBeFalse();
        (await Sees(groupExcluded, "group excluded, user granted")).ShouldBeFalse();
        (await Sees(revokedGrantee, "revoked grant")).ShouldBeFalse();
        (await Sees(multi, "plain finance")).ShouldBeTrue();      // admin of Finance
        (await Sees(multi, "legal doc")).ShouldBeFalse();         // only an employee in Legal
    }

    [Fact]
    public async Task Revoked_exclusion_no_longer_applies()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = BplDocsDbContext.Create(db.ConnectionString);
        var s = new Seed(ctx); await s.BaseAsync(ct);
        var vp = await s.UserAsync("vp2", s.VpRole, null, ct: ct);
        var d = await s.DocumentAsync("revoked", vp.Id, s.Finance, ct, (PrincipalKind.User, vp.Id, AccessEffect.Exclude));
        var entry = await ctx.AccessEntries.SingleAsync(a => a.DocumentId == d.Id, ct);
        entry.RevokedAt = DateTimeOffset.UtcNow; entry.RevokedBy = vp.Id; await ctx.SaveChangesAsync(ct);
        var actor = (await ActorLoader.LoadAsync(ctx, vp.Id, ct))!;
        (await ctx.Documents.VisibleTo(actor).AnyAsync(x => x.Id == d.Id, ct)).ShouldBeTrue();
    }

    [Fact]
    public async Task LoadFactsAsync_reads_active_entries_from_the_database()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = BplDocsDbContext.Create(db.ConnectionString);
        var s = new Seed(ctx); await s.BaseAsync(ct);
        var vp = await s.UserAsync("vp3", s.VpRole, null, ct: ct);
        var d = await s.DocumentAsync("facts", vp.Id, s.Finance, ct, (PrincipalKind.User, vp.Id, AccessEffect.Exclude));
        var actor = (await ActorLoader.LoadAsync(ctx, vp.Id, ct))!;

        var facts = await ctx.LoadFactsAsync(d.Id, ct);
        facts.ShouldNotBeNull();
        DocumentAccessPolicy.CanView(actor, facts).ShouldBeFalse();
        (await ctx.LoadFactsAsync(Guid.NewGuid(), ct)).ShouldBeNull();
    }

    [Fact]
    public async Task LoadFactsAsync_reads_active_signatories_only()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ctx = BplDocsDbContext.Create(db.ConnectionString);
        var s = new Seed(ctx); await s.BaseAsync(ct);
        var creator = await s.UserAsync("c4", s.EmployeeRole, s.Finance, ct: ct);
        var a = await s.UserAsync("a4", s.EmployeeRole, s.Legal, ct: ct);
        var b = await s.UserAsync("b4", s.EmployeeRole, s.Legal, ct: ct);
        var d = await s.DocumentAsync("facts route", creator.Id, s.Finance, ct);
        await s.RouteAsync(d, ct, (a.Id, AssignmentStatus.Assigned), (b.Id, AssignmentStatus.Removed));
        (await ctx.LoadFactsAsync(d.Id, ct))!.SignatoryUserIds.ShouldBe([a.Id]);
    }
}
