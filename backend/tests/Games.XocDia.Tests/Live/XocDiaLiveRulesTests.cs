using Games.XocDia.Live;
using Platform.Core.Ledger;
using Platform.Core.Live;

namespace Games.XocDia.Tests.Live;

/// <summary>
/// Xóc Đĩa Live's rules over every result and every gate (docs/THIET-KE-XOC-DIA-LIVE.md §3). The oracle is written from the client and the
/// upstream, not from the code under test: who wins from the history's words (XocDiaLiveStreamController.ts:973-976 — 0 "4 Trắng", 1 "3 Trắng",
/// 2 "Sấp Đôi", 3 "3 Đỏ", 4 "4 Đỏ", Chẵn/Lẻ by parity), the gates' wire names from the prefab's <c>entry_name</c>, and what a win returns
/// from the upstream's <c>odds</c> (0.98, 2.91, 14.4 to 1 — docs/HOP-DONG-XOC-DIA-LIVE.md §4.2), the owner's choice of 2026-11-13.
/// </summary>
public sealed class XocDiaLiveRulesTests
{
    private static readonly XocDiaLiveRules Rules = new();

    /// <summary>The bet buttons' <c>entry_name</c>s, ordinal order (prefab_xocdialive.prefab).</summary>
    private static readonly string[] PrefabNames = ["EVEN", "ODD", "RED_X3", "RED_X4", "WHITE_X3", "WHITE_X4"];

    /// <summary>The gates' words, Chẵn to 3 Trắng by stored number (XocDiaLiveStreamController.ts:981).</summary>
    private static readonly string[] GateWordsByNumber = ["Chẵn", "Lẻ", "4 Đỏ", "4 Trắng", "3 Đỏ", "3 Trắng"];

    /// <summary>The results 0 to 4, and their words (XocDiaLiveStreamController.ts:973-976).</summary>
    private static readonly string[] Results = ["0", "1", "2", "3", "4"];

    private static readonly string[] ResultWordsByReds = ["Chẵn/4 Trắng", "Lẻ/3 Trắng", "Chẵn/Sấp Đôi", "Lẻ/3 Đỏ", "Chẵn/4 Đỏ"];

    /// <summary>The table: for each red-face count, what each gate (by its wire name) returns, the stake included, in basis points.</summary>
    private static readonly Dictionary<int, Dictionary<string, int>> Table = new()
    {
        [0] = new() { ["EVEN"] = 19_800, ["ODD"] = 0, ["RED_X4"] = 0, ["WHITE_X4"] = 154_000, ["RED_X3"] = 0, ["WHITE_X3"] = 0 },
        [1] = new() { ["EVEN"] = 0, ["ODD"] = 19_800, ["RED_X4"] = 0, ["WHITE_X4"] = 0, ["RED_X3"] = 0, ["WHITE_X3"] = 39_100 },
        [2] = new() { ["EVEN"] = 19_800, ["ODD"] = 0, ["RED_X4"] = 0, ["WHITE_X4"] = 0, ["RED_X3"] = 0, ["WHITE_X3"] = 0 },
        [3] = new() { ["EVEN"] = 0, ["ODD"] = 19_800, ["RED_X4"] = 0, ["WHITE_X4"] = 0, ["RED_X3"] = 39_100, ["WHITE_X3"] = 0 },
        [4] = new() { ["EVEN"] = 19_800, ["ODD"] = 0, ["RED_X4"] = 154_000, ["WHITE_X4"] = 0, ["RED_X3"] = 0, ["WHITE_X3"] = 0 },
    };

