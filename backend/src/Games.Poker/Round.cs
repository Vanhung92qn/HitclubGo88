using System.Collections.Immutable;
using Platform.Core.Ledger;

namespace Games.Poker;

/// <summary>Why a move was refused. A refusal changes nothing; the server answers it with its own words (cmd 1).</summary>
public enum MoveRefusal
{
    /// <summary>The round is over.</summary>
    RoundFinished = 1,

    /// <summary>The seat was not dealt in.</summary>
    NotInRound = 2,

    /// <summary>Nobody can bet any more: the board is turned to the end (<see cref="RoundPhase.RunOut"/>).</summary>
    NoBetting = 3,

    /// <summary>Another seat is to act.</summary>
    NotYourTurn = 4,

    /// <summary>A check while the seat's bet of the street is below the table's: it must call, raise or fold.</summary>
    MustCallOrFold = 5,

    /// <summary>
    /// A raise nobody could answer, with nothing left after the call, or by a seat whose action no full raise reopened since
    /// it acted (<see cref="PokerRoundState.FullBet"/>).
    /// </summary>
    CannotRaise = 6,

    /// <summary>A raise below the least or above the most the seat may raise now (<see cref="Round.RaiseRange"/>).</summary>
    RaiseOutOfRange = 7,

    /// <summary>The seat folded: it plays no more in this round.</summary>
    Folded = 8,
}

/// <summary>
/// What a seat did last: the client's <c>PlayerState</c> (AlonePokerMessageCode.ts:30-37), whose numbers travel as
/// <c>pS</c> — 1 "Úp", 2 "Theo", 3 "Xem", 4 "Tố", 5 "Tất Tay" (AlonePokerFullScreenGameView.ts:650-656).
/// </summary>
public enum SeatAction : byte
{
    None = 0,
    Fold = 1,
    Call = 2,
    Check = 3,
    Raise = 4,
    AllIn = 5,
}

public enum MoveKind : byte
{
    Check = 0,
    Call = 1,
    Raise = 2,
    Fold = 3,
}

/// <summary>A betting move of the seat to act.</summary>
public readonly record struct Move
{
    private Move(MoveKind kind, long extra) => (Kind, Extra) = (kind, extra);

    public static Move Check => new(MoveKind.Check, 0);

    public static Move Call => new(MoveKind.Call, 0);

    public static Move Fold => new(MoveKind.Fold, 0);

    /// <param name="extra">What the raise puts in ABOVE a call: the client's <c>757 {b}</c> (AlonePokerFullScreenGameView.ts:1999; AlonePokerRaisePopup.ts:151-164).</param>
    public static Move Raise(long extra) => new(MoveKind.Raise, extra);

    public MoveKind Kind { get; }

    /// <summary>For a raise: what it puts in above a call. 0 for any other move.</summary>
    public long Extra { get; }

    public override string ToString() => Kind == MoveKind.Raise ? $"Raise {Extra}" : Kind.ToString();
}

/// <summary>The four rounds of betting, and how much of the board each has turned (<see cref="Round.Revealed"/>).</summary>
public enum Street : byte
{
    /// <summary>The blinds are in, the board face down.</summary>
    Preflop = 0,

    /// <summary>Three cards of the board turned.</summary>
    Flop = 1,

    /// <summary>The fourth.</summary>
    Turn = 2,

    /// <summary>The fifth: the last street.</summary>
    River = 3,
}

/// <summary>Where a round stands.</summary>
public enum RoundPhase : byte
{
    /// <summary>A seat is to act (<see cref="PokerRoundState.TurnSeat"/>).</summary>
    Betting = 1,

    /// <summary>
    /// Two seats or more are still in and fewer than two can bet: nobody acts any more; the server turns the board street by
    /// street (<see cref="Round.RunOut"/>), then the hands are shown.
    /// </summary>
    RunOut = 2,

    /// <summary>Over: <see cref="PokerRoundState.Outcome"/> says how.</summary>
    Finished = 3,
}

