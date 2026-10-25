using System.Globalization;
using System.Text.Json.Nodes;
using Platform.GameHost.Games.XocDia.TuLinh;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Infrastructure.Games.XocDia;
using Platform.Protocol.XocDia.TuLinh;

namespace Platform.GameHost.Tests;

/// <summary>Hoàng Kim Long's jackpot through the real game host (docs/THIET-KE-HU.md model A — LAB ONLY).</summary>
public sealed partial class XocDiaTuLinhGatewayTests
{
    /// <summary>Tứ Linh's seed (V031).</summary>
    private const long JackpotSeed = 50_000_000;

    /// <summary>
    /// The table list shows Hoàng Kim Long's jackpot; an operator's ask of the round open — no wallet bet in it — stops the
    /// slot machine on four of Chẵn's face, pops the jackpot to the virtual table's names after the payout (206: the pool back
    /// to its seed, every share by a name's uid, adding up to it) and writes it where the client pages its history (1963).
    /// A round the player bets in cancels the ask: its slot machine shows no four of one face, and the pool goes on growing.
    /// Nothing of it in a wallet: the shares are names of the crowd.
    /// </summary>
    [Fact]
    public async Task An_ask_of_a_round_no_wallet_bet_in_pops_the_jackpot_to_the_virtual_tables_names_as_the_client_reads_it()
    {
        await using var host = await HostAsync(virtualTable: true, jackpot: true);
        var bots = new HashSet<string>();
        for (var i = 1; i <= NamesMade; i++)
        {
            var provisioned = await host.Identity.ProvisionCrowdIdentityAsync($"xdjp{i:00}", $"xdjpshow{i:00}", Ct);
            Assert.True(provisioned.Succeeded, provisioned.Error?.Message);
            bots.Add(provisioned.Value.ToString(CultureInfo.InvariantCulture));
        }

        var player = await host.SignUpAsync("xocdia014", "xocdiashow14");
        await using var client = await host.ConnectAsync(player);
        var jackpots = new JackpotStore(host.Db.App);
        var asker = new XocDiaJackpotAsker(host.Db.App);

        // The table list: Hoàng Kim Long's jackpot as its narrator read it, its seed or more; the other rooms none. Asked once a
        // second, within the rooms' budget (6 at once, then one every 500 ms): over it the answer is "too fast".
        long listed = 0;
        for (var tries = 0; tries < 30 && listed == 0; tries++)
        {
            await client.SendAsync(Request(XocDiaTuLinhWire.TableList, 1950));
            var rooms = (await client.NextAsync(1950, body => body["plugins"] is not null))["plugins"]!.AsArray();
            listed = rooms.Single(room => room!["pN"]!.GetValue<string>() == XocDiaTuLinhWire.HoangKimLong)!["jA"]!.GetValue<long>();
            Assert.All(rooms.Where(room => room!["pN"]!.GetValue<string>() != XocDiaTuLinhWire.HoangKimLong), room => Assert.Equal(0, room!["jA"]!.GetValue<long>()));
            if (listed == 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(1), Ct);
            }
        }

        Assert.True(listed >= JackpotSeed, $"the table list shows the jackpot: {listed}");

        await client.SendAsync(Request(XocDiaTuLinhWire.HoangKimLong, 1950));
        await client.NextAsync(1950, body => body["plugins"] is null);

