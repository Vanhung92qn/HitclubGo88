using System.Collections.Immutable;

namespace Games.TienLen;

/// <summary>Why a move was refused. A refusal changes nothing; the server answers it with its own words (cmd 1).</summary>
public enum MoveRefusal
{
    /// <summary>The round is over.</summary>
    RoundFinished = 1,

    /// <summary>The seat was not dealt in.</summary>
    NotInRound = 2,

    /// <summary>Another seat is to act.</summary>
    NotYourTurn = 3,

    /// <summary>A play of no cards. (A pass is its own move, never "a play of nothing".)</summary>
    NoCards = 4,

    /// <summary>A code that is no card (outside 0 to 51).</summary>
    UnknownCard = 5,

    /// <summary>The same card given twice.</summary>
    RepeatedCard = 6,

    /// <summary>A card the seat does not hold.</summary>
    CardNotHeld = 7,

    /// <summary>The cards make none of the seven shapes.</summary>
    NotACombination = 8,

    /// <summary>The play does not beat what is on the table.</summary>
    DoesNotBeat = 9,

    /// <summary>A pass with nothing on the table: the seat leads and must play.</summary>
    MustLead = 10,
}

/// <summary>A move of the seat to act: a play of cards, or a pass.</summary>
public readonly record struct Move
{
    private Move(CardSet cards) => Cards = cards;

    public static Move Pass => default;

    /// <summary>The cards played; empty for a pass.</summary>
    public CardSet Cards { get; }

    public bool IsPass => Cards.IsEmpty;

    public static Move Play(CardSet cards) =>
        cards.IsEmpty ? throw new ArgumentException("A play has at least one card; a pass is Move.Pass.", nameof(cards)) : new Move(cards);
}

/// <summary>
/// A chop ("chặt"): <paramref name="ChopperSeat"/> played a bomb on what <paramref name="ChoppedSeat"/> had on the table —
/// a single two, a pair of twos or a bomb. The chopped seat owes <paramref name="PriceInCards"/> stakes, whoever wins the
/// round; nothing later cancels it, and it is paid in the round's one settlement — to the chopper, or, when the chop is
/// chopped in turn and the round's rules say so, to the last chopper of the chain (<see cref="TienLenRules.ChainedChops"/>).
/// </summary>
/// <param name="Chopped">What was on the table.</param>
/// <param name="PriceInCards"><see cref="CardCountPrices.ChopPriceInCards"/> of <paramref name="Chopped"/>, at the round's prices.</param>
public sealed record Chop(int ChopperSeat, int ChoppedSeat, Combination Chopped, int PriceInCards)
{
    /// <summary>
    /// Whether <see cref="Chopped"/> was itself a chop: the bomb of the chop just before this one, in the same trick
    /// ("chặt chồng"). A bomb on a bomb is always a chop, so once a trick has a chop every later play of it is one: a trick
    /// has one chain of chops at most, and this flag is what tells a link of it from a bomb that was led.
    /// </summary>
    public bool ChopsAChop { get; init; }
}

/// <summary>A seat during a round: what it holds, and whether it has passed in the current trick.</summary>
public readonly record struct SeatState(int Seat, CardSet Hand, bool HasPassed);

/// <summary>
/// How a round ended: who won and how, and every seat's cards at that moment — the winner's too (none after a normal
/// finish, all thirteen after an instant win). Everything here is public once the round is over.
/// <para>
/// Only the rules make one, and nobody outside them changes one: an outcome that exists is the end of a round the rules
/// played. So what is built from an outcome — the result's frame — cannot show the cards of a round that still goes on.
/// </para>
/// </summary>
public sealed record RoundOutcome
{
    internal RoundOutcome(int winnerSeat, InstantWinKind? instantWin, Combination? finishingPlay, ImmutableArray<SeatHand> hands, TienLenRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        (WinnerSeat, InstantWin, FinishingPlay, Hands, Rules) = (winnerSeat, instantWin, finishingPlay, hands, rules);
    }

    public int WinnerSeat { get; internal init; }

    /// <summary>The hand that won at the deal, or null for a round that was played.</summary>
    public InstantWinKind? InstantWin { get; }

    /// <summary>The winner's last play; null for an instant win.</summary>
    public Combination? FinishingPlay { get; }

