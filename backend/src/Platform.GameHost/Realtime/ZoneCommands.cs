using System.Collections.Frozen;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Platform.Core.Identity;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Dual;
using Platform.GameHost.Games.House;
using Platform.GameHost.Games.Slots;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.TrenDuoi;
using Platform.GameHost.Realtime.Dialects;
using Platform.Protocol.Slots;
using Platform.Protocol.Tables;
using Platform.GameHost.Games.TaiXiu.Classic;
using Platform.GameHost.Games.Live.GenerationB;
using Platform.GameHost.Games.TaiXiu.LiveBigSmall;
using Platform.GameHost.Games.XocDia.LiveSevenGates;
using Platform.GameHost.Games.TaiXiu.Md5;
using Platform.GameHost.Games.Volta.Classic;
using Platform.GameHost.Games.Aviator.Classic;
using Platform.GameHost.Games.BauCua.Bonus;
using Platform.GameHost.Games.BatMon;
using Platform.GameHost.Games.HacHong;
using Platform.GameHost.Games.RussianRoulette;
using Platform.GameHost.Games.LongTu;
using Platform.GameHost.Games.TamHoa;
using Platform.GameHost.Games.Keno.TwentyOfEighty;
using Platform.GameHost.Games.LoDe.Classic;
using Platform.GameHost.Games.LoDe.Md5;
using Platform.GameHost.Games.NumberGame;
using Platform.GameHost.Games.Plinko;
using Platform.GameHost.Games.DaoVang;

namespace Platform.GameHost.Realtime;

/// <summary>How a zone request (frame type 6) waits for the session's work loop (docs/THIET-KE-P4.md §4.2).</summary>
internal enum QueueClass
{
    /// <summary>
    /// A request the client repeats on its own (a poll): dropped unanswered once the work queue holds 8 frames, whatever
    /// they are — the places left are for the LogOut and LogIn of a recovery (review round 4).
    /// </summary>
    Droppable,

    /// <summary>At most one waits; one arriving meanwhile is folded into it. Dropped like a <see cref="Droppable"/> one.</summary>
    Foldable,

    /// <summary>
    /// Never dropped for a queue of 8: it waits, in order, behind the frames before it — a game action. A queue full to its
    /// capacity means a client flooding it, and the socket closes ("too many requests"), as for LogIn and LogOut. From a
    /// zone not logged in, or over its budget, it is answered by its handler's <see cref="IZoneCommandRefusal"/> — never
    /// dropped unanswered: <see cref="ZoneCommands"/> refuses an Ordered request with a budget whose handler does not answer
    /// what it refuses (docs/THIET-KE-P5.md §4.10).
    /// </summary>
    Ordered,
}

/// <summary>Why a request was not served: its zone is not logged in, or it is over its budget.</summary>
internal enum Unserved
{
    NotLoggedIn,
    OverBudget,
}

/// <summary>
/// A handler whose client waits for an answer even to a request the host does not serve (a bet: its toast; a blocking
/// overlay: its empty answer; docs/THIET-KE-P5.md §4.10). Without it, such a request is dropped unanswered, as in P4.
/// </summary>
internal interface IZoneCommandRefusal
{
    /// <summary>
    /// The answer to a request not served, on the work loop in its turn; null to drop it. <see cref="ZoneRequest.Session"/>
    /// is null when <paramref name="why"/> is <see cref="Unserved.NotLoggedIn"/>.
    /// </summary>
    Closing? Refuse(ZoneRequest request, Unserved why);
}

/// <summary>
/// What a socket may spend on a family of requests: <paramref name="Burst"/> at once, then one more per
/// <paramref name="Interval"/>. Over it, a request is dropped unanswered — or answered, when its handler is an
/// <see cref="IZoneCommandRefusal"/> — never a close. Commands naming the same budget share it.
/// </summary>
/// <param name="PerPlayer">
/// The budget is the PLAYER's, over every socket it holds on this host (<see cref="PlayerBudgets"/>), not each socket's:
/// for a request that costs every other player something — a chat line — or the database much. Only for a command that
/// requires a login: there is no player otherwise.
/// </param>
internal sealed record RequestBudget(string Name, int Burst, TimeSpan Interval, bool PerPlayer = false);

/// <summary>
/// One zone request a game host serves — [6, zone, plugin, {cmd, …}] (Define.ts:1147-1153) — declared once: how it waits,
/// what it may spend, whether its zone must be logged in, and who answers. Routed by (zone, plugin, cmd), never by cmd
/// alone: command numbers collide across games (CLAUDE.md §8).
/// </summary>
internal sealed record ZoneCommand(
    string Zone,
    string Plugin,
    long Command,
    QueueClass Queue,
    RequestBudget? Budget,
    bool RequiresLogin,
    IZoneCommandHandler Handler,
    ZoneStake? Stake = null,
    ZoneChat? Chat = null);

