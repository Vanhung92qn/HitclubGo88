using System.Collections.Immutable;

namespace Games.Phom;

/// <summary>
/// Another seat of a round, as everybody at the table knows it: how many cards it holds, its discards on the table, the
/// cards it ate (they lie face up beside it until it lays them) and whether it has laid — never which cards it holds.
/// </summary>
public readonly record struct OtherSeat(int Seat, int CardsLeft, ImmutableArray<Card> Discards, CardSet Eaten, bool HasLaid);

/// <summary>
/// What ONE seat may see of a round: its own cards, and of everything else only what the whole table sees — the other
/// seats' counts, discards and eaten cards, the melds on the table, how many cards are left to draw, whose turn it is —
/// and the suggestions the client shows that seat alone (<c>ssc</c>, <c>sMs</c>, <c>sAMC</c>, <c>sAC</c>).
/// <para>
/// It is the one value that carries a hand out of the rules: a frame that shows cards nobody else has seen is built from
/// a view and from nothing wider, and a machine that plays for a seat is handed the same view (CLAUDE.md rule 17). It has
/// room for ONE hand; only <see cref="Round.ViewOf"/> makes one, from the seat it is asked for.
/// </para>
/// </summary>
public sealed class RoundView
{
    internal RoundView(
        int seat, CardSet hand, CardSet eaten, ImmutableArray<Card> discards, bool hasLaid, ImmutableArray<OtherSeat> others,
        ImmutableArray<LaidMeld> table, int stockLeft, int? turnSeat, TurnStep step, bool isLayingTurn, MoveKind? lastMove,
        bool mayEat, bool mayDeclareDry, CardSet toLay, CardSet sendable, ImmutableArray<Card> arranged)
    {
        Seat = seat;
        Hand = hand;
        Eaten = eaten;
        Discards = discards;
        HasLaid = hasLaid;
        Others = others;
        Table = table;
        StockLeft = stockLeft;
        TurnSeat = turnSeat;
        Step = step;
        IsLayingTurn = isLayingTurn;
        LastMove = lastMove;
        MayEat = mayEat;
        MayDeclareDry = mayDeclareDry;
        ToLay = toLay;
        Sendable = sendable;
        Arranged = arranged;
    }

    /// <summary>The seat whose view this is.</summary>
    public int Seat { get; }

    /// <summary>The cards that seat holds now, its eaten cards included.</summary>
    public CardSet Hand { get; }

    /// <summary>The cards it ate and has not laid.</summary>
    public CardSet Eaten { get; }

    /// <summary>Its discards on the table, the oldest first.</summary>
    public ImmutableArray<Card> Discards { get; }

    public bool HasLaid { get; }

    /// <summary>Every other seat of the round, by ascending seat.</summary>
    public ImmutableArray<OtherSeat> Others { get; }

    /// <summary>Every meld on the table, by its number.</summary>
    public ImmutableArray<LaidMeld> Table { get; }

    /// <summary>How many cards are left to draw.</summary>
    public int StockLeft { get; }

    /// <summary>The seat to act; null once the round is over.</summary>
    public int? TurnSeat { get; }

    /// <summary>Where the seat to act is in its turn — for this seat's own turn only does it say anything this seat needs.</summary>
    public TurnStep Step { get; }

    /// <summary>The seat to act is in its laying turn.</summary>
    public bool IsLayingTurn { get; }

    /// <summary>This seat's last move in its turn, while it is its turn; null otherwise.</summary>
    public MoveKind? LastMove { get; }

    /// <summary>It is this seat's turn to draw or eat, and it may eat the last discard (the client's eat button, <c>ssc</c>).</summary>
    public bool MayEat { get; }

    /// <summary>The seat has not moved and its hand is a dry win: it may declare now, in its turn or not (<c>cfl</c>).</summary>
    public bool MayDeclareDry { get; }

    /// <summary>
    /// The cards the client should offer to lay (<c>sMs</c>): the winning melds when the hand wins now — nine or ten
    /// cards, which the client takes as "offer the win" (AlonePhomFullScreenGameView.ts:1589) — else, in the laying turn,
    /// the melds that leave the fewest points. Empty otherwise.
    /// </summary>
    public CardSet ToLay { get; }

    /// <summary>The cards the seat may send now (<c>sAMC</c>); empty when it may not send.</summary>
    public CardSet Sendable { get; }

    /// <summary>The hand in the order to show it (<c>sAC</c>): the melds that leave the fewest points, then the rest.</summary>
    public ImmutableArray<Card> Arranged { get; }

    /// <summary>The last discard while it lies where it was thrown, and its seat: public — the card the seat to act may eat.</summary>
    public (int Seat, Card Card)? LastDiscard { get; internal init; }

    /// <summary>The card this seat's last move drew, in its turn: this seat's alone. Null after any other move.</summary>
    public Card? Drawn { get; internal init; }

    /// <summary>This seat's eat, when its last move in its turn was one: public, like every eat.</summary>
    public Eat? LastEat { get; internal init; }
}

/// <summary>
/// What EVERYBODY at the table sees of a round — a seat that only watches it, above all: every seat's count, discards,
/// eaten cards and whether it laid, the melds on the table, how many cards are left to draw, whose turn it is. It holds no
/// card a seat holds unseen: only <see cref="Round.PublicOf"/> makes one, and it has no room for a hand.
/// </summary>
public sealed class PublicView
{
    internal PublicView(ImmutableArray<OtherSeat> seats, ImmutableArray<LaidMeld> table, int stockLeft, int? turnSeat)
    {
        Seats = seats;
        Table = table;
        StockLeft = stockLeft;
        TurnSeat = turnSeat;
    }

    /// <summary>Every seat of the round, by ascending seat: a count, its discards and eaten cards — all face up —, never its hand.</summary>
    public ImmutableArray<OtherSeat> Seats { get; }

    /// <summary>Every meld on the table, by its number.</summary>
    public ImmutableArray<LaidMeld> Table { get; }

    /// <summary>How many cards are left to draw.</summary>
    public int StockLeft { get; }

    /// <summary>The seat to act; null once the round is over.</summary>
    public int? TurnSeat { get; }
}