/// <summary>A seat during a round.</summary>
/// <param name="Chips">What the seat had on the table when the round was dealt: the most it can lose in it.</param>
/// <param name="Committed">What it has put in so far over every street, its blind included.</param>
/// <param name="StreetBet">What it has put in on the current street: the client's <c>cb</c> (docs/HOP-DONG-POKER.md §4.2).</param>
/// <param name="ActedAt">
/// The table's bet of the street when the seat last acted on it, null while it has not. A seat may raise only when it has
/// not acted on the street or a FULL raise has lifted the table's bet above where it acted (<see cref="PokerRoundState.FullBet"/>).
/// </param>
public readonly record struct SeatState(int Seat, Hole Hole, long Chips, long Committed, long StreetBet, bool Folded, SeatAction Action, long? ActedAt)
{
    /// <summary>What it still has on the table: the client's <c>m</c> during the round.</summary>
    public long Remaining => Chips - Committed;

    /// <summary>Every chip it had is in: it acts no more and stays in for what it put in.</summary>
    public bool IsAllIn => !Folded && Remaining == 0;

    /// <summary>It may still act: in, and with chips left.</summary>
    public bool CanBet => !Folded && Remaining > 0;

    /// <summary>It has acted on the current street.</summary>
    public bool HasActed => ActedAt is not null;
}

/// <summary>
/// What a round is dealt from: the deal, each seat's chips, the stake (the small blind, the step of a raise), the rake, and
/// the dealer's button. Everything here is decided before a card exists.
/// </summary>
public sealed class RoundSetup
{
    /// <summary>The whole of a rate in basis points: 10,000 = 100 %.</summary>
    public const int BasisPointsWhole = 10_000;

    /// <summary>The big blind in stakes: the client takes 2 × <c>b</c> from the seat it marks "BB" (AlonePokerFullScreenGameView.ts:2090).</summary>
    public const int BigBlindStakes = 2;

    /// <param name="chips">Every seat of the deal, and none else, with what it has on the table: at least 1.</param>
    /// <param name="stake">The table's stake (<c>b</c>): the small blind, and the least raise.</param>
    /// <param name="rakeBasisPoints">The rake on what a pot's winners take from the others, 0 to 10,000.</param>
    /// <param name="button">The dealer's button (<see cref="Deal.ChooseButton"/>).</param>
    public RoundSetup(Deal deal, IReadOnlyDictionary<int, long> chips, long stake, int rakeBasisPoints, int button)
    {
        ArgumentNullException.ThrowIfNull(deal);
        ArgumentNullException.ThrowIfNull(chips);
        if (stake < 1 || stake > MoneyLimits.MaxAbsoluteAmount / BigBlindStakes)
        {
            throw new ArgumentOutOfRangeException(nameof(stake), stake, "A stake is at least 1, and its big blind at most 2^53 - 1.");
        }

        if (rakeBasisPoints is < 0 or > BasisPointsWhole)
        {
            throw new ArgumentOutOfRangeException(nameof(rakeBasisPoints), rakeBasisPoints, "A rake is 0 to 10,000 basis points.");
        }

        if (chips.Count != deal.Holes.Length)
        {
            throw new ArgumentException("Chips are given for every seat of the deal and for none else.", nameof(chips));
        }

        var builder = ImmutableSortedDictionary.CreateBuilder<int, long>();
        foreach (var (seat, _) in deal.Holes)
        {
            if (!chips.TryGetValue(seat, out var amount))
            {
                throw new ArgumentException($"Seat {seat} of the deal has no chips.", nameof(chips));
            }

            if (amount < 1 || amount > MoneyLimits.MaxAbsoluteAmount)
            {
                throw new ArgumentException($"Seat {seat} has {amount} chips: a seat dealt in has at least 1 and at most 2^53 - 1.", nameof(chips));
            }

            builder.Add(seat, amount);
        }

        if (!builder.ContainsKey(button))
        {
            throw new ArgumentException($"Seat {button} has the button but was not dealt in.", nameof(button));
        }

        Deal = deal;
        Chips = builder.ToImmutable();
        Stake = stake;
        RakeBasisPoints = rakeBasisPoints;
        Button = button;

        // Two seats: the button is the small blind (R5).
        var seats = deal.Holes;
        var buttonAt = Round.IndexOf(seats, button);
        var smallAt = seats.Length == Deal.MinimumPlayers ? buttonAt : (buttonAt + 1) % seats.Length;
        SmallBlindSeat = seats[smallAt].Seat;
        BigBlindSeat = seats[(smallAt + 1) % seats.Length].Seat;
    }

