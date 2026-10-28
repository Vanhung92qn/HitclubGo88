using System.Collections.Immutable;

namespace Games.Lieng;

/// <summary>
/// Another seat of the round as one seat knows it: what it had on the table at the deal, what it has put in, whether it
/// folded, and the cards it turned face up — never the others.
/// </summary>
public readonly record struct Opponent(long PlayerId, long Chips, long Bet, bool Folded, ImmutableArray<Card> Shown);

/// <summary>
/// What ONE seat knows of the round it plays, and nothing wider (CLAUDE.md rule 17): its own three cards, and what the whole
/// table has seen — every seat's chips at the deal and bet, who folded, the cards shown, the table's bet. A bot decides from
/// this alone; the game host builds it from the frames the seat receives, the frames a client reads.
/// </summary>
/// <param name="Chips">What the seat had on the table at the deal: the most it can lose in the round.</param>
/// <param name="Bet">What it has put in so far, the ante included.</param>
/// <param name="Stake">The table's stake: the ante and the least raise.</param>
/// <param name="MaxBet">The table's bet: what a seat has to have put in to stay in without raising.</param>
/// <param name="Opponents">Every other seat dealt in.</param>
/// <param name="Raises">How many times this seat has raised in the round.</param>
public sealed record SeatMemory(Hand Hand, long Chips, long Bet, long Stake, long MaxBet, ImmutableArray<Opponent> Opponents, int Raises)
{
    /// <summary>What a call puts in now: up to the table's bet, or all the seat has left.</summary>
    public long ToCall => Math.Max(0, Math.Min(MaxBet, Chips) - Bet);

    /// <summary>Everything put in so far, by every seat.</summary>
    public long Pot => Bet + Opponents.Sum(opponent => opponent.Bet);

    /// <summary>
    /// The raises the seat may make now, by what everybody can see — the rules' own reckoning (<see cref="Round.RaiseRange"/>):
    /// above the call, up to what the seat has after it, cut to what the richest other seat still in could answer; the
    /// least the stake, or the most when that is lower. Null when it may raise nothing.
    /// </summary>
    public RaiseRange? RaiseRange
    {
        get
        {
            var afterCall = Chips - MaxBet;
            var answerable = Opponents.Where(opponent => !opponent.Folded).Select(opponent => opponent.Chips - MaxBet).DefaultIfEmpty(0).Max();
            var most = Math.Min(afterCall, answerable);
            return most <= 0 ? null : new RaiseRange(Math.Min(Stake, most), most);
        }
    }
}

/// <summary>A bot's way of betting at Liêng: from what its seat knows, its move when it is to act. Pure; every random choice from <paramref name="random"/>.</summary>
public interface ISeatBrain
{
    Move Decide(SeatMemory memory, IShuffleSource random);
}

/// <summary>
/// How often a hand wins (docs/THIET-KE-BOT-GAME-BAI.md §5.4): the cards nobody has shown dealt to the seats still in, again
/// and again — each with the cards it showed and the rest drawn — and the hand compared with all of them by the rules
/// (<see cref="Hand.Compare"/>). A hand that beats every one of them wins the pot.
/// </summary>
public static class LiengOdds
{
    public static double WinChance(Hand hand, IReadOnlyList<Opponent> opponents, int deals, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(hand);
        ArgumentNullException.ThrowIfNull(opponents);
        ArgumentNullException.ThrowIfNull(random);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(deals);
        var still = opponents.Where(opponent => !opponent.Folded).ToArray();
        if (still.Length == 0)
        {
            return 1;
        }

        var seen = hand.Cards.Concat(opponents.SelectMany(opponent => opponent.Shown)).Select(card => card.Code).ToHashSet();
        var pool = Enumerable.Range(0, Card.DeckSize).Where(code => !seen.Contains(code)).Select(code => new Card(code)).ToArray();
        var wins = 0;
        for (var deal = 0; deal < deals; deal++)
        {
            var drawn = 0;
            var beaten = true;
            foreach (var opponent in still)
            {
                var cards = new Card[Hand.Size];
                var at = 0;
                foreach (var shown in opponent.Shown)
                {
                    cards[at++] = shown;
                }

                for (; at < Hand.Size; at++)
                {
                    var chosen = drawn + random.NextBelow(pool.Length - drawn);
                    (pool[drawn], pool[chosen]) = (pool[chosen], pool[drawn]);
                    cards[at] = pool[drawn++];
                }

                if (Hand.Compare(hand, new Hand(cards)) < 0)
                {
                    beaten = false;
                    break;
                }
            }

            wins += beaten ? 1 : 0;
        }

        return wins / (double)deals;
    }
}