/// <summary>
/// What a command that says a line in a game's chat declares — a line, an emotion, Aviator's brag (part B3 of
/// docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md, gate C5): its game, and the frame that tells a refusal with words. A person whose chat the admin
/// closed, everywhere or in that game, is refused before the handler, and its line told to nobody.
/// </summary>
/// <param name="GameOf">The game the line is said in.</param>
/// <param name="Refusal">The frame of a refusal with these words, for this game: the game's own error, as its chat's other refusals.</param>
internal sealed record ZoneChat(Func<JsonObject, int?> GameOf, Func<int, string, JsonArray> Refusal);

/// <summary>
/// What a command that puts a person's money in play for a game declares (part B2 of docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md, gate G1): which
/// game its body names, and the frame that tells its refusal. A person the admin banned from that game is refused before the handler — a
/// bet, a spin, a session opened, a table found. A command that goes on with what is already in play (a cash-out, a stop, a guess, a
/// gamble's collect) declares none: the round already taken ends as it would (the owner's Q5).
/// </summary>
/// <param name="GameOf">The game the body names; null for none (the handler answers as it does).</param>
/// <param name="Refusal">The frame of a refusal with these words, for this game.</param>
internal sealed record ZoneStake(Func<JsonObject, int?> GameOf, Func<int, string, JsonArray> Refusal)
{
    /// <summary>The game a body's <c>gid</c> names (a slot, a lobby tile).</summary>
    public static int? GidOf(JsonObject body) => FrameValues.TryInteger(body["gid"], out var game) && game is > 0 and <= short.MaxValue ? (int)game : null;
}

internal interface IZoneCommandHandler
{
    /// <summary>
    /// Runs on the session's work loop, in order with LogIn and LogOut, once its queue class, its zone's login and its
    /// budget let it through. Null to go on; otherwise how to close the socket.
    /// </summary>
    Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken);
}

/// <summary>A zone request as its handler sees it: who sent it, what it carries, and how to answer it.</summary>
/// <param name="Session">The zone's logged-in session; never null for a command that requires a login.</param>
/// <param name="Logger">The session's logger: every line of a socket keeps the session's category.</param>
/// <param name="Lobby">The lobby zone's place in the <see cref="LobbyDirectory"/>, with the balances it shows: set exactly
/// when the zone is the lobby and logged in.</param>
/// <param name="Watches">The game zone, for a game it starts watching (cmd 1005; the Dual socket's 1950): set exactly when
/// the zone is the minigame's or the Dual socket's.</param>
/// <param name="ReadAt">When the request's frame was read off its socket: a timestamp of the session's clock.</param>
/// <param name="ServerId">The server id of the socket's path: 0 on the lobby's, the slot on a table server's
/// (<c>/ws/cardgame-s&lt;slot&gt;</c>) — what a house game's lobby answer names its rooms on (docs/HOP-DONG-PHONG-NHA.md §4).</param>
internal readonly record struct ZoneRequest(
    Session? Session,
    JsonObject Body,
    WebSocketMessageType Codec,
    SocketConnection Connection,
    ILogger Logger,
    LobbyMember? Lobby,
    IZoneWatches? Watches = null,
    long ReadAt = 0,
    long ServerId = 0)
{
    /// <summary>Answers in the frame type the request came in: a JSON-mode client cannot read a binary frame.</summary>
    public Closing? Reply(JsonArray frame) => Connection.Reply(Codec, frame);

    /// <summary>
    /// Answers with several frames, in their order and whole or not at all: each is encoded before any is queued
    /// (<see cref="SocketConnection.Encode"/>), so one that cannot be encoded sends none of them.
    /// </summary>
    public Closing? Reply(IReadOnlyList<JsonArray> frames) => Connection.Enqueue(SocketConnection.Encode(Codec, [.. frames]));
}

/// <summary>The zone requests a game host serves. Anything else is ignored (one debug line) in its turn on the work loop.</summary>
internal sealed class ZoneCommands
{
    /// <summary>
    /// cmd 310 balance reads may come this many at once; then <see cref="RefreshInterval"/> earns one more. Over budget a
    /// request is dropped unanswered — the label keeps its value (GPM:420-428) — never refused with a close: the client
    /// sends one after every mini-slot spin, Tài Xỉu bet and game opening (review round 2). One waits at most; more
    /// arriving meanwhile are folded into it.
    /// </summary>
    public const int RefreshBurst = 10;

    public static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(1);

    private static readonly RequestBudget Refresh = new("cmd 310", RefreshBurst, RefreshInterval);

