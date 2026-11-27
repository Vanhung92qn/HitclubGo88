using System.Security.Cryptography;
using Platform.Infrastructure.MoneyAdjustments;

namespace Platform.Infrastructure.Giftcodes;

/// <summary>
/// A giftcode as text (docs/THIET-KE-GIFTCODE.md §3): what the player types is normalized — upper case, spaces and dashes dropped — and
/// a code is 4 to 24 letters and digits. A code the admin types (a shared code such as <c>TET2027</c>) may use any of them; a code
/// generated for a batch is drawn with the cryptographic RNG from the 32 symbols without 0, 1, I and O (<see cref="MoneyCode.Alphabet"/>),
/// behind an optional prefix — ten random symbols are 50 bits, nothing a player can guess.
/// </summary>
public static class GiftcodeCodes
{
    /// <summary>The symbols of a generated code.</summary>
    public const string Alphabet = MoneyCode.Alphabet;

    /// <summary>The shortest and the longest code (V520's ck_giftcode_code_text).</summary>
    public const int LeastLength = 4;

    public const int MostLength = 24;

    /// <summary>The random part of a generated code: the fewest and the most symbols, and the default.</summary>
    public const int LeastRandom = 6;

    public const int MostRandom = 16;

    public const int DefaultRandom = 10;

    /// <summary>The longest prefix of a generated code.</summary>
    public const int MostPrefix = 8;

    /// <summary>The most codes one generation makes.</summary>
    public const int MostPerBatch = 5_000;

    /// <summary>
    /// The code a text names: upper case, spaces and dashes dropped; null when what is left is not 4 to 24 ASCII letters and digits.
    /// </summary>
    public static string? Normalize(string? text)
    {
        if (text is null)
        {
            return null;
        }

        Span<char> kept = stackalloc char[MostLength];
        var length = 0;
        foreach (var symbol in text)
        {
            if (symbol is ' ' or '-' or '\t')
            {
                continue;
            }

            var upper = char.ToUpperInvariant(symbol);
            if (!char.IsAsciiLetterUpper(upper) && !char.IsAsciiDigit(upper))
            {
                return null;
            }

            if (length == MostLength)
            {
                return null;
            }

            kept[length++] = upper;
        }

        return length >= LeastLength ? new string(kept[..length]) : null;
    }

    /// <summary>
    /// <paramref name="count"/> distinct codes: the normalized <paramref name="prefix"/> (at most <see cref="MostPrefix"/> symbols, may be
    /// empty) and <paramref name="randomLength"/> symbols drawn with the cryptographic RNG from <see cref="Alphabet"/>.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A count, a length or a prefix out of bounds.</exception>
    public static IReadOnlyList<string> Generate(int count, int randomLength, string? prefix)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, MostPerBatch);
        ArgumentOutOfRangeException.ThrowIfLessThan(randomLength, LeastRandom);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(randomLength, MostRandom);
        var head = PrefixOf(prefix) ?? throw new ArgumentOutOfRangeException(nameof(prefix), prefix, "A prefix is up to 8 letters and digits.");
        if (head.Length + randomLength > MostLength)
        {
            throw new ArgumentOutOfRangeException(nameof(randomLength), randomLength, "A code is at most 24 symbols.");
        }

        var codes = new HashSet<string>(StringComparer.Ordinal);
        while (codes.Count < count)
        {
            codes.Add(head + RandomNumberGenerator.GetString(Alphabet, randomLength));
        }

        return [.. codes];
    }

    /// <summary>A prefix as generated codes carry it: normalized, up to <see cref="MostPrefix"/> symbols, empty for none; null when it is not one.</summary>
    public static string? PrefixOf(string? prefix)
    {
        if (string.IsNullOrWhiteSpace(prefix))
        {
            return string.Empty;
        }

        var kept = new string([.. prefix.Where(symbol => symbol is not (' ' or '-')).Select(char.ToUpperInvariant)]);
        return kept.Length <= MostPrefix && kept.All(symbol => char.IsAsciiLetterUpper(symbol) || char.IsAsciiDigit(symbol)) ? kept : null;
    }
}
