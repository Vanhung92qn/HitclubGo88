using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.ThanTai.Classic;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Slots;
using Platform.Infrastructure.Games;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Tests;

/// <summary>
/// Thần Tài end to end (docs/HOP-DONG-SLOT-LON.md): the real game host, a real database, real frames in both codecs, every name
/// as the client reads it. What a spin lays is set the way an operator sets it, so the frame can be read to the coin; X2's picks
/// are drawn, so a test that needs a win plays until one comes (a loss each time is one chance in a million over twenty).
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const short ThanTai = ThanTaiClassicMachine.Gid;

    private const string ThanTaiSeeds = """{"gid":204,"J":500000,"aid":1,"b":100},{"gid":204,"J":5000000,"aid":1,"b":1000},{"gid":204,"J":50000000,"aid":1,"b":10000}""";

    private static readonly int[] ThanTaiLines = [.. Enumerable.Range(0, 25)];
    private static readonly int[] ThanTaiTenLines = [.. Enumerable.Range(0, 10)];
    private static readonly short[] ThanTaiAces = [7, 6, 8, 8, 8, 5, 5, 5, 5, 5, 7, 6, 8, 8, 8];
    private static readonly short[] ThanTaiBlank = [7, 6, 8, 8, 8, 7, 6, 8, 8, 8, 7, 6, 8, 8, 8];
    private static readonly short[] ThanTaiScatters = [7, 6, 8, 9, 8, 7, 6, 8, 8, 8, 7, 6, 9, 8, 9];
    private static readonly short[] ThanTaiCats = [7, 6, 8, 10, 8, 7, 6, 8, 8, 8, 7, 6, 10, 8, 10];

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task Than_tais_subscription_tells_its_lines_its_jackpots_by_game_its_free_spins_and_its_x2(bool json)
    {
        await using var host = await HostAsync(settings: LeversOn);
        await OpenThanTaiAsync(host);
        var player = await host.SignUpAsync(json ? "ttsub01j" : "ttsub01m", "ttsubshow1");
        await using var mini = await MiniGameAsync(host, player, json);

        var first = (await SubscribeThanTaiAsync(mini))[1]!;
        Assert.Equal(204, first["gid"]!.GetValue<long>());
        var lines = first["ls"]!.AsArray();
        Assert.Equal(25, lines.Count);
        Assert.Equal("""{"lid":0,"poss":[1,1,1,1,1]}""", lines[0]!.ToJsonString());
        Assert.Equal("""{"lid":7,"poss":[2,2,1,0,0]}""", lines[7]!.ToJsonString());
        Assert.Equal("""{"lid":24,"poss":[0,2,0,2,0]}""", lines[24]!.ToJsonString());
        Assert.Equal($"[{ThanTaiSeeds}]", first["Js"]!.ToJsonString());
        Assert.Equal("[]", first["fss"]!.ToJsonString());
        Assert.Equal("[]", first["lss"]!.ToJsonString());
        Assert.Equal("""[{"aid":1,"tax":0.02}]""", first["taxes"]!.ToJsonString());
        Assert.Null(first["as"]);

        // Three scatters on ten lines: the free spins at the stake, and the lines they play.
        await SlotOrderAsync(host, player.PlayerId, ThanTai, ThanTaiScatters);
        await mini.SendAsync(ThanTaiSpin(100, ThanTaiTenLines));
        await AnswerAsync(mini);
        Assert.Equal("""[{"aid":1,"b":100,"fs":3,"ls":[0,1,2,3,4,5,6,7,8,9]}]""", (await SubscribeThanTaiAsync(mini))[1]!["fss"]!.ToJsonString());

        // A gamble that plays is reopened at once: gs, and the credit it holds.
        var credit = await WinAPickAsync(host, mini, player.PlayerId);
        Assert.Equal($$"""[{"ex2":true,"m":{{credit}},"gs":true}]""", (await SubscribeThanTaiAsync(mini))[1]!["lss"]!.ToJsonString());
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task Than_tai_tells_a_spin_with_each_lines_money_its_free_spins_its_bonus_round_and_its_x2(bool json)
    {
        await using var host = await HostAsync(settings: LeversOn);
        await OpenThanTaiAsync(host);
        var player = await host.SignUpAsync(json ? "ttspin1j" : "ttspin1m", "ttspinshow1");
        await using var mini = await MiniGameAsync(host, player, json);

        await SlotOrderAsync(host, player.PlayerId, ThanTai, ThanTaiAces);
        await mini.SendAsync(ThanTaiSpin(100, ThanTaiLines));
        Assert.Equal(
            """[5,{"cmd":1302,"gid":204,"aid":1,"mX":15000,"sbs":[7,6,8,8,8,5,5,5,5,5,7,6,8,8,8],"wls":[{"lid":0,"iJ":0,"crd":15000}],"fss":0,"lsp":{"ex2":true,"m":15000,"gs":false}}]""",
            (await AnswerAsync(mini)).ToJsonString());
        Assert.Equal(Grant - 2_500 + 15_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));

        await SlotOrderAsync(host, player.PlayerId, ThanTai, ThanTaiScatters);
        await mini.SendAsync(ThanTaiSpin(100, ThanTaiTenLines));
        Assert.Equal(
            """[5,{"cmd":1302,"gid":204,"aid":1,"mX":0,"sbs":[7,6,8,9,8,7,6,8,8,8,7,6,9,8,9],"wls":[],"fss":3}]""",
            (await AnswerAsync(mini)).ToJsonString());

        // The free spin plays the ten lines that won it, whatever the client names, and costs nothing.
        var before = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct);
        await SlotOrderAsync(host, player.PlayerId, ThanTai, ThanTaiCats);
        await mini.SendAsync(ThanTaiSpin(100, ThanTaiLines));
        var bonus = (await AnswerAsync(mini))[1]!;
        Assert.Equal(2, bonus["fss"]!.GetValue<long>());
        Assert.Equal(1, bonus["hMG"]!.GetValue<long>());
        var round = bonus["MG"]!;
        var stg = round["stg"]!.AsArray().ToDictionary(item => item!["id"]!.GetValue<long>(), item => item!["b2"]!.GetValue<long>());
        Assert.Equal(6, stg.Count);
        var items = round["items"]!.AsArray().Select(item => item!.GetValue<long>()).ToArray();
        Assert.Equal(0, items[^1]);
        var rate = round["rate"]!.GetValue<long>();
        Assert.InRange(rate, 1, 3);

        // The client's own sum (ASBonusView.ts:204-207), on the total bet of the lines the spin played: ten lines of 100.
        var m = round["m"]!.GetValue<long>();
        Assert.Equal(items.Sum(item => stg[item]) * 1_000 * rate, m);
        Assert.Equal(m, bonus["mX"]!.GetValue<long>());
        Assert.Equal(before + m, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Null(bonus["mgs"]);
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task Than_tais_pop_names_its_line_with_the_pools_money_and_offers_no_x2(bool json)
    {
        await using var host = await HostAsync(settings: LeversOn);
        await OpenThanTaiAsync(host);
        var player = await host.SignUpAsync(json ? "ttpop01j" : "ttpop01m", "ttpopshow1");
        await using var mini = await MiniGameAsync(host, player, json);

        await SlotOrderAsync(host, player.PlayerId, ThanTai, null);
        await mini.SendAsync(ThanTaiSpin(100, ThanTaiLines));
        var pop = (await AnswerAsync(mini))[1]!;

        var popped = Assert.Single(pop["wls"]!.AsArray(), line => line!["iJ"]!.GetValue<long>() == 1)!;
        Assert.True(popped["crd"]!.GetValue<long>() >= 500_000);
        Assert.True(pop["mX"]!.GetValue<long>() >= popped["crd"]!.GetValue<long>());
        Assert.Null(pop["lsp"]);
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task An_x2_pick_answers_iid_and_crd_and_a_stop_pays_the_wallet_and_answers_nothing(bool json)
    {
        await using var host = await HostAsync(settings: LeversOn);
        await OpenThanTaiAsync(host);
        var player = await host.SignUpAsync(json ? "ttx2a01j" : "ttx2a01m", "ttx2show1");
        await using var mini = await MiniGameAsync(host, player, json);

        var credit = await WinAPickAsync(host, mini, player.PlayerId);
        var wallet = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct);

        await mini.SendAsync(ThanTaiFrame(1309));

        // Ordered on the socket: the subscription's answer comes once the stop was served, and the stop had none of its own.
        var after = await SubscribeThanTaiAsync(mini);
        Assert.Equal(1300, after[1]!["cmd"]!.GetValue<long>());
        Assert.Equal("[]", after[1]!["lss"]!.ToJsonString());
        Assert.Equal(wallet + credit, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));

        // Nothing left to gamble: the window closes on a word.
        await Task.Delay(TimeSpan.FromMilliseconds(1_100), Ct);
        await mini.SendAsync(ThanTaiFrame(1306));
        Assert.Equal(
            """[5,{"cmd":1306,"gid":204,"mgs":"Không còn tiền thắng để X2."}]""",
            System.Text.Json.JsonSerializer.Serialize(await AnswerAsync(mini), Unescaped));
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task A_lost_pick_answers_iid_one_and_the_win_is_the_houses(bool json)
    {
        await using var host = await HostAsync(settings: LeversOn);
        await OpenThanTaiAsync(host);
        await GambleLoseAsync(host, 10_000);
        var player = await host.SignUpAsync(json ? "ttx2b01j" : "ttx2b01m", "ttx2show2");
        await using var mini = await MiniGameAsync(host, player, json);
        await SlotOrderAsync(host, player.PlayerId, ThanTai, ThanTaiAces);
        await mini.SendAsync(ThanTaiSpin(100, ThanTaiLines));
        await AnswerAsync(mini);

        await mini.SendAsync(ThanTaiFrame(1306));

        Assert.Equal("""[5,{"cmd":1306,"gid":204,"iid":1,"crd":0}]""", (await AnswerAsync(mini)).ToJsonString());
        Assert.Equal(Grant - 2_500, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task A_spin_pays_an_open_x2_into_the_wallet_before_it_spins(bool json)
    {
        await using var host = await HostAsync(settings: LeversOn);
        await OpenThanTaiAsync(host);
        var player = await host.SignUpAsync(json ? "ttx2c01j" : "ttx2c01m", "ttx2show3");
        await using var mini = await MiniGameAsync(host, player, json);
        var credit = await WinAPickAsync(host, mini, player.PlayerId);
        var wallet = await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct);

        // The window was closed with its X: nothing told the server. The next spin settles it first.
        await SlotOrderAsync(host, player.PlayerId, ThanTai, ThanTaiBlank);
        await mini.SendAsync(ThanTaiSpin(100, ThanTaiLines));
        Assert.Equal(0, (await AnswerAsync(mini))[1]!["mX"]!.GetValue<long>());

        Assert.Equal(wallet + credit - 2_500, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(2L, await host.Db.ScalarAsync<long>("SELECT collected_by::bigint FROM game.slot_gamble WHERE status = 3"));
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task A_trial_spin_answers_as_1307_wins_every_kind_and_moves_nothing(bool json)
    {
        await using var host = await HostAsync(settings: LeversOn);
        await OpenThanTaiAsync(host);
        var player = await host.SignUpAsync(json ? "tttrial1j" : "tttrial1m", "tttrialshow1");
        await using var mini = await MiniGameAsync(host, player, json);

        await TrialUntilEveryKindAsync(mini, () => ThanTaiSpin(10_000, ThanTaiLines, trial: true), new ThanTaiClassicMachine(), 10_000);

        // Free spins held, then 1300: the trial starts afresh, and the next trial is no spin of them (a fresh award is 3, 6 or 18).
        long held = 0;
        for (var request = 0; request < 30 && held == 0; request++)
        {
            await Task.Delay(SlotCommands.Spins.Interval, Ct);
            await mini.SendAsync(ThanTaiSpin(10_000, ThanTaiLines, trial: true));
            held = (await AnswerAsync(mini))[1]!["fss"]!.GetValue<long>();
        }

        Assert.InRange(held, 2, 18);
        await SubscribeThanTaiAsync(mini);
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await mini.SendAsync(ThanTaiSpin(10_000, ThanTaiLines, trial: true));
        Assert.NotEqual(held - 1, (await AnswerAsync(mini))[1]!["fss"]!.GetValue<long>());

        Assert.Equal(Grant, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin"));

        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(ThanTai, open: false, "the tests", null, Ct));
        await Task.Delay(SlotBoard.Every + SlotBoard.Every, Ct);
        await mini.SendAsync(ThanTaiSpin(10_000, ThanTaiLines, trial: true));
        Assert.Equal(
            """[5,{"cmd":1307,"gid":204,"mgs":"Game đang tạm dừng để bảo trì. Vui lòng quay lại sau."}]""",
            System.Text.Json.JsonSerializer.Serialize(await AnswerAsync(mini), Unescaped));
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task Than_tais_refused_spins_are_answered_with_its_gid_and_reason(bool json)
    {
        await using var host = await HostAsync(settings: LeversOn);
        await OpenThanTaiAsync(host);
        var player = await host.SignUpAsync(json ? "ttref01j" : "ttref01m", "ttrefshow1");
        await using var mini = await MiniGameAsync(host, player, json);

        Assert.Equal("Bet không hợp lệ!", await ThanTaiRefusalAsync(mini, ThanTaiSpin(500, ThanTaiLines)));
        Assert.Equal("Bet không hợp lệ!", await ThanTaiRefusalAsync(mini, ThanTaiSpin(100, [25])));
        await DrainAsync(host, player.PlayerId);
        Assert.Equal("Số dư không đủ.", await ThanTaiRefusalAsync(mini, ThanTaiSpin(10_000, ThanTaiLines)));
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(ThanTai, open: false, "the tests", null, Ct));
        Assert.Equal("Game đang tạm dừng để bảo trì. Vui lòng quay lại sau.", await ThanTaiRefusalAsync(mini, ThanTaiSpin(100, ThanTaiLines)));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin"));
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task A_than_tai_jackpot_that_moves_is_pushed_with_its_game_on_every_row(bool json)
    {
        await using var host = await HostAsync(settings: LeversOn);
        await OpenThanTaiAsync(host);
        var watcher = await host.SignUpAsync(json ? "ttpush1j" : "ttpush1m", "ttpushshow1");
        var spinner = await host.SignUpAsync(json ? "ttpush2j" : "ttpush2m", "ttpushshow2");
        await using var watching = await MiniGameAsync(host, watcher, json);
        await using var spinning = await MiniGameAsync(host, spinner, json);
        await SubscribeThanTaiAsync(watching);

        await SlotOrderAsync(host, spinner.PlayerId, ThanTai, ThanTaiBlank);
        await spinning.SendAsync(ThanTaiSpin(1_000, ThanTaiLines));
        await spinning.ReceiveAsync();

        Assert.Equal(
            """[5,{"cmd":1304,"gid":204,"Js":[{"gid":204,"J":500000,"aid":1,"b":100},{"gid":204,"J":5000250,"aid":1,"b":1000},{"gid":204,"J":50000000,"aid":1,"b":10000}]}]""",
            (await watching.ReceiveAsync()).ToJsonString());
    }

    /// <summary>A winning spin, then picks until one wins (each loss needs a new win to gamble): the credit the winning pick left.</summary>
    private static async Task<long> WinAPickAsync(GameHostOverDatabase host, TestSocket mini, long playerId)
    {
        for (var attempt = 0; attempt < 20; attempt++)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(1_100), Ct);
            await SlotOrderAsync(host, playerId, ThanTai, ThanTaiAces);
            await mini.SendAsync(ThanTaiSpin(100, ThanTaiLines));
            var spin = (await AnswerAsync(mini))[1]!;
            Assert.Equal(1302, spin["cmd"]!.GetValue<long>());
            await mini.SendAsync(ThanTaiFrame(1306));
            var pick = (await AnswerAsync(mini))[1]!;
            Assert.Equal(1306, pick["cmd"]!.GetValue<long>());
            if (pick["iid"]!.GetValue<long>() == 0)
            {
                var credit = pick["crd"]!.GetValue<long>();
                Assert.Equal(spin["mX"]!.GetValue<long>() * 198 / 100, credit);
                return credit;
            }

            Assert.Equal(0, pick["crd"]!.GetValue<long>());
        }

        throw new InvalidOperationException("Twenty picks lost in a row.");
    }

    /// <summary>
    /// The next answer on a socket: one that follows Thần Tài is also pushed a 1304 whenever a pool moves, before or after any
    /// answer (the pump reads the pools on its own beat), so those are passed over here and read where a test means them.
    /// </summary>
    private static async Task<JsonArray> AnswerAsync(TestSocket socket)
    {
        while (true)
        {
            var frame = await socket.ReceiveAsync();
            if (frame[1]?["cmd"]?.GetValue<long>() != SlotWire.Jackpots)
            {
                return frame;
            }
        }
    }

    /// <summary>
    /// Trial spins of a big slot until every kind the version shows has come (docs/THIET-KE-SLOT-LON.md §19, CT1) and the free spins
    /// one awarded are spun: each answer a 1307 of the game with money on screen, the free spins counted down by the trials after the
    /// award (CT1b), no two kinds in a row alike. Returns the kinds in the order they came ("free spin" for each of the free spins).
    /// </summary>
    private static async Task<List<string>> TrialUntilEveryKindAsync(TestSocket mini, Func<JsonArray> spin, ISlotMachine machine, long stake)
    {
        var kinds = new List<string>();
        long held = 0;
        for (var request = 0; request < 120 && (held > 0 || kinds.Where(kind => kind != "free spin").Distinct().Count() < 5); request++)
        {
            await Task.Delay(SlotCommands.Spins.Interval, Ct);
            await mini.SendAsync(spin());
            var trial = (await AnswerAsync(mini))[1]!;
            Assert.Equal((1307L, (long)machine.GameId, 15), (trial["cmd"]!.GetValue<long>(), trial["gid"]!.GetValue<long>(), trial["sbs"]!.AsArray().Count));
            Assert.Null(trial["mgs"]);
            Assert.Null(trial["lsp"]);
            var paid = trial["mX"]!.GetValue<long>();
            var left = trial["fss"]!.GetValue<long>();
            Assert.True(paid > 0, $"trial {request} shows no money: {trial.ToJsonString()}");
            string kind;
            if (held > 0)
            {
                Assert.Equal(held - 1, left);
                kind = "free spin";
            }
            else
            {
                kind = left > 0 ? "free spins"
                    : trial["wls"]!.AsArray().Any(line => line!["iJ"]!.GetValue<long>() == 1) ? "jackpot"
                    : trial["hMG"] is not null ? "bonus"
                    : paid >= TrialDraw.BigWinStakes * stake ? "big win"
                    : "win";
                Assert.True(machine.Accepts([.. trial["sbs"]!.AsArray().Select(cell => (short)cell!.GetValue<long>())]));
            }

            kinds.Add(kind);
            held = left;
        }

        var dealt = kinds.Where(kind => kind != "free spin").ToList();
        Assert.Equal(["big win", "bonus", "free spins", "jackpot", "win"], dealt.Distinct().Order(StringComparer.Ordinal));
        Assert.All(dealt.Zip(dealt.Skip(1)), pair => Assert.NotEqual(pair.First, pair.Second));
        Assert.Contains("free spin", kinds);
        Assert.Equal(0, held);
        return kinds;
    }

    private static async Task<JsonArray> SubscribeThanTaiAsync(TestSocket mini)
    {
        await mini.SendAsync(SlotSubscribe(ThanTai));
        var answer = await AnswerAsync(mini);
        Assert.Equal(1300, answer[1]!["cmd"]!.GetValue<long>());
        return answer;
    }

    private static async Task<string> ThanTaiRefusalAsync(TestSocket mini, JsonArray spin)
    {
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await mini.SendAsync(spin);
        var answer = await AnswerAsync(mini);
        Assert.Equal(1302, answer[1]!["cmd"]!.GetValue<long>());
        Assert.Equal(204, answer[1]!["gid"]!.GetValue<long>());
        return answer[1]!["mgs"]!.GetValue<string>();
    }

    /// <summary>A spin of Than Tai as ASFullScreenGameView.ts:582-592 sends it; the trial stake under 1307.</summary>
    private static JsonArray ThanTaiSpin(long stake, int[] lines, bool trial = false)
    {
        var ls = new JsonArray();
        foreach (var line in lines)
        {
            ls.Add(line);
        }

        return Frame(6, "MiniGame", "slotMachinePlugin", new JsonObject { ["cmd"] = trial ? 1307 : 1302, ["b"] = stake, ["aid"] = 1, ["ls"] = ls, ["gid"] = (long)ThanTai });
    }

    /// <summary>1306 or 1309 as ASX2View.ts:110-119, 213-223 send them.</summary>
    private static JsonArray ThanTaiFrame(long command) =>
        Frame(6, "MiniGame", "slotMachinePlugin", new JsonObject { ["cmd"] = command, ["gid"] = (long)ThanTai, ["aid"] = 1 });

    private static async Task OpenThanTaiAsync(GameHostOverDatabase host) =>
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(ThanTai, open: true, "the tests", "open for the tests", Ct));

    private static async Task GambleLoseAsync(GameHostOverDatabase host, int bp)
    {
        await using var lever = host.Db.Admin.CreateCommand(
            "INSERT INTO game.slot_lever (game_id, gamble_lose_bp, changed_by) VALUES ($1, $2, 'the tests') ON CONFLICT (game_id) DO UPDATE SET gamble_lose_bp = $2");
        lever.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = ThanTai });
        lever.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Integer, Value = bp });
        await lever.ExecuteNonQueryAsync(Ct);
    }
}
