namespace BplDocs.Domain.Documents;

public enum DocumentStatus { Draft = 0, Registered = 1, Cancelled = 9 }          // Stage 2/3 add workflow states
public enum Classification { GeneralInternal = 0, DepartmentRestricted = 1, Confidential = 2, HighlyRestricted = 3 }
public enum SignatureMethod { None = 0, Electronic = 1, Physical = 2, AlreadySigned = 3 }
public enum Provenance { Registered = 0, Imported = 1 }
public enum FileRole { BasePdf = 0, Attachment = 1 }
public enum FileStatus { Pending = 0, Quarantined = 1, Ready = 2, Rejected = 3 }
public enum ExclusionRequestStatus { Pending = 0, Applied = 1, Declined = 2 }
