using System.Globalization;
using System.Text.Json.Nodes;
using Games.BatMon;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Ledger;
using Platform.GameHost.Games.BatMon;
using Platform.Infrastructure.Games.BatMon;
using Platform.Infrastructure.Games.Crowd;
using Platform.Protocol.BatMon;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bát Môn's virtual table and its jackpot on the real game host and a real database (docs/cong/go88/HOP-DONG-BAT-MON.md §8.4, §8.5): its guests'
/// money is told with a player's real bet on each gate, they are counted and listed at the table, they chat, and what they showed goes into the
/// pool. 🔴 Display only: no guest has a bet, a position, a ledger account or an entry.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const int BatMonGuestNames = 60;

    [Fact]
    public async Task Bat_mons_guests_show_on_every_gate_in_the_count_and_the_list_chat_grow_the_pool_and_write_no_bet_nor_ledger_entry()
    {
        await using var host = await BatMonHostAsync(
            new Dictionary<string, string>
            {
                [BatMonBotOptions.EnabledKey] = "true",
                [BatMonBotOptions.ChatEnabledKey] = "true",
                ["Jackpot:Games:601:Enabled"] = "true",
                ["Identity:RegistrationOpen"] = "false",
                [CrowdUses.ReserveKey] = BatMonGuestNames.ToString(CultureInfo.InvariantCulture),
                // Half the names, for their whole stint: as many at the table at any hour (a place may not take more names than there are).
                [$"{CrowdUses.UsesKey}:{BatMonGame.GameId}:Guests:Size"] = (BatMonGuestNames / 2).ToString(CultureInfo.InvariantCulture),
                [$"{CrowdUses.UsesKey}:{BatMonGame.GameId}:Guests:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
            },
            openSwitch: false);
        var player = await host.SignUpAsync("batmon031", "batmonshow31");
        var names = new Dictionary<long, string>();
        for (var i = 1; i <= BatMonGuestNames; i++)
        {
            var provisioned = await host.Identity.ProvisionCrowdIdentityAsync($"bmcrowd{i:00}", $"bmcrowdshow{i:00}", Ct);
            Assert.True(provisioned.Succeeded, provisioned.Error?.Message);
            names[provisioned.Value] = $"bmcrowdshow{i:00}";
        }

        host.Services.GetRequiredService<BatMonCrowd>().Know(await new BatMonCrowdStore(host.Db.App).ReadCrowdNamesAsync(Ct));
        using var mini = await GenerationBMiniAsync(host, player);
        await SendTextAsync(mini, BatMonText(BatMonWire.Subscribe));
        await BatMonFrameAsync(mini, BatMonWire.Subscribe, []);
        var lastBefore = await host.Db.ScalarAsync<long>("SELECT coalesce(max(id), 0) FROM ledger.transaction");
        await OpenBatMonAsync(host);
        var seen = new List<JsonObject>();
        var sid = await BatMonBettingAsync(mini, seen);
        var round = host.Services.GetRequiredService<BatMonRoundView>().Current!;
        var drawn = Assert.IsType<BatMonDrawnRound>(host.Services.GetRequiredService<BatMonVirtualTable>().DrawnOf(round));
        Assert.NotEmpty(drawn.Plan.Bets);
        var all = drawn.Plan.All;

        // A real bet on gate 2 beside them; the list has everybody, richest first, the player with what the ledger holds.
        await SendTextAsync(mini, BatMonText(BatMonWire.Bet, $""" "b":10000,"sid":{sid},"aid":1,"eid":102 """));
        await BatMonFrameAsync(mini, BatMonWire.Bet, seen);
        await SendTextAsync(mini, BatMonText(BatMonWire.Players, """ "pS":25,"pI":0 """));
        var list = await BatMonFrameAsync(mini, BatMonWire.Players, seen);
        Assert.Equal(1 + drawn.Guests.Count, list["tC"]!.GetValue<int>());
        var golds = list["ps"]!.AsArray().Select(entry => entry!["m"]!.GetValue<long>()).ToList();
        Assert.Equal(golds.OrderDescending(), golds);

        // The last 6007 before the X2 tells every guest's chips and the bet, and everybody at the table.
        await BatMonFrameAsync(mini, BatMonWire.BonusEntries, seen);
        var last = seen.Last(body => body["cmd"]!.GetValue<long>() == BatMonWire.UpdateBetting);
        TestContext.Current.TestOutputHelper?.WriteLine(last.ToJsonString());
        all[2] += 10_000;
        Assert.Equal(all, last["bs"]!.AsArray().Select(gate => gate!["v"]!.GetValue<long>()));
        Assert.Equal(1 + drawn.Guests.Count, last["tTU"]!.GetValue<int>());

        // The pool: one hundredth of all that was shown and bet, told with the result.
        var paid = await BatMonFrameAsync(mini, BatMonWire.End, seen);
        Assert.Equal(50_000_000 + (all.Sum() / 100), paid["tJpV"]!.GetValue<long>());

        // They chat, under their names; a player's own line is told as before.
        var chat = seen.Find(body => body["cmd"]!.GetValue<long>() == BatMonWire.Chat) ?? await BatMonFrameAsync(mini, BatMonWire.Chat, seen);
        Assert.Equal(names[long.Parse(chat["uid"]!.GetValue<string>(), CultureInfo.InvariantCulture)], chat["fu"]!.GetValue<string>());

        // Rows for the player alone.
        Assert.Equal(1L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.batmon_bet WHERE round_id = {round.Id}"));
        Assert.Equal(1L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.batmon_round_player WHERE round_id = {round.Id}"));
        // A player's accounts (a rake shard's owner is its number, an escrow's its round: a guest's id may be the same).
        Assert.Equal(0L, await host.Db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.account WHERE owner_id IN ({string.Join(',', names.Keys)}) AND kind IN ({(short)AccountKind.PlayerMain}, {(short)AccountKind.PlayerSafe}, {(short)AccountKind.PlayerTableStack})"));
        Assert.Equal(1L, await host.Db.ScalarAsync<long>(
            $"SELECT count(DISTINCT a.owner_id) FROM ledger.entry AS e JOIN ledger.account AS a ON a.id = e.account_id WHERE e.transaction_id > {lastBefore} AND a.kind = {(short)AccountKind.PlayerMain}"));
    }
}
