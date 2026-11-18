using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.Volta;
using Platform.GameHost.Games.Volta.Balance;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Volta;

namespace Platform.GameHost.Tests;

/// <summary>
/// Volta S 325's bots on the real game host and a real database (docs/THIET-KE-VOLTA.md §B.5.9) — the family's, served by gid: with the
/// virtual table, its chat and its top on and the crowd's names at the page, the home socket shows the guests' money and people on our round
/// ("24") though no bet of ours is on it — display only, no row —; a guest talks in the room "volta_balanced"; the day's racers stand in the
/// ranking.
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task Volta_s_guests_are_shown_betting_talk_in_their_room_and_race_in_the_ranking_never_a_row()
    {
        var section = VoltaBalanceHosting.BotsSection;
        var settings = new Dictionary<string, string>
        {
            [VoltaBotOptions.EnabledKey(section)] = "true",
            [VoltaBotOptions.ChatEnabledKey(section)] = "true",
            [VoltaBotOptions.VirtualTopEnabledKey(section)] = "true",
            [CrowdUses.ReserveKey] = VoltaNames.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{VoltaS}:Guests:Size"] = "10",
            [$"{CrowdUses.UsesKey}:{VoltaS}:Guests:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{VoltaS}:Racers:Size"] = "5",
        };

        await using var host = await HostAsync(settings: settings, services: services => services.AddSingleton(TimeProvider.System));
        var guests = new Dictionary<long, string>();
        for (var i = 1; i <= VoltaNames; i++)
        {
            var provisioned = await host.Identity.ProvisionCrowdIdentityAsync($"voltasguest{i:00}", $"vsguestshow{i:00}", Ct);
            Assert.True(provisioned.Succeeded, provisioned.Error?.Message);
            guests[provisioned.Value] = $"vsguestshow{i:00}";
        }

        var crowd = host.Services.GetRequiredService<VoltaCrowd>();
        crowd.Know(await new VoltaCrowdStore(host.Db.App).ReadCrowdNamesAsync(Ct));
        Assert.NotEmpty(await UntilLiveAsync(() => crowd.GuestsAt(VoltaS, DateTimeOffset.UtcNow) is { Count: > 0 } standing ? standing : null));

        // The feed's match, the core's round on it.
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(VoltaS, open: true, "the tests", "open for the tests", Ct));
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var store = new VoltaMatchStore(host.Db.App);
        var start = new DateTimeOffset(await host.Db.ScalarAsync<DateTime>("SELECT date_trunc('second', clock_timestamp() + interval '25 seconds')"), TimeSpan.Zero);
        const long match = 9_000_000_000_325_101;
        await store.RecordFrameAsync(VoltaS, "https://player.example", Ct);
        await store.RecordMatchAsync(VoltaMatchSighting.Of(VoltaS, match, "Arsenal", "Juventus", start, null, null, null, null, null, null, null)!, Ct);
        await new LiveRoundStore(host.Db.App).OpenAsync(VoltaS, match, DateTimeOffset.UtcNow, start, null, false, "Arsenal – Juventus", Ct);
        await EventuallyAsync(() => desk.TableOf(VoltaS)?.Table.Round is { Status: LiveBetRoundStatus.Open, SessionId: match });

        // The home socket: the guests' money and people on the match, no bet of ours on it.
        var player = await host.SignUpAsync("voltasguestp", "vsguestplayer");
        var ticket = await TicketOfAsync(host, player);
        using var home = await host.Server.CreateWebSocketClient().ConnectAsync(
            new Uri(host.Server.BaseAddress, $"/ws/volta-s/?token={ticket}&playerId={player.PlayerId}"), Ct);
        var shown = await ReceiveVoltaSAsync(home, 1, frame => frame[0][24][0].GetInt64() + frame[0][24][1].GetInt64() > 0);
        Assert.Equal(match, shown[0][8].GetInt64());
        Assert.True(shown[0][24][2].GetInt32() + shown[0][24][3].GetInt32() > 0);
        Assert.Equal(0, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.live_bet"));

        // The room "volta_balanced": a guest says something.
        using var chat = await VoltaChatAsync(host, player.Tokens.WsToken);
        await SendVoltaTextAsync(chat, $$"""{"command":"login","accessToken":"{{player.Tokens.AccessToken}}"}""");
        Assert.Equal("""{"command":"login"}""", await NextVoltaTextAsync(chat));
        await SendVoltaTextAsync(chat, """{"command":"fetchChatBox","roomName":"volta_balanced"}""");
        Assert.Equal("fetchChatBox", JsonNode.Parse(await NextVoltaTextAsync(chat))!["command"]!.GetValue<string>());
        await ReceiveVoltaTextAsync(chat, text =>
        {
            var frame = JsonNode.Parse(text)!;
            return frame["command"]!.GetValue<string>() == "chat" && frame["roomName"]!.GetValue<string>() == "volta_balanced"
                && guests.ContainsValue(SaidOf(frame).From);
        });

        // The ranking (no token, as the page asks it): the day's racers beside the real winners (none yet).
        using var http = host.Server.CreateClient();
        var ranking = JsonNode.Parse(await http.GetStringAsync("/volta-s/ranking?gameId=325", Ct))!["data"]!.AsArray();
        var now = DateTimeOffset.UtcNow;
        var calendar = host.Services.GetRequiredService<BusinessCalendar>();
        var day = calendar.BusinessDayOf(now);
        var racers = host.Services.GetRequiredService<VoltaVirtualTop>().StandingsAt(VoltaS, day, now);
        if (now - calendar.StartOf(day) > TimeSpan.FromHours(1))
        {
            Assert.NotEmpty(racers);
        }

        Assert.Equal(racers.Take(VoltaBalanceBodies.RankingRows).Select(racer => racer.DisplayName), ranking.Select(row => row!["displayName"]!.GetValue<string>()));
        Assert.All(racers, racer => Assert.Contains(racer.DisplayName, guests.Values));

        // 🔴 Shown only: no guest has a bet, a chat row or a ledger account.
        var ids = string.Join(',', guests.Keys);
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_bet WHERE player_id IN ({ids})"));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE player_id IN ({ids})"));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.PlayerMain} AND owner_id IN ({ids})"));
    }
}
