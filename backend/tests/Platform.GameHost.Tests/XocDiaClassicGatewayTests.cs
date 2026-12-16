using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Games.XocDia;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.House;
using Platform.GameHost.Games.XocDia;
using Platform.GameHost.Games.XocDia.Classic;
using Platform.GameHost.Games.XocDia.SevenGates;
using Platform.GameHost.Tables;
using Platform.GameHost.Tests.Rooms;
using Platform.Infrastructure.Games;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Protocol;
using Platform.Protocol.Tables;
using Platform.Protocol.XocDia.Classic;

namespace Platform.GameHost.Tests;

/// <summary>
/// The classic Xóc Đĩa end to end (docs/HOP-DONG-XOC-DIA.md §11): the real game host on an in-memory server and a database of its
/// own, the lobby's socket in JSON as the client opens it (<c>/ws/cardgame-json</c>), the frames as the client reads them. The
/// lobby lists the six tables and answers one; a closed game refuses its tables; a join is answered and shown the table; a round
/// is told — its start, the bets of the others, ONE finish that pays — and paid to the coin in the database; a chat line goes to
/// its table; a leave waits for the round its player bet in.
/// </summary>
public sealed partial class XocDiaClassicGatewayTests(PostgresFixture fixture)
{
    private const long Grant = 10_000_000;