    /// <summary>By ascending seat.</summary>
    public ImmutableArray<SeatHand> Hands { get; }

    /// <summary>Every chop of the round, in the order they were made: the settlement pays each. None after an instant win.</summary>
    public ImmutableArray<Chop> Chops { get; internal init; } = [];

    /// <summary>The rules the round was played under: what <see cref="CardCountSettlement.Settle"/> charges by.</summary>
    public TienLenRules Rules { get; }

    /// <summary>"Đút 3 Bích: Là chơi mà người chơi sẽ đánh cây 3 bích cuối cùng của bài mình và thắng."</summary>
    public bool ThreeOfSpadesFinish => FinishingPlay is { Kind: CombinationKind.SingleCard } play && play.Top == Card.ThreeOfSpades;
}

/// <summary>
/// A round at one moment. Immutable: a move gives a new state. It holds EVERY hand — it never leaves the server whole. A
/// seat may see its own hand, how many cards the others hold, <see cref="OnTable"/>, who has passed and whose turn it is;
/// the other hands become public only in <see cref="Outcome"/>.
/// </summary>
public sealed class RoundState
{
    internal RoundState(
        TienLenRules rules,
        ImmutableArray<SeatState> seats,
        int? turnSeat,
        Combination? onTable,
        int? onTableSeat,
        bool onTableIsAChop,
        ImmutableArray<Chop> chops,
        RoundOutcome? outcome)
    {
        ArgumentNullException.ThrowIfNull(rules);
        if (onTableIsAChop && onTable is null)
        {
            throw new ArgumentException("Nothing on the table is no chop.", nameof(onTableIsAChop));
        }

        Rules = rules;
        Seats = seats;
        TurnSeat = turnSeat;
        OnTable = onTable;
        OnTableSeat = onTableSeat;
        OnTableIsAChop = onTableIsAChop;
        Chops = chops;
        Outcome = outcome;
    }

    /// <summary>The rules the round is played under, from its start to its outcome.</summary>
    public TienLenRules Rules { get; }

    /// <summary>By ascending seat, which is the order of play: "tính ngược chiều kim đồng hồ" on the client's table.</summary>
    public ImmutableArray<SeatState> Seats { get; }

    /// <summary>The seat to act; null once the round is over.</summary>
    public int? TurnSeat { get; }

    /// <summary>The play to beat; null when the seat to act leads a new trick.</summary>
    public Combination? OnTable { get; }

    /// <summary>The seat that played <see cref="OnTable"/>.</summary>
    public int? OnTableSeat { get; }

    /// <summary>Whether <see cref="OnTable"/> was a chop: a chop of it is then a link of a chain (<see cref="Chop.ChopsAChop"/>).</summary>
    public bool OnTableIsAChop { get; }

    /// <summary>Every chop made so far, in order. Public: each was made on the table.</summary>
    public ImmutableArray<Chop> Chops { get; }

    /// <summary>Set once the round is over.</summary>
    public RoundOutcome? Outcome { get; }

    public bool IsFinished => Outcome is not null;

    /// <summary>The cards a seat of this round holds.</summary>
    public CardSet HandOf(int seat)
    {
        foreach (var state in Seats)
        {
            if (state.Seat == seat)
            {
                return state.Hand;
            }
        }

        throw new ArgumentException($"Seat {seat} is not in the round.", nameof(seat));
    }
}

/// <summary>
/// What a move made happen, for the server to tell the table. One event is one thing to narrate; the notes say who may
/// be told what. Only the rules raise one — none is made, or copied with something changed, outside them: an event that
/// exists says what a move of a round did, so a frame built from one tells what the rules took and nothing else.
/// </summary>
public abstract record RoundEvent;

/// <summary>
/// The cards are dealt and <see cref="FirstSeat"/> leads. PRIVATE: each hand goes to its own seat only; the others
/// learn that the seat holds thirteen cards and nothing else (the client's <c>250</c> is built per recipient).
/// </summary>
public sealed record RoundStarted : RoundEvent
{
    internal RoundStarted(ImmutableArray<SeatHand> hands, int firstSeat) => (Hands, FirstSeat) = (hands, firstSeat);

    public ImmutableArray<SeatHand> Hands { get; }

