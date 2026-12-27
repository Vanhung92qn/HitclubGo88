using System.Collections.Frozen;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.Protocol;
using Platform.Protocol.Dual;
using Platform.Protocol.Live;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Realtime.Dialects;

/// <summary>
/// The Sunwin client's wire (generation A): MessagePack or JSON, each frame in its own codec (C11); the lobby, minigame and Dual
/// sockets with their zones; admission by <c>?token=</c>; the frames of <see cref="ServerFrames"/> — each answer here is exactly
/// the expression the session sent before the dialects came (step 1.3: Sunwin's bytes do not change). Client sources and
/// abbreviations: see <see cref="SocketSession"/> and <see cref="ServerFrames"/>. Contract: docs/HOP-DONG-DANG-NHAP.md.
/// </summary>
internal sealed class SunwinSocketDialect : ISocketDialect
{
    public static SunwinSocketDialect Instance { get; } = new();

    /// <summary>
    /// The sockets this phase serves, among those get-bid hands out (ClientConfigEndpoints.BuildGetBid): the lobby and
    /// the minigame socket, binary and JSON, and the Dual socket (docs/HOP-DONG-DUAL.md) — one path: get-bid has one URL for
    /// it, and every frame's codec is its own (C11) — and the Sunwin live pages' two (docs/THIET-KE-LIVE.md §6.1), served as the Dual
    /// socket is. The others open only inside games, which come with their own phases.
    /// </summary>
    private static readonly FrozenSet<string> Served =
        new[] { "cardgame", "cardgame-json", "minigame", "minigame-json", "dual", "tx-live", "xd-live" }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// The paths of the table servers, binary and JSON, with the slot each names (docs/THIET-KE-P6.md §4.4): get-bid hands
    /// them out as <c>servers[]</c>, and a page opens the one of the slot that holds its table. A host that holds card
    /// tables takes all four — its own slot's and the other's: what a socket is met with there is its session's to decide,
    /// at the table host's door (<see cref="Tables.ITableDoor"/>), at each LogIn of its card-game zone. A host that holds no
    /// table serves none of them, as before the tables came.
    /// </summary>
    private static readonly FrozenDictionary<string, int> TableServerPaths = new Dictionary<string, int>
    {
        ["cardgame-s1"] = 1,
        ["cardgame-s1-json"] = 1,
        ["cardgame-s2"] = 2,
        ["cardgame-s2-json"] = 2,
    }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly FrozenSet<string> Every = Served.Union(TableServerPaths.Keys).ToFrozenSet(StringComparer.Ordinal);

    private SunwinSocketDialect()
    {
    }

    public IReadOnlySet<string> Paths => Every;

    /// <summary>The page opens the socket of the slot a room names: <c>/ws/cardgame-s&lt;sid&gt;</c> (docs/THIET-KE-P6.md §4.4).</summary>
    public bool FollowsServerId => true;

    /// <summary>Each a toast (cmd 1) behind cmd 104 (<see cref="LoggedIn"/>).</summary>
    public bool TellsNotices => true;

    /// <summary>Never: the page buys with its own 699 after the snapshot; a sixth element of its JoinRoom is read as nothing.</summary>
    public bool BuysInAtJoin => false;

    public long PingType => Heartbeat.PingType;

    public bool Serves(string endpoint) => Served.Contains(endpoint);

    public int? SlotOf(string endpoint) => TableServerPaths.TryGetValue(endpoint, out var slot) ? slot : null;

    /// <summary>
    /// Admission: ?token= (the wsToken, GameNetworkHandler.ts:28-30) must name a login, live or ended (§4.5.6): the LogIn of an
    /// ended one says why, where a 401 told the client nothing (C10).
    /// </summary>
    public string HandleOf(HttpRequest request) => request.Query["token"].ToString();

    public string? SubProtocolOf(HttpRequest request) => null;

    public bool Accepts(WebSocketMessageType codec) => true;

