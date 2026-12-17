using System.Collections.Immutable;

namespace Games.Catte;

/// <summary>Why the rules refuse a move. Every refusal leaves the round as it was.</summary>
public enum MoveRefusal
{
    /// <summary>The round is over.</summary>
    RoundOver = 1,

    /// <summary>It is another seat's turn, or the seat is not in the round.</summary>
    NotYourTurn = 2,

    /// <summary>The card is not in the seat's hand.</summary>
    NotInHand = 3,

    /// <summary>A card face down ("thiệp") where only a card face up may go: leading a round, or in round 5.</summary>
    MustPlayFaceUp = 4,

    /// <summary>A card face up that does not beat the round's highest: of its suit and above it.</summary>
    MustBeat = 5,
}

/// <summary>
/// One card played: face up (<c>1803</c>: lead, beat, "trưng", "cúp") or face down ("thiệp", <c>1804</c>). A face-down card says
/// nothing to the table but that a card was laid.
/// </summary>
public readonly record struct Move(Card Card, bool FaceUp)
{
    public static Move Up(Card card) => new(card, FaceUp: true);

    public static Move Down(Card card) => new(card, FaceUp: false);

    public override string ToString() => (FaceUp ? "up " : "down ") + Card;
}

/// <summary>
/// A card a seat played, in the round it was played in: face up or not, and — face up in rounds 1 to 4 — whether a later card
/// of the same round beat it (the client turns a beaten card over: CatteController.ts:289-296).
/// </summary>
public readonly record struct PlayedCard(Card Card, bool FaceUp, bool Beaten)
{
    /// <summary>Face up on the table as a player's page draws it now: played face up, not beaten in rounds 1 to 4; every card of round 5.</summary>
    public bool Showing(int round) => FaceUp && (round == Round.ShowRound || !Beaten);
}

/// <summary>A seat of the round: its cards left, what it played round by round, its tricks of rounds 1 to 4, whether it was shut out.</summary>
public readonly record struct SeatState(int Seat, CardSet Hand, ImmutableArray<PlayedCard> Played, int TricksWon, bool ShutOut);

/// <summary>How a round ended (docs/cong/go88/HOP-DONG-CATTE.md §4).</summary>
public enum RoundEnding
{
    /// <summary>"Ăn trắng": a dealt hand won before any card was played.</summary>
    InstantWin = 1,

    /// <summary>After round 4 one seat alone was not shut out: it wins at once.</summary>
    LastStanding = 2,

    /// <summary>Rounds 5 and 6 were played: the highest last card of the suit the round-5 winner shows wins.</summary>
    Showdown = 3,
}

/// <summary>
/// A seat at the end of a round. <paramref name="Bill"/> is what it pays the winner, in stakes: 12 for an instant win, 8 and
/// 2 an ace still held for a seat shut out, 6 less its tricks for a loser of round 6; 0 for the winner.
/// </summary>
/// <param name="Hand">Its cards left: six after an instant win, two for a seat shut out, the last card of a showdown seat.</param>
/// <param name="AcesHeld">The aces among its cards left after round 4 (a seat shut out pays for them); 0 otherwise.</param>
/// <param name="LastCard">The card it shows in round 6: a seat of the showdown only.</param>
public readonly record struct SeatResult(int Seat, CardSet Hand, int TricksWon, bool ShutOut, int AcesHeld, Card? LastCard, int Bill);

/// <summary>A round that is over, as the rules settle it: made by the rules alone.</summary>
public sealed record RoundOutcome
{
    internal RoundOutcome(
        RoundEnding ending, int winnerSeat, int? showdownLeader, InstantWinKind? winnerKind, ImmutableArray<SeatResult> seats)
    {
        Ending = ending;
        WinnerSeat = winnerSeat;
        ShowdownLeader = showdownLeader;
        WinnerKind = winnerKind;
        Seats = seats;
    }

    public RoundEnding Ending { get; }

    public int WinnerSeat { get; }

    /// <summary>The seat that won round 5 and shows its last card first in round 6; null unless the round ended in a showdown.</summary>
    public int? ShowdownLeader { get; }

    /// <summary>The winner's kind of instant win; null unless the round ended in one.</summary>
    public InstantWinKind? WinnerKind { get; }

    /// <summary>Every seat of the round, by ascending seat.</summary>
    public ImmutableArray<SeatResult> Seats { get; }

    public SeatResult SeatOf(int seat) => Seats.Single(s => s.Seat == seat);
}

