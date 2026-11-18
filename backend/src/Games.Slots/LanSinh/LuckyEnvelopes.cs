using Games.Slots.Cc30;

namespace Games.Slots.LanSinh;

/// <summary>
/// Lì Xì Phát Lộc as drawn when the spin opened it (docs/THIET-KE-SLOT-CC30-WAYS.md LS6): the jackpot it is won with, and the tiers its
/// picks reveal, in order. The last reveal is the third of <see cref="Winner"/>; before it no tier reached three.
/// </summary>
public sealed record EnvelopeBoard(JackpotTier Winner, IReadOnlyList<JackpotTier> Reveals);

/// <summary>
/// Lì Xì Phát Lộc in play: which envelopes are open, in the order they were picked. Whatever envelope the player picks gets the next tier
/// of the board, so the same picks always reveal the same tiers and an operator's chosen jackpot is the one won.
/// </summary>
/// <param name="Board">The drawn board.</param>
/// <param name="Opened">The envelopes picked (the client's <c>cOp</c>, 0 to 11), in order.</param>
public sealed record EnvelopeState(EnvelopeBoard Board, IReadOnlyList<int> Opened)
{
    /// <summary>Whether the last pick revealed the winner's third envelope.</summary>
    public bool Won => Opened.Count == Board.Reveals.Count;

    /// <summary>The envelopes still closed, ascending (<c>lrea</c>).</summary>
    public IReadOnlyList<int> Closed => [.. Enumerable.Range(0, LuckyEnvelopes.CellCount).Except(Opened)];

    /// <summary>The tier the pick at this place revealed.</summary>
    public JackpotTier RevealAt(int pick) => Board.Reveals[pick];

    /// <summary>
    /// The coins a tier's envelopes have added so far (<c>bic</c>): its extra for each envelope open, two at the most — the third of a
    /// tier wins its jackpot and adds nothing (TutorialData9738.json: MINI 50,000, 100,000, then still 100,000 at the third).
    /// </summary>
    public long ExtraCoins(JackpotTier tier)
    {
        var open = 0;
        for (var pick = 0; pick < Opened.Count; pick++)
        {
            if (Board.Reveals[pick] == tier)
            {
                open++;
            }
        }

        return Math.Min(open, 2) * (long)LuckyEnvelopes.ExtraOf(tier);
    }
}

/// <summary>One pick: the envelope, the tier it revealed, and the board as it stands after.</summary>
public sealed record EnvelopeReveal(int Cell, JackpotTier Tier, EnvelopeState After)
{
    public bool Won => After.Won;
}

/// <summary>
/// Lì Xì Phát Lộc (docs/HOP-DONG-SLOT-CC30-WAYS.md §2.9; LSIMG 2): twelve red envelopes, three of each jackpot. Three alike win that
/// jackpot at once; each envelope of a jackpot opened adds its extra to it, and the jackpot won pays its pool with the extras of the two
/// envelopes before its third — the house's, not the pool's (<see cref="JackpotPop.Boost"/>).
/// </summary>
public static class LuckyEnvelopes
{
    public const int CellCount = 12;

    /// <summary>Shuffles a board can take before it reveals the drawn winner first; far more than it needs (one in four).</summary>
    public const int Shuffles = 10_000;

    private static readonly JackpotTier[] Board =
    [
        JackpotTier.Mini, JackpotTier.Mini, JackpotTier.Mini,
        JackpotTier.Minor, JackpotTier.Minor, JackpotTier.Minor,
        JackpotTier.Major, JackpotTier.Major, JackpotTier.Major,
        JackpotTier.Grand, JackpotTier.Grand, JackpotTier.Grand,
    ];

    /// <summary>
    /// The coins an envelope of a jackpot adds to it (TutorialData9738.json at a coin of 1,000: GRAND 500,000, MAJOR 250,000, MINOR
    /// 100,000, MINI 50,000 an envelope).
    /// </summary>
    public static int ExtraOf(JackpotTier tier) => tier switch
    {
        JackpotTier.Mini => 50,
        JackpotTier.Minor => 100,
        JackpotTier.Major => 250,
        JackpotTier.Grand => 500,
        _ => throw new ArgumentOutOfRangeException(nameof(tier), tier, "Not a jackpot of Lân Sinh."),
    };

    /// <summary>What the house adds to the jackpot won, in coins: the extras of its two envelopes before the third.</summary>
    public static long BoostCoins(JackpotTier winner) => 2L * ExtraOf(winner);

    /// <summary>
    /// The board of a pick won with <paramref name="winner"/>: the twelve envelopes shuffled until the first jackpot to reach three is
    /// the winner, then cut there: a fairly shuffled board opened envelope by envelope, given that the winner reaches three first. Each
    /// arrangement of the twelve with the winner first to three is equally likely — not each cut board: a board of three picks stands
    /// for more arrangements than one of nine, so it comes more often, as on a real board. Only the winner moves money.
    /// </summary>
    public static EnvelopeBoard Draw(JackpotTier winner, IRandomSource random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (Array.IndexOf(Board, winner) < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(winner), winner, "Not a jackpot of Lân Sinh.");
        }

        var values = Board.ToArray();
        for (var shuffle = 0; shuffle < Shuffles; shuffle++)
        {
            for (var at = values.Length - 1; at > 0; at--)
            {
                var other = random.NextBelow(at + 1);
                (values[at], values[other]) = (values[other], values[at]);
            }

            var (first, length) = FirstToThree(values);
            if (first == winner)
            {
                return new EnvelopeBoard(winner, values[..length]);
            }
        }

        throw new InvalidOperationException($"No board won with {winner} in {Shuffles} shuffles.");
    }

    /// <summary>The board of a pick won with a jackpot drawn from <see cref="LanSinhOdds.Winners"/>.</summary>
    public static EnvelopeBoard Draw(IRandomSource random) => Draw((JackpotTier)LanSinhOdds.Winners.Draw(random), random);

    /// <summary>A pick that opens nothing yet.</summary>
    public static EnvelopeState Open(EnvelopeBoard board)
    {
        ArgumentNullException.ThrowIfNull(board);
        return new EnvelopeState(board, []);
    }

    /// <summary>The player picks <paramref name="cell"/> (0 to 11); null when it is no envelope, is open already, or the pick is over.</summary>
    public static EnvelopeReveal? Pick(EnvelopeState state, int cell)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Won || cell < 0 || cell >= CellCount || state.Opened.Contains(cell))
        {
            return null;
        }

        var tier = state.Board.Reveals[state.Opened.Count];
        return new EnvelopeReveal(cell, tier, state with { Opened = [.. state.Opened, cell] });
    }

    /// <summary>Whether a board is one Lì Xì can draw: three of each tier at the most, the last the third of the winner, none at three before.</summary>
    public static bool Fits(EnvelopeBoard board)
    {
        ArgumentNullException.ThrowIfNull(board);
        if (board.Reveals.Count is < 3 or > CellCount || board.Reveals.GroupBy(tier => tier).Any(group => group.Count() > 3))
        {
            return false;
        }

        var (first, length) = FirstToThree(board.Reveals);
        return first == board.Winner && length == board.Reveals.Count;
    }

    // The first tier to reach three in these reveals and how many reveals it took; (null, count) when none does.
    private static (JackpotTier? First, int Length) FirstToThree(IReadOnlyList<JackpotTier> reveals)
    {
        Span<int> counts = stackalloc int[5];
        for (var at = 0; at < reveals.Count; at++)
        {
            if (++counts[(int)reveals[at]] == 3)
            {
                return (reveals[at], at + 1);
            }
        }

        return (null, reveals.Count);
    }
}
