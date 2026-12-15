using System.Collections.Immutable;

namespace Games.XiTo;

/// <summary>
/// Another seat of the round as one seat knows it: what it has left and has in the street, whether it folded, its cards face
/// up — never its hole card, never a card of a later street — and how many times it raised a street's bet.
/// </summary>
/// <param name="Remaining">Its chips left on the table: <c>m</c>.</param>
/// <param name="StreetBet">What it has put in in the street being played: <c>cb</c>.</param>
/// <param name="Raises">Its moves this round that put a street's bet up: every seat sees them.</param>
public readonly record struct Opponent(long PlayerId, long Remaining, long StreetBet, bool Folded, ImmutableArray<Card> UpCards, int Raises = 0);

/// <summary>
/// What ONE seat knows of the round on its turn: its hole card and its cards face up, and what the whole table has seen. The
/// game host builds it from the frames the seat receives, the frames a client reads (docs/THIET-KE-BOT-GAME-BAI.md §5.7).
/// </summary>
/// <param name="UpCards">Its cards face up, one a street: how many there are is the street.</param>
/// <param name="Remaining">Its chips left on the table.</param>
/// <param name="StreetBet">What it has put in in the street being played.</param>
/// <param name="Stake">The table's stake: the ante and the least raise.</param>
/// <param name="MaxBet">The street's bet.</param>
/// <param name="Pot">Everything put in so far, by every seat, those that folded too.</param>
/// <param name="Opponents">Every other seat dealt in.</param>
/// <param name="Raises">How many times this seat has raised in the round.</param>
/// <param name="Rules">The version the table plays: the cap on a raise is its (<see cref="XiToRuleSet.MostRaiseStakes"/>).</param>
public sealed record SeatMemory(Card Hole, ImmutableArray<Card> UpCards, long Remaining, long StreetBet, long Stake, long MaxBet, long Pot, ImmutableArray<Opponent> Opponents, int Raises, XiToRuleSet Rules)
{
    /// <summary>The street being played, 1 to 4.</summary>
    public int Street => UpCards.Length;

    /// <summary>What a call puts in now: up to the street's bet, or all the seat has left.</summary>
    public long ToCall => Math.Max(0, Math.Min(MaxBet - StreetBet, Remaining));

    /// <summary>
    /// The raises the seat may make now, by what everybody can see — the rules' own reckoning (<see cref="Round.RaiseRange"/>):
    /// above the call, up to what the seat has after it, cut to what the richest other seat still in could answer; up to the
    /// version's cap (<see cref="XiToRuleSet.MostRaiseStakes"/>), or everything anybody could answer. Null when it may raise
    /// nothing.
    /// </summary>
    public RaiseRange? RaiseRange
    {
        get
        {
            var answerable = Opponents.Where(opponent => !opponent.Folded).Select(opponent => opponent.Remaining - (MaxBet - opponent.StreetBet)).DefaultIfEmpty(0).Max();
            var allIn = Math.Min(Remaining - (MaxBet - StreetBet), answerable);
            if (allIn <= 0)
            {
                return null;
            }

            var most = Rules.MostRaiseStakes is { } cap ? Math.Min(Stake * cap, allIn) : allIn;
            return new RaiseRange(Math.Min(Stake, allIn), most, allIn);
        }
    }
}

/// <summary>A bot's way of playing Xì Tố from what its seat knows. Pure; every random choice from the source it is given.</summary>
public interface ISeatBrain
{
    /// <summary>Which of its two first cards the seat turns face up.</summary>
    Card Reveal(Card first, Card second, IShuffleSource random);

    /// <summary>Its move when it is to act.</summary>
    Move Decide(SeatMemory memory, IShuffleSource random);
}

/// <summary>
/// How often each seat wins (docs/THIET-KE-BOT-GAME-BAI.md §5.7): the cards nobody has seen are dealt out again and again — to
/// each seat what its five still lack — and the hands compared by the rules' own key. Two hands of one deck never tie.
/// </summary>
public static class XiToOdds
{
    /// <summary>Each seat's share of the deals it wins, in the order given.</summary>
    /// <param name="seats">The cards known of each seat still in, up to five.</param>
    /// <param name="elsewhere">The other cards known to be out of the deck: those of the seats that folded.</param>
    /// <param name="deals">The deals to measure over; when every hand is complete one is all it takes.</param>
    public static double[] Chances(IReadOnlyList<ImmutableArray<Card>> seats, IEnumerable<Card> elsewhere, int deals, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(seats);
        ArgumentNullException.ThrowIfNull(elsewhere);
        ArgumentNullException.ThrowIfNull(random);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(deals);
        var seen = new bool[Card.DeckSize];
        foreach (var card in seats.SelectMany(cards => cards).Concat(elsewhere))
        {
            seen[HandKeys.Place(card)] = true;
        }

        var pool = new int[Card.DeckSize];
        var left = 0;
        for (var place = 0; place < Card.DeckSize; place++)
        {
            if (!seen[place])
            {
                pool[left++] = place;
            }
        }

        var wins = new int[seats.Count];
        var rounds = seats.All(cards => cards.Length == Hand.Size) ? 1 : deals;
        Span<int> places = stackalloc int[Hand.Size];
        for (var deal = 0; deal < rounds; deal++)
        {
            var drawn = 0;
            var best = 0;
            var bestKey = long.MinValue;
            for (var seat = 0; seat < seats.Count; seat++)
            {
                var known = seats[seat];
                for (var at = 0; at < Hand.Size; at++)
                {
                    if (at < known.Length)
                    {
                        places[at] = HandKeys.Place(known[at]);
                    }
                    else
                    {
                        var chosen = drawn + random.NextBelow(left - drawn);
                        (pool[drawn], pool[chosen]) = (pool[chosen], pool[drawn]);
                        places[at] = pool[drawn++];
                    }
                }

                var key = HandKeys.KeyOf(places);
                if (key > bestKey)
                {
                    (best, bestKey) = (seat, key);
                }
            }

            wins[best]++;
        }

        return [.. wins.Select(won => won / (double)rounds)];
    }

    /// <summary>How often the seat of <paramref name="memory"/> wins, by what it can see: every hole card it does not know is one more card to deal.</summary>
    public static double ChanceOf(SeatMemory memory, int deals, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ImmutableArray<Card> mine = [memory.Hole, .. memory.UpCards];
        return Chances(
            [mine, .. memory.Opponents.Where(opponent => !opponent.Folded).Select(opponent => opponent.UpCards)],
            memory.Opponents.Where(opponent => opponent.Folded).SelectMany(opponent => opponent.UpCards),
            deals,
            random)[0];
    }
}
