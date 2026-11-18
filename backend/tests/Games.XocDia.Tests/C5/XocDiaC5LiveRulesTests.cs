using System.Globalization;
using Games.XocDia.C5;
using Games.XocDia.C5Live;
using Platform.Core.Ledger;
using Platform.Core.Live;

namespace Games.XocDia.Tests.C5;

/// <summary>
/// Xóc Đĩa Techplay's rules (gid 321) over every result and every gate (docs/THIET-KE-XOC-DIA-C5.md §3). The oracle is written from the
/// client and the upstream, not from the code under test: who wins from the page's own reading of a result (r007/C5XDLHelper.ts:65-85 — the
/// parity, then the one <c>N_red</c> gate of the N red faces), the gates' wire names from the bet table's <c>_tableName</c>s
/// (scenes/C5XocDiaLiveScene.scene), what a win returns from the table's <c>rate</c> labels (1:1.96 · 1:2.55 · 1:3.7 · 1:14.5, the stake
/// included — the owner's XC1 of 2026-11-17), and the upstream's own winning gates from its 104 frames' <c>win_options</c> (live capture
/// 2026-11-16, docs/HOP-DONG-XOC-DIA-C5.md §3.5).
/// </summary>
public sealed class XocDiaC5LiveRulesTests
{
    private static readonly XocDiaC5LiveRules Rules = new();

    /// <summary>The bet table's <c>_tableName</c>s (scenes/C5XocDiaLiveScene.scene:13939-14585).</summary>
    private static readonly string[] SceneNames = ["even", "2_red", "odd", "4_red", "0_red", "1_red", "3_red"];

    /// <summary>The rate labels of the bet table, as basis points of the stake, the stake included.</summary>
    private static readonly Dictionary<string, int> Rates = new(StringComparer.Ordinal)
    {
        ["even"] = 19_600,
        ["odd"] = 19_600,
        ["2_red"] = 25_500,
        ["1_red"] = 37_000,
        ["3_red"] = 37_000,
        ["0_red"] = 145_000,
        ["4_red"] = 145_000,
    };

    /// <summary>The page's own reading of a result: its parity, then <c>N_red</c> (r007/C5XDLHelper.ts:65-85).</summary>
    private static string[] PageWinners(int reds) => [reds % 2 == 0 ? "even" : "odd", reds.ToString(CultureInfo.InvariantCulture) + "_red"];

    [Fact]
    public void Every_gate_returns_the_tables_rate_or_nothing_on_every_result()
    {
        var checkedCells = 0;
        for (var reds = 0; reds <= 4; reds++)
        {
            var returns = Rules.Returns(reds.ToString(CultureInfo.InvariantCulture));
            Assert.NotNull(returns);
            Assert.Equal(7, returns.Count);
            var winners = PageWinners(reds);
            foreach (var name in SceneNames)
            {
                Assert.True(XocDiaC5Gates.TryParseWireName(name, out var gate), name);
                var expected = winners.Contains(name, StringComparer.Ordinal) ? Rates[name] : 0;
                Assert.Equal(expected, returns[XocDiaC5Gates.GateOf(gate)]);
                checkedCells++;
            }
        }

        Assert.Equal(5 * 7, checkedCells);
    }

    [Theory]
    [InlineData("2", new[] { "even", "2_red" })] // round 995509 (capture): result "2", win_options ["even", "2_red"]
    [InlineData("3", new[] { "odd", "3_red" })] // round 995512: result "3", win_options ["odd", "3_red"]
    [InlineData("1", new[] { "odd", "1_red" })] // round 995516: result "1", win_options ["odd", "1_red"]
    public void The_winning_gates_are_the_upstreams_win_options(string resultRaw, string[] winOptions)
    {
        var returns = Rules.Returns(resultRaw)!;
        var winning = returns.Where(r => r.Value > 0).Select(r =>
        {
            Assert.True(XocDiaC5Gates.TryGateOf(r.Key, out var gate));
            return XocDiaC5Gates.WireName(gate);
        });
        Assert.Equal(winOptions.Order(StringComparer.Ordinal), winning.Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData(" 2")]
    [InlineData("2 ")]
    [InlineData("2\n")]
    [InlineData("5")]
    [InlineData("9")]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData("02")]
    [InlineData("2.0")]
    [InlineData("22")]
    [InlineData("chẵn")]
    [InlineData("even")]
    [InlineData("2_red")]
    [InlineData("１")] // a full-width digit
    public void A_string_that_is_not_a_count_of_red_faces_is_never_paid(string resultRaw)
    {
        Assert.Null(Rules.Returns(resultRaw));
        Assert.Equal(resultRaw, Rules.ResultWords(resultRaw));
    }

