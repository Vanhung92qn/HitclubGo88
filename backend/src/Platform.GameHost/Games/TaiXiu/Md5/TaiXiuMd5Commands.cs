using System.Text.Json.Nodes;
using Games.TaiXiu.Md5;
using Platform.GameHost.Games.TaiXiu.Classic;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.TaiXiu.Md5;
using Platform.Protocol.TaiXiu.Md5;
using static Platform.GameHost.Realtime.SocketConnection;

namespace Platform.GameHost.Games.TaiXiu.Md5;

/// <summary>
/// Tài Xỉu MD5's requests on the generation-B clients' minigame socket — <c>["6","MiniGame","taixiuKCBPlugin",{cmd,…}]</c>
/// (docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §2) — as the zone table declares them: the family's commands over this game's own parts
/// (<see cref="TaiXiuMd5Hosting"/>), with budgets of their own — a player's Tài Xỉu 100 spends none of them —, and its own session detail.
/// Its plugin is not Tài Xỉu 100's: no command of one reaches the other.
/// </summary>
internal sealed class TaiXiuMd5Commands(
    TaiXiuBetCommand bet,
    TaiXiuSubscribeCommand subscribe,
    TaiXiuUnsubscribeCommand unsubscribe,
    TaiXiuMd5SessionDetailCommand sessionDetail,
    TaiXiuChatCommand chat,
    TaiXiuClassicJackpotHistoryCommand jackpotHistory,
    TaiXiuLobbyFollower lobbyFollower)
{
    /// <summary>
    /// MD5's icon in the generation-B lobby, one of the followers of the lobby's 10001 and 10002 (<see cref="TaiXiuLobbyFollower"/>; 2011 and
    /// 1015, docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §3.10): its own watch in the zone, apart from Tài Xỉu 100's (<see cref="TaiXiuLobbyWatch.KeyOf"/>).
    /// </summary>
    public ILobbyFollower LobbyFollower => lobbyFollower;

    /// <summary>Bets per socket, as Tài Xỉu 100's (<see cref="TaiXiuClassicCommands.Bets"/>): 10 at once, then one every half second.</summary>
    public static readonly RequestBudget Bets = new("taixiu md5 bets", 10, TimeSpan.FromMilliseconds(500));

    /// <summary>The session detail and the jackpot's history, per PLAYER, as Tài Xỉu 100's (<see cref="TaiXiuClassicCommands.Queries"/>).</summary>
    public static readonly RequestBudget Queries = new("taixiu md5 queries", 5, TimeSpan.FromMilliseconds(250), PerPlayer: true);

    /// <summary>Subscriptions (2000) per socket, as Tài Xỉu 100's (<see cref="TaiXiuClassicCommands.Subscriptions"/>).</summary>
    public static readonly RequestBudget Subscriptions = new("taixiu md5 subscriptions", 3, TimeSpan.FromSeconds(2));

    /// <summary>Chat lines per PLAYER, as Tài Xỉu 100's (<see cref="TaiXiuClassicCommands.Chat"/>): the room is this game's alone.</summary>
    public static readonly RequestBudget Chat = new("taixiu md5 chat", 2, TimeSpan.FromSeconds(3), PerPlayer: true);

    /// <summary>Stops watching (2001) per socket, as Tài Xỉu 100's (<see cref="TaiXiuClassicCommands.Unsubscriptions"/>).</summary>
    public static readonly RequestBudget Unsubscriptions = new("taixiu md5 unsubscriptions", 3, TimeSpan.FromSeconds(2));

    /// <summary>
    /// 2000 subscribe, 2001 stop watching, 2002 bet, 2008 chat, 2009 session detail, 2010 the jackpot's history (always empty). Never 2004:
    /// no screen asks for it — the bet history goes over REST (contract §2, §8).
    /// </summary>
    public IReadOnlyList<ZoneCommand> Declared
    {
        get
        {
            var wire = TaiXiuMd5SimmsJsonWire.Instance;
            return
            [
                new(TaiXiuMd5Wire.Zone, TaiXiuMd5Wire.Plugin, TaiXiuMd5Wire.Subscribe, QueueClass.Foldable, Subscriptions, RequiresLogin: true, subscribe),
                new(TaiXiuMd5Wire.Zone, TaiXiuMd5Wire.Plugin, TaiXiuMd5Wire.Unsubscribe, QueueClass.Ordered, Unsubscriptions, RequiresLogin: true, unsubscribe),
                new(TaiXiuMd5Wire.Zone, TaiXiuMd5Wire.Plugin, TaiXiuMd5Wire.Bet, QueueClass.Ordered, Bets, RequiresLogin: true, bet,
                    new ZoneStake(_ => TaiXiuMd5Game.GameId, (_, words) => wire.BetRefused(words))),
                new(TaiXiuMd5Wire.Zone, TaiXiuMd5Wire.Plugin, TaiXiuMd5Wire.Chat, QueueClass.Droppable, Chat, RequiresLogin: true, chat,
                    Chat: new ZoneChat(_ => TaiXiuMd5Game.GameId, (_, words) => wire.Error(words))),
                new(TaiXiuMd5Wire.Zone, TaiXiuMd5Wire.Plugin, TaiXiuMd5Wire.SessionDetail, QueueClass.Ordered, Queries, RequiresLogin: true, sessionDetail),
                new(TaiXiuMd5Wire.Zone, TaiXiuMd5Wire.Plugin, TaiXiuMd5Wire.JackpotHistory, QueueClass.Ordered, Queries, RequiresLogin: true, jackpotHistory),
            ];
        }
    }
}

