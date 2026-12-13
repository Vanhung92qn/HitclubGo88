using System.Collections.Immutable;

namespace Games.SamLoc;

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

    /// <summary>The cards make none of the shapes.</summary>
    NotACombination = 8,

    /// <summary>The play does not beat what is on the table.</summary>
    DoesNotBeat = 9,

    /// <summary>A pass with nothing on the table: the seat leads and must play.</summary>
    MustLead = 10,

    /// <summary>A play the round's rules do not let open a trick: under FoursOnly two fours of a kind, only a play on a pair of twos (owner, answer S12).</summary>
    CannotLead = 11,

    /// <summary>A play or a pass while the seats still say whether they declare Sâm.</summary>
    StillDeclaring = 12,

    /// <summary>An answer to "Báo Sâm?" once the play has started.</summary>
    DeclaringOver = 13,

    /// <summary>A second answer of the same seat.</summary>
    AlreadyAnswered = 14,

    /// <summary>A declaration when another seat has declared already: one seat declares at most.</summary>
    SamTaken = 15,

    /// <summary>
    /// Three pairs in a row whose top pair is twos (K-K-A-A-2-2) played on lower three pairs in a row, under PairStraights: the
    /// gen-B client never sends it — its PLAY button sends six cards on a table only when getRecommendCards gives all six back
    /// (SamLocRemakeController.ts:1149-1151), and getHigherThreePairs passes over a top pair of twos
    /// (SamLocRemakeGetCardsHeigherHelper.ts:169) —, so no seat may (lead cổng, 2026-12-13). It leads, and four pairs in a row
    /// with twos beat as any other (getHigherFourPairs, :192-219).
    /// </summary>
    ThreePairStraightWithTwos = 16,

    /// <summary>
    /// Four pairs in a row with twos on top (Q-Q-K-K-A-A-2-2) played on three pairs in a row below Q-Q-K-K-A-A, under
    /// PairStraights: on three pairs in a row the gen-B client suggests the higher three pairs inside four pairs before the four
    /// pairs themselves (SamLocRemakeRecommendCardsHelper.ts:23-30), here Q-Q-K-K-A-A — K-K-A-A-2-2 has twos on top
    /// (SamLocRemakeGetCardsHeigherHelper.ts:169) —, so the twos stay dark and a dark card is never picked (GameCardSprite.ts:413).
    /// Only the four twos would light them, and they win at the deal: no player can send it; no seat may (lead cổng, 2026-12-13,
    /// option A).
    /// </summary>
    FourPairStraightWithTwosOnLowerThreePairs = 17,

    /// <summary>
    /// Four pairs in a row below Q-Q-K-K-A-A-2-2 played on three pairs in a row from the same lowest pair, under PairStraights:
    /// the client suggests the three pairs from the next rank up inside them (SamLocRemakeGetCardsHeigherHelper.ts:168-187), so
    /// the lowest pair stays dark unless four pairs from the rank below light it, and with the three pairs above lighting the rest
    /// that is a hand of five pairs in a row, which wins at the deal. Refused whatever the rest of the hand, so that the rules ask
    /// of the play and the table alone (lead cổng, 2026-12-13, option A).
    /// </summary>
    FourPairStraightFromTheTablesLowestPair = 18,
}

/// <summary>Where a round is.</summary>
public enum RoundPhase : byte
{
    /// <summary>
    /// Dealt: each seat may say whether it declares Sâm ("Báo Sâm") — the client's two buttons and its bar of <c>tfbs</c>
    /// (SamFullScreenGameView.ts:1340-1356). Nobody plays. The server ends it (<see cref="Round.OpenPlay"/>).
    /// </summary>
    Declaring = 1,

    /// <summary>The seats play in turn.</summary>
    Playing = 2,

    /// <summary>Over: <see cref="SamLocRoundState.Outcome"/> says how.</summary>
    Finished = 3,
}

/// <summary>What a seat said when it was asked whether it declares Sâm.</summary>
public enum SamAnswer : byte
{
    /// <summary>Nothing (yet): when the play starts that is "no".</summary>
    None = 0,

    /// <summary>"Không Sâm" (<c>704 {ib: false}</c>): the table is told (<c>702</c>, "Huỷ Sâm").</summary>
    Declined = 1,

    /// <summary>"Báo Sâm" (<c>704 {ib: true}</c>): the seat leads and must win every trick.</summary>
    Declared = 2,
}

