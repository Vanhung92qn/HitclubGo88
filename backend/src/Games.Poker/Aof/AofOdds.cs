using System.Collections.Immutable;

namespace Games.Poker.Aof;

/// <summary>
/// The chances the client shows under each seat (docs/THIET-KE-POKER-AOF.md §4.4) — for show only, they move no chip. Each
/// is computed from what is already public to whom it is shown, and the signatures hold no more: a seat's own hole at the
/// deal; the holes turned at the showdown, with no board; the board as far as it is turned.
/// </summary>
public static class AofOdds
{
    /// <summary>The draws behind a chance shown at the deal: a hole against unknown holes, ±1 % or so.</summary>
    public const int DealDraws = 5_000;

    /// <summary>The boards drawn for the chances shown when the holes turn over: ±0.5 % or so, under 0.2 s for four hands.</summary>
    public const int ShowdownDraws = 20_000;

    /// <summary>
    /// The share of the pot <paramref name="hole"/> can expect against <paramref name="opponents"/> holes nobody has seen and a
    /// board not turned: what its owner alone is shown at the deal. Reads no card but the hole.
    /// </summary>
    public static double AtDeal(Hole hole, int opponents, int draws, IShuffleSource random)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(opponents, 1);
        var unknown = Enumerable.Repeat(new Opponent(PlayerId: 0, Remaining: 1, StreetBet: 0, Folded: false), opponents).ToArray();
        return PokerOdds.Share(hole, [], unknown, draws, random);
    }

    /// <summary>
    /// Each turned hole's share of the pot over boards drawn from the cards nobody holds — when the holes turn over and no
    /// card of the board is known yet. Takes no board: the chances shown at the showdown cannot read the one already drawn.
    /// The shares add up to 1.
    /// </summary>
    public static ImmutableSortedDictionary<int, double> AtShowdown(IReadOnlyList<SeatHole> shown, int draws, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(shown);
        ArgumentNullException.ThrowIfNull(random);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(draws);
        RequireTwoOrMore(shown);
        var pool = PokerOdds.Unseen([], [.. shown.SelectMany(s => s.Hole.Cards)]);
        var shares = new double[shown.Count];
        var board = new Card[Deal.BoardSize];
        for (var draw = 0; draw < draws; draw++)
        {
            for (var at = 0; at < Deal.BoardSize; at++)
            {
                var chosen = at + random.NextBelow(pool.Length - at);
                (pool[at], pool[chosen]) = (pool[chosen], pool[at]);
                board[at] = pool[at];
            }

            Share(board, shown, shares);
        }

        return Result(shown, shares, draws);
    }

    /// <summary>
    /// Each turned hole's share of the pot on a board turned as far as <paramref name="board"/> (three, four or five cards) —
    /// every way the rest of the board can come, counted exactly. The shares add up to 1.
    /// </summary>
    public static ImmutableSortedDictionary<int, double> OnBoard(IReadOnlyList<SeatHole> shown, ImmutableArray<Card> board)
    {
        ArgumentNullException.ThrowIfNull(shown);
        RequireTwoOrMore(shown);
        if (board.Length is < 3 or > Deal.BoardSize)
        {
            throw new ArgumentException("Chances on a board are shown from the flop to the river.", nameof(board));
        }

        var pool = PokerOdds.Unseen(board, [.. shown.SelectMany(s => s.Hole.Cards)]);
        var shares = new double[shown.Count];
        var cards = new Card[Deal.BoardSize];
        board.CopyTo(cards);
        var boards = 0;
        switch (Deal.BoardSize - board.Length)
        {
            case 0:
                Share(cards, shown, shares);
                boards = 1;
                break;
            case 1:
                foreach (var river in pool)
                {
                    cards[4] = river;
                    Share(cards, shown, shares);
                    boards++;
                }

                break;
            default:
                for (var a = 0; a < pool.Length; a++)
                {
                    for (var b = a + 1; b < pool.Length; b++)
                    {
                        cards[3] = pool[a];
                        cards[4] = pool[b];
                        Share(cards, shown, shares);
                        boards++;
                    }
                }

                break;
        }

        return Result(shown, shares, boards);
    }

    /// <summary>A share as the client shows it: a whole percent, but "&lt;1%" (sent as 0.5) for a chance above 0 that rounds to 0.</summary>
    public static decimal Percent(double share) => share switch
    {
        <= 0 => 0,
        >= 1 => 100,
        _ when Math.Round(share * 100, MidpointRounding.AwayFromZero) == 0 => 0.5m,
        _ => (decimal)Math.Round(share * 100, MidpointRounding.AwayFromZero),
    };

    private static void RequireTwoOrMore(IReadOnlyList<SeatHole> shown)
    {
        if (shown.Count < Deal.MinimumPlayers)
        {
            throw new ArgumentException("Chances are shown between two holes or more.", nameof(shown));
        }
    }

    // One board: the best hands share one pot equally.
    private static void Share(Card[] board, IReadOnlyList<SeatHole> shown, double[] shares)
    {
        Span<Card> seven = stackalloc Card[HandEvaluator.MostCards];
        board.CopyTo(seven);
        Span<HandValue> values = stackalloc HandValue[shown.Count];
        var best = default(HandValue);
        for (var i = 0; i < shown.Count; i++)
        {
            seven[Deal.BoardSize] = shown[i].Hole.First;
            seven[Deal.BoardSize + 1] = shown[i].Hole.Second;
            values[i] = HandEvaluator.Evaluate(seven);
            best = i == 0 || values[i] > best ? values[i] : best;
        }

        var winners = 0;
        foreach (var value in values)
        {
            winners += value == best ? 1 : 0;
        }

        for (var i = 0; i < shown.Count; i++)
        {
            shares[i] += values[i] == best ? 1.0 / winners : 0;
        }
    }

    private static ImmutableSortedDictionary<int, double> Result(IReadOnlyList<SeatHole> shown, double[] shares, int boards) =>
        shown.Select((s, i) => (s.Seat, Share: shares[i] / boards)).ToImmutableSortedDictionary(p => p.Seat, p => p.Share);
}
