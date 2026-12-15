using System.Collections.Immutable;
using Platform.Core.Ledger;

namespace Games.XiTo;

/// <summary>Why a move was refused. A refusal changes nothing; the server answers it with its own words (cmd 1).</summary>
public enum MoveRefusal
{
    /// <summary>The round is over.</summary>
    RoundFinished = 1,

    /// <summary>The seat was not dealt in.</summary>
    NotInRound = 2,

    /// <summary>The seats are choosing the card they turn face up: nobody bets yet.</summary>
    Revealing = 3,

    /// <summary>Another seat is to act.</summary>
    NotYourTurn = 4,

    /// <summary>A check while the seat's bet is below the street's: it must call, raise or fold.</summary>
    MustCallOrFold = 5,

    /// <summary>A raise nobody could answer, or with nothing left after the call.</summary>
    CannotRaise = 6,

    /// <summary>A raise outside what the seat may raise now (<see cref="Round.RaiseRange"/>).</summary>
    RaiseOutOfRange = 7,

    /// <summary>The seat folded: it acts no more.</summary>
    Folded = 8,

    /// <summary>A card chosen to turn face up when the cards are already turned.</summary>
    NotRevealing = 9,

    /// <summary>The seat chose its card already.</summary>
    AlreadyRevealed = 10,

    /// <summary>A card that is not one of the seat's two first cards (or no card at all).</summary>
    CardNotHeld = 11,
}

/// <summary>
/// What a seat did last: the client's <c>PlayerState</c> (AlonePokerMessageCode.ts:31-36), whose numbers travel as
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

    /// <param name="extra">What the raise puts in ABOVE a call: the client's <c>808 {b}</c> (AlonePokerRaisePopup.setBetsListView).</param>
    public static Move Raise(long extra) => new(MoveKind.Raise, extra);

    public MoveKind Kind { get; }

    /// <summary>For a raise: what it puts in above a call. 0 for any other move.</summary>
    public long Extra { get; }

    public override string ToString() => Kind == MoveKind.Raise ? $"Raise {Extra}" : Kind.ToString();
}

/// <summary>Where a round stands.</summary>
public enum RoundPhase : byte
{
    /// <summary>Dealt, the ante in: each seat chooses which of its two cards to turn face up ("lật bài tẩy"). Nobody bets.</summary>
    Reveal = 1,

    /// <summary>The seats bet in turn, in one of the streets the version bets (<see cref="XiToRuleSet.FirstBettingStreet"/>).</summary>
    Betting = 2,

    /// <summary>Over: <see cref="XiToRoundState.Outcome"/> says how.</summary>
    Finished = 3,
}

/// <summary>A seat during a round.</summary>
/// <param name="Cards">Its five cards, in the order it gets them: two at the deal, then one a street (<see cref="Deal"/>).</param>
/// <param name="Chips">What the seat had on the table when the round was dealt: the most it can lose in it.</param>
/// <param name="Committed">What it has put in over the whole round, the ante included.</param>
/// <param name="StreetBet">What it has put in in the street being played — the client's <c>cb</c>: the ante in the first.</param>
/// <param name="HasActed">
/// It has acted in this street. A raise needs no reset of it: it lifts the street's bet above every other seat's, and a
/// seat below the street's bet must act whatever it did before.
/// </param>
/// <param name="Revealed">The card it turned face up from its two first ones; null until it chose.</param>
/// <param name="RevealedByMachine">The server chose that card for it (<see cref="Round.RevealTimeout"/>).</param>
public readonly record struct SeatState(
    int Seat,
    ImmutableArray<Card> Cards,
    long Chips,
    long Committed,
    long StreetBet,
    bool Folded,
    SeatAction Action,
    bool HasActed,
    Card? Revealed,
    bool RevealedByMachine)
{
    /// <summary>What it still has on the table: the client's <c>m</c> during the round.</summary>
    public long Remaining => Chips - Committed;

    /// <summary>Every chip it had is in: it acts no more and stays in for what it put in.</summary>
    public bool IsAllIn => !Folded && Committed == Chips;

    /// <summary>It may still act: in, and with chips left.</summary>
    public bool CanBet => !Folded && Committed < Chips;

    /// <summary>
    /// The street it folded in; null while it is in. A seat that folded gets no card of a later street: its cards of those
    /// streets stay in the deck of the round, never dealt — to anybody, itself included.
    /// </summary>
    public int? FoldedInStreet { get; init; }

    /// <summary>Its hole card ("tẩy"): the one of its two first cards it did not turn up. Null until it chose.</summary>
    public Card? Hole => Revealed is { } up ? (Cards[0] == up ? Cards[1] : Cards[0]) : null;

    /// <summary>
    /// The cards it has face up in <paramref name="street"/> (1 to 4): the one it turned, then one a street after the first
    /// — up to the street it folded in.
    /// </summary>
    public ImmutableArray<Card> UpCards(int street) =>
        Revealed is { } up ? [up, .. Cards.Skip(Deal.DealtFirst).Take(Reached(street) - 1)] : [];

    /// <summary>The cards it got so far in <paramref name="street"/>, in the order it got them: never a card of a later street, nor of a street after it folded.</summary>
    public ImmutableArray<Card> DealtBy(int street) => [.. Cards.Take(Deal.DealtFirst + Reached(street) - 1)];

    /// <summary>Its five cards as a showdown lays them: the hole card, then the cards face up in the order they came.</summary>
    public ImmutableArray<Card> ShowdownCards() =>
        Hole is { } hole && Revealed is { } up ? [hole, up, .. Cards.Skip(Deal.DealtFirst)] : throw new InvalidOperationException($"Seat {Seat} never turned a card up.");

    // The last street it got a card in.
    private int Reached(int street) => FoldedInStreet is { } folded && folded < street ? folded : street;
}

