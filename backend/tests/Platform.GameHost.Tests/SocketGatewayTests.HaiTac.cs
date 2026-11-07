using System.Text.Json.Nodes;
using Games.Slots;
using Games.Slots.HaiTac;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Platform.Core.Ledger;
using Platform.GameHost.Games.Slots;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Slots;
using Platform.Infrastructure.Ledger;
using Platform.Protocol.Slots;

namespace Platform.GameHost.Tests;

/// <summary>
/// Hải Tặc end to end (docs/HOP-DONG-SLOT-LON.md §12.1): the real game host, a real database, real frames in both codecs, every name as its
/// client reads it (BigCityFullScreenGameView.ts:775-852). A paid spin is laid the way an operator lays it; a free spin takes no order
/// (docs/THIET-KE-SLOT-LON.md HT15), so where a chain is told the host's store draws from grids laid cell by cell.
/// </summary>
public sealed partial class SocketGatewayTests
{
    private const short HaiTac = HaiTacMachine.Gid;

    private const string HaiTacSeeds = """{"gid":217,"J":5000000,"aid":1,"b":1000},{"gid":217,"J":50000000,"aid":1,"b":10000},{"gid":217,"J":500000000,"aid":1,"b":100000}""";

    private static readonly int[] HaiTacLines = [.. Enumerable.Range(0, HaiTacMachine.LineCount)];

    // sbs, row 0 (the bottom) first; codes 0 Wild · 1 Jackpot · 2 A · 6 10 · 7 9 · 8 8 · 9 Free · 10 Bonus. Nines and Tens run on no line.

    /// <summary>Four Free symbols, bottom reels 1, 3, 5 and top reel 1: a chain of 8 at ×1; nothing paid.</summary>
    private static readonly short[] HaiTacFourFree = [9, 6, 9, 6, 9, 6, 8, 7, 8, 6, 9, 6, 7, 6, 7];

    /// <summary>A fifth on the top row's reel 5: the chain at ×2.</summary>
    private static readonly short[] HaiTacFiveFree = [9, 6, 9, 6, 9, 6, 8, 7, 8, 6, 9, 6, 7, 6, 9];

    /// <summary>Three Bonus symbols on the bottom row: "Tìm Báu Vật", doors 1-2-3; nothing paid on a line.</summary>
    private static readonly short[] HaiTacThreeFlasks = [10, 6, 10, 6, 10, 6, 8, 7, 8, 6, 7, 6, 7, 6, 7];

    /// <summary>Five Aces on the middle row: line 1 pays 200 line stakes, lines 16 and 17 (lid 15, 16) Ace · Ace 2 each.</summary>
    private static readonly short[] HaiTacAces = [7, 6, 7, 6, 7, 2, 2, 2, 2, 2, 7, 6, 7, 6, 7];

    /// <summary>Five Jackpots on the middle row: line 1 pops; lines 16 and 17 run Jackpot · Jackpot, 5 line stakes each.</summary>
    private static readonly short[] HaiTacPop = [7, 6, 7, 6, 7, 1, 1, 1, 1, 1, 7, 6, 7, 6, 7];

    /// <summary>A free spin's rows: coin · pouch · book · coin · pouch (codes 6, 7, 4, 6, 7), Wilds laid on reels 2 and 3 of the middle row.</summary>
    private static readonly short[] HaiTacFreeTwoWilds = [6, 7, 4, 6, 7, 6, 0, 0, 6, 7, 6, 7, 4, 6, 7];

    /// <summary>The same rows with no Wild laid.</summary>
    private static readonly short[] HaiTacFreePlain = [6, 7, 4, 6, 7, 6, 7, 4, 6, 7, 6, 7, 4, 6, 7];