    /// <summary>About eight seconds a round: 1 s shaking, 4 s betting, 0.5 s locked, 1 s revealing, 1 s finish.</summary>
    private static readonly XocDiaSevenGatesOptions Short = XocDiaClassicHosting.Options with
    {
        Schedule = new RoundSchedule(
            shaking: TimeSpan.FromSeconds(1),
            betting: TimeSpan.FromSeconds(4),
            locked: TimeSpan.FromMilliseconds(500),
            revealing: TimeSpan.FromSeconds(1),
            finish: TimeSpan.FromSeconds(1)),
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_closed_game_lists_no_table_and_refuses_its_tables()
    {
        // As V027 brought it in: closed. Its icon is in the client's list already: it shows no table.
        await using var host = await HostAsync(open: false);
        var player = await host.SignUpAsync("xdclassic01", "xdclassicshow1");
        await using var client = await host.LogInAsync(player);

        await client.SendAsync(Lobby(TableWire.TableList, new JsonObject { ["gid"] = 9, ["aid"] = 1 }));
        Assert.Empty((await client.NextAsync(TableWire.TableList))["rs"]!.AsArray());

        await client.SendAsync(Lobby(TableWire.QuickPlay, new JsonObject { ["gid"] = 9, ["aid"] = 1 }));
        Assert.Equal(TableWords.GameClosed, (string)(await client.NextAsync(TableWire.QuickPlay))["mgs"]!);

        await client.SendAsync(ClientFrames.Join(XocDiaClassicWire.RoomOf(1)));
        var refused = await client.AnswerAsync(TableWire.JoinRoomResponse);
        Assert.Equal((false, TableWords.GameClosed), ((bool)refused[1]!, (string)refused[4]!));
    }

    [Fact]
    public async Task The_lobby_lists_the_six_tables_and_quick_play_takes_the_highest_the_gold_covers()
    {
        // A table's least money is its stake (owner, 2026-10-17): 5,000 covers the 100, 1K and 5K tables — the 5K one exactly —,
        // not the 10K table's 10,000.
        await using var host = await HostAsync(open: true, grant: 5_000);
        var player = await host.SignUpAsync("xdclassic02", "xdclassicshow2");
        await using var client = await host.LogInAsync(player);

        await client.SendAsync(Lobby(TableWire.TableList, new JsonObject { ["gid"] = 9, ["aid"] = 1 }));
        var rows = (await client.NextAsync(TableWire.TableList))["rs"]!.AsArray();
        Assert.Equal(6, rows.Count);
        for (var table = 0; table < rows.Count; table++)
        {
            var row = rows[table]!;
            var stake = XocDiaClassicWire.Stakes[table];
            Assert.Equal(
                (9L, XocDiaClassicWire.RoomOf(table), stake, 0L, 50L, 0L, stake, 0L, false),
                ((long)row["gid"]!, (long)row["rid"]!, (long)row["b"]!, (long)row["sid"]!, (long)row["Mu"]!, (long)row["uC"]!, (long)row["mM"]!, (long)row["inc"]!, (bool)row["hpwd"]!));
        }

        await client.SendAsync(Lobby(TableWire.QuickPlay, new JsonObject { ["gid"] = 9, ["aid"] = 1 }));
        var quick = (await client.NextAsync(TableWire.QuickPlay))["ri"]!;
        Assert.Equal((XocDiaClassicWire.RoomOf(2), 0L, 9L, 5_000L, 50L), ((long)quick["rid"]!, (long)quick["sid"]!, (long)quick["gid"]!, (long)quick["b"]!, (long)quick["Mu"]!));

        await client.SendAsync(Lobby(TableWire.CreateTable, new JsonObject { ["gid"] = 9, ["aid"] = 1, ["b"] = 100, ["Mu"] = 9, ["pwd"] = "", ["iJ"] = false }));
        Assert.Equal(XocDiaClassicWire.RoomOf(0), (long)(await client.NextAsync(TableWire.CreateTable))["ri"]!["rid"]!);

        await client.SendAsync(Lobby(TableWire.CreateTable, new JsonObject { ["gid"] = 9, ["aid"] = 1, ["b"] = 10_000, ["Mu"] = 50, ["pwd"] = "", ["iJ"] = true }));
        Assert.Equal(TableWords.NeedsAtLeast(10_000, 10_000), (string)(await client.NextAsync(TableWire.CreateTable))["mgs"]!);

        await client.SendAsync(Lobby(TableWire.CreateTable, new JsonObject { ["gid"] = 9, ["aid"] = 1, ["b"] = 2_000, ["Mu"] = 50, ["pwd"] = "", ["iJ"] = true }));
        Assert.Equal(TableWords.StakeNotOpen, (string)(await client.NextAsync(TableWire.CreateTable))["mgs"]!);

        await client.SendAsync(ClientFrames.Join(XocDiaClassicWire.RoomOf(3)));
        Assert.Equal(TableWords.NeedsAtLeast(10_000, 10_000), (string)(await client.AnswerAsync(TableWire.JoinRoomResponse))[4]!);

        // The stake itself is enough ("bàn 100 thì có 100 là thỏa mãn"): 5,000 sits at the 5K table.
        Assert.Equal(Uid(player), (string)(await client.JoinAsync(XocDiaClassicWire.RoomOf(2)))["ps"]![0]!["uid"]!);
    }

    [Fact]
    public async Task A_round_is_told_to_the_table_and_a_bet_is_paid_to_the_coin()
    {
        await using var host = await HostAsync(open: true);
        var bettor = await host.SignUpAsync("xdclassic03", "xdclassicshow3");
        var neighbour = await host.SignUpAsync("xdclassic04", "xdclassicshow4");
        await using var a = await host.LogInAsync(bettor);
        await using var b = await host.LogInAsync(neighbour);
        var room = XocDiaClassicWire.RoomOf(1);

        var shown = await a.JoinAsync(room);
        Assert.Equal(50L, (long)shown["Mu"]!);
        Assert.Equal([1_000L, 5_000, 10_000, 50_000, 100_000], shown["coins"]!.AsArray().Select(chip => (long)chip!));
        Assert.Equal(6, shown["ets"]!.AsArray().Count);
        Assert.Equal(Uid(bettor), (string)shown["ps"]![0]!["uid"]!);

        var neighbourShown = await b.JoinAsync(room);
        Assert.Equal(Uid(neighbour), (string)neighbourShown["ps"]![0]!["uid"]!);
        // Each comes into the other's list — in a snapshot, or by a 200 after it: the lists are told at the narrator's next
        // tick, a socket that came during a shake is shown the table again when its betting starts, and a snapshot read after a
        // 200 was told cuts it (never one player twice).
        if (!Lists(neighbourShown, bettor))
        {
            await b.ListedAsync(bettor);
        }

        await a.ListedAsync(neighbour);

        // A round both watch from its start — after a refresh the neighbour may have had of the last one: the client shakes,
        // then counts the betting down.
        await b.NextAsync(XocDiaClassicWire.StartGame, within: TimeSpan.FromSeconds(20));
        await Task.Delay(Short.Schedule.Shaking + TimeSpan.FromMilliseconds(300), Ct);

        // Chẵn and Lẻ, 1,000 each: exactly one wins whatever the coins — 2,000 staked, 1,980 back, the stake included (the net is
        // nothing: a wm told net would be 0).
        await a.SendAsync(ClientFrames.Room(room, XocDiaClassicWire.SelfBet, new JsonObject { ["eid"] = 2, ["v"] = 1_000 }));
        var taken = await a.NextAsync(XocDiaClassicWire.SelfBet);
        Assert.Equal((2L, 1_000L, Grant - 1_000, 0L), ((long)taken["eid"]!, (long)taken["b"]!, (long)taken["m"]!, (long)taken["teb"]!));
        await a.SendAsync(ClientFrames.Room(room, XocDiaClassicWire.SelfBet, new JsonObject { ["eid"] = 5, ["v"] = 1_000 }));
        taken = await a.NextAsync(XocDiaClassicWire.SelfBet);
        Assert.Equal((5L, 1_000L, Grant - 2_000, 0L), ((long)taken["eid"]!, (long)taken["b"]!, (long)taken["m"]!, (long)taken["teb"]!));

        // Below the table's least bet (the 1K table's 1,000): refused in the family's words — never answered as taken.
        await a.SendAsync(ClientFrames.Room(room, XocDiaClassicWire.SelfBet, new JsonObject { ["eid"] = 0, ["v"] = 500 }));
        Assert.Equal(XocDiaMessages.BelowMinimum(1_000), (string)(await a.NextAsync(TableWire.Error))["mgs"]!);

        // "Đặt lại" sends 0 for a gate of the last round: answered with the one error the client hides.
        await a.SendAsync(ClientFrames.Room(room, XocDiaClassicWire.SelfBet, new JsonObject { ["eid"] = 5, ["v"] = 0 }));
        Assert.Equal(XocDiaClassicWire.InvalidBet, (string)(await a.NextAsync(TableWire.Error))["mgs"]!);

        // Sấp Đôi (eid 6): a gate of the seven-gate version (2009), never of Sunwin's six-gate tables (XocDiaVariants.Classic) —
        // refused as a gate the client never sends, before any money is asked.
        await a.SendAsync(ClientFrames.Room(room, XocDiaClassicWire.SelfBet, new JsonObject { ["eid"] = (int)Gate.DoublePair, ["v"] = 1_000 }));
        Assert.Equal(XocDiaClassicWire.InvalidBet, (string)(await a.NextAsync(TableWire.Error))["mgs"]!);

        // The neighbour is told the bettor's chips — in one 901 or two, as the beats fall: what it holds IN ALL on each gate it
        // bet on, those gates only, and the gates' totals.
        var held = new Dictionary<long, long>();
        JsonObject others;
        do
        {
            others = await b.NextAsync(XocDiaClassicWire.OthersBet, body => body["ps"]!.AsArray().Any(player => (string)player!["uid"]! == Uid(bettor)));
            foreach (var stake in others["ps"]!.AsArray().Single(player => (string)player!["uid"]! == Uid(bettor))!["b"]!.AsArray())
            {
                held[(long)stake!["eid"]!] = (long)stake["v"]!;
            }
        }
        while (held.Count < 2);

        Assert.Equal(new Dictionary<long, long> { [2] = 1_000, [5] = 1_000 }, held);
        Assert.Equal((1_000L, 1_000L, 0L), ((long)others["ets"]![2]!["v"]!, (long)others["ets"]![5]!["v"]!, (long)others["ets"]![0]!["v"]!));

        // ONE finish: the result and the payment — of the round bet in, not one before it the bettor watched end.
        var finish = await a.NextAsync(
            XocDiaClassicWire.FinishGame,
            body => body["ps"]!.AsArray().Any(payee => (string)payee!["dn"]! == bettor.DisplayName),
            within: TimeSpan.FromSeconds(15));
        var rt = (int)(long)finish["rt"]!;
        var won = rt % 2 == 0 ? 2L : 5L;
        var paid = finish["ps"]!.AsArray().Single(payee => (string)payee!["dn"]! == bettor.DisplayName)!;
        Assert.Equal((Grant - 2_000 + 1_980, 1_980L), ((long)paid["m"]!, (long)paid["wm"]!));
        var winners = finish["ew"]!.AsArray().Where(gate => (long)gate!["eid"]! == won).SelectMany(gate => gate!["wns"]!.AsArray()).Select(uid => (string)uid!).ToList();
        Assert.Equal([Uid(bettor)], winners);
        Assert.Equal(Grant - 2_000 + 1_980, await host.BalanceAsync(bettor.PlayerId));
        Assert.Empty(a.Of(908));

        // The next join shows the result in the soi cầu.
        await using var late = await host.LogInAsync(await host.SignUpAsync("xdclassic05", "xdclassicshow5"));
        Assert.Equal(rt, (int)(long)(await late.JoinAsync(room))["tr"]!.AsArray()[^1]!);
    }

    [Fact]
    public async Task A_chat_line_is_told_to_its_table_and_a_line_too_long_to_its_writer_alone()
    {
        await using var host = await HostAsync(open: true);
        var writer = await host.SignUpAsync("xdclassic06", "xdclassicshow6");
        var neighbour = await host.SignUpAsync("xdclassic07", "xdclassicshow7");
        var elsewhere = await host.SignUpAsync("xdclassic08", "xdclassicshow8");
        await using var a = await host.LogInAsync(writer);
        await using var b = await host.LogInAsync(neighbour);
        await using var c = await host.LogInAsync(elsewhere);
        var room = XocDiaClassicWire.RoomOf(1);
        await a.JoinAsync(room);
        await b.JoinAsync(room);
        await c.JoinAsync(XocDiaClassicWire.RoomOf(0));

        // A round told: the narrator reads the chat from its first tick, before any round.
        await a.NextAsync(XocDiaClassicWire.StartGame, within: TimeSpan.FromSeconds(20));
        await a.SendAsync(ClientFrames.Room(room, TableWire.Chat, new JsonObject { ["mgs"] = "xin chào bàn" }));
        foreach (var client in new[] { a, b })
        {
            var line = await client.NextAsync(TableWire.Chat);
            Assert.Equal((Uid(writer), "xin chào bàn"), ((string)line["uid"]!, (string)line["mgs"]!));
        }

        // 151 characters: over the client's box of 150 — back to its writer alone, in the client's own words.
        await a.SendAsync(ClientFrames.Room(room, TableWire.Chat, new JsonObject { ["mgs"] = new string('x', XocDiaClassicWire.ChatLength + 1) }));
        Assert.Equal(XocDiaClassicWire.ChatTooLong, (string)(await a.NextAsync(TableWire.Chat))["mgs"]!);

        // The next line the others are told is their own: nothing of the line too long, nothing of the other table.
        await b.SendAsync(ClientFrames.Room(room, TableWire.Chat, new JsonObject { ["mgs"] = "chẵn" }));
        Assert.Equal(Uid(neighbour), (string)(await b.NextAsync(TableWire.Chat))["uid"]!);
        await c.SendAsync(ClientFrames.Room(XocDiaClassicWire.RoomOf(0), TableWire.Chat, new JsonObject { ["mgs"] = "lẻ" }));
        Assert.Equal("lẻ", (string)(await c.NextAsync(TableWire.Chat))["mgs"]!);
        Assert.DoesNotContain(c.Of(TableWire.Chat), line => (string)line["uid"]! != Uid(elsewhere));

        Assert.Equal(
            "9:1:xin chào bàn|9:1:chẵn|9:0:lẻ",
            await host.Db.ScalarAsync<string>("SELECT string_agg(game_id || ':' || room || ':' || body, '|' ORDER BY id) FROM game.xocdia_chat"));
    }

    [Fact]
    public async Task A_leave_waits_for_the_round_its_player_bet_in()
    {
        await using var host = await HostAsync(open: true);
        var player = await host.SignUpAsync("xdclassic09", "xdclassicshow9");
        await using var client = await host.LogInAsync(player);
        var room = XocDiaClassicWire.RoomOf(0);
        await client.JoinAsync(room);
        await client.NextAsync(XocDiaClassicWire.StartGame, within: TimeSpan.FromSeconds(20));
        await Task.Delay(Short.Schedule.Shaking + TimeSpan.FromMilliseconds(300), Ct);
        await client.SendAsync(ClientFrames.Room(room, XocDiaClassicWire.SelfBet, new JsonObject { ["eid"] = 5, ["v"] = 100 }));
        await client.NextAsync(XocDiaClassicWire.SelfBet);

        await client.SendAsync(ClientFrames.Leave(room));
        var refusedLeave = await client.AnswerAsync(TableWire.LeaveRoomResponse);
        Assert.Equal((6, false, TableWire.CannotLeaveWhilePlaying), (refusedLeave.Count, (bool)refusedLeave[1]!, (string)refusedLeave[5]!));

        await client.NextAsync(XocDiaClassicWire.FinishGame, within: TimeSpan.FromSeconds(15));
        await client.SendAsync(ClientFrames.Leave(room));
        Assert.Equal("""[4,true,0,0,0,""]""", (await client.AnswerAsync(TableWire.LeaveRoomResponse)).ToJsonString());
    }

    [Fact]
    public async Task A_page_that_lost_its_socket_at_a_table_is_sent_back_to_it_and_one_that_left_is_not()
    {
        // 1,000: the 1K table's least money exactly — bet, it is all gone, and the page still joins its table back.
        await using var host = await HostAsync(open: true, grant: 1_000);
        var player = await host.SignUpAsync("xdclassic10", "xdclassicshow10");
        var game = host.Services.GetServices<IHouseRoomGame>().OfType<XocDiaClassicGame>().Single();

        // Left by a LeaveRoom, then the socket ends: no place, and the next login names no room.
        await using (var leaving = await host.LogInAsync(player))
        {
            await leaving.JoinAsync(XocDiaClassicWire.RoomOf(0));
            await leaving.SendAsync(ClientFrames.Leave(XocDiaClassicWire.RoomOf(0)));
            Assert.Equal("""[4,true,0,0,0,""]""", (await leaving.AnswerAsync(TableWire.LeaveRoomResponse)).ToJsonString());
        }

        await Task.Delay(500, Ct);
        Assert.Null(game.AwayRoom(player.PlayerId));
        await using (var again = await host.LogInAsync(player))
        {
            Assert.Null(again.Of(TableWire.UserInfo).Single()["lr"]);
        }

        // At the 1K table, everything bet; then the page loses its socket (its page shown again closes it, then logs in).
        var room = XocDiaClassicWire.RoomOf(1);
        await using (var playing = await host.LogInAsync(player))
        {
            await playing.JoinAsync(room);
            await playing.NextAsync(XocDiaClassicWire.StartGame, within: TimeSpan.FromSeconds(20));
            await Task.Delay(Short.Schedule.Shaking + TimeSpan.FromMilliseconds(300), Ct);
            await playing.SendAsync(ClientFrames.Room(room, XocDiaClassicWire.SelfBet, new JsonObject { ["eid"] = 2, ["v"] = 1_000 }));
            Assert.Equal(0L, (long)(await playing.NextAsync(XocDiaClassicWire.SelfBet))["m"]!);
        }

        var patience = System.Diagnostics.Stopwatch.StartNew();
        while (game.AwayRoom(player.PlayerId) is null)
        {
            Assert.True(patience.Elapsed < TimeSpan.FromSeconds(5), "The socket's end left no place.");
            await Task.Delay(20, Ct);
        }

        await using var back = await host.LogInAsync(player);
        var lastRoom = back.Of(TableWire.UserInfo).Single()["lr"]!;
        Assert.Equal((room, 9L), ((long)lastRoom["rid"]!, (long)lastRoom["gid"]!));
        Assert.NotNull(lastRoom["sid"]);

        // Joined back with no gold left — below the table's 1,000 — and listed at it; the place is used up.
        Assert.Contains(Uid(player), (await back.JoinAsync(room))["ps"]!.AsArray().Select(listed => (string)listed!["uid"]!));
        Assert.Null(game.AwayRoom(player.PlayerId));
    }

    [Fact]
    public async Task A_closed_game_tells_its_seated_player_the_game_is_closing_after_the_round()
    {
        await using var host = await HostAsync(open: true);
        var player = await host.SignUpAsync("xdclassic11", "xdclassicshow11");
        await using var client = await host.LogInAsync(player);
        var room = XocDiaClassicWire.RoomOf(1);
        await client.JoinAsync(room);
        await client.NextAsync(XocDiaClassicWire.StartGame, within: TimeSpan.FromSeconds(20));

        // The operator closes the game: the running round still settles, then — once the table has sat idle past IdleAfter
        // (the game stopped, no next round opened) — the seated socket is told the game is closing and the client leaves.
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(XocDiaClassicHosting.Options.GameId, open: false, "the tests", "closed for the tests", Ct));

        var closing = await client.NextAsync(XocDiaClassicWire.MessageInGame, within: TimeSpan.FromSeconds(25));
        Assert.Equal((3L, TableWords.GameClosed), ((long)closing["t"]!, (string)closing["message"]!));
    }

