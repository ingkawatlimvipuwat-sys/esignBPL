namespace BplDocs.Domain.Organization;

/// Business capabilities. Roles are configurable data that hold these; code never checks role names.
public enum Capability
{
    ViewAllNoExclusions = 1,     // MD: sees every document, exclusions do not apply
    ViewAllUnlessExcluded = 2,   // VP: sees every document unless excluded
    AdministerDepartment = 3,    // scoped to Membership.DepartmentId
    RecordsAdministration = 4,   // cross-department exceptions, document types, templates
    AssignRestrictedRoles = 5,   // may assign roles marked IsRestricted (e.g. MD)
    SystemAdministration = 6,    // accounts/infrastructure; grants NO document visibility
    ManageAccessExceptions = 7,  // D-033: change who can access any document and confirm drafts (no visibility, no registration)
}
