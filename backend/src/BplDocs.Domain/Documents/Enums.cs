namespace BplDocs.Domain.Documents;

// Registered: confirmed, no workflow yet (Stage 1 records and Electronic documents until Stage 3). 2-5: Stage 2 paper signing.
public enum DocumentStatus { Draft = 0, Registered = 1, AwaitingSignatures = 2, AwaitingVerification = 3, ReturnedForCorrection = 4, Completed = 5, Cancelled = 9 }
public enum VerificationState { None = 0, NotVerified = 1, Verified = 2 }   // NotVerified: imported record filed without the checklist (D-037)
public enum Classification { GeneralInternal = 0, DepartmentRestricted = 1, Confidential = 2, HighlyRestricted = 3 }
public enum SignatureMethod { None = 0, Electronic = 1, Physical = 2, AlreadySigned = 3 }
public enum CustodySource { Verification = 0, Import = 1, Manual = 2 }
public enum Provenance { Registered = 0, Imported = 1 }
public enum FileRole { BasePdf = 0, Attachment = 1, SignedScan = 2 }   // SignedScan is not part of the version manifest
public enum FileStatus { Pending = 0, Quarantined = 1, Ready = 2, Rejected = 3 }
public enum ExclusionRequestStatus { Pending = 0, Applied = 1, Declined = 2 }
