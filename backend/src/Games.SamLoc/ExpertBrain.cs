using System.Collections.Immutable;

namespace Games.SamLoc;

/// <summary>
/// The expert, "Cao thủ" (docs/THIET-KE-BOT-GAME-BAI.md §5.0, §5.2): Tiến Lên's expert turned to Sâm. In a round nobody
/// declared, the baseline's move is weighed against the few others worth weighing, each by the money it comes to — the round
/// played out to its end by the baseline at every seat, over many deals of the cards the seat has not seen (to each other
/// player as many as it holds), and paid by the REAL settlement: a two held ("thối 2"), going out on a two, "cóng", the
/// gatekeeper of "Báo 1", chops. It knows exactly what its seat knows (<see cref="SeatMemory"/>); its budget is a count —
/// deals × moves — never a clock. The baseline's move wins every tie.
/// </summary>
/// <remarks>
/// It declares as the baseline does, and plays a declared round as the baseline does: the declarer leads the plan its odds
/// chose (<see cref="SamOdds"/>), and every other seat beats the declarer the moment it can — the rules end the round there
/// and the declarer pays, so there is nothing to weigh. A move that goes out is played at once; a seat back in a round that
/// does not know who played the cards on the table leaves the move to the baseline. Chops made before the decision are left
/// out of the played-out rounds — each is its own bill, owed whatever happens next — but for the chain the play on the table
/// ends (<see cref="SeatMemory.ChopChain"/>): where a chain is paid to its last chopper, who chops next takes its money.
/// </remarks>
public sealed class ExpertBrain : ISeatBrain
{
    /// <summary>How many deals of the unseen cards a decision weighs.</summary>
    public const int DefaultDeals = 16;

    /// <summary>The most moves a decision weighs, the baseline's among them.</summary>
    public const int DefaultMoves = 6;

    // The settlement is in stakes: one stake values every move as any other would.
    private const long Stake = 1;

    // A round played out is over long before this; one that is not is a fault of the rules or of the baseline.
    private const int MostMoves = 400;

    private readonly SamLocRules _rules;
    private readonly BaselineBrain _baseline;
    private readonly int _deals;
    private readonly int _moves;

    public ExpertBrain(SamLocRules rules, int deals = DefaultDeals, int moves = DefaultMoves)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentOutOfRangeException.ThrowIfLessThan(deals, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(moves, 2);
        (_rules, _baseline, _deals, _moves) = (rules, new BaselineBrain(rules), deals, moves);
    }

    public bool Declares(CardSet hand, int players, IShuffleSource random) => _baseline.Declares(hand, players, random);

