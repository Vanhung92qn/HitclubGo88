using System.Globalization;
using Games.XocDia.C5;
using Games.XocDia.C5Jackpot;
using Platform.Core.Ledger;
using Platform.Core.Live;

namespace Games.XocDia.Tests.C5;

/// <summary>
/// Xóc Đĩa Jackpot's rules (gid 329; docs/THIET-KE-XOC-DIA-C5.md §3, §7). The oracle is written from the client and the upstream: what a win
/// returns from the bet table's <c>rate</c> labels and its guide (1:1.95 · 1:2.6 · 1:3.9 · 1:15.5, the stake included), who wins from the
/// page's reading of a result (the parity, then <c>N_red</c>); the slot from the upstream's live <c>jackpot</c> cells; the pop rule from the
/// page's guide ("the MiniSlot's result like the bowl's ⇒ the jackpot pops") and the upstream's last five pops (its 117 frame of 2026-11-16);
/// the slot's multiplier from the upstream's 118 of three rounds of three alike numbers, every player (2026-11-18: 44 of 44 winners of the
/// bonus gate paid stake × (1 + (rate − 1) × X); H:\game-live\capture\c5-329-TRIPLE-*.json).
/// </summary>
public sealed class XocDiaC5JackpotRulesTests
{
    private static readonly XocDiaC5JackpotRules Rules = new();

    private static readonly string[] SceneNames = ["even", "2_red", "odd", "4_red", "0_red", "1_red", "3_red"];

    private static readonly Dictionary<string, int> Rates = new(StringComparer.Ordinal)
    {
        ["even"] = 19_500,
        ["odd"] = 19_500,
        ["2_red"] = 26_000,
        ["1_red"] = 39_000,
        ["3_red"] = 39_000,
        ["0_red"] = 155_000,
        ["4_red"] = 155_000,
    };

    private static string[] PageWinners(int reds) => [reds % 2 == 0 ? "even" : "odd", reds.ToString(CultureInfo.InvariantCulture) + "_red"];

    /// <summary>A result of this game as the core keeps it from live-core-15 on: the red faces, the separator, the round's lightning.</summary>
    private static string Result(int reds, string lightning = "") => reds.ToString(CultureInfo.InvariantCulture) + "|" + lightning;

    [Fact]
    public void Every_gate_returns_the_tables_rate_or_nothing_on_every_result()
    {
        var checkedCells = 0;
        for (var reds = 0; reds <= 4; reds++)
        {
            // A round of no multiplier in either form: "4|" from live-core-15 on, "4" as the rounds before it were settled and paid.
            foreach (var result in new[] { Result(reds), reds.ToString(CultureInfo.InvariantCulture) })
            {
                var returns = Rules.Returns(result)!;
                Assert.Equal(7, returns.Count);
                foreach (var name in SceneNames)
                {
                    Assert.True(XocDiaC5Gates.TryParseWireName(name, out var gate));
                    Assert.Equal(PageWinners(reds).Contains(name, StringComparer.Ordinal) ? Rates[name] : 0, returns[XocDiaC5Gates.GateOf(gate)]);
                    checkedCells++;
                }
            }
        }

        Assert.Equal(2 * 35, checkedCells);
        Assert.Equal((short)329, Rules.GameId);
        Assert.Equal(new LiveStakeLimits(10_000, 10_000, 500_000_000, 3_500_000_000), Rules.Limits);
        Assert.Empty(Rules.ExclusiveGates);
        Assert.Equal(0, Rules.RakeBp);
        Assert.Null(Rules.Returns("5|"));
    }

    [Fact]
    public void The_upstreams_own_pop_paid_three_red_at_3_point_9()
    {
        // 118 of the pop #859441 (result "3"): a player's winAmount − winJpAmount — its ordinary win — is 3.9 times its 500 000 on 3_red.
        Assert.True(XocDiaC5Gates.TryParseWireName("3_red", out var threeRed));
        Assert.Equal(1_950_000, 500_000L * Rules.Returns(Result(3))![XocDiaC5Gates.GateOf(threeRed)] / LiveSettlement.BasisPoints);
    }

    [Theory]
    [InlineData("6,minorJP,minorJP,2_red", "6", "minorJP", "minorJP", "2_red")]
    [InlineData("grandJP,minorJP,9,0_red", "grandJP", "minorJP", "9", "0_red")]
    [InlineData("grandJP,grandJP,grandJP,3_red", "grandJP", "grandJP", "grandJP", "3_red")]
    [InlineData("minorJP,minorJP,minorJP,odd", "minorJP", "minorJP", "minorJP", "odd")]
    [InlineData("5,4,grandJP,even", "5", "4", "grandJP", "even")]
    public void The_slot_reads_as_the_upstream_sends_it(string raw, string first, string second, string third, string bonus)
    {
        Assert.True(XocDiaC5JackpotSlot.TryRead(raw, out var slot));
        Assert.True(XocDiaC5Gates.TryParseWireName(bonus, out var gate));
        Assert.Equal(new XocDiaC5JackpotSlot(first, second, third, gate), slot);
    }