/// <summary>
/// What a round is dealt from: the rules of its version, the deal, each seat's chips, the stake (the ante, and the step of a
/// raise) and the rake. Everything here is decided before a card exists. Who bets first is the cards' to say (<see cref="Round"/>).
/// </summary>
public sealed class RoundSetup
{
    /// <summary>The whole of a rate in basis points: 10,000 = 100 %.</summary>
    public const int BasisPointsWhole = 10_000;

    /// <param name="rules">The version the round is played under, to its end (<see cref="XiToVariants"/>).</param>
    /// <param name="chips">Every seat of the deal, and none else, with what it has on the table: at least the stake.</param>
    /// <param name="stake">The table's stake: the ante ("tiền sàn") and the least raise.</param>
    /// <param name="rakeBasisPoints">The rake on what a pot's winner takes from the others, 0 to 10,000.</param>
    public RoundSetup(XiToRuleSet rules, Deal deal, IReadOnlyDictionary<int, long> chips, long stake, int rakeBasisPoints)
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

        if (chips.Count != deal.Seats.Length)
        {
            throw new ArgumentException("Chips are given for every seat of the deal and for none else.", nameof(chips));
        }

        var builder = ImmutableSortedDictionary.CreateBuilder<int, long>();
        foreach (var (seat, _) in deal.Seats)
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

        Rules = rules;
        Deal = deal;
        Chips = builder.ToImmutable();
        Stake = stake;
        RakeBasisPoints = rakeBasisPoints;
    }

    /// <summary>The version the round is played under: where its betting opens, and the cap on a raise.</summary>
    public XiToRuleSet Rules { get; }

    public Deal Deal { get; }

    /// <summary>By ascending seat.</summary>
    public ImmutableSortedDictionary<int, long> Chips { get; }

    public long Stake { get; }

    public int RakeBasisPoints { get; }
}

/// <summary>
/// A round at one moment. Immutable: a move gives a new state. It holds EVERY card of the round, those of the streets not
/// yet played too — it never leaves the server whole. A seat may see its own cards dealt so far and of the others what
/// they bet and have face up (<see cref="Round.ViewOf"/>); the hole cards of the seats still in at a showdown become
/// public in <see cref="Outcome"/>, and those of the seats that folded never do.
/// </summary>
public sealed class XiToRoundState
{
    internal XiToRoundState(RoundSetup setup, ImmutableArray<SeatState> seats, RoundPhase phase, int street, int? turnSeat, long maxBet, RoundOutcome? outcome)
    {
        Setup = setup;
        Seats = seats;
        Phase = phase;
        Street = street;
        TurnSeat = turnSeat;
        MaxBet = maxBet;
        Outcome = outcome;
    }

    public RoundSetup Setup { get; }

    /// <summary>By ascending seat, which is the order of play.</summary>
    public ImmutableArray<SeatState> Seats { get; }

    public RoundPhase Phase { get; }

    /// <summary>The street being played, 1 to 4: the number of cards each seat has face up. 1 while the cards are chosen.</summary>
    public int Street { get; }