    /// <summary>
    /// The table list and the requests for a table (300, 307, 308, 313) share one budget (docs/THIET-KE-P4.md §4.2): this
    /// many at once, then one more per <see cref="LobbyQueryInterval"/>; over it, dropped unanswered, never a close. A real
    /// client stays far below it: the list is asked once a game is opened (and every 5 s only while unanswered), and a
    /// request for a table puts up an overlay that blocks the next one until its answer.
    /// </summary>
    public const int LobbyQueryBurst = 10;

    public static readonly TimeSpan LobbyQueryInterval = TimeSpan.FromSeconds(1);

    /// <summary>
    /// D3-f (docs/THIET-KE-P4.md §11): quick play or a new table, before any game has tables (P6). The client shows it in a
    /// popup once its overlay is down.
    /// </summary>
    public const string NoTableYetMessage = "Chưa có bàn chơi cho game này.";

    private static readonly RequestBudget LobbyQuery = new("lobby query", LobbyQueryBurst, LobbyQueryInterval);

    private readonly ZoneCommand[] _commands;
    private readonly FrozenDictionary<(string Zone, string Plugin, long Command), int> _index;

    public ZoneCommands(IEnumerable<ZoneCommand> commands)
    {
        ArgumentNullException.ThrowIfNull(commands);

        _commands = [.. commands];
        var index = new Dictionary<(string, string, long), int>();
        for (var i = 0; i < _commands.Length; i++)
        {
            var command = _commands[i];
            if (!index.TryAdd((command.Zone, command.Plugin, command.Command), i))
            {
                throw new ArgumentException($"Zone request {command.Zone}/{command.Plugin}/cmd {command.Command} is declared twice.", nameof(commands));
            }

            if (command.Budget is { PerPlayer: true } && !command.RequiresLogin)
            {
                throw new ArgumentException(
                    $"Zone request {command.Zone}/{command.Plugin}/cmd {command.Command} has a budget per player and does not require a login: there is no player to count it for.",
                    nameof(commands));
            }

            if (command.Queue == QueueClass.Ordered && command.Budget is not null && command.Handler is not IZoneCommandRefusal)
            {
                // Over a budget a request is dropped unanswered unless its handler answers it — which an Ordered one must
                // (review P4.6 round 4; docs/THIET-KE-P5.md §4.10: a refusal with an answer, not a close).
                throw new ArgumentException(
                    $"Zone request {command.Zone}/{command.Plugin}/cmd {command.Command} is Ordered and has a budget, and its handler does not answer what it refuses: over it, it would be dropped.",
                    nameof(commands));
            }
        }

        _index = index.ToFrozenDictionary();
    }

    public int Count => _commands.Length;

    /// <summary>The game a minigame zone follows without asking, from its LogIn on; null: none.</summary>
    public IMiniGameFollower? Follower { get; private init; }

    public ZoneCommand this[int index] => _commands[index];

    /// <summary>
    /// The lobby's own requests (zone "Simms", plugin "channelPlugin"; docs/THIET-KE-P4.md §4.6). Each is Foldable: one
    /// waiting answers for those sent meanwhile — the answer is the same. 309 is not served: no path of the client sends it
    /// (C15).
    /// </summary>
    public static ZoneCommands ForLobby(BalanceReader balances, RealtimeMetrics metrics, TimeProvider time) =>
        new(LobbyCommands(balances, metrics, time));

