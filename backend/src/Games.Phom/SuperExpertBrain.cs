using System.Collections.Immutable;

namespace Games.Phom;

/// <summary>What the bots at a table want of one round (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F).</summary>
public enum RoundIntent
{
    /// <summary>Take the round from the people at the table.</summary>
    Win = 1,

    /// <summary>"Nhả": let a person win it, as cheaply as can be and with moves a player would make.</summary>
    Give = 2,
}

/// <summary>Another seat of a round as the super-expert sees it: its cards, and whether a person plays them.</summary>
public readonly record struct SeenHand(CardSet Hand, bool IsPerson);

/// <summary>
/// "Siêu cao thủ", the one brain of the seated bots (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F; a sandbox feature the owner asked
/// for: docs/TINH-NANG-CHO-PHEP.md). It reads every hand, so only the order of the stock is left to chance: the two choices a Phỏm
/// player makes every turn — eat the discard or draw, and which card to throw — are weighed over many orders of the stock, the
/// round played out to its end by the baseline at every seat, and paid by the REAL settlement: points left, "móm", "ù", the seat
/// that covers the table, every eat. Where a person sits the bots are one side: a card thrown to a bot pays the house, a card a person
/// could eat is not thrown. Told to give the round, the bots play the rest of it as players who have stopped trying — no eat, no
/// "ù", the lowest cards thrown — and each move is the one that lets a person win and leaves the bots the least to pay. Declaring a
/// dry win, laying and sending stay the rules' own. It knows nothing of the stock but its size. A seat that does not know
/// the whole table (a resume), or whose count of it does not add up to the deck, plays as the baseline does.
/// </summary>
public sealed class SuperExpertBrain
{
    /// <summary>How many orders of the stock a decision weighs: the hands are known, so few guess narrowly.</summary>
    public const int DefaultDeals = 16;

    /// <summary>The most moves a decision weighs, the baseline's among them.</summary>
    public const int DefaultMoves = 8;

    /// <summary>How far, in stakes a deal, another move must come above the baseline's to be played: noise leaves the natural move alone.</summary>
    public const double DefaultMargin = 0.25;

    /// <summary>What a person's win is worth to bots told to give the round, in stakes: more than any bills.</summary>
    internal const long GiveWorth = 1_000;

    // The settlement is in stakes: one stake values every move as any other would.
    private const long Stake = 1;

    // A round played out is over long before this; one that is not is a fault of the rules or of the baseline.
    private const int MostMoves = 400;

    private static readonly BaselineBrain Baseline = new();

    private readonly PhomRuleSet _rules;
    private readonly int _deals;
    private readonly int _moves;
    private readonly double _margin;

    /// <param name="rules">The rules of the seat's game: the rounds it plays out are played and paid under them.</param>
    public SuperExpertBrain(PhomRuleSet rules, int deals = DefaultDeals, int moves = DefaultMoves, double margin = DefaultMargin)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentOutOfRangeException.ThrowIfLessThan(deals, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(moves, 2);
        ArgumentOutOfRangeException.ThrowIfNegative(margin);
        (_rules, _deals, _moves, _margin) = (rules, deals, moves, margin);
    }

    /// <summary>The move of the seat <paramref name="memory"/> belongs to, seeing the other seats' cards: <paramref name="others"/>[i] is the seat i + 1 of <see cref="SeatMemory.Table"/>.</summary>
    public Move Decide(SeatMemory memory, ImmutableArray<SeenHand> others, RoundIntent intent, IShuffleSource random)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(random);
        var baseline = Baseline.Decide(memory, random);
        if (memory.Table is not { } table || others.Length != table.Seats.Length - 1 || StockPool(memory, table, others) is not { } pool)
        {
            return baseline;
        }