    /// <summary>The seat to act; null while the cards are chosen and once the round is over.</summary>
    public int? TurnSeat { get; }

    /// <summary>The highest bet of the street so far: what a seat must reach to stay in — the client's <c>mb</c>.</summary>
    public long MaxBet { get; }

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

/// <summary>A seat's two first cards.</summary>
public readonly record struct FirstCards(int Seat, Card First, Card Second);

/// <summary>
/// The cards are dealt — two to each seat — and every seat has put the ante in. PRIVATE: each seat's two cards go to it
/// only (the client's <c>801 {cs}</c> is built per recipient); the others learn that it holds two cards and nothing else.
/// </summary>
public sealed record RoundDealt : RoundEvent
{
    internal RoundDealt(ImmutableArray<FirstCards> cards, long ante) => (Cards, Ante) = (cards, ante);

    public ImmutableArray<FirstCards> Cards { get; }

    /// <summary>What each seat put in: the stake.</summary>
    public long Ante { get; }
}

/// <summary>A seat chose its card to turn up. Tells NOBODY anything: which card it chose stays its own until every seat chose (<see cref="CardsRevealed"/>).</summary>
public sealed record RevealChosen : RoundEvent
{
    internal RevealChosen(int seat) => Seat = seat;

    public int Seat { get; }
}

/// <summary>A card a seat turned face up, and whether the server chose it for it.</summary>
public readonly record struct RevealedCard(int Seat, Card Card, bool ByMachine);

/// <summary>
/// Every seat chose: the cards are turned face up at once, and the first street's betting opens with
/// <see cref="FirstSeat"/>. Null when nobody bets right after the turn: nobody can bet — the round ends at once —, or the
/// version bets from the third card (<see cref="XiToRuleSet.FirstBettingStreet"/>) and a <see cref="StreetDealt"/> follows in
/// the same step. Public.
/// </summary>
public sealed record CardsRevealed : RoundEvent
{
    internal CardsRevealed(ImmutableArray<RevealedCard> cards, int? firstSeat) => (Cards, FirstSeat) = (cards, firstSeat);

    /// <summary>Every seat's, ascending.</summary>
    public ImmutableArray<RevealedCard> Cards { get; }

    public int? FirstSeat { get; }
}

/// <summary>A seat acted and the street goes on with <see cref="NextSeat"/>. Public.</summary>
public sealed record SeatActed : RoundEvent
{
    internal SeatActed(LastMove move, long maxBet, int nextSeat) => (Move, MaxBet, NextSeat) = (move, maxBet, nextSeat);

    public LastMove Move { get; }

    public long MaxBet { get; }

    public int NextSeat { get; }
}

/// <summary>A seat still in, as a new street deals it a card: every card it has face up now, and what it has left.</summary>
public readonly record struct SeatUpCards(int Seat, ImmutableArray<Card> UpCards, long Remaining);

/// <summary>
/// <see cref="Closing"/> ended a street; every seat still in gets its next card face up, the bets of the street go into
/// the pots, and the new street opens with <see cref="FirstSeat"/>. Public: a card dealt face up is nobody's secret.
/// </summary>
public sealed record StreetDealt : RoundEvent
{
    internal StreetDealt(LastMove? closing, int street, ImmutableArray<SeatUpCards> seats, int firstSeat, ImmutableArray<PotSoFar> pots) =>
        (Closing, Street, Seats, FirstSeat, Pots) = (closing, street, seats, firstSeat, pots);

    /// <summary>
    /// The move that ended the street; null when no move did: the street of the ante, under a version that bets from the third
    /// card — the cards chosen were turned (<see cref="CardsRevealed"/>) and the next dealt in the same step. Never null under
    /// a version that bets from the first street.
    /// </summary>
    public LastMove? Closing { get; }

    /// <summary>The street that opens: 2 to 4.</summary>
    public int Street { get; }

    /// <summary>The seats still in, ascending.</summary>
    public ImmutableArray<SeatUpCards> Seats { get; }

    public int FirstSeat { get; }

    /// <summary>Every pot so far, each with all that is in it.</summary>
    public ImmutableArray<PotSoFar> Pots { get; }
}

/// <summary>The round is over. Public: the outcome holds only what everybody may see.</summary>
public sealed record RoundFinished : RoundEvent
{
    internal RoundFinished(RoundOutcome outcome) => Outcome = outcome;

