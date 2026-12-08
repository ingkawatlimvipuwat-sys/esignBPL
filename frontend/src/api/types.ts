// Mirrors backend/src/BplDocs.Api/Contracts and Endpoints records. Enums are JSON strings.
export type DocumentStatus = 'Draft' | 'Registered' | 'AwaitingSignatures' | 'AwaitingVerification' | 'ReturnedForCorrection' | 'Completed' | 'InProgress' | 'Finalising' | 'Rejected' | 'Cancelled'
export type VerificationState = 'None' | 'NotVerified' | 'Verified'
export type FileRole = 'BasePdf' | 'Attachment' | 'SignedScan' | 'FinalPdf' | 'EvidenceJson'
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
/** waitingOn: for documents being signed, the people whose signature is awaited now (by document id). */
export interface MyRequestsPage extends DocumentPage { counts: RequestCounts; waitingOn?: Record<string, string[]> }

export interface FileDto { id: string; originalFilename: string; sizeBytes: number; sha256: string | null; pageCount: number | null; hasExtractableText: boolean; role: FileRole }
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
  verificationState: VerificationState; currentCustodian: string | null; currentPaperLocation: string | null
}

// ---- Stage 2: paper signing (PhysicalEndpoints) ----
export interface SignerDto { id: string; kind: 'User' | 'External'; userId: string | null; displayName: string; externalOrganisation: string | null; position: string | null }
export interface AddSignerRequest { userId?: string; externalName?: string; externalOrganisation?: string; position?: string }
export interface SubmissionDto {
  id: string; versionId: string; versionNumber: number; scanFileId: string; originalFilename: string; sha256: string | null
  sizeBytes: number; submittedBy: string; submittedByDisplayName: string; submittedAt: string
}
export interface SignatoryAnswer { expectedSignatoryId: string; displayName?: string; present: boolean; statedDate: string | null }
export type VerificationOutcome = 'Verified' | 'Returned'
export interface VerificationDto {
  id: string; submissionId: string | null; checkerId: string; checkerDisplayName: string; checkedAt: string; outcome: VerificationOutcome
  checks: Record<string, boolean>; signatories: SignatoryAnswer[]; custodian: string | null; location: string | null; reason: string | null; verifiedByUploader: boolean
}
export interface ImportFactsDto { signatoriesUnknown: boolean; statedSignatories: string[]; signingDate: string | null; signingDateUnknown: boolean; custodian: string; location: string }
export interface CustodyDto { custodian: string; location: string; recordedByDisplayName: string; recordedAt: string; source: 'Verification' | 'Import' | 'Manual' }
export interface PhysicalView {
  expectedSignatories: SignerDto[]; submissions: SubmissionDto[]; verifications: VerificationDto[]; importFacts: ImportFactsDto | null
  custody: CustodyDto[]; canEditSignatories: boolean; canSubmit: boolean; canVerify: boolean; verifyBlockedReason: string | null
  canRecordCustody: boolean; checkKeys: string[]
}
export interface VerifyRequest {
  submissionId: string | null; checks: Record<string, boolean>; signatories: SignatoryAnswer[]; custodian: string; location: string
  outcome: VerificationOutcome; reason?: string; expectedVersion: number
}
export interface ImportFactsRequest { signatoriesUnknown: boolean; statedSignatories: string[]; signingDate: string | null; signingDateUnknown: boolean; custodian: string; location: string }

export interface ActivityItem { occurredAt: string; actorDisplayName: string | null; eventType: string; summary: Record<string, unknown> }

/** confirm_registration, exclusion_request; Stage 2 paper work: awaiting_signatures, verify_scan, returned_for_correction. */
export type ActionKind = 'confirm_registration' | 'exclusion_request' | 'awaiting_signatures' | 'verify_scan' | 'returned_for_correction'
  | 'to_sign' | 'assigned_not_released' | 'route_not_final' | 'finalising_failed'   // Stage 3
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
export interface AddAccessRequest { principalKind: PrincipalKind; principalId: string; effect: AccessEffect; reason?: string; removeFromRoute?: boolean }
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
  importFacts?: ImportFactsRequest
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

// ---- Stage 3: electronic signing (RouteEndpoints, SigningEndpoints) ----
export type RouteMode = 'Ordered' | 'AnyOrder' | 'Manual'
export type AssignmentStatus = 'Assigned' | 'Signed' | 'Paused' | 'Removed' | 'Replaced' | 'HandedOver' | 'Returned' | 'Rejected'
export type AssignmentState = 'signed' | 'to_sign' | 'waiting' | 'paused' | 'returned' | 'removed' | 'replaced' | 'handed_over' | 'rejected'
/** Fractions (0-1) of the visible page, origin top-left; page is 1-based. */
export interface FieldBox { page: number; x: number; y: number; w: number; h: number }
export interface FieldDto extends FieldBox { confirmed: boolean }
export interface AssignmentDto {
  id: string; userId: string; displayName: string; required: boolean; status: AssignmentStatus; state: AssignmentState; field: FieldDto | null
  signedAt: string | null; changeReason: string | null; handedOverFromDisplayName: string | null; replacedByDisplayName: string | null
}
export interface StageDto { id: string; order: number; name: string | null; released: boolean; releasedAt: string | null; assignments: AssignmentDto[] }
export interface RevisionDto {
  id: string; number: number; versionId: string; versionNumber: number; manifestSha256: string | null; basePdfFileId: string | null; basePdfSha256: string | null
  pageCount: number | null; mode: RouteMode; isFinal: boolean; open: boolean; closedAt: string | null; closedReason: string | null
  concurrencyToken: number; allCurrentSigned: boolean; stages: StageDto[]
}
export interface MyAssignmentDto { id: string; canSign: boolean; signBlockedReason: string | null; canHandOver: boolean; canReject: boolean; canReturn: boolean }
export interface RoutePermissions { canEdit: boolean; canSuggest: boolean; canRelease: boolean; canFinalise: boolean; canReturn: boolean; canResume: boolean; canStartNewRevision: boolean }
export interface RouteView {
  status: DocumentStatus; signatureMethod: SignatureMethod; current: RevisionDto | null; history: RevisionDto[]
  myAssignment: MyAssignmentDto | null; permissions: RoutePermissions
}
export interface RouteStageInput { name?: string; signers: { userId: string; required: boolean }[] }
export interface PutRouteRequest { mode: RouteMode; isFinal: boolean; stages: RouteStageInput[]; expectedVersion?: number }
/** aspect = pad width / height; strokes = lists of [x, y] in 0-1 of the pad. */
export interface Strokes { aspect: number; strokes: [number, number][][] }
export interface SignRequest {
  assignmentId: string; versionId: string; revisionId: string; manifestSha256: string; strokes?: Strokes; useStored: boolean
  intentConfirmed: boolean; intentLanguage: 'en' | 'th'
}
export interface SignedDto { evidenceId: string; signedAt: string; evidenceSha256: string; status: DocumentStatus; replayed: boolean }
export interface StoredSignatureDto { hasSignature: boolean; strokes: Strokes | null; createdAt: string | null }
export interface EvidenceDto {
  id: string; assignmentId: string; signerId: string; signerDisplayName: string; signedAt: string; versionId: string; versionNumber: number; revisionNumber: number
  stage: number; source: 'Drawn' | 'Stored'; intentText: string; authMethod: string; authTime: string; evidenceSha256: string; strokes: Strokes
  field: FieldDto | null; handedOverFromDisplayName: string | null
}
export interface EvidenceList { items: EvidenceDto[]; chainIntact: boolean }
