namespace Games.Poker.Aof;

/// <summary>
/// How long each phase of a hand lasts (docs/THIET-KE-POKER-AOF.md §4.3) — long enough for the client's animations, whose
/// lengths come from its own constants (docs/HOP-DONG-POKER-AOF.md §6.4, §7). No clock here: the times are added to the
/// moments the database stamped.
/// </summary>
public static class AofClock
{
    /// <summary>Phase 1: the blinds go in (0.5 s of chips).</summary>
    public static readonly TimeSpan Blinds = TimeSpan.FromSeconds(1.5);

    /// <summary>Phase 3: the holes are dealt (≈ 0.8 s for four seats) and turned (0.4 s).</summary>
    public static readonly TimeSpan Dealing = TimeSpan.FromSeconds(1.5);

    /// <summary>A seat's turn — the first one also holds the client's squeeze (5 to 7 s).</summary>
    public static readonly TimeSpan Turn = TimeSpan.FromSeconds(15);

    /// <summary>Phase 5 with a showdown: the chips to the pots, the pots split, the holes turned.</summary>
    public static readonly TimeSpan Reveal = TimeSpan.FromSeconds(2.5);

    /// <summary>Phase 5 of a hand one seat won alone: the bet nobody answered comes back.</summary>
    public static readonly TimeSpan Return = TimeSpan.FromSeconds(1.5);

    /// <summary>Phase 6: flop, turn and river with the chances after each (≈ 5.7 s).</summary>
    public static readonly TimeSpan Board = TimeSpan.FromSeconds(6);

    /// <summary>Phase 7 after a showdown: at least 7.97 s plays the client's whole finish (FinishState7985).</summary>
    public static readonly TimeSpan FinishShown = TimeSpan.FromSeconds(8.5);

    /// <summary>Phase 7 of a hand won alone: the client's still finish (2 s or more).</summary>
    public static readonly TimeSpan FinishAlone = TimeSpan.FromSeconds(3);

    /// <summary>Phase 8: the window between two hands to cash out.</summary>
    public static readonly TimeSpan Confirm = TimeSpan.FromSeconds(3);

    /// <summary>When the phases after the last move begin, from the moment the hand closed.</summary>
    public static AofEnding Ending(DateTimeOffset closedAt, bool showdown)
    {
        var resultAt = closedAt + (showdown ? Reveal : Return);
        var finishAt = showdown ? resultAt + Board : resultAt;
        var confirmAt = finishAt + (showdown ? FinishShown : FinishAlone);
        return new AofEnding(closedAt, showdown ? resultAt : null, finishAt, confirmAt, confirmAt + Confirm);
    }
}

/// <summary>When the phases after the last move begin: 5 at <paramref name="ShowdownAt"/>, 6 (only with a showdown), 7, 8, and the hand's end.</summary>
public readonly record struct AofEnding(DateTimeOffset ShowdownAt, DateTimeOffset? ResultAt, DateTimeOffset FinishAt, DateTimeOffset ConfirmAt, DateTimeOffset EndsAt);