    public RoundOutcome Outcome { get; }
}

/// <summary>A move made, as the table is told of it: who did what, what the seat has in the street and has left.</summary>
/// <param name="ByMachine">The server made it for a seat whose time ran out (<see cref="Round.TimeoutMove"/>).</param>
public readonly record struct LastMove(int Seat, SeatAction Action, long StreetBet, long Remaining, bool ByMachine);

/// <summary>A new round and what to tell the table: <see cref="RoundDealt"/>.</summary>
public sealed record RoundStart(XiToRoundState State, ImmutableArray<RoundEvent> Events);

/// <summary>A step taken (<see cref="Refusal"/> null: the new state and its events) or refused (the same state, no event).</summary>
public sealed record MoveResult(XiToRoundState State, MoveRefusal? Refusal, ImmutableArray<RoundEvent> Events)
{
    public bool Accepted => Refusal is null;
}

/// <summary>
/// What a seat may raise now, above what calling puts in: anything from <see cref="Least"/> to <see cref="Most"/>, or
/// exactly <see cref="AllIn"/> — the most anybody could answer, which is never held to a version's cap
/// (<see cref="XiToRuleSet.MostRaiseStakes"/>). Without a cap <see cref="Most"/> is <see cref="AllIn"/>.
/// </summary>
public readonly record struct RaiseRange(long Least, long Most, long AllIn)
{
    public bool Allows(long extra) => extra == AllIn || (extra >= Least && extra <= Most);
}

/// <summary>
/// A round of Xì Tố as a pure state machine — the rule sheet (lc_xito.png) and the owner's decisions of 2026-10-28
/// (docs/THIET-KE-XI-TO.md §3), where versions differ as the round's rules say (<see cref="RoundSetup.Rules"/>):
/// <list type="bullet">
/// <item>every seat puts the stake in ("tiền sàn") and is dealt two cards; each chooses one to turn face up, and they are
///   turned at once — the other is its hole card;</item>
/// <item>a street of betting after each card dealt face up (the third, fourth and fifth), and, in Sunwin's version, one
///   right after the cards are turned, whose bet is the ante; a version that bets from the third card deals it in the same
///   step as the turn, the ante going into the pots (<see cref="XiToRuleSet.FirstBettingStreet"/>). In each street, the seat
///   whose cards face up are the best bets first, then the others in seat order: "Xem" (check) when they have the street's
///   bet, "Theo" (call) up to it, "Tố" (raise) above it — up to the version's cap above the call
///   (<see cref="XiToRuleSet.MostRaiseStakes"/>: 20 stakes in Sunwin's), or everything anybody could answer ("Tố tất") —,
///   "Úp" (fold);</item>
/// <item>a street ends when every seat still in that can act has acted and has the street's bet, raised again as often
///   as the chips allow;</item>
/// <item>a seat left alone takes everything; after the last street — or as soon as fewer than two seats can bet, the
///   cards left being dealt out — the hands are shown and each pot goes to the best hand among the seats that put in up to
///   it (<see cref="Settlement"/>).</item>
/// </list>
/// Clocks, readiness, seats coming and going are not rules: the server keeps them, turns the cards when the time to choose
/// is over (<see cref="RevealTimeout"/>) and plays <see cref="TimeoutMove"/> for a seat whose time ran out.
/// </summary>
public static class Round
{
    /// <summary>The last street, by the cards each seat has face up: every version bets it.</summary>
    public const int Streets = 4;

    public static RoundStart Start(RoundSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);
        ImmutableArray<SeatState> seats =
        [
            .. setup.Deal.Seats.Select(s => new SeatState(
                s.Seat, s.Cards, setup.Chips[s.Seat], Committed: setup.Stake, StreetBet: setup.Stake, Folded: false, SeatAction.None, HasActed: false, Revealed: null, RevealedByMachine: false)),
        ];
        return new RoundStart(
            new XiToRoundState(setup, seats, RoundPhase.Reveal, street: 1, turnSeat: null, setup.Stake, outcome: null),
            [new RoundDealt([.. setup.Deal.Seats.Select(s => new FirstCards(s.Seat, s.Cards[0], s.Cards[1]))], setup.Stake)]);
    }

    /// <summary>
    /// A seat chooses which of its two first cards to turn face up (the client's <c>805 {cs}</c>). Nobody learns it until
    /// every seat chose; the last choice turns them all and opens the betting: in the first street, or — under a version that
    /// bets from the third card — in the second, its card dealt in the same step.
    /// </summary>
    public static MoveResult Reveal(XiToRoundState state, int seat, long code, bool byMachine = false)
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

