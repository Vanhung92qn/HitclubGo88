using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Identity;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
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

    /// <summary>The host with this test's game on Bầu Cua's table and its rules: on real time, the tables' sweep and the heartbeat both.</summary>
    private Task<GameHostOverDatabase> C5HostAsync() => HostAsync(services: services =>
    {
        // Not the lane's real game on that table, if its line is in the catalog: two games of one wire id stop the host.
        services.WithoutTheLanesGames();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<ILiveRulesCatalog>(new LiveWorld.TestCatalog(new LiveWorld.TestRules(0, EchoGame.Id)));
        services.AddSingleton<IC5LiveGame>(new EchoGame());
    });

    /// <summary>An agent ticket of the player's login, as get-token gives one (LiveEndpoints).</summary>
    private static async Task<string> TicketOfAsync(GameHostOverDatabase host, SignedIn player)
    {
        var session = await host.Identity.AuthenticateAccessTokenAsync(player.Tokens.AccessToken, Ct);
        return (await new LiveAgentTickets(host.Db.App, TimeProvider.System).IssueAsync(session!.LoginId, Ct))!;
    }

    private static async Task<WebSocket> ConnectC5Async(GameHostOverDatabase host, string query) =>
        await host.Server.CreateWebSocketClient().ConnectAsync(new Uri(host.Server.BaseAddress, C5LiveHosting.SocketPath + query), Ct);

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
    /// version}</c>, answers a command with <c>{code: 1000 + code, player, command}</c>, and throws on <see cref="Fails"/>.
    /// </summary>
    private sealed class EchoGame : IC5LiveGame
    {
        public const short Id = 323;

        public const string Wire = "bc_77784";

        /// <summary>The code this game's seat throws on.</summary>
        public const int Fails = 666;

        public short GameId => Id;

        public string WireGameId => Wire;

        public IC5LiveSeat Seat(C5LiveSocket socket) => new EchoSeat(socket);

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
