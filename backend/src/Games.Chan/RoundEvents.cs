using System.Collections.Immutable;

namespace Games.Chan;

/// <summary>What a move did, for the narration and the record. Seats are places in the playing order.</summary>
public abstract record RoundEvent
{
    /// <summary>The drawer dropped the spare cards on a group: it is the stock.</summary>
    public sealed record StockChosen(int Seat, int Group) : RoundEvent;

    /// <summary>The flipped card found the dealer; <paramref name="GroupOfSeat"/> is each seat's group (1–5).</summary>
    public sealed record DealerFound(int Drawer, int StockGroup, int FlipGroup, Card Flipped, int Dealer, ImmutableArray<int> GroupOfSeat) : RoundEvent;

    /// <summary>The deal's animation is over: play starts.</summary>
    public sealed record Opened(int Dealer) : RoundEvent;

    public sealed record Discarded(int Seat, Card Card) : RoundEvent;

    public sealed record Drew(int Seat, Card Card) : RoundEvent;

    public sealed record Ate(int Seat, Card HandCard, Card Taken, int FromSeat) : RoundEvent;

    public sealed record Passed(int Seat, Card Card) : RoundEvent;

    /// <summary>A window opened on the exposed card: these seats may win on or claim it.</summary>
    public sealed record WindowOpened(Card Card, ImmutableArray<int> Seats) : RoundEvent;

    public sealed record Claimed(int Seat, ImmutableArray<Card> HandCards, Card Taken, int FromSeat) : RoundEvent;

    public sealed record SkippedClaim(int Seat) : RoundEvent;

    public sealed record Returned(int Seat, Card Card, int ToSeat) : RoundEvent;

    public sealed record WinDeclared(int Seat, Card? Card, bool ByClaim) : RoundEvent;

    public sealed record SkippedWin(int Seat, bool ByClaim) : RoundEvent;

    /// <summary>A fault committed while doing <paramref name="Action"/> with <paramref name="Card"/> (and <paramref name="With"/>, for an eat: the taken card).</summary>
    public sealed record Faulted(int Seat, Fault Fault, FaultAction Action, Card Card, Card? With) : RoundEvent;

    /// <summary>The seat is flagged (bị báo) from now on.</summary>
    public sealed record Flagged(int Seat) : RoundEvent;

    /// <summary>The window closed with this winner (the first by priority among those who declared).</summary>
    public sealed record Won(int Seat, WinContext Win) : RoundEvent;

    public sealed record Called(int Seat, CallVerdict Verdict) : RoundEvent;

    public sealed record Drawn(DrawReason Reason) : RoundEvent;

    /// <summary>The machine made <paramref name="Move"/> for the seat (clock out, or a flagged seat).</summary>
    public sealed record MachinePlayed(int Seat, Move Move) : RoundEvent;
}

/// <summary>The result of a move: the round after it, what happened, or why it was refused (then the round is unchanged).</summary>
public sealed record RoundChange(Round Round, ImmutableArray<RoundEvent> Events, Refusal? Refused)
{
    public bool Accepted => Refused is null;

    /// <summary>
    /// The change one action at a time — the move, then each move the machine made after it (a flagged seat's, a clock's) — each with
    /// the round it left: what a narrator tells, frame by frame. Their events, in order, are <see cref="Events"/>.
    /// </summary>
    public ImmutableArray<RoundMoment> Moments { get; init; } = [];
}

/// <summary>One action of a change and the round right after it.</summary>
public sealed record RoundMoment(ImmutableArray<RoundEvent> Events, Round Round);
