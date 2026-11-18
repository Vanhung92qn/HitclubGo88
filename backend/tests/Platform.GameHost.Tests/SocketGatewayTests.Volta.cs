using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.Live.Shell;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Volta;

namespace Platform.GameHost.Tests;

/// <summary>
/// Volta 313 on the real game host and a real database, end to end (docs/THIET-KE-VOLTA.md §B.5.6; wire: docs/HOP-DONG-VOLTA.md §3–§5): the
/// feed's rows (as the worker writes them) open the match; the core's driver lays our round on it; the page's REST and its match socket
/// tell it, with the exact fields it reads; a bet goes through the live money's desk and is told after its COMMIT; the result settles it at
/// 1.98 and every view says so. And a ticket that stands for nobody is refused; a silent feed puts the game in maintenance.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const short Volta = 313;

    [Fact]
    public async Task A_volta_page_is_told_the_match_bets_on_it_through_the_live_money_and_is_paid_on_its_golden_goal()
    {
        await using var host = await HostAsync(services: services => services.AddSingleton(TimeProvider.System));
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(Volta, open: true, "the tests", "open for the tests", Ct));
        var player = await host.SignUpAsync("volta0001", "voltashow1");
        var ticket = await TicketOfAsync(host, player);
        var desk = host.Server.Services.GetRequiredService<ILiveBetDesk>();

        // The feed's writes (the worker's): the player page, the match, the mirror's round closing at its start — 14 s from now.
        var store = new VoltaMatchStore(host.Db.App);
        var mirror = new LiveRoundStore(host.Db.App);
        var start = new DateTimeOffset(await host.Db.ScalarAsync<DateTime>("SELECT date_trunc('second', clock_timestamp() + interval '14 seconds')"), TimeSpan.Zero);
        const long match = 9_000_000_000_313_001;
        await store.RecordFrameAsync(Volta, "https://player.example", Ct);
        await store.RecordMatchAsync(VoltaMatchSighting.Of(Volta, match, "Portugal", "England", start, null, "https://logo.example/h.png",
            "https://logo.example/a.png", null, "6ad3c6baccc2cd9c4bdf6206cd7c918c", null, null)!, Ct);
        await mirror.OpenAsync(Volta, match, DateTimeOffset.UtcNow, start, null, false, "Portugal – England", Ct);
        await EventuallyAsync(() => desk.TableOf(Volta)?.Table.Round is { Status: LiveBetRoundStatus.Open, SessionId: match });

        using var http = host.Server.CreateClient();
        http.DefaultRequestHeaders.Add("token", ticket);
        await EventuallyAsync(async () => (await http.GetStringAsync("/volta/volta", Ct)).Contains(match.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal));

        // The setting points the page at this host; the sbConfig has its maps.
        var setting = JsonNode.Parse(await http.GetStringAsync("/volta/setting?agentId=32", Ct))!;
        Assert.Equal("https://localhost/volta", setting["domains"]!["expose"]!.GetValue<string>());
        Assert.Equal("wss://localhost/ws/volta", setting["domains"]!["socket"]!.GetValue<string>());
        Assert.Equal("https://localhost/volta/player", setting["domains"]!["urlVideoJS"]!.GetValue<string>());
        Assert.NotNull(JsonNode.Parse(await http.GetStringAsync("/volta/sbconfig", Ct))!["team"]);

        // The list: the league 2008, the match with its one market at 1.98.
        var listed = JsonNode.Parse(await http.GetStringAsync($"/volta/volta?agentId=32&token={ticket}&days=1&isLive=true", Ct))!.AsArray();
        var shown = listed[0]!["2"]![0]!;
        Assert.Equal(match, shown["8"]!.GetValue<long>());
        Assert.Equal($"1.98*{match}h 1.98*{match}a", shown["7"]!["16"]![0]!.GetValue<string>());

        // A bet on Away, through the desk: a ticket, "Active", 1.98 of it to win.
        var taken = await PlaceVoltaBetAsync(http, $"{match}a", 50_000);
        var ticketId = taken["ticketId"]!.GetValue<string>();
        Assert.Equal("Active", taken["status"]!.GetValue<string>());
        Assert.Equal(99_000, taken["selections"]![0]!["winnings"]!.GetValue<long>());
        // Home in the same match, another match, a stake of nothing: refused, no ticket ("Đặt cược thất bại!").
        Assert.Null((await PlaceVoltaBetAsync(http, $"{match}h", 1_000))["ticketId"]);
        Assert.Null((await PlaceVoltaBetAsync(http, $"{match + 1}a", 1_000))["ticketId"]);
        Assert.Null((await PlaceVoltaBetAsync(http, $"{match}a", 0))["ticketId"]);
        // A stake written as a string: refused like any bet that is not one — 200, no ticket (a 500 would re-log the page in).
        using (var asText = await http.PostAsJsonAsync("/volta/volta/place-bet", new { displayOdds = "1.98", selectionId = $"{match}a", stake = "1000" }, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, asText.StatusCode);
            Assert.Null(JsonNode.Parse(await asText.Content.ReadAsStringAsync(Ct))!["ticketId"]);
        }

        Assert.Equal("Active", await http.GetStringAsync($"/volta/bet/getStatusByTicketId?ticketId={ticketId}&token={ticket}", Ct));
        var stakes = Twice(await http.GetStringAsync($"/volta/volta/statistics/player?eventId={match}", Ct));
        Assert.Equal((match, 0L, 50_000L), (stakes[1].GetInt64(), stakes[3].GetInt64(), stakes[4].GetInt64()));
        var before = Twice(await http.GetStringAsync($"/volta/volta/statistics/2008/{match}", Ct));
        Assert.Equal("6ad3c6baccc2cd9c4bdf6206cd7c918c", before.GetProperty("h").GetString());
        Assert.Equal("", before.GetProperty("r").GetString());
        var user = JsonNode.Parse(await http.GetStringAsync($"/volta/user/getUserByToken?token={ticket}", Ct))!;
        Assert.Equal(Grant - 50_000, user["balance"]!.GetValue<long>());
        Assert.Equal("voltashow1", user["cust_login"]!.GetValue<string>());

        // The match socket: the match with our money on Away (the core's table is read every 500 ms: a frame or two later at most), a ping
        // answered with its pong.
        using var page = await host.Server.CreateWebSocketClient().ConnectAsync(new Uri(host.Server.BaseAddress, $"/ws/volta?token={ticket}"), Ct);
        var told = await ReceiveVoltaMatchAsync(page, frame => frame.GetProperty("24").GetProperty("1").GetInt64() > 0);
        Assert.Equal((50_000L, 1), (told.GetProperty("24").GetProperty("1").GetInt64(), told.GetProperty("24").GetProperty("3").GetInt32()));
        Assert.False(told.TryGetProperty("25", out _));
        await page.SendAsync(Encoding.UTF8.GetBytes("ping_1"), WebSocketMessageType.Text, true, Ct);
        await ReceiveVoltaTextAsync(page, text => text == """{"pong":1}""");

        // The clip goes on to the provider's own player page, asked as the page asks it (urlVideoJS + "/?link=…", r004/VoltaHttpManager.ts
        // getWebviewLink; "&sound=on", "&skip=" after it, r006/VoltaPopup.ts:437-440); the ranking answers "Success".
        using (var redirect = await host.CreateClient(new() { AllowAutoRedirect = false }).GetAsync("/volta/player/?link=x&sound=on&skip=3", Ct))
        {
            Assert.Equal(HttpStatusCode.Redirect, redirect.StatusCode);
            Assert.Equal("https://player.example/?link=x&sound=on&skip=3", redirect.Headers.Location!.ToString());
        }

        Assert.Equal("Success", JsonNode.Parse(await http.GetStringAsync("/volta/ranking?size=10", Ct))!["message"]!.GetValue<string>());

        // The match starts: our round closes; the feed writes the provider's result and the match's finish and code; the core settles.
        await EventuallyAsync(() => desk.TableOf(Volta)?.Table.Round is { Status: LiveBetRoundStatus.Closed, SessionId: match }, seconds: 30);
        await store.RecordMatchAsync(VoltaMatchSighting.Of(Volta, match, "Portugal", "England", start, start.AddSeconds(40), null, null,
            "https://clip.example/1.m3u8", null, "Iq_{0,1}_zq", null)!, Ct);
        await mirror.SettleAsync(Volta, match, "Portugal\tEngland\t0\t1", null, null, null, false, DateTimeOffset.UtcNow, Ct);
        await EventuallyAsync(() => desk.TableOf(Volta)?.Table.Round is { Status: LiveBetRoundStatus.Settled, SessionId: match }, seconds: 30);

        Assert.Equal(Grant - 50_000 + 99_000, JsonNode.Parse(await http.GetStringAsync($"/volta/user/getBalanceUser?token={ticket}", Ct))!["balance"]!.GetValue<long>());
        var decided = await ReceiveVoltaMatchAsync(page, frame => frame.TryGetProperty("25", out _));
        Assert.Equal(2, decided.GetProperty("25").GetInt32());
        Assert.Equal(JsonValueKind.String, decided.GetProperty("28").ValueKind);
        await EventuallyAsync(async () => Twice(await http.GetStringAsync($"/volta/volta/statistics/2008/{match}", Ct)).GetProperty("r").GetString() == "Iq_{0,1}_zq");
        Assert.Equal("https://clip.example/1.m3u8", JsonNode.Parse(await http.GetStringAsync($"/volta/streaming/get-live-link/{match}/?brand=sun", Ct))!["h5Link"]!.GetValue<string>());

        var history = Twice(await http.GetStringAsync("/volta/volta/history?fromDate=x&timezoneOffset=-420&matchType=4&size=20", Ct)).GetProperty("1")[0];
        Assert.Equal(("Portugal", "England", "England"), (history[2].GetString(), history[3].GetString(), history[11].GetString()));
        Assert.Equal(["A"], Twice(await http.GetStringAsync("/volta/volta/statistics", Ct))[0].EnumerateArray().Select(letter => letter.GetString()));
        var bets = JsonNode.Parse(await http.GetStringAsync("/volta/volta/bet/groupReporting?&check-total=true&index=0&size=50&status=Settled&status=Active", Ct))!["1"]!.AsArray();
        var row = Assert.Single(bets)!;
        Assert.Equal(("Portugal vs England", "Away", "0:1", 99_000L), (row[4]!.GetValue<string>(), row[5]!.GetValue<string>(), row[14]!.GetValue<string>(), row[13]!.GetValue<long>()));
    }

    [Fact]
    public async Task A_volta_ticket_that_stands_for_nobody_is_refused_and_a_silent_feed_puts_the_game_in_maintenance()
    {
        await using var host = await HostAsync(services: services => services.AddSingleton(TimeProvider.System));
        using var http = host.Server.CreateClient();

        // No feed frame yet: the setting is the maintenance the page reads (418, its one error) — and goes back to the lobby.
        using (var silent = await http.GetAsync("/volta/setting?agentId=32", Ct))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, silent.StatusCode);
            Assert.Equal(418, JsonNode.Parse(await silent.Content.ReadAsStringAsync(Ct))!["errorCode"]!.GetValue<int>());
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/volta/user/getUserByToken?token=junk", Ct)).StatusCode);
        using var noTicket = new HttpRequestMessage(HttpMethod.Post, "/volta/volta/place-bet") { Content = JsonContent.Create(new { selectionId = "1a", stake = 1000 }) };
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.SendAsync(noTicket, Ct)).StatusCode);
        await Assert.ThrowsAnyAsync<Exception>(() =>
            host.Server.CreateWebSocketClient().ConnectAsync(new Uri(host.Server.BaseAddress, "/ws/volta?token=junk"), Ct));

        // A frame: the game is served.
        await new VoltaMatchStore(host.Db.App).RecordFrameAsync(Volta, "https://player.example", Ct);
        await EventuallyAsync(async () => (await http.GetAsync("/volta/setting?agentId=32", Ct)).StatusCode == HttpStatusCode.OK);
    }

    private static async Task<JsonObject> PlaceVoltaBetAsync(HttpClient http, string selection, long stake)
    {
        using var response = await http.PostAsJsonAsync(
            "/volta/volta/place-bet", new { displayOdds = "1.98", selectionId = selection, stake, winnings = stake * 198 / 100 }, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!.AsObject();
    }

    /// <summary>A body the page parses twice, parsed twice.</summary>
    private static JsonElement Twice(string body)
    {
        using var outer = JsonDocument.Parse(body);
        return JsonDocument.Parse(outer.RootElement.GetString()!).RootElement.Clone();
    }

    /// <summary>The next <c>current</c> frame's match that <paramref name="wanted"/> says yes to (pongs and other frames skipped).</summary>
    private static async Task<JsonElement> ReceiveVoltaMatchAsync(WebSocket socket, Func<JsonElement, bool>? wanted = null)
    {
        JsonElement found = default;
        await ReceiveVoltaTextAsync(socket, text =>
        {
            using var frame = JsonDocument.Parse(text);
            if (!frame.RootElement.TryGetProperty("t", out var t) || t.GetString() != "current")
            {
                return false;
            }

            using var leagues = JsonDocument.Parse(frame.RootElement.GetProperty("d").GetString()!);
            var matches = leagues.RootElement[0].GetProperty("2");
            if (matches.GetArrayLength() == 0 || (wanted is not null && !wanted(matches[0])))
            {
                return false;
            }

            found = matches[0].Clone();
            return true;
        });
        return found;
    }

    /// <summary>Reads text frames until one <paramref name="wanted"/> says yes to, within 30 s.</summary>
    private static async Task ReceiveVoltaTextAsync(WebSocket socket, Func<string, bool> wanted)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        var buffer = new byte[64 * 1024];
        while (true)
        {
            var length = 0;
            ValueWebSocketReceiveResult received;
            do
            {
                received = await socket.ReceiveAsync(buffer.AsMemory(length), limit.Token);
                length += received.Count;
            }
            while (!received.EndOfMessage);

            Assert.Equal(WebSocketMessageType.Text, received.MessageType);
            if (wanted(Encoding.UTF8.GetString(buffer, 0, length)))
            {
                return;
            }
        }
    }

    private static Task EventuallyAsync(Func<bool> condition, int seconds = 15) => EventuallyAsync(() => Task.FromResult(condition()), seconds);

    private static async Task EventuallyAsync(Func<Task<bool>> condition, int seconds = 15)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < until, "The condition did not come true in time.");
            await Task.Delay(100, Ct);
        }
    }
}
