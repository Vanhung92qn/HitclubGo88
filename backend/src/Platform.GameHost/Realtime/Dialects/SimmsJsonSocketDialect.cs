using System.Collections.Frozen;
using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.Protocol.Live;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Realtime.Dialects;

/// <summary>
/// The wire of the generation-B clients of the "Simms" family (Hitclub, Go88; docs/cong/go88/HOP-DONG-DANG-NHAP.md §3): JSON text
/// only; the card socket (zone "Simms") and the minigame socket (zone "MiniGame"), each at the full URL the profile gives
/// (<c>server_vg.card_game.uri</c>, <c>.mini_game.uri</c>, GCM:808-813, opened as given, WHB:191); admitted by the subprotocol
/// <c>["jwt", token2]</c> (WSC:29-38). Step 1.3: the envelope, the ping, the LogIn and its answers, the LogOut and the kick.
/// The Live socket (L4a, docs/cong/go88/HOP-DONG-LIVE.md §1): zone <see cref="LiveGenerationBWire.Zone"/> at the URL of the profile's
/// <c>configLivestream.urlSocketLiveGames</c>, the same subprotocol (WLGH:86-91, WSC:29-38), served where the Dual zone is.
/// Step 2.2 (HOP-DONG-DANG-NHAP.md §4.1-§4.2): the lobby's frames — USER_INFO cmd 100, without which the client never leaves its
/// loading screen (LS:651-706), cmd 104's ticker, the balance push cmd 317 and the answer to cmd 310 (BS:287-299, WCH:349-364), the
/// ledger's own balance — and code 105 for a login past its time. Every game's frames are Pha 3's. Client sources under
/// H:\out\go88_moi_PROJECT\assets\scripts\: WSC = T020/WebSocketConnecter.ts, WHB = T642/WSHandlerBase.ts, WCH =
/// T642/WSCardGameHandle.ts, WMH = T642/WSMiniGamesHandle.ts, MGN = T589/MiniGameNode.ts, LS = T592/LoadingScene.ts, GCM =
/// T606/GameConfigManager.ts, BS = T070/BaseScene.ts, BC = T602/BroadCast.ts, MCH = T642/MessageCardGameHandler.ts, CGR =
/// T642/CardGameCommonRequest.ts, WLGH = T642/WSLiveGamesHandle.ts. Hitclub's (H:\out\hitclub_PROJECT) reads these frames the same
/// way, at T643 for T642 and BaseScene's lines a few lower, its BaseScene without <c>chip</c>.
/// <para>The card tables (docs/cong/go88/HOP-DONG-BAN-CHOI.md; docs/cong/go88/THIET-KE-BAN-CHOI.md §2, D1): the card socket is the
/// path of the host's own slot — its client plays every seat on that one socket, and never opens another by <c>sid</c> (§5) —, and
/// cmd 100 sends the page back to its table (<c>lr</c>, §4) under the client's gid.</para>
/// </summary>
internal sealed class SimmsJsonSocketDialect : ISocketDialect
{
    /// <summary>The subprotocol the client names first, the handle after it (WSC:29-38); the upgrade answers with it.</summary>
    public const string JwtSubProtocol = "jwt";

    /// <summary>The card socket's path: the lobby's and, on a host that holds card tables, the table server's of its slot.</summary>
    public const string CardPath = "card";

    /// <summary>A dialect of a host that holds no card table: its card socket is no slot's path.</summary>
    public static SimmsJsonSocketDialect Instance { get; } = new(cardSlot: null, SocketDialects.SimmsJsonTables);

    private readonly int? _cardSlot;
    private readonly TableWireTable _tables;

    // Response types (WHB:420-468).
    private const long LogInResponse = 1;
    private const long LogOutResponse = 2;
    private const long ExtensionResponse = 5;
    private const long PingResponse = 6;

    // The lobby's commands (Global_Message, MCH:209-231).
    private const long UserInfoCommand = 100;
    private const long MessagesAndNewsCommand = 104;
    private const long BroadcastMessageCommand = 10;
    private const long ServerMessageCommand = 7;
    private const long BalancesCommand = 310;
    private const long BalancesPushCommand = 317;

    /// <summary>A LogIn's code for a token past its time: <c>tokenExpireCallback</c>, set on every socket (BS:89-91; WHB:428-430).</summary>
    private const long TokenExpiredCode = 105;