    public Move Decide(SeatMemory memory, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(random);
        var baseline = _baseline.Decide(memory, random);
        if (memory.Declared != Declaration.None
            || (!baseline.IsPass && baseline.Cards.Count == memory.Hand.Count)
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

        var hand = new HandAnalysis(memory.Hand, _rules);
        foreach (var play in hand.Legal(memory.OnTable).OrderBy(play => hand.TurnsAfter(play.Cards)).ThenBy(play => play.LowValue).ThenByDescending(play => play.Length))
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
    /// What <paramref name="move"/> comes to for the seat in one deal: the round from now — nobody declared, so every seat
    /// answered "no" — the seat as seat 0 and the others as 1, 2… in the order of play, played out by the baseline and settled.
    /// </summary>
    private long PlayOut(SeatMemory memory, CardSet[] hands, Move move, IShuffleSource random)
    {
        var opponents = memory.Opponents;
        var hasPlayed = new bool[opponents.Length + 1];
        hasPlayed[0] = memory.HasPlayed;
        for (var at = 0; at < opponents.Length; at++)
        {
            hasPlayed[at + 1] = opponents[at].CardsLeft < Deal.HandSize;
        }

        var state = PlayedOutFrom(memory, hands, _rules);
        var played = memory.Played;
        var next = move;
        for (var moves = 0; ; moves++)
        {
            var seat = state.TurnSeat!.Value;
            var result = Round.Apply(state, seat, next);
            if (!result.Accepted)
            {
                throw new InvalidOperationException($"A played-out move the rules refuse ({result.Refusal}): {next} by seat {seat}.");
            }

            if (!next.IsPass)
            {
                played = played.Union(next.Cards);
                hasPlayed[seat] = true;
            }

            state = result.State;
            if (state.Outcome is { } outcome)
            {
                foreach (var settled in Settlement.Settle(outcome, Stake, rakeBasisPoints: 0).Seats)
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
            next = _baseline.Decide(MemoryOf(state, turn, hasPlayed[turn], played), random);
        }
    }

    /// <summary>
    /// The round a decision plays out from, for one deal of the unseen cards: nobody declared, the seat as seat 0 and the others as
    /// 1, 2… in the order of play, the play on the table, and the chops of the chain that play ends — so that a chop of it moves the
    /// chain's money as the round would (<see cref="SamLocRoundState.OnTableIsAChop"/>).
    /// </summary>
    internal static SamLocRoundState PlayedOutFrom(SeatMemory memory, CardSet[] hands, SamLocRules rules)
    {
        var opponents = memory.Opponents;
        var seats = ImmutableArray.CreateBuilder<SeatState>(opponents.Length + 1);
        seats.Add(new SeatState(0, memory.Hand, HasPassed: false, SamAnswer.Declined));
        for (var at = 0; at < opponents.Length; at++)
        {
            seats.Add(new SeatState(at + 1, hands[at], opponents[at].HasPassed, SamAnswer.Declined));
        }

        int SeatOf(long? player)
        {
            if (player is null)
            {
                return 0;
            }

            for (var at = 0; at < opponents.Length; at++)
            {
                if (opponents[at].PlayerId == player)
                {
                    return at + 1;
                }
            }

            throw new ArgumentException($"Player {player} played on the table and is not at it.", nameof(memory));
        }

        int? onTableSeat = memory.OnTable is null ? null
            : SeatOf(memory.OnTableBy ?? throw new ArgumentException("Nobody knows who played on the table: a decision for the baseline.", nameof(memory)));
        var chain = memory.ChopChain.IsDefault ? [] : memory.ChopChain;
        if (!chain.IsEmpty && onTableSeat is null)
        {
            throw new ArgumentException("A chain of chops ends in a play on the table.", nameof(memory));
        }

        var chops = ImmutableArray.CreateBuilder<Chop>(chain.Length);
        for (var i = 0; i < chain.Length; i++)
        {
            var chopper = i + 1 < chain.Length ? SeatOf(chain[i + 1].By) : onTableSeat!.Value;
            var price = rules.ChopPriceInCards(chain[i].Play) ?? throw new ArgumentException($"Nothing chops {chain[i].Play.Cards}.", nameof(memory));
            chops.Add(new Chop(chopper, SeatOf(chain[i].By), chain[i].Play, price) { ChopsAChop = i > 0 });
        }

        return new SamLocRoundState(
            rules,
            seats.MoveToImmutable(), RoundPhase.Playing, firstSeat: 0, declarerSeat: null, turnSeat: 0, memory.OnTable,
            onTableSeat, gatekeeperAtFault: null, chops.MoveToImmutable(), outcome: null, onTableIsAChop: !chain.IsEmpty);
    }

    /// <summary>What a seat of a played-out round knows, built as the game host's reader builds it: its hand, the cards played, each other player's count and pass.</summary>
    private static SeatMemory MemoryOf(SamLocRoundState state, int seat, bool hasPlayed, CardSet played)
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

        return new SeatMemory(state.Seats[index].Hand, hasPlayed, opponents.MoveToImmutable(), state.OnTable, state.OnTableSeat, played, Declaration.None);
    }
}
