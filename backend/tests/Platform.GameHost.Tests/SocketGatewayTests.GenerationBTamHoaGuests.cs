using System.Globalization;
using System.Text.Json.Nodes;
using Games.TamHoa;
using Microsoft.Extensions.DependencyInjection;
using Platform.Core.Ledger;
using Platform.GameHost.Games.TamHoa;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.TamHoa;
using Platform.Protocol.TamHoa;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tam Hoa's virtual table and its jackpot on the real game host and a real database (docs/cong/go88/HOP-DONG-TAM-HOA.md §8.4, §8.5): its
/// guests' money is told with a player's real bet on each gate, they are counted and listed at the table, they chat, and what they showed goes
/// into the pool. 🔴 Display only: no guest has a bet, a position, a ledger account or an entry.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const int TamHoaGuestNames = 60;

    [Fact]
    public async Task Tam_hoas_guests_show_on_every_gate_in_the_count_and_the_list_chat_grow_the_pool_and_write_no_bet_nor_ledger_entry()
    {
        await using var host = await TamHoaHostAsync(new Dictionary<string, string>
        {
            [TamHoaBotOptions.EnabledKey] = "true",
            [TamHoaBotOptions.ChatEnabledKey] = "true",
            ["Jackpot:Games:602:Enabled"] = "true",
            ["Identity:RegistrationOpen"] = "false",
            [CrowdUses.ReserveKey] = TamHoaGuestNames.ToString(CultureInfo.InvariantCulture),
            // Half the names, for their whole stint: as many at the table at any hour (a place may not take more names than there are).
            [$"{CrowdUses.UsesKey}:{TamHoaGame.GameId}:Guests:Size"] = (TamHoaGuestNames / 2).ToString(CultureInfo.InvariantCulture),
            [$"{CrowdUses.UsesKey}:{TamHoaGame.GameId}:Guests:StayMinutes"] = CrowdNames.StintMinutes.ToString(CultureInfo.InvariantCulture),
        });
        var player = await host.SignUpAsync("tamhoa031", "tamhoashow31");
        var names = new Dictionary<long, string>();
        for (var i = 1; i <= TamHoaGuestNames; i++)
        {
            var provisioned = await host.Identity.ProvisionCrowdIdentityAsync($"thcrowd{i:00}", $"thcrowdshow{i:00}", Ct);
            Assert.True(provisioned.Succeeded, provisioned.Error?.Message);
            names[provisioned.Value] = $"thcrowdshow{i:00}";
        }

        var crowd = host.Services.GetRequiredService<TamHoaCrowd>();
        var table = host.Services.GetRequiredService<TamHoaVirtualTable>();
        var view = host.Services.GetRequiredService<TamHoaRoundView>();
        var known = await new TamHoaCrowdStore(host.Db.App).ReadCrowdNamesAsync(Ct);
        await UntilGuestsStandAsync(() => view.DatabaseNow is { } at && crowd.GuestsAt(at).Count > 0, () => crowd.Know(known));
        using var mini = await GenerationBMiniAsync(host, player);
        await SendTextAsync(mini, TamHoaText(TamHoaWire.Subscribe));
        var subscribed = await TamHoaFrameAsync(mini, TamHoaWire.Subscribe, []);
        var lastBefore = await host.Db.ScalarAsync<long>("SELECT coalesce(max(id), 0) FROM ledger.transaction");

        // A round drawn with the guests there: the one the names came in during may have none.
        var seen = new List<JsonObject>();
        TamHoaRoundRecord round;
        TamHoaDrawnRound drawn;
        long sid;
        do
        {
            (sid, _) = await TamHoaBettingAsync(host, mini, subscribed, seen);
            round = view.Current!;
            drawn = Assert.IsType<TamHoaDrawnRound>(table.DrawnOf(round));
            subscribed = new JsonObject { ["gS"] = 3 };
        }
        while (drawn.Plan.Bets.Count == 0);
        var all = drawn.Plan.All;
        var pool = await host.Db.ScalarAsync<long>($"SELECT amount FROM game.jackpot_pool WHERE game_id = {TamHoaGame.GameId}");

        // A real bet on gate 2 beside them; the list has everybody, richest first.
        await SendTextAsync(mini, TamHoaText(TamHoaWire.Bet, """ "b":10000,"aid":1,"eid":2 """));
        Assert.Equal(
            """[{"eid":1,"b":0},{"eid":2,"b":10000},{"eid":3,"b":0}]""",
            (await TamHoaFrameAsync(mini, TamHoaWire.Bet, seen))["bs"]!.ToJsonString());
        await SendTextAsync(mini, TamHoaText(TamHoaWire.Players, """ "pS":25,"pI":0 """));
        var list = await TamHoaFrameAsync(mini, TamHoaWire.Players, seen);
        Assert.Equal(1 + drawn.Guests.Count, list["tC"]!.GetValue<int>());
        var golds = list["ps"]!.AsArray().Select(entry => entry!["m"]!.GetValue<long>()).ToList();
        Assert.Equal(golds.OrderDescending(), golds);

        // The payment: on each gate the guests' money with the player's, and the players who have some; the pool one hundredth of it all up.
        var paid = await TamHoaFrameAsync(mini, TamHoaWire.End, seen);
        all[1] += 10_000;
        var gates = paid["rs"]!["b"]!.AsArray();
        Assert.Equal(all, gates.Select(gate => gate!["v"]!.GetValue<long>()));
        var guestsOn = Wheel.All.Select(gate => drawn.Plan.Bets.Where(bet => bet.Gate == gate).Select(bet => bet.PlayerId).Distinct().Count()).ToArray();
        guestsOn[1]++;
        Assert.Equal(guestsOn, gates.Select(gate => gate!["pc"]!.GetValue<int>()));
        Assert.Equal(pool + (all.Sum() / 100), paid["JNV"]!.GetValue<long>());

        // The last 11007 of the betting: everybody who bet, and all of it.
        var last = seen.Last(body => body["cmd"]!.GetValue<long>() == TamHoaWire.UpdateBetting);
        TestContext.Current.TestOutputHelper?.WriteLine(last.ToJsonString());
        Assert.Equal(
            (1 + drawn.Plan.Bets.Select(bet => bet.PlayerId).Distinct().Count(), all.Sum()),
            (last["tbU"]!.GetValue<int>(), last["tbM"]!.GetValue<long>()));

        // They chat, under their names.
        var chat = seen.Find(body => body["cmd"]!.GetValue<long>() == TamHoaWire.Chat) ?? await TamHoaFrameAsync(mini, TamHoaWire.Chat, seen);
        TestContext.Current.TestOutputHelper?.WriteLine(chat.ToJsonString());
        Assert.Equal(names[long.Parse(chat["uid"]!.GetValue<string>(), CultureInfo.InvariantCulture)], chat["fu"]!.GetValue<string>());

        // Rows for the player alone.
        Assert.Equal(1L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.tamhoa_bet WHERE round_id = {round.Id}"));
        Assert.Equal(1L, await host.Db.ScalarAsync<long>($"SELECT count(*) FROM game.tamhoa_round_player WHERE round_id = {round.Id}"));
        // A player's accounts (a rake shard's owner is its number, an escrow's its round: a guest's id may be the same).
        Assert.Equal(0L, await host.Db.ScalarAsync<long>(
            $"SELECT count(*) FROM ledger.account WHERE owner_id IN ({string.Join(',', names.Keys)}) AND kind IN ({(short)AccountKind.PlayerMain}, {(short)AccountKind.PlayerSafe}, {(short)AccountKind.PlayerTableStack})"));
        Assert.Equal(1L, await host.Db.ScalarAsync<long>(
            $"SELECT count(DISTINCT a.owner_id) FROM ledger.entry AS e JOIN ledger.account AS a ON a.id = e.account_id WHERE e.transaction_id > {lastBefore} AND a.kind = {(short)AccountKind.PlayerMain}"));
    }
}
