using System.Collections.Immutable;
using Platform.Core.Ledger;

namespace Games.Lieng;

/// <summary>Why a move was refused. A refusal changes nothing; the server answers it with its own words (cmd 1).</summary>
public enum MoveRefusal
{
    /// <summary>The round is over.</summary>
    RoundFinished = 1,

    /// <summary>The seat was not dealt in.</summary>
    NotInRound = 2,

    /// <summary>The cards are being looked at ("nặn bài"): nobody bets yet.</summary>
    BettingNotOpen = 3,

    /// <summary>Another seat is to act.</summary>
    NotYourTurn = 4,

    /// <summary>A check while the seat's bet is below the table's: it must call, raise or fold.</summary>
    MustCallOrFold = 5,

    /// <summary>A raise nobody could answer, or with nothing left after the call.</summary>
    CannotRaise = 6,

    /// <summary>A raise below the least or above the most the seat may raise now (<see cref="Round.RaiseRange"/>).</summary>
    RaiseOutOfRange = 7,

    /// <summary>The seat folded: it shows nothing more.</summary>
    Folded = 8,

    /// <summary>A show of no cards.</summary>
    NoCards = 9,

    /// <summary>A code that is no card (outside 0 to 51).</summary>
    UnknownCard = 10,

    /// <summary>The same card given twice.</summary>
    RepeatedCard = 11,

    /// <summary>A card the seat does not hold.</summary>
    CardNotHeld = 12,

    /// <summary>A card the seat has already shown.</summary>
    AlreadyShown = 13,

    /// <summary>More than <see cref="Round.MostShown"/> cards shown in a round.</summary>
    TooManyShown = 14,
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

    /// <param name="extra">What the raise puts in ABOVE a call: the client's <c>704 {b}</c> (AlonePokerRaisePopup.setBetsListView).</param>
    public static Move Raise(long extra) => new(MoveKind.Raise, extra);

    public MoveKind Kind { get; }

    /// <summary>For a raise: what it puts in above a call. 0 for any other move.</summary>
    public long Extra { get; }

    public override string ToString() => Kind == MoveKind.Raise ? $"Raise {Extra}" : Kind.ToString();
}

/// <summary>Where a round stands.</summary>
public enum RoundPhase : byte
{
    /// <summary>Dealt, the ante in: the players look at their cards ("Bắt đầu nặn bài."). Cards may be shown; nobody bets.</summary>
    Squeeze = 1,

    /// <summary>The seats bet in turn.</summary>
    Betting = 2,

    /// <summary>Over: <see cref="LiengRoundState.Outcome"/> says how.</summary>
    Finished = 3,
}

/// <summary>A seat during a round.</summary>
/// <param name="Chips">What the seat had on the table when the round was dealt: the most it can lose in it.</param>
/// <param name="Bet">What it has put in so far, the ante included: the client's <c>cb</c>.</param>
/// <param name="HasActed">
/// It has acted in the betting round. A raise needs no reset of it: it lifts the table's bet above every other seat's, and a
/// seat below the table's bet must act whatever it did before. A new betting round resets it for every seat
/// (<see cref="LiengRuleSet.BettingRounds"/>).
/// </param>
/// <param name="Shown">The cards it has turned face up for everybody (<c>709</c>), in order: two at the most.</param>
public readonly record struct SeatState(int Seat, Hand Hand, long Chips, long Bet, bool Folded, SeatAction Action, bool HasActed, ImmutableArray<Card> Shown)
{
    /// <summary>What it still has on the table: the client's <c>m</c> during the round.</summary>
    public long Remaining => Chips - Bet;

    /// <summary>Every chip it had is in: it acts no more and stays in for what it put in.</summary>
    public bool IsAllIn => !Folded && Bet == Chips;

    /// <summary>It may still act: in, and with chips left.</summary>
    public bool CanBet => !Folded && Bet < Chips;
}

/// <summary>
/// What a round is dealt from: the version's rules, the deal, each seat's chips, the stake (the ante, and the step of a
/// raise), the rake, and who bets first. Everything here is decided before a card exists.
/// </summary>
public sealed class RoundSetup
{
    /// <summary>The whole of a rate in basis points: 10,000 = 100 %.</summary>
    public const int BasisPointsWhole = 10_000;