        if (state.Phase != RoundPhase.Reveal)
        {
            return Refused(state, MoveRefusal.NotRevealing);
        }

        var choosing = state.Seats[index];
        if (choosing.Revealed is not null)
        {
            return Refused(state, MoveRefusal.AlreadyRevealed);
        }

        if (!Card.IsOfDeck(code) || (choosing.Cards[0].Code != code && choosing.Cards[1].Code != code))
        {
            return Refused(state, MoveRefusal.CardNotHeld);
        }

        var seats = state.Seats.SetItem(index, choosing with { Revealed = new Card((int)code), RevealedByMachine = byMachine });
        RoundEvent chosen = new RevealChosen(seat);
        if (seats.Any(s => s.Revealed is null))
        {
            return new MoveResult(new XiToRoundState(state.Setup, seats, RoundPhase.Reveal, state.Street, turnSeat: null, state.MaxBet, outcome: null), Refusal: null, [chosen]);
        }

        // Every seat chose: the cards are turned, and the first street opens — or, when nobody can bet (every seat but one
        // or none put all its chips in with the ante), the cards left are dealt out and the hands are shown.
        ImmutableArray<RevealedCard> turned = [.. seats.Select(s => new RevealedCard(s.Seat, s.Revealed!.Value, s.RevealedByMachine))];
        if (seats.Count(s => s.CanBet) < 2)
        {
            var finished = Finish(state.Setup, seats, state.Street, state.MaxBet, lastMove: null);
            return new MoveResult(finished, Refusal: null, [chosen, new CardsRevealed(turned, null), new RoundFinished(finished.Outcome!)]);
        }

        if (state.Setup.Rules.FirstBettingStreet == state.Street)
        {
            var first = Opener(seats, state.Street);
            return new MoveResult(
                new XiToRoundState(state.Setup, seats, RoundPhase.Betting, state.Street, first, state.MaxBet, outcome: null),
                Refusal: null,
                [chosen, new CardsRevealed(turned, first)]);
        }