    /// <summary>SERVER_MESSAGE's <c>t</c> MAIL_NOTIFICATION (T063/GameDefine.ts:262-264): the client asks the inbox's count again.</summary>
    private const long MailNotification = 3;

    /// <summary>
    /// The card socket, the minigame socket and the Live socket, at the paths the profile of this portal names (step 2.1; L4a): the
    /// client takes the whole URL from the profile and appends nothing to it (GCM:808-813, WHB:191; WLGH:85-88).
    /// </summary>
    private static readonly FrozenSet<string> Served = new[] { "card", "mini", "live" }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// The session's zone for a frame that names the Dual zone itself: no zone the session serves. The Dual zone is this wire's only
    /// under the Live socket's name; its own name would be a way into it that no client of this wire takes.
    /// </summary>
    private const string NoZone = "";

    /// <param name="cardSlot">The slot of the host's card tables (<c>Tables:Slot</c>); null on a host that holds none.</param>
    /// <param name="tables">The card games of this wire, under their gids (<c>lr.gid</c>).</param>
    public SimmsJsonSocketDialect(int? cardSlot, TableWireTable tables)
    {
        ArgumentNullException.ThrowIfNull(tables);
        _cardSlot = cardSlot;
        _tables = tables;
    }

    public IReadOnlySet<string> Paths => Served;

    /// <summary>Never: the client keeps one card socket, and drops every <c>sid</c> it is told (HOP-DONG-BAN-CHOI.md §5).</summary>
    public bool FollowsServerId => false;

    /// <summary>
    /// Not at the LogIn: the page may still be at its loading screen, whose scene shows no cmd 1 (BS:254-256, 391); the next stake's tile
    /// shows the first, in its <c>mgs</c> (HOP-DONG-BAN-CHOI.md §2.3).
    /// </summary>
    public bool TellsNotices => false;

    /// <summary>
    /// Yes: Liêng, Xì Tố and Poker join with <c>{m}</c> after a booking (BaseScene.ts:404, BuyInViewController.ts:64-68) and send no 699
    /// after the snapshot; a seat's top-up is a 699 (LiengMessageHandler.ts:116-122) — never a join (HOP-DONG-BAN-CHOI.md §2.5).
    /// </summary>
    public bool BuysInAtJoin => true;

    /// <summary>The ping's type: <c>"7"</c>, text, every 5 s (WHB:481-499).</summary>
    public long PingType => 7;

    public bool Serves(string endpoint) => Served.Contains(endpoint);

    /// <summary>
    /// The card socket on a host that holds card tables: the path of the host's own slot (THIET-KE-BAN-CHOI.md §2, D1) — met at that
    /// slot's door, served even while the slot retires, and a seat of another slot closes it (1012). The minigame socket: none.
    /// </summary>
    public int? SlotOf(string endpoint) => endpoint == CardPath ? _cardSlot : null;

    /// <summary>
    /// The handle: the value after <c>jwt</c> in <c>Sec-WebSocket-Protocol</c> (<c>new WebSocket(url, ["jwt", token2])</c>,
    /// WSC:29-38) — "" without it. The web client never puts it in the query: <c>?token=</c> is the Android build's (WSC:31-35), not
    /// served.
    /// </summary>
    public string HandleOf(HttpRequest request)
    {
        var asked = RequestedProtocols(request);
        var at = asked.IndexOf(JwtSubProtocol);
        return at >= 0 && at + 1 < asked.Count ? asked[at + 1] : "";
    }

    /// <summary><c>jwt</c> when the client asked for it: a browser that asked for subprotocols closes a socket answered with none.</summary>
    public string? SubProtocolOf(HttpRequest request) => RequestedProtocols(request).Contains(JwtSubProtocol) ? JwtSubProtocol : null;

    /// <summary>Text only: the client reads every frame with <c>JSON.parse(e.data)</c> (WHB:419) and sends text.</summary>
    public bool Accepts(WebSocketMessageType codec) => codec == WebSocketMessageType.Text;

    /// <summary>No fast path yet: the ping is decoded as any frame.</summary>
    public bool TryAnswerPing(ReadOnlyMemory<byte> message, bool binary, out byte[] pong)
    {
        pong = [];
        return false;
    }

