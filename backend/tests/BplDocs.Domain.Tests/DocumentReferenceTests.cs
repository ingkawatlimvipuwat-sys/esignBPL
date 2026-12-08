using BplDocs.Domain.Documents;
using Shouldly;

namespace BplDocs.Domain.Tests;

public class DocumentReferenceTests
{
    [Theory]
    [InlineData(2026, 123, "DOC-2026-000123")]
    [InlineData(2027, 1, "DOC-2027-000001")]
    [InlineData(2026, 1234567, "DOC-2026-1234567")]
    public void Formats_reference(int year, long n, string expected) =>
        DocumentReference.Format(year, n).ShouldBe(expected);

    [Fact]
    public void Rejects_non_positive_sequence() =>
        Should.Throw<ArgumentOutOfRangeException>(() => DocumentReference.Format(2026, 0));
}