/// <summary>What a move is.</summary>
public enum MoveKind : byte
{
    /// <summary>A pass ("Bỏ lượt", <c>706</c>).</summary>
    Pass = 0,

    /// <summary>A play of cards ("Đánh", <c>705</c>).</summary>
    Play = 1,

    /// <summary>"Không Sâm" (<c>704 {ib: false}</c>).</summary>
    Decline = 2,

    /// <summary>"Báo Sâm" (<c>704 {ib: true}</c>).</summary>
    Declare = 3,
}

/// <summary>A move of a seat: an answer while the seats are asked whether they declare Sâm, then a play or a pass.</summary>
public readonly record struct Move
{
    private Move(MoveKind kind, CardSet cards) => (Kind, Cards) = (kind, cards);

    public static Move Pass => default;

    public static Move Decline => new(MoveKind.Decline, CardSet.Empty);

    public static Move Declare => new(MoveKind.Declare, CardSet.Empty);

    public MoveKind Kind { get; }

    /// <summary>The cards played; empty for any other move.</summary>
    public CardSet Cards { get; }

    public bool IsPass => Kind == MoveKind.Pass;

    public bool IsAnswer => Kind is MoveKind.Decline or MoveKind.Declare;

    public static Move Play(CardSet cards) =>
        cards.IsEmpty ? throw new ArgumentException("A play has at least one card; a pass is Move.Pass.", nameof(cards)) : new Move(MoveKind.Play, cards);

    public override string ToString() => Kind == MoveKind.Play ? $"Play {Cards}" : Kind.ToString();
}

/// <summary>
/// A chop (<see cref="SamLocRules.IsChopOf"/>) — at Sunwin "Tứ quý chém 2": <paramref name="ChopperSeat"/> played a four of
/// a kind on a single two of <paramref name="ChoppedSeat"/>, or two fours of a kind on its pair of twos. The chopped seat owes
/// <paramref name="PriceInCards"/> stakes whoever wins the round — to the chopper, or to the last chopper of a chain where
/// the rules say so (<see cref="SamLocRules.ChainedChops"/>); it is told at once (<c>703 fP.mX</c>) and paid in the round's
/// one settlement (owner, answer S8). Never in a round where a seat declared Sâm (answer S11).
/// </summary>
/// <param name="Chopped">What was on the table: at Sunwin a single two or a pair of twos.</param>
/// <param name="PriceInCards"><see cref="SamLocRules.ChopPriceInCards"/> of <paramref name="Chopped"/>, by the round's rules: zero for a chop that costs nothing.</param>
public sealed record Chop(int ChopperSeat, int ChoppedSeat, Combination Chopped, int PriceInCards)
{
    /// <summary>
    /// Whether <see cref="Chop.Chopped"/> was itself a chop — the play of the chop just before, by <see cref="Chop.ChoppedSeat"/>:
    /// this chop is then a link of a chain (<see cref="ChainedChopPayee"/>). Never at Sunwin, where nothing chops a chop.
    /// </summary>
    public bool ChopsAChop { get; init; }
}

/// <summary>A seat during a round: what it holds, whether it has passed in the current trick, and its answer to "Báo Sâm?".</summary>
public readonly record struct SeatState(int Seat, CardSet Hand, bool HasPassed, SamAnswer Answer);

/// <summary>How a round ended — what decides who pays whom (<see cref="Settlement"/>).</summary>
public enum RoundEnding : byte
{
    /// <summary>A seat won at the deal (<see cref="InstantWinKind"/>): nobody played.</summary>
    InstantWin = 1,

    /// <summary>A seat played its last card ("về"), nobody declared: every other seat pays for what it holds.</summary>
    WentOut = 2,

    /// <summary>
    /// A seat went out on a play with a two in it: "nếu người chơi về nhất bằng quân 2 sẽ bị tính là 'Thối 2'", "Về nhất
    /// bằng 2 sẽ bị tính đền 15 lá" — it pays every other seat (owner, answer S6).
    /// </summary>
    WentOutOnTwo = 3,

    /// <summary>
    /// A seat went out on its last card right after the seat before it let it ("Báo 1: Người giữ cửa … có bài nhưng không
    /// bắt sẽ bị bắt đền 15 lá"): that seat — the gatekeeper — pays for every loser (owner, answer S7).
    /// </summary>
    GatekeeperPays = 4,

