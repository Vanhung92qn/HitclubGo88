using System.Text.Json.Nodes;
using Games.Slots.ThuyCung;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Slots;
using Platform.Infrastructure.Games;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Tests;

/// <summary>
/// Thủy Cung end to end (docs/HOP-DONG-SLOT-LON.md §11): the real game host, a real database, real frames in both codecs, every
/// name as its client reads it (MIBFullScreenGameView.ts:794-840). What a spin lays is set the way an operator sets it, so the
/// frame can be read to the coin; a treasure round's items are drawn, so it is read by the client's own sum.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const short ThuyCung = ThuyCungMachine.Gid;

    private const string ThuyCungSeeds = """{"gid":205,"J":500000,"aid":1,"b":100},{"gid":205,"J":5000000,"aid":1,"b":1000},{"gid":205,"J":50000000,"aid":1,"b":10000}""";

    private static readonly int[] ThuyCungLines = [.. Enumerable.Range(0, 20)];
    private static readonly int[] ThuyCungTenLines = [.. Enumerable.Range(0, 10)];

    // sbs, row 0 (the bottom) first. The bottom and top rows hold Mascot, Anglerfish, OrangeFish, Mascot, Anglerfish: no line
    // through them runs past its second reel.
    private static readonly short[] ThuyCungBlank = [2, 3, 4, 2, 3, 4, 2, 3, 4, 2, 2, 3, 4, 2, 3];
    private static readonly short[] ThuyCungBottles = [2, 3, 4, 2, 3, 0, 0, 0, 4, 2, 2, 3, 4, 2, 3];
    private static readonly short[] ThuyCungFourClams = [2, 3, 4, 2, 3, 6, 6, 6, 6, 2, 2, 3, 4, 2, 3];
    private static readonly short[] ThuyCungTridents = [2, 3, 4, 2, 3, 1, 1, 1, 1, 1, 2, 3, 4, 2, 3];

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task Thuy_cungs_subscription_tells_its_twenty_lines_its_jackpots_by_game_its_free_spins_and_no_x2(bool json)
    {
        await using var host = await HostAsync(settings: LeversOn);
        await OpenThuyCungAsync(host);
        var player = await host.SignUpAsync(json ? "tcsub01j" : "tcsub01m", "tcsubshow1");
        await using var mini = await MiniGameAsync(host, player, json);

        var first = (await SubscribeThuyCungAsync(mini))[1]!;
        Assert.Equal(205, first["gid"]!.GetValue<long>());
        var lines = first["ls"]!.AsArray();
        Assert.Equal(20, lines.Count);
        Assert.Equal("""{"lid":0,"poss":[1,1,1,1,1]}""", lines[0]!.ToJsonString());
        Assert.Equal("""{"lid":7,"poss":[2,0,2,0,2]}""", lines[7]!.ToJsonString());
        Assert.Equal("""{"lid":19,"poss":[2,2,1,0,0]}""", lines[19]!.ToJsonString());
        Assert.Equal($"[{ThuyCungSeeds}]", first["Js"]!.ToJsonString());
        Assert.Equal("[]", first["fss"]!.ToJsonString());
        Assert.Null(first["lss"]);
        Assert.Null(first["taxes"]);

        // Four clams on ten lines: five free spins at the stake, kept on the lines that won them; nothing paid.
        await SlotOrderAsync(host, player.PlayerId, ThuyCung, ThuyCungFourClams);
        await mini.SendAsync(ThuyCungSpin(100, ThuyCungTenLines));
        Assert.Equal(
            """[5,{"cmd":1302,"gid":205,"aid":1,"mX":0,"sbs":[2,3,4,2,3,6,6,6,6,2,2,3,4,2,3],"wls":[],"fss":5}]""",
            (await AnswerAsync(mini)).ToJsonString());
        Assert.Equal("""[{"aid":1,"b":100,"fs":5,"ls":[0,1,2,3,4,5,6,7,8,9]}]""", (await SubscribeThuyCungAsync(mini))[1]!["fss"]!.ToJsonString());
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task Thuy_cung_tells_a_treasure_round_its_client_sums_to_m_and_a_pop_on_its_line(bool json)
    {
        await using var host = await HostAsync(settings: LeversOn);
        await OpenThuyCungAsync(host);
        var player = await host.SignUpAsync(json ? "tcspin1j" : "tcspin1m", "tcspinshow1");
        await using var mini = await MiniGameAsync(host, player, json);

        await SlotOrderAsync(host, player.PlayerId, ThuyCung, ThuyCungBottles);
        await mini.SendAsync(ThuyCungSpin(100, ThuyCungLines));
        var spin = (await AnswerAsync(mini))[1]!;
        Assert.Equal((1302L, 205L, 0L, 1L), (spin["cmd"]!.GetValue<long>(), spin["gid"]!.GetValue<long>(), spin["fss"]!.GetValue<long>(), spin["hMG"]!.GetValue<long>()));
        Assert.Equal("[2,3,4,2,3,0,0,0,4,2,2,3,4,2,3]", spin["sbs"]!.ToJsonString());
        Assert.Equal("""[{"lid":0,"iJ":0,"crd":100}]""", spin["wls"]!.ToJsonString());

        // "Kho báu": its table told from the round - a compass holds nothing, a pearl of a round of three bottles 5, each pot its price.
        var round = spin["MG"]!;
        Assert.Equal(
            """[{"id":-1,"b2":0},{"id":0,"b2":5},{"id":1,"b2":60},{"id":2,"b2":100},{"id":3,"b2":120},{"id":4,"b2":180},{"id":5,"b2":250},{"id":6,"b2":400}]""",
            round["stg"]!.ToJsonString());
        var stg = round["stg"]!.AsArray().ToDictionary(item => item!["id"]!.GetValue<long>(), item => item!["b2"]!.GetValue<long>());
        var items = round["items"]!.AsArray().Select(item => item!.GetValue<long>()).ToArray();
        Assert.InRange(items.Length, 3, 5);
        var rate = round["rate"]!.GetValue<long>();
        Assert.Equal(1 + items.Count(item => item == -1), rate);

        // The client's own sum (MIBBonusView.ts:286-289): every item's b2 × the line's stake × the last multiplier; mX adds the lines.
        var m = round["m"]!.GetValue<long>();
        Assert.Equal(items.Sum(item => stg[item]) * 100 * rate, m);
        Assert.Equal(100 + m, spin["mX"]!.GetValue<long>());
        Assert.Null(spin["lsp"]);
        Assert.Null(spin["mgs"]);
        Assert.Equal(Grant - 2_000 + 100 + m, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));

        // Five tridents: the pop names its line with the pool's money - its seed, two spins' 1% - and mX is the whole spin.
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SlotOrderAsync(host, player.PlayerId, ThuyCung, ThuyCungTridents);
        await mini.SendAsync(ThuyCungSpin(100, ThuyCungLines));
        Assert.Equal(
            """[5,{"cmd":1302,"gid":205,"aid":1,"mX":500040,"sbs":[2,3,4,2,3,1,1,1,1,1,2,3,4,2,3],"wls":[{"lid":0,"iJ":1,"crd":500040}],"fss":0}]""",
            (await AnswerAsync(mini)).ToJsonString());
        Assert.Equal(Grant - 2_000 + 100 + m - 2_000 + 500_040, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task Thuy_cungs_trial_moves_nothing_and_its_refusals_name_its_gid_and_reason(bool json)
    {
        await using var host = await HostAsync(settings: LeversOn);
        await OpenThuyCungAsync(host);
        var player = await host.SignUpAsync(json ? "tcref01j" : "tcref01m", "tcrefshow1");
        await using var mini = await MiniGameAsync(host, player, json);

        // The trial: the stake of 10,000 under 1307 (MIBFullScreenGameView.ts:513-515, 636), no money and no row.
        for (var spin = 0; spin < 3; spin++)
        {
            await Task.Delay(SlotCommands.Spins.Interval, Ct);
            await mini.SendAsync(ThuyCungSpin(10_000, ThuyCungLines, trial: true));
            var trial = (await AnswerAsync(mini))[1]!;
            Assert.Equal((1307L, 205L, 15, 0L), (trial["cmd"]!.GetValue<long>(), trial["gid"]!.GetValue<long>(), trial["sbs"]!.AsArray().Count, trial["fss"]!.GetValue<long>()));
            Assert.Null(trial["lsp"]);
            Assert.Null(trial["mgs"]);
        }

        Assert.Equal(Grant, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin"));

        // Refused spins name the game and the reason. An X2 its client never sends is not answered at all, as for every version
        // without one: the next answer is the next spin's (ThuyCungRefusalAsync reads a 1302), and no gamble is written.
        Assert.Equal("Bet không hợp lệ!", await ThuyCungRefusalAsync(mini, ThuyCungSpin(500, ThuyCungLines)));
        Assert.Equal("Bet không hợp lệ!", await ThuyCungRefusalAsync(mini, ThuyCungSpin(100, [20])));
        await mini.SendAsync(Frame(6, "MiniGame", "slotMachinePlugin", new JsonObject { ["cmd"] = BigSlotWire.Gamble, ["gid"] = (long)ThuyCung, ["aid"] = 1 }));
        await DrainAsync(host, player.PlayerId);
        Assert.Equal("Số dư không đủ.", await ThuyCungRefusalAsync(mini, ThuyCungSpin(10_000, ThuyCungLines)));
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(ThuyCung, open: false, "the tests", null, Ct));
        Assert.Equal("Game đang tạm dừng để bảo trì. Vui lòng quay lại sau.", await ThuyCungRefusalAsync(mini, ThuyCungSpin(100, ThuyCungLines)));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_gamble"));
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task A_thuy_cung_jackpot_that_moves_is_pushed_with_its_game_on_every_row(bool json)
    {
        Assert.True(new ThuyCungMachine().Evaluate(ThuyCungBlank, 1_000, ThuyCungLines).IsBlank);
        await using var host = await HostAsync(settings: LeversOn);
        await OpenThuyCungAsync(host);
        var watcher = await host.SignUpAsync(json ? "tcpush1j" : "tcpush1m", "tcpushshow1");
        var spinner = await host.SignUpAsync(json ? "tcpush2j" : "tcpush2m", "tcpushshow2");
        await using var watching = await MiniGameAsync(host, watcher, json);
        await using var spinning = await MiniGameAsync(host, spinner, json);
        await SubscribeThuyCungAsync(watching);

        await SlotOrderAsync(host, spinner.PlayerId, ThuyCung, ThuyCungBlank);
        await spinning.SendAsync(ThuyCungSpin(1_000, ThuyCungLines));
        await spinning.ReceiveAsync();

        Assert.Equal(
            """[5,{"cmd":1304,"gid":205,"Js":[{"gid":205,"J":500000,"aid":1,"b":100},{"gid":205,"J":5000200,"aid":1,"b":1000},{"gid":205,"J":50000000,"aid":1,"b":10000}]}]""",
            (await watching.ReceiveAsync()).ToJsonString());
    }

    private static async Task<JsonArray> SubscribeThuyCungAsync(TestSocket mini)
    {
        await mini.SendAsync(SlotSubscribe(ThuyCung));
        var answer = await AnswerAsync(mini);
        Assert.Equal(1300, answer[1]!["cmd"]!.GetValue<long>());
        return answer;
    }

    private static async Task<string> ThuyCungRefusalAsync(TestSocket mini, JsonArray spin)
    {
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await mini.SendAsync(spin);
        var answer = await AnswerAsync(mini);
        Assert.Equal(1302, answer[1]!["cmd"]!.GetValue<long>());
        Assert.Equal(205, answer[1]!["gid"]!.GetValue<long>());
        return answer[1]!["mgs"]!.GetValue<string>();
    }

    /// <summary>A spin of Thủy Cung as MIBFullScreenGameView.ts:634-644 sends it; the trial stake under 1307.</summary>
    private static JsonArray ThuyCungSpin(long stake, int[] lines, bool trial = false)
    {
        var ls = new JsonArray();
        foreach (var line in lines)
        {
            ls.Add(line);
        }

        return Frame(6, "MiniGame", "slotMachinePlugin", new JsonObject { ["cmd"] = trial ? 1307 : 1302, ["b"] = stake, ["aid"] = 1, ["ls"] = ls, ["gid"] = (long)ThuyCung });
    }

    private static async Task OpenThuyCungAsync(GameHostOverDatabase host) =>
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(ThuyCung, open: true, "the tests", "open for the tests", Ct));
}