    [Theory]
    [InlineData("")]
    [InlineData("jp")]
    [InlineData("6,minorJP,minorJP")]
    [InlineData("6,minorJP,minorJP,2_red,odd")]
    [InlineData("6, minorJP,minorJP,2_red")]
    [InlineData("6,minorJP,minorJP,2_RED")]
    [InlineData("6,minorJP,minorJP,5_red")]
    [InlineData("6,MinorJP,minorJP,2_red")]
    [InlineData("6,minorJP,123,2_red")]
    [InlineData("6,-1,minorJP,2_red")]
    [InlineData(",minorJP,minorJP,2_red")]
    [InlineData("grandJP,grandJP,grandJP,")]
    public void A_string_that_is_not_the_pages_slot_is_never_read_nor_popped(string raw)
    {
        Assert.False(XocDiaC5JackpotSlot.TryRead(raw, out _));
        Assert.Null(Rules.PoppedGates("3", raw));
    }

    [Fact]
    public void A_jackpot_pops_on_the_bonus_gate_when_three_reels_show_one_tier_and_the_bowl_wins_that_gate()
    {
        // Every result × every bonus gate × every kind of reels: three of one tier, two of a tier, three pictures alike, a mixed row.
        string[] tiered = ["grandJP,grandJP,grandJP", "minorJP,minorJP,minorJP"];
        string[] untiered = ["grandJP,grandJP,minorJP", "minorJP,grandJP,grandJP", "7,7,7", "grandJP,6,minorJP", "2,minorJP,minorJP"];
        var cases = 0;
        for (var reds = 0; reds <= 4; reds++)
        {
            // The result in either of its forms: the plain one of the rounds before live-core-15, and the one every round keeps after it.
            foreach (var result in new[] { reds.ToString(CultureInfo.InvariantCulture), Result(reds) })
            {
                foreach (var bonus in SceneNames)
                {
                    Assert.True(XocDiaC5Gates.TryParseWireName(bonus, out var gate));
                    var bowlWins = PageWinners(reds).Contains(bonus, StringComparer.Ordinal);
                    foreach (var reels in tiered)
                    {
                        Assert.Equal(bowlWins ? [XocDiaC5Gates.GateOf(gate)] : [], Rules.PoppedGates(result, reels + "," + bonus)!);
                        cases++;
                    }

                    foreach (var reels in untiered)
                    {
                        Assert.Empty(Rules.PoppedGates(result, reels + "," + bonus)!);
                        cases++;
                    }
                }

                Assert.Null(Rules.PoppedGates(result + " ", "grandJP,grandJP,grandJP,odd"));
            }
        }

        Assert.Equal(2 * 5 * 7 * 7, cases);
    }

    [Theory]
    [InlineData("3", "grandJP,grandJP,grandJP,3_red", "3_red", XocDiaC5JackpotTier.Grand)] // #859441, and #857934 alike
    [InlineData("1", "minorJP,minorJP,minorJP,odd", "odd", XocDiaC5JackpotTier.Minor)] // #859433
    [InlineData("2", "minorJP,minorJP,minorJP,2_red", "2_red", XocDiaC5JackpotTier.Minor)] // #859204
    [InlineData("3", "minorJP,minorJP,minorJP,3_red", "3_red", XocDiaC5JackpotTier.Minor)] // #858312
    public void The_upstreams_last_five_pops_pop_on_their_bet_type_and_tier(string result, string values, string betType, XocDiaC5JackpotTier tier)
    {
        Assert.True(XocDiaC5Gates.TryParseWireName(betType, out var gate));
        Assert.Equal([XocDiaC5Gates.GateOf(gate)], Rules.PoppedGates(result, values)!);
        Assert.True(XocDiaC5JackpotSlot.TryRead(values, out var slot));
        Assert.Equal(tier, slot.Tier);
    }

    [Fact]
    public void The_live_rounds_that_did_not_pop_do_not_pop()
    {
        // Rounds 859629…859633, captured live on 2026-11-16: each its result and slot, isJackpot false at each 104.
        foreach (var (result, slot) in new[] { ("1", "6,minorJP,minorJP,2_red"), ("1", "grandJP,minorJP,9,0_red"), ("3", "2,minorJP,minorJP,3_red"), ("3", "minorJP,2,5,1_red"), ("2", "minorJP,grandJP,minorJP,4_red") })
        {
            Assert.Empty(Rules.PoppedGates(result, slot)!);
        }
    }