    /// <summary>The seat that declared Sâm went out without anybody beating it: "Báo Sâm … ăn 20 lá".</summary>
    SamWon = 5,

    /// <summary>A seat beat the declarer's play: "Khi người chơi báo sâm có người bắt được thua 20 lá". The round ends there.</summary>
    SamBlocked = 6,
}

/// <summary>
/// How a round ended, and every seat's cards at that moment. Everything here is public once the round is over.
/// <para>
/// Only the rules make one, and nobody outside them changes one: an outcome that exists is the end of a round the rules
/// played. So what is built from an outcome — the result's frame — cannot show the cards of a round that still goes on.
/// </para>
/// </summary>
public sealed record RoundOutcome
{
    internal RoundOutcome(
        RoundEnding ending, int? finisherSeat, Combination? finishingPlay, SeatInstantWin? instantWin, int? declarerSeat, int? gatekeeperSeat, ImmutableArray<SeatHand> hands, SamLocRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        Ending = ending;
        FinisherSeat = finisherSeat;
        FinishingPlay = finishingPlay;
        InstantWin = instantWin;
        DeclarerSeat = declarerSeat;
        GatekeeperSeat = gatekeeperSeat;
        Hands = hands;
        Rules = rules;
    }

    public RoundEnding Ending { get; }

    /// <summary>
    /// The seat whose play ended the round: the seat that went out, or the seat that blocked a declaration. Null after
    /// an instant win.
    /// </summary>
    public int? FinisherSeat { get; }

    /// <summary>The play that ended the round; null after an instant win.</summary>
    public Combination? FinishingPlay { get; }

    /// <summary>The seat that won at the deal, and with what; null for a round that was played.</summary>
    public SeatInstantWin? InstantWin { get; }

    /// <summary>The seat that declared Sâm, or null.</summary>
    public int? DeclarerSeat { get; }

    /// <summary>The seat that let the seat after it go out (<see cref="RoundEnding.GatekeeperPays"/>), or null.</summary>
    public int? GatekeeperSeat { get; }

    /// <summary>
    /// The seat paid at the end of the round: the instant winner, the seat that went out, the declarer that won, the seat
    /// that blocked the declarer. Null when the round has nobody to collect: the seat that went out on a two pays the
    /// others.
    /// </summary>
    public int? WinnerSeat => Ending switch
    {
        RoundEnding.InstantWin => InstantWin?.Seat,
        RoundEnding.WentOutOnTwo => null,
        _ => FinisherSeat,
    };

    /// <summary>By ascending seat: what each seat holds at the end — all ten cards after an instant win.</summary>
    public ImmutableArray<SeatHand> Hands { get; }

    /// <summary>Every chop of the round, in the order they were made: the settlement pays each.</summary>
    public ImmutableArray<Chop> Chops { get; internal init; } = [];

    /// <summary>The rules the round was played under: what it is settled by (<see cref="Settlement.Settle"/>).</summary>
    public SamLocRules Rules { get; }
}

/// <summary>
/// A round at one moment. Immutable: a move gives a new state. It holds EVERY hand — it never leaves the server whole. A
/// seat may see its own hand, how many cards the others hold, the answers to "Báo Sâm?", <see cref="OnTable"/>, who
/// has passed and whose turn it is; the other hands become public only in <see cref="Outcome"/>.
/// </summary>
public sealed class SamLocRoundState
{
    internal SamLocRoundState(
        SamLocRules rules,
        ImmutableArray<SeatState> seats,
        RoundPhase phase,
        int firstSeat,
        int? declarerSeat,
        int? turnSeat,
        Combination? onTable,
        int? onTableSeat,
        int? gatekeeperAtFault,
        ImmutableArray<Chop> chops,
        RoundOutcome? outcome,
        bool onTableIsAChop = false)
    {
        ArgumentNullException.ThrowIfNull(rules);
        Rules = rules;
        Seats = seats;
        Phase = phase;
        FirstSeat = firstSeat;
        DeclarerSeat = declarerSeat;
        TurnSeat = turnSeat;
        OnTable = onTable;
        OnTableSeat = onTableSeat;
        GatekeeperAtFault = gatekeeperAtFault;
        Chops = chops;
        Outcome = outcome;
        OnTableIsAChop = onTable is not null && onTableIsAChop;
    }

    /// <summary>The rules the round is played under, from its start to its end.</summary>
    public SamLocRules Rules { get; }

