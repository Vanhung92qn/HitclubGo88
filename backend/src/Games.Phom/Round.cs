using System.Collections.Immutable;

namespace Games.Phom;

/// <summary>Why a move was refused. A refusal changes nothing; the server answers it with the client's error code (cmd 1).</summary>
public enum MoveRefusal
{
    /// <summary>The round is over.</summary>
    RoundFinished = 1,

    /// <summary>The seat was not dealt in.</summary>
    NotInRound = 2,

    /// <summary>Another seat is to act.</summary>
    NotYourTurn = 3,

    /// <summary>A draw or an eat when the seat already drew or ate this turn (or holds its tenth card from the deal).</summary>
    AlreadyTook = 4,

    /// <summary>A declaration, a lay, a send or a discard before the seat drew or ate.</summary>
    MustTakeFirst = 5,

    /// <summary>No card to eat: nobody has discarded yet, the last discard is the seat's own, or it is gone.</summary>
    NothingToEat = 6,

    /// <summary>
    /// The card makes no meld with the hand that keeps every eaten card layable — each in a meld of its own — or the seat
    /// has laid already.
    /// </summary>
    CannotEat = 7,

    /// <summary>"Ù" when the hand does not win: more than one card would be left over, or the seat has laid.</summary>
    CannotDeclare = 8,

    /// <summary>A lay outside the seat's laying turn, or a second one.</summary>
    NotLayingTurn = 9,

    /// <summary>The cards to lay are not melds with nothing over, leave an eaten card out of a meld, or leave the hand empty.</summary>
    CannotLay = 10,

    /// <summary>A send before laying, of no card, of a card that fits no meld of another seat, or of the whole hand.</summary>
    CannotSend = 11,

    /// <summary>A code that is no card (outside 0 to 51).</summary>
    UnknownCard = 12,

    /// <summary>The same card given twice.</summary>
    RepeatedCard = 13,

    /// <summary>A card the seat does not hold.</summary>
    CardNotHeld = 14,

    /// <summary>A discard of an eaten card, or of a card an eaten card needs for its meld.</summary>
    CannotDiscard = 15,

    /// <summary>A discard in the laying turn of a seat that has a meld to lay and has not laid it.</summary>
    MustLayFirst = 16,

    /// <summary>A discard of no card or of more than one.</summary>
    NotOneCard = 17,
}

/// <summary>The kinds of move; the values are the transcript's.</summary>
public enum MoveKind : byte
{
    /// <summary>"Bốc": the top card of the stock.</summary>
    Draw = 1,

    /// <summary>"Ăn": the card the seat before just discarded.</summary>
    Eat = 2,

    /// <summary>"Hạ": the seat's melds, onto the table, in its laying turn.</summary>
    Lay = 3,

    /// <summary>"Gửi": cards onto other seats' melds, once the seat has laid.</summary>
    Send = 4,

    /// <summary>"Đánh": one card, which ends the seat's turn.</summary>
    Discard = 5,

    /// <summary>"Báo ù": the hand wins.</summary>
    Declare = 6,
}

/// <summary>A move of a seat. <see cref="Cards"/> is empty for a draw, an eat and a declaration.</summary>
public readonly record struct Move
{
    private Move(MoveKind kind, CardSet cards) => (Kind, Cards) = (kind, cards);

    public static Move Draw => new(MoveKind.Draw, CardSet.Empty);

    public static Move Eat => new(MoveKind.Eat, CardSet.Empty);

    public static Move Declare => new(MoveKind.Declare, CardSet.Empty);

    public MoveKind Kind { get; }

    public CardSet Cards { get; }

    /// <summary>A lay of these cards; none asks the server to lay the best melds of the hand.</summary>
    public static Move Lay(CardSet cards) => new(MoveKind.Lay, cards);

    public static Move Send(CardSet cards) => new(MoveKind.Send, cards);

    public static Move Discard(Card card) => new(MoveKind.Discard, CardSet.Of(card));

    /// <summary>A move as the transcript keeps it; anything but its kinds and their cards is an error of the caller.</summary>
    public static Move Of(MoveKind kind, CardSet cards) => kind switch
    {
        MoveKind.Draw or MoveKind.Eat or MoveKind.Declare when cards.IsEmpty => new Move(kind, cards),
        MoveKind.Lay or MoveKind.Send or MoveKind.Discard => new Move(kind, cards),
        _ => throw new ArgumentException($"A {kind} carries no card.", nameof(cards)),
    };

    public override string ToString() => Cards.IsEmpty ? Kind.ToString() : $"{Kind} {Cards}";
}

/// <summary>Where the seat to act is in its turn.</summary>
public enum TurnStep
{
    /// <summary>It must draw or eat first.</summary>
    Take = 1,

    /// <summary>It drew or ate (or holds its tenth card from the deal): it may declare, lay, send, and ends with a discard.</summary>
    Act = 2,
}

/// <summary>
/// A card eaten: <paramref name="EaterSeat"/> took the card <paramref name="VictimSeat"/> had just discarded, and the
/// victim owes it <paramref name="PriceInStakes"/> stakes, whoever wins: the price the round's rules set
/// (<see cref="PhomRuleSet.EatPriceInStakes"/>). Nothing later cancels it; the round's one settlement pays it.
/// </summary>
/// <param name="IsFinal">The eat was in the eater's laying turn ("cây chốt").</param>
public sealed record Eat(int EaterSeat, int VictimSeat, Card Card, bool IsFinal, int PriceInStakes);