    /// <summary>
    /// The generation-B clients' (Hitclub, Go88; docs/cong/go88/THIET-KE-SOCKET-MINI.md): the lobby's balance request alone (cmd 310),
    /// with its budget and folding — the tables' requests answer in frames that wire does not speak (docs/cong/go88/HOP-DONG-DANG-NHAP.md
    /// §4.2) —, and the minigame socket's games as their wire tells them: the mini slots, the table of their wires being the dialect's
    /// (<see cref="SlotWireTable"/>), Tài Xỉu's requests of that client (<see cref="TaiXiuClassicCommands.DeclaredForGenerationB"/>), its
    /// frames the dialect's wire (<see cref="ITaiXiuWire"/>), and Trên Dưới's as Sunwin's (<see cref="TrenDuoiCommands.Declared"/>): its
    /// client writes and reads every field of 1500-1504 as Sunwin's does (docs/cong/go88/HOP-DONG-TREN-DUOI.md §8). The Live socket's
    /// two games, Tài Xỉu Live's and Xóc Đĩa Live's gen-B versions, where the Dual zone is (<see cref="LiveGenerationBCommands{TGame}"/>;
    /// docs/cong/go88/HOP-DONG-LIVE.md §1). The lobby's 10001 and 10002 start and stop every icon of the lobby that follows a game
    /// (<see cref="ILobbyFollower"/>), each declared once. Each other game joins in its own step of Pha 3. Tài Xỉu MD5's
    /// (<see cref="TaiXiuMd5Commands.Declared"/>, docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md §2) are a block of their own, on their own plugin:
    /// these clients' game, no other host's. Volta 313's chat on its own plugin, "voltaChatPlugin"
    /// (<see cref="VoltaClassicSimmsJsonChat"/>, docs/cong/THIET-KE-VOLTA-DOI-B.md §7 V5). Aviator Classic's (2506) on its own plugin,
    /// "aviatorPlugin" (<see cref="AviatorClassicCommands"/>, docs/cong/go88/HOP-DONG-AVIATOR.md §4). Hắc Hồng's (610) on its own,
    /// "redBlackPlugin" (<see cref="HacHongCommands"/>, docs/cong/go88/HOP-DONG-HAC-HONG.md §5).
    /// </summary>
    /// <param name="tables">
    /// The card tables as the lobby reads them, on a host that holds tables — their games under the wire's gids
    /// (<see cref="LobbyTables.GameNamed"/>): the table list (300), quick play (307), a new table's stakes (311) and the new table (308),
    /// and the invitation list (303), as <see cref="GenerationBTableCommands"/> declares them. Null: none of them.
    /// </param>
    /// <param name="houses">
    /// With <paramref name="tables"/>, the house games as this wire names them (<see cref="HouseRooms.ForWire"/>): the table list, quick
    /// play and a new table whose gid names one — Xóc Đĩa's 9, 2009 — are that game's to answer (docs/cong/go88/HOP-DONG-XOC-DIA.md §2).
    /// </param>
    /// <param name="kenoChat">
    /// Keno 2415's chat, "kenoChatPlugin" (<see cref="KenoTwentyOfEightyChat"/>, docs/cong/go88/HOP-DONG-KENO.md §6), on a portal that
    /// serves the game. Null: none of it.
    /// </param>
    /// <param name="loDeChat">
    /// Lô Đề 302's chat, "lodeChatPlugin" (<see cref="LoDeClassicChat"/>, docs/cong/go88/HOP-DONG-LO-DE.md §9), on a portal that serves
    /// the game. Null: none of it.
    /// </param>
    /// <param name="batMon">
    /// Bát Môn's (601) requests, "eightGatesPlugin" (<see cref="BatMonCommands"/>, docs/cong/go88/HOP-DONG-BAT-MON.md §5), on a portal that
    /// serves the game. Null: none of them.
    /// </param>
    /// <param name="tamHoa">
    /// Tam Hoa's (602) requests, "dynastyWheelPlugin" (<see cref="TamHoaCommands"/>, docs/cong/go88/HOP-DONG-TAM-HOA.md §5), on a portal that
    /// serves the game. Null: none of them.
    /// </param>
    /// <param name="hacHong">
    /// Hắc Hồng's (610) requests, "redBlackPlugin" (<see cref="HacHongCommands"/>, docs/cong/go88/HOP-DONG-HAC-HONG.md §5), on a portal
    /// that serves the game. Null: none of them.
    /// </param>
    /// <param name="russianRoulette">
    /// Cò Quay Nga's (611) requests, "roulettePlugin" (<see cref="RussianRouletteCommands"/>, docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §5), on
    /// a portal that serves the game. Null: none of them.
    /// </param>
    /// <param name="longTu">
    /// Long Tu's (612) requests, "longTuPlugin" (<see cref="LongTuCommands"/>, docs/cong/go88/HOP-DONG-LONG-TU.md §5), on a portal that
    /// serves the game. Null: none of them.
    /// </param>
    /// <param name="loDeMd5Chat">
    /// Siêu Tốc MD5's (2303) chat, "numberGameChatPlugin" (<see cref="LoDeMd5Chat"/>, docs/cong/go88/HOP-DONG-LO-DE.md §9), on a portal that
    /// serves the game: its page never asks to listen, so it is the zones' <see cref="Follower"/> too. Null: none of it.
    /// </param>
    /// <param name="numberGameChat">
    /// Number Game 609's chat, on Lô Đề Siêu Tốc MD5's very plugin (<see cref="NumberGameChat"/>, docs/cong/go88/HOP-DONG-NUMBER-GAME.md
    /// §6), on a portal that serves the game: its 1305, 1306 and 1312 — never 1311, which Lô Đề declares for both and splits by the page
    /// the login has open. Null: none of it.
    /// </param>
    /// <param name="plinko">
    /// Plinko's (608) three requests (<see cref="PlinkoCommands"/>, docs/cong/go88/HOP-DONG-PLINKO.md), on a portal that serves the game.
    /// Null: none of them.
    /// </param>
    /// <param name="daoVang">
    /// Đào Vàng's (607) requests, "goalMachinePlugin" (<see cref="DaoVangCommands"/>, docs/cong/go88/HOP-DONG-DAO-VANG.md §5), on a portal
    /// that serves the game. Null: none of them.
    /// </param>
    public static ZoneCommands ForGenerationB(
        BalanceReader balances,
        RealtimeMetrics metrics,
        TimeProvider time,
        SlotCommands slots,
        TaiXiuClassicCommands taiXiu,
        TrenDuoiCommands trenDuoi,
        LiveGenerationBCommands<TaiXiuLiveBigSmallGame> taiXiuLive,
        LiveGenerationBCommands<XocDiaLiveSevenGatesGame> xocDiaLive,
        TaiXiuMd5Commands taiXiuMd5,
        VoltaClassicSimmsJsonChat voltaChat,
        BauCuaBonusCommands bauCuaBonus,
        AviatorClassicCommands aviator,
        LobbyTables? tables = null,
        HouseRooms? houses = null,
        KenoTwentyOfEightyChat? kenoChat = null,
        LoDeClassicChat? loDeChat = null,
        BatMonCommands? batMon = null,
        TamHoaCommands? tamHoa = null,
        HacHongCommands? hacHong = null,
        RussianRouletteCommands? russianRoulette = null,
        LongTuCommands? longTu = null,
        LoDeMd5Chat? loDeMd5Chat = null,
        NumberGameChat? numberGameChat = null,
        PlinkoCommands? plinko = null,
        DaoVangCommands? daoVang = null)
    {
        ArgumentNullException.ThrowIfNull(bauCuaBonus);
        ArgumentNullException.ThrowIfNull(slots);
        ArgumentNullException.ThrowIfNull(taiXiu);
        ArgumentNullException.ThrowIfNull(trenDuoi);
        ArgumentNullException.ThrowIfNull(taiXiuLive);
        ArgumentNullException.ThrowIfNull(xocDiaLive);
        ArgumentNullException.ThrowIfNull(taiXiuMd5);
        ArgumentNullException.ThrowIfNull(voltaChat);
        ArgumentNullException.ThrowIfNull(aviator);
        // The lobby's 10001 is the jackpots' AND the lobby icons' on this client — Tài Xỉu's (1015, 1016), Tài Xỉu Live's (10003), Xóc Đĩa
        // Live's (10004), Tài Xỉu MD5's (2011 and 1015, HOP-DONG-TAI-XIU-MD5.md §3.10): one command, all served; its 10002 stops the icons
        // (docs/cong/go88/HOP-DONG-LIVE.md §4).
        ILobbyFollower[] followers = [taiXiu.LobbyFollower(), taiXiuLive.LobbyFollower, xocDiaLive.LobbyFollower, taiXiuMd5.LobbyFollower];
        var slotCommands = new List<ZoneCommand>(slots.Declared.Count);
        var followed = 0;
        foreach (var command in slots.Declared)
        {
            if (command is { Zone: SlotWire.Zone, Plugin: SlotWire.LobbyPlugin, Command: SlotWire.LobbySubscribe })
            {
                slotCommands.Add(command with { Handler = new LobbySubscribeCommand(followers, command.Handler) });
                followed++;
            }
            else
            {
                slotCommands.Add(command);
            }
        }

        if (followed != 1)
        {
            throw new InvalidOperationException($"The mini slots declare the lobby's 10001 {followed} times: the lobby icons follow it once.");
        }

        ZoneCommand[] declared =
        [
            BalanceRequest(balances, metrics, time), .. tables is null ? [] : GenerationBTableCommands(tables, houses),
            .. slotCommands, .. taiXiu.DeclaredForGenerationB, .. trenDuoi.Declared,
            .. taiXiuLive.Declared, .. xocDiaLive.Declared, .. taiXiuMd5.Declared, .. voltaChat.Declared,
            .. bauCuaBonus.Declared,
            .. kenoChat is null ? [] : kenoChat.Declared,
            .. loDeChat is null ? [] : loDeChat.Declared,
            .. batMon is null ? [] : batMon.Declared,
            .. tamHoa is null ? [] : tamHoa.Declared,
            .. hacHong is null ? [] : hacHong.Declared,
            .. russianRoulette is null ? [] : russianRoulette.Declared,
            .. longTu is null ? [] : longTu.Declared,
            .. loDeMd5Chat is null ? [] : loDeMd5Chat.Declared,
            .. numberGameChat is null ? [] : numberGameChat.Declared,
            .. plinko is null ? [] : plinko.Declared,
            .. daoVang is null ? [] : daoVang.Declared,
            .. aviator.Declared,
            new ZoneCommand(
                SlotWire.Zone, SlotWire.LobbyPlugin, SlotWire.LobbyUnsubscribe, QueueClass.Ordered, TaiXiuClassicCommands.Unsubscriptions,
                RequiresLogin: true, new LobbyUnsubscribeCommand(followers)),
        ];
        var left = declared.Count(command => command is { Zone: SlotWire.Zone, Plugin: SlotWire.LobbyPlugin, Command: SlotWire.LobbyUnsubscribe });
        if (left != 1)
        {
            throw new InvalidOperationException($"The lobby's 10002 is declared {left} times: the lobby icons leave by it once.");
        }

        return new(declared) { Follower = loDeMd5Chat };
    }