    /// <summary>
    /// [type, zone, …]: the type a number or its digits as text — the ping is <c>["7","Simms","1",n]</c> (WHB:481-499), the
    /// minigame's requests come either way (HOP-DONG-TAI-XIU.md §1) — and the zone text.
    /// </summary>
    public bool TryReadHead(JsonArray items, out long type, out string zone)
    {
        zone = "";
        type = 0;
        return items.Count >= 2 && TryType(items[0], out type) && FrameValues.TryText(items[1], out zone);
    }

    /// <summary>
    /// A number, or its digits in a string: Tài Xỉu's 1007 and 1013 send <c>"cmd":"1007"</c> (TRH:54-74), the other requests a
    /// number (docs/cong/go88/HOP-DONG-TAI-XIU.md section 1).
    /// </summary>
    public bool TryReadCommand(JsonNode? cmd, out long command) => FrameValues.TryIntegerOrDigits(cmd, out command);

    /// <summary>[6, 0, n]: the client reads n at index 2 and compares it with nothing (WHB:481-499).</summary>
    public JsonArray PongTo(JsonArray ping) =>
        new() { Int(PingResponse), Int(0), Int(ping.Count > 3 && FrameValues.TryInteger(ping[3], out var n) ? n : 0) };

    /// <summary>
    /// The Live socket's zone, <see cref="LiveGenerationBWire.Zone"/>, is served where the Dual zone is (as Sunwin's live pages', whose
    /// plugins name their games): Tài Xỉu Live's and Xóc Đĩa Live's plugins are found there (HOP-DONG-LIVE.md §1). The Dual zone's own
    /// name is no zone here (<see cref="NoZone"/>); every other zone is the session's as it is. Never a live page's
    /// (<paramref name="livePage"/> false): that flag has the LogIn read the balances a Sunwin live page's cmd 100 carries, and no frame
    /// of this wire carries them — <see cref="LoggedIn"/> and <see cref="LogInRefused"/> read no live page (the portals' lead, 14/12).
    /// </summary>
    public string ZoneOf(string wireZone, out bool livePage)
    {
        livePage = false;
        return wireZone == LiveGenerationBWire.Zone ? SocketSession.DualZone : wireZone == SocketSession.DualZone ? NoZone : wireZone;
    }

    /// <summary>The card socket's zone, the minigame socket's (LS:615-620, WCH:252-270) and the Live socket's (WHB:528-532).</summary>
    public bool ServesZone(string zone) => zone is SocketSession.LobbyZone or SocketSession.MiniGameZone or SocketSession.DualZone;

    /// <summary>[1, zone, "", "", {agentId, accessToken, reconnect}] (LS:615-620): the access token is the credential.</summary>
    public string? CredentialOf(JsonArray logIn) =>
        logIn.Count > 4 && logIn[4] is JsonObject payload && FrameValues.TryText(payload["accessToken"], out var value) ? value : null;

    /// <summary>[1, true]: index 1 tested for truth; nothing else read (WHB:437-439).</summary>
    public JsonArray LogInSucceeded() => new() { Int(LogInResponse), true };

    /// <summary>
    /// [1, false, code, null, null, words]. A login past its time or idle too long (lead's Q3, 13/12) is code 105, the client's own
    /// "token expired" (WHB:428-430): whichever socket hears it first, the page closes its sockets once and goes back to its sign-in
    /// with its own words (BS:145-170). Every other end is code 0, none of the client's branches — 104 a maintenance that closes the
    /// socket for good, 4003 the native attest (WHB:431-445) —, so the client fails the LogIn: it keeps index 5 and shows the LAST
    /// element, the words (WCH:271-313); the minigame socket closes and logs in again (WMH:89-93).
    /// </summary>
    public JsonArray LogInRefused(string zone, bool livePage, LoginEnd end, string words) =>
        new() { Int(LogInResponse), false, Int(EndsByTime(end) ? TokenExpiredCode : 0), null, null, words };

    /// <summary>[2, true, 0]: the card socket's handler logs out (MGN:505-525).</summary>
    public JsonArray LoggedOut() => new() { Int(LogOutResponse), true, Int(0) };