    /// <param name="rules">The version the round is played under, to its end (<see cref="LiengVariants"/>).</param>
    /// <param name="chips">Every seat of the deal, and none else, with what it has on the table: at least the stake.</param>
    /// <param name="stake">The table's stake: the ante ("tiền sàn") and the least raise.</param>
    /// <param name="rakeBasisPoints">The rake on what a pot's winner takes from the others, 0 to 10,000.</param>
    /// <param name="firstSeat">The seat that bets first (<see cref="Deal.ChooseFirstSeat"/>).</param>
    public RoundSetup(LiengRuleSet rules, Deal deal, IReadOnlyDictionary<int, long> chips, long stake, int rakeBasisPoints, int firstSeat)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(deal);
        ArgumentNullException.ThrowIfNull(chips);
        if (stake is < 1 or > MoneyLimits.MaxAbsoluteAmount)
        {
            throw new ArgumentOutOfRangeException(nameof(stake), stake, "A stake is at least 1 and at most 2^53 - 1.");
        }

        if (rakeBasisPoints is < 0 or > BasisPointsWhole)
        {
            throw new ArgumentOutOfRangeException(nameof(rakeBasisPoints), rakeBasisPoints, "A rake is 0 to 10,000 basis points.");
        }

        if (chips.Count != deal.Hands.Length)
        {
            throw new ArgumentException("Chips are given for every seat of the deal and for none else.", nameof(chips));
        }

        var builder = ImmutableSortedDictionary.CreateBuilder<int, long>();
        foreach (var (seat, _) in deal.Hands)
        {
            if (!chips.TryGetValue(seat, out var amount))
            {
                throw new ArgumentException($"Seat {seat} of the deal has no chips.", nameof(chips));
            }

            if (amount < stake || amount > MoneyLimits.MaxAbsoluteAmount)
            {
                throw new ArgumentException($"Seat {seat} has {amount} chips: a seat dealt in has at least the ante, {stake}, and at most 2^53 - 1.", nameof(chips));
            }

            builder.Add(seat, amount);
        }

        if (!builder.ContainsKey(firstSeat))
        {
            throw new ArgumentException($"Seat {firstSeat} bets first but was not dealt in.", nameof(firstSeat));
        }

        Rules = rules;
        Deal = deal;
        Chips = builder.ToImmutable();
        Stake = stake;
        RakeBasisPoints = rakeBasisPoints;
        FirstSeat = firstSeat;
    }

    public LiengRuleSet Rules { get; }

    public Deal Deal { get; }

    /// <summary>By ascending seat.</summary>
    public ImmutableSortedDictionary<int, long> Chips { get; }

    public long Stake { get; }

    public int RakeBasisPoints { get; }

    public int FirstSeat { get; }
}

/// <summary>
/// A round at one moment. Immutable: a move gives a new state. It holds EVERY hand — it never leaves the server whole.
/// A seat may see its own hand and of the others what they bet and showed (<see cref="Round.ViewOf"/>); the hands of the
/// seats still in at the end become public in <see cref="Outcome"/>, and those of the seats that folded never do.
/// </summary>
public sealed class LiengRoundState
{
    internal LiengRoundState(RoundSetup setup, ImmutableArray<SeatState> seats, RoundPhase phase, int? turnSeat, long maxBet, int bettingRound, RoundOutcome? outcome)
    {
        Setup = setup;
        Seats = seats;
        Phase = phase;
        TurnSeat = turnSeat;
        MaxBet = maxBet;
        BettingRound = bettingRound;
        Outcome = outcome;
    }

    public RoundSetup Setup { get; }

    /// <summary>By ascending seat, which is the order of play.</summary>
    public ImmutableArray<SeatState> Seats { get; }

    public RoundPhase Phase { get; }

    /// <summary>The seat to act; null in the squeeze and once the round is over.</summary>
    public int? TurnSeat { get; }

    /// <summary>The highest bet of the round so far: what a seat must reach to stay in — the client's <c>mb</c>.</summary>
    public long MaxBet { get; }

    /// <summary>
    /// The betting round being played, from 1 to the version's <see cref="LiengRuleSet.BettingRounds"/>: 1 in the squeeze, the
    /// last one played once the round is over.
    /// </summary>
    public int BettingRound { get; }

    /// <summary>Set once the round is over.</summary>
    public RoundOutcome? Outcome { get; }