    /// <summary>
    /// The card tables' lobby on the generation-B wire (docs/cong/go88/HOP-DONG-BAN-CHOI.md §2): 300, 307 and 308 as Sunwin's —
    /// <see cref="TablePoolsCommand"/>, <see cref="TableTileCommand"/> —, 311 the stakes a new table may take
    /// (<see cref="CreateTableStakesCommand"/>, a request Sunwin's client never sends), 303 always empty, and the booking of a game that
    /// buys in, 315 and 316 — <see cref="BookRoomCommand"/>, <see cref="CancelBookingCommand"/> —, the very lines of Sunwin's
    /// (<see cref="LobbyCommands"/>). Every gid is the client's, read through the wire's table; a ban is read for the canonical game it
    /// names. No 313 (the client never sends it, §2.3). With <paramref name="houses"/>, 300, 307 and 308 naming a house game's gid of this
    /// wire go to that game (<see cref="HouseRooms.WireLobbyDispatch"/>), a ban read for its canonical game.
    /// </summary>
    private static ZoneCommand[] GenerationBTableCommands(LobbyTables tables, HouseRooms? houses) =>
    [
        new ZoneCommand(
            "Simms", "channelPlugin", 300, QueueClass.Foldable, LobbyQuery, RequiresLogin: true, GenerationBHouses(300, new TablePoolsCommand(tables), houses)),
        GenerationBTile(TableWire.QuickPlay, tables, houses),
        new ZoneCommand(
            "Simms", "channelPlugin", TableFrames.GenerationBCreateTable, QueueClass.Foldable, LobbyQuery, RequiresLogin: true, new CreateTableStakesCommand(tables)),
        GenerationBTile(TableWire.CreateTable, tables, houses),
        new ZoneCommand("Simms", "channelPlugin", 303, QueueClass.Ordered, Budget: null, RequiresLogin: false, new NobodyToInviteCommand()),
        // A game that buys in (Poker 6, Liêng 5, Xì Tố 7) books before it joins, from quick play's ri and from a row of the list alike
        // (BaseScene.ts:393-416, :450; TableCellRoomBinhThuong.ts:59): without these its page waits on a 315 that never comes.
        new ZoneCommand("Simms", "channelPlugin", TableWire.BookRoom, QueueClass.Ordered, TableTileCommand.Budget, RequiresLogin: true, new BookRoomCommand(tables)),
        new ZoneCommand("Simms", "channelPlugin", TableWire.CancelBooking, QueueClass.Droppable, LobbyQuery, RequiresLogin: true, new CancelBookingCommand(tables)),
    ];