    /// <summary>
    /// The core's step B2 (2026-11-18): 329 PAYS its pops through the core — its rules are jackpot rules, the pool the popped tier's at the
    /// result (the 104's jackpotAmount), never the open meter, which is the GRAND's.
    /// </summary>
    [Fact]
    public void Its_rules_are_jackpot_rules_whose_pool_is_the_amount_at_the_result()
    {
        Assert.Equal(LiveJackpotPoolSource.ResultAmount, Assert.IsAssignableFrom<ILiveJackpotRules>(Rules).PoolSource);
    }

    /// <summary>
    /// The upstream raises its pop flag on a slot of three reels on one NUMBER too, where the bowl wins its bonus gate (the prod mirror,
    /// 17–18/11: 7 flagged, each a won bonus gate; 8 not, each a lost one; none in its pop history 117 — it is the slot's multiplier): no tier
    /// pops there, and the rules say the flag is no pop. One number whose bonus gate the bowl does not win, a slot of one TIER, or of mixed
    /// reels, is never such a flag — a flag there may be a pop the rules miss, or the upstream changed.
    /// </summary>
    [Theory]
    [InlineData("1", "5,5,5,1_red", true)]
    [InlineData("2", "2,2,2,2_red", true)]
    [InlineData("1", "2,2,2,odd", true)]
    [InlineData("3", "2,2,2,odd", true)]
    [InlineData("2", "2,2,2,odd", false)]
    [InlineData("3", "3,3,3,2_red", false)]
    [InlineData("2", "minorJP,minorJP,minorJP,4_red", false)]
    [InlineData("3", "grandJP,grandJP,grandJP,3_red", false)]
    [InlineData("1", "2,2,5,odd", false)]
    [InlineData("1", "minorJP,2,5,1_red", false)]
    [InlineData("1", "not a slot", false)]
    public void A_flag_on_a_slot_of_one_number_is_no_pop(string result, string slot, bool notAPop)
    {
        ILiveJackpotRules rules = Rules;
        Assert.Equal(notAPop, rules.FlagIsNotAPop(result, slot));
        if (XocDiaC5JackpotSlot.LightningOf(slot) is { } lightning)
        {
            Assert.Equal(notAPop, rules.FlagIsNotAPop(result + "|" + lightning, slot));
        }

        if (notAPop)
        {
            Assert.Empty(rules.PoppedGates(result, slot)!);
        }
    }
    /// <summary>
    /// The lightning a slot names (live-core-15): its bonus gate and X when the three reels show one of the page's multiplier pictures X2…X9
    /// alike — the upstream's 118 <c>jackpot.multiplier</c> is the reels' number (5,5,5 ⇒ 5; 3,3,3 ⇒ 3; 2,2,2 ⇒ 2) —; none on reels of a tier
    /// or of a mix; null — no result kept, the round voids — on a slot that is not the page's or on one number it has no picture of.
    /// </summary>
    [Theory]
    [InlineData("5,5,5,1_red", "1_red=5")] // 77785-179492284147777800, the 118's multiplier 5
    [InlineData("3,3,3,1_red", "1_red=3")] // 77785-179497665226177800 (#862091), multiplier 3
    [InlineData("2,2,2,2_red", "2_red=2")] // 77785-179499986593977800, multiplier 2
    [InlineData("9,9,9,4_red", "4_red=9")]
    [InlineData("7,7,7,even", "even=7")]
    [InlineData("grandJP,grandJP,grandJP,3_red", "")]
    [InlineData("minorJP,minorJP,minorJP,odd", "")]
    [InlineData("6,minorJP,minorJP,2_red", "")]
    [InlineData("2,2,5,odd", "")]
    [InlineData("2,2,minorJP,odd", "")]
    [InlineData("1,4,6,odd", "")]
    [InlineData("1,1,1,odd", null)]
    [InlineData("10,10,10,odd", null)]
    [InlineData("02,02,02,odd", null)]
    [InlineData("0,0,0,odd", null)]
    [InlineData("3,3,3,5_red", null)]
    [InlineData("not a slot", null)]
    [InlineData(null, null)]
    public void A_slot_names_the_lightning_of_its_bonus_gate_and_multiplier(string? slot, string? lightning) =>
        Assert.Equal(lightning, XocDiaC5JackpotSlot.LightningOf(slot));