    /// <summary>
    /// A login past its time or idle too long (the portal lead's S1, 14/12): EVERY socket, the card's and the minigame's, is told
    /// [1, false, 105, null, null, words], the LogIn answer of a token expired — both sockets read it in WHB.onWsReciveMessage
    /// (Go88 T642/WSHandlerBase.ts:428-429, Hitclub T643/WSHandlerBase.ts:428-429; the card's handler calls it, WCH:114-117), and
    /// <c>tokenExpireCallback</c> is set on all three (BS:89-91). Its <c>onTokenExpired</c> runs once whichever socket hears it first —
    /// the latch <c>isCallExpireCallback</c> (Go88 BS:145-147, Hitclub BS:146-148) — closes every socket, and shows one popup. Both
    /// sockets are told, so the page leaves the same way whichever it reads first.
    /// The Live socket is told the same 105: <c>tokenExpireCallback</c> is set on it too (WLGH:105).
    /// <para>
    /// Every other end: the card socket is told [2, true, code] — its popup by code, then back to the site (MGN:537-560); the
    /// minigame socket and the Live socket have no handler for it (WHB:12, only the card socket's is set, MGN:372): logged out silently.
    /// </para>
    /// </summary>
    public JsonArray? Kicked(string zone, LoginEnd reason) =>
        EndsByTime(reason)
            ? LogInRefused(zone, livePage: false, reason, IdentityMessages.WhyLoginEnded(reason))
            : zone == SocketSession.LobbyZone ? new JsonArray { Int(LogOutResponse), true, Int(KickCodeOf(reason)) } : null;

    /// <summary>
    /// A login past its time or idle: the socket is closed once its 105 went out — the page closes it anyway (BS:146-160), and it
    /// has nothing left to log in with. Every other kick leaves it open, as Sunwin's.
    /// </summary>
    public bool ClosesWhenKicked(LoginEnd reason) => EndsByTime(reason);

    /// <summary>
    /// The card socket (zone "Simms"): [1, true], USER_INFO cmd 100 — the loading screen goes on to the lobby only on one without
    /// <c>lr</c> (LS:651-706), and nothing of the client asks for it —, cmd 104, the ticker, then cmd 317 with the very balances of
    /// that cmd 100 (one reading, <see cref="LoggedInView.Balances"/>). <c>lr</c> when the player has a seat at a table of this host
    /// (<see cref="LoggedInView.LastRoom"/>): the page opens that game's scene and joins the room back (BS:319-329, 347-388); without
    /// it, a page at a table gives the table up (MGVM:93-102). No notice (<see cref="TellsNotices"/>). The minigame socket and the
    /// Live socket: [1, true] alone (WCH:252-270; WHB:437-439).
    /// <para>The 317 is ours to send (lead, 14/12): the client keeps ONLY a 317 to replay (WCH:364) — cleared on every loading screen
    /// (LoadingScene.ts:260) — and replays it when a mini slot stops (GPM:1001-1006), its own refused spin among them; a cmd 100 is never
    /// kept. Without one since the LogIn, a refused spin would leave the client's <c>gold</c> short of its stake until the ledger moves
    /// (docs/cong/go88/HOP-DONG-MINI-SLOT.md §6). Sent with the LogIn's answer, never offered to the lobby's member: a balance newer than
    /// it still follows as any push does.</para>
    /// </summary>
    public JsonArray[] LoggedIn(string zone, bool livePage, LoggedInView view) =>
        zone == SocketSession.LobbyZone
            ? [LogInSucceeded(), UserInfo(view, _tables), News(unread: 0, view.TickerLines, newNews: 0), Extension(BalancesPushCommand, view.Balances.Gold, view.Balances.Safe)]
            : [LogInSucceeded()];

    /// <summary>cmd 317 REFRESH_MONEY_SYN, the ledger's balances after it moved them (BS:287-299, MGN:873-884; WCH:364 keeps it).</summary>
    public JsonArray? RefreshMoney(long gold, long safe) => Extension(BalancesPushCommand, gold, safe);

    /// <summary>cmd 310 REFRESH_MONEY: the client sends it on every focus regained (CGR:146-154) and reads the answer as cmd 317 (BS:287-299).</summary>
    public JsonArray BalancesAnswer(long gold, long safe) => Extension(BalancesCommand, gold, safe);

