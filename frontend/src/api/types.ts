// Mirrors backend/src/BplDocs.Api/Contracts and Endpoints records. Enums are JSON strings.
export type DocumentStatus = 'Draft' | 'Registered' | 'Cancelled'
export type Classification = 'GeneralInternal' | 'DepartmentRestricted' | 'Confidential' | 'HighlyRestricted'
export type SignatureMethod = 'None' | 'Electronic' | 'Physical' | 'AlreadySigned'
export type Provenance = 'Registered' | 'Imported'
export type PrincipalKind = 'User' | 'Role' | 'Group'
export type AccessEffect = 'Grant' | 'Exclude'
export type ExclusionRequestStatus = 'Pending' | 'Applied' | 'Declined'
export type Capability =
  | 'ViewAllNoExclusions' | 'ViewAllUnlessExcluded' | 'AdministerDepartment'
  | 'RecordsAdministration' | 'AssignRestrictedRoles' | 'SystemAdministration' | 'ManageAccessExceptions'

export interface Me {
  id: string
  displayName: string
  capabilities: string[]
  adminDepartmentIds: string[]
  memberDepartmentIds: string[]
}

export interface Department { id: string; code: string; nameEn: string; nameTh: string; isActive: boolean }
export interface DocumentTypeDto { id: string; key: string; nameEn: string; nameTh: string; isActive: boolean }

export interface DocumentFilter {
  q?: string; departmentId?: string; typeId?: string; status?: DocumentStatus; signatureMethod?: SignatureMethod
  classification?: Classification; dateFrom?: string; dateTo?: string; ownerId?: string; tag?: string; provenance?: Provenance
  page?: number; pageSize?: number; sort?: string
}

export interface DocumentListItem {
  id: string; reference: string; title: string
  departmentId: string; departmentNameEn: string; departmentNameTh: string
  typeId: string; typeNameEn: string; typeNameTh: string
  status: DocumentStatus; classification: Classification; signatureMethod: SignatureMethod; provenance: Provenance
  documentDate: string | null; dueDate: string | null; createdAt: string
  ownerId: string; ownerDisplayName: string; tags: string[]; excerpt: string | null
}
export interface DocumentPage { items: DocumentListItem[]; total: number; page: number; pageSize: number }
/** notFinished = Draft; finished = Registered or Cancelled. Counts ignore the status filter. */
export interface RequestCounts { notFinished: number; finished: number; all: number }
export interface MyRequestsPage extends DocumentPage { counts: RequestCounts }

export interface FileDto { id: string; originalFilename: string; sizeBytes: number; sha256: string | null; pageCount: number | null; hasExtractableText: boolean }
export interface VersionDto { id: string; number: number; createdAt: string; createdByDisplayName: string; manifestSha256: string | null; files: FileDto[] }
export interface PermissionHints { canManageAccess: boolean; canAddVersion: boolean; canConfirm: boolean; canRequestExclusion: boolean }

export interface DocumentDetail {
  id: string; reference: string; title: string; description: string | null
  departmentId: string; departmentNameEn: string; departmentNameTh: string
  typeId: string; typeNameEn: string; typeNameTh: string
  status: DocumentStatus; classification: Classification; signatureMethod: SignatureMethod; provenance: Provenance
  documentDate: string | null; dueDate: string | null; createdAt: string
  creatorId: string; creatorDisplayName: string; ownerId: string; ownerDisplayName: string
  tags: string[]; concurrencyToken: number; versions: VersionDto[]; permissions: PermissionHints
  /** D-034: the type allows the Electronic choice at confirmation. */
  typeElectronicSigningEligible: boolean
}

export interface ActivityItem { occurredAt: string; actorDisplayName: string | null; eventType: string; summary: Record<string, unknown> }

