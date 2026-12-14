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

    /// <summary>
    /// Four pair-straights led on a free trick where the rules forbid it ("4 Đôi Thông không vô vòng tự do",
    /// <see cref="TienLenRules.FourPairStraightMayLead"/>). Never for rules that allow it.
    /// </summary>
    FourPairStraightLead = 11,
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
/// a single two, a pair of twos or a bomb. The chopped seat owes <paramref name="PriceInUnits"/> stakes, whoever wins the
/// round; nothing later cancels it, and it is paid in the round's one settlement — to the chopper, or, when the chop is
/// chopped in turn and the round's rules say so, to the last chopper of the chain (<see cref="TienLenRules.ChainedChops"/>).
/// </summary>
/// <param name="Chopped">What was on the table.</param>
/// <param name="PriceInUnits"><see cref="TienLenPrices.ChopPriceInUnits"/> of <paramref name="Chopped"/>, at the round's prices.</param>
public sealed record Chop(int ChopperSeat, int ChoppedSeat, Combination Chopped, int PriceInUnits)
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
/// finish, all thirteen after an instant win); for a round played until every place is taken, the places as well.
/// Everything here is public once the round is over.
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

    /// <summary>The winner's last play — first place's, in a round played on after it; null for an instant win.</summary>
    public Combination? FinishingPlay { get; }

    /// <summary>
    /// The play that ended the round: <see cref="FinishingPlay"/> in a round that ends at the first seat out; in a round played until
    /// every place is taken (<see cref="RoundEnding.AllPlaced"/>), the last play of the last seat to go out — first place's own when
    /// the first seat out ended it. Null for an instant win. Public: it was played on the table.
    /// </summary>
    public Combination? LastPlay { get; internal init; }

    /// <summary>The seat that made <see cref="LastPlay"/>: it went out with it. Null for an instant win.</summary>
    public int? LastPlaySeat { get; internal init; }

    /// <summary>By ascending seat.</summary>
    public ImmutableArray<SeatHand> Hands { get; }

    /// <summary>Every chop of the round, in the order they were made: the settlement pays each. None after an instant win.</summary>
    public ImmutableArray<Chop> Chops { get; internal init; } = [];

    /// <summary>The rules the round was played under: what <see cref="TienLenSettlement.Settle"/> charges by.</summary>
    public TienLenRules Rules { get; }

    /// <summary>
    /// A round played until every place is taken (<see cref="RoundEnding.AllPlaced"/>): every seat that was not knocked out,
    /// by its place — first place (<see cref="WinnerSeat"/>) first, the seat left holding cards, if any, last. Empty for a
    /// round that ends at the first seat out, and for an instant win.
    /// </summary>
    public ImmutableArray<int> Places { get; internal init; } = [];

    /// <summary>
    /// A round played until every place is taken: the seats knocked out when the first seat went out, because they had not
    /// played a card ("cóng") — ascending, below every place, each still holding thirteen cards. Empty otherwise.
    /// </summary>
    public ImmutableArray<int> NeverPlayed { get; internal init; } = [];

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
        RoundOutcome? outcome,
        ImmutableArray<int> placed = default,
        ImmutableArray<int> knockedOut = default,
        Combination? firstPlacePlay = null)
    {
        ArgumentNullException.ThrowIfNull(rules);
        if (onTableIsAChop && onTable is null)
        {
            throw new ArgumentException("Nothing on the table is no chop.", nameof(onTableIsAChop));
        }

        Placed = placed.IsDefault ? [] : placed;
        KnockedOut = knockedOut.IsDefault ? [] : knockedOut;
        FirstPlacePlay = firstPlacePlay;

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

    /// <summary>
    /// The seats that have played their last card while the round went on, in that order: first place first. Only a round
    /// played until every place is taken (<see cref="RoundEnding.AllPlaced"/>) goes on after one; a round that ends at the
    /// first seat out keeps this empty and names its winner in <see cref="Outcome"/>.
    /// </summary>
    public ImmutableArray<int> Placed { get; }

    /// <summary>
    /// The seats knocked out when the first seat went out, because they had not played a card ("cóng"), ascending: they
    /// still hold thirteen cards and take no part in the rest of the round. Empty in a round that ends at the first seat out.
    /// </summary>
    public ImmutableArray<int> KnockedOut { get; }

    /// <summary>First place's last play, once a seat has gone out and the round went on: whether it was the 3♠ alone.</summary>
    internal Combination? FirstPlacePlay { get; }

    /// <summary>
    /// Whether a seat still plays in the round: it holds cards and was not knocked out. Every seat does until the first goes
    /// out; only a round played until every place is taken goes on with seats that do not.
    /// </summary>
    public bool IsPlaying(int seat) => Round.Plays(Seats[Round.IndexOfSeat(Seats, seat)], KnockedOut);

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
/// (TienLenFullScreenGameView.ts:1013-1019). Always directly after the <see cref="TurnPassed"/> that caused it — except in
/// a round played until every place is taken (<see cref="RoundEnding.AllPlaced"/>), where a play may leave nobody to
/// answer it (every other seat still playing has passed): it then comes directly after that play's events, and the seat
/// that played leads again — or, when that seat went out, the next seat still playing does.
/// </summary>
public sealed record TrickReset : RoundEvent
{
    internal TrickReset(int leaderSeat) => LeaderSeat = leaderSeat;

    public int LeaderSeat { get; }
}

/// <summary>
/// A seat played its last card and the round goes on (<see cref="RoundEnding.AllPlaced"/>): it takes <see cref="Place"/>
/// and is out of the round. Public. Directly after the <see cref="CardsPlayed"/> of that play.
/// </summary>
public sealed record PlaceTaken : RoundEvent
{
    internal PlaceTaken(int seat, int place) => (Seat, Place) = (seat, place);

    public int Seat { get; }

    /// <summary>1 for first place.</summary>
    public int Place { get; }
}

/// <summary>
/// The first seat went out and these seats had not played a card ("cóng"): they are knocked out, below every place, and
/// take no part in the rest of the round. Public. Directly after the first <see cref="PlaceTaken"/>; when the same play
/// ends the round, the outcome alone says it (<see cref="RoundOutcome.NeverPlayed"/>).
/// </summary>
public sealed record NeverPlayedOut : RoundEvent
{
    internal NeverPlayedOut(ImmutableArray<int> seats) => Seats = seats;

    /// <summary>Ascending.</summary>
    public ImmutableArray<int> Seats { get; }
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
///   trên tay.") — or, where the rules play on until every place is taken (<see cref="RoundEnding.AllPlaced"/>), that
///   seat takes the next place and leaves the round, the seats that never played a card are knocked out when the first
///   goes, and the round ends when one seat at most still plays.</item>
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

        if (state.OnTable is not { } onTable)
        {
            return play.Kind == CombinationKind.FourPairStraight && !state.Rules.FourPairStraightMayLead ? MoveRefusal.FourPairStraightLead : null;
        }

        return play.Beats(onTable) ? null : MoveRefusal.DoesNotBeat;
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
            ? new Chop(seat, state.OnTableSeat ?? throw new InvalidOperationException("A play on the table has a seat that played it."), onTable, state.Rules.Prices.ChopPriceInUnits(onTable))
            {
                ChopsAChop = state.OnTableIsAChop,
            }
            : null;
        var chops = chop is null ? state.Chops : state.Chops.Add(chop);

        if (left.IsEmpty)
        {
            if (state.Rules.RoundEnding == RoundEnding.AllPlaced)
            {
                return TakeLastCards(state, seat, index, play, seats, chop, chops);
            }

            var outcome = new RoundOutcome(seat, instantWin: null, play, [.. seats.Select(s => new SeatHand(s.Seat, s.Hand))], state.Rules)
            {
                Chops = chops,
                LastPlay = play,
                LastPlaySeat = seat,
            };
            return new MoveResult(
                new RoundState(state.Rules, seats, turnSeat: null, play, seat, onTableIsAChop: chop is not null, chops, outcome),
                Refusal: null,
                [new RoundFinished(outcome)]) { Chop = chop };
        }

        if (NextSeatInTrick(seats, index, state.KnockedOut) is not { } next)
        {
            // Only once a seat is out of the round: every other seat still playing has passed, so nobody can answer the
            // play, and the seat that made it leads again.
            if (state.Rules.RoundEnding != RoundEnding.AllPlaced)
            {
                throw new InvalidOperationException("No seat is left to answer: the trick should have been reset.");
            }

            return new MoveResult(
                Cleared(state, seats, seat, chops, state.Placed, state.KnockedOut, state.FirstPlacePlay),
                Refusal: null,
                [new CardsPlayed(seat, play, left.Count, seat), new TrickReset(seat)]) { Chop = chop };
        }

        return new MoveResult(
            new RoundState(state.Rules, seats, next, play, seat, onTableIsAChop: chop is not null, chops, outcome: null, state.Placed, state.KnockedOut, state.FirstPlacePlay),
            Refusal: null,
            [new CardsPlayed(seat, play, left.Count, next)]) { Chop = chop };
    }

    // A round played until every place is taken: the seat takes the next place and leaves the round. The first to go out
    // knocks out every seat that has not played a card ("cóng": it still holds thirteen). The round ends when one seat at
    // most still plays; until then the play stays on the table — it can be beaten, and chopped (its seat pays the chop) —
    // and when nobody is left to answer it, the next seat still playing leads.
    private static MoveResult TakeLastCards(RoundState state, int seat, int index, Combination play, ImmutableArray<SeatState> seats, Chop? chop, ImmutableArray<Chop> chops)
    {
        var placed = state.Placed.Add(seat);
        var firstPlacePlay = state.FirstPlacePlay ?? play;
        var first = state.Placed.IsEmpty;
        ImmutableArray<int> knockedOut = first ? [.. seats.Where(s => s.Hand.Count == Deal.HandSize).Select(s => s.Seat)] : state.KnockedOut;
        ImmutableArray<int> playing = [.. seats.Where(s => Plays(s, knockedOut)).Select(s => s.Seat)];

        if (playing.Length <= 1)
        {
            var outcome = new RoundOutcome(placed[0], instantWin: null, firstPlacePlay, [.. seats.Select(s => new SeatHand(s.Seat, s.Hand))], state.Rules)
            {
                Chops = chops,
                Places = placed.AddRange(playing),
                NeverPlayed = knockedOut,
                LastPlay = play,
                LastPlaySeat = seat,
            };
            return new MoveResult(
                new RoundState(state.Rules, seats, turnSeat: null, play, seat, onTableIsAChop: chop is not null, chops, outcome, placed, knockedOut, firstPlacePlay),
                Refusal: null,
                [new RoundFinished(outcome)]) { Chop = chop };
        }

        var told = ImmutableArray.CreateBuilder<RoundEvent>(4);
        if (NextSeatInTrick(seats, index, knockedOut) is { } next)
        {
            told.Add(new CardsPlayed(seat, play, 0, next));
            Out(told, seat, placed.Length, first ? knockedOut : []);
            return new MoveResult(
                new RoundState(state.Rules, seats, next, play, seat, onTableIsAChop: chop is not null, chops, outcome: null, placed, knockedOut, firstPlacePlay),
                Refusal: null,
                told.ToImmutable()) { Chop = chop };
        }

        var leader = NextPlayingSeat(seats, index, knockedOut);
        told.Add(new CardsPlayed(seat, play, 0, leader));
        Out(told, seat, placed.Length, first ? knockedOut : []);
        told.Add(new TrickReset(leader));
        return new MoveResult(Cleared(state, seats, leader, chops, placed, knockedOut, firstPlacePlay), Refusal: null, told.ToImmutable()) { Chop = chop };
    }

    private static void Out(ImmutableArray<RoundEvent>.Builder told, int seat, int place, ImmutableArray<int> knockedOutNow)
    {
        told.Add(new PlaceTaken(seat, place));
        if (!knockedOutNow.IsEmpty)
        {
            told.Add(new NeverPlayedOut(knockedOutNow));
        }
    }

    // A new trick: nothing on the table, no pass remembered, the leader to play.
    private static RoundState Cleared(
        RoundState state, ImmutableArray<SeatState> seats, int leader, ImmutableArray<Chop> chops, ImmutableArray<int> placed, ImmutableArray<int> knockedOut, Combination? firstPlacePlay) =>
        new(state.Rules, [.. seats.Select(s => s with { HasPassed = false })], leader, onTable: null, onTableSeat: null, onTableIsAChop: false, chops, outcome: null, placed, knockedOut, firstPlacePlay);

    private static MoveResult TakePass(RoundState state, int seat)
    {
        var index = IndexOf(state.Seats, seat);
        var seats = state.Seats.SetItem(index, state.Seats[index] with { HasPassed = true });
        var leader = state.OnTableSeat ?? throw new InvalidOperationException("A play on the table has a seat that played it.");

        if (seats.All(s => s.HasPassed || s.Seat == leader || !Plays(s, state.KnockedOut)))
        {
            // The trick's winner leads — or, when it has gone out with that play, the next seat still playing.
            var leaderIndex = IndexOf(seats, leader);
            var leads = Plays(seats[leaderIndex], state.KnockedOut) ? leader : NextPlayingSeat(seats, leaderIndex, state.KnockedOut);
            return new MoveResult(
                Cleared(state, seats, leads, state.Chops, state.Placed, state.KnockedOut, state.FirstPlacePlay),
                Refusal: null,
                [new TurnPassed(seat, leads), new TrickReset(leads)]);
        }

        var next = NextSeatInTrick(seats, index, state.KnockedOut) ?? throw new InvalidOperationException("No seat is left to answer: the trick should have been reset.");
        return new MoveResult(
            new RoundState(state.Rules, seats, next, state.OnTable, state.OnTableSeat, state.OnTableIsAChop, state.Chops, outcome: null, state.Placed, state.KnockedOut, state.FirstPlacePlay),
            Refusal: null,
            [new TurnPassed(seat, next)]);
    }

    /// <summary>Whether the seat still plays: it holds cards and was not knocked out.</summary>
    internal static bool Plays(SeatState seat, ImmutableArray<int> knockedOut) => !seat.Hand.IsEmpty && !knockedOut.Contains(seat.Seat);

    internal static int IndexOfSeat(ImmutableArray<SeatState> seats, int seat) =>
        IndexOf(seats, seat) is var index and >= 0 ? index : throw new ArgumentException($"Seat {seat} is not in the round.", nameof(seat));

    // The next seat, in ascending order and around, that still plays and has not passed in this trick; null for none.
    private static int? NextSeatInTrick(ImmutableArray<SeatState> seats, int from, ImmutableArray<int> knockedOut)
    {
        for (var step = 1; step < seats.Length; step++)
        {
            var candidate = seats[(from + step) % seats.Length];
            if (!candidate.HasPassed && Plays(candidate, knockedOut))
            {
                return candidate.Seat;
            }
        }

        return null;
    }

    // The next seat, in ascending order and around, that still plays.
    private static int NextPlayingSeat(ImmutableArray<SeatState> seats, int from, ImmutableArray<int> knockedOut)
    {
        for (var step = 1; step < seats.Length; step++)
        {
            var candidate = seats[(from + step) % seats.Length];
            if (Plays(candidate, knockedOut))
            {
                return candidate.Seat;
            }
        }

        throw new InvalidOperationException("No seat still plays: the round should have ended.");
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