/// <summary>
/// A round of Catte as it stands: every hand, what was played, whose turn it is. Immutable: a move gives a new state. Made by
/// the rules alone (<see cref="Round"/>).
/// </summary>
public sealed class RoundState
{
    internal RoundState(
        ImmutableArray<SeatState> seats, int firstSeat, int round, int leader, ImmutableArray<int> trick, int? turnSeat,
        ImmutableArray<int> trickWinners, RoundOutcome? outcome)
    {
        Seats = seats;
        FirstSeat = firstSeat;
        RoundNumber = round;
        Leader = leader;
        Trick = trick;
        TurnSeat = turnSeat;
        TrickWinners = trickWinners;
        Outcome = outcome;
    }

    /// <summary>Every seat of the round, by ascending seat.</summary>
    public ImmutableArray<SeatState> Seats { get; }

    /// <summary>The seat that led round 1.</summary>
    public int FirstSeat { get; }

    /// <summary>The round being played, 1 to 5; the last round played once the round is over.</summary>
    public int RoundNumber { get; }

    /// <summary>The seat that leads the round being played.</summary>
    public int Leader { get; }

    /// <summary>The seats that played in the round being played, in the order they played.</summary>
    public ImmutableArray<int> Trick { get; }

    /// <summary>The seat to play; null once the round is over.</summary>
    public int? TurnSeat { get; }

    /// <summary>The winner of every round played out, round 1 first.</summary>
    public ImmutableArray<int> TrickWinners { get; }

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

    /// <summary>
    /// The card that wins the round being played so far, and its seat: the highest face-up card of the suit led. Null before the
    /// round's first card.
    /// </summary>
    public (int Seat, Card Card)? Highest
    {
        get
        {
            (int Seat, Card Card)? best = null;
            var index = RoundNumber - 1;
            foreach (var seat in Trick)
            {
                var played = SeatOf(seat).Played[index];
                if (played.FaceUp && (best is not { } top || played.Card.Beats(top.Card)))
                {
                    best = (seat, played.Card);
                }
            }

            return best;
        }
    }
}

/// <summary>Something that happened in a round, in the order the rules say. Made by the rules alone.</summary>
public abstract record RoundEvent;

/// <summary>The cards are dealt and the round goes on: the first seat leads round 1. No hand is in it: a seat's is in its own view.</summary>
public sealed record RoundStarted : RoundEvent
{
    internal RoundStarted(int firstSeat) => FirstSeat = firstSeat;

    public int FirstSeat { get; }
}

/// <summary>
/// A card played, as the whole table sees it (<c>1802</c>): face up — the card —, or face down — no card: which card only its
/// seat knows (its own view). Then the seat to play next and the round it plays in; and, when round 4 ends, the seats shut out.
/// </summary>
public sealed record CardPlayed : RoundEvent
{
    internal CardPlayed(int seat, Card? shown, int round, int? nextSeat, int? nextRound, ImmutableArray<int> shutOut)
    {
        Seat = seat;
        Shown = shown;
        Round = round;
        NextSeat = nextSeat;
        NextRound = nextRound;
        ShutOut = shutOut;
    }

    public int Seat { get; }

    /// <summary>The card, played face up; null for a card face down.</summary>
    public Card? Shown { get; }

    /// <summary>The round the card was played in, 1 to 5.</summary>
    public int Round { get; }

    /// <summary>The seat to play now; null when nobody plays any more (the round is over, or round 6 is the machine's).</summary>
    public int? NextSeat { get; }

    /// <summary>The round <see cref="NextSeat"/> plays in, 1 to 5.</summary>
    public int? NextRound { get; }

    /// <summary>The seats shut out ("văng tùng"): told with the card that ends round 4, empty otherwise.</summary>
    public ImmutableArray<int> ShutOut { get; }
}

/// <summary>The round is over: its outcome. Every hand in it is public now.</summary>
public sealed record RoundFinished : RoundEvent
{
    internal RoundFinished(RoundOutcome outcome) => Outcome = outcome;

    public RoundOutcome Outcome { get; }
}

/// <summary>The state a deal starts, and what happened: the round started, or an instant win ended it.</summary>
public sealed record RoundStart(RoundState State, ImmutableArray<RoundEvent> Events);

/// <summary>A move's result: the state after it and what happened, or the state unchanged and why the move was refused.</summary>
public sealed record MoveResult(RoundState State, MoveRefusal? Refusal, ImmutableArray<RoundEvent> Events)
{
    public bool Accepted => Refusal is null;
}

