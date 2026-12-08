namespace BplDocs.Domain.Documents;

// Registered: confirmed, no workflow (Stage 1 records). 2-5: Stage 2 paper signing. 6-8: Stage 3 electronic signing;
// ReturnedForCorrection and Completed are shared by both paths (Document.SignatureMethod tells which).
public enum DocumentStatus { Draft = 0, Registered = 1, AwaitingSignatures = 2, AwaitingVerification = 3, ReturnedForCorrection = 4, Completed = 5, InProgress = 6, Finalising = 7, Rejected = 8, Cancelled = 9 }
public enum VerificationState { None = 0, NotVerified = 1, Verified = 2 }   // NotVerified: imported record filed without the checklist (D-037)
public enum Classification { GeneralInternal = 0, DepartmentRestricted = 1, Confidential = 2, HighlyRestricted = 3 }
public enum SignatureMethod { None = 0, Electronic = 1, Physical = 2, AlreadySigned = 3 }
public enum CustodySource { Verification = 0, Import = 1, Manual = 2 }
public enum Provenance { Registered = 0, Imported = 1 }
public enum FileRole { BasePdf = 0, Attachment = 1, SignedScan = 2, FinalPdf = 3, EvidenceJson = 4 }   // only BasePdf and Attachment are part of the version manifest
public enum FileStatus { Pending = 0, Quarantined = 1, Ready = 2, Rejected = 3 }
public enum ExclusionRequestStatus { Pending = 0, Applied = 1, Declined = 2 }
