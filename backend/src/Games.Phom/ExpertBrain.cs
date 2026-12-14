using System.Collections.Immutable;

namespace Games.Phom;

/// <summary>
/// The expert, "Cao thủ" (docs/THIET-KE-BOT-GAME-BAI.md §5.0, §5.5): the two choices a Phỏm player makes every turn — eat the
/// discard or draw, and which card to throw — weighed by the money they come to: the round played out to its end by the
/// baseline at every seat, over many deals of the cards the seat has not seen (to each other seat as many as it holds — a
/// hand that lays the cards it ate, is no dry win while it has not moved, and could have eaten none of the discards it let
/// lie; the rest the stock, in a random order), and paid by the REAL settlement — points left, "móm", "ù", the seat that
/// covers the table, every eat. Another move is played only when it comes clearly above the baseline's
/// (<see cref="DefaultMargin"/>). It knows what its seat knows: its own cards and the table as every seat
/// sees it (<see cref="SeenTable"/>). Declaring, laying and sending stay the baseline's: the rules' own moves. The baseline's
/// move wins every tie; a seat that does not know the whole table (a resume), or whose count of it does not add up to the
/// deck, leaves the move to the baseline.
/// </summary>
public sealed class ExpertBrain : ISeatBrain
{
    /// <summary>How many deals of the unseen cards a decision weighs: a round of Phỏm swings far, and few deals guess wide.</summary>
    public const int DefaultDeals = 32;

    /// <summary>The most moves a decision weighs, the baseline's among them.</summary>
    public const int DefaultMoves = 6;

    /// <summary>
    /// How far, in stakes a deal, another move must come above the baseline's to be played. Measured (2026-10-29, 600 rounds a
    /// size): no margin played noise and lost at two seats; half a stake kept the baseline's throw unless another is clearly better.
    /// </summary>
    public const double DefaultMargin = 0.5;

    // The settlement is in stakes: one stake values every move as any other would.
    private const long Stake = 1;

    // A round played out is over long before this; one that is not is a fault of the rules or of the baseline.
    private const int MostMoves = 400;

    // Draws of one seat's hand before a deal is given up: the hand must lay the cards the seat ate, and be no dry win while
    // the seat has not moved — it would have declared it.
    private const int Attempts = 64;

    private static readonly BaselineBrain Baseline = new();

    private readonly PhomRuleSet _rules;
    private readonly int _deals;
    private readonly int _moves;
    private readonly double _margin;

    /// <param name="rules">The rules of the seat's game: the rounds it plays out are played and paid under them.</param>
    /// <param name="margin">What another move must come to above the baseline's, in stakes a deal, to be played instead.</param>
    public ExpertBrain(PhomRuleSet rules, int deals = DefaultDeals, int moves = DefaultMoves, double margin = DefaultMargin)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentOutOfRangeException.ThrowIfLessThan(deals, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(moves, 2);
        ArgumentOutOfRangeException.ThrowIfNegative(margin);
        (_rules, _deals, _moves, _margin) = (rules, deals, moves, margin);
    }