    /// <summary>
    /// Every result × every bonus gate × every multiplier: the bonus gate, when the bowl wins it, returns the stake and its profit X times
    /// over — 1 + (rate − 1) × X, the house paying the extra —; when the bowl does not win it, nothing; every other gate its table's rate.
    /// Mutations: dropping X fails it on the multiplied gates; paying X on a bonus gate the bowl misses, or on the round's other winning gate,
    /// fails it on those.
    /// </summary>
    [Fact]
    public void The_bonus_gate_the_bowl_wins_returns_its_profit_x_times_over_and_no_other_gate_is_multiplied()
    {
        var multiplied = 0;
        var missed = 0;
        for (var reds = 0; reds <= 4; reds++)
        {
            foreach (var bonus in SceneNames)
            {
                for (var x = 2; x <= 9; x++)
                {
                    var returns = Rules.Returns(Result(reds, bonus + "=" + x.ToString(CultureInfo.InvariantCulture)))!;
                    Assert.Equal(7, returns.Count);
                    foreach (var name in SceneNames)
                    {
                        Assert.True(XocDiaC5Gates.TryParseWireName(name, out var gate));
                        var wins = PageWinners(reds).Contains(name, StringComparer.Ordinal);
                        var expected = !wins ? 0 : name == bonus ? 10_000 + ((Rates[name] - 10_000) * x) : Rates[name];
                        Assert.Equal(expected, returns[XocDiaC5Gates.GateOf(gate)]);
                        if (name == bonus)
                        {
                            if (wins)
                            {
                                multiplied++;
                            }
                            else
                            {
                                missed++;
                            }
                        }
                    }
                }
            }
        }

        // Each result wins two of the seven gates: 5 × 2 × 8 multiplied, 5 × 5 × 8 missed.
        Assert.Equal(80, multiplied);
        Assert.Equal(200, missed);
    }

    /// <summary>
    /// What the upstream paid, as its 118 of every player shows (2026-11-18): a winner on the bonus gate alone got back winAmount / betAmount
    /// = 15.5 (1_red, X5: 13 players), 9.7 (1_red, X3: 4 players), 4.2 (2_red, X2: 27 players) — our table, on the round's result composed
    /// from its slot, pays each the same to the coin; the round's other winning gate at its rate.
    /// </summary>
    [Theory]
    [InlineData(1, "5,5,5,1_red", "1_red", 1_000_000, 15_500_000)]
    [InlineData(1, "3,3,3,1_red", "1_red", 4_600_000, 44_620_000)]
    [InlineData(2, "2,2,2,2_red", "2_red", 500_000, 2_100_000)]
    [InlineData(1, "3,3,3,1_red", "odd", 1_000_000, 1_950_000)]
    public void A_round_composed_from_its_slot_pays_what_the_upstream_paid(int reds, string slot, string gateName, long stake, long paid)
    {
        var result = LiveLightning.Compose(reds.ToString(CultureInfo.InvariantCulture), XocDiaC5JackpotSlot.LightningOf(slot)!);
        Assert.True(XocDiaC5Gates.TryParseWireName(gateName, out var gate));
        Assert.Equal(paid, stake * Rules.Returns(result)![XocDiaC5Gates.GateOf(gate)] / LiveSettlement.BasisPoints);
        Assert.Equal(XocDiaC5Gates.ResultWords(reds), Rules.ResultWords(result));
    }

    /// <summary>
    /// A result whose lightning is not what <see cref="XocDiaC5JackpotSlot.LightningOf"/> writes is never priced — the round voids and refunds
    /// rather than pay on a guess.
    /// </summary>
    [Theory]
    [InlineData("1|1_red=1")]
    [InlineData("1|1_red=10")]
    [InlineData("1|1_red=03")]
    [InlineData("1|1_red=0")]
    [InlineData("1|5_red=3")]
    [InlineData("1|1_RED=3")]
    [InlineData("1|straight:5=3")]
    [InlineData("1|1_red=3,odd=2")]
    [InlineData("1|1_red=3|")]
    [InlineData("1|1_red=")]
    [InlineData("1|=3")]
    [InlineData("|1_red=3")]
    [InlineData("5|")]
    [InlineData("5|1_red=3")]
    [InlineData("1 |")]
    [InlineData("1|1_red=3 ")]
    [InlineData("")]
    [InlineData("5")]
    public void A_result_whose_lightning_is_not_the_slots_is_never_paid(string resultRaw)
    {
        Assert.Null(Rules.Returns(resultRaw));
        Assert.False(XocDiaC5JackpotRules.TryReadResult(resultRaw, out _, out _));
    }

    /// <summary>
    /// The most one gate can hold, on the largest multiplied return (4 Đỏ / 4 Trắng at X9: 1 315 000 basis points), is paid within the
    /// JavaScript-safe range (CLAUDE.md rule 13) and within the returns the core takes.
    /// </summary>
    [Fact]
    public void The_largest_multiplied_bet_is_paid_within_the_javascript_safe_range()
    {
        var most = XocDiaC5JackpotRules.MultipliedReturnBp(XocDiaC5JackpotRules.FourReturnBp, XocDiaC5JackpotSlot.MostMultiplier);
        Assert.Equal(1_315_000, most);
        Assert.True(most <= LiveSettlement.MostReturnBp);
        Assert.True(Rules.Limits.MostPerGate * (long)most / LiveSettlement.BasisPoints <= MoneyLimits.MaxAbsoluteAmount);
    }
}