    /// <summary>By ascending seat, which is the order of play: "người chơi được đánh ngược chiều kim đồng hồ".</summary>
    public ImmutableArray<SeatState> Seats { get; }

    public RoundPhase Phase { get; }

    /// <summary>The deal's first seat: who leads when nobody declares.</summary>
    public int FirstSeat { get; }

    /// <summary>The seat that declared Sâm, or null.</summary>
    public int? DeclarerSeat { get; }

    /// <summary>The seat to act; null while the seats are asked whether they declare, and once the round is over.</summary>
    public int? TurnSeat { get; }

    /// <summary>The play to beat; null when the seat to act leads a new trick.</summary>
    public Combination? OnTable { get; }

    /// <summary>The seat that played <see cref="OnTable"/>.</summary>
    public int? OnTableSeat { get; }

    /// <summary>Whether <see cref="OnTable"/> was a chop: a chop of it is then a link of a chain (<see cref="Chop.ChopsAChop"/>).</summary>
    public bool OnTableIsAChop { get; }

    /// <summary>
    /// The seat whose move — the LAST move of the round — let the seat after it, which holds one card, go out: it led a
    /// single that is not its highest, or passed on a single it could beat ("Báo 1", owner, answer S7). Should the very
    /// next move be that seat going out, this seat pays (<see cref="RoundEnding.GatekeeperPays"/>). Any other next move
    /// forgets it. Never in a round where a seat declared.
    /// </summary>
    public int? GatekeeperAtFault { get; }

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
/// The cards are dealt and the seats are asked whether they declare Sâm. PRIVATE: each hand goes to its own seat only;
/// the others learn that the seat holds ten cards and nothing else (the client's <c>700</c> is built per recipient).
/// </summary>
public sealed record RoundStarted : RoundEvent
{
    internal RoundStarted(ImmutableArray<SeatHand> hands) => Hands = hands;

    public ImmutableArray<SeatHand> Hands { get; }
}

/// <summary>A seat said "Không Sâm". Public (<c>702</c>: the client shows "Huỷ Sâm" at that seat).</summary>
public sealed record SamDeclined : RoundEvent
{
    internal SamDeclined(int seat) => Seat = seat;

    public int Seat { get; }
}

/// <summary>A seat declared Sâm. Public — told when the play starts (<see cref="PlayOpened"/>), by no frame of its own.</summary>
public sealed record SamDeclared : RoundEvent
{
    internal SamDeclared(int seat) => Seat = seat;

    public int Seat { get; }
}

/// <summary>
/// The seats were asked, and the play starts: <see cref="LeaderSeat"/> leads — the declarer when a seat declared
/// (<see cref="DeclarerSeat"/>), the deal's first seat otherwise. Public (<c>703</c> without <c>fP</c>).
/// </summary>
public sealed record PlayOpened : RoundEvent
{
    internal PlayOpened(int leaderSeat, int? declarerSeat) => (LeaderSeat, DeclarerSeat) = (leaderSeat, declarerSeat);

    public int LeaderSeat { get; }

    public int? DeclarerSeat { get; }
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
/// Public — and nothing to send: the client clears its table by counting pass frames (SamFullScreenGameView.ts:1116-1135).
/// Always directly after the <see cref="TurnPassed"/> that caused it.
/// </summary>
public sealed record TrickReset : RoundEvent
{
    internal TrickReset(int leaderSeat) => LeaderSeat = leaderSeat;

    public int LeaderSeat { get; }
}

/// <summary>The round is over. Public, every hand included.</summary>
public sealed record RoundFinished : RoundEvent
{
    internal RoundFinished(RoundOutcome outcome) => Outcome = outcome;

    public RoundOutcome Outcome { get; }
}

/// <summary>A new round and what to tell the table: <see cref="RoundStarted"/>, or <see cref="RoundFinished"/> alone for an instant win.</summary>
public sealed record RoundStart(SamLocRoundState State, ImmutableArray<RoundEvent> Events);

/// <summary>A move taken (<see cref="Refusal"/> null: the new state and its events) or refused (the same state, no event).</summary>
public sealed record MoveResult(SamLocRoundState State, MoveRefusal? Refusal, ImmutableArray<RoundEvent> Events)
{
    public bool Accepted => Refusal is null;

