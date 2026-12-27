using System.Collections.Immutable;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.Infrastructure.Tables;
using Platform.Protocol.Tables;

namespace Platform.GameHost.Realtime.Dialects;

/// <summary>
/// The wire a host's client speaks on its sockets — its dialect (docs/cong/KE-HOACH-HITCLUB-GO88.md §3.3, step 1.3): which paths
/// are served and how an opening is admitted, the envelope and its codecs, the ping, the zones, the credential of a LogIn and
/// the frames of the session's own (LogIn, LogOut, kick, the lobby's pushes). Chosen ONCE, when the host's services are built
/// (<see cref="SocketDialects"/>), from the portal it runs for: the session engine — work loop, supervisor, login deadline and
/// patience, registry, kicks, budgets, drain — is the same for every dialect and never asks which one it speaks.
/// </summary>
/// <remarks>
/// Zones the session is given are its own: <see cref="SocketSession.LobbyZone"/>, <see cref="SocketSession.MiniGameZone"/>,
/// <see cref="SocketSession.DualZone"/> — the dialect maps the zone a frame names onto them (<see cref="ZoneOf"/>). A frame a
/// dialect does not speak yet is null: nothing is sent, and a push not sent for it counts as <see cref="PushOutcome.Unspoken"/>.
/// Each frame is new at every call: the caller may change or encode it.
/// </remarks>
internal interface ISocketDialect
{
    /// <summary>Whether <c>/ws/{endpoint}</c> is one of this wire's sockets (the table servers' paths aside: <see cref="SlotOf"/>).</summary>
    bool Serves(string endpoint);

    /// <summary>
    /// The table server's slot <paramref name="endpoint"/> names (docs/THIET-KE-P6.md §4.4), or null: not a table server's path
    /// of this wire. Asked only on a host that holds card tables.
    /// </summary>
    int? SlotOf(string endpoint);

    /// <summary>Every path this wire serves, the table servers' included: the paths of house rooms must be none of them.</summary>
    IReadOnlySet<string> Paths { get; }

    /// <summary>
    /// Whether the client opens the socket of the table server a room names (<c>sid</c>; Sunwin's, docs/THIET-KE-P6.md §4.4) — or
    /// plays every seat on the one socket it has, and never reads <c>sid</c> (the generation-B wire, docs/cong/go88/HOP-DONG-BAN-CHOI.md
    /// §5). A client that does not follow it is closed (1012, <see cref="Closing.SeatElsewhere"/>) when its seat is another slot's: it
    /// reconnects until the host of that slot answers (docs/cong/go88/THIET-KE-BAN-CHOI.md §2).
    /// </summary>
    bool FollowsServerId { get; }

    /// <summary>
    /// Whether <see cref="LoggedIn"/> tells the lobby the notices of its view (<see cref="LoggedInView.Notices"/>, each a toast): only
    /// notices told are marked shown. One that does not tell them leaves them for the next stake's tile, which shows the first
    /// (<see cref="TableTileCommand"/>).
    /// </summary>
    bool TellsNotices { get; }

    /// <summary>
    /// Whether the client's JoinRoom may carry the chips it buys at a table of the table stack — <c>[3, zone, rid, pwd, null, {m}]</c>
    /// (the generation-B wire, GPM:378-386) — and sends no 699 after the snapshot: the socket then hands the table that buy-in, the
    /// table buys it as the client's own 699 (docs/cong/go88/THIET-KE-BAN-CHOI.md §8, B2b). Sunwin's client buys with its 699 alone.
    /// </summary>
    bool BuysInAtJoin { get; }

    /// <summary>
    /// The handle an opening names its login with — a handle, not a credential: the LogIn frame's credential proves who is there —
    /// or "" for none (refused 401). Never logged: on one wire it is in a header.
    /// </summary>
    string HandleOf(HttpRequest request);

    /// <summary>The subprotocol the upgrade answers with (<c>Sec-WebSocket-Protocol</c>), or null for none.</summary>
    string? SubProtocolOf(HttpRequest request);

    /// <summary>Whether a frame of this type may come in at all: one that may not closes the socket as malformed (1007).</summary>
    bool Accepts(WebSocketMessageType codec);

    /// <summary>
    /// The ping in the exact shape the client sends it, read and answered without a node tree (the read loop's fast path); false
    /// for anything else, which is decoded and goes through <see cref="TryReadHead"/>.
    /// </summary>
    bool TryAnswerPing(ReadOnlyMemory<byte> message, bool binary, out byte[] pong);

    /// <summary>The request type of a ping.</summary>
    long PingType { get; }

    /// <summary>[type, zone, …]: false when the frame is not that shape — it did not come from the client.</summary>
    bool TryReadHead(JsonArray items, out long type, out string zone);

