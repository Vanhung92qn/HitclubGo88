using System.Globalization;
using Games.XocDia.Live;
using Games.XocDia.LiveSevenGates;
using Platform.Core.Ledger;
using Platform.Core.Live;

namespace Games.XocDia.Tests.LiveSevenGates;

/// <summary>
/// Xóc Đĩa Live gen B's rules (gid 2306; docs/cong/THIET-KE-LIVE-DOI-B.md §4 L2b) over every result and every gate. The oracle is the rules
/// image, not the code under test: assets/_atlas/XDLiveFaq.png (the same bytes in Hitclub and Go88), whose table pays, the stake included,
/// "LẺ (1 trắng, 3 đỏ · 3 trắng, 1 đỏ) 1:2 · CHẴN (2 đỏ, 2 trắng · 4 đỏ · 4 trắng) 1:2 · 4 đỏ 1:16 · 4 trắng 1:16 · 1 trắng, 3 đỏ 1:4 ·
/// 3 trắng, 1 đỏ 1:4 · 2 đỏ, 2 trắng 1:2.65", and "Công ty sẽ thu phế trên cửa thắng" — 2 % of the win part (lead of the portals, 2026-12-14).
/// The gates are named as the clients name them (T775 / T774 TableCellLSHXocDiaLive.ts:95-111).
/// </summary>
public sealed class XocDiaLiveSevenGatesRulesTests
{
    private static readonly XocDiaLiveSevenGatesRules Rules = new();

    /// <summary>For each red-face count, the gates the image's table pays and what they pay; every other gate pays nothing.</summary>
    private static readonly Dictionary<int, Dictionary<string, int>> Table = new()
    {
        [4] = new() { ["Chẵn"] = 20_000, ["4 Đỏ"] = 160_000 },
        [3] = new() { ["Lẻ"] = 20_000, ["3 Đỏ - 1 Trắng"] = 40_000 },
        [2] = new() { ["Chẵn"] = 20_000, ["2 Đỏ - 2 Trắng"] = 26_500 },
        [1] = new() { ["Lẻ"] = 20_000, ["1 Đỏ - 3 Trắng"] = 40_000 },
        [0] = new() { ["Chẵn"] = 20_000, ["4 Trắng"] = 160_000 },
    };

    private static readonly string[] ClientWords = ["Chẵn", "Lẻ", "4 Đỏ", "4 Trắng", "3 Đỏ - 1 Trắng", "1 Đỏ - 3 Trắng", "2 Đỏ - 2 Trắng"];

    [Fact]
    public void Every_gate_pays_the_images_table_on_every_result_and_nothing_else()
    {
        var cells = 0;
        foreach (var (reds, paid) in Table)
        {
            var returns = Rules.Returns(reds.ToString(CultureInfo.InvariantCulture));
            Assert.NotNull(returns);
            Assert.Equal(7, returns.Count);
            foreach (var gate in Rules.Gates)
            {
                Assert.Equal(paid.GetValueOrDefault(Rules.GateWords(gate)), returns[gate]);
                cells++;
            }

            // Every name the table pays is a gate of the version: the table cannot pay a gate the rules do not have.
            Assert.All(paid.Keys, words => Assert.Contains(words, Rules.Gates.Select(Rules.GateWords)));
        }

        Assert.Equal(5 * 7, cells);
    }

    [Theory]
    [InlineData("4", "Chẵn", 1_980, 20)]
    [InlineData("4", "4 Đỏ", 15_700, 300)]
    [InlineData("0", "4 Trắng", 15_700, 300)]
    [InlineData("3", "Lẻ", 1_980, 20)]
    [InlineData("3", "3 Đỏ - 1 Trắng", 3_940, 60)]
    [InlineData("1", "1 Đỏ - 3 Trắng", 3_940, 60)]
    [InlineData("2", "2 Đỏ - 2 Trắng", 2_617, 33)]
    public void A_winning_1000_is_paid_the_images_rate_less_2_percent_of_its_win_into_the_rake(string result, string gate, long credited, long rake)
    {
        var settled = LiveSettlement.Settle(Rules, result, [new LiveStake(1, GateOf(gate), 1_000)]);

        Assert.NotNull(settled);
        Assert.Equal(new LivePlayerResult(1, 1_000, credited, rake), Assert.Single(settled.Players));
        Assert.Equal(rake, settled.TotalRake);
        // The stake is the credit, the rake and the house's part: nothing is lost.
        Assert.Equal(1_000, settled.TotalReturned + settled.TotalRake + settled.HouseNet);
    }

    [Fact]
    public void The_rake_is_taken_on_the_win_part_only_rounded_down_its_remainder_left_with_the_player()
    {
        // 1 050 on 2 Đỏ 2 Trắng (not a bet the limits take; the arithmetic alone): paid ⌊1 050 × 2.65⌋ = 2 782, a win of 1 732, a rake of
        // ⌊34.64⌋ = 34 — not 2 % of what is paid (55), which a rake on the whole would take.
        var settled = LiveSettlement.Settle(Rules, "2", [new LiveStake(1, GateOf("2 Đỏ - 2 Trắng"), 1_050)])!;

        Assert.Equal(new LivePlayerResult(1, 1_050, 2_748, 34), Assert.Single(settled.Players));

        // A losing gate is raked nothing.
        var lost = LiveSettlement.Settle(Rules, "2", [new LiveStake(1, GateOf("Lẻ"), 1_000)])!;
        Assert.Equal(new LivePlayerResult(1, 1_000, 0, 0), Assert.Single(lost.Players));
    }

