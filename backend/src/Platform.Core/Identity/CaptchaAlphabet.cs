using System.Buffers;
using System.Security.Cryptography;

namespace Platform.Core.Identity;

/// <summary>
/// The answers of the image captcha (docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.7; the owner, 2026-12-13): symbols typed in upper
/// or lower case alike. The table is folded: a letter left out is left out in both cases (no 0 1 i l o, which read alike), so 23
/// letters and the digits 2-9 remain, 31 symbols. An answer is stored in this folded form; identity.captcha's CHECK (V575, widened by
/// V822) admits the same set, and the image draws each letter in upper or in lower case.
/// <para>
/// The plain kind draws <see cref="Length"/> symbols and asks for all of them; the colour kind draws six and asks for the two or three
/// of one colour (<see cref="CaptchaPuzzle"/>) — so an answer is <see cref="LeastTyped"/> to <see cref="MostTyped"/> symbols long.
/// </para>
/// </summary>
public static class CaptchaAlphabet
{
    /// <summary>Symbols of the plain kind, and the most any answer holds.</summary>
    public const int Length = 4;

    /// <summary>The shortest answer there is: the colour kind's two symbols of the named colour.</summary>
    public const int LeastTyped = CaptchaPuzzle.LeastAsked;

    /// <summary>The longest: the plain kind's four.</summary>
    public const int MostTyped = Length;

    public const string Symbols = "23456789abcdefghjkmnpqrstuvwxyz";

    private static readonly SearchValues<char> SymbolSet = SearchValues.Create(Symbols);

    /// <summary>A new answer of the plain kind, from the cryptographic generator.</summary>
    public static string NewAnswer() => new(RandomNumberGenerator.GetItems<char>(Symbols, Length));

    /// <summary>Whether every character of <paramref name="drawn"/> is a symbol of the table, in its folded form.</summary>
    public static bool AreSymbols(string? drawn) =>
        drawn is { Length: > 0 } && !drawn.AsSpan().ContainsAnyExcept(SymbolSet);

    /// <summary>
    /// What a player typed, in the stored form — surrounding spaces dropped, ASCII letters in lower case — or null when it cannot be
    /// an answer (too short or too long, a symbol out of the table): such a guess is wrong all the same.
    /// </summary>
    public static string? Fold(string? typed)
    {
        var trimmed = typed?.Trim();
        if (trimmed is not { Length: >= LeastTyped and <= MostTyped })
        {
            return null;
        }

        Span<char> folded = stackalloc char[MostTyped];
        folded = folded[..trimmed.Length];
        for (var i = 0; i < trimmed.Length; i++)
        {
            var c = trimmed[i];
            folded[i] = c is >= 'A' and <= 'Z' ? (char)(c + ('a' - 'A')) : c;
        }

        return folded.ContainsAnyExcept(SymbolSet) ? null : new string(folded);
    }
}