/// <summary>
/// The rules of a round of Catte (docs/cong/go88/HOP-DONG-CATTE.md §4): pure — the state in, a new state out.
/// <list type="bullet">
/// <item>Dealt hands are checked for an instant win first: one ends the round there.</item>
/// <item>Rounds 1 to 4: the leader plays a card face up; each seat after it, in seat order, beats the highest card face up —
/// its suit, above it — or lays any card face down. The highest card face up wins the round, a trick, and leads the next.</item>
/// <item>After round 4 a seat with no trick is shut out of rounds 5 and 6; one seat left wins at once.</item>
/// <item>Round 5: the seats left play a card face up each, any card, from the round-4 winner; the highest of the suit led wins.</item>
/// <item>Round 6 is the machine's: every seat left shows its last card, the round-5 winner first; the highest of that card's
/// suit wins the round.</item>
/// </list>
/// </summary>
public static class Round
{
    /// <summary>The rounds in which a seat wins tricks and may lay a card face down.</summary>
    public const int TrickRounds = 4;

    /// <summary>Round 5, "trưng": every card face up.</summary>
    public const int ShowRound = 5;

    /// <summary>What a seat shut out pays, in stakes ("văng tùng: thua tiền cược x8").</summary>
    public const int ShutOutBill = 8;

    /// <summary>What a seat shut out pays more for each ace it still holds, in stakes ("cháy lá A: thua x2 tiền cược x số lá A").</summary>
    public const int BurntAceBill = 2;

    /// <summary>What every other seat pays an instant win, in stakes ("ăn mỗi người chơi còn lại 12 lần tiền cược").</summary>
    public const int InstantWinBill = 12;

    /// <summary>A loser of round 6 pays this less its tricks, in stakes ("tiền cược x (6 − Số Tùng)").</summary>
    public const int ShowdownBillBase = 6;

    /// <summary>Starts a round from its deal: an instant win ends it at once, else the first seat leads round 1.</summary>
    public static RoundStart Start(Deal deal)
    {
        ArgumentNullException.ThrowIfNull(deal);
        var seats = deal.Hands.Select(hand => new SeatState(hand.Seat, hand.Hand, [], TricksWon: 0, ShutOut: false)).ToImmutableArray();
        var order = OrderFrom(seats, deal.FirstSeat);

        // Of two instant wins the stronger kind wins; of two of a kind, the seat first in the order of play (the lead's answer, Q3).
        (int Seat, InstantWinKind Kind)? instant = null;
        foreach (var seat in order)
        {
            if (InstantWins.KindOf(deal.HandOf(seat)) is { } kind && (instant is not { } best || kind > best.Kind))
            {
                instant = (seat, kind);
            }
        }

        if (instant is { } win)
        {
            var results = seats.Select(seat => new SeatResult(
                seat.Seat, seat.Hand, 0, ShutOut: false, AcesHeld: 0, LastCard: null, seat.Seat == win.Seat ? 0 : InstantWinBill)).ToImmutableArray();
            var outcome = new RoundOutcome(RoundEnding.InstantWin, win.Seat, showdownLeader: null, win.Kind, results);
            var over = new RoundState(seats, deal.FirstSeat, round: 1, deal.FirstSeat, [], turnSeat: null, [], outcome);
            return new RoundStart(over, [new RoundFinished(outcome)]);
        }

        var state = new RoundState(seats, deal.FirstSeat, round: 1, deal.FirstSeat, [], deal.FirstSeat, [], outcome: null);
        return new RoundStart(state, [new RoundStarted(deal.FirstSeat)]);
    }

    /// <summary>A card from a code a player sent: null when the code is no card.</summary>
    public static Card? CardOf(long code) => code is >= 0 and < Card.DeckSize ? new Card((int)code) : null;