    /// <summary>
    /// The chop this move made, or null: set for a play that chopped twos — the play that ends the round included. On a
    /// play that does not end the round its price goes on that play's own frame (<c>703 fP.mX</c> = the price × the stake);
    /// the play that ends the round shows it in the nets of the result alone.
    /// </summary>
    public Chop? Chop { get; init; }
}

/// <summary>
/// The round as a pure state machine — the rule sheet's "CÁCH CHƠI" (lc_sam.png), and the owner's answers S1–S13:
/// <list type="bullet">
/// <item>after the deal each seat may declare Sâm or decline, once; one seat declares at most. The server opens the
///   play (<see cref="OpenPlay"/>) — the declarer leads, else the deal's first seat;</item>
/// <item>the seat to act plays a combination that beats the table, or, when it leads, anything its rules let open a
///   trick — the table of plays is the variant's (<see cref="SamLocRules"/>, carried by the state);</item>
/// <item>or passes, and is then out of the trick — never when it leads; when every other seat has passed, the last seat
///   that played leads anything ("Khi đánh ra một quân/bộ mà không có ai trong bàn có thể chặn được, người chơi sẽ giành
///   được cái cho lượt đi kế tiếp");</item>
/// <item>the round ends the moment a seat has no card left — there is no second place — or, after a declaration, the
///   moment another seat beats the declarer.</item>
/// </list>
/// Clocks, readiness, seats coming and going and disconnects are not rules: the server keeps them, and plays
/// <see cref="TimeoutMove"/> for a seat whose time ran out.
/// </summary>
public static class Round
{
    /// <summary>A round of <paramref name="deal"/> under <paramref name="rules"/>, which it keeps to its end.</summary>
    public static RoundStart Start(Deal deal, SamLocRules rules)
    {
        ArgumentNullException.ThrowIfNull(deal);
        ArgumentNullException.ThrowIfNull(rules);
        ImmutableArray<SeatState> seats = [.. deal.Hands.Select(h => new SeatState(h.Seat, h.Hand, HasPassed: false, SamAnswer.None))];

        if (InstantWins.Winner(deal) is { } instant)
        {
            var outcome = new RoundOutcome(RoundEnding.InstantWin, finisherSeat: null, finishingPlay: null, instant, declarerSeat: null, gatekeeperSeat: null, deal.Hands, rules);
            return new RoundStart(
                new SamLocRoundState(rules, seats, RoundPhase.Finished, deal.FirstSeat, declarerSeat: null, turnSeat: null, onTable: null, onTableSeat: null, gatekeeperAtFault: null, chops: [], outcome),
                [new RoundFinished(outcome)]);
        }

        return new RoundStart(
            new SamLocRoundState(rules, seats, RoundPhase.Declaring, deal.FirstSeat, declarerSeat: null, turnSeat: null, onTable: null, onTableSeat: null, gatekeeperAtFault: null, chops: [], outcome: null),
            [new RoundStarted(deal.Hands)]);
    }

    /// <summary>A seat's answer to "Báo Sâm?" as a player sent it (<c>704 {ib}</c>).</summary>
    public static MoveResult Answer(SamLocRoundState state, int seat, bool declare) => Apply(state, seat, declare ? Move.Declare : Move.Decline);

    /// <summary>A play as a player sent it: card codes, in any order. Anything wrong with them is a refusal, never an exception.</summary>
    public static MoveResult Play(SamLocRoundState state, int seat, IReadOnlyList<int>? cardCodes)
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
    public static MoveResult Pass(SamLocRoundState state, int seat) => Apply(state, seat, Move.Pass);

    /// <summary>Why the move cannot be made now, or null when it can.</summary>
    public static MoveRefusal? Check(SamLocRoundState state, int seat, Move move)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (move.IsAnswer)
        {
            return CheckAnswer(state, seat, move.Kind == MoveKind.Declare);
        }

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

        return CheckPlay(state.Rules, state.OnTable, move.Cards);
    }

    /// <summary>
    /// Why <paramref name="cards"/> may not be played on <paramref name="onTable"/> — null: to lead — under <paramref name="rules"/>,
    /// or null when they may: what <see cref="Check"/> asks of the rules alone, once the seat may act and holds the cards.
    /// </summary>
    internal static MoveRefusal? CheckPlay(SamLocRules rules, Combination? onTable, CardSet cards)
    {
        if (rules.Classify(cards) is not { } play)
        {
            return MoveRefusal.NotACombination;
        }

        if (onTable is null)
        {
            return rules.CanLead(play) ? null : MoveRefusal.CannotLead;
        }

        return rules.Beats(play, onTable) ? null : rules.RefusalOn(play, onTable);
    }