    [Theory]
    [InlineData("3", "3 Đỏ - 1 Trắng", "1 Đỏ - 3 Trắng")]
    [InlineData("1", "1 Đỏ - 3 Trắng", "3 Đỏ - 1 Trắng")]
    [InlineData("4", "4 Đỏ", "4 Trắng")]
    [InlineData("0", "4 Trắng", "4 Đỏ")]
    public void The_result_counts_red_faces_so_three_red_wins_3_Do_and_not_its_mirror(string result, string wins, string loses)
    {
        var returns = Rules.Returns(result)!;

        Assert.True(returns[GateOf(wins)] > 0);
        Assert.Equal(0, returns[GateOf(loses)]);
    }

    [Fact]
    public void Every_result_wins_Chan_or_Le_and_exactly_one_gate_of_the_faces()
    {
        for (var reds = 0; reds <= 4; reds++)
        {
            var winners = XocDiaLiveSevenGatesRules.AllGates.Where(gate => XocDiaLiveSevenGatesRules.Wins(gate, reds)).ToList();

            Assert.Equal(2, winners.Count);
            Assert.Equal(reds % 2 == 0 ? XocDiaLiveSevenGate.Even : XocDiaLiveSevenGate.Odd, winners[0]);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("5")]
    [InlineData("-1")]
    [InlineData("01")]
    [InlineData(" 1")]
    [InlineData("a")]
    [InlineData("１")]
    public void A_string_that_is_not_a_red_count_is_no_result_and_is_never_guessed_at(string raw)
    {
        Assert.Null(Rules.Returns(raw));
        Assert.False(XocDiaLiveSevenGatesRules.TryReadReds(raw, out _));
        Assert.Equal(raw, Rules.ResultWords(raw));
    }

    [Fact]
    public void The_version_is_2306_on_seven_gates_none_exclusive_from_a_1000_chip_raked_2_percent()
    {
        Assert.Equal(2306, Rules.GameId);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], Rules.Gates.Select(gate => (int)gate));
        Assert.Equal(ClientWords, Rules.Gates.Select(Rules.GateWords));
        Assert.Empty(Rules.ExclusiveGates);
        Assert.Equal(200, Rules.RakeBp);
        Assert.Equal(new LiveStakeLimits(1_000, 1_000, 500_000_000_000_000, 500_000_000_000_000), Rules.Limits);
        Assert.True(Rules.Limits.AreSound);
        Assert.Equal("Cửa 8", Rules.GateWords(8));
    }

    [Fact]
    public void The_six_gates_Sunwins_306_has_keep_its_numbers()
    {
        Assert.Equal((short)XocDiaLiveGate.Even, (short)XocDiaLiveSevenGate.Even);
        Assert.Equal((short)XocDiaLiveGate.Odd, (short)XocDiaLiveSevenGate.Odd);
        Assert.Equal((short)XocDiaLiveGate.RedX4, (short)XocDiaLiveSevenGate.FourRed);
        Assert.Equal((short)XocDiaLiveGate.WhiteX4, (short)XocDiaLiveSevenGate.FourWhite);
        Assert.Equal((short)XocDiaLiveGate.RedX3, (short)XocDiaLiveSevenGate.ThreeRed);
        Assert.Equal((short)XocDiaLiveGate.WhiteX3, (short)XocDiaLiveSevenGate.ThreeWhite);
    }

    [Fact]
    public void Sixteen_times_the_most_a_round_takes_stays_within_the_JavaScript_safe_range()
    {
        var most = (Int128)Rules.Limits.MostPerRound * XocDiaLiveSevenGatesRules.FourReturnBp / LiveSettlement.BasisPoints;

        Assert.Equal(16 * (Int128)XocDiaLiveSevenGatesRules.MostStake, most);
        Assert.True(most <= MoneyLimits.MaxAbsoluteAmount);
        Assert.NotNull(LiveSettlement.Settle(Rules, "4", [new LiveStake(1, GateOf("4 Đỏ"), Rules.Limits.MostPerRound)]));
    }

    [Theory]
    [InlineData("0", "Chẵn/4 Trắng")]
    [InlineData("1", "Lẻ/1 Đỏ - 3 Trắng")]
    [InlineData("2", "Chẵn/2 Đỏ - 2 Trắng")]
    [InlineData("3", "Lẻ/3 Đỏ - 1 Trắng")]
    [InlineData("4", "Chẵn/4 Đỏ")]
    public void A_result_reads_as_its_parity_and_its_faces(string raw, string words) => Assert.Equal(words, Rules.ResultWords(raw));

    private static short GateOf(string words) => Rules.Gates.Single(gate => Rules.GateWords(gate) == words);
}
