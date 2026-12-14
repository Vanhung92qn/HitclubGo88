using System.Text.Json.Nodes;
using Platform.GameHost.Games.Live.Shell;

namespace Platform.GameHost.Games.Live.C5;

/// <summary>
/// One C5 live table as the core's game socket serves it (docs/THIET-KE-LIVE.md §6.2, C3b step 3). Its game lane gives it: the
/// frames, the commands and their codes are the lane's. The core gives the socket at <see cref="C5LiveHosting.SocketPath"/>, its
/// ticket, the table as this host reads it (<see cref="LiveTables"/>) and the bets' way (<see cref="ILiveBetDesk"/>). Registered
/// as a singleton <see cref="IC5LiveGame"/>; two games of one wire id, or a game whose table is not read here (no rules given), stop
/// the host at startup.
/// </summary>
internal interface IC5LiveGame
{
    /// <summary>Our game id (323…): the table <see cref="LiveTables"/> reads for it.</summary>
    short GameId { get; }

    /// <summary>
    /// The <c>gameId</c> the page names in its socket URL, exactly as it spells it: <c>bc_77784</c> (C5BCLConfig.ts:21, 69-71),
    /// <c>dt_314</c> for Rồng Hổ (C5_RHLDefine.ts:113, 208) — not always what its commands carry.
    /// </summary>
    string WireGameId { get; }

    /// <summary>The game's part of <paramref name="socket"/>, made once its ticket stood for a live login.</summary>
    IC5LiveSeat Seat(C5LiveSocket socket);

    /// <summary>
    /// How fast a page of this game may send (live-core-13): <see cref="C5MessageBudget.Default"/> unless the lane names its own — a page
    /// whose every click costs more than one message (Roulette C5: a bet, then a TOP_TIP after each table change it is told) needs more.
    /// </summary>
    C5MessageBudget MessageBudget => C5MessageBudget.Default;
}

/// <summary>
/// How fast a page of a C5 game may send (live-core-13): <see cref="Burst"/> messages at once, then one more every
/// <see cref="Interval"/>. Past it the socket's reading waits for the next one it earns — nothing is closed, dropped or reordered: the
/// page's messages arrive late (a bet after its round's close is refused, and told), and a page that floods slows only itself.
/// </summary>
internal sealed record C5MessageBudget(int Burst, TimeSpan Interval)
{
    /// <summary>A page opens with two commands, then a bet a click: 20 at once, one more every 250 ms.</summary>
    public static C5MessageBudget Default { get; } = new(20, TimeSpan.FromMilliseconds(250));

    /// <summary>One a budget may be: 1 … 10,000 at once, one more every 1 ms … 24 h. Another stops the host at startup.</summary>
    public bool IsSound => Burst is >= 1 and <= 10_000 && Interval >= TimeSpan.FromMilliseconds(1) && Interval <= TimeSpan.FromHours(24);
}

/// <summary>A game's part of one C5 socket: called on the socket's one work loop, one call at a time.</summary>
internal interface IC5LiveSeat
{
    /// <summary>
    /// The table as this host last read it. Not a <paramref name="heartbeat"/>: tell the page what changed since this seat last told
    /// it — the first call is the socket's opening. A heartbeat (nothing sent for <see cref="C5LiveSocket.Heartbeat"/>): the frame that
    /// says the table as it stands — every family closes a socket that stays silent (Rồng Hổ after 3 s, C5_RHLNetworkController.ts:
    /// 66-75; Sicbo after about 6 s, C5SBL_GameController.ts:851-858; Bầu Cua after 10 s, C5BCLNetWorkHandler.ts:223-226).
    /// </summary>
    Task TellAsync(LiveTableView view, bool heartbeat, CancellationToken stop);

    /// <summary>
    /// A command of the page: its <c>code</c> and the whole object — <c>{code, tableId, gameId, …}</c> (C5BCLNetWorkHandler.ts:
    /// 133-175, C5SBL_WebSocketHandler.ts:50-93). One whose <c>gameId</c> names another game than the page's URL the seat drops
    /// (<see cref="C5LiveSocket.NamesAnotherGame"/>): a family does not always send one.
    /// </summary>
    Task HandleAsync(int code, JsonObject command, CancellationToken stop);
}
