namespace BplDocs.Infrastructure.Storage;

/// Server-generated opaque keys only. No names, titles, or user input (handoff §6).
public static class StorageKeys
{
    public static string Quarantine(Guid fileId) => $"quarantine/{fileId:N}";
    public static string Final(Guid documentId, Guid versionId, Guid fileId, string extension) =>
        $"documents/{documentId:N}/{versionId:N}/{fileId:N}{(extension is ".pdf" or ".json" ? extension : ".bin")}";
}
