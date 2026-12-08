using BplDocs.Domain.Documents;
using Shouldly;

namespace BplDocs.Domain.Tests;

public class StrokeRulesTests
{
    private static string Json(double aspect, params double[][][] strokes) =>
        System.Text.Json.JsonSerializer.Serialize(new { aspect, strokes });

    private static double[][] Line(int points, double y = 0.5) =>
        Enumerable.Range(0, points).Select(i => new[] { 0.1 + 0.8 * i / Math.Max(1, points - 1), y }).ToArray();

    [Fact]
    public void A_normal_signature_is_accepted_and_canonicalised()
    {
        var r = StrokeRules.Parse(Json(2.5, Line(20), Line(10, 0.7)));
        r.Error.ShouldBeNull();
        r.Strokes!.Strokes.Count.ShouldBe(2);
        var canonical = StrokeRules.Canonical(r.Strokes);
        canonical.ShouldStartWith("{\"aspect\":2.5,\"strokes\":[[[0.1,0.5],");
        // parsing the canonical text gives the same canonical text and hash
        var again = StrokeRules.Parse(canonical);
        StrokeRules.Canonical(again.Strokes!).ShouldBe(canonical);
        StrokeRules.Sha256(again.Strokes!).ShouldBe(StrokeRules.Sha256(r.Strokes));
        StrokeRules.Sha256(r.Strokes).Length.ShouldBe(64);
    }

    [Fact]
    public void Coordinates_are_rounded_to_four_decimals()
    {
        var pts = Line(10); pts[0] = [0.123456789, 0.5];
        StrokeRules.Canonical(StrokeRules.Parse(Json(2, pts)).Strokes!).ShouldContain("[0.1235,0.5]");
    }

    [Fact]
    public void Empty_or_dot_signatures_are_refused()
    {
        StrokeRules.Parse(Json(2.5)).Error.ShouldBe("signature_empty");
        StrokeRules.Parse(Json(2.5, Line(3))).Error.ShouldBe("signature_empty");                       // too few points
        var dot = Enumerable.Range(0, 30).Select(_ => new[] { 0.5, 0.5 }).ToArray();
        StrokeRules.Parse(Json(2.5, dot)).Error.ShouldBe("signature_empty");                           // no extent
    }

    [Fact]
    public void Limits_fail_closed()
    {
        StrokeRules.Parse(Json(2.5, Enumerable.Range(0, 51).Select(_ => Line(4)).ToArray())).Error.ShouldBe("signature_too_large");
        StrokeRules.Parse(Json(2.5, Line(5001))).Error.ShouldBe("signature_too_large");
        StrokeRules.Parse(new string(' ', StrokeRules.MaxJsonChars + 1)).Error.ShouldBe("signature_too_large");
    }

    [Theory]
    [InlineData(-0.01, 0.5)]
    [InlineData(1.01, 0.5)]
    [InlineData(0.5, 1.5)]
    public void Coordinates_outside_the_pad_are_refused(double x, double y)
    {
        var pts = Line(10); pts[3] = [x, y];
        StrokeRules.Parse(Json(2.5, pts)).Error.ShouldBe("signature_invalid");
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("{\"aspect\":2.5}")]
    [InlineData("{\"aspect\":\"x\",\"strokes\":[]}")]
    [InlineData("{\"aspect\":2.5,\"strokes\":[[[0.1]]]}")]
    [InlineData("{\"aspect\":2.5,\"strokes\":[[[0.1,0.2,0.3]]]}")]
    [InlineData("{\"aspect\":2.5,\"strokes\":[[\"a\"]]}")]
    [InlineData("{\"aspect\":2.5,\"strokes\":[[]]}")]
    [InlineData("{\"aspect\":0.1,\"strokes\":[[[0.1,0.2],[0.3,0.4]]]}")]
    [InlineData("{\"aspect\":50,\"strokes\":[[[0.1,0.2],[0.3,0.4]]]}")]
    [InlineData("{\"aspect\":2.5,\"strokes\":[[[1e999,0.2]]]}")]
    public void Malformed_input_is_refused(string json) =>
        StrokeRules.Parse(json).Error.ShouldBe("signature_invalid");

    [Fact]
    public void Null_is_refused() => StrokeRules.Parse(null).Error.ShouldBe("signature_invalid");
}