    /// <summary>
    /// Everything the host serves: the lobby's requests and the games'. Tài Xỉu's (zone "MiniGame", plugin "taixiuPlugin")
    /// are declared in <see cref="TaiXiuClassicCommands"/> (docs/THIET-KE-P5.md §4.10); the Dual socket's games' (zone
    /// "ShakeDisk") through <see cref="DualGateway"/> (docs/HOP-DONG-DUAL.md).
    /// </summary>
    /// <param name="tables">
    /// The card tables as the lobby reads them, on a host that holds tables; null on a host that holds none — the table
    /// list, the tiles and the new tables are then answered as they always were.
    /// </param>
    /// <param name="houses">
    /// The house-banked games (docs/HOP-DONG-PHONG-NHA.md): the table list, quick play and a new table that name the gid of
    /// one are that game's to answer; every other gid's as without them.
    /// </param>
    public static ZoneCommands ForHost(
        BalanceReader balances,
        RealtimeMetrics metrics,
        TimeProvider time,
        TaiXiuClassicCommands taiXiu,
        DualGateway dual,
        LobbyTables? tables = null,
        HouseRooms? houses = null,
        SlotCommands? slots = null,
        TrenDuoiCommands? trenDuoi = null)
    {
        ArgumentNullException.ThrowIfNull(taiXiu);
        ArgumentNullException.ThrowIfNull(dual);
        return new([.. LobbyCommands(balances, metrics, time, tables, houses), .. taiXiu.Declared, .. dual.Declared, .. slots?.Declared ?? [], .. trenDuoi?.Declared ?? []]);
    }