    /// <summary>
    /// The client's ping in the exact shape it sends, read and answered without a node tree: nearly all the traffic of a socket at
    /// rest, and through the tree the garbage that set the host's collections (<see cref="Heartbeat"/>).
    /// </summary>
    public bool TryAnswerPing(ReadOnlyMemory<byte> message, bool binary, out byte[] pong)
    {
        if (Heartbeat.TryReadPing(message, binary, out var id))
        {
            pong = Heartbeat.Pong(id, binary);
            return true;
        }

        pong = [];
        return false;
    }

    /// <summary>Every frame the client sends is [type, zone, …] (Define.ts:1147-1153): anything else did not come from it.</summary>
    public bool TryReadHead(JsonArray items, out long type, out string zone)
    {
        zone = "";
        type = 0;
        return items.Count >= 2 && FrameValues.TryInteger(items[0], out type) && FrameValues.TryText(items[1], out zone);
    }

    /// <summary>A number, as every Sunwin request writes its cmd: digits in a string are no cmd (docs/HOP-DONG-TAI-XIU.md).</summary>
    public bool TryReadCommand(JsonNode? cmd, out long command) => FrameValues.TryInteger(cmd, out command);

    /// <summary>[7, "Simms", n, 0] on BOTH sockets — the minigame socket pings with zone "Simms" too (MGNH:103-114); id at index 2.</summary>
    public JsonArray PongTo(JsonArray ping) =>
        ServerFrames.Pong(ping.Count > 2 && FrameValues.TryInteger(ping[2], out var id) ? id : 0);

    /// <summary>
    /// Aviator's socket says "XGame" (AviatorNetWorkHandler.ts:74); it is served where the Dual zone is, its plugin naming its game
    /// (docs/THIET-KE-AVIATOR.md section 4). The Sunwin live pages say "Livestream" (docs/THIET-KE-LIVE.md §6.1): served where the
    /// Dual zone is too, their plugins naming their games.
    /// </summary>
    public string ZoneOf(string wireZone, out bool livePage)
    {
        livePage = wireZone == LiveWire.Zone;
        return wireZone == DualWire.XGameZone || livePage ? SocketSession.DualZone : wireZone;
    }

    public bool ServesZone(string zone) => zone is SocketSession.LobbyZone or SocketSession.MiniGameZone or SocketSession.DualZone;

    /// <summary>[1, zone, "", "", {info, signature, …}] (GNH:91-104, MGNH:72-84): only the signature is checked.</summary>
    public string? CredentialOf(JsonArray logIn) =>
        logIn.Count > 4 && logIn[4] is JsonObject payload && FrameValues.TryText(payload["signature"], out var value) ? value : null;

    public JsonArray LogInSucceeded() => ServerFrames.LogInSucceeded();

    /// <summary>
    /// A refused LogIn as its zone's client reads one: [1,false,…,words] — but a live page has no branch for that
    /// (TaiXiuLiveStreamNetwordHandler.ts:144-147) and is told [2,true,R], as a kick is told (docs/THIET-KE-LIVE.md §6.1).
    /// </summary>
    public JsonArray LogInRefused(string zone, bool livePage, LoginEnd end, string words) =>
        zone == SocketSession.DualZone && livePage ? ServerFrames.LoggedOut(LogOutReasonOf(end)) : ServerFrames.LogInFailed(words);

    /// <summary>[2, zone]'s answer: 0, a plain logout (GPM:519).</summary>
    public JsonArray LoggedOut() => ServerFrames.LoggedOut(0);

    /// <summary>
    /// The lobby is told with [2,true,R]; the minigame silently (its socket ignores [2,…], C4); the Dual zone as the lobby is (its
    /// client reads R and closes its games, DualSocket.ts:98-101).
    /// </summary>
    public JsonArray? Kicked(string zone, LoginEnd reason) =>
        zone == SocketSession.MiniGameZone ? null : ServerFrames.LoggedOut(LogOutReasonOf(reason));