    public int FirstSeat { get; }
}

/// <summary>A seat played and the round goes on (the play that ends a round is told by <see cref="RoundFinished"/>). Public.</summary>
public sealed record CardsPlayed : RoundEvent
{
    internal CardsPlayed(int seat, Combination play, int cardsLeft, int nextSeat) => (Seat, Play, CardsLeft, NextSeat) = (seat, play, cardsLeft, nextSeat);

    public int Seat { get; }

    public Combination Play { get; }

    /// <summary>How many cards the seat still holds.</summary>
    public int CardsLeft { get; }

    /// <summary>The seat to act now.</summary>
    public int NextSeat { get; }
}

/// <summary>A seat passed and is out of the trick. Public. Always a pass of its own — never "a play of no cards".</summary>
public sealed record TurnPassed : RoundEvent
{
    internal TurnPassed(int seat, int nextSeat) => (Seat, NextSeat) = (seat, nextSeat);

    public int Seat { get; }

    /// <summary>The seat to act now: the trick's winner when this pass ended the trick.</summary>
    public int NextSeat { get; }
}

/// <summary>
/// Everybody else passed: the table is cleared, the passes are forgotten and <see cref="LeaderSeat"/> leads anything.
/// Public — and nothing to send: the client clears its table by counting pass frames
/// (TienLenFullScreenGameView.ts:1013-1019). Always directly after the <see cref="TurnPassed"/> that caused it.
/// </summary>
public sealed record TrickReset : RoundEvent
{
    internal TrickReset(int leaderSeat) => LeaderSeat = leaderSeat;

    public int LeaderSeat { get; }
}

/// <summary>The round is over: a seat played its last card, or won at the deal. Public, every hand included.</summary>
public sealed record RoundFinished : RoundEvent
{
    internal RoundFinished(RoundOutcome outcome) => Outcome = outcome;

    public RoundOutcome Outcome { get; }
}

/// <summary>A new round and what to tell the table: <see cref="RoundStarted"/>, or <see cref="RoundFinished"/> alone for an instant win.</summary>
public sealed record RoundStart(RoundState State, ImmutableArray<RoundEvent> Events);

/// <summary>A move taken (<see cref="Refusal"/> null: the new state and its events) or refused (the same state, no event).</summary>
public sealed record MoveResult(RoundState State, MoveRefusal? Refusal, ImmutableArray<RoundEvent> Events)
{
    public bool Accepted => Refusal is null;

    /// <summary>
    /// The chop this move made, or null: set for a play that was a chop — the play that ends the round included — and for
    /// nothing else. On a play that does not end the round its price goes on that play's own frame and on no other
    /// (<c>251.fP.mX</c> = the price in cards × the stake). The play that ends the round has no 251: its chop is told by
    /// no frame of its own and shows in the nets of the 252 alone — that frame has no field for it and must not get one.
    /// </summary>
    public Chop? Chop { get; init; }
}

/// <summary>
/// The round as a pure state machine — the rule sheet's "CÁCH CHƠI":
/// <list type="bullet">
/// <item>the seat to act plays a combination that beats the table, or anything when it leads;</item>
/// <item>or passes, and is then out of the trick ("người chơi đó sẽ mất lượt") — never when it leads;</item>
/// <item>when every other seat has passed, the last seat that played leads anything ("Khi không có người chơi chặn được
///   quân bài (hoặc bộ bài) vừa đánh thì lượt đánh kết thúc. Người vừa đánh có thể tiếp tục đánh ra quân bài tùy ý.");</item>
/// <item>the round ends the moment a seat has no card left ("Ván bài kết thúc khi 1 trong các người chơi đã đánh hết bài
///   trên tay.").</item>
/// </list>
/// Turn clocks, readiness, seats coming and going and disconnects are not rules: the server keeps them, and plays
/// <see cref="TimeoutMove"/> for a seat whose time ran out.
/// </summary>
public static class Round
{
    /// <param name="rules">
    /// The rules of this round: its instant wins, in priority order (<see cref="InstantWins"/>), and the prices its chops
    /// and its outcome are charged by.
    /// </param>
    public static RoundStart Start(Deal deal, TienLenRules rules)
    {
        ArgumentNullException.ThrowIfNull(deal);
        ArgumentNullException.ThrowIfNull(rules);
        ImmutableArray<SeatState> seats = [.. deal.Hands.Select(h => new SeatState(h.Seat, h.Hand, HasPassed: false))];

        if (InstantWins.Winner(deal, rules.InstantWins) is { } instant)
        {
            var outcome = new RoundOutcome(instant.Seat, instant.Kind, finishingPlay: null, deal.Hands, rules);
            return new RoundStart(
                new RoundState(rules, seats, turnSeat: null, onTable: null, onTableSeat: null, onTableIsAChop: false, chops: [], outcome),
                [new RoundFinished(outcome)]);
        }

        return new RoundStart(
            new RoundState(rules, seats, deal.FirstSeat, onTable: null, onTableSeat: null, onTableIsAChop: false, chops: [], outcome: null),
            [new RoundStarted(deal.Hands, deal.FirstSeat)]);
    }

