using System.Text;

namespace BplDocs.Infrastructure.Signing;

/// PdfPig places one glyph per character and does no text shaping, so a Thai tone mark that follows an upper vowel
/// (ที่, เมื่อ, ชื่อ) would be drawn on top of the vowel. This splits such marks out so the caller can draw them raised
/// (D-040). It is a small fixed rule for one embedded font, not a general Thai layout engine: fine adjustments for tall
/// consonants are not made.
public static class ThaiText
{
    public const double RaiseEm = 0.25;

    public sealed record Layout(string Base, IReadOnlyList<(int PrefixLength, char Mark)> Raised);

    private static bool IsTone(char c) => c is >= '่' and <= '์';
    private static bool IsUpperVowel(char c) => c is 'ั' or (>= 'ิ' and <= 'ื') or '็' or 'ํ';
    private const char SaraAm = 'ำ';

    public static Layout Split(string text)
    {
        var sb = new StringBuilder(text.Length);
        var raised = new List<(int, char)>();
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            var stack = IsTone(c) && ((i > 0 && IsUpperVowel(text[i - 1])) || (i + 1 < text.Length && text[i + 1] == SaraAm));
            if (stack) raised.Add((sb.Length, c)); else sb.Append(c);
        }
        return new Layout(sb.ToString(), raised);
    }
}
