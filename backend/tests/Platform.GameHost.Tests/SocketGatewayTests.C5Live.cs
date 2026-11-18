using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Live.Shell;
using Platform.Ledger.Tests.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// The C5 live pages' game socket on the real game host and a real database (docs/THIET-KE-LIVE.md §6.2, C3b step 3): a page opens it
/// with its agent ticket, is told the table, its commands reach the game its URL names with its login, a quiet second is told, and a
/// change of the table is told; a ticket that stands for nobody — or a login that ends — is told <c>{"code":400,"user":"Anonymous"}</c>
/// and closed; the drain closes with 1012. The game is this test's own (<see cref="EchoGame"/>): the frames are the lanes'.
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task A_c5_page_opens_with_its_ticket_its_commands_reach_its_game_and_quiet_seconds_and_changes_are_told()
    {
        await using var host = await C5HostAsync();
        var player = await host.SignUpAsync("c5page01", "c5show1");
        await host.SignUpAsync("c5page02", "c5show2");

        // The parameters in Xóc Đĩa's order (gameId first, C5XDLConfig.ts:73): read by name.
        using var page = await ConnectC5Async(host, $"?gameId={EchoGame.Wire}&token={await TicketOfAsync(host, player)}&tableId=77784");

        // The opening: the table as the host reads it, told as a change.
        var opened = await ReceiveC5Async(page, code: 101);
        var version = opened["version"]!.GetValue<long>();
        Assert.True(version >= 1);

        // A command reaches the game of the URL with the socket's login.
        await SendC5Async(page, """{"code":200,"tableId":"77784","bets":[{"eid":1,"v":1000}],"gameId":"bc_77784"}""");
        var echoed = await ReceiveC5Async(page, code: 1200);
        Assert.Equal(player.PlayerId, echoed["player"]!.GetValue<long>());
        Assert.Equal("bc_77784", echoed["command"]!["gameId"]!.GetValue<string>());

        // Nothing sent for a second: the table as it stands, twice — a seat with nothing new is asked every second.
        var quiet = await ReceiveC5Async(page, code: 99);
        Assert.Equal(version, quiet["version"]!.GetValue<long>());
        await ReceiveC5Async(page, code: 99);

        // The Dealer opens a round: the table changes, and the change is told as one.
        var feed = new LiveFakeFeed(new LiveRoundStore(host.Db.App), TimeProvider.System);
        await feed.OpenAsync(EchoGame.Id, feed.NextSessionId(), TimeSpan.FromMinutes(1), Ct);
        var changed = await ReceiveC5Async(page, code: 101);
        Assert.True(changed["version"]!.GetValue<long>() > version);

        // A seat that throws ends the socket with 1011: a game in a state nobody knows is not served on.
        await SendC5Async(page, """{"code":666}""");
        Assert.Equal((WebSocketCloseStatus.InternalServerError, "server error"), await ReceiveC5CloseAsync(page));
    }

    [Fact]
    public async Task A_c5_ticket_that_stands_for_nobody_is_told_400_anonymous_and_closed_and_a_game_not_served_is_404()
    {
        await using var host = await C5HostAsync();
        var player = await host.SignUpAsync("c5page03", "c5show3");
        var ticket = await TicketOfAsync(host, player);

        // A game no lane serves here: no upgrade.
        var refused = await Assert.ThrowsAnyAsync<Exception>(() => ConnectC5Async(host, $"?token={ticket}&tableId=77786&gameId=xd_77786"));
        Assert.Contains("404", refused.Message, StringComparison.Ordinal);

        // The chat beside it opens with the same ticket (access_token), and its room is empty.
        using (var chat = await host.Server.CreateWebSocketClient().ConnectAsync(
            new Uri(host.Server.BaseAddress, $"{C5LiveHosting.ChatPath}?access_token={ticket}&room_id=bau_cua_77784"), Ct))
        {
            await SendC5Async(chat, """{"type":"FRONT_ROOM_DATA"}""");
            Assert.Equal("""{"type":"BACK_ROOM_DATA","body":{"messages":[]}}""", (await ReceiveC5Async(chat)).ToJsonString());
        }

        // No ticket, one that is none, one of a login that signed out: told so on the game socket, then closed with 1008.
        await host.Identity.SignOutAsync(player.Tokens.RefreshToken, player.Tokens.AccessToken, Ct);
        foreach (var token in new[] { "", "not-a-ticket", ticket })
        {
            using var page = await ConnectC5Async(host, $"?token={token}&tableId=77784&gameId={EchoGame.Wire}");
            Assert.Equal("""{"code":400,"user":"Anonymous"}""", (await ReceiveC5Async(page)).ToJsonString());
            Assert.Equal((WebSocketCloseStatus.PolicyViolation, "login ended"), await ReceiveC5CloseAsync(page));
        }

        // The chat of a ticket that stands for nobody is refused before the upgrade: its game socket told the page.
        var chatRefused = await Assert.ThrowsAnyAsync<Exception>(() => host.Server.CreateWebSocketClient().ConnectAsync(
            new Uri(host.Server.BaseAddress, $"{C5LiveHosting.ChatPath}?access_token={ticket}&room_id=bau_cua_77784"), Ct));
        Assert.Contains("401", chatRefused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_c5_socket_whose_login_ends_is_told_400_anonymous_and_closed_and_the_drain_closes_the_others_with_1012()
    {
        await using var host = await C5HostAsync();
        await host.StartBusAsync();
        var leaving = await host.SignUpAsync("c5page04", "c5show4");
        var staying = await host.SignUpAsync("c5page05", "c5show5");
        using var first = await ConnectC5Async(host, $"?token={await TicketOfAsync(host, leaving)}&tableId=77784&gameId={EchoGame.Wire}");
        using var second = await ConnectC5Async(host, $"?token={await TicketOfAsync(host, staying)}&tableId=77784&gameId={EchoGame.Wire}");
        await ReceiveC5Async(first, code: 101);
        await ReceiveC5Async(second, code: 101);

        // Signed out elsewhere: the bus ends that login's socket, and only that one.
        await host.Identity.SignOutAsync(leaving.Tokens.RefreshToken, leaving.Tokens.AccessToken, Ct);
        Assert.Equal("""{"code":400,"user":"Anonymous"}""", (await ReceiveC5Async(first, code: 400)).ToJsonString());
        Assert.Equal((WebSocketCloseStatus.PolicyViolation, "login ended"), await ReceiveC5CloseAsync(first));

        // The host drains: the other socket is told to come back elsewhere.
        await host.Services.GetRequiredService<C5LiveSockets>().DrainAsync(Ct);
        Assert.Equal(((WebSocketCloseStatus)1012, "service restart"), await ReceiveC5CloseAsync(second));
    }

    /// <summary>
    /// A C5 room a lane registered (live-core-3, our own chat): a page asks its room and is told its history; a line is told to every
    /// socket of the room, its sender's too, each in BACK_MESSAGE; a line the page counts as spam tells its sender alone, in BACK_ERROR;
    /// a tip at the desk is told to the room in BACK_USER_EVENT as DEALER_TIPS; a room nobody registered stays mute.
    /// </summary>
    [Fact]
    public async Task A_c5_room_tells_its_lines_to_every_socket_its_sender_too_an_error_to_the_sender_alone_and_a_tip_as_dealer_tips()
    {
        await using var host = await C5HostAsync(new LivestreamChatRoom(EchoGame.Id, "bau_cua_77784", new LivestreamChatRules(20_000, 100, 8)));
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(EchoGame.Id, open: true, "the tests", "open for the tests", Ct));
        var alice = await host.SignUpAsync("c5chat11", "c5talk1");
        var bob = await host.SignUpAsync("c5chat12", "c5talk2");
        using var aliceChat = await ChatAsync(host, await TicketOfAsync(host, alice), "bau_cua_77784");
        using var bobChat = await ChatAsync(host, await TicketOfAsync(host, bob), "bau_cua_77784");

        await SendC5Async(aliceChat, """{"type":"FRONT_ROOM_DATA"}""");
        Assert.Equal("""{"type":"BACK_ROOM_DATA","body":{"messages":[]}}""", (await ReceiveChatAsync(aliceChat)).ToJsonString());
        await SendC5Async(bobChat, """{"type":"FRONT_ROOM_DATA"}""");
        await ReceiveChatAsync(bobChat);

        var line = """{"type":"BACK_MESSAGE","body":{"senderFullName":"c5talk1","type":"MESSAGE","message":"xin chao"}}""";
        await SendC5Async(aliceChat, """{"type":"FRONT_MESSAGE","body":{"message":"  xin chao ","senderUserId":"c5talk1","type":"MESSAGE"}}""");
        Assert.Equal(line, (await ReceiveChatAsync(aliceChat)).ToJsonString());
        Assert.Equal(line, (await ReceiveChatAsync(bobChat)).ToJsonString());

        // A word longer than 8: its sender alone is told; nothing reaches the others (Bob's next frame is the tip).
        await SendC5Async(aliceChat, """{"type":"FRONT_MESSAGE","body":{"message":"abcdefghijk","senderUserId":"c5talk1","type":"MESSAGE"}}""");
        Assert.Equal("MESSAGE_LENGTH_EXCEEDED", (await ReceiveChatAsync(aliceChat, "BACK_ERROR"))["body"]!["type"]!.GetValue<string>());

        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        for (var waited = TimeSpan.Zero; desk.TableOf(EchoGame.Id) is null; waited += TimeSpan.FromMilliseconds(100))
        {
            Assert.True(waited < TimeSpan.FromSeconds(10), "The tables were not read in 10 s.");
            await Task.Delay(100, Ct);
        }

        var session = await host.Identity.AuthenticateAccessTokenAsync(alice.Tokens.AccessToken, Ct);
        Assert.Equal(LiveTipFate.Taken, (await desk.TipAsync(EchoGame.Id, session!, 10_000, Ct)).Fate);
        var tip = """{"type":"BACK_USER_EVENT","body":{"senderFullName":"c5talk1","type":"DEALER_TIPS","message":"10000-10K"}}""";
        Assert.Equal(tip, (await ReceiveChatAsync(aliceChat)).ToJsonString());
        Assert.Equal(tip, (await ReceiveChatAsync(bobChat)).ToJsonString());

        // A page that comes is told the room's history, oldest first.
        var carol = await host.SignUpAsync("c5chat13", "c5talk3");
        using (var carolChat = await ChatAsync(host, await TicketOfAsync(host, carol), "bau_cua_77784"))
        {
            await SendC5Async(carolChat, """{"type":"FRONT_ROOM_DATA"}""");
            Assert.Equal(
                """{"type":"BACK_ROOM_DATA","body":{"messages":[{"senderFullName":"c5talk1","type":"MESSAGE","message":"xin chao"},{"senderFullName":"c5talk1","type":"DEALER_TIPS","message":"10000-10K"}]}}""",
                (await ReceiveChatAsync(carolChat)).ToJsonString());
        }

        // A room nobody registered: its history empty, a line of it dropped.
        using var elsewhere = await ChatAsync(host, await TicketOfAsync(host, carol), "xocdia_77786");
        await SendC5Async(elsewhere, """{"type":"FRONT_MESSAGE","body":{"message":"hello","senderUserId":"c5talk3","type":"MESSAGE"}}""");
        await SendC5Async(elsewhere, """{"type":"FRONT_ROOM_DATA"}""");
        Assert.Equal("""{"type":"BACK_ROOM_DATA","body":{"messages":[]}}""", (await ReceiveChatAsync(elsewhere)).ToJsonString());
        Assert.Equal(1, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.live_chat WHERE kind = 1"));
    }

    /// <summary>
    /// The C5 pages' win ranking on the game host (live-core-7): the day's real winners of the game with the lane's racers, most first, ten,
    /// in the one body every family reads; a game with neither, a game that is not a C5 table, or none named: the empty list.
    /// </summary>
    [Fact]
    public async Task The_c5_ranking_is_the_days_real_winners_with_the_lanes_racers_most_first_ten_in_the_body_every_family_reads()
    {
        // Twelve racers of the lane's (LiveWorld's game, Xóc Đĩa 321), three of them shown nowhere: no name, nothing won, past 2^53 − 1.
        IReadOnlyList<C5Racer> racers =
        [
            new("dua01", 90_000), new("dua02", 80_000), new("dua03", 70_000), new("dua04", 60_000), new("dua05", 50_000), new("dua06", 40_000),
            new("dua07", 30_000), new("dua08", 20_000), new("dua09", 9_500), new(" ", 99_999), new("dua10", 0), new("dua11", long.MaxValue),
        ];
        await using var host = await C5HostAsync(racers: new FixedRacers(LiveWorld.GameId, racers));
        var world = await LiveWorld.CreateAsync(host.Db, Ct);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var alice = await world.Players.PlayerAsync(100_000, Ct);
        var bob = await world.Players.PlayerAsync(100_000, Ct);
        // A pays 1.95: Alice 10 000 on A ⇒ +9 500; Bob 5 000 on B ⇒ −5 000, behind, not shown.
        var round = await world.OpenAsync(lease, 1, Ct);
        Assert.All((await world.BetAsync(round.Id, Ct, LiveWorld.Request(alice, (LiveWorld.A, 10_000)), LiveWorld.Request(bob, (LiveWorld.B, 5_000)))).Answers.Values,
            answer => Assert.Equal(LiveBetFate.Taken, answer.Fate));
        await world.CloseAndSettleOnAsync(lease, round, "A", Ct);
        var alicesName = await host.Db.ScalarAsync<string>($"SELECT display_name FROM identity.player WHERE id = {alice.Id}");
        using var client = host.Server.CreateClient();

        using var answer = await client.GetAsync(new Uri($"{C5Paths.Ranking}?gameId={LiveWorld.GameId}", UriKind.Relative), Ct);

        Assert.Equal(System.Net.HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal("no-store", answer.Headers.CacheControl?.ToString());
        // Ten: the eight racers above her, Alice and the racer level with her (equal winnings by name: "dua09" before a name of letters and
        // digits that sorts after it — her display name), never an eleventh (Rồng Hổ throws on it).
        var names = string.CompareOrdinal("dua09", alicesName) < 0 ? new[] { "dua09", alicesName } : [alicesName, "dua09"];
        Assert.Equal(
            "{\"status\":0,\"code\":0,\"data\":["
            + "{\"displayName\":\"dua01\",\"total\":90000},{\"displayName\":\"dua02\",\"total\":80000},{\"displayName\":\"dua03\",\"total\":70000},"
            + "{\"displayName\":\"dua04\",\"total\":60000},{\"displayName\":\"dua05\",\"total\":50000},{\"displayName\":\"dua06\",\"total\":40000},"
            + "{\"displayName\":\"dua07\",\"total\":30000},{\"displayName\":\"dua08\",\"total\":20000},"
            + $"{{\"displayName\":\"{names[0]}\",\"total\":9500}},{{\"displayName\":\"{names[1]}\",\"total\":9500}}]}}",
            await answer.Content.ReadAsStringAsync(Ct));

        // Bầu Cua's table: no winner today, no racer here — the empty list. Not a C5 table, or no game: the same.
        foreach (var query in new[] { "?gameId=323", "?gameId=305", "?gameId=x", "" })
        {
            Assert.Equal("""{"status":0,"code":0,"data":[]}""", await client.GetStringAsync(new Uri(C5Paths.Ranking + query, UriKind.Relative), Ct));
        }
    }

    [Fact]
    public void The_c5_ranking_merges_real_winners_and_racers_most_first_cuts_long_names_and_leaves_out_what_cannot_be_shown()
    {
        var real = new[] { new LiveWinner(1, "player01", 500), new LiveWinner(2, "player02", 700) };
        var racers = new C5Racer[] { new("racer01", 700), new(new string('n', 120), 600), new("", 900), new("racer02", -1) };

        var merged = C5Ranking.Merge(real, racers);

        Assert.Equal([("player02", 700L), ("racer01", 700L), (new string('n', 100), 600L), ("player01", 500L)], merged.Select(r => (r.DisplayName, r.Amount)));
        Assert.Equal(2, C5Ranking.Merge(real, racers, rows: 2).Count);
        Assert.Empty(C5Ranking.Merge([], []));
    }

    /// <summary>The host with this test's game on Bầu Cua's table and its rules: on real time, the tables' sweep and the heartbeat both.</summary>
    private Task<GameHostOverDatabase> C5HostAsync(LivestreamChatRoom? room = null, IC5VirtualRacers? racers = null, C5MessageBudget? budget = null) => HostAsync(services: services =>
    {
        // Not the lane's real game on that table, if its line is in the catalog: two games of one wire id stop the host.
        services.WithoutTheLanesGames();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ILiveRulesCatalog>(new LiveWorld.TestCatalog(new LiveWorld.TestRules(0, EchoGame.Id)));
        services.AddSingleton<IC5LiveGame>(new EchoGame(budget));
        if (room is not null)
        {
            services.AddSingleton(room);
        }

        if (racers is not null)
        {
            services.AddSingleton(racers);
        }
    });

    /// <summary>A lane's racers of a game: the same list whatever the day.</summary>
    private sealed class FixedRacers(short gameId, IReadOnlyList<C5Racer> racers) : IC5VirtualRacers
    {
        public short GameId => gameId;

        public IReadOnlyList<C5Racer> RacersOf(DateOnly businessDay, DateTimeOffset now) => racers;
    }

    /// <summary>An agent ticket of the player's login, as get-token gives one (LiveEndpoints).</summary>
    private static async Task<string> TicketOfAsync(GameHostOverDatabase host, SignedIn player)
    {
        var session = await host.Identity.AuthenticateAccessTokenAsync(player.Tokens.AccessToken, Ct);
        return (await new LiveAgentTickets(host.Db.App, TimeProvider.System).IssueAsync(session!.LoginId, Ct))!;
    }

    private static async Task<WebSocket> ConnectC5Async(GameHostOverDatabase host, string query) =>
        await host.Server.CreateWebSocketClient().ConnectAsync(new Uri(host.Server.BaseAddress, C5LiveHosting.SocketPath + query), Ct);

    private static async Task<WebSocket> ChatAsync(GameHostOverDatabase host, string ticket, string room) =>
        await host.Server.CreateWebSocketClient().ConnectAsync(new Uri(host.Server.BaseAddress, $"{C5LiveHosting.ChatPath}?access_token={ticket}&room_id={room}"), Ct);

    /// <summary>
    /// The chat's next frame — or, with <paramref name="type"/>, the next of that type — its PONGs skipped (one every 30 s). Bounded:
    /// a room that keeps talking without the wanted type (the guests talk and tip every second or so) fails here, it does not wait for
    /// ever — so a mutation that stops the wanted frame (a virtual tip gone down the ordinary chat path) is red, not a hang.
    /// </summary>
    private static async Task<JsonObject> ReceiveChatAsync(WebSocket socket, string? type = null)
    {
        for (var seen = 0; seen < 90; seen++)
        {
            var frame = await ReceiveC5Async(socket, code: null);
            var said = frame["type"]!.GetValue<string>();
            if (said != "PONG" && (type is null || said == type))
            {
                return frame;
            }
        }

        throw new InvalidOperationException($"No chat frame{(type is null ? "" : $" of type {type}")} in 90.");
    }

    private static Task SendC5Async(WebSocket socket, string json) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text, endOfMessage: true, Ct);

    /// <summary>The next text frame — or, with <paramref name="code"/>, the next of that code, the frames before it skipped (a few at most).</summary>
    private static async Task<JsonObject> ReceiveC5Async(WebSocket socket, int? code = null)
    {
        var buffer = new byte[64 * 1024];
        for (var seen = 0; seen < 20; seen++)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            var received = await socket.ReceiveAsync(buffer, timeout.Token);
            Assert.Equal(WebSocketMessageType.Text, received.MessageType);
            Assert.True(received.EndOfMessage);
            var frame = JsonNode.Parse(buffer.AsSpan(0, received.Count))!.AsObject();
            if (code is null || frame["code"]!.GetValue<int>() == code)
            {
                return frame;
            }
        }

        throw new InvalidOperationException($"No frame of code {code} in 20.");
    }

    /// <summary>The close the host sends, the text frames before it skipped.</summary>
    private static async Task<(WebSocketCloseStatus?, string?)> ReceiveC5CloseAsync(WebSocket socket)
    {
        var buffer = new byte[64 * 1024];
        for (var seen = 0; seen < 40; seen++)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            var received = await socket.ReceiveAsync(buffer, timeout.Token);
            if (received.MessageType == WebSocketMessageType.Close)
            {
                return (received.CloseStatus, received.CloseStatusDescription);
            }
        }

        throw new InvalidOperationException("No close in 40 frames.");
    }

    /// <summary>
    /// This test's C5 game, on Bầu Cua's table: its seat tells a change as <c>{code:101, version}</c>, a heartbeat as <c>{code:99,
    /// version}</c>, answers a command with <c>{code: 1000 + code, player, command}</c>, and throws on <see cref="Fails"/>; its pages
    /// are held to <paramref name="budget"/> (live-core-13), the default when none.
    /// </summary>
    private sealed class EchoGame(C5MessageBudget? budget = null) : IC5LiveGame
    {
        public const short Id = 323;

        public const string Wire = "bc_77784";

        /// <summary>The code this game's seat throws on.</summary>
        public const int Fails = 666;

        public short GameId => Id;

        public string WireGameId => Wire;

        public IC5LiveSeat Seat(C5LiveSocket socket) => new EchoSeat(socket);

        public C5MessageBudget MessageBudget => budget ?? C5MessageBudget.Default;

        private sealed class EchoSeat(C5LiveSocket socket) : IC5LiveSeat
        {
            public Task TellAsync(LiveTableView view, bool heartbeat, CancellationToken stop)
            {
                socket.Send(new JsonObject { ["code"] = heartbeat ? 99 : 101, ["version"] = view.Version });
                return Task.CompletedTask;
            }

            public Task HandleAsync(int code, JsonObject command, CancellationToken stop)
            {
                if (code == Fails)
                {
                    throw new InvalidOperationException("This test's seat fails on its code.");
                }

                socket.Send(new JsonObject { ["code"] = 1000 + code, ["player"] = socket.PlayerId, ["command"] = command.DeepClone() });
                return Task.CompletedTask;
            }
        }
    }
}
