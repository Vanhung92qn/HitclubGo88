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
}
