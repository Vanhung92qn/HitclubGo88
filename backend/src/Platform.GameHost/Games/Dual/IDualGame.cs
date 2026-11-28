using Platform.GameHost.Realtime;

namespace Platform.GameHost.Games.Dual;

/// <summary>
/// One game of the Dual socket — zone "ShakeDisk" on /ws/dual (docs/HOP-DONG-DUAL.md §3): Bầu Cua Lộc Thú (gid 16) and Xóc
/// Đĩa Tứ Linh (gid 14) share it, two at once on one socket. Registered by the game from its own folder; the gateway reads
/// every one at startup (<see cref="DualGateway"/>).
/// </summary>
internal interface IDualGame
{
    /// <summary>The client's game id: the gid of every frame the game sends, and of a request that names one.</summary>
    long GameId { get; }

    /// <summary>
    /// The plugins the client reaches the game by — one per room: Tứ Linh its table list and four rooms, Bầu Cua one. None of
    /// them another game's.
    /// </summary>
    IReadOnlyList<string> Plugins { get; }

    /// <summary>The game's requests, each on one of its plugins.</summary>
    IReadOnlyList<DualCommand> Commands { get; }
}

/// <summary>
/// One request of a Dual game, <c>[6, "ShakeDisk", Plugin, {cmd: Command, …}]</c>: declared as a <see cref="ZoneCommand"/>
/// is — how it waits, what it may spend, whether its zone must be logged in, and who answers.
/// </summary>
/// <param name="Stakes">A bet: refused, with its words in the game's error frame, for a person the admin banned from the game (part B2, gate G1).</param>
internal sealed record DualCommand(
    string Plugin,
    long Command,
    QueueClass Queue,
    RequestBudget? Budget,
    bool RequiresLogin,
    IZoneCommandHandler Handler,
    bool Stakes = false,
    bool Chats = false);
