using System.Buffers;
using System.Security.Cryptography;

namespace Platform.Core.Identity;

/// <summary>
/// The answers of the image captcha (docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.7; the owner, 2026-12-13): four symbols, typed in upper
/// or lower case alike. The table is folded: a letter left out is left out in both cases (no 0 1 i l o, which read alike), so 23
/// letters and the digits 2-9 remain, 31 symbols. An answer is stored in this folded form; identity.captcha's CHECK (V575) admits
/// the same set, and the image draws each letter in upper or in lower case.
/// </summary>
public static class CaptchaAlphabet
{
    public const int Length = 4;

    public const string Symbols = "23456789abcdefghjkmnpqrstuvwxyz";

    private static readonly SearchValues<char> SymbolSet = SearchValues.Create(Symbols);

    /// <summary>A new answer, from the cryptographic generator.</summary>
    public static string NewAnswer() => new(RandomNumberGenerator.GetItems<char>(Symbols, Length));

    /// <summary>
    /// What a player typed, in the stored form — surrounding spaces dropped, ASCII letters in lower case — or null when it cannot be
    /// an answer (another length, a symbol out of the table): such a guess is wrong all the same.
    /// </summary>
    public static string? Fold(string? typed)
    {
        var trimmed = typed?.Trim();
        if (trimmed is not { Length: Length })
        {
            return null;
        }

        Span<char> folded = stackalloc char[Length];
        for (var i = 0; i < Length; i++)
        {
            var c = trimmed[i];
            folded[i] = c is >= 'A' and <= 'Z' ? (char)(c + ('a' - 'A')) : c;
        }

        return folded.ContainsAnyExcept(SymbolSet) ? null : new string(folded);
    }
}