/// <summary>A seat during a round. Everything but <see cref="Hand"/> is public.</summary>
/// <param name="Hand">The cards it holds, eaten cards it has not laid included.</param>
/// <param name="Eaten">The cards it ate and has not laid yet: they stay in the hand and go into melds of their own.</param>
/// <param name="Discards">Its discards still on the table ("chiếu"), the oldest first. A discard eaten leaves it.</param>
/// <param name="LaidOrder">The place of its lay among the round's lays, 0 first; null until it lays.</param>
/// <param name="HasActed">It made a move of its own: from then on its dealt hand is no longer the hand it holds.</param>
public readonly record struct SeatState(int Seat, CardSet Hand, CardSet Eaten, ImmutableArray<Card> Discards, int? LaidOrder, bool HasActed)
{
    public bool HasLaid => LaidOrder is not null;

    /// <summary>Four discards on the table: the seat has no turn left — until one of them is eaten.</summary>
    public bool IsDone => Discards.Length >= Deal.TurnsPerSeat;
}

/// <summary>How a round ended.</summary>
public enum RoundEnding
{
    /// <summary>Every seat played its turns; the points of what is left decide.</summary>
    Played = 1,

    /// <summary>A seat declared a winning hand ("ù").</summary>
    Win = 2,

    /// <summary>A seat declared a dealt hand of no meld and no cạ ("ù khan").</summary>
    DryWin = 3,

    /// <summary>
    /// In its laying turn a seat laid down to the one card it would throw, under rules that make that a win
    /// (<see cref="PhomRuleSet.WinsWithOneCardLeft"/>). Its melds are on the table.
    /// </summary>
    LaidWin = 4,

    /// <summary>
    /// In its laying turn a seat sent down to the one card it would throw ("ù gửi"), under rules that make that a win
    /// (<see cref="PhomRuleSet.WinsWithOneCardLeft"/>). Its melds are on the table.
    /// </summary>
    SentWin = 5,
}

/// <summary>
/// What the client shows a seat at the end of a round (<c>255.ps[].fT</c>, AlonePhomFullScreenGameView.ts:2200). The
/// values are the client's.
/// </summary>
public enum ResultPlace
{
    /// <summary>No word: a seat that lost to a win and does not cover for the table.</summary>
    None = 0,

    /// <summary>"Nhì".</summary>
    Second = 2,

    /// <summary>"Ba".</summary>
    Third = 3,

    /// <summary>"Bét": the fourth of four seats that laid.</summary>
    Last = 4,

    /// <summary>"Móm": the seat never laid a meld.</summary>
    NoMeld = 5,

    /// <summary>"Ù Khan".</summary>
    DryWin = 6,

    /// <summary>"Ù Đền": a win that one seat pays for alone.</summary>
    CoveredWin = 7,

    /// <summary>"Ù Đền Tròn".</summary>
    CoveredFullWin = 8,

    /// <summary>"Ù Tròn": every card of the hand in a meld.</summary>
    FullWin = 9,

    /// <summary>"Ù".</summary>
    Win = 10,

    /// <summary>"Nhất".</summary>
    First = 11,

    /// <summary>"Đền Làng": the seat pays the whole table's share of a win.</summary>
    CoversTable = 12,

    /// <summary>
    /// "Xào Khan" — what it means was not decided; the owner keeps the value and it is never sent in the first release
    /// (2026-10-26).
    /// </summary>
    Undecided = 13,
}

/// <summary>A seat at the end of a round: what it still holds — public now — its points and the word it is shown.</summary>
public readonly record struct SeatResult(int Seat, CardSet Hand, int Points, ResultPlace Place, bool HasLaid);

/// <summary>
/// How a round ended. Only the rules make one: an outcome that exists is the end of a round the rules played, so what is
/// built from one cannot show the cards of a round that still goes on. Everything here is public.
/// </summary>
public sealed record RoundOutcome
{
    internal RoundOutcome(
        RoundEnding ending, int winnerSeat, int finishingSeat, int? coveringSeat, ImmutableArray<Meld> winningMelds, Card? lastDiscard,
        ImmutableArray<SeatResult> seats, ImmutableArray<Eat> eats, ImmutableArray<LaidMeld> table, PhomRuleSet rules)
    {
        Rules = rules;
        Ending = ending;
        WinnerSeat = winnerSeat;
        FinishingSeat = finishingSeat;
        CoveringSeat = coveringSeat;
        WinningMelds = winningMelds;
        LastDiscard = lastDiscard;
        Seats = seats;
        Eats = eats;
        Table = table;
    }

    /// <summary>The rules the round was played under: they price it (<see cref="Settlement.Settle"/>).</summary>
    public PhomRuleSet Rules { get; }

    public RoundEnding Ending { get; }

    /// <summary>"Nhất", or the seat that declared.</summary>
    public int WinnerSeat { get; }