    /// <summary>
    /// The requests a path of house rooms only serves (docs/HOP-DONG-PHONG-NHA.md §4, <c>ws_bc</c>): the lobby's own, as on a
    /// host that holds no card table — never the card tables' lobby, which no request of the path reaches — with the table
    /// list, quick play and a new table of the path's games answered by those games.
    /// </summary>
    public static ZoneCommands ForHousePath(BalanceReader balances, RealtimeMetrics metrics, TimeProvider time, HouseRooms houses, HousePath path)
    {
        ArgumentNullException.ThrowIfNull(houses);
        ArgumentNullException.ThrowIfNull(path);
        return new(LobbyCommands(balances, metrics, time, tables: null, houses, path.Games));
    }

    /// <remarks>
    /// With card tables (docs/THIET-KE-P6.md §5.8): the table list counts the pools — or lists the tables of a game that
    /// buys in; a tile (313) and a new table (308) are <see cref="QueueClass.Ordered"/> with their player's own budget and
    /// ALWAYS answered — over it too; so is a booking (315), from the same budget; a booking given back (316) is answered
    /// with nothing; the invitation list (303) is answered, always empty. Quick play (307 — Liêng's button; none in Tiến
    /// Lên) is a tile whose stake the balance chooses: as a tile, from the same budget.
    /// <para>With house games (docs/HOP-DONG-PHONG-NHA.md §4): 300, 307 and 308 naming a house game's gid — one of
    /// <paramref name="houseGames"/>, when given — go to that game; how each waits and what it spends stay the lobby's.</para>
    /// </remarks>
    private static ZoneCommand[] LobbyCommands(
        BalanceReader balances,
        RealtimeMetrics metrics,
        TimeProvider time,
        LobbyTables? tables = null,
        HouseRooms? houses = null,
        IReadOnlySet<long>? houseGames = null) =>
        [
            BalanceRequest(balances, metrics, time),
            new ZoneCommand(
                "Simms",
                "channelPlugin",
                300,
                QueueClass.Foldable,
                LobbyQuery,
                RequiresLogin: true,
                ForHouses(300, tables is null ? new TableListCommand() : new TablePoolsCommand(tables), houses, houseGames)),
            Tile(307, tables, houses, houseGames),
            Tile(308, tables, houses, houseGames),
            Tile(313, tables),
            .. tables is null
                ? Array.Empty<ZoneCommand>()
                : [
                    new ZoneCommand("Simms", "channelPlugin", 303, QueueClass.Ordered, Budget: null, RequiresLogin: false, new NobodyToInviteCommand()),
                    new ZoneCommand(
                        "Simms", "channelPlugin", TableWire.BookRoom, QueueClass.Ordered, TableTileCommand.Budget, RequiresLogin: true, new BookRoomCommand(tables)),
                    new ZoneCommand(
                        "Simms", "channelPlugin", TableWire.CancelBooking, QueueClass.Droppable, LobbyQuery, RequiresLogin: true, new CancelBookingCommand(tables)),
                ],
        ];

    private static ZoneCommand BalanceRequest(BalanceReader balances, RealtimeMetrics metrics, TimeProvider time) =>
        new("Simms", "channelPlugin", 310, QueueClass.Foldable, Refresh, RequiresLogin: true, new RefreshMoneyCommand(balances, metrics, time));

    private static ZoneCommand Tile(long command, LobbyTables? tables, HouseRooms? houses = null, IReadOnlySet<long>? houseGames = null) => tables is null
        ? new ZoneCommand(
            "Simms", "channelPlugin", command, QueueClass.Foldable, LobbyQuery, RequiresLogin: true, ForHouses(command, new NoTableYetCommand(command), houses, houseGames))
        : new ZoneCommand(
            "Simms",
            "channelPlugin",
            command,
            QueueClass.Ordered,
            TableTileCommand.Budget,
            RequiresLogin: true,
            ForHouses(command, new TableTileCommand(tables, command), houses, houseGames),
            // A table found to play at (a card table's, a house game's): a banned person is told at once, the overlay down (it has no deadline).
            // The ban is the game's the gid names on the wire (gid 2 is Sâm 2002 on the generation-B wire); a gid of no card game, as it is.
            new ZoneStake(body => ZoneStake.GidOf(body) is { } gid ? tables.GameNamed(gid)?.GameId ?? gid : null, (_, words) => ServerFrames.NoTable(command, words)));

