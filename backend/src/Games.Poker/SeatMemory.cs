using System.Collections.Immutable;

namespace Games.Poker;

/// <summary>
/// Another seat of the round as one seat knows it: what it has left, what it put in on this street, whether it folded, and how it
/// bet — never its hole. Every field is public at the table.
/// </summary>
/// <param name="Remaining">The chips it still has on the table.</param>
/// <param name="StreetBet">What it has put in on the current street.</param>
/// <param name="PreflopRaises">Its moves before the flop that put the table's bet up — a raise, or an all-in above the bet.</param>
/// <param name="LaterRaises">The same, from the flop on.</param>
/// <param name="CalledABet">It has put chips in to follow a bet, in this round.</param>
/// <param name="ActedThisStreet">It has moved on the current street.</param>
public readonly record struct Opponent(
    long PlayerId, long Remaining, long StreetBet, bool Folded, int PreflopRaises = 0, int LaterRaises = 0, bool CalledABet = false, bool ActedThisStreet = false)
{
    public int Raises => PreflopRaises + LaterRaises;
}

/// <summary>
/// What ONE seat knows of the round it plays, and nothing wider (CLAUDE.md rule 17): its own hole, the board turned so far, and what
/// the whole table has seen. A brain decides from this alone; the game host builds it from the frames the seat receives, the frames
/// a client reads.
/// </summary>
/// <param name="Remaining">The chips it still has on the table.</param>
/// <param name="StreetBet">What it has put in on the current street.</param>
/// <param name="Stake">The table's stake: the small blind, and the step of a raise.</param>
/// <param name="MaxBet">The street's bet: what a seat has to have put in on it to stay in without raising.</param>
/// <param name="Gathered">What the pots hold: the bets of the streets before this one.</param>
/// <param name="Opponents">Every other seat dealt in.</param>
/// <param name="StreetRaises">How many times this seat has raised on the current street.</param>
public sealed record SeatMemory(
    Hole Hole, ImmutableArray<Card> Board, long Remaining, long StreetBet, long Stake, long MaxBet, long Gathered, ImmutableArray<Opponent> Opponents, int StreetRaises)
{
    /// <summary>What a call puts in now: up to the street's bet, or all the seat has left.</summary>
    public long ToCall => Math.Min(MaxBet - StreetBet, Remaining);

    /// <summary>Everything put in so far, by every seat.</summary>
    public long Pot => Gathered + StreetBet + Opponents.Sum(opponent => opponent.StreetBet);

    /// <summary>The seats contesting the pot: this one and every other that has not folded.</summary>
    public int SeatsIn => 1 + Opponents.Count(opponent => !opponent.Folded);

    public bool IsPreflop => Board.IsEmpty;

    public bool IsRiver => Board.Length == Deal.BoardSize;

    /// <summary>The seats still in that have yet to move on this street, and may still bet: they act on what this seat does.</summary>
    public int YetToAct => Opponents.Count(opponent => !opponent.Folded && opponent.Remaining > 0 && !opponent.ActedThisStreet);

    /// <summary>
    /// The raises the seat may make now, by what everybody can see — the rules' own reckoning (<see cref="Round.RaiseRange"/>): above
    /// the call, up to what it has after the call, cut to what the richest other seat still in could answer; the least the stake,
    /// or the most when that is lower. Null when it may raise nothing.
    /// </summary>
    public RaiseRange? RaiseRange
    {
        get
        {
            var afterCall = Remaining - (MaxBet - StreetBet);
            var answerable = Opponents.Where(opponent => !opponent.Folded).Select(opponent => opponent.Remaining - (MaxBet - opponent.StreetBet)).DefaultIfEmpty(0).Max();
            var most = Math.Min(afterCall, answerable);
            return most <= 0 ? null : new RaiseRange(Math.Min(Stake, most), most);
        }
    }
}

/// <summary>A bot's way of betting at Poker: from what its seat knows, its move when it is to act. Pure; every random choice from <paramref name="random"/>.</summary>
public interface ISeatBrain
{
    Move Decide(SeatMemory memory, IShuffleSource random);
}