    /// <summary>Either, as shown and paid once reels 2 and 3 are Wild: coin · Wild · Wild · coin, four coins on every line.</summary>
    private static readonly short[] HaiTacFreeStuck = [6, 0, 0, 6, 7, 6, 0, 0, 6, 7, 6, 0, 0, 6, 7];

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task Hai_tacs_subscription_tells_its_twenty_five_lines_line_one_the_middle_row_its_jackpots_by_game_and_its_x2(bool json)
    {
        await using var host = await HostAsync(settings: LeversOn);
        await OpenHaiTacAsync(host);
        var player = await host.SignUpAsync(json ? "htsub01j" : "htsub01m", "htsubshow1");
        await using var mini = await MiniGameAsync(host, player, json);

        var first = (await SubscribeHaiTacAsync(mini))[1]!;
        Assert.Equal(217, first["gid"]!.GetValue<long>());
        var lines = first["ls"]!.AsArray();
        Assert.Equal(25, lines.Count);
        Assert.Equal("""{"lid":0,"poss":[1,1,1,1,1]}""", lines[0]!.ToJsonString());
        Assert.Equal("""{"lid":1,"poss":[2,2,2,2,2]}""", lines[1]!.ToJsonString());
        Assert.Equal("""{"lid":3,"poss":[0,1,2,1,0]}""", lines[3]!.ToJsonString());
        Assert.Equal("""{"lid":21,"poss":[1,2,0,2,1]}""", lines[21]!.ToJsonString());
        Assert.Equal("""{"lid":22,"poss":[1,0,2,0,1]}""", lines[22]!.ToJsonString());
        Assert.Equal($"[{HaiTacSeeds}]", first["Js"]!.ToJsonString());
        Assert.Equal("[]", first["fss"]!.ToJsonString());
        Assert.Equal("[]", first["lss"]!.ToJsonString());
        Assert.Equal("""[{"aid":1,"tax":0.02}]""", first["taxes"]!.ToJsonString());

        // Four Free symbols anywhere: a chain of eight at the stake, kept on the 25 lines; nothing paid.
        await SlotOrderAsync(host, player.PlayerId, HaiTac, HaiTacFourFree);
        await mini.SendAsync(HaiTacSpin(1_000, HaiTacLines));
        Assert.Equal(
            """[5,{"cmd":1302,"gid":217,"aid":1,"mX":0,"sbs":[9,6,9,6,9,6,8,7,8,6,9,6,7,6,7],"wls":[],"fss":8}]""",
            (await AnswerAsync(mini)).ToJsonString());
        Assert.Equal(
            """[{"aid":1,"b":1000,"fs":8,"ls":[0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20,21,22,23,24]}]""",
            (await SubscribeHaiTacAsync(mini))[1]!["fss"]!.ToJsonString());
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task Hai_tac_tells_a_chain_of_five_free_spin_by_spin_its_stuck_reels_in_sbs_and_every_line_doubled(bool json)
    {
        var draws = new HaiTacDraws();
        await using var host = await HostAsync(settings: LeversOn, services: services => services.AddSingleton(provider => new SlotSpinStore(
            provider.GetRequiredService<NpgsqlDataSource>(),
            provider.GetRequiredService<PostgresLedger>(),
            provider.GetRequiredService<TimeProvider>(),
            draws,
            provider.GetRequiredService<IConfiguration>())));
        await OpenHaiTacAsync(host);
        var player = await host.SignUpAsync(json ? "htfree1j" : "htfree1m", "htfreeshow1");
        await using var mini = await MiniGameAsync(host, player, json);

        await SlotOrderAsync(host, player.PlayerId, HaiTac, HaiTacFiveFree);
        await mini.SendAsync(HaiTacSpin(1_000, HaiTacLines));
        Assert.Equal(
            """[5,{"cmd":1302,"gid":217,"aid":1,"mX":0,"sbs":[9,6,9,6,9,6,8,7,8,6,9,6,7,6,9],"wls":[],"fss":8}]""",
            (await AnswerAsync(mini)).ToJsonString());

        // Wilds laid on reels 2 and 3 cover them; the next spin, laid with none, shows them stuck: four coins on every line, 80 line stakes,
        // twice. Nothing on the wire says ×2 or stuck: sbs, crd and mX say it.
        foreach (var (laid, left) in new[] { (HaiTacFreeTwoWilds, 7L), (HaiTacFreePlain, 6L) })
        {
            await Task.Delay(SlotCommands.Spins.Interval, Ct);
            draws.Lay(HaiTacMachine.FreeReels, laid);
            await mini.SendAsync(HaiTacSpin(1_000, HaiTacLines));
            var free = (await AnswerAsync(mini))[1]!;
            Assert.Equal((1302L, 217L, left, 4_000_000L), (free["cmd"]!.GetValue<long>(), free["gid"]!.GetValue<long>(), free["fss"]!.GetValue<long>(), free["mX"]!.GetValue<long>()));
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(HaiTacFreeStuck), free["sbs"]!.ToJsonString());
            Assert.Equal(
                HaiTacLines.Select(lid => $$"""{"lid":{{lid}},"iJ":0,"crd":160000}"""),
                free["wls"]!.AsArray().Select(line => line!.ToJsonString()));
            Assert.Equal("""{"ex2":true,"m":4000000,"gs":false}""", free["lsp"]!.ToJsonString());
        }

        Assert.Equal(Grant - 25_000 + 8_000_000, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal("6|2,6|2", await host.Db.ScalarAsync<string>("SELECT string_agg(sticky_reels || '|' || multiplier, ',' ORDER BY id) FROM game.slot_spin WHERE free_spin"));
        Assert.Equal(0, draws.Left);
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task Hai_tac_tells_a_treasure_hunt_its_client_sums_to_m_and_a_pop_on_its_line_with_no_x2(bool json)
    {
        await using var host = await HostAsync(settings: LeversOn);
        await OpenHaiTacAsync(host);
        var player = await host.SignUpAsync(json ? "htspin1j" : "htspin1m", "htspinshow1");
        await using var mini = await MiniGameAsync(host, player, json);

        await SlotOrderAsync(host, player.PlayerId, HaiTac, HaiTacThreeFlasks);
        await mini.SendAsync(HaiTacSpin(1_000, HaiTacLines));
        var spin = (await AnswerAsync(mini))[1]!;
        Assert.Equal((1302L, 217L, 0L, 1L), (spin["cmd"]!.GetValue<long>(), spin["gid"]!.GetValue<long>(), spin["fss"]!.GetValue<long>(), spin["hMG"]!.GetValue<long>()));
        Assert.Equal("[10,6,10,6,10,6,8,7,8,6,7,6,7,6,7]", spin["sbs"]!.ToJsonString());
        Assert.Equal("[]", spin["wls"]!.ToJsonString());

        // Gold, then the skull (b2 0) last; the client shows each item as b2 × the total bet and prints Σ "x" rate "=" m.
        var round = spin["MG"]!;
        Assert.Equal("""[{"id":1,"b2":1},{"id":2,"b2":2},{"id":3,"b2":3},{"id":4,"b2":5},{"id":5,"b2":10},{"id":0,"b2":0}]""", round["stg"]!.ToJsonString());
        var stg = round["stg"]!.AsArray().ToDictionary(item => item!["id"]!.GetValue<long>(), item => item!["b2"]!.GetValue<long>());
        var items = round["items"]!.AsArray().Select(item => item!.GetValue<long>()).ToArray();
        Assert.Equal(0, items[^1]);
        Assert.DoesNotContain(0L, items[..^1]);
        Assert.InRange(items.Length, 3, 9);
        var rate = round["rate"]!.GetValue<long>();
        Assert.InRange(rate, 1, 3);
        var m = round["m"]!.GetValue<long>();
        Assert.Equal(rate * 25_000 * items.Sum(item => stg[item]), m);
        Assert.Equal(m, spin["mX"]!.GetValue<long>());
        Assert.Equal($$"""{"ex2":true,"m":{{m}},"gs":false}""", spin["lsp"]!.ToJsonString());
        Assert.Equal(Grant - 25_000 + m, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));

        // Five Jackpots on the middle row: line 1 pops with the pool's money - its seed and two spins' 1% - and offers no X2.
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SlotOrderAsync(host, player.PlayerId, HaiTac, HaiTacPop);
        await mini.SendAsync(HaiTacSpin(1_000, HaiTacLines));
        Assert.Equal(
            """[5,{"cmd":1302,"gid":217,"aid":1,"mX":5010500,"sbs":[7,6,7,6,7,1,1,1,1,1,7,6,7,6,7],"wls":[{"lid":0,"iJ":1,"crd":5000500},{"lid":15,"iJ":0,"crd":5000},{"lid":16,"iJ":0,"crd":5000}],"fss":0}]""",
            (await AnswerAsync(mini)).ToJsonString());
    }

    [Theory]
    [MemberData(nameof(BothCodecs))]
    public async Task Hai_tacs_trial_moves_nothing_its_refusals_name_their_reason_and_x2_pays_out_at_three(bool json)
    {
        await using var host = await HostAsync(settings: LeversOn, services: services => services.AddSingleton(provider => new SlotGambleStore(
            provider.GetRequiredService<NpgsqlDataSource>(),
            provider.GetRequiredService<PostgresLedger>(),
            provider.GetRequiredService<TimeProvider>(),
            new HaiTacWinningPicks(),
            provider.GetRequiredService<IConfiguration>())));
        await OpenHaiTacAsync(host);
        var player = await host.SignUpAsync(json ? "httri01j" : "httri01m", "httrishow1");
        await using var mini = await MiniGameAsync(host, player, json);

        // The trial: the stake of 100,000 under 1307 (BigCityFullScreenGameView.ts:600-601), no money, no row, no free spin.
        for (var spin = 0; spin < 3; spin++)
        {
            await Task.Delay(SlotCommands.Spins.Interval, Ct);
            await mini.SendAsync(HaiTacSpin(100_000, HaiTacLines, trial: true));
            var trial = (await AnswerAsync(mini))[1]!;
            Assert.Equal((1307L, 217L, 15, 0L), (trial["cmd"]!.GetValue<long>(), trial["gid"]!.GetValue<long>(), trial["sbs"]!.AsArray().Count, trial["fss"]!.GetValue<long>()));
            Assert.True(new HaiTacMachine().Accepts([.. trial["sbs"]!.AsArray().Select(cell => (short)cell!.GetValue<long>())]));
            Assert.Null(trial["lsp"]);
            Assert.Null(trial["mgs"]);
        }

        Assert.Equal(Grant, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(0L, await host.Db.ScalarAsync<long>("SELECT count(*) FROM game.slot_spin"));
        Assert.Equal("Bet không hợp lệ!", await HaiTacRefusalAsync(mini, HaiTacSpin(100, HaiTacLines)));
        Assert.Equal("Bet không hợp lệ!", await HaiTacRefusalAsync(mini, HaiTacSpin(1_000, [25])));
        Assert.Equal("Bet không hợp lệ!", await HaiTacRefusalAsync(mini, HaiTacSpin(1_000, [3, 3])));
        Assert.Equal("Bet không hợp lệ!", await HaiTacRefusalAsync(mini, HaiTacSpin(100, HaiTacLines, trial: true), 1307));

        // X2 "cướp tàu": three winning picks at the most, then the credit is in the wallet; a fourth finds nothing to gamble.
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await SlotOrderAsync(host, player.PlayerId, HaiTac, HaiTacAces);
        await mini.SendAsync(HaiTacSpin(1_000, HaiTacLines));
        Assert.Equal("""{"ex2":true,"m":204000,"gs":false}""", (await AnswerAsync(mini))[1]!["lsp"]!.ToJsonString());
        foreach (var credit in new[] { 403_920L, 799_761L, 1_583_526L })
        {
            await Task.Delay(TimeSpan.FromMilliseconds(1_100), Ct);
            await mini.SendAsync(HaiTacFrame(1306));
            Assert.Equal($$"""[5,{"cmd":1306,"gid":217,"iid":0,"crd":{{credit}}}]""", (await AnswerAsync(mini)).ToJsonString());
        }

        Assert.Equal(Grant - 25_000 + 1_583_526, await host.Db.Ledger.FindBalanceAsync(AccountKind.PlayerMain, player.PlayerId, Ct));
        Assert.Equal(4L, await host.Db.ScalarAsync<long>("SELECT collected_by::bigint FROM game.slot_gamble WHERE game_id = 217"));
        await Task.Delay(TimeSpan.FromMilliseconds(1_100), Ct);
        await mini.SendAsync(HaiTacFrame(1306));
        Assert.Equal(
            """[5,{"cmd":1306,"gid":217,"mgs":"Không còn tiền thắng để X2."}]""",
            System.Text.Json.JsonSerializer.Serialize(await AnswerAsync(mini), Unescaped));

        // The wallet holds what X2 paid and a little more once drained: a spin of the top room's 2,500,000 is beyond it.
        await DrainAsync(host, player.PlayerId);
        Assert.Equal("Số dư không đủ.", await HaiTacRefusalAsync(mini, HaiTacSpin(100_000, HaiTacLines)));
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(HaiTac, open: false, "the tests", null, Ct));
        Assert.Equal("Game đang tạm dừng để bảo trì. Vui lòng quay lại sau.", await HaiTacRefusalAsync(mini, HaiTacSpin(1_000, HaiTacLines)));
    }

    private static async Task<JsonArray> SubscribeHaiTacAsync(TestSocket mini)
    {
        await mini.SendAsync(SlotSubscribe(HaiTac));
        var answer = await AnswerAsync(mini);
        Assert.Equal(1300, answer[1]!["cmd"]!.GetValue<long>());
        return answer;
    }

    private static async Task<string> HaiTacRefusalAsync(TestSocket mini, JsonArray spin, long command = 1302)
    {
        await Task.Delay(SlotCommands.Spins.Interval, Ct);
        await mini.SendAsync(spin);
        var answer = await AnswerAsync(mini);
        Assert.Equal(command, answer[1]!["cmd"]!.GetValue<long>());
        Assert.Equal(217, answer[1]!["gid"]!.GetValue<long>());
        return answer[1]!["mgs"]!.GetValue<string>();
    }

    /// <summary>A spin of Hải Tặc as BigCityFullScreenGameView.ts:598-608 sends it; the trial stake under 1307.</summary>
    private static JsonArray HaiTacSpin(long stake, int[] lines, bool trial = false)
    {
        var ls = new JsonArray();
        foreach (var line in lines)
        {
            ls.Add(line);
        }

        return Frame(6, "MiniGame", "slotMachinePlugin", new JsonObject { ["cmd"] = trial ? 1307 : 1302, ["b"] = stake, ["aid"] = 1, ["ls"] = ls, ["gid"] = (long)HaiTac });
    }

    /// <summary>1306 or 1309 as BigCityX2View.ts:99-100, 198-199 send them.</summary>
    private static JsonArray HaiTacFrame(long command) =>
        Frame(6, "MiniGame", "slotMachinePlugin", new JsonObject { ["cmd"] = command, ["gid"] = (long)HaiTac, ["aid"] = 1 });

    private static async Task OpenHaiTacAsync(GameHostOverDatabase host) =>
        Assert.NotNull(await new GameSwitchStore(host.Db.App).SetAsync(HaiTac, open: true, "the tests", "open for the tests", Ct));

    /// <summary>The draws of laid grids, cell by cell as LineGrid.Draw takes them: each the place of its symbol in its reel's table.</summary>
    private sealed class HaiTacDraws : IRandomSource
    {
        private readonly Queue<int> _draws = new();
        private readonly Lock _gate = new();

        public int Left
        {
            get
            {
                lock (_gate)
                {
                    return _draws.Count;
                }
            }
        }

        public void Lay(IReadOnlyList<WeightedSymbols> reels, short[] grid)
        {
            lock (_gate)
            {
                for (var at = 0; at < grid.Length; at++)
                {
                    var index = 0;
                    foreach (var (symbol, weight) in reels[at % 5].Weights)
                    {
                        if (symbol == grid[at])
                        {
                            break;
                        }

                        index += weight;
                    }

                    _draws.Enqueue(index);
                }
            }
        }

        public int NextBelow(int exclusiveMax)
        {
            lock (_gate)
            {
                Assert.True(_draws.TryDequeue(out var draw), "A draw nobody laid.");
                Assert.InRange(draw, 0, exclusiveMax - 1);
                return draw;
            }
        }
    }

    /// <summary>X2's picks: every one wins.</summary>
    private sealed class HaiTacWinningPicks : IRandomSource
    {
        public int NextBelow(int exclusiveMax) => 0;
    }
}