    public Deal Deal { get; }

    /// <summary>By ascending seat.</summary>
    public ImmutableSortedDictionary<int, long> Chips { get; }

    /// <summary>The small blind and the step of a raise.</summary>
    public long Stake { get; }

    public long BigBlind => Stake * BigBlindStakes;

    public int RakeBasisPoints { get; }

    public int Button { get; }

    public int SmallBlindSeat { get; }

    public int BigBlindSeat { get; }
}

/// <summary>
/// A round at one moment. Immutable: a move gives a new state. It holds EVERY card — the holes and the whole board — and
/// never leaves the server whole. A seat may see its own hole, the board its streets have turned, and of the others what
/// they bet (<see cref="Round.ViewOf"/>); the holes of the seats still in at a showdown become public in
/// <see cref="Outcome"/>, and those of the seats that folded never do.
/// </summary>
public sealed class PokerRoundState
{
    internal PokerRoundState(RoundSetup setup, ImmutableArray<SeatState> seats, Street street, RoundPhase phase, int? turnSeat, long maxBet, long fullBet, RoundOutcome? outcome)
    {
        Setup = setup;
        Seats = seats;
        Street = street;
        Phase = phase;
        TurnSeat = turnSeat;
        MaxBet = maxBet;
        FullBet = fullBet;
        Outcome = outcome;
    }

    public RoundSetup Setup { get; }

    /// <summary>By ascending seat, which is the order of play.</summary>
    public ImmutableArray<SeatState> Seats { get; }

    public Street Street { get; }

    public RoundPhase Phase { get; }

    /// <summary>The seat to act; null while the board runs out and once the round is over.</summary>
    public int? TurnSeat { get; }

    /// <summary>The highest bet of the street: what a seat must reach to stay in — the client's <c>mb</c>. Before the flop it is the full big blind, short or not.</summary>
    public long MaxBet { get; }

    /// <summary>
    /// The table's bet of the street as the last FULL raise left it (a raise of the stake or more, R10), or as the street
    /// opened: the big blind before the flop, 0 after. An all-in that raises by less moves <see cref="MaxBet"/> only.
    /// </summary>
    public long FullBet { get; }

    /// <summary>Set once the round is over.</summary>
    public RoundOutcome? Outcome { get; }

    public bool IsFinished => Outcome is not null;

    /// <summary>The cards of the board its streets have turned: none before the flop, then 3, 4, 5.</summary>
    public ImmutableArray<Card> Board => Setup.Deal.Board[..Round.Revealed(Street)];

    public SeatState SeatOf(int seat)
    {
        foreach (var state in Seats)
        {
            if (state.Seat == seat)
            {
                return state;
            }
        }

        throw new ArgumentException($"Seat {seat} is not in the round.", nameof(seat));
    }
}

/// <summary>
/// What a step made happen, for the server to tell the table. One event is one thing to narrate; the notes say who may be
/// told what. Only the rules raise one: an event that exists says what a step of a round did.
/// </summary>
public abstract record RoundEvent;

/// <summary>
/// The holes are dealt and the blinds are in. PRIVATE: each hole goes to its own seat only (the client's <c>750 {cs}</c> is
/// built per recipient); the others learn the button, the blinds and who acts first, and nothing of the board.
/// </summary>
/// <param name="TurnSeat">The seat that acts first; null when nobody can (the blinds put everybody, or all but one, all in) and the board runs out.</param>
public sealed record RoundDealt : RoundEvent
{
    internal RoundDealt(ImmutableArray<SeatHole> holes, int button, int smallBlindSeat, int bigBlindSeat, long maxBet, int? turnSeat) =>
        (Holes, Button, SmallBlindSeat, BigBlindSeat, MaxBet, TurnSeat) = (holes, button, smallBlindSeat, bigBlindSeat, maxBet, turnSeat);

    public ImmutableArray<SeatHole> Holes { get; }

    public int Button { get; }

    public int SmallBlindSeat { get; }

    public int BigBlindSeat { get; }

    public long MaxBet { get; }

    public int? TurnSeat { get; }
}