/// <summary>
/// How much of the pot a hole can expect (docs/THIET-KE-BOT-GAME-BAI.md §5.6): the cards nobody has seen dealt to the seats still in
/// and to the rest of the board, again and again, and the hands compared by the rules (<see cref="HandEvaluator"/>); a tie shares.
/// </summary>
public static class PokerOdds
{
    /// <summary>The share of the pot the hole takes, over the deals: 1 when no other seat is in.</summary>
    /// <param name="weight">How likely a seat that bet as it did holds a hole, but for a factor every hole shares; null counts every deal alike.</param>
    public static double Share(Hole hole, ImmutableArray<Card> board, IReadOnlyList<Opponent> opponents, int deals, IShuffleSource random, Func<Opponent, Hole, double>? weight = null)
    {
        ArgumentNullException.ThrowIfNull(opponents);
        ArgumentNullException.ThrowIfNull(random);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(deals);
        var still = opponents.Where(opponent => !opponent.Folded).ToArray();
        if (still.Length == 0)
        {
            return 1;
        }

        var pool = Unseen(board, hole.First, hole.Second);
        var cards = new Card[HandEvaluator.MostCards];
        board.CopyTo(cards);
        var turned = board.Length;
        double won = 0, counted = 0;
        for (var deal = 0; deal < deals; deal++)
        {
            var drawn = 0;
            for (var at = turned; at < Deal.BoardSize; at++)
            {
                cards[at] = Next(pool, ref drawn, random);
            }

            var counts = 1.0;
            var mine = ValueOf(cards, hole);
            var ahead = true;
            var tied = 0;
            foreach (var opponent in still)
            {
                var theirs = new Hole(Next(pool, ref drawn, random), Next(pool, ref drawn, random));
                counts *= weight?.Invoke(opponent, theirs) ?? 1;
                var value = ValueOf(cards, theirs);
                ahead &= mine >= value;
                tied += mine == value ? 1 : 0;
            }

            counted += counts;
            won += ahead ? counts / (1 + tied) : 0;
        }

        return counted > 0 ? won / counted : Share(hole, board, opponents, deals, random);
    }

    /// <summary>The share of the pot the first hole takes against the others, the holes known: only the rest of the board is unseen.</summary>
    public static double ShareKnown(Hole hole, IReadOnlyList<Hole> others, ImmutableArray<Card> board, int deals, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(others);
        ArgumentNullException.ThrowIfNull(random);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(deals);
        if (others.Count == 0)
        {
            return 1;
        }

        var pool = Unseen(board, [hole.First, hole.Second, .. others.SelectMany(other => new[] { other.First, other.Second })]);
        var cards = new Card[HandEvaluator.MostCards];
        board.CopyTo(cards);
        var turned = board.Length;

        // Every board is the same one when none is left to turn.
        var rounds = turned == Deal.BoardSize ? 1 : deals;
        double won = 0;
        for (var deal = 0; deal < rounds; deal++)
        {
            var drawn = 0;
            for (var at = turned; at < Deal.BoardSize; at++)
            {
                cards[at] = Next(pool, ref drawn, random);
            }

            var mine = ValueOf(cards, hole);
            var ahead = true;
            var tied = 0;
            foreach (var other in others)
            {
                var value = ValueOf(cards, other);
                ahead &= mine >= value;
                tied += mine == value ? 1 : 0;
            }

            won += ahead ? 1.0 / (1 + tied) : 0;
        }

        return won / rounds;
    }

    internal static Card[] Unseen(ImmutableArray<Card> board, params ReadOnlySpan<Card> known)
    {
        var seen = new bool[Card.DeckSize];
        foreach (var card in board)
        {
            seen[card.Code] = true;
        }

        foreach (var card in known)
        {
            seen[card.Code] = true;
        }

        var pool = new List<Card>(Card.DeckSize);
        for (var code = 0; code < Card.DeckSize; code++)
        {
            if (!seen[code])
            {
                pool.Add(new Card(code));
            }
        }

        return [.. pool];
    }

    // A draw of the deck left, without putting back: the front of the pool holds what this deal has drawn.
    private static Card Next(Card[] pool, ref int drawn, IShuffleSource random)
    {
        var chosen = drawn + random.NextBelow(pool.Length - drawn);
        (pool[drawn], pool[chosen]) = (pool[chosen], pool[drawn]);
        return pool[drawn++];
    }

    // The board's five in the first places, the hole in the last two.
    private static HandValue ValueOf(Card[] cards, Hole hole)
    {
        cards[Deal.BoardSize] = hole.First;
        cards[Deal.BoardSize + 1] = hole.Second;
        return HandEvaluator.Evaluate(cards);
    }
}

/// <summary>
/// How strong a hole looks, as a share of all holes it is ahead of — 0 the weakest, 1 the strongest. Before the flop the Chen count
/// of a player's rule of thumb, ranked over the 1,326 holes; on a board, the hand it makes now, ranked by the rules over the holes
/// still possible. What the expert weighs a seat's bets by (<see cref="ExpertBrain"/>) and the super-expert a person's hand.
/// </summary>
public static class HoleStrength
{
    private static readonly double[] PreflopTable = BuildPreflop();