        // Asked of the round as it opens, the player betting nothing: popped on Chẵn — unless nobody of the table bet Chẵn
        // that round, when the ask is cancelled for it and the next round is asked.
        JackpotPop? popped = null;
        for (var attempt = 0; attempt < 6 && popped is null; attempt++)
        {
            await client.NextAsync(904, within: TimeSpan.FromSeconds(20));
            var asked = await asker.AskAsync(XocDiaJackpotRoom.GameId, Even, "the tests", "e2e", Ct);
            Assert.True(asked.Stands, asked.Refusal);
            var dice = Dice(await client.NextAsync(907, within: TimeSpan.FromSeconds(20)));
            var decided = await jackpots.ReadPopAsync(asked.Pop!.Id, Ct);
            if (decided!.Status == JackpotPopStatus.Cancelled)
            {
                Assert.Contains("không có ai cược cửa nổ", decided.Reason, StringComparison.Ordinal);
                Assert.Null(XocDiaTuLinhJackpot.GateOf(dice));
                continue;
            }

            Assert.Equal(JackpotPopStatus.Popped, decided.Status);
            Assert.Equal([6, 6, 6, 6], dice);
            popped = decided;
        }

        Assert.NotNull(popped);
        await client.NextAsync(908, within: TimeSpan.FromSeconds(15));
        var pop = await client.NextAsync(206, within: TimeSpan.FromSeconds(5));
        Assert.Equal(JackpotSeed, pop["ba"]!.GetValue<long>());
        var shares = pop["wns"]!.AsArray();
        Assert.NotEmpty(shares);
        Assert.Equal(popped.Amount, shares.Sum(share => share!["mX"]!.GetValue<long>()));
        Assert.All(shares, share => Assert.Contains(share!["uid"]!.GetValue<string>(), bots));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.xocdia_round_player WHERE round_id = {popped.RoundId}"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>(
            "SELECT count(*) FROM game.jackpot_share AS s JOIN identity.player AS p ON p.id = s.player_id WHERE p.kind <> 3"));

        // The history the client pages: the pop, its faces and its largest shares.
        await client.SendAsync(Request(XocDiaTuLinhWire.HoangKimLong, 1963, new JsonObject { ["limit"] = 5, ["skip"] = 0 }));
        var history = await client.NextAsync(1963);
        Assert.Equal(1, history["count"]!.GetValue<long>());
        var item = Assert.Single(history["items"]!.AsArray())!;
        Assert.Equal(popped.Amount, item["jackpotAmount"]!.GetValue<long>());
        Assert.Equal([6, 6, 6, 6], item["results"]!.AsArray().Select(face => face!.GetValue<int>()));
        Assert.InRange(item["winners"]!.AsArray().Count, 1, JackpotStore.WinnersShown);

        // A round the player bets in: the ask is cancelled at its close, the slots show no four of one face, the pool grows.
        await client.NextAsync(904, within: TimeSpan.FromSeconds(20));
        var second = await asker.AskAsync(XocDiaJackpotRoom.GameId, Even, "the tests", null, Ct);
        Assert.True(second.Stands, second.Refusal);
        await Task.Delay(Short.Schedule.Shaking + TimeSpan.FromMilliseconds(300), Ct);
        await client.SendAsync(Request(XocDiaTuLinhWire.HoangKimLong, 900, new JsonObject { ["eid"] = Odd, ["v"] = 1_000 }));
        await client.NextAsync(900);
        Assert.Null(XocDiaTuLinhJackpot.GateOf(Dice(await client.NextAsync(907, within: TimeSpan.FromSeconds(20)))));
        var cancelled = await jackpots.ReadPopAsync(second.Pop!.Id, Ct);
        Assert.Equal(JackpotPopStatus.Cancelled, cancelled!.Status);
        Assert.Contains("người thật", cancelled.Reason, StringComparison.Ordinal);
        await client.NextAsync(908, within: TimeSpan.FromSeconds(15));
        Assert.True((await client.NextAsync(207, within: TimeSpan.FromSeconds(5)))["ba"]!.GetValue<long>() > JackpotSeed, "the pool grew from its seed");
    }

    // The slot machine's four faces of a 907.
    private static int[] Dice(JsonObject finish)
    {
        var dice = finish["dice"]!;
        return [dice["d1"]!.GetValue<int>(), dice["d2"]!.GetValue<int>(), dice["d3"]!.GetValue<int>(), dice["d4"]!.GetValue<int>()];
    }
}
