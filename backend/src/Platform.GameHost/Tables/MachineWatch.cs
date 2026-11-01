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
}