        // No person left to play for or against: the baseline's own move, cheaply.
        var people = others.Any(other => other.IsPerson);
        var giving = intent == RoundIntent.Give && people;
        var first = Rebuild(_rules, memory, table, others, pool, random);
        var natural = giving ? Taken(first, 0, GivingMove(memory, baseline), baseline) : baseline;
        if (natural.Kind is not (MoveKind.Draw or MoveKind.Eat or MoveKind.Discard))
        {
            return natural;
        }

        var moves = Candidates(memory, natural, others, giving).FindAll(move => Round.Check(first, 0, move) is null);
        if (moves.Count < 2 || moves[0] != natural)
        {
            return natural;
        }

        var worth = new long[moves.Count];
        for (var deal = 0; deal < _deals; deal++)
        {
            var state = deal == 0 ? first : Rebuild(_rules, memory, table, others, pool, random);
            for (var at = 0; at < moves.Count; at++)
            {
                worth[at] += PlayOut(state, moves[at], others, giving, random);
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

        return best != 0 && worth[best] - worth[0] > _margin * _deals ? moves[best] : natural;
    }

    // A move the rules take now, or what the seat would have done anyway.
    private static Move Taken(RoundState state, int seat, Move move, Move otherwise) => Round.Check(state, seat, move) is null ? move : otherwise;

    // What a bot told to give the round does when nothing is weighed: draws rather than eats, does not declare a win it could,
    // lays what the round's rules ask of it, throws its lowest card, so that its points stay high and its melds few.
    private static Move GivingMove(SeatMemory memory, Move baseline)
    {
        switch (baseline.Kind)
        {
            case MoveKind.Eat:
                return Move.Draw;
            case MoveKind.Declare when !memory.MayDeclareDry:
                // A win it could declare goes unsaid: what it would have done but for that, its laying turn's melds first.
                if (memory.IsLayingTurn && Melds.Best(memory.Hand, memory.Eaten) is { Melds.IsEmpty: false } melds)
                {
                    return Move.Lay(melds.Melded);
                }

                var throwable = memory.HasLaid ? memory.Hand : BaselineBrain.Throwable(memory);
                return throwable.IsEmpty ? baseline : Move.Discard(throwable.Lowest);
            case MoveKind.Discard:
                var free = memory.HasLaid ? memory.Hand : BaselineBrain.Throwable(memory);
                return free.IsEmpty ? baseline : Move.Discard(free.Lowest);
            default:
                return baseline;
        }
    }

    /// <summary>
    /// The moves weighed: the natural one first; then, to take, the other way of taking; to throw, the other cards it may throw —
    /// playing to win, those no person could use first, the costliest first; giving, those a person could eat first.
    /// </summary>
    private List<Move> Candidates(SeatMemory memory, Move natural, ImmutableArray<SeenHand> others, bool giving)
    {
        var moves = new List<Move>(_moves) { natural };
        if (natural.Kind == MoveKind.Eat)
        {
            moves.Add(Move.Draw);
            return moves;
        }

        if (natural.Kind == MoveKind.Draw)
        {
            if (memory.MayEat)
            {
                moves.Add(Move.Eat);
            }

            return moves;
        }

        var throwable = memory.HasLaid ? memory.Hand : BaselineBrain.Throwable(memory);
        var deadwood = Melds.Best(memory.Hand, memory.Eaten)?.Deadwood ?? CardSet.Empty;
        var next = others[0];
        var ordered = giving
            ? throwable.OrderByDescending(card => CouldEat(next.Hand, card)).ThenBy(card => card.Points).ThenBy(card => card.Code)
            : throwable.OrderBy(card => next.IsPerson && CouldEat(next.Hand, card)).ThenByDescending(card => deadwood.Contains(card)).ThenByDescending(card => card.Points).ThenByDescending(card => card.Code);
        foreach (var card in ordered)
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

    // A seat could eat the card: with it, its hand holds a meld the card is in.
    private static bool CouldEat(CardSet hand, Card card) => !hand.Contains(card) && Melds.CanLayEaten(hand.With(card), CardSet.Of(card));

    /// <summary>
    /// The cards that may lie in the stock — those nobody has shown and no hand holds — when the hands and the table's counts add up
    /// to the deck; null when they do not: the truth, or the seat's own reading, is not of this moment.
    /// </summary>
    private static CardSet? StockPool(SeatMemory memory, SeenTable table, ImmutableArray<SeenHand> others)
    {
        if (ExpertBrain.Unseen(memory, table) is not { } unseen)
        {
            return null;
        }

        var pool = unseen;
        for (var at = 0; at < others.Length; at++)
        {
            var seat = table.Seats[at + 1];
            var hidden = others[at].Hand.Except(seat.Eaten);
            if (others[at].Hand.Count != seat.Cards || !others[at].Hand.ContainsAll(seat.Eaten) || !pool.ContainsAll(hidden))
            {
                return null;
            }

            pool = pool.Except(hidden);
        }

        return pool.Count < table.Stock ? null : pool;
    }

    /// <summary>The round as it is now, every hand as it is, one order of the stock drawn; the seats numbered from this one.</summary>
    private static RoundState Rebuild(PhomRuleSet rules, SeatMemory memory, SeenTable table, ImmutableArray<SeenHand> others, CardSet pool, IShuffleSource random)
    {
        var cards = pool.ToArray();
        for (var i = 0; i < table.Stock; i++)
        {
            var j = i + random.NextBelow(cards.Length - i);
            (cards[i], cards[j]) = (cards[j], cards[i]);
        }

        var seats = ImmutableArray.CreateBuilder<SeatState>(table.Seats.Length);
        seats.Add(new SeatState(0, memory.Hand, memory.Eaten, table.Seats[0].Discards, table.Seats[0].LaidOrder, table.Seats[0].HasActed));
        for (var at = 1; at < table.Seats.Length; at++)
        {
            var seat = table.Seats[at];
            seats.Add(new SeatState(at, others[at - 1].Hand, seat.Eaten, seat.Discards, seat.LaidOrder, seat.HasActed));
        }

        return new RoundState(
            rules, seats.MoveToImmutable(), 0, memory.Step,
 memory.IsLayingTurn, table.LastMove, [.. cards.AsSpan(0, table.Stock)], table.Melds,
            table.LastDiscard, table.Eats, outcome: null, table.Drawn);
    }

    /// <summary>What <paramref name="move"/> comes to for the bots' side in one order of the stock: the round from now, played out and settled.</summary>
    private static long PlayOut(RoundState state, Move move, ImmutableArray<SeenHand> others, bool giving, IShuffleSource random)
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
                return ValueOf(outcome, others, giving);
            }

            if (moves >= MostMoves)
            {
                throw new InvalidOperationException("A played-out round that does not end.");
            }

            var turn = state.TurnSeat!.Value;
            var memory = MemoryOf(state, turn);
            var played = Baseline.Decide(memory, random);
            next = giving && (turn == 0 || !others[turn - 1].IsPerson) ? Taken(state, turn, GivingMove(memory, played), played) : played;
        }
    }

    // What the end of a round is worth to the bots' side: the people's money, or, where no person sits, the seat's own; and told
    // to give the round, a person's win above any bills.
    private static long ValueOf(RoundOutcome outcome, ImmutableArray<SeenHand> others, bool giving)
    {
        var people = others.Any(other => other.IsPerson);
        long value = 0;
        foreach (var settled in Settlement.Settle(outcome, Stake, rakeBasisPoints: 0).Seats)
        {
            if (!people)
            {
                value += settled.Seat == 0 ? settled.Net : 0;
            }
            else if (settled.Seat > 0 && others[settled.Seat - 1].IsPerson)
            {
                value -= settled.Net;
            }
        }

        if (!giving)
        {
            return value;
        }

        var personWon = outcome.WinnerSeat > 0 && others[outcome.WinnerSeat - 1].IsPerson;
        return personWon ? value + GiveWorth : value - GiveWorth;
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