    /// <summary>Why the rules refuse the move; null when they take it.</summary>
    public static MoveRefusal? Check(RoundState state, int seat, Move move)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.IsFinished)
        {
            return MoveRefusal.RoundOver;
        }

        if (state.TurnSeat != seat)
        {
            return MoveRefusal.NotYourTurn;
        }

        if (!state.HandOf(seat).Contains(move.Card))
        {
            return MoveRefusal.NotInHand;
        }

        var leading = state.Trick.IsEmpty;
        if (!move.FaceUp)
        {
            return leading || state.RoundNumber == ShowRound ? MoveRefusal.MustPlayFaceUp : null;
        }

        // Face up after the lead in rounds 1 to 4: only a card that beats the highest. In round 5 any card goes face up.
        return leading || state.RoundNumber == ShowRound || move.Card.Beats(state.Highest!.Value.Card) ? null : MoveRefusal.MustBeat;
    }

    /// <summary>The move made: the state after it and what happened; or the state as it was and the refusal.</summary>
    public static MoveResult Apply(RoundState state, int seat, Move move)
    {
        if (Check(state, seat, move) is { } refusal)
        {
            return new MoveResult(state, refusal, []);
        }

        var index = state.RoundNumber - 1;
        var beaten = move.FaceUp && state.Highest is { } top && move.Card.Beats(top.Card) ? top.Seat : (int?)null;
        var seats = state.Seats.Select(other =>
        {
            if (other.Seat == seat)
            {
                return other with { Hand = other.Hand.Without(move.Card), Played = other.Played.Add(new PlayedCard(move.Card, move.FaceUp, Beaten: false)) };
            }

            return other.Seat == beaten
                ? other with { Played = other.Played.SetItem(index, other.Played[index] with { Beaten = true }) }
                : other;
        }).ToImmutableArray();
        var trick = state.Trick.Add(seat);
        var shown = move.FaceUp ? move.Card : (Card?)null;
        var playing = Playing(seats, state.RoundNumber);
        if (trick.Length < playing.Length)
        {
            // The round goes on: the next seat after this one that has not played in it.
            var next = Next(playing, seat, trick);
            var on = new RoundState(seats, state.FirstSeat, state.RoundNumber, state.Leader, trick, next, state.TrickWinners, outcome: null);
            return new MoveResult(on, null, [new CardPlayed(seat, shown, state.RoundNumber, next, state.RoundNumber, [])]);
        }

        // The round is played out: its highest card face up wins it.
        var played = new RoundState(seats, state.FirstSeat, state.RoundNumber, state.Leader, trick, turnSeat: null, state.TrickWinners, outcome: null);
        var winner = played.Highest!.Value.Seat;
        var winners = state.TrickWinners.Add(winner);
        if (state.RoundNumber < TrickRounds)
        {
            seats = seats.Select(other => other.Seat == winner ? other with { TricksWon = other.TricksWon + 1 } : other).ToImmutableArray();
            var next = new RoundState(seats, state.FirstSeat, state.RoundNumber + 1, winner, [], winner, winners, outcome: null);
            return new MoveResult(next, null, [new CardPlayed(seat, shown, state.RoundNumber, winner, state.RoundNumber + 1, [])]);
        }

        if (state.RoundNumber == TrickRounds)
        {
            // The end of round 4: a seat with no trick is shut out ("văng tùng"); one seat left wins at once.
            seats = seats.Select(other => other with
            {
                TricksWon = other.TricksWon + (other.Seat == winner ? 1 : 0),
                ShutOut = other.TricksWon + (other.Seat == winner ? 1 : 0) == 0,
            }).ToImmutableArray();
            var shutOut = seats.Where(other => other.ShutOut).Select(other => other.Seat).ToImmutableArray();
            if (seats.Count(other => !other.ShutOut) == 1)
            {
                var outcome = Settle(seats, RoundEnding.LastStanding, winner, showdownLeader: null);
                var over = new RoundState(seats, state.FirstSeat, state.RoundNumber, state.Leader, trick, turnSeat: null, winners, outcome);
                return new MoveResult(over, null, [new CardPlayed(seat, shown, state.RoundNumber, null, null, shutOut), new RoundFinished(outcome)]);
            }

            var showRound = new RoundState(seats, state.FirstSeat, ShowRound, winner, [], winner, winners, outcome: null);
            return new MoveResult(showRound, null, [new CardPlayed(seat, shown, state.RoundNumber, winner, ShowRound, shutOut)]);
        }

        // The end of round 5: round 6 is the machine's — every seat left shows its last card, the round-5 winner first.
        var left = Playing(seats, ShowRound);
        var lead = SeatIn(seats, winner).Hand.Single();
        var champion = winner;
        var best = lead;
        foreach (var other in OrderFrom(left, winner))
        {
            var last = SeatIn(seats, other).Hand.Single();
            if (last.Beats(best))
            {
                (champion, best) = (other, last);
            }
        }

        var showdown = Settle(seats, RoundEnding.Showdown, champion, showdownLeader: winner);
        var finished = new RoundState(seats, state.FirstSeat, state.RoundNumber, state.Leader, trick, turnSeat: null, winners, showdown);
        return new MoveResult(finished, null, [new CardPlayed(seat, shown, state.RoundNumber, null, null, []), new RoundFinished(showdown)]);
    }

    /// <summary>
    /// The move the server makes for a seat whose time ran out (docs/cong/go88/HOP-DONG-CATTE.md §4.8): its lowest card face up
    /// when it leads a round or plays in round 5; else its lowest card face down. The rules always take it.
    /// </summary>
    public static Move TimeoutMove(RoundState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.TurnSeat is not { } seat)
        {
            throw new InvalidOperationException("Nobody is to play in a round that is over.");
        }

        var lowest = state.HandOf(seat).LowestRank;
        return state.Trick.IsEmpty || state.RoundNumber == ShowRound ? Move.Up(lowest) : Move.Down(lowest);
    }

    /// <summary>The round as one seat of it sees it: its own cards, and of every seat what the table sees.</summary>
    public static RoundView ViewOf(RoundState state, int seat)
    {
        ArgumentNullException.ThrowIfNull(state);
        var own = state.SeatOf(seat);
        return new RoundView(seat, own.Hand, own.Played, PublicOf(state));
    }

    /// <summary>The round as everybody sees it: no seat's hand, no card face down.</summary>
    public static PublicView PublicOf(RoundState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        var seats = state.Seats.Select(seat => new OpenSeat(
            seat.Seat,
            seat.Hand.Count,
            [.. seat.Played.Select((played, index) => new ShownCard(played.FaceUp ? played.Card : null, played.Showing(index + 1)))],
            seat.TricksWon,
            seat.ShutOut)).ToImmutableArray();
        return new PublicView(seats, state.RoundNumber, state.Leader, state.Trick, state.TurnSeat, state.Highest);
    }

    /// <summary>The seats that play in a round: every seat in rounds 1 to 4, the seats not shut out in round 5.</summary>
    internal static ImmutableArray<int> Playing(ImmutableArray<SeatState> seats, int round) =>
        [.. seats.Where(seat => round < ShowRound || !seat.ShutOut).Select(seat => seat.Seat)];

    /// <summary>Seats in the order of play from <paramref name="first"/>: ascending, around (docs/cong/go88/HOP-DONG-CATTE.md §4.1).</summary>
    internal static ImmutableArray<int> OrderFrom(ImmutableArray<int> seats, int first)
    {
        var ordered = seats.Order().ToList();
        var at = ordered.IndexOf(first);
        return at < 0 ? throw new ArgumentException($"Seat {first} is not among the seats.", nameof(first)) : [.. ordered.Skip(at), .. ordered.Take(at)];
    }

    private static ImmutableArray<int> OrderFrom(ImmutableArray<SeatState> seats, int first) => OrderFrom([.. seats.Select(seat => seat.Seat)], first);

    // The next seat of the round after `seat`, in seat order, that has not played in it.
    private static int Next(ImmutableArray<int> playing, int seat, ImmutableArray<int> trick)
    {
        foreach (var other in OrderFrom(playing, seat).Skip(1))
        {
            if (!trick.Contains(other))
            {
                return other;
            }
        }

        throw new InvalidOperationException("A round with a seat to play has one that has not played.");
    }

    private static SeatState SeatIn(ImmutableArray<SeatState> seats, int seat) => seats.Single(state => state.Seat == seat);

    // The bills of a round won without an instant win: a seat shut out pays 8 and 2 an ace it still holds; a loser of round 6
    // pays 6 less its tricks of rounds 1 to 4 (the lead's answers, Q1 and Q2).
    private static RoundOutcome Settle(ImmutableArray<SeatState> seats, RoundEnding ending, int winner, int? showdownLeader)
    {
        var results = seats.Select(seat =>
        {
            var aces = seat.ShutOut ? seat.Hand.Count(card => card.IsAce) : 0;
            var last = ending == RoundEnding.Showdown && !seat.ShutOut ? seat.Hand.Single() : (Card?)null;
            var bill = seat.Seat == winner ? 0
                : seat.ShutOut ? ShutOutBill + (BurntAceBill * aces)
                : ShowdownBillBase - seat.TricksWon;
            return new SeatResult(seat.Seat, seat.Hand, seat.TricksWon, seat.ShutOut, aces, last, bill);
        }).ToImmutableArray();
        return new RoundOutcome(ending, winner, showdownLeader, winnerKind: null, results);
    }
}
