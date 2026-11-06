using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Games.Slots.Cc30;

namespace Games.Slots.OngDo;

/// <summary>
/// What a cell of Ông Đồ's ribbon shows (MiniSymbols9932.ts:18-28; docs/HOP-DONG-SLOT-CC30.md §18.3): six words, each with coins,
/// and three golds. The client's letters: T U V X Y Z for the words, F G H for the golds.
/// </summary>
public enum Glyph : short
{
    /// <summary>Cung ("T").</summary>
    Greeting = 1,

    /// <summary>Hỷ ("U").</summary>
    Joy = 2,

    /// <summary>Phát ("V").</summary>
    Prosperity = 3,

    /// <summary>Tài ("X").</summary>
    Wealth = 4,

    /// <summary>Tấn ("Y").</summary>
    Advance = 5,

    /// <summary>Lộc ("Z").</summary>
    Fortune = 6,

    /// <summary>Phúc ("F"), a gold.</summary>
    Blessing = 7,

    /// <summary>An ("G"), a gold.</summary>
    Peace = 8,

    /// <summary>Khang ("H"), a gold.</summary>
    Health = 9,
}

/// <summary>The glyphs as the rules use them: which are words, which golds, which words gather a jackpot.</summary>
public static class Glyphs
{
    /// <summary>The words, which carry coins.</summary>
    public static IReadOnlyList<Glyph> Words { get; } = [Glyph.Greeting, Glyph.Joy, Glyph.Prosperity, Glyph.Wealth, Glyph.Advance, Glyph.Fortune];

    /// <summary>The golds, which open free spins.</summary>
    public static IReadOnlyList<Glyph> Golds { get; } = [Glyph.Blessing, Glyph.Peace, Glyph.Health];

    /// <summary>"Hũ Tài", GRAND: Cung, Hỷ, Phát, Tài taken in one spin (IMG 3; DataStore9932.ts:24-25).</summary>
    public static IReadOnlyList<Glyph> GrandWords { get; } = [Glyph.Greeting, Glyph.Joy, Glyph.Prosperity, Glyph.Wealth];

    /// <summary>"Hũ Lộc", MAJOR: Tấn, Tài, Lộc taken in one spin.</summary>
    public static IReadOnlyList<Glyph> MajorWords { get; } = [Glyph.Advance, Glyph.Wealth, Glyph.Fortune];

    public static bool IsGold(Glyph glyph) => glyph is Glyph.Blessing or Glyph.Peace or Glyph.Health;

    /// <summary>The words a jackpot gathers: four for GRAND, three for MAJOR.</summary>
    public static IReadOnlyList<Glyph> WordsOf(JackpotTier tier) => tier switch
    {
        JackpotTier.Grand => GrandWords,
        JackpotTier.Major => MajorWords,
        _ => throw new ArgumentOutOfRangeException(nameof(tier), tier, "Ông Đồ runs GRAND and MAJOR."),
    };

    /// <summary>
    /// The jackpot the words taken in ONE spin gather; null for none. Both cannot: they need six different words, a spin opens five.
    /// </summary>
    public static JackpotTier? JackpotOf(IEnumerable<Glyph> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        var words = taken.ToHashSet();
        return GrandWords.All(words.Contains) ? JackpotTier.Grand : MajorWords.All(words.Contains) ? JackpotTier.Major : null;
    }

    /// <summary>The client's letter of a glyph.</summary>
    public static char LetterOf(Glyph glyph) => glyph switch
    {
        Glyph.Greeting => 'T',
        Glyph.Joy => 'U',
        Glyph.Prosperity => 'V',
        Glyph.Wealth => 'X',
        Glyph.Advance => 'Y',
        Glyph.Fortune => 'Z',
        Glyph.Blessing => 'F',
        Glyph.Peace => 'G',
        Glyph.Health => 'H',
        _ => throw new ArgumentOutOfRangeException(nameof(glyph), glyph, "Not a glyph of the ribbon."),
    };

    /// <summary>The glyph of a client's letter; null for a letter that is none.</summary>
    public static Glyph? Of(char letter) => letter switch
    {
        'T' => Glyph.Greeting,
        'U' => Glyph.Joy,
        'V' => Glyph.Prosperity,
        'X' => Glyph.Wealth,
        'Y' => Glyph.Advance,
        'Z' => Glyph.Fortune,
        'F' => Glyph.Blessing,
        'G' => Glyph.Peace,
        'H' => Glyph.Health,
        _ => null,
    };
}

