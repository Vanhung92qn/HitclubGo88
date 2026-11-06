using System.Text.Json.Nodes;
using Games.Slots.Avenger;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Slots;
using Platform.Infrastructure.Games;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Tests;

/// <summary>
/// Avenger end to end (docs/HOP-DONG-SLOT-LON.md §13.1): the real game host, a real database, real frames in both codecs, every name
/// as its client reads it (DiabloFullScreenGameView.ts:678-732). What a spin lays is set the way an operator sets it, so the frame can
/// be read to the coin; a stone round's items are drawn, so it is read by the client's own sum.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const short Avenger = AvengerMachine.Gid;

    private const string AvengerSeeds = """{"gid":218,"J":500000,"aid":1,"b":100},{"gid":218,"J":5000000,"aid":1,"b":1000},{"gid":218,"J":50000000,"aid":1,"b":10000}""";

    private static readonly int[] AvengerLines = [.. Enumerable.Range(0, AvengerMachine.LineCount)];

    // sbs, row 0 (the bottom) first. The rows hold Groot, Ant-Man, Hammer, Groot, Ant-Man: no line through them runs past its first reel.
    private static readonly short[] AvengerBlank = [6, 7, 8, 6, 7, 6, 7, 8, 6, 7, 6, 7, 8, 6, 7];

    /// <summary>Three free spin symbols on three rows and reels: five free spins; nothing paid.</summary>
    private static readonly short[] AvengerThreeFree = [14, 7, 8, 6, 7, 6, 7, 14, 6, 7, 6, 7, 8, 6, 14];

    /// <summary>Four gauntlets on four rows and reels: the six stones at rate ×1; nothing paid on a line.</summary>
    private static readonly short[] AvengerFourGauntlets = [13, 7, 8, 6, 7, 6, 7, 13, 6, 7, 6, 13, 8, 6, 13];

    /// <summary>Captain Marvel covering reel 2: Shield runs five on line 1 (the top row) and three on lines 8 and 16 (lid 7, 15).</summary>
    private static readonly short[] AvengerShields = [6, 0, 8, 6, 7, 6, 0, 8, 6, 7, 9, 0, 9, 9, 9];

    /// <summary>Jackpots on the top row of reels 1, 3, 5, both wild reels covered: lid 0, 7 and 15 make the pattern, lid 0 pops.</summary>
    private static readonly short[] AvengerPop = [6, 0, 8, 1, 7, 6, 0, 8, 1, 7, 2, 0, 2, 1, 2];

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task Avengers_subscription_tells_its_twenty_lines_line_one_on_top_its_jackpots_by_game_its_free_spins_and_no_x2(bool json)
    {
        await using var host = await HostAsync(settings: LeversOn);
        await OpenAvengerAsync(host);
        var player = await host.SignUpAsync(json ? "avsub01j" : "avsub01m", "avsubshow1");
        await using var mini = await MiniGameAsync(host, player, json);

        var first = (await SubscribeAvengerAsync(mini))[1]!;
        Assert.Equal(218, first["gid"]!.GetValue<long>());
        var lines = first["ls"]!.AsArray();
        Assert.Equal(20, lines.Count);
        Assert.Equal("""{"lid":0,"poss":[2,2,2,2,2]}""", lines[0]!.ToJsonString());
        Assert.Equal("""{"lid":7,"poss":[2,1,2,1,2]}""", lines[7]!.ToJsonString());
        Assert.Equal("""{"lid":19,"poss":[0,0,2,0,0]}""", lines[19]!.ToJsonString());
        Assert.Equal($"[{AvengerSeeds}]", first["Js"]!.ToJsonString());
        Assert.Equal("[]", first["fss"]!.ToJsonString());
        Assert.Null(first["lss"]);
        Assert.Null(first["taxes"]);

        // Three free spin symbols anywhere: five free spins at the stake, kept on the 20 lines; nothing paid.
        await SlotOrderAsync(host, player.PlayerId, Avenger, AvengerThreeFree);
        await mini.SendAsync(AvengerSpin(100, AvengerLines));
        Assert.Equal(
            """[5,{"cmd":1302,"gid":218,"aid":1,"mX":0,"sbs":[14,7,8,6,7,6,7,14,6,7,6,7,8,6,14],"wls":[],"fss":5}]""",
            (await AnswerAsync(mini)).ToJsonString());
        Assert.Equal(
            """[{"aid":1,"b":100,"fs":5,"ls":[0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19]}]""",
            (await SubscribeAvengerAsync(mini))[1]!["fss"]!.ToJsonString());
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task Avenger_tells_six_stones_its_client_sums_to_m_a_covered_wild_reels_lines_and_a_pop_on_its_line(bool json)
    {
        await using var host = await HostAsync(settings: LeversOn);
        await OpenAvengerAsync(host);
        var player = await host.SignUpAsync(json ? "avspin1j" : "avspin1m", "avspinshow1");
        await using var mini = await MiniGameAsync(host, player, json);

        await SlotOrderAsync(host, player.PlayerId, Avenger, AvengerFourGauntlets);
        await mini.SendAsync(AvengerSpin(100, AvengerLines));
        var spin = (await AnswerAsync(mini))[1]!;
        Assert.Equal((1302L, 218L, 0L, 1L), (spin["cmd"]!.GetValue<long>(), spin["gid"]!.GetValue<long>(), spin["fss"]!.GetValue<long>(), spin["hMG"]!.GetValue<long>()));
        Assert.Equal("[13,7,8,6,7,6,7,13,6,7,6,13,8,6,13]", spin["sbs"]!.ToJsonString());
        Assert.Equal("[]", spin["wls"]!.ToJsonString());

        // The six stones: an item's id is its price in line stakes; the client shows each as rate × the line's stake × b2 and prints m.
        var round = spin["MG"]!;
        Assert.Equal("""[{"id":1,"b2":1},{"id":2,"b2":2},{"id":3,"b2":3},{"id":5,"b2":5},{"id":8,"b2":8}]""", round["stg"]!.ToJsonString());
        var stg = round["stg"]!.AsArray().ToDictionary(item => item!["id"]!.GetValue<long>(), item => item!["b2"]!.GetValue<long>());
        var items = round["items"]!.AsArray().Select(item => item!.GetValue<long>()).ToArray();
        Assert.InRange(items.Length, 3, 6);
        Assert.All(items, item => Assert.Contains(item, stg.Keys));
        Assert.Equal(1L, round["rate"]!.GetValue<long>());

        // The client's own sum (DiabloBonusView.ts:105, 108, 125-133): rate × the line's stake × Σ b2; mX adds the lines, here none.
        var m = round["m"]!.GetValue<long>();
        Assert.Equal(items.Sum(item => stg[item]) * 100, m);
        Assert.Equal(m, spin["mX"]!.GetValue<long>());
        Assert.Null(spin["lsp"]);
        Assert.Null(spin["mgs"]);
        Assert.Equal(Grant - 2_000 + m, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));

        // Captain Marvel's reel covered whole in sbs: Shield five on the top row (line 1, ×150) and three on lid 7 and 15 (×5).
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SlotOrderAsync(host, player.PlayerId, Avenger, AvengerShields);
        await mini.SendAsync(AvengerSpin(100, AvengerLines));
        Assert.Equal(
            """[5,{"cmd":1302,"gid":218,"aid":1,"mX":16000,"sbs":[6,0,8,6,7,6,0,8,6,7,9,0,9,9,9],"wls":[{"lid":0,"iJ":0,"crd":15000},{"lid":7,"iJ":0,"crd":500},{"lid":15,"iJ":0,"crd":500}],"fss":0}]""",
            (await AnswerAsync(mini)).ToJsonString());

        // Jackpot · Wild · Jackpot · Wild · Jackpot: the pop names its line once with the pool's money - its seed, three spins' 1%.
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SlotOrderAsync(host, player.PlayerId, Avenger, AvengerPop);
        await mini.SendAsync(AvengerSpin(100, AvengerLines));
        Assert.Equal(
            """[5,{"cmd":1302,"gid":218,"aid":1,"mX":500060,"sbs":[6,0,8,1,7,6,0,8,1,7,2,0,2,1,2],"wls":[{"lid":0,"iJ":1,"crd":500060}],"fss":0}]""",
            (await AnswerAsync(mini)).ToJsonString());
        Assert.Equal(Grant - 6_000 + m + 16_000 + 500_060, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task Avengers_trial_moves_nothing_and_it_takes_its_twenty_lines_or_no_spin(bool json)
    {
        await using var host = await HostAsync(settings: LeversOn);
        await OpenAvengerAsync(host);
        var player = await host.SignUpAsync(json ? "avref01j" : "avref01m", "avrefshow1");
        await using var mini = await MiniGameAsync(host, player, json);

        // The trial: the stake of 10,000 under 1307 (DiabloFullScreenGameView.ts:537-538), no money and no row.
        for (var spin = 0; spin < 3; spin++)
        {
            await Task.Delay(SlotCommands.Spins.Interval, Ct);
            await mini.SendAsync(AvengerSpin(10_000, AvengerLines, trial: true));
            var trial = (await AnswerAsync(mini))[1]!;
            Assert.Equal((1307L, 218L, 15, 0L), (trial["cmd"]!.GetValue<long>(), trial["gid"]!.GetValue<long>(), trial["sbs"]!.AsArray().Count, trial["fss"]!.GetValue<long>()));
            Assert.True(new AvengerMachine().Accepts([.. trial["sbs"]!.AsArray().Select(cell => (short)cell!.GetValue<long>())]));
            Assert.Null(trial["lsp"]);
            Assert.Null(trial["mgs"]);
        }

        Assert.Equal(Grant, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin"));

        // All 20 lines or no spin (AV9): 19 lines, a line twice, a line it has not. A trial on 19 lines neither. Then the stake, the X2
        // its client never sends (not answered: the next answer is the next spin's), the funds, the switch.
        Assert.Equal("Bet không hợp lệ!", await AvengerRefusalAsync(mini, AvengerSpin(100, [.. Enumerable.Range(0, 19)])));
        Assert.Equal("Bet không hợp lệ!", await AvengerRefusalAsync(mini, AvengerSpin(100, [.. Enumerable.Range(0, 19), 0])));
        Assert.Equal("Bet không hợp lệ!", await AvengerRefusalAsync(mini, AvengerSpin(100, [.. Enumerable.Range(1, 20)])));
        Assert.Equal("Bet không hợp lệ!", await AvengerRefusalAsync(mini, AvengerSpin(10_000, [.. Enumerable.Range(0, 19)], trial: true), 1307));
        Assert.Equal("Bet không hợp lệ!", await AvengerRefusalAsync(mini, AvengerSpin(500, AvengerLines)));
        await mini.SendAsync(Frame(6, "MiniGame", "slotMachinePlugin", new JsonObject { ["cmd"] = BigSlotWire.Gamble, ["gid"] = (long)Avenger, ["aid"] = 1 }));
        await DrainAsync(host, player.PlayerId);
        Assert.Equal("Số dư không đủ.", await AvengerRefusalAsync(mini, AvengerSpin(10_000, AvengerLines)));
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(Avenger, open: false, "the tests", null, Ct));
        Assert.Equal("Game đang tạm dừng để bảo trì. Vui lòng quay lại sau.", await AvengerRefusalAsync(mini, AvengerSpin(100, AvengerLines)));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin"));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_gamble"));
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task An_avenger_jackpot_that_moves_is_pushed_with_its_game_on_every_row(bool json)
    {
        Assert.True(new AvengerMachine().Evaluate(AvengerBlank, 1_000, AvengerLines).IsBlank);
        await using var host = await HostAsync(settings: LeversOn);
        await OpenAvengerAsync(host);
        var watcher = await host.SignUpAsync(json ? "avpush1j" : "avpush1m", "avpushshow1");
        var spinner = await host.SignUpAsync(json ? "avpush2j" : "avpush2m", "avpushshow2");
        await using var watching = await MiniGameAsync(host, watcher, json);
        await using var spinning = await MiniGameAsync(host, spinner, json);
        await SubscribeAvengerAsync(watching);

        await SlotOrderAsync(host, spinner.PlayerId, Avenger, AvengerBlank);
        await spinning.SendAsync(AvengerSpin(1_000, AvengerLines));
        await spinning.ReceiveAsync();

        Assert.Equal(
            """[5,{"cmd":1304,"gid":218,"Js":[{"gid":218,"J":500000,"aid":1,"b":100},{"gid":218,"J":5000200,"aid":1,"b":1000},{"gid":218,"J":50000000,"aid":1,"b":10000}]}]""",
            (await watching.ReceiveAsync()).ToJsonString());
    }

    private static async Task<JsonArray> SubscribeAvengerAsync(TestSocket mini)
    {
        await mini.SendAsync(SlotSubscribe(Avenger));
        var answer = await AnswerAsync(mini);
        Assert.Equal(1300, answer[1]!["cmd"]!.GetValue<long>());
        return answer;
    }

    private static async Task<string> AvengerRefusalAsync(TestSocket mini, JsonArray spin, long command = 1302)
    {
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await mini.SendAsync(spin);
        var answer = await AnswerAsync(mini);
        Assert.Equal(command, answer[1]!["cmd"]!.GetValue<long>());
        Assert.Equal(218, answer[1]!["gid"]!.GetValue<long>());
        return answer[1]!["mgs"]!.GetValue<string>();
    }

    /// <summary>A spin of Avenger as DiabloFullScreenGameView.ts:535-545 sends it; the trial stake under 1307.</summary>
    private static JsonArray AvengerSpin(long stake, int[] lines, bool trial = false)
    {
        var ls = new JsonArray();
        foreach (var line in lines)
        {
            ls.Add(line);
        }

        return Frame(6, "MiniGame", "slotMachinePlugin", new JsonObject { ["cmd"] = trial ? 1307 : 1302, ["b"] = stake, ["aid"] = 1, ["ls"] = ls, ["gid"] = (long)Avenger });
    }

    private static async Task OpenAvengerAsync(GameHostOverDatabase host) =>
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(Avenger, open: true, "the tests", "open for the tests", Ct));
}