    public bool IsFinished => Outcome is not null;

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
/// What a move made happen, for the server to tell the table. One event is one thing to narrate; the notes say who may
/// be told what. Only the rules raise one: an event that exists says what a move of a round did.
/// </summary>
public abstract record RoundEvent;

/// <summary>
/// The cards are dealt and every seat has put the ante in. PRIVATE: each hand goes to its own seat only (the client's
/// <c>700 {cs}</c> is built per recipient); the others learn that the seat holds three cards and nothing else.
/// </summary>
public sealed record RoundDealt : RoundEvent
{
    internal RoundDealt(ImmutableArray<SeatHand> hands, long ante) => (Hands, Ante) = (hands, ante);

    public ImmutableArray<SeatHand> Hands { get; }

    /// <summary>What each seat put in: the stake.</summary>
    public long Ante { get; }
}

/// <summary>The squeeze is over and the betting opens with <see cref="TurnSeat"/> (null: nobody can bet — the round ends at once). Public.</summary>
public sealed record BettingOpened : RoundEvent
{
    internal BettingOpened(int? turnSeat) => TurnSeat = turnSeat;

    public int? TurnSeat { get; }
}

/// <summary>
/// A seat acted and the round goes on with <see cref="NextSeat"/> (the move that ends a round is told by
/// <see cref="RoundFinished"/>). A move that ends a betting round with another to come is told by ONE such event: the move,
/// and the seat that opens the next betting round, whose number <see cref="BettingRound"/> is — no event of its own
/// (docs/cong/SO-LUAT-NHOM-A.md §14.5, T6). Public.
/// </summary>
public sealed record SeatActed : RoundEvent
{
    internal SeatActed(LastMove move, long maxBet, int nextSeat, int bettingRound) =>
        (Move, MaxBet, NextSeat, BettingRound) = (move, maxBet, nextSeat, bettingRound);

    public LastMove Move { get; }

    /// <summary>The table's bet after the move: a new betting round keeps it.</summary>
    public long MaxBet { get; }

    public int NextSeat { get; }

    /// <summary>The betting round <see cref="NextSeat"/> acts in: one more than the move's when the move ended its betting round.</summary>
    public int BettingRound { get; }
}

/// <summary>A seat turned cards face up for everybody ("lật bài"). Public: the cards are no longer hidden from anyone.</summary>
public sealed record CardsShown : RoundEvent
{
    internal CardsShown(int seat, ImmutableArray<Card> cards) => (Seat, Cards) = (seat, cards);

    public int Seat { get; }

    public ImmutableArray<Card> Cards { get; }
}

/// <summary>The round is over. Public: the outcome holds only what everybody may see.</summary>
public sealed record RoundFinished : RoundEvent
{
    internal RoundFinished(RoundOutcome outcome) => Outcome = outcome;

    public RoundOutcome Outcome { get; }
}

/// <summary>A move made, as the table is told of it: who did what, what the seat has in and has left.</summary>
/// <param name="ByMachine">The server made it for a seat whose time ran out (<see cref="Round.TimeoutMove"/>).</param>
public readonly record struct LastMove(int Seat, SeatAction Action, long Bet, long Remaining, bool ByMachine);

/// <summary>A new round and what to tell the table: <see cref="RoundDealt"/>.</summary>
public sealed record RoundStart(LiengRoundState State, ImmutableArray<RoundEvent> Events);

/// <summary>A step taken (<see cref="Refusal"/> null: the new state and its events) or refused (the same state, no event).</summary>
public sealed record MoveResult(LiengRoundState State, MoveRefusal? Refusal, ImmutableArray<RoundEvent> Events)
{
    public bool Accepted => Refusal is null;
}

/// <summary>The least and the most a seat may raise now, both above what calling puts in.</summary>
public readonly record struct RaiseRange(long Least, long Most);

/// <summary>
/// A round of Liêng as a pure state machine — the rule sheet (lc_lieng.png) and the owner's decisions of 2026-10-26
/// (docs/THIET-KE-LIENG.md §3):
/// <list type="bullet">
/// <item>every seat puts the stake in ("tiền sàn") and is dealt three cards; the players look at them (the squeeze);</item>
/// <item>then the seats bet in turn, ascending and around: "Xem" (check) when they have the table's bet, "Theo" (call)
///   up to it, "Tố" (raise) above it, "Úp" (fold) — and all their chips ("Tất tay") when that is what a call or a raise
///   takes;</item>
/// <item>betting rounds, as many as the version has at the most (<see cref="LiengRuleSet.BettingRounds"/>: Sunwin's one,
///   Hitclub's and Go88's three), each raised again as often as the chips allow: one ends when every seat still in that can
///   act has acted in it and has the table's bet; the next opens with the seat that bet first, or the next one after it
///   that can still bet, and every seat acts again; the least raise is the stake, the most what the richest other seat
///   still in could answer;</item>
/// <item>a seat left alone takes everything; otherwise the hands are shown and each pot goes to the best hand among
///   the seats that put in up to it (<see cref="Settlement"/>).</item>
/// </list>
/// Clocks, readiness, seats coming and going are not rules: the server keeps them, opens the betting when the squeeze is
/// over (<see cref="OpenBetting"/>) and plays <see cref="TimeoutMove"/> for a seat whose time ran out.
/// </summary>
public static class Round
{
    /// <summary>A seat shows two of its three cards at the most (AloneLiengFullScreenGameView.ts:733, 760).</summary>
    public const int MostShown = 2;