    /// <summary>
    /// Techplay's results are plain (its feed composes no lightning): a result in the lightning form — Xóc Đĩa Jackpot's, live-core-15 — is
    /// never priced here, while what the page and the jackpot read of a result takes either form, the red faces alone.
    /// </summary>
    [Theory]
    [InlineData("1|1_red=3", 1)]
    [InlineData("4|", 4)]
    [InlineData("0|even=9", 0)]
    public void A_lightning_result_is_never_paid_on_techplay_but_reads_as_its_red_faces(string resultRaw, int reds)
    {
        Assert.Null(Rules.Returns(resultRaw));
        Assert.True(XocDiaC5Gates.TryReadRedsInEitherForm(resultRaw, out var read));
        Assert.Equal(reds, read);
        Assert.Equal(reds.ToString(CultureInfo.InvariantCulture), XocDiaC5Gates.ShownResult(resultRaw));
        Assert.Equal(XocDiaC5Gates.ResultWords(reds), Rules.ResultWords(resultRaw));
    }

    [Theory]
    [InlineData("3", "3")]
    [InlineData("3|", "3")]
    [InlineData("3|1_red=3", "3")]
    [InlineData("5|", null)]
    [InlineData("3|x", null)]
    [InlineData("3 |", null)]
    [InlineData("|", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void The_page_is_told_the_red_faces_of_either_form_alone(string? resultRaw, string? shown) =>
        Assert.Equal(shown, XocDiaC5Gates.ShownResult(resultRaw));

    [Fact]
    public void The_seven_wire_names_are_the_pages_exactly()
    {
        var named = new HashSet<short>();
        foreach (var name in SceneNames)
        {
            Assert.True(XocDiaC5Gates.TryParseWireName(name, out var gate), name);
            Assert.Equal(name, XocDiaC5Gates.WireName(gate));
            Assert.True(named.Add(XocDiaC5Gates.GateOf(gate)));
        }

        Assert.Equal(Rules.Gates.Order(), named.Order());
        foreach (var other in new[] { "EVEN", "Even", " even", "even ", "5_red", "0_RED", "red_0", "", null })
        {
            Assert.False(XocDiaC5Gates.TryParseWireName(other, out _), other ?? "null");
        }
    }

    [Fact]
    public void The_gates_are_seven_numbers_the_money_layer_takes()
    {
        Assert.Equal(7, Rules.Gates.Count);
        Assert.Equal(7, Rules.Gates.Distinct().Count());
        Assert.All(Rules.Gates, gate => Assert.InRange(gate, (short)1, (short)999));
        Assert.False(XocDiaC5Gates.TryGateOf(0, out _));
        Assert.False(XocDiaC5Gates.TryGateOf(8, out _));
    }

    [Fact]
    public void The_limits_are_the_approved_ones_and_sound()
    {
        Assert.Equal(XocDiaC5LiveRules.Id, Rules.GameId);
        Assert.Equal((short)321, Rules.GameId);
        Assert.Equal(new LiveStakeLimits(10_000, 10_000, 500_000_000, 3_500_000_000), Rules.Limits);
        Assert.True(Rules.Limits.AreSound);
        Assert.True(Rules.Limits.MostPerRound <= MoneyLimits.MaxAbsoluteAmount);
        Assert.Empty(Rules.ExclusiveGates);
        Assert.Equal(0, Rules.RakeBp);
    }

    [Fact]
    public void A_bet_at_the_round_limit_is_paid_within_the_javascript_safe_range()
    {
        // The most one gate can hold, on the highest rate, still fits a JavaScript number (CLAUDE.md rule 13).
        var most = Rules.Limits.MostPerGate * (long)Rates.Values.Max() / LiveSettlement.BasisPoints;
        Assert.True(most <= MoneyLimits.MaxAbsoluteAmount);
    }

    [Theory]
    [InlineData("0", "Chẵn,4 Trắng")]
    [InlineData("1", "Lẻ,3 Trắng")]
    [InlineData("2", "Chẵn,Sấp Đôi")]
    [InlineData("3", "Lẻ,3 Đỏ")]
    [InlineData("4", "Chẵn,4 Đỏ")]
    public void The_result_reads_as_the_pages_bet_history_writes_it(string resultRaw, string words) =>
        Assert.Equal(words, Rules.ResultWords(resultRaw));

    [Theory]
    [InlineData("even", "Chẵn")]
    [InlineData("odd", "Lẻ")]
    [InlineData("0_red", "4 Trắng")]
    [InlineData("1_red", "3 Trắng")]
    [InlineData("2_red", "Sấp Đôi")]
    [InlineData("3_red", "3 Đỏ")]
    [InlineData("4_red", "4 Đỏ")]
    public void A_gate_reads_as_the_page_names_it(string wireName, string words)
    {
        Assert.True(XocDiaC5Gates.TryParseWireName(wireName, out var gate));
        Assert.Equal(words, Rules.GateWords(XocDiaC5Gates.GateOf(gate)));
    }

    [Fact]
    public void A_number_that_is_no_gate_reads_as_a_number() => Assert.Equal("Cửa 9", Rules.GateWords(9));
}
