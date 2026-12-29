using System.Collections.Immutable;

namespace Platform.GameHost.Tables;

/// <summary>
/// The watch of a seat no person is behind: one of the platform's own bots (docs/THIET-KE-BOT-GAME-BAI.md §4.7). A table tells
/// it what it tells a socket. What a table does NOT do where only machines sit is the table's own rule, asked of the seat it
/// made with such a watch: nobody there waits for anybody, so the idle policy takes no machine away for not starting or not
/// being ready, nor closes a table a machine sits at alone; and no round is ever dealt that deals no person in.
/// </summary>
internal interface IMachineWatch : ISeatWatch
{
    /// <summary>The player the machine plays for: the seat's own.</summary>
    long PlayerId { get; }

    /// <summary>
    /// THE WHOLE TRUTH of the round in progress — every dealt seat's own view, this machine's among them, in the order the
    /// table dealt them (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F: the super-expert that sees every hand). A SANDBOX feature
    /// the owner asked for (CLAUDE.md §"Bối cảnh" 4; docs/TINH-NANG-CHO-PHEP.md), deliberately past rule 17's "a bot sees only
    /// its own view": the views are handed to this machine IN PROCESS and NEVER written to a socket — only a watch that is a
    /// machine is ever given them (<see cref="TableAudience.SeeTruth"/>), so no hidden card leaves the table on the wire. The
    /// table pushes it at the deal and at every step, BEFORE the step's frames: whoever reads "your turn" has already been shown
    /// the hands as that turn finds them. A machine that does not want it ignores it.
    /// </summary>
    /// <param name="to">The binding the truth is for: a truth told to an old binding is dropped, as a frame is.</param>
    /// <param name="give">The table drew this round as one the bots give to the people at the table (docs/THIET-KE-BOT-GAME-BAI.md §4.9, part F).</param>
    void SeeTruth(RoomBinding to, ImmutableArray<SeatView> views, bool give);

    /// <summary>
    /// What everybody at the table has just been told of a round — it was dealt, or its result is on show —, in one shape for every game: who
    /// was dealt in and, at its end, what each won or lost as its settlement wrote it. For a machine that talks about it
    /// (docs/THIET-KE-BOT-GAME-BAI.md §13); no card is in it, nothing a page is not told. Handed after the frames that said it, and dropped
    /// by a machine that is behind, as the truth is.
    /// </summary>
    /// <param name="to">The binding it is for, as for a frame.</param>
    void SeeRound(RoomBinding to, TableRoundSeen seen);
}

/// <summary>A round as everybody at its table knows it: dealt, or over with its result on show.</summary>
/// <param name="ShownFor">How long the pages show its result from now; null while the round is only dealt.</param>
/// <param name="Seats">The seats of its deal.</param>
internal sealed record TableRoundSeen(long RoundId, TimeSpan? ShownFor, ImmutableArray<TableSeatSeen> Seats);

/// <summary>A seat of a round everybody knows of.</summary>
/// <param name="Net">What the round won it, its rake taken, or lost it (below zero): 0 at the deal.</param>
internal readonly record struct TableSeatSeen(long PlayerId, long Net);