    /// <summary>
    /// The <c>cmd</c> of a zone request's body as this client writes it: Sunwin a number; gen B a number, or its digits in a
    /// string for some requests (Tài Xỉu's 1007 and 1013, docs/cong/go88/HOP-DONG-TAI-XIU.md section 1). False for anything else.
    /// </summary>
    bool TryReadCommand(JsonNode? cmd, out long command);

    /// <summary>The answer to a ping that came the slow way (decoded).</summary>
    JsonArray PongTo(JsonArray ping);

    /// <summary>The session's zone for the zone a frame names; <paramref name="livePage"/> when that zone is a live page's.</summary>
    string ZoneOf(string wireZone, out bool livePage);

    /// <summary>Whether a LogIn of this (session) zone is served: one that is not is refused.</summary>
    bool ServesZone(string zone);

    /// <summary>The credential a LogIn frame carries, or null for none.</summary>
    string? CredentialOf(JsonArray logIn);

    /// <summary>"Logged in", alone: a LogIn answered from memory.</summary>
    JsonArray LogInSucceeded();

    /// <summary>
    /// A LogIn refused — the credential refused (<paramref name="end"/> why its login ended, <see cref="LoginEnd.None"/> when
    /// unknown) or the zone not served — with the words to show.
    /// </summary>
    /// <param name="livePage">The socket spoke as a live page.</param>
    JsonArray LogInRefused(string zone, bool livePage, LoginEnd end, string words);

    /// <summary>The answer to the client's own LogOut.</summary>
    JsonArray LoggedOut();

    /// <summary>What a zone kicked from its login is told, or null: that zone is logged out silently.</summary>
    JsonArray? Kicked(string zone, LoginEnd reason);

    /// <summary>
    /// Whether a socket a kick for <paramref name="reason"/> left with no zone logged in is closed once what it was told has gone out,
    /// instead of being left to log in again within the login deadline.
    /// </summary>
    bool ClosesWhenKicked(LoginEnd reason);

    /// <summary>A LogIn's answer, every frame of it (encoded together: one that cannot be encoded sends none).</summary>
    /// <param name="livePage">The socket spoke as a live page.</param>
    JsonArray[] LoggedIn(string zone, bool livePage, LoggedInView view);

    /// <summary>The lobby's balances, pushed when the ledger moved them; null when this wire has no such push yet.</summary>
    JsonArray? RefreshMoney(long gold, long safe);

    /// <summary>
    /// The answer to the lobby's own balance request (cmd 310, <see cref="RefreshMoneyCommand"/>): the balances read for it. Not
    /// always the push's frame: a wire may push under another command than the one it answers with.
    /// </summary>
    JsonArray BalancesAnswer(long gold, long safe);

    /// <summary>The lobby's ticker lines with its bell and news mark, pushed when they change; null when this wire has no such push yet.</summary>
    JsonArray? MessagesAndNews(long unread, IReadOnlyList<string> tickerLines, long newNews);

    /// <summary>
    /// The lobby's unread mails rose: the frame that tells a client whose bell is not <see cref="MessagesAndNews"/>'s to count them again;
    /// null on a wire whose cmd 104 is its bell.
    /// </summary>
    JsonArray? MailArrived();

    /// <summary>
    /// Whether the client counts its unread mail AND its unread news by a call of its own, which <see cref="MailArrived"/> nudges
    /// (generation B: the inbox's REST count), rather than reading the numbers out of cmd 104. Such a wire is nudged whenever news is
    /// published, since the nudge only makes the client ask and the answer is the truth; a wire that reads cmd 104 is told nothing it
    /// does not already see in the frame.
    /// </summary>
    bool CountsInboxByItself { get; }

    /// <summary>
    /// The ticker lines changed: the frames that put them on the screen of a lobby already logged in, for a wire whose
    /// <see cref="MessagesAndNews"/> the client only stores. Empty on a wire whose cmd 104 draws the ticker itself, and empty for
    /// no lines. Sent after the cmd 104 of the same change, and only on a change — never with a bell or news event.
    /// </summary>
    JsonArray[] TickerShown(IReadOnlyList<string> tickerLines);
}

/// <summary>What a LogIn that succeeded read, for its answer.</summary>
/// <param name="LastRoom">The room the page joins back, or null (a lobby's on a host with card or house rooms).</param>
/// <param name="TickerLines">The ticker lines as the lobby, joined to the directory, read them.</param>
/// <param name="Notices">The notices to show with the answer (default: none).</param>
internal readonly record struct LoggedInView(
    Session Session, PlayerBalances Balances, TableLastRoom? LastRoom, IReadOnlyList<string> TickerLines, ImmutableArray<PlayerNotice> Notices);