/** kind: confirm_registration (draft awaiting confirmation) or exclusion_request (pending request on a managed document). */
export type ActionKind = 'confirm_registration' | 'exclusion_request'
export interface ActionItem {
  kind: ActionKind; documentId: string; reference: string; title: string; createdAt: string
  requestId: string | null; reason: string | null; requestedByDisplayName: string | null; targetUserDisplayName: string | null
}
/** truncated: more candidates exist than were returned (oldest first). */
export interface ActionsResponse { items: ActionItem[]; truncated: boolean }

export interface PolicyItem { kind: string; label: string; count: number }
export interface AccessEntryDto {
  id: string; principalKind: PrincipalKind; principalId: string; displayName: string; reason: string | null
  createdBy: string; createdByDisplayName: string; createdAt: string
}
export interface AccessView { policy: PolicyItem[]; grants: AccessEntryDto[]; exclusions: AccessEntryDto[]; exclusionCount: number; canManage: boolean }
export interface AddAccessRequest { principalKind: PrincipalKind; principalId: string; effect: AccessEffect; reason?: string }
export interface AccessAdded { id: string; warnings: string[] }
export interface Viewer { userId: string; displayName: string; via: string }
export interface EffectiveViewers { count: number; truncated: boolean; people: Viewer[] }
export interface Principal { id: string; kind: PrincipalKind; displayName: string; key: string | null }

export interface ExclusionRequestDto {
  id: string; documentId: string; targetUserId: string; targetDisplayName: string; reason: string
  requestedBy: string; requestedByDisplayName: string; requestedAt: string; status: ExclusionRequestStatus
  decidedBy: string | null; decidedAt: string | null; decisionNote: string | null
}
export interface SavedViewDto { id: string; name: string; query: Record<string, unknown> }

export interface RoleDto {
  id: string; key: string; nameEn: string; nameTh: string; capabilities: Capability[]
  isRestricted: boolean; isEnabled: boolean; memberCount: number
}
export interface MembershipDto {
  id: string; userId: string; userDisplayName: string; roleId: string; roleKey: string; departmentId: string | null; createdAt: string
}

export interface RegisterDocumentRequest {
  title: string; description?: string; departmentId: string; typeId: string
  documentDate: string | null; documentDateUnknown: boolean; dueDate?: string | null
  classification: Classification; signatureMethod: SignatureMethod; provenance?: Provenance; tags?: string[]
}
export interface CreatedDocument { id: string; reference: string }
export interface ConfirmedDocument { id: string; status: DocumentStatus; concurrencyToken: number }
export interface CreatedVersion { versionId: string; number: number }
export interface Decided { id: string; status: ExclusionRequestStatus; entryId: string | null }
export interface ConfirmRequest { classification?: Classification; ownerId?: string; expectedVersion: number; signatureMethod?: 'Electronic' | 'Physical' }

export interface DevUser { id: string; key: string; displayName: string; roleSummary: string }

// Admin DTOs (Admin*Endpoints)
export interface AdminDepartment { id: string; code: string; nameEn: string; nameTh: string; isActive: boolean }
export interface AdminDocumentType {
  id: string; key: string; nameEn: string; nameTh: string; electronicSigningEligible: boolean
  storedSignatureAllowed: boolean; defaultClassification: Classification; isActive: boolean
}
export interface AdminRole { id: string; key: string; nameEn: string; nameTh: string; capabilities: Capability[]; isRestricted: boolean; isEnabled: boolean; memberCount: number }
export interface AdminMembership { id: string; userId: string; userDisplayName: string; roleId: string; roleKey: string; departmentId: string | null; createdAt: string }
export interface AdminUserMembership { id: string; roleId: string; roleKey: string; departmentId: string | null }
export interface AdminUser { id: string; displayName: string; isActive: boolean; memberships: AdminUserMembership[] }
export interface AdminAuditItem { id: number; occurredAt: string; actorUserId: string | null; actorDisplayName: string | null; eventType: string; summary: Record<string, unknown>; correlationId: string }
export interface AdminAuditPage { items: AdminAuditItem[]; total: number; page: number; pageSize: number }