    /// <summary>The hole's place among all holes before any card of the board is seen.</summary>
    public static double Preflop(Hole hole) => PreflopTable[PreflopKey(hole)];

    /// <summary>Every possible hole's place on a board of three cards or more, by <see cref="OnBoard.Of"/>.</summary>
    public static OnBoard ReadBoard(ImmutableArray<Card> board, params ReadOnlySpan<Card> known)
    {
        if (board.Length < HandEvaluator.HandSize - Deal.HoleSize)
        {
            throw new ArgumentException("A hand is made from the flop on.", nameof(board));
        }

        var pool = PokerOdds.Unseen(board, known);
        var cards = new Card[board.Length + Deal.HoleSize];
        board.CopyTo(cards);
        var values = new List<(int Key, HandValue Value)>(pool.Length * pool.Length / 2);
        for (var a = 0; a < pool.Length; a++)
        {
            for (var b = a + 1; b < pool.Length; b++)
            {
                cards[board.Length] = pool[a];
                cards[board.Length + 1] = pool[b];
                values.Add((Key(pool[a], pool[b]), HandEvaluator.Evaluate(cards)));
            }
        }

        values.Sort((x, y) => x.Value.CompareTo(y.Value));
        var places = new double[Card.DeckSize * Card.DeckSize];
        for (var from = 0; from < values.Count;)
        {
            var to = from;
            while (to < values.Count && values[to].Value == values[from].Value)
            {
                to++;
            }

            // Ties sit in the middle of what they tie with.
            var place = (from + ((to - from - 1) / 2.0)) / Math.Max(1, values.Count - 1);
            for (var i = from; i < to; i++)
            {
                places[values[i].Key] = place;
            }

            from = to;
        }

        return new OnBoard(places);
    }

    /// <summary>The holes' places on one board.</summary>
    public sealed class OnBoard
    {
        private readonly double[] _places;

        internal OnBoard(double[] places) => _places = places;

        /// <summary>The hole's place; 0 for a hole the reader knows cannot be there.</summary>
        public double Of(Hole hole) => _places[Key(hole.First, hole.Second)];
    }

    private static int Key(Card a, Card b) => a.Code < b.Code ? (a.Code * Card.DeckSize) + b.Code : (b.Code * Card.DeckSize) + a.Code;

    // Two ranks and suited or not: 169 kinds of hole, in a table of 2 × 15 × 15.
    private static int PreflopKey(Hole hole)
    {
        var high = Math.Max(hole.First.Rank, hole.Second.Rank);
        var low = Math.Min(hole.First.Rank, hole.Second.Rank);
        return (hole.First.Suit == hole.Second.Suit ? 225 : 0) + (high * 15) + low;
    }

    private static double[] BuildPreflop()
    {
        var holes = new List<Hole>(1_326);
        for (var a = 0; a < Card.DeckSize; a++)
        {
            for (var b = a + 1; b < Card.DeckSize; b++)
            {
                holes.Add(new Hole(new Card(a), new Card(b)));
            }
        }

        var ordered = holes.Select(hole => (Hole: hole, Count: ChenCount(hole))).OrderBy(entry => entry.Count).ToList();
        var table = new double[450];
        for (var from = 0; from < ordered.Count;)
        {
            var to = from;
            while (to < ordered.Count && ordered[to].Count == ordered[from].Count)
            {
                to++;
            }

            var place = (from + ((to - from - 1) / 2.0)) / (ordered.Count - 1);
            for (var i = from; i < to; i++)
            {
                table[PreflopKey(ordered[i].Hole)] = place;
            }

            from = to;
        }

        return table;
    }

    // The Chen count, doubled to stay whole: the high card, a pair doubled, suited +2, a gap off, connected low cards +1.
    private static int ChenCount(Hole hole)
    {
        var high = Math.Max(hole.First.Rank, hole.Second.Rank);
        var low = Math.Min(hole.First.Rank, hole.Second.Rank);
        var count = high switch
        {
            Card.AceRank => 20,
            13 => 16,
            12 => 14,
            11 => 12,
            _ => high,
        };
        if (high == low)
        {
            // A pair is never below 5 — 10 doubled — and the fives count 6.
            return Math.Max(count * 2, 10) + (high == 5 ? 2 : 0);
        }

        var gap = high - low - 1;
        count += hole.First.Suit == hole.Second.Suit ? 4 : 0;
        count -= gap switch
        {
            0 => 0,
            1 => 2,
            2 => 4,
            3 => 8,
            _ => 10,
        };
        count += gap <= 1 && high < 12 ? 2 : 0;
        return count;
    }
}
