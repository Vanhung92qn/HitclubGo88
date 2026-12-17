using System.Globalization;
using System.Text.Json.Nodes;
using Games.TaiXiu;
using Games.TaiXiu.Md5;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu.Md5;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Md5;

namespace Platform.GameHost.Tests;

/// <summary>
/// Phiếu A F4 on the real database and the JSON wire (docs/cong/go88/HOP-DONG-TAI-XIU.md §3.10): once a round of Tài Xỉu is settled, a
/// zone that sent the lobby's 10001 is told its big winners in one broadcast frame — cmd 10, the line the client's ticker shows. Tài Xỉu
/// MD5's likewise, in its own words, its virtual table's winning guests beside its people (HOP-DONG-TAI-XIU-MD5.md §3.11).
/// </summary>
public sealed partial class SocketGatewayTests
{
    [Fact]
    public async Task A_generation_b_lobby_zone_is_told_a_settled_round_s_big_winner_in_one_broadcast_frame()
    {
        await using var host = await GenerationBHostAsync();
        var round = await OpenTaiXiuRoundAsync(host);
        var tai = await host.SignUpAsync("genbwin001", "genbwinshow1");
        var xiu = await host.SignUpAsync("genbwin002", "genbwinshow2");
        var watcher = await host.SignUpAsync("genbwin003", "genbwinshow3");
        using var taiMini = await GenerationBMiniAsync(host, tai);
        using var xiuMini = await GenerationBMiniAsync(host, xiu);
        using var lobby = await GenerationBMiniAsync(host, watcher);
        await SendTextAsync(lobby, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        await IconFollowsAsync(lobby, 0, 0);
        await LiveIconsUnderMaintenanceAsync(lobby);

        // Six million a side, matched whole: the winner's net is 6,000,000 less the 2% rake — 5,880,000, past the threshold; the
        // loser's −6,000,000 is nobody's line.
        await SendTextAsync(taiMini, TaiXiuText(1000, $$""" "b":6000000,"sid":{{round.Sid}},"aid":1,"eid":1,"sqe":false,"a":false """));
        Assert.Equal("""[5,{"cmd":1000,"aid":1,"eid":1,"tB":6000000,"tEB":6000000,"tU":1}]""", await ReceiveTextAsync(taiMini));
        await SendTextAsync(xiuMini, TaiXiuText(1000, $$""" "b":6000000,"sid":{{round.Sid}},"aid":1,"eid":2,"sqe":false,"a":false """));
        Assert.Equal("""[5,{"cmd":1000,"aid":1,"eid":2,"tB":6000000,"tEB":6000000,"tU":1}]""", await ReceiveTextAsync(xiuMini));

        var settled = await PlayOutAsync(host, round);
        var winner = settled.Dice!.Value.Winner == Side.Tai ? "genbwinshow1" : "genbwinshow2";

        // The client's BroadCast.onReceiveBroadCast (T602/BroadCast.ts:98-111): params two by two, the name into the line's %c, the amount
        // into its %y.
        var frame = await ReceiveBesideTheIconAsync(lobby);
        TestContext.Current.TestOutputHelper?.WriteLine($"ticker: {frame}");
        var told = JsonNode.Parse(frame)!.AsArray();
        Assert.Equal(2, told.Count);
        Assert.Equal(5, told[0]!.GetValue<int>());
        var body = told[1]!.AsObject();
        Assert.Equal(["cmd", "mgs", "params"], body.Select(field => field.Key));
        Assert.Equal(10, body["cmd"]!.GetValue<int>());
        Assert.Equal("Tài Xỉu %c thắng %y", body["mgs"]!.GetValue<string>());
        Assert.Equal([winner, "5.880.000"], body["params"]!.AsArray().Select(value => value!.GetValue<string>()));
    }

    /// <summary>The table at its fullest on the owner's knobs (V771: 150 guests at the peak), so most rounds have a guest to tell.</summary>
    private const int Md5BigWinGuests = 150;

    /// <summary>The names the crowd holds: twice the table, as the other games' shares of them must fit beside it.</summary>
    private const int Md5BigWinNames = 2 * Md5BigWinGuests;

    /// <summary>Rounds played at most for one to tell a guest: three in four do at 150 guests; six all missing is one in four thousand.</summary>
    private const int Md5BigWinRounds = 6;

    [Fact]
    public async Task A_generation_b_lobby_zone_is_told_a_settled_md5_round_s_big_winners_its_person_and_its_guests_in_md5_s_line()
    {
        var settings = new Dictionary<string, string>
        {
            [TaiXiuMd5BotOptions.EnabledKey] = "true",
            [CrowdUses.ReserveKey] = Md5BigWinNames.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{TaiXiuMd5Game.GameId}:Guests:Size"] = Md5BigWinGuests.ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{TaiXiuMd5Game.GameId}:Guests:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
        };
        await using var host = await Md5HostAsync(settings);
        var round = await OpenMd5RoundAsync(host);
        var drawn = (await Md5CommitmentAsync(host, round.Id)).Drawn;
        var table = host.Services.GetRequiredKeyedService<TaiXiuMd5VirtualTable>(TaiXiuMd5Game.GameId);
        var view = host.Services.GetRequiredKeyedService<TaiXiuRoundView>(TaiXiuMd5Game.GameId);
        var player = await host.SignUpAsync("md5bigwin01", "md5bigwinshow1");
        var watcher = await host.SignUpAsync("md5bigwin02", "md5bigwinshow2");
        using var mini = await GenerationBMiniAsync(host, player);
        using var lobby = await GenerationBMiniAsync(host, watcher);
        await SendTextAsync(lobby, """[6,"MiniGame","lobbyPlugin",{"cmd":10001}]""");
        var guestNames = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 1; i <= Md5BigWinNames; i++)
        {
            var provisioned = await host.Identity.ProvisionCrowdIdentityAsync($"md5bigcrowd{i:000}", $"md5bigshow{i:000}", Ct);
            Assert.True(provisioned.Succeeded, provisioned.Error?.Message);
            guestNames.Add($"md5bigshow{i:000}");
        }

        host.Services.GetRequiredKeyedService<TaiXiuMd5Crowd>(TaiXiuMd5Game.GameId).Know(await new TaiXiuMd5CrowdStore(host.Db.App).ReadCrowdNamesAsync(Ct));

        // Six million on the side the first round drew at its open: ⌊1.98 × 6,000,000⌋ = 11,880,000 back, 5,880,000 won — past the threshold.
        await SendTextAsync(mini, Md5Bet(round.Sid, 6_000_000, drawn.Winner == Side.Tai ? 1 : 2));
        Assert.Equal(2002, JsonNode.Parse(await ReceiveTextAsync(mini))![1]!["cmd"]!.GetValue<long>());
        IReadOnlyList<TaiXiuRoundWinner> person = [new TaiXiuRoundWinner("md5bigwinshow1", 5_880_000)];
        for (var played = 1; ; played++)
        {
            var settled = await PlayOutAsync(host, round);

            // The round's people and the table's winning guests in one line-up, as the round's own plan has them — the same on any host
            // that draws it. A round nobody won enough in tells nothing; the next frame is then the next round's, and a frame told for
            // it would be read in that one's place and fail it.
            var expected = TaiXiuBigWins.Pick([.. played == 1 ? person : [], .. table.WinnersOf(settled)]);
            if (played == 1)
            {
                Assert.Equal(drawn, settled.Dice);
                Assert.Contains(expected, winner => winner.DisplayName == "md5bigwinshow1");
            }

            if (expected.Count > 0)
            {
                var frame = await ReceiveLobbyAsync(lobby, body => body["cmd"]!.GetValue<long>() == TaiXiuBigWins.BroadcastCommand);
                TestContext.Current.TestOutputHelper?.WriteLine($"round {played}: {frame}");
                var body = JsonNode.Parse(frame)![1]!.AsObject();
                Assert.Equal(["cmd", "mgs", "params"], body.Select(field => field.Key));
                Assert.Equal(string.Join('\t', Enumerable.Repeat("Tài Xỉu MD5 %c thắng %y", expected.Count)), body["mgs"]!.GetValue<string>());
                Assert.Equal(
                    expected.SelectMany(winner => new[] { winner.DisplayName, TaiXiuBigWins.Amount(winner.Net) }),
                    body["params"]!.AsArray().Select(value => value!.GetValue<string>()));
            }

            if (expected.Any(winner => guestNames.Contains(winner.DisplayName)))
            {
                return;
            }

            Assert.True(played < Md5BigWinRounds, $"no guest of the table won 5,000,000 in {played} rounds");
            round = (await UntilAsync(
                () => Task.FromResult(view.Current is { Status: RoundStatus.Open } next && next.Id != settled.Id ? next : null),
                TimeSpan.FromSeconds(45)))!;
        }
    }
}
