using System.Text.Json;
using BplDocs.Domain.Documents;

namespace BplDocs.Api.Contracts;

/// JSON body of the `metadata` multipart part. Classification and signature method must be stated explicitly.
public sealed record RegisterDocumentRequest(
    string? Title, string? Description, Guid DepartmentId, Guid TypeId, DateOnly? DocumentDate, bool DocumentDateUnknown,
    DateOnly? DueDate, Classification? Classification, SignatureMethod? SignatureMethod, Provenance? Provenance, List<string>? Tags,
    ImportFactsRequest? ImportFacts = null);

/// Stage 2: what is known about an already-signed historical document. Unknown must be stated explicitly (I5).
public sealed record ImportFactsRequest(bool SignatoriesUnknown, List<string>? StatedSignatories, DateOnly? SigningDate, bool SigningDateUnknown,
    string? Custodian, string? Location);

/// SignatureMethod (D-034): required (Electronic or Physical) when the type allows e-signing; optional (Physical) for a physical-only
/// type; optional (AlreadySigned) for an imported already-signed record.
public sealed record ConfirmRequest(Classification? Classification, Guid? OwnerId, uint ExpectedVersion, SignatureMethod? SignatureMethod = null);

public sealed record CreatedDocument(Guid Id, string Reference);
public sealed record CreatedVersion(Guid VersionId, int Number);
public sealed record ConfirmedDocument(Guid Id, DocumentStatus Status, uint ConcurrencyToken);

public sealed record DocumentListQuery(
    string? Q, Guid? DepartmentId, Guid? TypeId, DocumentStatus? Status, SignatureMethod? SignatureMethod,
    Classification? Classification, DateOnly? DateFrom, DateOnly? DateTo, Guid? OwnerId, string? Tag, Provenance? Provenance,
    int Page = 1, int PageSize = 25, string Sort = "documentDate_desc");

public sealed record DocumentListItem(
    Guid Id, string Reference, string Title, Guid DepartmentId, string DepartmentNameEn, string DepartmentNameTh,
    Guid TypeId, string TypeNameEn, string TypeNameTh, DocumentStatus Status, Classification Classification,
    SignatureMethod SignatureMethod, Provenance Provenance, DateOnly? DocumentDate, DateOnly? DueDate, DateTimeOffset CreatedAt,
    Guid OwnerId, string OwnerDisplayName, List<string> Tags, string? Excerpt);

public sealed record DocumentPage(List<DocumentListItem> Items, int Total, int Page, int PageSize);

public sealed record FileInfoDto(Guid Id, string OriginalFilename, long SizeBytes, string? Sha256, int? PageCount, bool HasExtractableText, FileRole Role);
public sealed record VersionDto(Guid Id, int Number, DateTimeOffset CreatedAt, string CreatedByDisplayName, string? ManifestSha256, List<FileInfoDto> Files);
public sealed record PermissionHints(bool CanManageAccess, bool CanAddVersion, bool CanConfirm, bool CanRequestExclusion);

public sealed record DocumentDetail(
    Guid Id, string Reference, string Title, string? Description, Guid DepartmentId, string DepartmentNameEn, string DepartmentNameTh,
    Guid TypeId, string TypeNameEn, string TypeNameTh, DocumentStatus Status, Classification Classification,
    SignatureMethod SignatureMethod, Provenance Provenance, DateOnly? DocumentDate, DateOnly? DueDate, DateTimeOffset CreatedAt,
    Guid CreatorId, string CreatorDisplayName, Guid OwnerId, string OwnerDisplayName, List<string> Tags,
    uint ConcurrencyToken, List<VersionDto> Versions, PermissionHints Permissions, bool TypeElectronicSigningEligible,
    VerificationState VerificationState, string? CurrentCustodian, string? CurrentPaperLocation);

public sealed record ActivityItem(DateTimeOffset OccurredAt, string? ActorDisplayName, string EventType, JsonElement Summary);

/// Kind: "confirm_registration" (draft awaiting confirmation) or "exclusion_request" (pending request on a managed document).
public sealed record ActionItem(string Kind, Guid DocumentId, string Reference, string Title, DateTimeOffset CreatedAt,
    Guid? RequestId, string? Reason, string? RequestedByDisplayName, string? TargetUserDisplayName);
/// Truncated: more candidates exist than were returned (oldest are returned first).
public sealed record ActionsResponse(List<ActionItem> Items, bool Truncated);