    public static RoundStart Start(RoundSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ImmutableArray<SeatState> seats =
        [
            .. setup.Deal.Hands.Select(h => new SeatState(h.Seat, h.Hand, setup.Chips[h.Seat], setup.Stake, Folded: false, SeatAction.None, HasActed: false, [])),
        ];
        return new RoundStart(
            new LiengRoundState(setup, seats, RoundPhase.Squeeze, turnSeat: null, setup.Stake, bettingRound: 1, outcome: null),
            [new RoundDealt(setup.Deal.Hands, setup.Stake)]);
    }

    /// <summary>
    /// The squeeze is over: the seat that bets first acts — or the next one after it that can, around the table. When
    /// nobody can bet (every seat but one or none has put all its chips in with the ante) the hands are shown at once.
    /// </summary>
    public static MoveResult OpenBetting(LiengRoundState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Phase != RoundPhase.Squeeze)
        {
            throw new InvalidOperationException("The betting opens once, at the end of the squeeze.");
        }

        var turn = Opener(state.Setup, state.Seats, state.MaxBet);
        if (turn is null)
        {
            var finished = Finish(state, state.Seats, state.MaxBet, lastMove: null);
            return new MoveResult(finished, Refusal: null, [new BettingOpened(null), new RoundFinished(finished.Outcome!)]);
        }

        return new MoveResult(
            new LiengRoundState(state.Setup, state.Seats, RoundPhase.Betting, turn, state.MaxBet, state.BettingRound, outcome: null),
            Refusal: null,
            [new BettingOpened(turn)]);
    }

    /// <summary>Why the move cannot be made now, or null when it can.</summary>
    public static MoveRefusal? Check(LiengRoundState state, int seat, Move move)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (CheckTurn(state, seat) is { } notNow)
        {
            return notNow;
        }

        var acting = state.SeatOf(seat);
        if (move.Kind == MoveKind.Check && acting.Bet < state.MaxBet)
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
    /// client's "Theo tất" sends a call or a check by its own count of the bets, AlonePokerFullScreenGameView.ts:891).
    /// </summary>
    public static MoveResult Apply(LiengRoundState state, int seat, Move move, bool byMachine = false)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (Check(state, seat, move) is { } refusal)
        {
            return Refused(state, refusal);
        }

        var index = IndexOf(state.Seats, seat);
        var acting = state.Seats[index];
        var maxBet = state.MaxBet;
        var seats = state.Seats;
        SeatState after;
        switch (move.Kind)
        {
            case MoveKind.Fold:
                after = acting with { Folded = true, Action = SeatAction.Fold, HasActed = true };
                break;

            case MoveKind.Raise:
                var raised = maxBet + move.Extra;
                after = acting with { Bet = raised, Action = raised == acting.Chips ? SeatAction.AllIn : SeatAction.Raise, HasActed = true };
                maxBet = raised;
                break;

            case MoveKind.Call when acting.Bet < maxBet:
                var bet = Math.Min(maxBet, acting.Chips);
                after = acting with { Bet = bet, Action = bet == acting.Chips ? SeatAction.AllIn : SeatAction.Call, HasActed = true };
                break;

            default:
                after = acting with { Action = SeatAction.Check, HasActed = true };
                break;
        }

