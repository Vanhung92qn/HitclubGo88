using System.Security.Cryptography;

namespace Games.RussianRoulette;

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
/// The eight gates a bet can go on, as the client numbers them (<c>eid</c>; subgames/russianroulette/scripts/T661/RRType.ts:13-22):
/// the two gunmen's colours — green on the left, red on the right — and the six chambers.
/// </summary>
public static class Entries
{
    /// <summary>The left gunman (<c>EntryID.GREEN</c>).</summary>
    public const int Green = 10;

    /// <summary>The right gunman (<c>EntryID.RED</c>).</summary>
    public const int Red = 11;

    /// <summary>The first chamber's gate: the chambers are their own numbers, 1..6.</summary>
    public const int FirstChamber = 1;

    /// <summary>How many chambers the cylinder has — one of them live (Localization_RR.csv:30 "1 phát đạn thật, 5 phát đạn rỗng").</summary>
    public const int Chambers = 6;

    /// <summary>Every gate, the two colours first — the order the wire's <c>bs</c> uses.</summary>
    public static IReadOnlyList<int> All { get; } = [Green, Red, 1, 2, 3, 4, 5, 6];

    /// <summary>Both gunmen's gates, green first.</summary>
    public static IReadOnlyList<int> Colours { get; } = [Green, Red];

    /// <summary>Every chamber's gate, 1..6.</summary>
    public static IReadOnlyList<int> Chambers6 { get; } = [1, 2, 3, 4, 5, 6];

    public static bool IsColour(int entry) => entry is Green or Red;

    public static bool IsChamber(int entry) => entry is >= FirstChamber and < FirstChamber + Chambers;

    public static bool IsEntry(int entry) => IsColour(entry) || IsChamber(entry);

    /// <summary>Where <paramref name="entry"/> sits in <see cref="All"/>: the index the per-gate arrays use.</summary>
    public static int IndexOf(int entry) => entry switch
    {
        Green => 0,
        Red => 1,
        _ => IsChamber(entry)
            ? entry - FirstChamber + 2
            : throw new ArgumentOutOfRangeException(nameof(entry), entry, "Not a gate."),
    };

    /// <summary>The other gunman.</summary>
    public static int OtherColour(int colour) => colour switch
    {
        Green => Red,
        Red => Green,
        _ => throw new ArgumentOutOfRangeException(nameof(colour), colour, "Not a gunman's gate."),
    };
}

/// <summary>
/// How a round ends (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §1): a coin toss picks the gunman who fires first
/// (<see cref="Starter"/>), the two then fire chambers 1..6 in turn, and whoever fires the live one — <see cref="Chamber"/> — loses,
/// so the other is the <see cref="Winner"/> (T666/RREndPhase.ts:251-284).
/// <para>
/// 🔴 The invariant that follows (T666/RRGameModel.ts:82-84 <c>getCurrentStarterIndex</c>, T666/RREndPhase.ts:83): the k-th shot is
/// the starter's when k is odd, so <see cref="Winner"/> equals <see cref="Starter"/> exactly when <see cref="Chamber"/> is even.
/// Only 12 of the 24 triples are legal; the round table's CHECK pins the same rule.
/// </para>
/// </summary>
public sealed record Outcome
{
    private static readonly Lazy<IReadOnlyList<Outcome>> AllOutcomes = new(ListAll);

    private Outcome(int starter, int winner, int chamber)
    {
        (Starter, Winner, Chamber) = (starter, winner, chamber);
    }

    /// <summary>The gunman the coin toss sent first (<c>rs.d[0]</c>).</summary>
    public int Starter { get; }

    /// <summary>The gunman left standing (<c>rs.d[1]</c>): the one who did not fire the live chamber.</summary>
    public int Winner { get; }

    /// <summary>Which chamber was live, 1..6 (<c>rs.d[2]</c>).</summary>
    public int Chamber { get; }

    /// <summary>The gunman who fired the live chamber.</summary>
    public int Loser => Entries.OtherColour(Winner);

    /// <summary>The wire's triple, <c>rs.d</c>: starter, winner, chamber.</summary>
    public IReadOnlyList<int> Wire => [Starter, Winner, Chamber];

    /// <summary>
    /// The jackpot symbol this outcome shows, 1..12 — the client's sprite <c>jp_&lt;colour&gt;_&lt;chamber&gt;</c> as one number,
    /// green 1..6 then red 7..12 (T662/RRJackpotHistoryItem.ts:32-34 draws all three reels from the winner and the chamber).
    /// </summary>
    public int JackpotSymbol => (Winner == Entries.Green ? 0 : Entries.Chambers) + Chamber;

    /// <summary>Every outcome a round can have, each once, in a fixed order (starter green first, then by chamber).</summary>
    public static IReadOnlyList<Outcome> All => AllOutcomes.Value;

    /// <summary>How many outcomes there are: 2 starters × 6 chambers.</summary>
    public static int Count => 2 * Entries.Chambers;

    /// <summary>The outcome of <paramref name="starter"/> firing first and chamber <paramref name="chamber"/> being live.</summary>
    public static Outcome Of(int starter, int chamber)
    {
        if (!Entries.IsColour(starter))
        {
            throw new ArgumentOutOfRangeException(nameof(starter), starter, "Not a gunman's gate.");
        }

        if (!Entries.IsChamber(chamber))
        {
            throw new ArgumentOutOfRangeException(nameof(chamber), chamber, "Not a chamber.");
        }

        return new Outcome(starter, chamber % 2 == 0 ? starter : Entries.OtherColour(starter), chamber);
    }

    /// <summary>From the wire's triple — refused unless it keeps the invariant.</summary>
    public static Outcome OfWire(IReadOnlyList<int> wire)
    {
        ArgumentNullException.ThrowIfNull(wire);
        if (wire.Count != 3)
        {
            throw new ArgumentException("Starter, winner and chamber.", nameof(wire));
        }

        var outcome = Of(wire[0], wire[2]);
        return outcome.Winner == wire[1]
            ? outcome
            : throw new ArgumentOutOfRangeException(
                nameof(wire),
                wire[1],
                $"Starter {wire[0]} and chamber {wire[2]} leave {outcome.Winner} standing, not {wire[1]}.");
    }

    /// <summary>Whether a bet on <paramref name="entry"/> wins here: the surviving colour and the live chamber's number both pay.</summary>
    public bool Wins(int entry) => Entries.IsEntry(entry)
        ? entry == Winner || entry == Chamber
        : throw new ArgumentOutOfRangeException(nameof(entry), entry, "Not a gate.");

    private static List<Outcome> ListAll()
    {
        var all = new List<Outcome>(Count);
        foreach (var starter in Entries.Colours)
        {
            foreach (var chamber in Entries.Chambers6)
            {
                all.Add(Of(starter, chamber));
            }
        }

        return all;
    }
}