    /// <summary>
    /// A tile of the generation-B wire (307, 308): <see cref="Tile"/>'s for the card tables; with <paramref name="houses"/>, a gid of
    /// a house game of the wire goes to that game, and its ban is read for the game's canonical gid (Xóc Đĩa's 9 is 2009 here).
    /// </summary>
    private static ZoneCommand GenerationBTile(long command, LobbyTables tables, HouseRooms? houses) => houses is null
        ? Tile(command, tables)
        : new ZoneCommand(
            "Simms",
            "channelPlugin",
            command,
            QueueClass.Ordered,
            TableTileCommand.Budget,
            RequiresLogin: true,
            GenerationBHouses(command, new TableTileCommand(tables, command), houses),
            new ZoneStake(
                body => ZoneStake.GidOf(body) is { } gid ? (int?)tables.GameNamed(gid)?.GameId ?? (int?)houses.GameNamed(gid) ?? gid : null,
                (_, words) => ServerFrames.NoTable(command, words)));

    /// <summary>The generation-B wire's own handler of <paramref name="command"/>, or — with its house games — their dispatch in front of it.</summary>
    private static IZoneCommandHandler GenerationBHouses(long command, IZoneCommandHandler lobby, HouseRooms? houses) =>
        houses is { Any: true } ? houses.WireLobbyDispatch(command, lobby) : lobby;

    /// <summary>The lobby's own handler of <paramref name="command"/>, or — on a host with house games — the dispatch in front of it.</summary>
    private static IZoneCommandHandler ForHouses(long command, IZoneCommandHandler lobby, HouseRooms? houses, IReadOnlySet<long>? houseGames) =>
        houses is { Any: true } && HouseRooms.LobbyRequests.Contains(command) ? houses.LobbyDispatch(command, lobby, houseGames) : lobby;

    /// <summary>
    /// The declared command a zone request names, or -1: [6, zone, plugin, {cmd, …}] read as the client writes it — its cmd as
    /// <paramref name="dialect"/> reads one (<see cref="ISocketDialect.TryReadCommand"/>).
    /// </summary>
    public int Find(string zone, JsonArray items, ISocketDialect dialect) =>
        items.Count > 3
        && FrameValues.TryText(items[2], out var plugin)
        && items[3] is JsonObject body
        && dialect.TryReadCommand(body["cmd"], out var command)
        && _index.TryGetValue((zone, plugin, command), out var index)
            ? index
            : -1;
}

/// <summary>
/// REFRESH_MONEY, [6,"Simms","channelPlugin",{cmd:310}] (GPM:420-428): the lobby's balances, read from the ledger after
/// the request came — with those of every lobby asking at that moment (<see cref="BalanceReader"/>) — and never older
/// than those it shows: a push may have shown newer ones than this read (docs/THIET-KE-P4.md §4.6).
/// </summary>
internal sealed class RefreshMoneyCommand(BalanceReader balances, RealtimeMetrics metrics, TimeProvider time) : IZoneCommandHandler
{
    public async Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken)
    {
        PlayerBalances read;
        try
        {
            read = await balances.AskAsync(request.Session!.PlayerId, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Unanswered: the label keeps its value. No line here: the read that failed told it, once for every lobby it
            // read for — a line for each refresh buried the real errors during an outage (review round 5) — and a
            // refresh that waited out its budget is counted (realtime.balance.asks).
            return null;
        }

        var lobby = request.Lobby!;
        lobby.TryShow(read);
        // Outside the try: a balance the client cannot hold is a server fault (1011), not a failed read.
        var closing = Answer(request, lobby.Shown!.Value);
        if (closing is null)
        {
            // Queued for sending: timed here, where the socket has its answer — not where the reader set it. An answer
            // the send queue refused is not one the client waits for any more: its socket closes.
            metrics.Refreshed(time.GetElapsedTime(request.ReadAt));
        }

        return closing;
    }

    private static Closing? Answer(ZoneRequest request, PlayerBalances shown)
    {
        return request.Reply(request.Connection.Dialect.BalancesAnswer(shown.Gold, shown.Safe));
    }
}

/// <summary>
/// GET_TABLES, [6,"Simms","channelPlugin",{cmd:300,gid,aid}] (GPM:513-523): the tables of a game — none before P6. The
/// empty answer ends the client's asking every 5 s, which P3 left unanswered (C13).
/// </summary>
internal sealed class TableListCommand : IZoneCommandHandler
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(request.Reply(ServerFrames.TableList([])));
}

/// <summary>
/// QUICK_PLAY 307, CREATE_TABLE 308, QUICK_PLAY_WITH_BET 313 (GPM:161-203): before P6 no game has a table, so each is
/// answered without one (D3-f): the client's overlay waits for an answer without a deadline (C14).
/// </summary>
internal sealed class NoTableYetCommand(long command) : IZoneCommandHandler
{
    public Task<Closing?> HandleAsync(ZoneRequest request, CancellationToken cancellationToken) =>
        Task.FromResult(request.Reply(ServerFrames.NoTable(command, ZoneCommands.NoTableYetMessage)));
}
