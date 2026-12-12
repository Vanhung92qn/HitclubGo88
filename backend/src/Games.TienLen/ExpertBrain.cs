using System.Collections.Immutable;
using Games.TienLen.LightBombs;

namespace Games.TienLen;

/// <summary>
/// The expert, "Cao thủ" (docs/THIET-KE-BOT-GAME-BAI.md §5.0–5.1): the baseline's move weighed against the few others worth
/// weighing, each by the money it comes to — the round played out to its end by the baseline at every seat, over many deals
/// of the cards the seat has not seen (to each other player as many as it holds), and paid by the REAL settlement: twos and
/// bombs left in hand ("thối"), a seat that never played ("cóng"), chops, the three of spades. It knows exactly what its
/// seat knows (<see cref="SeatMemory"/>); its budget is a count — deals × moves — never a clock, so it stays a pure
/// function of the memory and the source. The baseline's move wins every tie, and a move that goes out now is played at once.
/// </summary>
/// <remarks>
/// The other players' past plays are not read for what they hold ("he passed on a nine, so…"): every deal of the unseen
/// cards is equally likely. Chops made before the decision are left out of the played-out rounds — each is its own bill,
/// owed whatever happens next (<see cref="CardCountSettlement"/>), so it moves every move's worth alike. A seat back in a round
/// (a resume) does not know who played the cards on the table: the trick cannot be played out, and the baseline decides.
/// </remarks>
public sealed class ExpertBrain : ISeatBrain
{
    /// <summary>How many deals of the unseen cards a decision weighs.</summary>
    public const int DefaultDeals = 16;

    /// <summary>The most moves a decision weighs, the baseline's among them.</summary>
    public const int DefaultMoves = 6;

    // The settlement is in stakes: one stake values every move as any other would.
    private const long Stake = 1;

    // The rounds played out are priced as LightBombs prices them, whatever table the seat plays at: SeatMemory does not
    // carry the table's rules yet. A table of another variant needs them handed to its brains first
    // (docs/cong/SO-LUAT-NHOM-A.md §7). The instant wins are no part of it: a round played out is already dealt.
    private static readonly TienLenRules PlayedOutRules = LightBombsRules.OtherRounds;

    // A round played out is over long before this; one that is not is a fault of the rules or of the baseline.
    private const int MostMoves = 400;

    private static readonly BaselineBrain Baseline = new();

    private readonly int _deals;
    private readonly int _moves;

    public ExpertBrain(int deals = DefaultDeals, int moves = DefaultMoves)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(deals, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(moves, 2);
        (_deals, _moves) = (deals, moves);
    }

    public Move Decide(SeatMemory memory, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(random);
        var baseline = Baseline.Decide(memory, random);
        if ((!baseline.IsPass && baseline.Cards.Count == memory.Hand.Count)
            || (memory.OnTable is not null && !memory.Opponents.Any(opponent => opponent.PlayerId == memory.OnTableBy)))
        {
            return baseline;
        }

        var moves = Candidates(memory, baseline);
        if (moves.Count < 2)
        {
            return baseline;
        }

        var worth = new long[moves.Count];
        for (var deal = 0; deal < _deals; deal++)
        {
            var hands = DealUnseen(memory, random);
            for (var at = 0; at < moves.Count; at++)
            {
                worth[at] += PlayOut(memory, hands, moves[at], random);
            }
        }

        var best = 0;
        for (var at = 1; at < moves.Count; at++)
        {
            if (worth[at] > worth[best])
            {
                best = at;
            }
        }

        return moves[best];
    }

    /// <summary>The moves weighed: the baseline's, a pass when the seat follows, then the plays that leave the fewest turns — the weakest first.</summary>
    private List<Move> Candidates(SeatMemory memory, Move baseline)
    {
        var moves = new List<Move>(_moves) { baseline };
        if (memory.OnTable is not null && !baseline.IsPass)
        {
            moves.Add(Move.Pass);
        }

        var hand = new HandAnalysis(memory.Hand);
        foreach (var play in hand.Legal(memory.OnTable).OrderBy(play => hand.TurnsAfter(play.Cards)).ThenBy(play => play.Top).ThenByDescending(play => play.Length))
        {
            if (moves.Count >= _moves)
            {
                break;
            }

            var move = Move.Play(play.Cards);
            if (!moves.Contains(move))
            {
                moves.Add(move);
            }
        }

        return moves;
    }

