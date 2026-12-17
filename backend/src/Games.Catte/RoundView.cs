using System.Collections.Immutable;

namespace Games.Catte;

/// <summary>
/// A card a seat played, as the whole table knows it: the card when it went face up — everybody saw it —, null when it went face
/// down; and whether a player's page still draws it face up (<see cref="PlayedCard.Showing"/>: <c>dCs</c> of a snapshot).
/// </summary>
public readonly record struct ShownCard(Card? Card, bool Showing);

/// <summary>A seat of the round as everybody sees it: how many cards it holds, what it played, its tricks, whether it was shut out.</summary>
/// <param name="Played">Round by round, round 1 first.</param>
public readonly record struct OpenSeat(int Seat, int CardsLeft, ImmutableArray<ShownCard> Played, int TricksWon, bool ShutOut);

/// <summary>
/// The round as everybody at the table sees it — a seat that watches, the frames for everybody: no hand, no card face down. Made
/// by the rules alone (<see cref="Round.PublicOf"/>).
/// </summary>
public sealed class PublicView
{
    internal PublicView(ImmutableArray<OpenSeat> seats, int round, int leader, ImmutableArray<int> trick, int? turnSeat, (int Seat, Card Card)? highest)
    {
        Seats = seats;
        RoundNumber = round;
        Leader = leader;
        Trick = trick;
        TurnSeat = turnSeat;
        Highest = highest;
    }

    /// <summary>Every seat of the round, by ascending seat.</summary>
    public ImmutableArray<OpenSeat> Seats { get; }

    /// <summary>The round being played, 1 to 5.</summary>
    public int RoundNumber { get; }

    /// <summary>The seat that leads the round being played.</summary>
    public int Leader { get; }

    /// <summary>The seats that played in the round being played, in the order they played.</summary>
    public ImmutableArray<int> Trick { get; }

    /// <summary>The seat to play; null once the round is over.</summary>
    public int? TurnSeat { get; }

    /// <summary>The card face up that wins the round being played so far, and its seat; null before its first card.</summary>
    public (int Seat, Card Card)? Highest { get; }

    public OpenSeat SeatOf(int seat) => Seats.Single(state => state.Seat == seat);
}

/// <summary>
/// The round as ONE seat sees it: its own cards — those left and those it played, face down too — and what everybody sees. A
/// frame for that seat is built from this and nothing else; another seat's hand is never in it. Made by the rules alone
/// (<see cref="Round.ViewOf"/>).
/// </summary>
public sealed class RoundView
{
    internal RoundView(int seat, CardSet hand, ImmutableArray<PlayedCard> played, PublicView table)
    {
        Seat = seat;
        Hand = hand;
        Played = played;
        Table = table;
    }

    public int Seat { get; }

    /// <summary>Its cards left.</summary>
    public CardSet Hand { get; }

    /// <summary>What it played, round by round — a card face down too: it knows its own.</summary>
    public ImmutableArray<PlayedCard> Played { get; }

    /// <summary>The round as everybody sees it.</summary>
    public PublicView Table { get; }

    /// <summary>The seat to play; null once the round is over.</summary>
    public int? TurnSeat => Table.TurnSeat;

    /// <summary>The card it played last; null before its first.</summary>
    public Card? LastPlayed => Played.IsEmpty ? null : Played[^1].Card;
}
