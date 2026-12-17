using System.Security.Cryptography;

namespace Games.TamHoa;

/// <summary>
/// Where every random choice of a round comes from: injected, so the rules hold no randomness of their own (CLAUDE.md §8).
/// </summary>
public interface IRandomSource
{
    /// <summary>A whole number in [0, <paramref name="exclusiveMax"/>), each equally likely.</summary>
    int NextBelow(int exclusiveMax);
}

/// <summary>
/// The source for money (CLAUDE.md rule 15): the operating system's cryptographic generator. <c>GetInt32</c> draws by rejection, so
/// every value is exactly equally likely — no modulo bias.
/// </summary>
public sealed class CryptoRandomSource : IRandomSource
{
    public int NextBelow(int exclusiveMax) => RandomNumberGenerator.GetInt32(exclusiveMax);
}

/// <summary>
/// The wheel: one wheel of three gates, each its colour and kingdom (docs/cong/go88/HOP-DONG-TAM-HOA.md §1). A gate is the client's own
/// number, the same as a bet's <c>eid</c> and the result's <c>rs</c>: 1 red (Ngô), 2 green (Thục), 3 blue (Ngụy) — TamHoa.fire's
/// <c>betId</c> of the buttons Red, Green, Blue; T053/DWWheelController.ts:87-96. The three cells are near equal (121°, 118°, 118°,
/// DWWheelController.ts:6-8) and the needle's angle in a cell is only drawn, so a fair round draws its gate evenly.
/// </summary>
public static class Wheel
{
    /// <summary>How many gates.</summary>
    public const int Gates = 3;

    /// <summary>The first gate's number; the last is <see cref="First"/> + <see cref="Gates"/> − 1.</summary>
    public const int First = 1;

    /// <summary>Every gate, in order.</summary>
    public static IReadOnlyList<int> All { get; } = [1, 2, 3];

    public static bool IsGate(int gate) => gate is >= First and < First + Gates;

    /// <summary>A fair round's result: a gate drawn evenly.</summary>
    public static int Draw(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        return First + random.NextBelow(Gates);
    }
}

/// <summary>
/// The jackpot's slot (<c>jpR</c>): four reels, each on one of four symbols — 1 red, 2 green, 3 blue coin, 4 grey coin
/// (T055/DWSlotJackpot.ts:16-32; docs/cong/go88/HOP-DONG-TAM-HOA.md §6.1, §8.4). The four reels on one gate's coin is the jackpot's
/// pattern, laid only by the admin's pop; a fair round draws again while the four agree (the grey coin's four as well), so it never shows
/// a pattern it does not pay.
/// </summary>
public sealed class JackpotReels : IEquatable<JackpotReels>
{
    /// <summary>How many reels.</summary>
    public const int Count = 4;

    /// <summary>How many symbols a reel has, 1..4.</summary>
    public const int SymbolCount = 4;

    /// <summary>4⁴ − 4: every draw but the four where all reels agree.</summary>
    public const int NormalCount = 252;

    private readonly int[] _symbols;

    private JackpotReels(int[] symbols)
    {
        _symbols = symbols;
    }

    /// <summary>The symbol of each reel, reel 0 first.</summary>
    public IReadOnlyList<int> Symbols => _symbols;

    /// <summary>All four reels on one symbol.</summary>
    public bool AllAgree => _symbols.All(symbol => symbol == _symbols[0]);

    public static bool IsSymbol(int symbol) => symbol is >= 1 and <= SymbolCount;

    public static JackpotReels Of(IReadOnlyList<int> symbols)
    {
        ArgumentNullException.ThrowIfNull(symbols);
        if (symbols.Count != Count)
        {
            throw new ArgumentException($"One symbol per reel, {Count} in all.", nameof(symbols));
        }

        if (!symbols.All(IsSymbol))
        {
            throw new ArgumentOutOfRangeException(nameof(symbols), "Every reel is on a symbol 1..4.");
        }

        return new JackpotReels([.. symbols]);
    }

    /// <summary>The jackpot's pattern on <paramref name="gate"/>: every reel on its coin.</summary>
    public static JackpotReels Jackpot(int gate) => Wheel.IsGate(gate)
        ? new JackpotReels([gate, gate, gate, gate])
        : throw new ArgumentOutOfRangeException(nameof(gate), gate, "Not a gate.");

    /// <summary>
    /// A round that does not pop: each reel drawn evenly and on its own, drawn again whole while the four agree — so each of the
    /// <see cref="NormalCount"/> draws is equally likely.
    /// </summary>
    public static JackpotReels Draw(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        while (true)
        {
            var symbols = new int[Count];
            for (var reel = 0; reel < symbols.Length; reel++)
            {
                symbols[reel] = 1 + random.NextBelow(SymbolCount);
            }

            var reels = new JackpotReels(symbols);
            if (!reels.AllAgree)
            {
                return reels;
            }
        }
    }

    public bool Equals(JackpotReels? other) => other is not null && _symbols.AsSpan().SequenceEqual(other._symbols);

    public override bool Equals(object? obj) => Equals(obj as JackpotReels);

    public override int GetHashCode() => HashCode.Combine(_symbols[0], _symbols[1], _symbols[2], _symbols[3]);

    public override string ToString() => $"[{string.Join(", ", _symbols)}]";
}