    /// <summary>Never: a kicked socket stays open for the next LogIn, as it always did (docs/THIET-KE-P4.md §4.5.2).</summary>
    public bool ClosesWhenKicked(LoginEnd reason) => false;

    /// <summary>
    /// The Dual zone is answered as the minigame's: no USER_INFO — its games close on one carrying lr (docs/HOP-DONG-DUAL.md §1).
    /// A Sunwin live page is on the Dual zone too, but it reads SET_USER_INFO to show the player's name and avatar
    /// (TaiXiuLiveStreamController, XocDiaLiveStreamController) and does not close on it, so a live socket alone gets one. The
    /// lobby gets cmd 100 and 104, then each notice a toast (cmd 1).
    /// </summary>
    public JsonArray[] LoggedIn(string zone, bool livePage, LoggedInView view)
    {
        var session = view.Session;
        return livePage
            ?
            [
                ServerFrames.LogInSucceeded(),
                ServerFrames.UserInfo(session.PlayerId, session.DisplayName, view.Balances.Gold, view.Balances.Safe, Avatars.UrlFor(session.PlayerId, session.AvatarId), view.LastRoom, session.Phone, session.Email),
            ]
            : zone is SocketSession.MiniGameZone or SocketSession.DualZone
            ? [ServerFrames.LogInSucceeded()]
            :
            [
                ServerFrames.LogInSucceeded(),
                ServerFrames.UserInfo(session.PlayerId, session.DisplayName, view.Balances.Gold, view.Balances.Safe, Avatars.UrlFor(session.PlayerId, session.AvatarId), view.LastRoom, session.Phone, session.Email),
                ServerFrames.MessagesAndNews(unread: 0, tickerLines: view.TickerLines, newNews: 0),
                .. view.Notices.IsDefault
                    ? []
                    : view.Notices.Where(notice => !string.IsNullOrEmpty(notice.Body)).Select(notice => TableFrames.Error(notice.Body)),
            ];
    }

    public JsonArray? RefreshMoney(long gold, long safe) => ServerFrames.RefreshMoney(gold, safe);

    /// <summary>The push's own frame, cmd 310: the client reads both the same way (C12).</summary>
    public JsonArray BalancesAnswer(long gold, long safe) => ServerFrames.RefreshMoney(gold, safe);

    public JsonArray? MessagesAndNews(long unread, IReadOnlyList<string> tickerLines, long newNews) =>
        ServerFrames.MessagesAndNews(unread, tickerLines, newNews);

    /// <summary>None: cmd 104's <c>ur</c> is this client's bell (docs/HOP-DONG-TAI-KHOAN-SANH.md §3.4).</summary>
    public JsonArray? MailArrived() => null;

    /// <summary>cmd 104 carries the bell and the news mark itself (<see cref="MessagesAndNews"/>).</summary>
    public bool CountsInboxByItself => false;

    /// <summary>None: this client draws the ticker from the cmd 104 it is sent.</summary>
    public JsonArray[] TickerShown(IReadOnlyList<string> tickerLines) => [];

    /// <summary>
    /// The LogOut reason a kick sends (GPM:576-656, docs/THIET-KE-P4.md §4.5.2): 4 "signed in on another device" for a
    /// login replaced, 1 "removed from the system" for a revoked token, a locked account or an admin's ending (V541), 0 (silent) for a sign-out
    /// elsewhere, a login past its time, or a maintenance of the whole site (V561): the page goes back to its sign-in, and the sign-in tells
    /// until when the site is closed (IdentityMessages.MaintenanceUntil) — "removed from the system" would read as a punishment.
    /// </summary>
    internal static long LogOutReasonOf(LoginEnd reason) => reason switch
    {
        LoginEnd.Replaced => 4,
        LoginEnd.RefreshTokenReplayed or LoginEnd.Locked or LoginEnd.AdminEnded => 1,
        _ => 0,
    };
}