    /// <summary>The seat whose move ended the round: the one that declared, or the one that threw the last card.</summary>
    public int FinishingSeat { get; }

    /// <summary>
    /// The seat that pays the whole table's share of a win ("đền làng"): the seat the round's rules name
    /// (<see cref="PhomRuleSet.CoveringSeat"/>). Null when nobody covers.
    /// </summary>
    public int? CoveringSeat { get; }

    /// <summary>
    /// The winner's melds after a declared win ("ù"); empty otherwise: a dry win has none, and the melds of a win by a lay or a
    /// send are on the table (<see cref="Table"/>).
    /// </summary>
    public ImmutableArray<Meld> WinningMelds { get; }

    /// <summary>The card whose discard ended a round that was played out; null after a declaration.</summary>
    public Card? LastDiscard { get; }

    /// <summary>By ascending seat.</summary>
    public ImmutableArray<SeatResult> Seats { get; }

    /// <summary>Every eat of the round, in order: the settlement pays each.</summary>
    public ImmutableArray<Eat> Eats { get; }

    /// <summary>The melds on the table at the end, sends included.</summary>
    public ImmutableArray<LaidMeld> Table { get; }

    public SeatResult SeatOf(int seat) => Seats.Single(s => s.Seat == seat);
}

/// <summary>
/// A round at one moment. Immutable: a move gives a new state. It holds EVERY hand and the stock — it never leaves the
/// server whole. A seat may see its own hand; of the others what the table sees (<see cref="RoundView"/>).
/// </summary>
public sealed class RoundState
{
    internal RoundState(
        PhomRuleSet rules, ImmutableArray<SeatState> seats, int? turnSeat, TurnStep step, bool layingTurn, MoveKind? lastMove, ImmutableArray<Card> stock,
        ImmutableArray<LaidMeld> table, (int Seat, Card Card)? lastDiscard, ImmutableArray<Eat> eats, RoundOutcome? outcome, Card? drawn = null)
    {
        Rules = rules;
        Seats = seats;
        Drawn = drawn;
        TurnSeat = turnSeat;
        Step = step;
        IsLayingTurn = layingTurn;
        LastMove = lastMove;
        Stock = stock;
        Table = table;
        LastDiscard = lastDiscard;
        Eats = eats;
        Outcome = outcome;
    }

    /// <summary>The rules the round is played under, from its start to its end (<see cref="Round.Start"/>).</summary>
    public PhomRuleSet Rules { get; }

    /// <summary>By ascending seat, which is the order of play.</summary>
    public ImmutableArray<SeatState> Seats { get; }

    /// <summary>The seat to act; null once the round is over.</summary>
    public int? TurnSeat { get; }

    public TurnStep Step { get; }

    /// <summary>
    /// The seat to act started this turn with three discards on the table and has not laid: its fourth turn, the one it
    /// lays in ("hạ"). A card it eats in it is the final card ("cây chốt").
    /// </summary>
    public bool IsLayingTurn { get; }

    /// <summary>The last move of the seat to act in this turn; null before its first.</summary>
    public MoveKind? LastMove { get; }

    /// <summary>The cards left to draw, the next first. Secret.</summary>
    public ImmutableArray<Card> Stock { get; }

    /// <summary>Every meld laid, by its number.</summary>
    public ImmutableArray<LaidMeld> Table { get; }

    /// <summary>The last discard while it lies where it was thrown: the card the seat to act may eat.</summary>
    public (int Seat, Card Card)? LastDiscard { get; }

    /// <summary>Every eat so far, in order.</summary>
    public ImmutableArray<Eat> Eats { get; }

    /// <summary>The card the last move drew, when it was a draw: the drawer's alone to see. Null after any other move.</summary>
    public Card? Drawn { get; }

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

    public CardSet HandOf(int seat) => SeatOf(seat).Hand;
}

/// <summary>
/// What a move made happen, for the server to tell the table. One event is one thing to narrate; the notes say who may
/// be told what. Only the rules raise one.
/// </summary>
public abstract record RoundEvent;

/// <summary>
/// The cards are dealt and <see cref="FirstSeat"/> plays first, with ten. PRIVATE: each hand goes to its own seat only
/// (the client's <c>850</c> is built per seat).
/// </summary>
public sealed record RoundStarted : RoundEvent
{
    internal RoundStarted(ImmutableArray<SeatHand> hands, int firstSeat, int stockLeft, ImmutableArray<int> mayDeclare) =>
        (Hands, FirstSeat, StockLeft, MayDeclare) = (hands, firstSeat, stockLeft, mayDeclare);

    public ImmutableArray<SeatHand> Hands { get; }

    public int FirstSeat { get; }

    public int StockLeft { get; }

    /// <summary>The seats whose dealt hand already wins (the client's <c>850.cfl</c>, its own seat's only): a dry win, or the first seat's ten.</summary>
    public ImmutableArray<int> MayDeclare { get; }
}