    /// <summary>One deal of the cards the seat has not seen: to each other player, in the memory's order, as many as it holds.</summary>
    private static CardSet[] DealUnseen(SeatMemory memory, IShuffleSource random)
    {
        var unseen = memory.Unseen.ToArray();
        var needed = memory.Opponents.Sum(opponent => opponent.CardsLeft);
        if (needed > unseen.Length)
        {
            throw new ArgumentException($"The other players hold {needed} cards, but only {unseen.Length} are unseen.", nameof(memory));
        }

        for (var i = 0; i < needed; i++)
        {
            var j = i + random.NextBelow(unseen.Length - i);
            (unseen[i], unseen[j]) = (unseen[j], unseen[i]);
        }

        var hands = new CardSet[memory.Opponents.Length];
        var from = 0;
        for (var at = 0; at < hands.Length; at++)
        {
            var count = memory.Opponents[at].CardsLeft;
            hands[at] = CardSet.Of(unseen.AsSpan(from, count));
            from += count;
        }

        return hands;
    }

    /// <summary>
    /// What <paramref name="move"/> comes to for the seat in one deal: the round from now, the seat as seat 0 and the others
    /// as 1, 2… in the order of play (the rules play by ascending seat), played out by the baseline and settled.
    /// </summary>
    private static long PlayOut(SeatMemory memory, CardSet[] hands, Move move, IShuffleSource random)
    {
        var opponents = memory.Opponents;
        var seats = ImmutableArray.CreateBuilder<SeatState>(opponents.Length + 1);
        seats.Add(new SeatState(0, memory.Hand, HasPassed: false));
        int? onTableSeat = null;
        var hasPlayed = new bool[opponents.Length + 1];
        hasPlayed[0] = memory.HasPlayed;
        for (var at = 0; at < opponents.Length; at++)
        {
            seats.Add(new SeatState(at + 1, hands[at], opponents[at].HasPassed));
            hasPlayed[at + 1] = opponents[at].CardsLeft < Deal.HandSize;
            if (opponents[at].PlayerId == memory.OnTableBy)
            {
                onTableSeat = at + 1;
            }
        }

        // Whether the play on the table was a chop changes who is paid for a chain, never what a seat pays; and every chop
        // is paid to its chopper under the rules this plays out by. So the play out need not know.
        var state = new RoundState(
            PlayedOutRules, seats.MoveToImmutable(), 0, memory.OnTable, memory.OnTable is null ? null : onTableSeat, onTableIsAChop: false, [], null);
        var played = memory.Played;
        var next = move;
        for (var moves = 0; ; moves++)
        {
            var seat = state.TurnSeat!.Value;
            var result = Round.Apply(state, seat, next);
            if (!result.Accepted)
            {
                throw new InvalidOperationException($"A played-out move the rules refuse ({result.Refusal}): {next.Cards} by seat {seat}.");
            }

            if (!next.IsPass)
            {
                played = played.Union(next.Cards);
                hasPlayed[seat] = true;
            }

            state = result.State;
            if (state.Outcome is { } outcome)
            {
                foreach (var settled in CardCountSettlement.Settle(outcome, Stake, rakeBasisPoints: 0).Seats)
                {
                    if (settled.Seat == 0)
                    {
                        return settled.Net;
                    }
                }

                throw new InvalidOperationException("The settlement has no line for the deciding seat.");
            }

            if (moves >= MostMoves)
            {
                throw new InvalidOperationException("A played-out round that does not end.");
            }

            var turn = state.TurnSeat!.Value;
            next = Baseline.Decide(MemoryOf(state, turn, hasPlayed[turn], played), random);
        }
    }

    /// <summary>What a seat of a played-out round knows, built as the game host's reader builds it: its hand, the cards played, each other player's count and pass.</summary>
    private static SeatMemory MemoryOf(RoundState state, int seat, bool hasPlayed, CardSet played)
    {
        var index = 0;
        while (state.Seats[index].Seat != seat)
        {
            index++;
        }

        var opponents = ImmutableArray.CreateBuilder<Opponent>(state.Seats.Length - 1);
        for (var step = 1; step < state.Seats.Length; step++)
        {
            var other = state.Seats[(index + step) % state.Seats.Length];
            opponents.Add(new Opponent(other.Seat, other.Hand.Count, other.HasPassed));
        }

        return new SeatMemory(state.Seats[index].Hand, hasPlayed, opponents.MoveToImmutable(), state.OnTable, state.OnTableSeat, played);
    }
}