/// <summary>
/// One cell of the ribbon: a word with its coins, or a gold without (§18.3). The client colours a word by its coins and draws no
/// frame for coins it has no colour of (MiniSymbols9932.ts:33-41, 175-188, 317-319), so a word's coins are one of <see cref="Credits"/>.
/// The wire writes it as the letter and the coins, "X200", a gold as its letter, "F".
/// </summary>
[JsonConverter(typeof(BonusCellJsonConverter))]
public readonly record struct BonusCell
{
    private BonusCell(Glyph glyph, int credit)
    {
        Glyph = glyph;
        Credit = credit;
    }

    /// <summary>The coins a word may carry.</summary>
    public static IReadOnlyList<int> Credits { get; } = [100, 200, 300, 400, 500, 1000];

    public Glyph Glyph { get; }

    /// <summary>The coins a word pays when a Scatter takes it; 0 for a gold.</summary>
    public int Credit { get; }

    public bool IsGold => Glyphs.IsGold(Glyph);

    public static BonusCell Word(Glyph glyph, int credit)
    {
        if (Glyphs.IsGold(glyph) || !Glyphs.Words.Contains(glyph) || !Credits.Contains(credit))
        {
            throw new ArgumentException($"A word carries one of {string.Join('/', Credits)} coins; {glyph} {credit} is none.");
        }

        return new BonusCell(glyph, credit);
    }

    public static BonusCell Gold(Glyph glyph) =>
        Glyphs.IsGold(glyph) ? new BonusCell(glyph, 0) : throw new ArgumentException($"{glyph} is a word, not a gold.", nameof(glyph));

    /// <summary>The cell the client writes so ("X200", "F").</summary>
    public static BonusCell Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length == 0 || Glyphs.Of(text[0]) is not { } glyph)
        {
            throw new FormatException($"\"{text}\" is not a cell of the ribbon.");
        }

        if (Glyphs.IsGold(glyph))
        {
            return text.Length == 1 ? Gold(glyph) : throw new FormatException($"\"{text}\": a gold carries no coins.");
        }

        return int.TryParse(text.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var credit) && Credits.Contains(credit)
            ? Word(glyph, credit)
            : throw new FormatException($"\"{text}\": a word carries one of {string.Join('/', Credits)} coins.");
    }

    public override string ToString() =>
        IsGold ? Glyphs.LetterOf(Glyph).ToString() : string.Create(CultureInfo.InvariantCulture, $"{Glyphs.LetterOf(Glyph)}{Credit}");
}

/// <summary>
/// Ông Đồ's ribbon (the client's "bonus roll", <c>bro</c>): seven cells over the reels, of which the client shows the five over reels
/// 1 to 5 (cells 1 to 5); cells 0 and 6 lie outside the frame (DataStore9932.ts:115). Every spin, paid or free, slides it one cell:
/// cell 0 leaves, the rest move left, a new cell enters at 6 (MiniTable9932.ts:135-188; §18.3). The client scrolls exactly one cell
/// and then writes every cell from the frame, so a ribbon only ever changes by that slide: any other change shows a cell flip.
/// </summary>
[JsonConverter(typeof(BonusRollJsonConverter))]
public sealed class BonusRoll : IEquatable<BonusRoll>
{
    public const int Length = 7;

    private readonly BonusCell[] _cells;

    public BonusRoll(IEnumerable<BonusCell> cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        _cells = [.. cells];
        if (_cells.Length != Length)
        {
            throw new ArgumentException("A ribbon has seven cells.", nameof(cells));
        }
    }

    /// <summary>What a level the player never played starts from (DataStore9932.ts:82; every abro of TutorialData9932.json).</summary>
    public static BonusRoll Starting { get; } = Parse("X100;T100;T100;U100;U100;U100;U300");

    public IReadOnlyList<BonusCell> Cells => _cells;

    public BonusCell this[int index] => _cells[index];

    /// <summary>The cell over a reel, 1 to 5.</summary>
    public BonusCell Over(int reel) =>
        reel is >= 1 and <= 5 ? _cells[reel] : throw new ArgumentOutOfRangeException(nameof(reel), reel, "Reels are 1 to 5.");

    /// <summary>The ribbon one spin later: cell 0 gone, <paramref name="entering"/> at 6.</summary>
    public BonusRoll Slide(BonusCell entering) => new([.. _cells.Skip(1), entering]);

    /// <summary>The ribbon the client writes so: seven cells joined by ';' (DataStore9932.ts:60-76).</summary>
    public static BonusRoll Parse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var cells = text.Split(';');
        return cells.Length == Length ? new BonusRoll(cells.Select(BonusCell.Parse)) : throw new FormatException($"\"{text}\" is not seven cells.");
    }

    public override string ToString() => string.Join(';', _cells);

    public bool Equals(BonusRoll? other) => other is not null && _cells.AsSpan().SequenceEqual(other._cells);

    public override bool Equals(object? obj) => Equals(obj as BonusRoll);

    public override int GetHashCode()
    {
        var hash = default(HashCode);
        foreach (var cell in _cells)
        {
            hash.Add(cell);
        }

        return hash.ToHashCode();
    }
}

// The version's own JSON (a session's state, a step's shown, a level's carry) keeps cells and ribbons as the wire writes them.
internal sealed class BonusCellJsonConverter : JsonConverter<BonusCell>
{
    public override BonusCell Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        BonusCell.Parse(reader.GetString() ?? throw new JsonException("A cell is a string."));

    public override void Write(Utf8JsonWriter writer, BonusCell value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(value.ToString());
    }
}

internal sealed class BonusRollJsonConverter : JsonConverter<BonusRoll>
{
    public override BonusRoll Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        BonusRoll.Parse(reader.GetString() ?? throw new JsonException("A ribbon is a string."));

    public override void Write(Utf8JsonWriter writer, BonusRoll value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(value);
        writer.WriteStringValue(value.ToString());
    }
}