        // The version bets from the third card: nobody bets on the cards turned. The next card goes face up at once, the ante
        // into the pots as a street's bets do, with no move that closed the street.
        var dealt = NextStreet(state.Setup, seats, state.Street + 1, closing: null);
        return new MoveResult(dealt.State, Refusal: null, [chosen, new CardsRevealed(turned, null), .. dealt.Events]);
    }

    /// <summary>
    /// The time to choose is over: the server turns up, for every seat that did not choose, the LOWER of its two cards — it
    /// keeps the higher as its hole card (decided by the owner, docs/THIET-KE-XI-TO.md X6). Every seat's choice is then
    /// made, so the cards are turned.
    /// </summary>
    public static MoveResult RevealTimeout(XiToRoundState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Phase != RoundPhase.Reveal)
        {
            throw new InvalidOperationException("The time to choose a card runs out only while the cards are chosen.");
        }

        var events = ImmutableArray.CreateBuilder<RoundEvent>();
        var current = state;
        foreach (var seat in state.Seats.Where(s => s.Revealed is null))
        {
            var result = Reveal(current, seat.Seat, MachineReveal(seat).Code, byMachine: true);
            if (result.Refusal is { } refusal)
            {
                throw new InvalidOperationException($"The rules refused the card they turn up for seat {seat.Seat}: {refusal}.");
            }

            events.AddRange(result.Events);
            current = result.State;
        }

        return current == state
            ? throw new InvalidOperationException("Every seat chose: the cards were turned already.")
            : new MoveResult(current, Refusal: null, events.ToImmutable());
    }

    /// <summary>The card the server turns up for a seat that did not choose: the lower of its two first cards.</summary>
    public static Card MachineReveal(SeatState seat) => seat.Cards[0] < seat.Cards[1] ? seat.Cards[0] : seat.Cards[1];

    /// <summary>Why the move cannot be made now, or null when it can.</summary>
    public static MoveRefusal? Check(XiToRoundState state, int seat, Move move)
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

            if (!range.Allows(move.Extra))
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
    public static MoveResult Apply(XiToRoundState state, int seat, Move move, bool byMachine = false)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (Check(state, seat, move) is { } refusal)
        {
            return Refused(state, refusal);
        }

        var index = IndexOf(state.Seats, seat);
        var acting = state.Seats[index];
        var maxBet = state.MaxBet;
        SeatState after;
        switch (move.Kind)
        {
            case MoveKind.Fold:
                after = acting with { Folded = true, Action = SeatAction.Fold, HasActed = true, FoldedInStreet = state.Street };
                break;

            case MoveKind.Raise:
                var raised = maxBet + move.Extra;
                after = Put(acting, raised - acting.StreetBet, SeatAction.Raise);
                maxBet = raised;
                break;

            case MoveKind.Call when acting.StreetBet < maxBet:
                after = Put(acting, Math.Min(maxBet - acting.StreetBet, acting.Remaining), SeatAction.Call);
                break;

            default:
                after = acting with { Action = SeatAction.Check, HasActed = true };
                break;
        }

        var seats = state.Seats.SetItem(index, after);
        var made = new LastMove(seat, after.Action, after.StreetBet, after.Remaining, byMachine);

        // A seat left alone has nobody to act after it: the street's bet is always a seat's that is still in — the last
        // seat that raised (or every seat, before anybody did) is never to act again until somebody raises above it, and
        // a seat folds only when it is to act.
        if (NextToAct(seats, index, maxBet) is { } next)
        {
            return new MoveResult(
                new XiToRoundState(state.Setup, seats, RoundPhase.Betting, state.Street, next, maxBet, outcome: null),
                Refusal: null,
                [new SeatActed(made, maxBet, next)]);
        }

        return EndStreet(state, seats, maxBet, made);
    }

    /// <summary>
    /// The move the server makes for the seat to act when its time has run out (decided by the owner, docs/THIET-KE-XI-TO.md
    /// X15): a check when it has the street's bet, a fold otherwise.
    /// </summary>
    public static Move TimeoutMove(XiToRoundState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.TurnSeat is not { } seat)
        {
            throw new InvalidOperationException("No seat is to act.");
        }

        return state.SeatOf(seat).StreetBet == state.MaxBet ? Move.Check : Move.Fold;
    }

    /// <summary>The raises the seat may make now, or null when it may make none (not its turn, nothing to raise against).</summary>
    public static RaiseRange? RaiseRange(XiToRoundState state, int seat)
    {
        ArgumentNullException.ThrowIfNull(state);
        return CheckTurn(state, seat) is null ? RaiseRangeOf(state, state.SeatOf(seat)) : null;
    }

    /// <summary>
    /// What <paramref name="seat"/> may see of the round now: its own cards dealt so far, and of the other seats what the
    /// whole table knows — their bets, their last action, their cards face up. The one way a card leaves a
    /// <see cref="XiToRoundState"/> while its round is played. Only for a seat of the round.
    /// </summary>
    public static RoundView ViewOf(XiToRoundState state, int seat)
    {
        ArgumentNullException.ThrowIfNull(state);
        var index = IndexOf(state.Seats, seat);
        if (index < 0)
        {
            throw new ArgumentException($"Seat {seat} is not in the round.", nameof(seat));
        }

        var faceUp = state.Phase != RoundPhase.Reveal;
        ImmutableArray<OtherSeat> others =
        [
            .. state.Seats.Where(s => s.Seat != seat).Select(s => new OtherSeat(s.Seat, s.Chips, s.Committed, s.StreetBet, s.Folded, s.Action, faceUp ? s.UpCards(state.Street) : [])),
        ];
        return new RoundView(state.Seats[index], others, state);
    }

    /// <summary>
    /// The round as everybody at the table sees it — a seat that only watches it, above all: no hole card, and while the cards
    /// are being chosen no card face up of anybody (a chosen card is turned for everybody at once).
    /// </summary>
    public static PublicView PublicOf(XiToRoundState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var faceUp = state.Phase != RoundPhase.Reveal;
        return new PublicView(
            [.. state.Seats.Select(s => new OtherSeat(s.Seat, s.Chips, s.Committed, s.StreetBet, s.Folded, s.Action, faceUp ? s.UpCards(state.Street) : []))],
            state.MaxBet,
            state.Phase,
            state.Street,
            state.TurnSeat,
            Games.XiTo.Pots.SoFar(state.Seats));
    }

    // What a seat puts in on a call or a raise, and the action the table sees: all its chips make it an all-in.
    private static SeatState Put(SeatState seat, long amount, SeatAction action)
    {
        var committed = seat.Committed + amount;
        return seat with
        {
            Committed = committed,
            StreetBet = seat.StreetBet + amount,
            Action = committed == seat.Chips ? SeatAction.AllIn : action,
            HasActed = true,
        };
    }

    // The street is over. A seat left alone takes everything; after the last street, or when fewer than two seats can
    // bet, the hands are shown — the cards of the streets not played dealt out; otherwise the next street is dealt.
    private static MoveResult EndStreet(XiToRoundState state, ImmutableArray<SeatState> seats, long maxBet, LastMove closing)
    {
        if (seats.Count(s => !s.Folded) == 1 || state.Street == Streets || seats.Count(s => s.CanBet) < 2)
        {
            var finished = Finish(state.Setup, seats, state.Street, maxBet, closing);
            return new MoveResult(finished, Refusal: null, [new RoundFinished(finished.Outcome!)]);
        }

        return NextStreet(state.Setup, seats, state.Street + 1, closing);
    }

    // The next card goes face up to every seat still in, the bets of the street that ended go into the pots, and the new
    // street opens with the best cards face up. Two seats at least can bet.
    private static MoveResult NextStreet(RoundSetup setup, ImmutableArray<SeatState> seats, int street, LastMove? closing)
    {
        ImmutableArray<SeatState> next =
        [
            .. seats.Select(s => s with
            {
                StreetBet = 0,
                HasActed = false,
                Action = s.Folded ? SeatAction.Fold : s.IsAllIn ? SeatAction.AllIn : SeatAction.None,
            }),
        ];
        var first = Opener(next, street);
        return new MoveResult(
            new XiToRoundState(setup, next, RoundPhase.Betting, street, first, maxBet: 0, outcome: null),
            Refusal: null,
            [
                new StreetDealt(
                    closing,
                    street,
                    [.. next.Where(s => !s.Folded).Select(s => new SeatUpCards(s.Seat, s.UpCards(street), s.Remaining))],
                    first,
                    Pots.SoFar(next)),
            ]);
    }

    // The seat that bets first in a street: of the seats that can bet, the one whose cards face up are the best.
    private static int Opener(ImmutableArray<SeatState> seats, int street) =>
        seats.Where(s => s.CanBet).MaxBy(s => new Showing(s.UpCards(street)).Key).Seat;

    private static MoveRefusal? CheckTurn(XiToRoundState state, int seat)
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

        if (state.Phase == RoundPhase.Reveal)
        {
            return MoveRefusal.Revealing;
        }

        if (state.Seats[index].Folded)
        {
            return MoveRefusal.Folded;
        }

        return state.TurnSeat == seat ? null : MoveRefusal.NotYourTurn;
    }

    // The client offers what it computes in setBetsListView (AlonePokerRaisePopup.ts:151-164): above the call, up to what
    // the seat has after it — cut to what the richest other seat still in could answer —, in steps of the stake. A version
    // may cap a raise above the call (Sunwin's rule sheet: twenty stakes); everything anybody could answer stays allowed
    // ("Tố tất cả").
    private static RaiseRange? RaiseRangeOf(XiToRoundState state, SeatState acting)
    {
        long AfterCall(SeatState seat) => seat.Remaining - (state.MaxBet - seat.StreetBet);

        var answerable = state.Seats.Where(s => s.Seat != acting.Seat && !s.Folded).Select(AfterCall).DefaultIfEmpty(0).Max();
        var allIn = Math.Min(AfterCall(acting), answerable);
        if (allIn <= 0)
        {
            return null;
        }

        var stake = state.Setup.Stake;
        var most = state.Setup.Rules.MostRaiseStakes is { } cap ? Math.Min(stake * cap, allIn) : allIn;
        return new RaiseRange(Math.Min(stake, allIn), most, allIn);
    }

    // A seat must act when it can, and either is below the street's bet — as every other seat is after a raise — or has
    // not acted yet in the street; unless it is the only seat left that can: with the street's bet and nobody to bet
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

    private static XiToRoundState Finish(RoundSetup setup, ImmutableArray<SeatState> seats, int street, long maxBet, LastMove? lastMove)
    {
        var outcome = Settlement.Settle(seats, setup.RakeBasisPoints, lastMove);
        return new XiToRoundState(setup, seats, RoundPhase.Finished, street, turnSeat: null, maxBet, outcome);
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

    private static MoveResult Refused(XiToRoundState state, MoveRefusal refusal) => new(state, refusal, []);
}