    /// <summary>A play as a player sent it: card codes, in any order. Anything wrong with them is a refusal, never an exception.</summary>
    public static MoveResult Play(RoundState state, int seat, IReadOnlyList<int>? cardCodes)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (CheckTurn(state, seat) is { } notNow)
        {
            return Refused(state, notNow);
        }

        if (cardCodes is null || cardCodes.Count == 0)
        {
            return Refused(state, MoveRefusal.NoCards);
        }

        var cards = CardSet.Empty;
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

            cards = cards.Union(CardSet.Of(card));
        }

        return Apply(state, seat, Move.Play(cards));
    }

    /// <summary>A pass as a player sent it.</summary>
    public static MoveResult Pass(RoundState state, int seat) => Apply(state, seat, Move.Pass);

    /// <summary>Why the move cannot be made now, or null when it can.</summary>
    public static MoveRefusal? Check(RoundState state, int seat, Move move)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (CheckTurn(state, seat) is { } notNow)
        {
            return notNow;
        }

        if (move.IsPass)
        {
            return state.OnTable is null ? MoveRefusal.MustLead : null;
        }

        if (!state.HandOf(seat).ContainsAll(move.Cards))
        {
            return MoveRefusal.CardNotHeld;
        }

        if (Combination.Classify(move.Cards) is not { } play)
        {
            return MoveRefusal.NotACombination;
        }

        return state.OnTable is { } onTable && !play.Beats(onTable) ? MoveRefusal.DoesNotBeat : null;
    }

    /// <summary>Makes the move, or refuses it and changes nothing.</summary>
    public static MoveResult Apply(RoundState state, int seat, Move move)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (Check(state, seat, move) is { } refusal)
        {
            return Refused(state, refusal);
        }

        return move.IsPass ? TakePass(state, seat) : TakePlay(state, seat, move.Cards);
    }

    /// <summary>
    /// The move the server makes for the seat to act when its time has run out: a pass when a pass is allowed ("máy sẽ
    /// tự động 'Bỏ lượt'"); when the seat leads — a pass would leave the table stuck — its lowest card, alone.
    /// </summary>
    public static Move TimeoutMove(RoundState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.TurnSeat is not { } seat)
        {
            throw new InvalidOperationException("The round is over: no seat is to act.");
        }

        return state.OnTable is null ? Move.Play(CardSet.Of(state.HandOf(seat).Lowest)) : Move.Pass;
    }

    /// <summary>
    /// What <paramref name="seat"/> may see of the round now: its own cards, and of the other seats a count and a pass.
    /// The one way a hand leaves a <see cref="RoundState"/> while its round is played. Only for a seat of the round.
    /// </summary>
    public static RoundView ViewOf(RoundState state, int seat)
    {
        ArgumentNullException.ThrowIfNull(state);
        var index = IndexOf(state.Seats, seat);
        if (index < 0)
        {
            throw new ArgumentException($"Seat {seat} is not in the round.", nameof(seat));
        }

        var own = state.Seats[index];
        var others = ImmutableArray.CreateBuilder<OtherSeat>(state.Seats.Length - 1);
        foreach (var other in state.Seats)
        {
            if (other.Seat != seat)
            {
                others.Add(new OtherSeat(other.Seat, other.Hand.Count, other.HasPassed));
            }
        }

        return new RoundView(seat, own.Hand, own.HasPassed, others.MoveToImmutable(), state.OnTable, state.TurnSeat);
    }

    /// <summary>The round as everybody at the table sees it — a seat that only watches it, above all: no card a seat holds.</summary>
    public static PublicView PublicOf(RoundState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new PublicView([.. state.Seats.Select(seat => new OtherSeat(seat.Seat, seat.Hand.Count, seat.HasPassed))], state.OnTable, state.TurnSeat);
    }

    private static MoveRefusal? CheckTurn(RoundState state, int seat)
    {
        if (state.IsFinished)
        {
            return MoveRefusal.RoundFinished;
        }

        if (IndexOf(state.Seats, seat) < 0)
        {
            return MoveRefusal.NotInRound;
        }

        return state.TurnSeat == seat ? null : MoveRefusal.NotYourTurn;
    }

    private static MoveResult TakePlay(RoundState state, int seat, CardSet cards)
    {
        var play = Combination.Classify(cards) ?? throw new InvalidOperationException("A checked play is a combination.");
        var index = IndexOf(state.Seats, seat);
        var left = state.Seats[index].Hand.Except(cards);
        var seats = state.Seats.SetItem(index, state.Seats[index] with { Hand = left });

        // A chop is recorded the moment it is made: the seat whose cards are on the table owes it at the end. When those
        // cards were a chop themselves, this one is the next link of the trick's chain.
        var chop = state.OnTable is { } onTable && play.IsChopOf(onTable)
            ? new Chop(seat, state.OnTableSeat ?? throw new InvalidOperationException("A play on the table has a seat that played it."), onTable, state.Rules.Prices.ChopPriceInCards(onTable))
            {
                ChopsAChop = state.OnTableIsAChop,
            }
            : null;
        var chops = chop is null ? state.Chops : state.Chops.Add(chop);

        if (left.IsEmpty)
        {
            var outcome = new RoundOutcome(seat, instantWin: null, play, [.. seats.Select(s => new SeatHand(s.Seat, s.Hand))], state.Rules) { Chops = chops };
            return new MoveResult(
                new RoundState(state.Rules, seats, turnSeat: null, play, seat, onTableIsAChop: chop is not null, chops, outcome),
                Refusal: null,
                [new RoundFinished(outcome)]) { Chop = chop };
        }

        var next = NextSeatInTrick(seats, index);
        return new MoveResult(
            new RoundState(state.Rules, seats, next, play, seat, onTableIsAChop: chop is not null, chops, outcome: null),
            Refusal: null,
            [new CardsPlayed(seat, play, left.Count, next)]) { Chop = chop };
    }

    private static MoveResult TakePass(RoundState state, int seat)
    {
        var index = IndexOf(state.Seats, seat);
        var seats = state.Seats.SetItem(index, state.Seats[index] with { HasPassed = true });
        var leader = state.OnTableSeat ?? throw new InvalidOperationException("A play on the table has a seat that played it.");

        if (seats.All(s => s.HasPassed || s.Seat == leader))
        {
            ImmutableArray<SeatState> cleared = [.. seats.Select(s => s with { HasPassed = false })];
            return new MoveResult(
                new RoundState(state.Rules, cleared, leader, onTable: null, onTableSeat: null, onTableIsAChop: false, state.Chops, outcome: null),
                Refusal: null,
                [new TurnPassed(seat, leader), new TrickReset(leader)]);
        }

        var next = NextSeatInTrick(seats, index);
        return new MoveResult(
            new RoundState(state.Rules, seats, next, state.OnTable, state.OnTableSeat, state.OnTableIsAChop, state.Chops, outcome: null),
            Refusal: null,
            [new TurnPassed(seat, next)]);
    }

    // The next seat, in ascending order and around, that has not passed in this trick.
    private static int NextSeatInTrick(ImmutableArray<SeatState> seats, int from)
    {
        for (var step = 1; step < seats.Length; step++)
        {
            var candidate = seats[(from + step) % seats.Length];
            if (!candidate.HasPassed)
            {
                return candidate.Seat;
            }
        }

        throw new InvalidOperationException("No seat is left to answer: the trick should have been reset.");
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

    private static MoveResult Refused(RoundState state, MoveRefusal refusal) => new(state, refusal, []);
}