    /// <summary>Makes the move, or refuses it and changes nothing.</summary>
    public static MoveResult Apply(SamLocRoundState state, int seat, Move move)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (Check(state, seat, move) is { } refusal)
        {
            return Refused(state, refusal);
        }

        return move.Kind switch
        {
            MoveKind.Decline or MoveKind.Declare => TakeAnswer(state, seat, move.Kind == MoveKind.Declare),
            MoveKind.Pass => TakePass(state, seat),
            _ => TakePlay(state, seat, move.Cards),
        };
    }

    /// <summary>
    /// Whether the asking may end now: a seat declared — nobody else may — or every seat answered. Until then the server
    /// waits for the answers, up to its own clock.
    /// </summary>
    public static bool DeclaringSettled(SamLocRoundState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        return state.Phase == RoundPhase.Declaring && (state.DeclarerSeat is not null || state.Seats.All(s => s.Answer != SamAnswer.None));
    }

    /// <summary>
    /// Ends the asking and starts the play — the server's step, when <see cref="DeclaringSettled"/> or when its clock for
    /// the answers runs out (a seat that said nothing did not declare). The declarer leads, else the deal's first seat.
    /// </summary>
    /// <exception cref="InvalidOperationException">The seats are not being asked.</exception>
    public static MoveResult OpenPlay(SamLocRoundState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Phase != RoundPhase.Declaring)
        {
            throw new InvalidOperationException($"The play starts once, after the asking: the round is {state.Phase}.");
        }

