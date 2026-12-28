using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Ledger;
using Platform.Core.Time;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.Volta;
using Platform.GameHost.Games.Volta.Classic;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.Volta;

namespace Platform.GameHost.Tests;

/// <summary>
/// Volta 313's bots on the real game host and a real database (docs/THIET-KE-VOLTA.md §B.5.9): with the virtual table, its chat and its top on and
/// the crowd's names at the page, the match socket shows the guests' money and people on our round though no bet of ours is on it — display only,
/// no row —; a guest talks in the room "volta" of the chat socket; the day's racers stand in the ranking.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const int VoltaNames = 20;

    [Fact]
    public async Task Volta_guests_are_shown_betting_talk_in_the_room_and_race_in_the_ranking_never_a_row()
    {
        var section = VoltaClassicHosting.BotsSection;
        var settings = new Dictionary<string, string>
        {
            [VoltaBotOptions.EnabledKey(section)] = "true",
            [VoltaBotOptions.ChatEnabledKey(section)] = "true",
            [VoltaBotOptions.VirtualTopEnabledKey(section)] = "true",
            [CrowdUses.ReserveKey] = VoltaNames.ToString(CultureInfo.InvariantCulture),
            // The guests stand for their whole stint: as many at the page at any hour.
            [$"{CrowdUses.UsesKey}:{Volta}:Guests:Size"] = "10",
            [$"{CrowdUses.UsesKey}:{Volta}:Guests:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{Volta}:Racers:Size"] = "5",
        };

        await using var host = await HostAsync(settings: settings, services: services => services.AddSingleton(TimeProvider.System));
        var guests = new Dictionary<long, string>();
        for (var i = 1; i <= VoltaNames; i++)
        {
            var provisioned = await host.Identity.ProvisionCrowdIdentityAsync($"voltaguest{i:00}", $"vtguestshow{i:00}", Ct);
            Assert.True(provisioned.Succeeded, provisioned.Error?.Message);
            guests[provisioned.Value] = $"vtguestshow{i:00}";
        }

        // The roster read the crowd's names when the host started — before they were made: read them now, before the round opens (a round's
        // plan is drawn from the guests at its opening).
        var crowd = host.Services.GetRequiredService<VoltaCrowd>();
        var names = await new VoltaCrowdStore(host.Db.App).ReadCrowdNamesAsync(Ct);
        crowd.Know(names);
        await UntilGuestsStandAsync(() => crowd.GuestsAt(Volta, DateTimeOffset.UtcNow).Count > 0, () => crowd.Know(names));

        // The feed's match, the core's round on it.
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(Volta, open: true, "the tests", "open for the tests", Ct));
        var desk = host.Services.GetRequiredService<ILiveBetDesk>();
        var store = new VoltaMatchStore(host.Db.App);
        var start = new DateTimeOffset(await host.Db.ScalarAsync<DateTime>("SELECT date_trunc('second', clock_timestamp() + interval '25 seconds')"), TimeSpan.Zero);
        const long match = 9_000_000_000_313_101;
        await store.RecordFrameAsync(Volta, "https://player.example", Ct);
        await store.RecordMatchAsync(VoltaMatchSighting.Of(Volta, match, "Napoli", "Tottenham", start, null, null, null, null, null, null, null)!, Ct);
        await new LiveRoundStore(host.Db.App).OpenAsync(Volta, match, DateTimeOffset.UtcNow, start, null, false, "Napoli – Tottenham", Ct);
        await EventuallyAsync(() => desk.TableOf(Volta)?.Table.Round is { Status: LiveBetRoundStatus.Open, SessionId: match });

        // The match socket: the guests' money and people on the match, no bet of ours on it.
        var player = await host.SignUpAsync("voltaguestp", "vtguestplayer");
        var ticket = await TicketOfAsync(host, player);
        using var page = await host.Server.CreateWebSocketClient().ConnectAsync(new Uri(host.Server.BaseAddress, $"/ws/volta?token={ticket}"), Ct);
        var shown = await ReceiveVoltaMatchAsync(page, frame => frame.GetProperty("24").GetProperty("0").GetInt64() + frame.GetProperty("24").GetProperty("1").GetInt64() > 0);
        Assert.Equal(match, shown.GetProperty("8").GetInt64());
        Assert.True(shown.GetProperty("24").GetProperty("2").GetInt32() + shown.GetProperty("24").GetProperty("3").GetInt32() > 0);
        Assert.Equal(0, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.live_bet"));

        // The room "volta": a guest says something (an idle line within 10–20 s, or a call of its side).
        using var chat = await VoltaChatAsync(host, player.Tokens.WsToken);
        await SendVoltaTextAsync(chat, $$"""{"command":"login","accessToken":"{{player.Tokens.AccessToken}}","wsToken":"{{player.Tokens.WsToken}}"}""");
        Assert.Equal("""{"command":"login"}""", await NextVoltaTextAsync(chat));
        await SendVoltaTextAsync(chat, """{"command":"fetchChatBox","roomName":"volta"}""");
        Assert.Equal("fetchChatBox", JsonNode.Parse(await NextVoltaTextAsync(chat))!["command"]!.GetValue<string>());
        await ReceiveVoltaTextAsync(chat, text =>
        {
            var frame = JsonNode.Parse(text)!;
            return frame["command"]!.GetValue<string>() == "chat" && guests.ContainsValue(SaidOf(frame).From);
        });

        // The ranking: the day's racers beside the real winners (none yet), as the virtual top stands now.
        using var http = host.Server.CreateClient();
        http.DefaultRequestHeaders.Add("token", ticket);
        var ranking = JsonNode.Parse(await http.GetStringAsync("/volta/ranking?size=10", Ct))!["data"]!.AsArray();
        var now = DateTimeOffset.UtcNow;
        var calendar = host.Services.GetRequiredService<BusinessCalendar>();
        var day = calendar.BusinessDayOf(now);
        var racers = host.Services.GetRequiredService<VoltaVirtualTop>().StandingsAt(Volta, day, now);
        // Past the day's first hour every racer has won something (in its first minutes a racer's total may still round to nothing).
        if (now - calendar.StartOf(day) > TimeSpan.FromHours(1))
        {
            Assert.NotEmpty(racers);
        }

        Assert.Equal(racers.Take(10).Select(racer => racer.DisplayName), ranking.Select(row => row!["name"]!.GetValue<string>()));
        Assert.All(racers, racer => Assert.Contains(racer.DisplayName, guests.Values));

        // 🔴 Shown only: no guest has a bet, a chat row or a ledger transaction.
        var ids = string.Join(',', guests.Keys);
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_bet WHERE player_id IN ({ids})"));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.live_chat WHERE player_id IN ({ids})"));
        Assert.Equal(0, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.account WHERE kind = {(short)AccountKind.PlayerMain} AND owner_id IN ({ids})"));
    }
}