/// <summary>
/// A seat drew. The card is PRIVATE to the drawer — everybody else learns that it drew, not what (<c>852</c> with
/// <c>cs</c> for the drawer only, AlonePhomMessageManager.ts:137-141).
/// </summary>
/// <param name="NoMeld">
/// Public: the seat is in its laying turn and has no meld to lay even with this card — it is "móm" (<c>852.mom</c>).
/// </param>
public sealed record CardDrawn : RoundEvent
{
    internal CardDrawn(int seat, Card card, int stockLeft, bool noMeld) => (Seat, Card, StockLeft, NoMeld) = (seat, card, stockLeft, noMeld);

    public int Seat { get; }

    public Card Card { get; }

    public int StockLeft { get; }

    public bool NoMeld { get; }
}

/// <summary>A seat ate the last discard. Public: the card eaten shows face up beside the eater.</summary>
public sealed record CardEaten : RoundEvent
{
    internal CardEaten(Eat eat) => Eat = eat;

    public Eat Eat { get; }
}

/// <summary>A seat laid its melds. Public.</summary>
public sealed record MeldsLaid : RoundEvent
{
    internal MeldsLaid(int seat, ImmutableArray<LaidMeld> melds) => (Seat, Melds) = (seat, melds);

    public int Seat { get; }

    /// <summary>The new melds, as laid.</summary>
    public ImmutableArray<LaidMeld> Melds { get; }
}

/// <summary>A seat sent cards onto other seats' melds. Public.</summary>
public sealed record CardsSent : RoundEvent
{
    internal CardsSent(int seat, ImmutableArray<SentCard> cards) => (Seat, Cards) = (seat, cards);

    public int Seat { get; }

    /// <summary>Each card and its meld, in the order they were placed.</summary>
    public ImmutableArray<SentCard> Cards { get; }
}

/// <summary>A seat discarded and the round goes on (the discard that ends a round is told by <see cref="RoundFinished"/>). Public.</summary>
public sealed record CardDiscarded : RoundEvent
{
    internal CardDiscarded(int seat, Card card, int nextSeat) => (Seat, Card, NextSeat) = (seat, card, nextSeat);

    public int Seat { get; }

    public Card Card { get; }

    /// <summary>The seat to act now.</summary>
    public int NextSeat { get; }
}

/// <summary>The round is over. Public, every hand included.</summary>
public sealed record RoundFinished : RoundEvent
{
    internal RoundFinished(RoundOutcome outcome) => Outcome = outcome;

    public RoundOutcome Outcome { get; }
}

/// <summary>A new round and what to tell the table: <see cref="RoundStarted"/>.</summary>
public sealed record RoundStart(RoundState State, ImmutableArray<RoundEvent> Events);

/// <summary>A move taken (<see cref="Refusal"/> null: the new state and its events) or refused (the same state, no event).</summary>
public sealed record MoveResult(RoundState State, MoveRefusal? Refusal, ImmutableArray<RoundEvent> Events)
{
    public bool Accepted => Refusal is null;
}

/// <summary>
/// The round as a pure state machine — the owner's rules of 2026-10-26 (docs/HOP-DONG-PHOM.md §8); what a version prices
/// and who covers the table are the round's rules (<see cref="PhomRuleSet"/>):
/// <list type="bullet">
/// <item>the first seat holds ten cards and starts by discarding; every other turn starts with a draw from the stock or
///   an eat of the card just discarded — when it makes a meld with the hand that keeps every eaten card layable, each in
///   a meld of its own;</item>
/// <item>a seat's laying turn is the one it starts with three discards on the table: it lays its melds (eaten cards
///   included) before it discards, may then send cards onto other seats' melds, and ends with its fourth discard;</item>
/// <item>a discard eaten leaves the table, so its owner plays one turn more ("không chuyển bài", owner 2026-10-26); the
///   round goes on until every seat has four discards on the table — the stock lasts exactly that long;</item>
/// <item>after a draw or an eat, a seat that has not laid may declare a hand with at most one card out of a meld
///   ("ù"); a seat that has not moved may declare a dealt hand of no meld and no cạ at any time ("ù khan");</item>
/// <item>under rules that let it (<see cref="PhomRuleSet.WinsWithOneCardLeft"/>), a lay or a send in a seat's laying turn
///   that leaves it one card wins; a lay or a send never leaves a seat no card.</item>
/// </list>
/// Turn clocks, readiness, seats coming and going are not rules: the server keeps them, and plays
/// <see cref="TimeoutMove"/> for a seat whose time ran out.
/// </summary>
public static class Round
{
    /// <summary>At most one card may be left out of a meld in a winning hand — the card left by a lay or a send that wins.</summary>
    private const int WinningDeadwood = 1;

    /// <summary>A round of <paramref name="deal"/>, played and then settled under <paramref name="rules"/>.</summary>
    public static RoundStart Start(Deal deal, PhomRuleSet rules)
    {
        ArgumentNullException.ThrowIfNull(deal);
        ArgumentNullException.ThrowIfNull(rules);
        ImmutableArray<SeatState> seats = [.. deal.Hands.Select(h => new SeatState(h.Seat, h.Hand, CardSet.Empty, [], LaidOrder: null, HasActed: false))];
        var mayDeclare = deal.Hands
            .Where(h => Melds.IsDryWin(h.Hand) || (h.Seat == deal.FirstSeat && Wins(h.Hand, CardSet.Empty) is not null))
            .Select(h => h.Seat)
            .ToImmutableArray();
        var state = new RoundState(rules, seats, deal.FirstSeat, TurnStep.Act, layingTurn: false, lastMove: null, deal.Stock, [], lastDiscard: null, [], outcome: null);
        return new RoundStart(state, [new RoundStarted(deal.Hands, deal.FirstSeat, deal.Stock.Length, mayDeclare)]);
    }