/// <summary>A seat acted and its street goes on with <see cref="NextSeat"/>. Public.</summary>
public sealed record SeatActed : RoundEvent
{
    internal SeatActed(LastMove move, long maxBet, int nextSeat) => (Move, MaxBet, NextSeat) = (move, maxBet, nextSeat);

    public LastMove Move { get; }

    public long MaxBet { get; }

    public int NextSeat { get; }
}

/// <summary>
/// A street began: its cards of the board are turned, the bets of the streets before are gathered into the pots, and
/// <see cref="TurnSeat"/> acts — or nobody does, and the board runs out. Public: the cards of <see cref="Board"/> are no
/// longer hidden from anyone.
/// </summary>
/// <param name="Closing">The move that closed the street before; null for a street the run-out turns.</param>
/// <param name="Board">Every card of the board turned so far, this street's included.</param>
/// <param name="Pots">What each pot holds, main pot first: everything put in before this street (<see cref="Settlement.PotAmounts"/>).</param>
public sealed record StreetDealt : RoundEvent
{
    internal StreetDealt(LastMove? closing, Street street, ImmutableArray<Card> board, ImmutableArray<long> pots, int? turnSeat) =>
        (Closing, Street, Board, Pots, TurnSeat) = (closing, street, board, pots, turnSeat);

    public LastMove? Closing { get; }

    public Street Street { get; }

    public ImmutableArray<Card> Board { get; }

    public ImmutableArray<long> Pots { get; }

    public int? TurnSeat { get; }
}

/// <summary>The round is over. Public: the outcome holds only what everybody may see.</summary>
public sealed record RoundFinished : RoundEvent
{
    internal RoundFinished(RoundOutcome outcome) => Outcome = outcome;

    public RoundOutcome Outcome { get; }
}

/// <summary>A move made, as the table is told of it: who did what, what the seat has in on the street and has left.</summary>
/// <param name="ByMachine">The server made it for a seat whose time ran out (<see cref="Round.TimeoutMove"/>).</param>
public readonly record struct LastMove(int Seat, SeatAction Action, long StreetBet, long Remaining, bool ByMachine);

/// <summary>A new round and what to tell the table: <see cref="RoundDealt"/>.</summary>
public sealed record RoundStart(PokerRoundState State, ImmutableArray<RoundEvent> Events);

/// <summary>A step taken (<see cref="Refusal"/> null: the new state and its events) or refused (the same state, no event).</summary>
public sealed record MoveResult(PokerRoundState State, MoveRefusal? Refusal, ImmutableArray<RoundEvent> Events)
{
    public bool Accepted => Refusal is null;
}

/// <summary>The least and the most a seat may raise now, both above what calling puts in.</summary>
public readonly record struct RaiseRange(long Least, long Most);

/// <summary>
/// A round of No-Limit Texas Hold'em as a pure state machine — the owner's decisions of 2026-10-28 (docs/THIET-KE-POKER.md §3):
/// <list type="bullet">
/// <item>the seat after the button puts in the small blind (the stake), the next the big blind (two stakes) — the button
///   itself is the small blind when two play — each all its chips when it has fewer; two cards face down to every seat;</item>
/// <item>four streets: before the flop the seat after the big blind acts first, and the big blind may still raise when
///   the others only called; then three cards of the board, one, one, the first seat still in after the button acting
///   first; "Xem" (check), "Theo" (call), "Tố" (raise), "Úp" (fold), all its chips ("Tất tay") when a call or a raise takes them;</item>
/// <item>a raise puts in the stake or more above the call (R9, as the client's slider offers), and at most what the richest
///   other seat still in could answer (R8); a raise of less — only an all-in — does not reopen the raising to the seats
///   that acted (R10);</item>
/// <item>a street ends when every seat that can bet has acted and has the table's bet; a seat left alone takes everything;
///   when fewer than two can bet the board runs out; after the river the hands are shown, and each pot goes to the best
///   hands among the seats that put in up to it, split when they tie (<see cref="Settlement"/>).</item>
/// </list>
/// Clocks, readiness, seats coming and going are not rules: the server keeps them, turns the board of a run-out
/// (<see cref="RunOut"/>) and plays <see cref="TimeoutMove"/> for a seat whose time ran out.
/// </summary>
public static class Round
{
    /// <summary>The cards of the board a street has turned: 0, 3, 4, 5.</summary>
    public static int Revealed(Street street) => street switch
    {
        Street.Preflop => 0,
        Street.Flop => 3,
        Street.Turn => 4,
        _ => Deal.BoardSize,
    };

