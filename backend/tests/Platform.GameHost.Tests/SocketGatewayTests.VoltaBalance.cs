using System.Globalization;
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
/// Volta S 325 on the real game host and a real database, end to end (docs/THIET-KE-VOLTA.md §B.5.7; wire: docs/HOP-DONG-VOLTA.md §6–§9): the
/// feed's rows (as the worker writes them) open the match; the core's driver lays our round on it; the page's REST and its home socket tell it
/// with the exact fields it reads — type 1 "Active" while our round takes bets, the provider's jackpot in type 4 —; bets go through the live
/// money's desk on the bet socket and over HTTP, each answered after its COMMIT; the result settles them at 1.96: "Settled" with the winner,
/// the strip in type 3, the player's own payout in type 99, and every view says so. And a ticket that stands for nobody is refused; a silent
/// feed puts the game in maintenance — the settings' 418 and the bet socket's.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const short VoltaS = 325;

    private const string VoltaSHeadToHead = """{"1":"Bayern Munchen","2":"Chelsea","3":"","4":"","5":["W","W","L"],"6":["L","W","L"]}""";

    [Fact]
    public async Task A_volta_s_page_is_told_the_match_bets_on_its_bet_socket_and_over_http_and_is_paid_with_its_own_payout()
    {
        await using var host = await HostAsync(services: services => services.AddSingleton(TimeProvider.System));
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(VoltaS, open: true, "the tests", "open for the tests", Ct));
        var player = await host.SignUpAsync("voltas001", "voltasshow1");
        var ticket = await TicketOfAsync(host, player);
        var desk = host.Server.Services.GetRequiredService<ILiveBetDesk>();

        // The feed's writes (the worker's): the player page, the provider's jackpot, the match, the mirror's round closing at its start.
        var store = new VoltaMatchStore(host.Db.App);
        var mirror = new LiveRoundStore(host.Db.App);
        var start = new DateTimeOffset(await host.Db.ScalarAsync<DateTime>("SELECT date_trunc('second', clock_timestamp() + interval '16 seconds')"), TimeSpan.Zero);
        const long match = 9_000_000_000_325_001;
        await store.RecordFrameAsync(VoltaS, "https://player.example", Ct);
        await store.RecordJackpotAsync(VoltaS, 649_397_790, "5,2,5,3,2", false, Ct);
        await store.RecordMatchAsync(VoltaMatchSighting.Of(VoltaS, match, "Bayern Munchen", "Chelsea", start, null, null, null, null, null, null, VoltaSHeadToHead)!, Ct);
        await mirror.OpenAsync(VoltaS, match, DateTimeOffset.UtcNow, start, null, false, "Bayern Munchen – Chelsea", Ct);
        await EventuallyAsync(() => desk.TableOf(VoltaS)?.Table.Round is { Status: LiveBetRoundStatus.Open, SessionId: match });

        using var http = host.Server.CreateClient();
        http.DefaultRequestHeaders.Add("token", ticket);
        await EventuallyAsync(async () => (await http.GetStringAsync("/volta-s/events", Ct)).Contains(match.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal));

        // The settings point the page at this host's two sockets; a side may reach exactly 50 000 000.
        var settings = JsonNode.Parse(await http.GetStringAsync("/volta-s/agents/123/settings", Ct))!;
        Assert.Equal("wss://localhost/ws/volta-s", settings["4"]![0]!.GetValue<string>());
        Assert.Equal("wss://localhost/ws/volta-s-bet", settings["7"]!.GetValue<string>());
        Assert.Equal(50_001_000, settings["6"]!.GetValue<long>());

        // The user, both ways the page asks it: the balance in thousands, three decimals; the player's id for the home socket's URL.
        foreach (var path in new[] { $"/volta-s/user/?token={ticket}", $"/volta-s/user?token={ticket}", "/volta-s/user/balance" })
        {
            var user = JsonNode.Parse(await http.GetStringAsync(path, Ct))!;
            Assert.Equal(("voltasshow1", "10000.000", player.PlayerId.ToString(CultureInfo.InvariantCulture)),
                (user["1"]!.GetValue<string>(), user["3"]!.GetValue<string>(), user["5"]!.GetValue<string>()));
        }

        var events = JsonNode.Parse(await http.GetStringAsync("/volta-s/events", Ct))!.AsArray();
        Assert.Equal((match, "Active", "Bayern Munchen"), (events[0]![8]!.GetValue<long>(), events[0]![34]!.GetValue<string>(), events[0]![35]!["1"]!.GetValue<string>()));
        Assert.Equal(649_397_790, JsonNode.Parse(await http.GetStringAsync("/volta-s/jackpot?gameId=3", Ct))!["2"]!.GetValue<long>());

        // The home socket: type 1 "Active", the provider's jackpot in type 4.
        using var home = await host.Server.CreateWebSocketClient().ConnectAsync(
            new Uri(host.Server.BaseAddress, $"/ws/volta-s/?token={ticket}&playerId={player.PlayerId}"), Ct);
        var active = await ReceiveVoltaSAsync(home, 1, frame => frame[0][34].GetString() == "Active");
        Assert.Equal((match, false), (active[0][8].GetInt64(), active[0][1].GetBoolean()));
        var jackpot = await ReceiveVoltaSAsync(home, 4);
        Assert.Equal([5, 2, 5, 3, 2], jackpot.GetProperty("4").EnumerateArray().Select(slot => slot.GetInt32()));

        // The bet socket, as the page first opens it: a ping answered cmd 0; 50 000 on Away taken at 1.96; Home on the same match and a
        // bet on another match declined.
        using var bets = await host.Server.CreateWebSocketClient().ConnectAsync(
            new Uri(host.Server.BaseAddress, $"/ws/volta-s-bet/?token={ticket}&playerId={player.PlayerId}"), Ct);
        await SendVoltaTextAsync(bets, """{"cmd":0,"d":{"n":1}}""");
        await ReceiveVoltaTextAsync(bets, text => JsonNode.Parse(text)!["cmd"]!.GetValue<int>() == 0);
        var taken = await VoltaSBetAsync(bets, "a", 50_000, match, ticket);
        Assert.Equal((200, "a", "Active", 50_000L, 98_000L), (taken["c"]!.GetValue<int>(), taken["d"]!["outcome"]!.GetValue<string>(),
            taken["d"]!["status"]!.GetValue<string>(), taken["d"]!["stake"]!.GetValue<long>(), taken["d"]!["winning"]!.GetValue<long>()));
        Assert.Equal("Declined", (await VoltaSBetAsync(bets, "h", 1_000, match, ticket))["d"]!["status"]!.GetValue<string>());
        Assert.Equal("Declined", (await VoltaSBetAsync(bets, "a", 1_000, match + 1, ticket))["d"]!["status"]!.GetValue<string>());

        // Over HTTP, the page's way when its bet socket is not open: 1 000 more on Away.
        using (var overHttp = await http.PostAsJsonAsync("/volta-s/volta-balance-bet", new { stake = 1_000, selection = "Away", sessionId = match }, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, overHttp.StatusCode);
            var body = JsonNode.Parse(await overHttp.Content.ReadAsStringAsync(Ct))!;
            Assert.Equal(("Active", 1_000L, 1_960L), (body["status"]!.GetValue<string>(), body["stake"]!.GetValue<long>(), body["winning"]!.GetValue<long>()));
        }

        var stakes = JsonNode.Parse(await http.GetStringAsync("/volta-s/statistics/player", Ct))!.AsArray()[0]!;
        Assert.Equal((0L, 51_000L, 99_960L), (stakes["homeStake"]!.GetValue<long>(), stakes["awayStake"]!.GetValue<long>(), stakes["awayWinning"]!.GetValue<long>()));
        var told = await ReceiveVoltaSAsync(home, 1, frame => frame[0][24][1].GetInt64() == 51_000);
        Assert.Equal((51_000L, 1), (told[0][24][1].GetInt64(), told[0][24][3].GetInt32()));
        Assert.Equal("9949.000", JsonNode.Parse(await http.GetStringAsync("/volta-s/user/balance", Ct))!["3"]!.GetValue<string>());

        // The clip goes on to the provider's own player page; the ranking answers "Success".
        using (var redirect = await host.CreateClient(new() { AllowAutoRedirect = false }).GetAsync("/volta-s/player/?link=x&skip=3", Ct))
        {
            Assert.Equal(HttpStatusCode.Redirect, redirect.StatusCode);
            Assert.Equal("https://player.example/?link=x&skip=3", redirect.Headers.Location!.ToString());
        }

        Assert.Equal("Success", JsonNode.Parse(await http.GetStringAsync("/volta-s/ranking?gameId=325", Ct))!["message"]!.GetValue<string>());

        // Our round closes: the page is told "Finished". The feed writes the result; the core settles.
        await EventuallyAsync(() => desk.TableOf(VoltaS)?.Table.Round is { Status: LiveBetRoundStatus.Closed, SessionId: match }, seconds: 30);
        await ReceiveVoltaSAsync(home, 1, frame => frame[0][34].GetString() == "Finished");
        await mirror.SettleAsync(VoltaS, match, "Bayern Munchen\tChelsea\t0\t1", null, null, null, false, DateTimeOffset.UtcNow, Ct);
        await EventuallyAsync(() => desk.TableOf(VoltaS)?.Table.Round is { Status: LiveBetRoundStatus.Settled, SessionId: match }, seconds: 30);

        // "Settled" with the winner; the strip (it may come first: the result reaches the mirror before the core settles); the player's own
        // payout: 51 000 at 1.96 — each once.
        JsonElement? settled = null, payout = null, strip = null;
        await ReceiveVoltaTextAsync(home, text =>
        {
            using var frame = JsonDocument.Parse(text);
            if (frame.RootElement.ValueKind == JsonValueKind.Object && frame.RootElement.TryGetProperty("1", out var kind))
            {
                var payload = frame.RootElement.GetProperty("3").Clone();
                switch (kind.GetInt32())
                {
                    case 1 when payload[0][34].GetString() == "Settled":
                        Assert.Null(settled);
                        settled = payload;
                        break;
                    case 99:
                        Assert.Null(payout);
                        payout = payload;
                        break;
                    case 3:
                        strip = payload;
                        break;
                }
            }

            return settled is not null && payout is not null && strip is not null;
        });
        Assert.Equal(2, settled!.Value[0][25].GetInt32());
        Assert.Equal((99_960L, match), (payout!.Value.GetProperty("0").GetInt64(), payout.Value.GetProperty("2").GetInt64()));
        Assert.Equal("A", strip!.Value.GetProperty("winTeams")[0].GetString());

        Assert.Equal(((Grant - 51_000 + 99_960) / 1000m).ToString("0.000", CultureInfo.InvariantCulture),
            JsonNode.Parse(await http.GetStringAsync("/volta-s/user/balance", Ct))!["3"]!.GetValue<string>());
        var history = JsonNode.Parse(await http.GetStringAsync("/volta-s/user/bet-history?page=0&size=15", Ct))!;
        var row = Assert.Single(history["5"]!.AsArray())!;
        Assert.Equal((match, "Won", "Away", 99_960L, 2), (row["1"]!.GetValue<long>(), row["13"]!.GetValue<string>(), row["8"]!.GetValue<string>(),
            row["12"]!.GetValue<long>(), row["7"]!.GetValue<int>()));
        Assert.Equal("A", JsonNode.Parse(await http.GetStringAsync("/volta-s/statistics", Ct))!["winTeams"]![0]!.GetValue<string>());
        Assert.Equal("""{"1":[]}""", await http.GetStringAsync("/volta-s/jackpot/history?page=0&size=4&gameId=3", Ct));
        Assert.Equal("""{"3":[]}""", await http.GetStringAsync("/volta-s/jackpot/history/1/player?page=0&size=25&gameId=3", Ct));
    }

    [Fact]
    public async Task A_volta_s_ticket_that_stands_for_nobody_is_refused_and_a_silent_feed_puts_the_game_in_maintenance()
    {
        await using var host = await HostAsync(services: services => services.AddSingleton(TimeProvider.System));
        var player = await host.SignUpAsync("voltas002", "voltasshow2");
        var ticket = await TicketOfAsync(host, player);
        using var http = host.Server.CreateClient();

        // No feed frame yet: the settings are the maintenance the page reads (418) — and its bet socket says so too.
        using (var silent = await http.GetAsync("/volta-s/agents/123/settings", Ct))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, silent.StatusCode);
            Assert.Equal(418, JsonNode.Parse(await silent.Content.ReadAsStringAsync(Ct))!["errorCode"]!.GetValue<int>());
        }

        using (var bets = await host.Server.CreateWebSocketClient().ConnectAsync(new Uri(host.Server.BaseAddress, $"/ws/volta-s-bet?token={ticket}"), Ct))
        {
            Assert.Equal(418, (await VoltaSBetAsync(bets, "h", 1_000, 1, ticket))["c"]!.GetValue<int>());
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync("/volta-s/user/?token=junk", Ct)).StatusCode);
        await Assert.ThrowsAnyAsync<Exception>(() =>
            host.Server.CreateWebSocketClient().ConnectAsync(new Uri(host.Server.BaseAddress, "/ws/volta-s/?token=junk&playerId=1"), Ct));
        await Assert.ThrowsAnyAsync<Exception>(() =>
            host.Server.CreateWebSocketClient().ConnectAsync(new Uri(host.Server.BaseAddress, "/ws/volta-s-bet?token=junk"), Ct));

        // A frame: the game is served.
        await new VoltaMatchStore(host.Db.App).RecordFrameAsync(VoltaS, "https://player.example", Ct);
        await EventuallyAsync(async () => (await http.GetAsync("/volta-s/agents/123/settings", Ct)).StatusCode == HttpStatusCode.OK);
    }

    /// <summary>A bet on the 325 bet socket, as the page sends it; its answer (the next frame with <c>cmd 1</c>).</summary>
    private static async Task<JsonNode> VoltaSBetAsync(WebSocket socket, string side, long amount, long eventId, string ticket)
    {
        await SendVoltaTextAsync(socket, new JsonObject
        {
            ["cmd"] = 1,
            ["d"] = new JsonObject { ["o"] = side, ["a"] = amount, ["t"] = ticket, ["m"] = eventId },
        }.ToJsonString());
        JsonNode? answer = null;
        await ReceiveVoltaTextAsync(socket, text =>
        {
            var frame = JsonNode.Parse(text)!;
            if (frame["cmd"]?.GetValue<int>() != 1)
            {
                return false;
            }

            answer = frame;
            return true;
        });
        return answer!;
    }

    /// <summary>The next home-socket frame of <paramref name="type"/> whose payload <paramref name="wanted"/> says yes to.</summary>
    private static async Task<JsonElement> ReceiveVoltaSAsync(WebSocket socket, int type, Func<JsonElement, bool>? wanted = null)
    {
        JsonElement found = default;
        await ReceiveVoltaTextAsync(socket, text =>
        {
            using var frame = JsonDocument.Parse(text);
            if (frame.RootElement.ValueKind != JsonValueKind.Object || !frame.RootElement.TryGetProperty("1", out var kind) || kind.GetInt32() != type)
            {
                return false;
            }

            var payload = frame.RootElement.GetProperty("3");
            if (wanted is not null && !wanted(payload))
            {
                return false;
            }

            found = payload.Clone();
            return true;
        });
        return found;
    }
}