    /// <summary>
    /// Card codes as a player sent them, as a set. Anything wrong with them is a refusal, never an exception. No codes is
    /// the empty set.
    /// </summary>
    public static MoveRefusal? CardsOf(IReadOnlyList<int>? codes, out CardSet cards)
    {
        cards = CardSet.Empty;
        if (codes is null)
        {
            return null;
        }

        foreach (var code in codes)
        {
            if (code is < 0 or >= Card.DeckSize)
            {
                return MoveRefusal.UnknownCard;
            }

            var card = new Card(code);
            if (cards.Contains(card))
            {
                return MoveRefusal.RepeatedCard;
            }

            cards = cards.With(card);
        }

        return null;
    }

    /// <summary>Why the move cannot be made now, or null when it can.</summary>
    public static MoveRefusal? Check(RoundState state, int seat, Move move) => Try(state, seat, move).Refusal;

    /// <summary>Makes the move, or refuses it and changes nothing. Total: any seat and any move give a result, never an exception.</summary>
    public static MoveResult Apply(RoundState state, int seat, Move move)
    {
        ArgumentNullException.ThrowIfNull(state);
        return Try(state, seat, move);
    }

    /// <summary>
    /// The move the server makes for the seat to act when its time has run out — one move; the server asks again while
    /// the turn is still the seat's (owner decision 2026-10-26): a dry win when it has one; draw; declare when the hand
    /// wins; in the laying turn lay the melds that leave the fewest points; once laid send, one card at a time; then
    /// discard the highest card left out of a meld.
    /// </summary>
    public static Move TimeoutMove(RoundState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.TurnSeat is not { } seat)
        {
            throw new InvalidOperationException("The round is over: no seat is to act.");
        }

        var own = state.SeatOf(seat);
        if (!own.HasActed && Melds.IsDryWin(own.Hand))
        {
            return Move.Declare;
        }

        if (state.Step == TurnStep.Take)
        {
            return Move.Draw;
        }

        if (!own.HasLaid && Wins(own.Hand, own.Eaten) is not null)
        {
            return Move.Declare;
        }

        if (state.IsLayingTurn && !own.HasLaid && Melds.Best(own.Hand, own.Eaten) is { Melds.IsEmpty: false } best)
        {
            return Move.Lay(best.Melded);
        }

        if (own.HasLaid)
        {
            var targets = OthersMelds(state, seat);
            foreach (var card in Melds.Sendable(targets, own.Hand))
            {
                if (Melds.Place(targets, CardSet.Of(card)) is not null)
                {
                    return Move.Send(CardSet.Of(card));
                }
            }

            return Move.Discard(own.Hand.Highest);
        }