public class EvidenceHasherTests
{
    private static EvidenceFacts Facts() => new(
        Id: Guid.Parse("11111111-1111-1111-1111-111111111111"),
        AssignmentId: Guid.Parse("22222222-2222-2222-2222-222222222222"),
        DocumentId: Guid.Parse("33333333-3333-3333-3333-333333333333"),
        VersionId: Guid.Parse("44444444-4444-4444-4444-444444444444"),
        RevisionId: Guid.Parse("55555555-5555-5555-5555-555555555555"),
        SignerId: Guid.Parse("66666666-6666-6666-6666-666666666666"),
        SignedAt: new DateTimeOffset(2026, 11, 16, 3, 4, 5, TimeSpan.Zero).AddTicks(1234567),
        BasePdfSha256: new string('a', 64), ManifestSha256: new string('b', 64),
        AuthTime: new DateTimeOffset(2026, 11, 16, 3, 1, 0, TimeSpan.Zero), AuthMethod: "dev",
        IntentText: "I intend to sign this document", IntentLanguage: "en",
        Source: SignatureSource.Drawn, StrokesSha256: new string('c', 64), IdempotencyKey: "key-1",
        PreviousEvidenceSha256: null);

    [Fact]
    public void Same_facts_give_the_same_hash()
    {
        EvidenceHasher.Hash(Facts()).ShouldBe(EvidenceHasher.Hash(Facts()));
        EvidenceHasher.Hash(Facts()).ShouldMatch("^[0-9a-f]{64}$");
    }

    [Fact]
    public void Canonical_text_is_stable()
    {
        // Pinned: changing the serialisation would make stored evidence unverifiable.
        var text = EvidenceHasher.Canonical(Facts());
        text.ShouldStartWith("bpl-evidence-v1\nid:36:11111111-1111-1111-1111-111111111111\n");
        text.ShouldContain("\nsignedAtMicros:16:1794798245123456\n");
        text.ShouldContain("\nintentText:30:I intend to sign this document\n");
        text.ShouldEndWith("\nprevious:0:\n");
    }

    [Fact]
    public void Sub_microsecond_time_does_not_change_the_hash()
    {
        // PostgreSQL keeps microseconds; the hash must be recomputable from the stored row.
        var f = Facts();
        EvidenceHasher.Hash(f with { SignedAt = f.SignedAt.AddTicks(2) }).ShouldBe(EvidenceHasher.Hash(f));
    }

    [Fact]
    public void Every_field_changes_the_hash()
    {
        var f = Facts(); var h = EvidenceHasher.Hash(f);
        EvidenceFacts[] changed =
        [
            f with { Id = Guid.NewGuid() }, f with { AssignmentId = Guid.NewGuid() }, f with { DocumentId = Guid.NewGuid() },
            f with { VersionId = Guid.NewGuid() }, f with { RevisionId = Guid.NewGuid() }, f with { SignerId = Guid.NewGuid() },
            f with { SignedAt = f.SignedAt.AddSeconds(1) }, f with { BasePdfSha256 = new string('d', 64) }, f with { ManifestSha256 = new string('d', 64) },
            f with { AuthTime = f.AuthTime.AddSeconds(1) }, f with { AuthMethod = "oidc" }, f with { IntentText = "x" }, f with { IntentLanguage = "th" },
            f with { Source = SignatureSource.Stored }, f with { StrokesSha256 = new string('d', 64) }, f with { IdempotencyKey = "key-2" },
            f with { PreviousEvidenceSha256 = new string('e', 64) },
        ];
        foreach (var c in changed) EvidenceHasher.Hash(c).ShouldNotBe(h);
    }

    [Fact]
    public void Field_boundaries_cannot_be_forged_by_moving_text_between_fields()
    {
        var f = Facts();
        EvidenceHasher.Hash(f with { AuthMethod = "dev\nintentText:1:x", IntentText = "y" })
            .ShouldNotBe(EvidenceHasher.Hash(f with { AuthMethod = "dev", IntentText = "x" }));
    }

    [Fact]
    public void Chain_is_verified_in_order()
    {
        var first = Facts(); var h1 = EvidenceHasher.Hash(first);
        var second = Facts() with { Id = Guid.NewGuid(), AssignmentId = Guid.NewGuid(), PreviousEvidenceSha256 = h1 }; var h2 = EvidenceHasher.Hash(second);
        EvidenceHasher.VerifyChain([(first, h1), (second, h2)]).ShouldBeNull();
        EvidenceHasher.VerifyChain([]).ShouldBeNull();
        EvidenceHasher.VerifyChain([(second, h2)]).ShouldBe(0);                                              // first row must have no previous
        EvidenceHasher.VerifyChain([(first, h1), (second with { IntentText = "edited" }, h2)]).ShouldBe(1);  // edited row
        EvidenceHasher.VerifyChain([(first, h1), (second with { PreviousEvidenceSha256 = new string('0', 64) }, h2)]).ShouldBe(1);
    }
}