    private static string Uid(SignedIn player) => player.PlayerId.ToString(CultureInfo.InvariantCulture);

    private static bool Lists(JsonObject snapshot, SignedIn player) => snapshot["ps"]!.AsArray().Any(listed => (string)listed!["uid"]! == Uid(player));

    private static JsonArray Lobby(long command, JsonObject body)
    {
        body["cmd"] = command;
        return [6, TableWire.Zone, TableWire.LobbyPlugin, body];
    }

    private async Task<ClassicHost> HostAsync(bool open, long grant = Grant, IBotKnobs? knobs = null)
    {
        var db = await fixture.CreateDatabaseAsync();
        if (open)
        {
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(XocDiaClassicHosting.Options.GameId, open: true, "the tests", "open for the tests", Ct));
        }

        var host = new ClassicHost(db, grant, knobs: knobs);
        if (open)
        {
            // The game plays once its driver opened a round and the narrator read it: the lobby and the joins answer by that.
            await host.PlaysAsync();
        }

        return host;
    }

    /// <summary>
    /// The real game host on an in-memory server and a fresh database, the classic game on the short schedule — its virtual table
    /// on when <paramref name="virtualTable"/> says so, every balance read then watched for a guest's id.
    /// </summary>
    private sealed class ClassicHost(TestDatabase db, long grant, ClassicVirtual? virtualTable = null, IBotKnobs? knobs = null) : GameHostFactory
    {
        private static readonly ClientInfo Device = new("device-xdclassic", 4, IPAddress.Loopback, "test-agent/1.0");

        public TestDatabase Db { get; } = db;

        /// <summary>The watch on the host's balance reads: a host with its virtual table on only.</summary>
        public GuestGuard Guard => virtualTable?.Guard ?? throw new InvalidOperationException("The virtual table is off in this host.");

        public async Task<SignedIn> SignUpAsync(string username, string displayName)
        {
            var result = await Services.GetRequiredService<IIdentityService>().SignUpAsync(new SignupRequest(username, "secret123", displayName, null, Device), Ct);
            Assert.True(result.Succeeded, result.Error?.Message);
            return result.Value!;
        }

        /// <summary>
        /// The lobby's socket in JSON — or in MessagePack, the client's default, unless <paramref name="json"/> —, its "Simms" zone logged in
        /// as the client does: the answer, cmd 100 and cmd 104 read.
        /// </summary>
        public async Task<ClassicClient> LogInAsync(SignedIn player, bool json = true)
        {
            var path = json ? "/ws/cardgame-json?token=" : "/ws/cardgame?token=";
            var socket = await Server.CreateWebSocketClient().ConnectAsync(new Uri(Server.BaseAddress, path + Uri.EscapeDataString(player.Tokens.WsToken)), Ct);
            var client = new ClassicClient(socket, json);
            await client.SendAsync(ClientFrames.LogIn(TableWire.Zone, player.Tokens.Signature));
            Assert.Equal("[1,true]", (await client.ReceiveAsync()).ToJsonString());
            await client.NextAsync(TableWire.UserInfo);
            return client;
        }

        /// <summary>Until the narrator has seen a round played: within the driver's first opening and a tick.</summary>
        public async Task PlaysAsync()
        {
            var narrator = Services.GetRequiredKeyedService<XocDiaClassicNarrator>(Short.GameId);
            var patience = System.Diagnostics.Stopwatch.StartNew();
            while (!narrator.IsOpen)
            {
                Assert.True(patience.Elapsed < TimeSpan.FromSeconds(20), "The classic game never played: no round was read.");
                await Task.Delay(50, Ct);
            }
        }

        public Task<long> BalanceAsync(long playerId) =>
            Db.ScalarAsync<long>($"SELECT balance FROM ledger.account WHERE owner_id = {playerId} AND kind = 1");

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("ConnectionStrings:Platform", Db.AppConnectionString);
            builder.UseSetting("Identity:SignupGrant", grant.ToString(CultureInfo.InvariantCulture));
            if (virtualTable is { } on)
            {
                on.Configure(builder);
            }

            builder.ConfigureServices(services =>
            {
                // The version's options under its gid, in place of the host's own (the last registration is the one resolved).
                services.AddKeyedSingleton(Short.GameId, Short);
                virtualTable?.Watch(services);
                if (knobs is not null)
                {
                    // The bot settings in force, in place of the host's own (the last registration is the one resolved).
                    services.AddSingleton(knobs);
                }
            });
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Db.DisposeAsync();
        }
    }

    /// <summary>The client's side of the lobby's socket, JSON text — or MessagePack, unless <paramref name="json"/> —, as the page in the classic game reads it.</summary>
    private sealed class ClassicClient(WebSocket socket, bool json = true) : IAsyncDisposable
    {
        private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

        private readonly List<JsonArray> _seen = [];

        public Task SendAsync(JsonArray frame) =>
            json
                ? socket.SendAsync(WireCodec.EncodeJson(frame), WebSocketMessageType.Text, true, Ct)
                : socket.SendAsync(WireCodec.EncodeMessagePack(frame), WebSocketMessageType.Binary, true, Ct);

        /// <summary>The bodies of the extension frames of <paramref name="cmd"/> read so far.</summary>
        public IReadOnlyList<JsonObject> Of(long cmd) => [.. _seen.Where(frame => Command(frame) == cmd).Select(frame => (JsonObject)frame[1]!)];

        /// <summary>A JoinRoom of <paramref name="roomId"/>, answered: <c>[3, true, 0, rid, ""]</c> — then the table's snapshot (202), whose body this is.</summary>
        public async Task<JsonObject> JoinAsync(long roomId)
        {
            await SendAsync(ClientFrames.Join(roomId));
            Assert.Equal($"[3,true,0,{roomId},\"\"]", (await AnswerAsync(TableWire.JoinRoomResponse)).ToJsonString());
            return await NextAsync(TableWire.Snapshot);
        }

        /// <summary>The next frame of response type <paramref name="type"/> (3 a join's answer, 4 a leave's), the frames before it kept.</summary>
        public async Task<JsonArray> AnswerAsync(long type)
        {
            var deadline = DateTimeOffset.UtcNow + Patience;
            while (true)
            {
                var frame = await ReceiveAsync(deadline - DateTimeOffset.UtcNow);
                if ((long)frame[0]! == type)
                {
                    return frame;
                }
            }
        }

        /// <summary>
        /// <paramref name="player"/> comes into this socket's list: a 200 that adds it, or a snapshot that lists it — whichever
        /// comes first, the frames before it kept.
        /// </summary>
        public Task<JsonObject> ListedAsync(SignedIn player) =>
            NextAsync((cmd, body) =>
                (cmd == TableWire.SeatChange && (long)body["t"]! == 1 && (string)body["p"]!["uid"]! == Uid(player))
                || (cmd == TableWire.Snapshot && Lists(body, player)));

        /// <summary>The body of the next extension frame of <paramref name="cmd"/> (and <paramref name="where"/>), the frames before it kept.</summary>
        public Task<JsonObject> NextAsync(long cmd, Func<JsonObject, bool>? where = null, TimeSpan? within = null) =>
            NextAsync((command, body) => command == cmd && (where is null || where(body)), within);

        /// <summary>The body of the next extension frame <paramref name="match"/> takes by its command and body, the frames before it kept.</summary>
        public async Task<JsonObject> NextAsync(Func<long, JsonObject, bool> match, TimeSpan? within = null)
        {
            var deadline = DateTimeOffset.UtcNow + (within ?? Patience);
            while (true)
            {
                var left = deadline - DateTimeOffset.UtcNow;
                if (left <= TimeSpan.Zero)
                {
                    throw new Xunit.Sdk.XunitException($"No frame looked for came; read so far: {string.Join(" ", _seen.Select(frame => frame.ToJsonString()))}");
                }

                var frame = await ReceiveAsync(left);
                if (Command(frame) is { } command && match(command, (JsonObject)frame[1]!))
                {
                    // No gid: the page reads every frame of its socket as the table's.
                    Assert.Null(frame[1]!["gid"]);
                    return (JsonObject)frame[1]!;
                }
            }
        }

        public async Task<JsonArray> ReceiveAsync(TimeSpan? within = null)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            var wait = within ?? Patience;
            timeout.CancelAfter(wait > TimeSpan.Zero ? wait : TimeSpan.FromMilliseconds(1));
            var buffer = new byte[64 * 1024];
            var length = 0;
            try
            {
                while (true)
                {
                    if (length == buffer.Length)
                    {
                        Array.Resize(ref buffer, buffer.Length * 2);
                    }

                    var result = await socket.ReceiveAsync(buffer.AsMemory(length), timeout.Token);
                    length += result.Count;
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        throw new Xunit.Sdk.XunitException($"The socket closed: {socket.CloseStatus} {socket.CloseStatusDescription}.");
                    }

                    if (result.EndOfMessage)
                    {
                        // Every frame in the codec the socket logged in with.
                        Assert.Equal(json ? WebSocketMessageType.Text : WebSocketMessageType.Binary, result.MessageType);
                        var frame = Assert.IsType<JsonArray>(json
                            ? WireCodec.DecodeJson(buffer.AsMemory(0, length), int.MaxValue)
                            : WireCodec.DecodeMessagePack(buffer.AsMemory(0, length), int.MaxValue));
                        _seen.Add(frame);
                        return frame;
                    }
                }
            }
            catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
            {
                throw new Xunit.Sdk.XunitException($"Nothing came in time; read so far: {string.Join(" ", _seen.Select(frame => frame.ToJsonString()))}");
            }
        }

        public ValueTask DisposeAsync()
        {
            socket.Abort();
            socket.Dispose();
            return ValueTask.CompletedTask;
        }

        private static long? Command(JsonArray frame) =>
            frame.Count > 1 && (long)frame[0]! == TableWire.ExtensionResponse && frame[1] is JsonObject body && body["cmd"] is { } cmd ? (long)cmd : null;
    }
}