    public static RoundStart Start(RoundSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ImmutableArray<SeatState> seats =
        [
            .. setup.Deal.Holes.Select(h =>
            {
                var chips = setup.Chips[h.Seat];
                var blind = h.Seat == setup.BigBlindSeat ? setup.BigBlind : h.Seat == setup.SmallBlindSeat ? setup.Stake : 0;
                var posted = Math.Min(blind, chips);
                return new SeatState(h.Seat, h.Hole, chips, posted, posted, Folded: false, SeatAction.None, ActedAt: null);
            }),
        ];

        // The table's bet is the full big blind even when the big blind could post less (the client counts it so:
        // AlonePokerFullScreenGameView.ts:1017).
        var maxBet = setup.BigBlind;
        var turn = NextToAct(seats, IndexOf(seats, setup.BigBlindSeat), maxBet);
        var state = new PokerRoundState(setup, seats, Street.Preflop, turn is null ? RoundPhase.RunOut : RoundPhase.Betting, turn, maxBet, fullBet: maxBet, outcome: null);
        return new RoundStart(state, [new RoundDealt(setup.Deal.Holes, setup.Button, setup.SmallBlindSeat, setup.BigBlindSeat, maxBet, turn)]);
    }

    /// <summary>Why the move cannot be made now, or null when it can.</summary>
    public static MoveRefusal? Check(PokerRoundState state, int seat, Move move)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (CheckTurn(state, seat) is { } notNow)
        {
            return notNow;
        }

        var acting = state.SeatOf(seat);
        if (move.Kind == MoveKind.Check && acting.StreetBet < state.MaxBet)
        {
            return MoveRefusal.MustCallOrFold;
        }

        if (move.Kind == MoveKind.Raise)
        {
            if (RaiseRangeOf(state, acting) is not { } range)
            {
                return MoveRefusal.CannotRaise;
            }

            if (move.Extra < range.Least || move.Extra > range.Most)
            {
                return MoveRefusal.RaiseOutOfRange;
            }
        }

