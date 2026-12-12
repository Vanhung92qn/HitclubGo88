using System.Collections.Frozen;
using System.Globalization;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Platform.Core.Identity;

namespace Platform.GameHost.Realtime.Dialects;

/// <summary>
/// The wire of the generation-B clients of the "Simms" family (Hitclub, Go88; docs/cong/go88/HOP-DONG-DANG-NHAP.md §3): JSON text
/// only; the card socket (zone "Simms") and the minigame socket (zone "MiniGame"), each at the full URL the profile gives
/// (<c>server_vg.card_game.uri</c>, <c>.mini_game.uri</c>, GCM:808-813, opened as given, WHB:191); admitted by the subprotocol
/// <c>["jwt", token2]</c> (WSC:29-38). Step 1.3: the envelope, the ping, the LogIn and its answers, the LogOut and the kick.
/// Not spoken yet, all three together in step 2.2 (HOP-DONG-DANG-NHAP.md §3-§4): USER_INFO cmd 100, without which the client never
/// leaves its loading screen (LS:651-706) — so no client of this wire reaches a lobby before then —, cmd 104's ticker and the balance
/// push cmd 317 (BS:287-299, WCH:364), the ledger's own balance. Every game's frames are Pha 3's. Client sources under
/// H:\out\go88_moi_PROJECT\assets\scripts\: WSC = T020/WebSocketConnecter.ts, WHB = T642/WSHandlerBase.ts, WCH =
/// T642/WSCardGameHandle.ts, WMH = T642/WSMiniGamesHandle.ts, MGN = T589/MiniGameNode.ts, LS = T592/LoadingScene.ts, GCM =
/// T606/GameConfigManager.ts, BS = T070/BaseScene.ts.
/// </summary>
internal sealed class SimmsJsonSocketDialect : ISocketDialect
{
    /// <summary>The subprotocol the client names first, the handle after it (WSC:29-38); the upgrade answers with it.</summary>
    public const string JwtSubProtocol = "jwt";

    public static SimmsJsonSocketDialect Instance { get; } = new();

    // Response types (WHB:420-468).
    private const long LogInResponse = 1;
    private const long LogOutResponse = 2;
    private const long PingResponse = 6;

    /// <summary>
    /// The card socket and the minigame socket, at the paths the profile of this portal will name (step 2.1): the client takes the
    /// whole URL from the profile and appends nothing to it (GCM:808-813, WHB:191).
    /// </summary>
    private static readonly FrozenSet<string> Served = new[] { "card", "mini" }.ToFrozenSet(StringComparer.Ordinal);

    private SimmsJsonSocketDialect()
    {
    }

    public IReadOnlySet<string> Paths => Served;

    /// <summary>The ping's type: <c>"7"</c>, text, every 5 s (WHB:481-499).</summary>
    public long PingType => 7;

    public bool Serves(string endpoint) => Served.Contains(endpoint);

    /// <summary>No table servers on this wire yet.</summary>
    public int? SlotOf(string endpoint) => null;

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

    /// <summary>[6, 0, n]: the client reads n at index 2 and compares it with nothing (WHB:481-499).</summary>
    public JsonArray PongTo(JsonArray ping) =>
        new() { Int(PingResponse), Int(0), Int(ping.Count > 3 && FrameValues.TryInteger(ping[3], out var n) ? n : 0) };

    public string ZoneOf(string wireZone, out bool livePage)
    {
        livePage = false;
        return wireZone;
    }

    /// <summary>The card socket's zone and the minigame socket's (LS:615-620, WCH:252-270).</summary>
    public bool ServesZone(string zone) => zone is SocketSession.LobbyZone or SocketSession.MiniGameZone;

    /// <summary>[1, zone, "", "", {agentId, accessToken, reconnect}] (LS:615-620): the access token is the credential.</summary>
    public string? CredentialOf(JsonArray logIn) =>
        logIn.Count > 4 && logIn[4] is JsonObject payload && FrameValues.TryText(payload["accessToken"], out var value) ? value : null;

    /// <summary>[1, true]: index 1 tested for truth; nothing else read (WHB:437-439).</summary>
    public JsonArray LogInSucceeded() => new() { Int(LogInResponse), true };

    /// <summary>
    /// [1, false, 0, null, null, words]: code 0 is none of the client's own branches — 105 a token expired, 104 a maintenance that
    /// closes the socket for good, 4003 the native attest (WHB:428-445) — so the client fails the LogIn: it keeps index 5 and shows
    /// the LAST element, the words (WCH:271-313); the minigame socket closes and logs in again (WMH:89-93).
    /// </summary>
    public JsonArray LogInRefused(string zone, bool livePage, LoginEnd end, string words) =>
        new() { Int(LogInResponse), false, Int(0), null, null, words };

    /// <summary>[2, true, 0]: the card socket's handler logs out (MGN:505-525).</summary>
    public JsonArray LoggedOut() => new() { Int(LogOutResponse), true, Int(0) };

    /// <summary>
    /// The card socket is told [2, true, code] — its popup by code, then back to the site (MGN:537-560); the minigame socket has no
    /// handler for it (WHB:12, only the card socket's is set, MGN:372): logged out silently.
    /// </summary>
    public JsonArray? Kicked(string zone, LoginEnd reason) =>
        zone == SocketSession.LobbyZone ? new JsonArray { Int(LogOutResponse), true, Int(KickCodeOf(reason)) } : null;

    /// <summary>"Logged in", alone: USER_INFO cmd 100 and cmd 104 after it are step 2.2's (HOP-DONG-DANG-NHAP.md §4.1-§4.2).</summary>
    public JsonArray[] LoggedIn(string zone, bool livePage, LoggedInView view) => [LogInSucceeded()];

    /// <summary>
    /// Not yet: cmd 317 <c>As:{vip, gold, chip, safe}</c> (BS:287-299) comes in step 2.2 with cmd 100 — what <c>vip</c> and
    /// <c>chip</c> carry is that step's question. No lobby of this wire exists before then to show a stale balance.
    /// </summary>
    public JsonArray? RefreshMoney(long gold, long safe) => null;

    /// <summary>Not yet: cmd 104, of which this client reads only <c>bcm</c>, the ticker (HOP-DONG-DANG-NHAP.md §3, §4.6), step 2.2.</summary>
    public JsonArray? MessagesAndNews(long unread, IReadOnlyList<string> tickerLines, long newNews) => null;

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

    private static bool TryType(JsonNode? node, out long type)
    {
        if (FrameValues.TryInteger(node, out type))
        {
            return true;
        }

        return FrameValues.TryText(node, out var text)
            && text.Length is > 0 and <= 4
            && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out type);
    }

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
