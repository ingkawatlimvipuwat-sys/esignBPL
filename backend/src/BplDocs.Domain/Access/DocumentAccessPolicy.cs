using BplDocs.Domain.Documents;
using BplDocs.Domain.Organization;

namespace BplDocs.Domain.Access;

/// Single source of truth for document authorization (handoff §2). The SQL translation in
/// Infrastructure.Persistence.DocumentVisibility MUST stay equivalent; parity tests enforce it.
public static class DocumentAccessPolicy
{
    public static bool CanView(Actor actor, DocumentAccessFacts doc)
    {
        if (!actor.IsActive) return false;                                     // 1
        if (actor.Has(Capability.ViewAllNoExclusions)) return true;            // 2 MD
        if (IsExcluded(actor, doc)) return false;                              // 3
        if (actor.Has(Capability.ViewAllUnlessExcluded)) return true;          // 4 VP
        if (actor.AdminDepartmentIds.Contains(doc.DepartmentId)) return true;  //   dept admin
        if (doc.CreatorId == actor.UserId) return true;                        //   creator
        if (doc.SignatoryUserIds.Contains(actor.UserId)) return true;          //   signatory
        if (doc.ActiveEntries.Any(e => e.Effect == AccessEffect.Grant && Matches(actor, e))) return true; // grant
        return false;                                                          // 5
    }

    public static bool CanManageAccess(Actor actor, DocumentAccessFacts doc) =>
        actor.IsActive && !IsExcluded(actor, doc) &&
        (HandlesExceptions(actor) || actor.AdminDepartmentIds.Contains(doc.DepartmentId));

    /// Cross-department access exceptions (D-007 records administrators; D-033 MD, VP, technical administrators).
    public static bool HandlesExceptions(Actor actor) =>
        actor.Has(Capability.RecordsAdministration) || actor.Has(Capability.ManageAccessExceptions);

    public static bool CanConfirmRegistration(Actor actor, DocumentAccessFacts doc) => CanManageAccess(actor, doc);

    public static bool CanAddVersion(Actor actor, DocumentAccessFacts doc) =>
        CanView(actor, doc) && (doc.CreatorId == actor.UserId || actor.AdminDepartmentIds.Contains(doc.DepartmentId));

    public static bool CanRequestExclusion(Actor actor, DocumentAccessFacts doc) =>
        CanView(actor, doc) && doc.CreatorId == actor.UserId;

    /// Stage 2: department admins of the document's department and records administrators, who must also be able to view it.
    /// Verifying is a separate permission from managing access (handoff §2); D-033 exception managers do not verify.
    public static bool CanSubmitSignedScan(Actor actor, DocumentAccessFacts doc) => IsPaperAdmin(actor, doc);

    public static bool CanVerifyPhysical(Actor actor, DocumentAccessFacts doc) => IsPaperAdmin(actor, doc);

    /// Creator while Draft; paper admins until the signed scan is in (Draft, AwaitingSignatures, ReturnedForCorrection).
    public static bool CanEditExpectedSignatories(Actor actor, DocumentAccessFacts doc, DocumentStatus status) =>
        CanView(actor, doc) && (
            (status == DocumentStatus.Draft && doc.CreatorId == actor.UserId) ||
            ((status is DocumentStatus.Draft or DocumentStatus.AwaitingSignatures or DocumentStatus.ReturnedForCorrection) && IsPaperAdmin(actor, doc)));

    private static bool IsPaperAdmin(Actor actor, DocumentAccessFacts doc) =>
        CanView(actor, doc) && (actor.AdminDepartmentIds.Contains(doc.DepartmentId) || actor.Has(Capability.RecordsAdministration));

    public static bool CanRegisterIn(Actor actor, Guid departmentId) =>
        actor.IsActive && (actor.MemberDepartmentIds.Contains(departmentId)
                           || actor.AdminDepartmentIds.Contains(departmentId)
                           || actor.Has(Capability.RecordsAdministration));

    private static bool IsExcluded(Actor actor, DocumentAccessFacts doc) =>
        doc.ActiveEntries.Any(e => e.Effect == AccessEffect.Exclude && Matches(actor, e));

    private static bool Matches(Actor actor, AccessEntryFact e) => e.Kind switch
    {
        PrincipalKind.User => e.PrincipalId == actor.UserId,
        PrincipalKind.Group => actor.GroupIds.Contains(e.PrincipalId),
        // Exclusions see every role held (even disabled); grants only count enabled roles.
        PrincipalKind.Role => e.Effect == AccessEffect.Exclude
            ? actor.ExclusionRoleIds.Contains(e.PrincipalId)
            : actor.RoleIds.Contains(e.PrincipalId),
        _ => e.Effect == AccessEffect.Exclude,   // unknown kind: exclusion denies, grant never matches
    };
}
