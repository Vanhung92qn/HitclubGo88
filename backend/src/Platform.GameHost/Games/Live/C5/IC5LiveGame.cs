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
    /// 133-175, C5SBL_WebSocketHandler.ts:50-93). Whether its <c>gameId</c> is this game's the seat judges: a family does not always
    /// send the URL's.
    /// </summary>
    Task HandleAsync(int code, JsonObject command, CancellationToken stop);
}