    /// <summary>
    /// cmd 104 MESSAGES_AND_NEWS: the client keeps <c>bcm</c>, the ticker lines, and reads <c>ur</c> and <c>na</c> for nothing
    /// (WCH:349-353) — its bell is the inbox's REST count (HOP-DONG-DANG-NHAP.md §4.6). Sent as they are.
    /// </summary>
    public JsonArray? MessagesAndNews(long unread, IReadOnlyList<string> tickerLines, long newNews) => News(unread, tickerLines, newNews);

    /// <summary>
    /// cmd 7 SERVER_MESSAGE, <c>t</c> 3: the card socket's lobby calls GamePlayManager.getInbox, the inbox's REST count (Go88
    /// T642/WSCardGameHandle.ts:433-435, Hitclub T643:432-434; ticket C, C1) — its only bell. No <c>message</c>: the domain popup the client
    /// tries first reads it only when it is there (T608/NotificationManager.ts:25).
    /// </summary>
    public JsonArray? MailArrived() => Extension(new JsonObject { ["cmd"] = Int(ServerMessageCommand), ["t"] = Int(MailNotification) });

    /// <summary>
    /// The inbox's REST count is this wire's only bell: both clients drop cmd 104's <c>ur</c> and <c>na</c> on the floor (Hitclub
    /// T643/WSCardGameHandle.ts:349-353, Go88 T642:350-354 — <c>e.na; e.ur;</c>), and the lobby shows <c>inbox_user + inbox_system</c>
    /// as the count answers them ([H] T589/LobbyViewController.ts:1433).
    /// </summary>
    public bool CountsInboxByItself => true;

    /// <summary>
    /// cmd 10 BROADCAST_MESSAGE, one frame a line (MCH:216; T602/BroadCastBigWin.ts:29-32 sets the handler on the card socket and on
    /// the minigame socket, T602/BroadCast.ts:98-111 queues the line and shows it). The cmd 104 of the same change is stored and never
    /// drawn: both clients put its <c>bcm</c> in <c>BroadCast.listBroadCastMessage</c> (Hitclub T070/BaseScene.ts:330,
    /// T643/WSCardGameHandle.ts:352; Go88 :319, T642:353), which only <c>showRandom()</c> reads (BroadCast.ts:94-97) and nothing calls.
    /// What a lobby draws by itself is the profile's <c>broadCastConfig</c> (BroadCast.ts:44-55), read once at page load — so these
    /// frames are how a change reaches a player already sitting there.
    /// <para>No <c>params</c>: the lines carry no <c>%c</c> or <c>%y</c> placeholder, and the client skips the substitution without one
    /// (BroadCast.ts:102-107). A tab opening meanwhile takes the lines with its page load, not from here.</para>
    /// </summary>
    public JsonArray[] TickerShown(IReadOnlyList<string> tickerLines)
    {
        ArgumentNullException.ThrowIfNull(tickerLines);
        var frames = new JsonArray[tickerLines.Count];
        for (var i = 0; i < frames.Length; i++)
        {
            frames[i] = Extension(new JsonObject { ["cmd"] = Int(BroadcastMessageCommand), ["mgs"] = tickerLines[i] });
        }

        return frames;
    }

    /// <summary>The ends the client's code 105 is for (the lead's Q3, 13/12): a login past its lifetime, or idle too long.</summary>
    private static bool EndsByTime(LoginEnd end) => end is LoginEnd.Expired or LoginEnd.Idle;

    /// <summary>
    /// The kick's code as MGN:540-541 words it: 4 "signed in on another device" for a login replaced, 2 "removed from the system" for
    /// a revoked token, a locked account or an admin's ending, and 0 — "the account was logged out", no blame — for every other end,
    /// a maintenance of the whole site among them. 1 (an empty popup) is never sent.
    /// </summary>
    internal static long KickCodeOf(LoginEnd reason) => reason switch
    {
        LoginEnd.Replaced => 4,
        LoginEnd.RefreshTokenReplayed or LoginEnd.Locked or LoginEnd.AdminEnded => 2,
        _ => 0,
    };

