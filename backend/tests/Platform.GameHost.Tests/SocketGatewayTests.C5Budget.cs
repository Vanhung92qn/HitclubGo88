using System.Diagnostics;
using System.Net.WebSockets;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.Live.C5;
using Platform.GameHost.Games.Live.Shell;

namespace Platform.GameHost.Tests;

/// <summary>
/// A C5 page's message budget (live-core-13): past it the socket's reading waits — the page's commands all arrive, in order, the socket
/// open; a game's own budget is the one its pages are held to; a page that floods slows only itself; a budget no page could be served
/// under stops the host at startup.
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task A_c5_page_past_its_budget_is_held_back_never_closed_and_all_its_commands_arrive_in_order()
    {
        await using var host = await C5HostAsync(budget: new C5MessageBudget(2, TimeSpan.FromMilliseconds(100)));
        var player = await host.SignUpAsync("c5flood01", "c5flood1");
        using var page = await ConnectC5Async(host, $"?gameId={EchoGame.Wire}&token={await TicketOfAsync(host, player)}&tableId=77784");
        await ReceiveC5Async(page, code: 101);

        var started = Stopwatch.GetTimestamp();
        for (var n = 0; n < 30; n++)
        {
            await SendC5Async(page, $$"""{"code":200,"n":{{n}}}""");
        }

        for (var n = 0; n < 30; n++)
        {
            Assert.Equal(n, (await ReceiveC5Async(page, code: 1200))["command"]!["n"]!.GetValue<int>());
        }

        // Held back, not let through: 28 past the burst at one each 100 ms. And the socket stays open, served.
        Assert.True(Stopwatch.GetElapsedTime(started) >= TimeSpan.FromMilliseconds(2_500), $"Not held back: {Stopwatch.GetElapsedTime(started)}.");
        Assert.Equal(WebSocketState.Open, page.State);
        await SendC5Async(page, """{"code":200,"n":30}""");
        Assert.Equal(30, (await ReceiveC5Async(page, code: 1200))["command"]!["n"]!.GetValue<int>());
    }

    [Fact]
    public async Task A_c5_games_own_budget_is_the_one_its_pages_are_held_to_and_an_unsound_one_stops_the_host()
    {
        await using var host = await C5HostAsync(budget: new C5MessageBudget(40, TimeSpan.FromHours(1)));
        var player = await host.SignUpAsync("c5budget01", "c5budget1");

        // A budget no page could be served under: refused where the host builds its games, at startup.
        var tables = host.Services.GetRequiredService<LiveTables>();
        foreach (var unsound in new[] { new C5MessageBudget(0, TimeSpan.FromMilliseconds(250)), new C5MessageBudget(20, TimeSpan.Zero) })
        {
            var refused = Assert.Throws<InvalidOperationException>(() => C5LiveHosting.Games([new EchoGame(unsound)], tables));
            Assert.Contains("message budget", refused.Message, StringComparison.Ordinal);
        }

        using var page = await ConnectC5Async(host, $"?gameId={EchoGame.Wire}&token={await TicketOfAsync(host, player)}&tableId=77784");
        await ReceiveC5Async(page, code: 101);
        var started = Stopwatch.GetTimestamp();
        for (var n = 0; n < 41; n++)
        {
            await SendC5Async(page, $$"""{"code":200,"n":{{n}}}""");
        }

        // The game's 40 at once — the default (20, then one each 250 ms) would take five seconds over them —, and the 41st waits for
        // the hour that earns it.
        for (var n = 0; n < 40; n++)
        {
            Assert.Equal(n, (await ReceiveC5Async(page, code: 1200))["command"]!["n"]!.GetValue<int>());
        }

        Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(3), $"Not the game's budget: {Stopwatch.GetElapsedTime(started)}.");
        Assert.False(await AnyOfCodeWithinAsync(page, 1200, TimeSpan.FromSeconds(1.5)));
    }

    [Fact]
    public async Task A_c5_page_that_floods_slows_only_itself_and_another_on_the_host_is_served_at_once()
    {
        await using var host = await C5HostAsync(budget: new C5MessageBudget(2, TimeSpan.FromHours(1)));
        var flooder = await host.SignUpAsync("c5flood02", "c5flood2");
        var calm = await host.SignUpAsync("c5calm01", "c5calm1");
        using var flooding = await ConnectC5Async(host, $"?gameId={EchoGame.Wire}&token={await TicketOfAsync(host, flooder)}&tableId=77784");
        using var other = await ConnectC5Async(host, $"?gameId={EchoGame.Wire}&token={await TicketOfAsync(host, calm)}&tableId=77784");
        await ReceiveC5Async(flooding, code: 101);
        await ReceiveC5Async(other, code: 101);

        for (var n = 0; n < 50; n++)
        {
            await SendC5Async(flooding, $$"""{"code":200,"n":{{n}}}""");
        }

        Assert.Equal(0, (await ReceiveC5Async(flooding, code: 1200))["command"]!["n"]!.GetValue<int>());
        Assert.Equal(1, (await ReceiveC5Async(flooding, code: 1200))["command"]!["n"]!.GetValue<int>());

        // The other page's budget is its own: served at once while the flood waits for its hour.
        var started = Stopwatch.GetTimestamp();
        await SendC5Async(other, """{"code":200,"n":0}""");
        await SendC5Async(other, """{"code":200,"n":1}""");
        Assert.Equal(0, (await ReceiveC5Async(other, code: 1200))["command"]!["n"]!.GetValue<int>());
        Assert.Equal(1, (await ReceiveC5Async(other, code: 1200))["command"]!["n"]!.GetValue<int>());
        Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(2), $"Held by the flood: {Stopwatch.GetElapsedTime(started)}.");
        Assert.Equal(WebSocketState.Open, flooding.State);
    }

    /// <summary>Whether a frame of <paramref name="code"/> comes within <paramref name="within"/> (the socket is aborted when none does: the test's last look).</summary>
    private static async Task<bool> AnyOfCodeWithinAsync(WebSocket socket, int code, TimeSpan within)
    {
        var buffer = new byte[64 * 1024];
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        deadline.CancelAfter(within);
        try
        {
            while (true)
            {
                var received = await socket.ReceiveAsync(buffer, deadline.Token);
                if (received.MessageType == WebSocketMessageType.Text
                    && JsonNode.Parse(buffer.AsSpan(0, received.Count))!["code"]!.GetValue<int>() == code)
                {
                    return true;
                }
            }
        }
        catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
        {
            return false;
        }
    }
}
