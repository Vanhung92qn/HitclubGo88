using System.Collections.Frozen;
using System.Globalization;
using System.Text;

namespace Platform.GameHost.Games.Bots;

/// <summary>
/// How one guest types, by its id and so always the same (the owner, 2026-12-26: bots chat as people type): with or without Vietnamese
/// marks, its words shortened (r, ko, dc, j…), a letter slipped, a vowel held, a capital first as a phone writes one. Pure: the random
/// source is given.
/// </summary>
internal readonly record struct ChatHand(bool NoMarks, bool Shortens, bool Slips, bool Slang, bool Capital)
{
    // How a player shortens a word: one of its short forms, any.
    private static readonly FrozenDictionary<string, string[]> Short = new Dictionary<string, string[]>
    {
        ["rồi"] = ["r", "r", "rùi", "ròi"],
        ["ko"] = ["k", "hok", "khum"],
        ["được"] = ["dc", "đc"],
        ["gì"] = ["j"],
        ["quá"] = ["qá", "wá"],
        ["luôn"] = ["lun"],
        ["thôi"] = ["thui"],
        ["đi"] = ["đê"],
        ["tiếp"] = ["típ"],
        ["giờ"] = ["h"],
        ["cũng"] = ["cg"],
        ["biết"] = ["bít"],
        ["người"] = ["ng"],
        ["này"] = ["nì"],
        ["với"] = ["vs"],
        ["vậy"] = ["z", "v"],
        ["thế"] = ["thía"],
        ["trời"] = ["chời"],
        ["bác"] = ["bac", "bợn"],
        ["mình"] = ["mềnh", "mk"],
    }.ToFrozenDictionary(StringComparer.Ordinal);

    // What follows an "đi" that urges somebody ("đánh đi ae"): only such a one is shortened, never the one that goes somewhere ("đi ngủ").
    private static readonly FrozenSet<string> Urged = FrozenSet.ToFrozenSet(["ae", "bạn", "mn", "nào", "anh", "các", "chủ"], StringComparer.Ordinal);

    /// <summary>The hand of guest <paramref name="guestId"/>: the same in every process.</summary>
    public static ChatHand Of(long guestId)
    {
        // A murmur-style finalizer (BotPersonas'): neighbouring ids type unlike each other.
        var h = (ulong)guestId;
        h ^= h >> 33;
        h *= 0xFF51AFD7ED558CCDUL;
        h ^= h >> 33;
        h *= 0xC4CEB9FE1A85EC53UL;
        h ^= h >> 33;
        bool Chance(int shift, int percent) => (h >> shift) % 128 * 100 / 128 < (ulong)percent;
        return new ChatHand(NoMarks: Chance(0, 40), Shortens: Chance(8, 60), Slips: Chance(16, 35), Slang: Chance(24, 35), Capital: Chance(32, 25));
    }

    /// <summary><paramref name="line"/> as this hand types it.</summary>
    public string Write(string line, Random random)
    {
        ArgumentNullException.ThrowIfNull(line);
        ArgumentNullException.ThrowIfNull(random);
        var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < words.Length; i++)
        {
            if (Shortens && Short.TryGetValue(words[i], out var forms) && random.Next(100) < 60
                && forms[random.Next(forms.Length)] is var shortened && (words[i] != "đi" || i == words.Length - 1 || Urged.Contains(words[i + 1])))
            {
                words[i] = shortened;
            }
        }

        if (words.Length > 0 && Slips && random.Next(100) < 18)
        {
            Slip(words, random);
        }

        var written = string.Join(' ', words);
        if (random.Next(100) < 10)
        {
            written = Stretch(written, random);
        }

        if (NoMarks)
        {
            written = Bare(written);
        }

        return random.Next(100) < 3 ? written.ToUpperInvariant()
            : Capital && written.Length > 0 ? char.ToUpperInvariant(written[0]) + written[1..]
            : written;
    }

    /// <summary>
    /// A line's words alone — no marks, no case, nothing but letters and digits —, so that "Cua đi ae!" and "cua di ae" are one line; a
    /// line without any ("=))") is itself.
    /// </summary>
    public static string KeyOf(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var key = string.Concat(Bare(line).Where(char.IsLetterOrDigit)).ToLowerInvariant();
        return key.Length > 0 ? key : line;
    }

    // The line as typed without a Vietnamese keyboard.
    private static string Bare(string line)
    {
        var bare = new StringBuilder(line.Length);
        foreach (var character in line.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            {
                bare.Append(character switch { 'đ' => 'd', 'Đ' => 'D', _ => character });
            }
        }

        return bare.ToString().Normalize(NormalizationForm.FormC);
    }

    // One word's two inner letters swapped, or its last letter struck twice.
    private static void Slip(string[] words, Random random)
    {
        var at = random.Next(words.Length);
        var word = words[at];
        if (word.Length < 4 || !word.All(char.IsLetter) || word[^1] == word[^2])
        {
            // Too short, not a word, or its last letter held already ("cuaaa").
            return;
        }

        var inner = random.Next(1, word.Length - 2);
        words[at] = random.Next(2) == 0
            ? word + word[^1]
            : string.Concat(word.AsSpan(0, inner), [word[inner + 1]], [word[inner]], word.AsSpan(inner + 2));
    }

    // The last vowel held: "điiii".
    private static string Stretch(string line, Random random) =>
        line.Length > 0 && "aeiouyơưô".Contains(line[^1], StringComparison.Ordinal) ? line + new string(line[^1], random.Next(1, 4)) : line;
}