        var leader = state.DeclarerSeat ?? state.FirstSeat;
        return new MoveResult(
            new SamLocRoundState(state.Rules, state.Seats, RoundPhase.Playing, state.FirstSeat, state.DeclarerSeat, leader, onTable: null, onTableSeat: null, gatekeeperAtFault: null, state.Chops, outcome: null),
            Refusal: null,
            [new PlayOpened(leader, state.DeclarerSeat)]);
    }

    /// <summary>
    /// The move the server makes for the seat to act when its time has run out: a pass when a pass is allowed; when the
    /// seat leads — a pass would leave the table stuck — its lowest card, alone. Never a move the "Báo 1" rule would
    /// charge it for: when the seat after it holds one card and is still in the trick (and nobody declared), it leads its
    /// HIGHEST card, and answers a single it can beat with its highest card instead of passing (agent's choice — a seat
    /// with nobody behind it should not pay for every loser). And never a last card that is a two while a pass is
    /// allowed: going out on a two costs the seat fifteen to every other seat, a pass costs it nothing.
    /// </summary>
    public static Move TimeoutMove(SamLocRoundState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Phase != RoundPhase.Playing || state.TurnSeat is not { } seat)
        {
            throw new InvalidOperationException($"No seat is to act: the round is {state.Phase}.");
        }

        var hand = state.HandOf(seat);
        var next = state.Seats[IndexOf(state.Seats, NextSeat(state.Seats, seat))];
        var guarding = state.DeclarerSeat is null && next.Hand.Count == 1 && !next.HasPassed;
        if (state.OnTable is not { } onTable)
        {
            return Move.Play(CardSet.Of(guarding ? hand.Highest : hand.Lowest));
        }

        var lastCardIsATwo = hand.Count == 1 && hand.Highest.IsTwo;
        return guarding && !lastCardIsATwo && onTable.Kind == CombinationKind.SingleCard && hand.HighestRank > onTable.LowValue
            ? Move.Play(CardSet.Of(hand.Highest))
            : Move.Pass;
    }

    /// <summary>
    /// What <paramref name="seat"/> may see of the round now: its own cards, and of the other seats a count, a pass and an
    /// answer. The one way a hand leaves a <see cref="SamLocRoundState"/> while its round is played. Only for a seat of the round.
    /// </summary>
    public static RoundView ViewOf(SamLocRoundState state, int seat)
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
                others.Add(new OtherSeat(other.Seat, other.Hand.Count, other.HasPassed, other.Answer));
            }
        }

        return new RoundView(seat, own.Hand, own.HasPassed, own.Answer, others.MoveToImmutable(), state.Phase, state.DeclarerSeat, state.OnTable, state.TurnSeat);
    }

    /// <summary>
    /// The round as everybody at the table sees it — a seat that only watches it, above all: no card a seat holds, and while
    /// the seats are asked no declaration (a "Báo Sâm" is told by the 703 that opens the play, to everybody at once).
    /// </summary>
    public static PublicView PublicOf(SamLocRoundState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var asking = state.Phase == RoundPhase.Declaring;
        return new PublicView(
            [.. state.Seats.Select(seat => new OtherSeat(seat.Seat, seat.Hand.Count, seat.HasPassed, asking && seat.Answer == SamAnswer.Declared ? SamAnswer.None : seat.Answer))],
            state.Phase,
            asking ? null : state.DeclarerSeat,
            state.OnTable,
            state.TurnSeat);
    }

    /// <summary>The seat after <paramref name="seat"/> in the order of play, whoever has passed: the seat it "guards".</summary>
    public static int NextSeat(ImmutableArray<SeatState> seats, int seat)
    {
        var index = IndexOf(seats, seat);
        if (index < 0)
        {
            throw new ArgumentException($"Seat {seat} is not in the round.", nameof(seat));
        }

        return seats[(index + 1) % seats.Length].Seat;
    }

    private static MoveRefusal? CheckAnswer(SamLocRoundState state, int seat, bool declare)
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

        if (state.Phase != RoundPhase.Declaring)
        {
            return MoveRefusal.DeclaringOver;
        }

        if (state.Seats[index].Answer != SamAnswer.None)
        {
            return MoveRefusal.AlreadyAnswered;
        }

        return declare && state.DeclarerSeat is not null ? MoveRefusal.SamTaken : null;
    }

    private static MoveRefusal? CheckTurn(SamLocRoundState state, int seat)
    {
        if (state.IsFinished)
        {
            return MoveRefusal.RoundFinished;
        }

        if (IndexOf(state.Seats, seat) < 0)
        {
            return MoveRefusal.NotInRound;
        }

        if (state.Phase == RoundPhase.Declaring)
        {
            return MoveRefusal.StillDeclaring;
        }

        return state.TurnSeat == seat ? null : MoveRefusal.NotYourTurn;
    }

    private static MoveResult TakeAnswer(SamLocRoundState state, int seat, bool declare)
    {
        var index = IndexOf(state.Seats, seat);
        var seats = state.Seats.SetItem(index, state.Seats[index] with { Answer = declare ? SamAnswer.Declared : SamAnswer.Declined });
        return new MoveResult(
            new SamLocRoundState(state.Rules, seats, RoundPhase.Declaring, state.FirstSeat, declare ? seat : state.DeclarerSeat, turnSeat: null, onTable: null, onTableSeat: null, gatekeeperAtFault: null, state.Chops, outcome: null),
            Refusal: null,
            [declare ? new SamDeclared(seat) : new SamDeclined(seat)]);
    }

    private static MoveResult TakePlay(SamLocRoundState state, int seat, CardSet cards)
    {
        var play = state.Rules.Classify(cards) ?? throw new InvalidOperationException("A checked play is a combination.");
        var index = IndexOf(state.Seats, seat);
        var left = state.Seats[index].Hand.Except(cards);
        var seats = state.Seats.SetItem(index, state.Seats[index] with { Hand = left });

        // A declaration is beaten the moment another seat plays on the declarer: the round ends on that play (answer S2).
        if (state.DeclarerSeat is { } declarer && declarer != seat)
        {
            return Finished(state, seats, RoundEnding.SamBlocked, seat, play, gatekeeperSeat: null, state.Chops, chop: null);
        }

        // A chop is owed the moment it is made — never in a declared round (answer S11).
        var chop = state.DeclarerSeat is null && state.OnTable is { } onTable && state.Rules.IsChopOf(play, onTable)
            ? new Chop(
                seat,
                state.OnTableSeat ?? throw new InvalidOperationException("A play on the table has a seat that played it."),
                onTable,
                state.Rules.ChopPriceInCards(onTable) ?? throw new InvalidOperationException($"The rules chop {onTable.Cards} and price it at nothing."))
            {
                ChopsAChop = state.OnTableIsAChop,
            }
            : null;
        var chops = chop is null ? state.Chops : state.Chops.Add(chop);

        if (left.IsEmpty)
        {
            // Who pays whom is decided by how the seat went out. A two in the last play outweighs the gatekeeper's fault:
            // the seat that went out broke the rule itself.
            var (ending, gatekeeper) =
                state.DeclarerSeat == seat ? (RoundEnding.SamWon, (int?)null)
                : play.Cards.CountOfRank(Card.TwoRank) > 0 ? (RoundEnding.WentOutOnTwo, null)
                : state.GatekeeperAtFault is { } atFault && NextSeat(state.Seats, atFault) == seat ? (RoundEnding.GatekeeperPays, atFault)
                : (RoundEnding.WentOut, null);
            return Finished(state, seats, ending, seat, play, gatekeeper, chops, chop);
        }

        var next = NextSeatInTrick(seats, index);
        return new MoveResult(
            new SamLocRoundState(state.Rules, seats, RoundPhase.Playing, state.FirstSeat, state.DeclarerSeat, next, play, seat, GatekeeperFault(state, seat, Move.Play(cards)), chops, outcome: null, onTableIsAChop: chop is not null),
            Refusal: null,
            [new CardsPlayed(seat, play, left.Count, next)]) { Chop = chop };
    }

    private static MoveResult TakePass(SamLocRoundState state, int seat)
    {
        var index = IndexOf(state.Seats, seat);
        var seats = state.Seats.SetItem(index, state.Seats[index] with { HasPassed = true });
        var leader = state.OnTableSeat ?? throw new InvalidOperationException("A play on the table has a seat that played it.");
        var fault = GatekeeperFault(state, seat, Move.Pass);

        if (seats.All(s => s.HasPassed || s.Seat == leader))
        {
            ImmutableArray<SeatState> cleared = [.. seats.Select(s => s with { HasPassed = false })];
            return new MoveResult(
                new SamLocRoundState(state.Rules, cleared, RoundPhase.Playing, state.FirstSeat, state.DeclarerSeat, leader, onTable: null, onTableSeat: null, fault, state.Chops, outcome: null),
                Refusal: null,
                [new TurnPassed(seat, leader), new TrickReset(leader)]);
        }

        var next = NextSeatInTrick(seats, index);
        return new MoveResult(
            new SamLocRoundState(state.Rules, seats, RoundPhase.Playing, state.FirstSeat, state.DeclarerSeat, next, state.OnTable, state.OnTableSeat, fault, state.Chops, outcome: null, state.OnTableIsAChop),
            Refusal: null,
            [new TurnPassed(seat, next)]);
    }

    /// <summary>
    /// The seat itself when this move of it lets the seat after it, which holds ONE card, go out ("Báo 1" — owner, answer
    /// S7), else null. Either it leads a single that is not its highest rank, or it passes on a single it holds a higher
    /// card than. Nobody guards in a round where a seat declared ("Không tính báo sâm").
    /// </summary>
    private static int? GatekeeperFault(SamLocRoundState state, int seat, Move move)
    {
        if (state.DeclarerSeat is not null || state.HandOf(NextSeat(state.Seats, seat)).Count != 1)
        {
            return null;
        }

        var hand = state.HandOf(seat);
        var fault = state.OnTable is not { } onTable
            ? move.Kind == MoveKind.Play && move.Cards.Count == 1 && move.Cards.HighestRank < hand.HighestRank
            : move.IsPass && onTable.Kind == CombinationKind.SingleCard && hand.HighestRank > onTable.LowValue;
        return fault ? seat : null;
    }

    private static MoveResult Finished(
        SamLocRoundState state, ImmutableArray<SeatState> seats, RoundEnding ending, int finisher, Combination play, int? gatekeeperSeat, ImmutableArray<Chop> chops, Chop? chop)
    {
        var outcome = new RoundOutcome(ending, finisher, play, instantWin: null, state.DeclarerSeat, gatekeeperSeat, [.. seats.Select(s => new SeatHand(s.Seat, s.Hand))], state.Rules)
        {
            Chops = chops,
        };
        return new MoveResult(
            new SamLocRoundState(state.Rules, seats, RoundPhase.Finished, state.FirstSeat, state.DeclarerSeat, turnSeat: null, play, finisher, gatekeeperAtFault: null, chops, outcome),
            Refusal: null,
            [new RoundFinished(outcome)]) { Chop = chop };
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

    private static MoveResult Refused(SamLocRoundState state, MoveRefusal refusal) => new(state, refusal, []);
}