    [Fact]
    public void Every_gate_returns_the_upstream_table_on_every_result()
    {
        var checkedCells = 0;
        foreach (var (reds, row) in Table)
        {
            var returns = Rules.Returns(reds.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Assert.NotNull(returns);
            Assert.Equal(6, returns.Count);
            foreach (var (name, bp) in row)
            {
                Assert.True(XocDiaLiveGates.TryParseWireName(name, out var gate));
                Assert.Equal(bp, returns[(short)gate]);
                checkedCells++;
            }
        }

        Assert.Equal(5 * 6, checkedCells);
    }

    [Theory]
    [InlineData("3", new[] { "ODD", "RED_X3" })] // the upstream's own pair (capture): resultRaw "3", betTypeResult "ODD,RED_X3"
    [InlineData("2", new[] { "EVEN" })] // resultRaw "2", betTypeResult "EVEN"
    public void The_winning_gates_are_the_upstreams_bet_type_result(string resultRaw, string[] upstream)
    {
        var returns = Rules.Returns(resultRaw)!;
        var winning = returns.Where(r => r.Value > LiveSettlement.BasisPoints).Select(r => XocDiaLiveGates.WireName((XocDiaLiveGate)r.Key));
        Assert.Equal(upstream.Order(StringComparer.Ordinal), winning.Order(StringComparer.Ordinal));
        Assert.Equal(upstream.Order(StringComparer.Ordinal),
            XocDiaLiveGates.Winning(int.Parse(resultRaw, System.Globalization.CultureInfo.InvariantCulture)).Select(XocDiaLiveGates.WireName).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(" 3")]
    [InlineData("3 ")]
    [InlineData("3\n")]
    [InlineData("\t3")]
    [InlineData("5")]
    [InlineData("9")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData("03")]
    [InlineData("33")]
    [InlineData("34")]
    [InlineData("３")] // a full-width digit
    [InlineData("٣")] // an Arabic-Indic digit
    [InlineData("a")]
    [InlineData("null")]
    [InlineData("3,1")]
    public void Anything_but_one_digit_0_to_4_is_not_a_result_of_the_game(string resultRaw)
    {
        Assert.Null(Rules.Returns(resultRaw));
        Assert.Equal(resultRaw, Rules.ResultWords(resultRaw));
        Assert.False(XocDiaLiveRules.TryReadReds(resultRaw, out _));
    }

    [Fact]
    public void A_missing_result_is_not_a_result()
    {
        Assert.False(XocDiaLiveRules.TryReadReds(null, out _));
        Assert.Null(Rules.Returns(null!));
    }

    [Fact]
    public void The_gates_are_six_distinct_stored_numbers_named_as_the_prefab_names_its_buttons()
    {
        Assert.Equal(306, Rules.GameId);
        Assert.Equal(6, Rules.Gates.Count);
        Assert.Equal(6, Rules.Gates.Distinct().Count());
        Assert.All(Rules.Gates, gate => Assert.InRange(gate, (short)1, (short)999));
        Assert.Equal(PrefabNames, Rules.Gates.Select(gate => XocDiaLiveGates.WireName((XocDiaLiveGate)gate)).Order(StringComparer.Ordinal));
        foreach (var gate in Rules.Gates)
        {
            Assert.True(XocDiaLiveGates.TryParseWireName(XocDiaLiveGates.WireName((XocDiaLiveGate)gate), out var back));
            Assert.Equal(gate, (short)back);
        }
    }

    [Theory]
    [InlineData("even")]
    [InlineData("Even")]
    [InlineData(" EVEN")]
    [InlineData("EVEN ")]
    [InlineData("SAP_DOI")]
    [InlineData("")]
    [InlineData(null)]
    public void A_name_the_client_does_not_write_letter_for_letter_is_no_gate(string? name)
    {
        Assert.False(XocDiaLiveGates.TryParseWireName(name, out _));
    }

    [Fact]
    public void Every_result_prices_every_gate_and_only_those()
    {
        for (var reds = 0; reds <= XocDiaLiveGates.MostReds; reds++)
        {
            var returns = Rules.Returns(reds.ToString(System.Globalization.CultureInfo.InvariantCulture))!;
            Assert.Equal(Rules.Gates.Order(), returns.Keys.Order());
        }
    }

    /// <summary>
    /// Four fair coins make 16 equally likely arrangements (1, 4, 6, 4, 1 by red faces): each gate's total return over them is its RTP × 16.
    /// Chẵn and Lẻ: 8 × 1.98 (99 %); 3 Đỏ and 3 Trắng: 4 × 3.91 (97.75 %); 4 Đỏ and 4 Trắng: 1 × 15.4 (96.25 %).
    /// </summary>
    [Fact]
    public void Over_the_sixteen_coin_arrangements_each_gate_returns_its_rtp()
    {
        var expected = new Dictionary<string, long>
        {
            ["EVEN"] = 158_400, ["ODD"] = 158_400, ["RED_X3"] = 156_400, ["WHITE_X3"] = 156_400, ["RED_X4"] = 154_000, ["WHITE_X4"] = 154_000,
        };
        var totals = Rules.Gates.ToDictionary(gate => XocDiaLiveGates.WireName((XocDiaLiveGate)gate), _ => 0L);
        for (var coins = 0; coins < 16; coins++)
        {
            var reds = System.Numerics.BitOperations.PopCount((uint)coins);
            foreach (var (gate, bp) in Rules.Returns(reds.ToString(System.Globalization.CultureInfo.InvariantCulture))!)
            {
                totals[XocDiaLiveGates.WireName((XocDiaLiveGate)gate)] += bp;
            }
        }

        Assert.Equal(expected.OrderBy(e => e.Key, StringComparer.Ordinal), totals.OrderBy(t => t.Key, StringComparer.Ordinal));
    }

    [Fact]
    public void The_limits_can_be_played_under_and_no_return_leaves_the_javascript_safe_range()
    {
        var limits = Rules.Limits;
        Assert.True(limits.AreSound);
        Assert.Equal(1_000, limits.LeastBet);
        Assert.Equal(1_000, limits.StakeUnit);
        Assert.Equal(0, Rules.RakeBp);

        // A player's whole round on the gate that returns the most, on the result that pays it.
        Assert.True((Int128)limits.MostPerRound * XocDiaLiveRules.FourReturnBp / LiveSettlement.BasisPoints <= MoneyLimits.MaxAbsoluteAmount);
        var settled = LiveSettlement.TrySettle(Rules, "4", [new LiveStake(1, (short)XocDiaLiveGate.RedX4, limits.MostPerGate)]);
        Assert.NotNull(settled);
        Assert.Equal(limits.MostPerGate / 10_000 * 154_000, Assert.Single(settled.Players).Returned);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("1")]
    [InlineData("2")]
    [InlineData("3")]
    [InlineData("4")]
    public void A_round_settles_to_the_coin_on_every_result(string resultRaw)
    {
        var reds = resultRaw[0] - '0';
        LiveStake[] stakes =
        [
            new(1, (short)XocDiaLiveGate.Even, 7_000),
            new(1, (short)XocDiaLiveGate.RedX4, 3_000),
            new(1, (short)XocDiaLiveGate.WhiteX3, 2_000),
            new(2, (short)XocDiaLiveGate.Odd, 11_000),
            new(2, (short)XocDiaLiveGate.WhiteX4, 1_000),
            new(2, (short)XocDiaLiveGate.RedX3, 5_000),
        ];

        var settled = LiveSettlement.TrySettle(Rules, resultRaw, stakes);

        Assert.NotNull(settled);
        Assert.Equal(29_000, settled.TotalStake);
        Assert.Equal(0, settled.TotalRake);
        foreach (var player in settled.Players)
        {
            var expected = stakes.Where(s => s.PlayerId == player.PlayerId)
                .Sum(s => s.Amount * Table[reds][XocDiaLiveGates.WireName((XocDiaLiveGate)s.Gate)] / 10_000);
            Assert.Equal(expected, player.Returned);
            Assert.Equal(stakes.Where(s => s.PlayerId == player.PlayerId).Sum(s => s.Amount), player.Stake);
        }

        Assert.Equal(settled.Players.Sum(p => p.Returned), settled.TotalReturned);
    }

    [Fact]
    public void A_player_may_bet_both_even_and_odd_in_one_round()
    {
        Assert.Empty(Rules.ExclusiveGates);

        var decisions = LiveBetAdmission.Decide(
            Rules,
            roundOpen: true,
            [
                Request(1, (XocDiaLiveGate.Even, 1_000), (XocDiaLiveGate.Odd, 1_000)), // both in one request
                Request(2, (XocDiaLiveGate.Even, 1_000)),
                Request(2, (XocDiaLiveGate.Odd, 1_000)), // Lẻ after the Chẵn the request before took
                Request(3, (XocDiaLiveGate.Odd, 1_000), (XocDiaLiveGate.RedX3, 1_000), (XocDiaLiveGate.WhiteX4, 1_000)), // Chẵn held already
            ],
            new Dictionary<long, long> { [11] = 1, [12] = 2, [13] = 3 },
            new Dictionary<(long PlayerId, short Gate), long> { [(3, (short)XocDiaLiveGate.Even)] = 5_000 },
            new Dictionary<long, long> { [1] = 1_000_000, [2] = 1_000_000, [3] = 1_000_000 });

        Assert.All(decisions, decision => Assert.Null(decision.Refusal));
    }

    [Theory]
    [InlineData("0", 19_800)] // Chẵn wins: 10 000 × 1.98
    [InlineData("1", 9_900)] // Lẻ wins: 5 000 × 1.98
    [InlineData("2", 19_800)]
    [InlineData("3", 9_900)]
    [InlineData("4", 19_800)]
    public void A_player_on_both_even_and_odd_gets_back_the_winning_side_only(string resultRaw, long returned)
    {
        var settled = LiveSettlement.TrySettle(Rules, resultRaw,
            [new LiveStake(1, (short)XocDiaLiveGate.Even, 10_000), new LiveStake(1, (short)XocDiaLiveGate.Odd, 5_000)]);

        Assert.NotNull(settled);
        var player = Assert.Single(settled.Players);
        Assert.Equal(15_000, player.Stake);
        Assert.Equal(returned, player.Returned);
        Assert.Equal(returned, settled.TotalReturned);
    }

    [Fact]
    public void The_history_says_the_gates_and_results_as_the_game_does()
    {
        Assert.Equal(GateWordsByNumber, Enumerable.Range(1, 6).Select(number => Rules.GateWords((short)number)));
        Assert.Equal("Cửa 99", Rules.GateWords(99));
        Assert.Equal(ResultWordsByReds, Results.Select(Rules.ResultWords));
    }

    private static LiveBetRequest Request(long player, params (XocDiaLiveGate Gate, long Amount)[] lines) =>
        new(Guid.NewGuid(), 10 + player, player, [.. lines.Select(line => new LiveBetLine((short)line.Gate, line.Amount))]);
}