        seats = seats.SetItem(index, after);
        var made = new LastMove(seat, after.Action, after.Bet, after.Remaining, byMachine);

        // A seat left alone has nobody to act after it: the table's bet is always a seat's that is still in — the last
        // seat that raised (or every seat, before anybody did) is never to act again until somebody raises above it, and
        // a seat folds only when it is to act.
        var bettingRound = state.BettingRound;
        if (NextToAct(seats, index, maxBet) is not { } next)
        {
            // The betting round is over. Another opens while the version has one left and two seats or more can still
            // bet: every seat acts again, the bets as they stand — a seat left alone, or the only one with chips left,
            // has nobody to bet against (Opener finds no seat), and the hands are compared.
            if (bettingRound < state.Setup.Rules.BettingRounds)
            {
                var reset = seats.Select(s => s with { HasActed = false }).ToImmutableArray();
                if (Opener(state.Setup, reset, maxBet) is { } opener)
                {
                    return new MoveResult(
                        new LiengRoundState(state.Setup, reset, RoundPhase.Betting, opener, maxBet, bettingRound + 1, outcome: null),
                        Refusal: null,
                        [new SeatActed(made, maxBet, opener, bettingRound + 1)]);
                }
            }

            var finished = Finish(state, seats, maxBet, made);
            return new MoveResult(finished, Refusal: null, [new RoundFinished(finished.Outcome!)]);
        }

