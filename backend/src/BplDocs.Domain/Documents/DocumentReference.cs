namespace BplDocs.Domain.Documents;

public static class DocumentReference
{
    public static string Format(int year, long sequence)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sequence);
        return $"DOC-{year:D4}-{sequence:D6}";
    }
}