/// <summary>
/// SESSION DETAIL 2009, <c>["6","MiniGame","taixiuKCBPlugin",{cmd:2009,sid:"&lt;n&gt;",aid:"1"}]</c> — the statistics button (the session
/// shown − 1, TXM:501) and the popup's arrows (TKP5:388, 393) — answered for an ENDED session alone (contract §3.7): a settled one in full,
/// one refunded whole as itself (<c>ended</c> false: "Phiên lỗi - Hoàn tiền"). Anything else — a session still running or not yet paid, an
/// unknown one, a request it cannot serve, a database that fails — is told "not ended" under a session the client then says "Phiên chưa
/// kết thúc" of: never the dice, the key or the <c>rs</c> of a round that has not ended (§6). The client puts up an overlay until its
/// answer: every request is answered. With the virtual table on (<paramref name="table"/>), an ended session lists its guests' chips beside
/// its bets: the client adds the list up itself (TKP5:152-183), and its sums are the totals the round showed (§13).
/// </summary>
internal sealed class TaiXiuMd5SessionDetailCommand(
    ITaiXiuMd5Commitments sessions,
    DatabaseWork database,
    TaiXiuRoundView view,
    TaiXiuMd5VirtualTable? table = null)
    : IZoneCommandHandler, IZoneCommandRefusal
{
    private static TaiXiuMd5SimmsJsonWire Wire => TaiXiuMd5SimmsJsonWire.Instance;

    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        if (!Wire.TryReadNumber(request.Body["sid"], out var sid)
            || !Wire.TryReadNumber(request.Body["aid"], out var asset) || asset != TaiXiuMd5Wire.Asset)
        {
            return request.Reply(NotEnded(request));
        }

        Md5Session? session;
        try
        {
            session = await database.BoundedAsync(token => sessions.ReadSessionAsync(sid, TaiXiuSessionDetailCommand.MaxBets, token), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            TaiXiuLog.QueryFailed(request.Logger, TaiXiuMd5Wire.SessionDetail, ex);
            return request.Reply(NotEnded(request));
        }

        if (session is null)
        {
            return request.Reply(NotEnded(request));
        }

        if (session.Bets.Count >= TaiXiuSessionDetailCommand.MaxBets)
        {
            TaiXiuLog.SessionDetailAtBound(request.Logger, session.Sid, TaiXiuSessionDetailCommand.MaxBets);
        }

        return request.Reply(TaiXiuMd5SimmsJsonWire.SessionDetail(table?.WithGuests(session) ?? session));
    }

    /// <summary>Over the budget, or from a zone not logged in: "not ended" all the same.</summary>
    public Closing? Refuse(ZoneRequest request, Unserved why) => request.Reply(NotEnded(request));

    /// <summary>"Not ended" under the session asked for, or the round this host shows when that is later — or when none could be read.</summary>
    private JsonArray NotEnded(ZoneRequest request)
    {
        var asked = Wire.TryReadNumber(request.Body["sid"], out var sid) ? sid : 0;
        return Wire.SessionNotEnded(Math.Max(asked, view.Current?.Sid ?? 0));
    }
}