        return new MoveResult(
            new LiengRoundState(state.Setup, seats, RoundPhase.Betting, next, maxBet, bettingRound, outcome: null),
            Refusal: null,
            [new SeatActed(made, maxBet, next, bettingRound)]);
    }

    /// <summary>
    /// The move the server makes for the seat to act when its time has run out (decided by the owner, docs/THIET-KE-LIENG.md
    /// §3): a check when it has the table's bet, a fold otherwise.
    /// </summary>
    public static Move TimeoutMove(LiengRoundState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.TurnSeat is not { } seat)
        {
            throw new InvalidOperationException("No seat is to act.");
        }

        return state.SeatOf(seat).Bet == state.MaxBet ? Move.Check : Move.Fold;
    }

    /// <summary>The raises the seat may make now, or null when it may make none (not its turn, nothing to raise against).</summary>
    public static RaiseRange? RaiseRange(LiengRoundState state, int seat)
    {
        ArgumentNullException.ThrowIfNull(state);
        return CheckTurn(state, seat) is null ? RaiseRangeOf(state, state.SeatOf(seat)) : null;
    }

    /// <summary>
    /// A seat turns cards face up for the whole table ("lật bài", the client's <c>709 {cs}</c>) — in the squeeze or while
    /// the betting goes on, its turn or not; two of its cards at the most, each of them once. Changes no bet, no turn.
    /// </summary>
    public static MoveResult Show(LiengRoundState state, int seat, IReadOnlyList<int>? cardCodes)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.IsFinished)
        {
            return Refused(state, MoveRefusal.RoundFinished);
        }

        var index = IndexOf(state.Seats, seat);
        if (index < 0)
        {
            return Refused(state, MoveRefusal.NotInRound);
        }

        var showing = state.Seats[index];
        if (showing.Folded)
        {
            return Refused(state, MoveRefusal.Folded);
        }

        if (cardCodes is null || cardCodes.Count == 0)
        {
            return Refused(state, MoveRefusal.NoCards);
        }

        var cards = ImmutableArray.CreateBuilder<Card>(cardCodes.Count);
        foreach (var code in cardCodes)
        {
            if (code is < 0 or >= Card.DeckSize)
            {
                return Refused(state, MoveRefusal.UnknownCard);
            }

            var card = new Card(code);
            if (cards.Contains(card))
            {
                return Refused(state, MoveRefusal.RepeatedCard);
            }

            if (!showing.Hand.Contains(card))
            {
                return Refused(state, MoveRefusal.CardNotHeld);
            }

            if (showing.Shown.Contains(card))
            {
                return Refused(state, MoveRefusal.AlreadyShown);
            }

            cards.Add(card);
        }

        if (showing.Shown.Length + cards.Count > MostShown)
        {
            return Refused(state, MoveRefusal.TooManyShown);
        }

        var shown = cards.MoveToImmutable();
        var seats = state.Seats.SetItem(index, showing with { Shown = showing.Shown.AddRange(shown) });
        return new MoveResult(
            new LiengRoundState(state.Setup, seats, state.Phase, state.TurnSeat, state.MaxBet, state.BettingRound, outcome: null),
            Refusal: null,
            [new CardsShown(seat, shown)]);
    }

    /// <summary>
    /// What <paramref name="seat"/> may see of the round now: its own cards, and of the other seats what the whole table
    /// knows — their bets, their last action, the cards they showed. The one way a hand leaves a <see cref="LiengRoundState"/>
    /// while its round is played. Only for a seat of the round.
    /// </summary>
    public static RoundView ViewOf(LiengRoundState state, int seat)
    {
        ArgumentNullException.ThrowIfNull(state);
        var index = IndexOf(state.Seats, seat);
        if (index < 0)
        {
            throw new ArgumentException($"Seat {seat} is not in the round.", nameof(seat));
        }

        var own = state.Seats[index];
        ImmutableArray<OtherSeat> others = [.. state.Seats.Where(s => s.Seat != seat).Select(s => new OtherSeat(s.Seat, s.Chips, s.Bet, s.Folded, s.Action, s.Shown))];
        return new RoundView(own, others, state);
    }

    /// <summary>The round as everybody at the table sees it — a seat that only watches it, above all: no card a seat holds unseen.</summary>
    public static PublicView PublicOf(LiengRoundState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new PublicView(
            [.. state.Seats.Select(s => new OtherSeat(s.Seat, s.Chips, s.Bet, s.Folded, s.Action, s.Shown))], state.MaxBet, state.Phase, state.TurnSeat);
    }

    private static MoveRefusal? CheckTurn(LiengRoundState state, int seat)
    {
        if (state.IsFinished)
        {
            return MoveRefusal.RoundFinished;
        }

        if (IndexOf(state.Seats, seat) < 0)
        {
            return MoveRefusal.NotInRound;
        }

        if (state.Phase == RoundPhase.Squeeze)
        {
            return MoveRefusal.BettingNotOpen;
        }

        return state.TurnSeat == seat ? null : MoveRefusal.NotYourTurn;
    }

    // The client offers what it computes in setBetsListView (AlonePokerRaisePopup.ts): above the call, up to what the seat
    // has after it — cut to what the richest other seat still in could answer — in steps of the stake, the most
    // included. The least is the stake, or the most when that is lower.
    private static RaiseRange? RaiseRangeOf(LiengRoundState state, SeatState acting)
    {
        var afterCall = acting.Chips - state.MaxBet;
        var answerable = state.Seats.Where(s => s.Seat != acting.Seat && !s.Folded).Select(s => s.Chips - state.MaxBet).DefaultIfEmpty(0).Max();
        var most = Math.Min(afterCall, answerable);
        return most <= 0 ? null : new RaiseRange(Math.Min(state.Setup.Stake, most), most);
    }

    // The seat that opens a betting round: the one that bets first (L4), or the next one after it, around the table, that
    // must act; null when nobody must.
    private static int? Opener(RoundSetup setup, ImmutableArray<SeatState> seats, long maxBet)
    {
        var first = IndexOf(seats, setup.FirstSeat);
        return NeedsToAct(seats, first, maxBet) ? seats[first].Seat : NextToAct(seats, first, maxBet);
    }

    // A seat must act when it can, and either is below the table's bet — as every other seat is after a raise — or has
    // not acted yet; unless it is the only seat left that can: with the table's bet and nobody to bet against, there is
    // nothing for it to do.
    private static bool NeedsToAct(ImmutableArray<SeatState> seats, int index, long maxBet)
    {
        var seat = seats[index];
        if (!seat.CanBet)
        {
            return false;
        }

        if (seat.Bet < maxBet)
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

    private static LiengRoundState Finish(LiengRoundState state, ImmutableArray<SeatState> seats, long maxBet, LastMove? lastMove)
    {
        var outcome = Settlement.Settle(seats, state.Setup.RakeBasisPoints, lastMove);
        return new LiengRoundState(state.Setup, seats, RoundPhase.Finished, turnSeat: null, maxBet, state.BettingRound, outcome);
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

    private static MoveResult Refused(LiengRoundState state, MoveRefusal refusal) => new(state, refusal, []);
}