    /// <summary>
    /// cmd 100 as BS:305-346 reads it (lead's Q1-Q2, 13/12): <c>As</c>; <c>id</c> the customer id; <c>uid</c> the user id — also the
    /// key of the avatar the page keeps, <c>&lt;uid&gt;UserAvarta</c> — and <c>u</c>, both the id as text, as Sunwin's <c>uid</c>; <c>a</c>
    /// the frame the player is drawn with (<see cref="Avatars.NameFor"/>), the login reply's own <c>avatar</c> — the page takes it only while
    /// it has none (BS:319-328); <c>pvr</c> whether a number is verified; <c>bcm</c> the ticker — an array, never missing:
    /// the ticker picks one of its lines by its length (BC:94-96); <c>lr</c> the room the page joins back (<see cref="LastRoom"/>).
    /// </summary>
    private static JsonArray UserInfo(LoggedInView view, TableWireTable tables)
    {
        var playerId = view.Session.PlayerId;
        var id = playerId.ToString(CultureInfo.InvariantCulture);
        var info = new JsonObject
        {
            ["cmd"] = Int(UserInfoCommand),
            ["As"] = Balances(view.Balances.Gold, view.Balances.Safe),
            ["id"] = Int(playerId),
            ["uid"] = id,
            ["u"] = id,
            ["a"] = Avatars.NameFor(playerId, view.Session.AvatarId),
            ["pvr"] = view.Session.Phone is not null,
            ["bcm"] = Lines(view.TickerLines),
        };

        if (view.LastRoom is { } room && LastRoom(room, tables) is { } lastRoom)
        {
            info["lr"] = lastRoom;
        }

        return Extension(info);
    }

    /// <summary>
    /// <c>lr</c> as BS:319-388 reads it (HOP-DONG-BAN-CHOI.md §4): <c>gid</c> the CLIENT's, a number — the page opens the scene its
    /// strict <c>===</c> names —, <c>rid</c> the table's own id, <c>pwd</c> "" (no table has a password). No <c>sid</c>: never read.
    /// A game this wire does not serve gets none: no scene of the client draws it.
    /// </summary>
    private static JsonObject? LastRoom(TableLastRoom room, TableWireTable tables)
    {
        if (tables.ClientOf(room.GameId) is not { } gameId)
        {
            return null;
        }

        // Sunwin's lr refuses a pool number, or no room at all: its rid is this one's.
        var checkedRoom = TableFrames.LastRoom(room);
        return new JsonObject { ["gid"] = Int(gameId), ["rid"] = checkedRoom["rid"]!.DeepClone(), ["pwd"] = "" };
    }

    private static JsonArray News(long unread, IReadOnlyList<string> tickerLines, long newNews) =>
        Extension(new JsonObject
        {
            ["cmd"] = Int(MessagesAndNewsCommand), ["ur"] = Int(unread), ["bcm"] = Lines(tickerLines), ["na"] = Int(newNews),
        });

    private static JsonArray Extension(long command, long gold, long safe) =>
        Extension(new JsonObject { ["cmd"] = Int(command), ["As"] = Balances(gold, safe) });

    /// <summary>
    /// <c>As</c> as BS:287-299 and MGN:873-884 read it. <c>vip</c> and <c>chip</c> are 0 (lead's Q1, 13/12): both clients only store
    /// them — the lobby's VIP level is the loyalty REST's (HOP-DONG-DANG-NHAP.md §4.3) — and Hitclub's BaseScene reads no <c>chip</c>.
    /// </summary>
    private static JsonObject Balances(long gold, long safe) =>
        new() { ["vip"] = Int(0), ["gold"] = Int(gold), ["chip"] = Int(0), ["safe"] = Int(safe) };

    private static JsonArray Lines(IReadOnlyList<string> tickerLines)
    {
        var lines = new JsonArray();
        foreach (var line in tickerLines)
        {
            lines.Add(line);
        }

        return lines;
    }

    /// <summary>[5, payload]: the payload at index 1 (WHB:463-465).</summary>
    private static JsonArray Extension(JsonObject payload) => new() { Int(ExtensionResponse), payload };

    private static bool TryType(JsonNode? node, out long type) => FrameValues.TryIntegerOrDigits(node, out type, maxDigits: 4);

    private static List<string> RequestedProtocols(HttpRequest request)
    {
        var asked = new List<string>();
        foreach (var value in request.Headers.SecWebSocketProtocol)
        {
            foreach (var item in (value ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                asked.Add(item);
            }
        }

        return asked;
    }

    private static JsonValue Int(long value) => JsonValue.Create(value);
}