        var arrangement = Melds.Best(own.Hand, own.Eaten) ?? throw new InvalidOperationException("The eaten cards of a seat can always be laid.");
        return Move.Discard(arrangement.Deadwood.Highest);
    }

    /// <summary>
    /// What <paramref name="seat"/> may see of the round now: its own cards, and of the other seats only what the table
    /// sees. The one way a hand leaves a <see cref="RoundState"/> while its round is played. Only for a seat of the round.
    /// </summary>
    public static RoundView ViewOf(RoundState state, int seat)
    {
        ArgumentNullException.ThrowIfNull(state);
        var own = state.SeatOf(seat);
        var others = ImmutableArray.CreateBuilder<OtherSeat>(state.Seats.Length - 1);
        foreach (var other in state.Seats)
        {
            if (other.Seat != seat)
            {
                others.Add(new OtherSeat(other.Seat, other.Hand.Count, other.Discards, other.Eaten, other.HasLaid));
            }
        }

        var myTurn = state.TurnSeat == seat;
        var mayEat = myTurn && state.Step == TurnStep.Take && TakeEat(state, seat).Refusal is null;
        var acting = myTurn && state.Step == TurnStep.Act && !own.HasLaid;
        var wins = acting ? Wins(own.Hand, own.Eaten) : null;
        var best = Melds.Best(own.Hand, own.Eaten);
        var toLay = wins is not null ? wins.Melded
            : acting && state.IsLayingTurn && best is not null ? best.Melded
            : CardSet.Empty;
        var sendable = myTurn && state.Step == TurnStep.Act && own.HasLaid ? Melds.Sendable(OthersMelds(state, seat), own.Hand) : CardSet.Empty;
        ImmutableArray<Card> arranged = best is null ? [.. own.Hand] : [.. best.Melds.SelectMany(m => m.Cards), .. best.Deadwood];

        var lastMove = myTurn ? state.LastMove : null;
        return new RoundView(
            seat, own.Hand, own.Eaten, own.Discards, own.HasLaid, others.MoveToImmutable(), state.Table, state.Stock.Length, state.TurnSeat,
            state.Step, state.IsLayingTurn, lastMove, mayEat, !own.HasActed && Melds.IsDryWin(own.Hand), toLay, sendable, arranged)
        {
            LastDiscard = state.LastDiscard,
            Drawn = lastMove == MoveKind.Draw ? state.Drawn : null,
            LastEat = lastMove == MoveKind.Eat ? state.Eats[^1] : null,
        };
    }

    /// <summary>The round as everybody at the table sees it — a seat that only watches it, above all: no card a seat holds unseen.</summary>
    public static PublicView PublicOf(RoundState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return new PublicView(
            [.. state.Seats.Select(seat => new OtherSeat(seat.Seat, seat.Hand.Count, seat.Discards, seat.Eaten, seat.HasLaid))],
            state.Table,
            state.Stock.Length,
            state.TurnSeat);
    }

    /// <summary>The winning arrangement of a hand that has not laid — at most one card out of a meld — or null.</summary>
    internal static Arrangement? Wins(CardSet hand, CardSet eaten) =>
        Melds.Tightest(hand, eaten) is { } tightest && tightest.Deadwood.Count <= WinningDeadwood ? tightest : null;

    private static MoveResult Try(RoundState state, int seat, Move move)
    {
        if (state.IsFinished)
        {
            return Refused(state, MoveRefusal.RoundFinished);
        }

        if (IndexOf(state.Seats, seat) < 0)
        {
            return Refused(state, MoveRefusal.NotInRound);
        }

        // A dry win is the one move a seat may make out of its turn: the client offers it the moment the cards are dealt.
        var own = state.SeatOf(seat);
        if (move.Kind == MoveKind.Declare && !own.HasActed && Melds.IsDryWin(own.Hand))
        {
            return FinishWithWin(state, seat, RoundEnding.DryWin, [], MoveKind.Declare);
        }

        if (state.TurnSeat != seat)
        {
            return Refused(state, MoveRefusal.NotYourTurn);
        }

        return move.Kind switch
        {
            MoveKind.Draw => TakeDraw(state, seat),
            MoveKind.Eat => TakeEat(state, seat),
            MoveKind.Declare => TakeDeclare(state, seat),
            MoveKind.Lay => TakeLay(state, seat, move.Cards),
            MoveKind.Send => TakeSend(state, seat, move.Cards),
            MoveKind.Discard => TakeDiscard(state, seat, move.Cards),
            _ => Refused(state, MoveRefusal.MustTakeFirst),
        };
    }

    private static MoveResult TakeDraw(RoundState state, int seat)
    {
        if (state.Step != TurnStep.Take)
        {
            return Refused(state, MoveRefusal.AlreadyTook);
        }

        // At the start of a turn a card is always left to draw: the stock is the draws a round makes (Deal.StockSize).
        var card = state.Stock[0];
        var own = state.SeatOf(seat);
        var hand = own.Hand.With(card);
        var noMeld = state.IsLayingTurn && own.Eaten.IsEmpty && Melds.Best(hand, CardSet.Empty) is { Melds.IsEmpty: true };
        var seats = Replace(state.Seats, own with { Hand = hand, HasActed = true });
        var after = With(state, seats: seats, step: TurnStep.Act, lastMove: MoveKind.Draw, stock: state.Stock.RemoveAt(0), lastDiscard: null, drawn: card);
        return Taken(after, new CardDrawn(seat, card, after.Stock.Length, noMeld));
    }

    private static MoveResult TakeEat(RoundState state, int seat)
    {
        if (state.Step != TurnStep.Take)
        {
            return Refused(state, MoveRefusal.AlreadyTook);
        }

        if (state.LastDiscard is not { } discard || discard.Seat == seat)
        {
            return Refused(state, MoveRefusal.NothingToEat);
        }

        var own = state.SeatOf(seat);
        var hand = own.Hand.With(discard.Card);
        var eaten = own.Eaten.With(discard.Card);
        if (own.HasLaid || !Melds.CanLayEaten(hand, eaten))
        {
            return Refused(state, MoveRefusal.CannotEat);
        }

        var victim = state.SeatOf(discard.Seat);
        var eatenBefore = state.Eats.Count(e => e.EaterSeat == seat);
        var eat = new Eat(seat, discard.Seat, discard.Card, state.IsLayingTurn, state.Rules.EatPriceInStakes(eatenBefore, state.IsLayingTurn));
        var seats = Replace(state.Seats, own with { Hand = hand, Eaten = eaten, HasActed = true });
        seats = Replace(seats, victim with { Discards = victim.Discards.RemoveAt(victim.Discards.Length - 1) });
        var after = With(state, seats: seats, step: TurnStep.Act, lastMove: MoveKind.Eat, lastDiscard: null, eats: state.Eats.Add(eat));
        return Taken(after, new CardEaten(eat));
    }

    private static MoveResult TakeDeclare(RoundState state, int seat)
    {
        if (state.Step != TurnStep.Act)
        {
            return Refused(state, MoveRefusal.MustTakeFirst);
        }

        var own = state.SeatOf(seat);
        if (own.HasLaid || Wins(own.Hand, own.Eaten) is not { } wins)
        {
            return Refused(state, MoveRefusal.CannotDeclare);
        }

        return FinishWithWin(state, seat, RoundEnding.Win, wins.Melds, MoveKind.Declare);
    }

    private static MoveResult TakeLay(RoundState state, int seat, CardSet cards)
    {
        if (state.Step != TurnStep.Act)
        {
            return Refused(state, MoveRefusal.MustTakeFirst);
        }

        var own = state.SeatOf(seat);
        if (!state.IsLayingTurn || own.HasLaid)
        {
            return Refused(state, MoveRefusal.NotLayingTurn);
        }

        if (!own.Hand.ContainsAll(cards))
        {
            return Refused(state, MoveRefusal.CardNotHeld);
        }

        // No cards: the seat asks the server to lay for it (the client allows it when the seat has eaten,
        // AlonePhomFullScreenGameView.ts:2524-2531). The eaten cards are laid whether they were sent or not.
        var laid = cards.IsEmpty ? Melds.Best(own.Hand, own.Eaten)?.Melded ?? CardSet.Empty : cards.Union(own.Eaten);
        if (laid.IsEmpty || laid == own.Hand || Melds.Partition(laid, own.Eaten) is not { } melds)
        {
            return Refused(state, MoveRefusal.CannotLay);
        }

        var nextId = state.Table.Length + 1;
        ImmutableArray<LaidMeld> added = [.. melds.Select((meld, i) => new LaidMeld(nextId + i, seat, meld))];
        var order = state.Seats.Count(s => s.HasLaid);
        var seats = Replace(state.Seats, own with { Hand = own.Hand.Except(laid), Eaten = CardSet.Empty, LaidOrder = order });
        var after = With(state, seats: seats, lastMove: MoveKind.Lay, table: state.Table.AddRange(added));
        return WithOneCardLeft(after, seat, new MeldsLaid(seat, added), RoundEnding.LaidWin);
    }

    private static MoveResult TakeSend(RoundState state, int seat, CardSet cards)
    {
        if (state.Step != TurnStep.Act)
        {
            return Refused(state, MoveRefusal.MustTakeFirst);
        }

        var own = state.SeatOf(seat);
        if (!own.Hand.ContainsAll(cards))
        {
            return Refused(state, MoveRefusal.CardNotHeld);
        }

        var targets = OthersMelds(state, seat);
        if (!own.HasLaid || cards.IsEmpty || cards.Count >= own.Hand.Count || Melds.Place(targets, cards) is not { } sent)
        {
            return Refused(state, MoveRefusal.CannotSend);
        }

        var table = state.Table;
        foreach (var (meldId, card) in sent)
        {
            var index = table.IndexOf(table.Single(m => m.Id == meldId));
            table = table.SetItem(index, table[index] with { Meld = table[index].Meld.Extend(card) ?? throw new InvalidOperationException("A placed card extends its meld.") });
        }

        var seats = Replace(state.Seats, own with { Hand = own.Hand.Except(cards) });
        var after = With(state, seats: seats, lastMove: MoveKind.Send, table: table);
        return WithOneCardLeft(after, seat, new CardsSent(seat, sent), RoundEnding.SentWin);
    }

    // A lay or a send is told. Under rules where it wins (PhomRuleSet.WinsWithOneCardLeft), one that leaves the seat the one card
    // it would throw, in its laying turn, ends the round as well, told after it. A turn after the laying turn never wins so.
    private static MoveResult WithOneCardLeft(RoundState after, int seat, RoundEvent told, RoundEnding ending)
    {
        if (!after.Rules.WinsWithOneCardLeft || !after.IsLayingTurn || after.SeatOf(seat).Hand.Count != WinningDeadwood)
        {
            return Taken(after, told);
        }

        var won = FinishWithWin(after, seat, ending, [], after.LastMove);
        return won with { Events = won.Events.Insert(0, told) };
    }

    private static MoveResult TakeDiscard(RoundState state, int seat, CardSet cards)
    {
        if (state.Step != TurnStep.Act)
        {
            return Refused(state, MoveRefusal.MustTakeFirst);
        }

        if (cards.Count != 1)
        {
            return Refused(state, MoveRefusal.NotOneCard);
        }

        var own = state.SeatOf(seat);
        var card = cards.Lowest;
        if (!own.Hand.Contains(card))
        {
            return Refused(state, MoveRefusal.CardNotHeld);
        }

        if (state.IsLayingTurn && !own.HasLaid && Melds.Best(own.Hand, own.Eaten) is { Melds.IsEmpty: false })
        {
            return Refused(state, MoveRefusal.MustLayFirst);
        }

        if (own.Eaten.Contains(card) || !Melds.CanLayEaten(own.Hand.Without(card), own.Eaten))
        {
            return Refused(state, MoveRefusal.CannotDiscard);
        }

        var seats = Replace(state.Seats, own with { Hand = own.Hand.Without(card), Discards = own.Discards.Add(card), HasActed = true });
        if (NextToPlay(seats, seat) is not { } next)
        {
            return FinishPlayed(state, seats, card, seat);
        }

        var nextSeat = seats[IndexOf(seats, next)];
        var after = With(
            state, seats: seats, turnSeat: next, step: TurnStep.Take, layingTurn: nextSeat.Discards.Length == Deal.TurnsPerSeat - 1 && !nextSeat.HasLaid,
            lastMove: null, lastDiscard: (seat, card));
        return Taken(after, new CardDiscarded(seat, card, next));
    }

    // The next seat, in ascending order and around, with a turn left; the seat that just played comes last.
    private static int? NextToPlay(ImmutableArray<SeatState> seats, int from)
    {
        var index = IndexOf(seats, from);
        for (var step = 1; step <= seats.Length; step++)
        {
            var candidate = seats[(index + step) % seats.Length];
            if (!candidate.IsDone)
            {
                return candidate.Seat;
            }
        }

        return null;
    }

    // Every seat played its turns: the fewest points wins; equal points, the seat that laid first. A seat that never laid
    // is "móm" and comes after every seat that did; when no seat laid, the fewest points wins all the same, the lower seat
    // number breaking a tie (docs/HOP-DONG-PHOM.md §8.7).
    private static MoveResult FinishPlayed(RoundState state, ImmutableArray<SeatState> seats, Card lastDiscard, int lastSeat)
    {
        var laid = seats.Where(s => s.HasLaid).OrderBy(s => s.Hand.Points).ThenBy(s => s.LaidOrder).ToList();
        int winner;
        var places = new Dictionary<int, ResultPlace>();
        if (laid.Count > 0)
        {
            winner = laid[0].Seat;
            ResultPlace[] byPosition = [ResultPlace.First, ResultPlace.Second, ResultPlace.Third, ResultPlace.Last];
            for (var i = 0; i < laid.Count; i++)
            {
                places[laid[i].Seat] = byPosition[i];
            }
        }
        else
        {
            winner = seats.OrderBy(s => s.Hand.Points).ThenBy(s => s.Seat).First().Seat;
            places[winner] = ResultPlace.First;
        }

        ImmutableArray<SeatResult> results =
            [.. seats.Select(s => new SeatResult(s.Seat, s.Hand, s.Hand.Points, places.GetValueOrDefault(s.Seat, ResultPlace.NoMeld), s.HasLaid))];
        var outcome = new RoundOutcome(RoundEnding.Played, winner, lastSeat, coveringSeat: null, [], lastDiscard, results, state.Eats, state.Table, state.Rules);
        var after = new RoundState(state.Rules, seats, turnSeat: null, state.Step, state.IsLayingTurn, MoveKind.Discard, state.Stock, state.Table, lastDiscard: null, state.Eats, outcome);
        return Taken(after, new RoundFinished(outcome));
    }

    private static MoveResult FinishWithWin(RoundState state, int seat, RoundEnding ending, ImmutableArray<Meld> melds, MoveKind? finishingMove)
    {
        var own = state.SeatOf(seat);
        var full = ending == RoundEnding.Win && melds.Sum(m => m.Cards.Count) == own.Hand.Count;
        var covering = state.Rules.CoveringSeat(state, seat);

        var winnerPlace = ending == RoundEnding.DryWin ? ResultPlace.DryWin
            : covering is not null ? (full ? ResultPlace.CoveredFullWin : ResultPlace.CoveredWin)
            : full ? ResultPlace.FullWin : ResultPlace.Win;
        ImmutableArray<SeatResult> results = [.. state.Seats.Select(s => new SeatResult(
            s.Seat, s.Hand, s.Hand.Points, s.Seat == seat ? winnerPlace : s.Seat == covering ? ResultPlace.CoversTable : ResultPlace.None, s.HasLaid))];
        var outcome = new RoundOutcome(ending, seat, seat, covering, melds, lastDiscard: null, results, state.Eats, state.Table, state.Rules);
        var seats = Replace(state.Seats, own with { HasActed = true });
        var after = new RoundState(state.Rules, seats, turnSeat: null, state.Step, state.IsLayingTurn, finishingMove, state.Stock, state.Table, lastDiscard: null, state.Eats, outcome);
        return Taken(after, new RoundFinished(outcome));
    }

    private static ImmutableArray<LaidMeld> OthersMelds(RoundState state, int seat) => [.. state.Table.Where(m => m.Seat != seat)];

    private static RoundState With(
        RoundState state, ImmutableArray<SeatState>? seats = null, int? turnSeat = null, TurnStep? step = null, bool? layingTurn = null,
        MoveKind? lastMove = null, ImmutableArray<Card>? stock = null, ImmutableArray<LaidMeld>? table = null,
        (int Seat, Card Card)? lastDiscard = null, ImmutableArray<Eat>? eats = null, Card? drawn = null) =>
        new(
            state.Rules, seats ?? state.Seats, turnSeat ?? state.TurnSeat, step ?? state.Step, layingTurn ?? state.IsLayingTurn, lastMove, stock ?? state.Stock,
            table ?? state.Table, lastDiscard, eats ?? state.Eats, outcome: null, drawn);

    private static ImmutableArray<SeatState> Replace(ImmutableArray<SeatState> seats, SeatState seat) => seats.SetItem(IndexOf(seats, seat.Seat), seat);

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

    private static MoveResult Taken(RoundState state, RoundEvent told) => new(state, Refusal: null, [told]);

    private static MoveResult Refused(RoundState state, MoveRefusal refusal) => new(state, refusal, []);
}