        return null;
    }

    /// <summary>
    /// Makes the move of the seat to act, or refuses it and changes nothing. A call with nothing to call is a check (the
    /// client's "Theo tất" sends a call or a check by its own count of the bets, AlonePokerFullScreenGameView.ts:891). A
    /// move that closes a street turns the next one in the same step.
    /// </summary>
    public static MoveResult Apply(PokerRoundState state, int seat, Move move, bool byMachine = false)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (Check(state, seat, move) is { } refusal)
        {
            return Refused(state, refusal);
        }

        var index = IndexOf(state.Seats, seat);
        var acting = state.Seats[index];
        var maxBet = state.MaxBet;
        var fullBet = state.FullBet;
        SeatState after;
        switch (move.Kind)
        {
            case MoveKind.Fold:
                after = acting with { Folded = true, Action = SeatAction.Fold, ActedAt = maxBet };
                break;

            case MoveKind.Raise:
                var raisedTo = maxBet + move.Extra;
                var raise = raisedTo - acting.StreetBet;
                after = acting with
                {
                    Committed = acting.Committed + raise,
                    StreetBet = raisedTo,
                    Action = raise == acting.Remaining ? SeatAction.AllIn : SeatAction.Raise,
                    ActedAt = raisedTo,
                };
                if (move.Extra >= state.Setup.Stake)
                {
                    fullBet = raisedTo;
                }

                maxBet = raisedTo;
                break;

            case MoveKind.Call when acting.StreetBet < maxBet:
                var call = Math.Min(maxBet - acting.StreetBet, acting.Remaining);
                after = acting with
                {
                    Committed = acting.Committed + call,
                    StreetBet = acting.StreetBet + call,
                    Action = call == acting.Remaining ? SeatAction.AllIn : SeatAction.Call,
                    ActedAt = maxBet,
                };
                break;

            default:
                after = acting with { Action = SeatAction.Check, ActedAt = maxBet };
                break;
        }

        var seats = state.Seats.SetItem(index, after);
        var made = new LastMove(seat, after.Action, after.StreetBet, after.Remaining, byMachine);
        if (seats.Count(s => !s.Folded) == 1)
        {
            var alone = Finish(state.Setup, seats, state.Street, maxBet, fullBet, made);
            return new MoveResult(alone, Refusal: null, [new RoundFinished(alone.Outcome!)]);
        }

        if (NextToAct(seats, index, maxBet) is { } next)
        {
            return new MoveResult(
                new PokerRoundState(state.Setup, seats, state.Street, RoundPhase.Betting, next, maxBet, fullBet, outcome: null),
                Refusal: null,
                [new SeatActed(made, maxBet, next)]);
        }

        return NextStreet(state.Setup, seats, state.Street, maxBet, fullBet, made);
    }

    /// <summary>
    /// Turns the next street of a board that runs out (<see cref="RoundPhase.RunOut"/>: nobody can bet any more) — or,
    /// after the river, shows the hands and ends the round. The server calls it on a clock of the whole table, so that
    /// each street is seen (docs/THIET-KE-POKER.md §3 R19).
    /// </summary>
    public static MoveResult RunOut(PokerRoundState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Phase != RoundPhase.RunOut)
        {
            throw new InvalidOperationException("Only a board nobody bets on any more runs out.");
        }

        return NextStreet(state.Setup, state.Seats, state.Street, state.MaxBet, state.FullBet, closing: null);
    }

    /// <summary>
    /// The move the server makes for the seat to act when its time has run out (docs/THIET-KE-POKER.md §3 R12): a check when
    /// it has the table's bet, a fold otherwise.
    /// </summary>
    public static Move TimeoutMove(PokerRoundState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.TurnSeat is not { } seat)
        {
            throw new InvalidOperationException("No seat is to act.");
        }

        return state.SeatOf(seat).StreetBet == state.MaxBet ? Move.Check : Move.Fold;
    }

    /// <summary>The raises the seat may make now, or null when it may make none (not its turn, nothing to raise against, its raising closed).</summary>
    public static RaiseRange? RaiseRange(PokerRoundState state, int seat)
    {
        ArgumentNullException.ThrowIfNull(state);
        return CheckTurn(state, seat) is null ? RaiseRangeOf(state, state.SeatOf(seat)) : null;
    }

    /// <summary>What each pot holds now, main pot first: the bets of the streets before the current one (the current street's are in front of the seats).</summary>
    public static ImmutableArray<long> Pots(PokerRoundState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return Settlement.PotAmounts(state.Seats.Select(s => (s.Committed - s.StreetBet, s.Folded)));
    }

    /// <summary>
    /// What <paramref name="seat"/> may see of the round now: its own hole, the board its streets have turned, and of the
    /// other seats what the whole table knows — their bets and their last action. The one way a hole leaves a
    /// <see cref="PokerRoundState"/> while its round is played. Only for a seat of the round.
    /// </summary>
    public static RoundView ViewOf(PokerRoundState state, int seat)
    {
        ArgumentNullException.ThrowIfNull(state);
        var index = IndexOf(state.Seats, seat);
        if (index < 0)
        {
            throw new ArgumentException($"Seat {seat} is not in the round.", nameof(seat));
        }

        var own = state.Seats[index];
        ImmutableArray<OtherSeat> others = [.. state.Seats.Where(s => s.Seat != seat).Select(s => new OtherSeat(s.Seat, s.Chips, s.Committed, s.StreetBet, s.Folded, s.Action))];
        return new RoundView(own, others, state);
    }

    internal static int IndexOf(ImmutableArray<SeatHole> seats, int seat)
    {
        for (var i = 0; i < seats.Length; i++)
        {
            if (seats[i].Seat == seat)
            {
                return i;
            }
        }

        return -1;
    }

    // A street closed (closing: its last move) or a run-out turns the next: the bets are gathered, the next cards of the
    // board turned, and the first seat after the button that can bet acts — unless fewer than two can, and the board runs
    // out. After the river: the showdown.
    private static MoveResult NextStreet(RoundSetup setup, ImmutableArray<SeatState> seats, Street street, long maxBet, long fullBet, LastMove? closing)
    {
        if (street == Street.River)
        {
            var shown = Finish(setup, seats, street, maxBet, fullBet, closing);
            return new MoveResult(shown, Refusal: null, [new RoundFinished(shown.Outcome!)]);
        }

        var next = street + 1;
        ImmutableArray<SeatState> gathered =
        [
            .. seats.Select(s => s with { StreetBet = 0, ActedAt = null, Action = s.Folded || s.IsAllIn ? s.Action : SeatAction.None }),
        ];
        var turn = gathered.Count(s => s.CanBet) >= 2 ? NextToAct(gathered, IndexOf(gathered, setup.Button), maxBet: 0) : null;
        var state = new PokerRoundState(setup, gathered, next, turn is null ? RoundPhase.RunOut : RoundPhase.Betting, turn, maxBet: 0, fullBet: 0, outcome: null);
        return new MoveResult(state, Refusal: null, [new StreetDealt(closing, next, state.Board, Pots(state), turn)]);
    }

    private static MoveRefusal? CheckTurn(PokerRoundState state, int seat)
    {
        if (state.IsFinished)
        {
            return MoveRefusal.RoundFinished;
        }

        var index = IndexOf(state.Seats, seat);
        if (index < 0)
        {
            return MoveRefusal.NotInRound;
        }

        if (state.Seats[index].Folded)
        {
            return MoveRefusal.Folded;
        }

        if (state.Phase == RoundPhase.RunOut)
        {
            return MoveRefusal.NoBetting;
        }

        return state.TurnSeat == seat ? null : MoveRefusal.NotYourTurn;
    }

    // The client offers what it computes in setBetsListView (AlonePokerRaisePopup.ts:151-164): above the call, up to what
    // the seat has after it — cut to what the richest other seat still in could answer — in steps of the stake, the most
    // included (:82-101). The least is the stake, or the most when that is lower (R9). A seat whose raising no full raise
    // reopened since it acted raises nothing (R10).
    private static RaiseRange? RaiseRangeOf(PokerRoundState state, SeatState acting)
    {
        if (acting.ActedAt is { } actedAt && actedAt >= state.FullBet)
        {
            return null;
        }

        var afterCall = acting.Remaining - (state.MaxBet - acting.StreetBet);
        var answerable = state.Seats.Where(s => s.Seat != acting.Seat && !s.Folded).Select(s => s.Remaining - (state.MaxBet - s.StreetBet)).DefaultIfEmpty(0).Max();
        var most = Math.Min(afterCall, answerable);
        return most <= 0 ? null : new RaiseRange(Math.Min(state.Setup.Stake, most), most);
    }

    // A seat must act when it can, and either is below the table's bet — as every other seat is after a raise — or has
    // not acted on the street yet; unless it is the only seat left that can: with the table's bet and nobody to bet
    // against, there is nothing for it to do.
    private static bool NeedsToAct(ImmutableArray<SeatState> seats, int index, long maxBet)
    {
        var seat = seats[index];
        if (!seat.CanBet)
        {
            return false;
        }

        if (seat.StreetBet < maxBet)
        {
            return true;
        }

        return !seat.HasActed && seats.Count(s => s.CanBet) >= 2;
    }

    // The next seat, ascending and around, that must act; null when nobody must.
    private static int? NextToAct(ImmutableArray<SeatState> seats, int from, long maxBet)
    {
        for (var step = 1; step <= seats.Length; step++)
        {
            var candidate = (from + step) % seats.Length;
            if (NeedsToAct(seats, candidate, maxBet))
            {
                return seats[candidate].Seat;
            }
        }

        return null;
    }

    private static PokerRoundState Finish(RoundSetup setup, ImmutableArray<SeatState> seats, Street street, long maxBet, long fullBet, LastMove? lastMove)
    {
        var outcome = Settlement.Settle(setup, seats, setup.Deal.Board[..Revealed(street)], lastMove);
        return new PokerRoundState(setup, seats, street, RoundPhase.Finished, turnSeat: null, maxBet, fullBet, outcome);
    }

    private static int IndexOf(ImmutableArray<SeatState> seats, int seat)
    {
        for (var i = 0; i < seats.Length; i++)
        {
            if (seats[i].Seat == seat)
            {
                return i;
            }
        }

        return -1;
    }

    private static MoveResult Refused(PokerRoundState state, MoveRefusal refusal) => new(state, refusal, []);
}
