namespace Games.RussianRoulette;

/// <summary>
/// The three reels above the table (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §8.4): each shows one of
/// <see cref="Symbols"/> pictures, <c>jp_green_1..6</c> then <c>jp_red_1..6</c>, numbered 1..12 here
/// (RussianRoulette.fire: three <c>RRJackpotEntry</c>, <c>resultSprites</c> of 12).
/// <para>
/// 🔴 The jackpot never pops on its own (docs/THIET-KE-HU.md §2 — the owner's, 2026-12-26, no game excepted): only the admin's
/// command lays the pattern, so an ordinary round's three reels are drawn until they do <em>not</em> all agree. The pattern is the
/// round's own symbol on all three reels — <see cref="Outcome.JackpotSymbol"/> — which is what the jackpot history draws
/// (T662/RRJackpotHistoryItem.ts:32-34).
/// </para>
/// </summary>
public sealed record JackpotReels
{
    /// <summary>How many pictures a reel can show: six chambers in each of the two colours.</summary>
    public const int Symbols = 2 * Entries.Chambers;

    /// <summary>How many reels a round spins.</summary>
    public const int Count = 3;

    /// <summary>12³ − 12: every pattern but the twelve the jackpot uses.</summary>
    public const int NormalCount = (Symbols * Symbols * Symbols) - Symbols;

    private readonly int[] _values;

    private JackpotReels(int[] values)
    {
        _values = values;
    }

    /// <summary>What each reel shows, 1..12, the wire's order (<c>jpr</c>, <c>ljprs</c>).</summary>
    public IReadOnlyList<int> Values => _values;

    /// <summary>All three reels on one picture: the jackpot's pattern.</summary>
    public bool AllAgree => _values[0] == _values[1] && _values[1] == _values[2];

    public static bool IsSymbol(int symbol) => symbol is >= 1 and <= Symbols;

    public static JackpotReels Of(IReadOnlyList<int> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count != Count)
        {
            throw new ArgumentException($"{Count} reels.", nameof(values));
        }

        if (!values.All(IsSymbol))
        {
            throw new ArgumentOutOfRangeException(nameof(values), $"Every reel shows a picture 1..{Symbols}.");
        }

        return new JackpotReels([.. values]);
    }

    /// <summary>The pattern a pop lays: <paramref name="outcome"/>'s own picture on all three reels.</summary>
    public static JackpotReels Pop(Outcome outcome)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        var symbol = outcome.JackpotSymbol;
        return new JackpotReels([symbol, symbol, symbol]);
    }

    /// <summary>
    /// An ordinary round's reels, drawn from <paramref name="random"/>: three pictures each drawn on its own, all three drawn again
    /// whenever they agree — so every one of the <see cref="NormalCount"/> patterns is equally likely and none of them pops.
    /// </summary>
    public static JackpotReels Draw(IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        while (true)
        {
            var values = new int[Count];
            for (var reel = 0; reel < Count; reel++)
            {
                values[reel] = random.NextBelow(Symbols) + 1;
            }

            var reels = new JackpotReels(values);
            if (!reels.AllAgree)
            {
                return reels;
            }
        }
    }

    public bool Equals(JackpotReels? other) => other is not null && _values.SequenceEqual(other._values);

    public override int GetHashCode() => HashCode.Combine(_values[0], _values[1], _values[2]);
}