    public Move Decide(SeatMemory memory, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(random);
        var baseline = Baseline.Decide(memory, random);
        if (memory.Table is not { } table || baseline.Kind is not (MoveKind.Draw or MoveKind.Eat or MoveKind.Discard) || Unseen(memory, table) is not { } pool)
        {
            return baseline;
        }

        // The moves the rules take now: whether one is allowed hangs on the seat's own cards, the same in every deal.
        if (Rebuild(_rules, memory, table, pool, random) is not { } first)
        {
            return baseline;
        }

        var moves = Candidates(memory, baseline).FindAll(move => Round.Check(first, 0, move) is null);
        if (moves.Count < 2 || moves[0] != baseline)
        {
            return baseline;
        }

        var worth = new long[moves.Count];
        var deals = 0;
        for (var deal = 0; deal < _deals; deal++)
        {
            if ((deal == 0 ? first : Rebuild(_rules, memory, table, pool, random)) is not { } state)
            {
                continue;
            }

            deals++;
            for (var at = 0; at < moves.Count; at++)
            {
                worth[at] += PlayOut(state, moves[at], random);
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

        return best != 0 && worth[best] - worth[0] > _margin * deals ? moves[best] : baseline;
    }

    /// <summary>
    /// The moves weighed: the baseline's first; then, to take, the other way of taking; to throw, the other cards it may throw —
    /// those out of every meld first, the costliest first.
    /// </summary>
    private List<Move> Candidates(SeatMemory memory, Move baseline)
    {
        var moves = new List<Move>(_moves) { baseline };
        if (baseline.Kind == MoveKind.Eat)
        {
            moves.Add(Move.Draw);
            return moves;
        }

        if (baseline.Kind == MoveKind.Draw)
        {
            return moves;
        }

        var throwable = memory.HasLaid ? memory.Hand : BaselineBrain.Throwable(memory);
        var deadwood = Melds.Best(memory.Hand, memory.Eaten)?.Deadwood ?? CardSet.Empty;
        foreach (var card in throwable.OrderByDescending(card => deadwood.Contains(card)).ThenByDescending(card => card.Points).ThenByDescending(card => card.Code))
        {
            if (moves.Count >= _moves)
            {
                break;
            }

            var move = Move.Discard(card);
            if (!moves.Contains(move))
            {
                moves.Add(move);
            }
        }

        return moves;
    }

    /// <summary>
    /// The cards nobody has shown — in the other seats' hands beside the cards they ate, in the stock, and at a table of fewer
    /// than four never dealt (a round deals thirteen cards a seat, the stock included) — when the table's counts add up to them
    /// exactly; null when they do not: the seat lost track of a move.
    /// </summary>
    internal static CardSet? Unseen(SeatMemory memory, SeenTable table)
    {
        var count = table.Seats.Length;
        if (count < Deal.MinimumPlayers || count > Deal.MaximumPlayers || table.Seats[0].Cards != memory.Hand.Count)
        {
            return null;
        }

        var shown = memory.Hand;
        var hidden = table.Stock;
        for (var at = 0; at < table.Seats.Length; at++)
        {
            var seat = table.Seats[at];
            foreach (var discard in seat.Discards)
            {
                if (shown.Contains(discard))
                {
                    return null;
                }

                shown = shown.With(discard);
            }

            if (at > 0)
            {
                if (shown.Overlaps(seat.Eaten) || seat.Eaten.Count > seat.Cards)
                {
                    return null;
                }

                shown = shown.Union(seat.Eaten);
                hidden += seat.Cards - seat.Eaten.Count;
            }
        }

        foreach (var laid in table.Melds)
        {
            if (shown.Overlaps(laid.Meld.Cards))
            {
                return null;
            }

            shown = shown.Union(laid.Meld.Cards);
        }

        var pool = CardSet.FullDeck.Except(shown);
        var neverDealt = Card.DeckSize - ((Deal.HandSize * count) + 1 + Deal.StockSize(count));
        return pool.Count == hidden + neverDealt ? pool : null;
    }

    /// <summary>
    /// One deal of the round as it may be now: the seat's own cards; each other seat's drawn from the unseen ones, so that its
    /// hand lays the cards it ate and is no dry win while it has not moved; then the stock; the rest never dealt. Null when a
    /// seat's hand could not be drawn so.
    /// </summary>
    private static RoundState? Rebuild(PhomRuleSet rules, SeatMemory memory, SeenTable table, CardSet pool, IShuffleSource random)
    {
        var cards = pool.ToArray();
        var free = cards.Length;
        var hands = new CardSet[table.Seats.Length];
        for (var at = 1; at < table.Seats.Length; at++)
        {
            var seat = table.Seats[at];
            var need = seat.Cards - seat.Eaten.Count;
            var drawn = false;
            for (var attempt = 0; attempt < Attempts && !drawn; attempt++)
            {
                // The seat's cards, chosen anew at each attempt into the end of the free ones: [free - need, free).
                for (var i = 0; i < need; i++)
                {
                    var j = random.NextBelow(free - i);
                    (cards[j], cards[free - 1 - i]) = (cards[free - 1 - i], cards[j]);
                }

                var hand = seat.Eaten.Union(CardSet.Of(cards.AsSpan(free - need, need)));
                drawn = (seat.Eaten.IsEmpty || Melds.CanLayEaten(hand, seat.Eaten)) && (seat.HasActed || !Melds.IsDryWin(hand))
                    && (seat.LaidOrder is not null || !CouldEatAny(hand, seat.Eaten, table.Seats[at - 1].Discards));
                hands[at] = hand;
            }

            if (!drawn)
            {
                return null;
            }

            free -= need;
        }

        for (var i = 0; i < table.Stock; i++)
        {
            var j = i + random.NextBelow(free - i);
            (cards[i], cards[j]) = (cards[j], cards[i]);
        }

        var seats = ImmutableArray.CreateBuilder<SeatState>(table.Seats.Length);
        seats.Add(new SeatState(0, memory.Hand, memory.Eaten, table.Seats[0].Discards, table.Seats[0].LaidOrder, table.Seats[0].HasActed));
        for (var at = 1; at < table.Seats.Length; at++)
        {
            var seat = table.Seats[at];
            seats.Add(new SeatState(at, hands[at], seat.Eaten, seat.Discards, seat.LaidOrder, seat.HasActed));
        }

        return new RoundState(
            rules, seats.MoveToImmutable(), 0, memory.Step,
 memory.IsLayingTurn, table.LastMove, [.. cards.AsSpan(0, table.Stock)], table.Melds,
            table.LastDiscard, table.Eats, outcome: null, table.Drawn);
    }

    /// <summary>
    /// Whether a hand could have eaten one of <paramref name="passed"/> — the discards still on the table of the seat before
    /// it: each was thrown to it, and it let it lie. A seat that eats whenever it may (the baseline does) held no such hand.
    /// </summary>
    private static bool CouldEatAny(CardSet hand, CardSet eaten, ImmutableArray<Card> passed)
    {
        foreach (var card in passed)
        {
            if (!hand.Contains(card) && Melds.CanLayEaten(hand.With(card), eaten.With(card)))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>What <paramref name="move"/> comes to for the seat (seat 0) in one deal: the round from now, played out by the baseline and settled.</summary>
    private static long PlayOut(RoundState state, Move move, IShuffleSource random)
    {
        var next = move;
        for (var moves = 0; ; moves++)
        {
            var seat = state.TurnSeat!.Value;
            var result = Round.Apply(state, seat, next);
            if (!result.Accepted)
            {
                throw new InvalidOperationException($"A played-out move the rules refuse ({result.Refusal}): {next} by seat {seat}.");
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
            next = Baseline.Decide(MemoryOf(state, turn), random);
        }
    }

    /// <summary>What a seat of a played-out round knows, as the game host's reader builds it for the baseline.</summary>
    private static SeatMemory MemoryOf(RoundState state, int seat)
    {
        var own = state.SeatOf(seat);
        return new SeatMemory(
            own.Hand,
            own.Eaten,
            own.HasLaid,
            own.Discards.Length,
            state.Step,
            state.Step == TurnStep.Take && Round.Check(state, seat, Move.Eat) is null,
            !own.HasActed && Melds.IsDryWin(own.Hand),
            [.. state.Table.Where(meld => meld.Seat != seat)]);
    }
}
