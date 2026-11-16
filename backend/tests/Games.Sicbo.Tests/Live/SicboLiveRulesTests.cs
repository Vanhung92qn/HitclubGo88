using Games.Sicbo.Live;
using Platform.Core.Live;

namespace Games.Sicbo.Tests.Live;

/// <summary>
/// Sicbo Live's rules (docs/THIET-KE-SICBO-LIVE.md §3) over every result the Dealer can give — all 216 ordered dice — and every one of the
/// 52 gates the page names. The oracle reads the page's own words (its rules image, docs/HOP-DONG-SICBO-LIVE.md §5.2) off each WIRE NAME
/// and counts the dice itself — it does not call the paytable the rules use. The Dealer's own table is the second judge: every round
/// captured from it (game-live's read-only observer, 2026-11-16, two triples among them) must win exactly the gates its frame 104 named.
/// Anything that is not three faces is not a result: null, so the round is refunded and never paid on a guess.
/// </summary>
public sealed class SicboLiveRulesTests
{
    /// <summary>The page's 52 gate names, in its EntryType order (c5-sicbo-livestream r002/C5SBL_GameUltis.ts:147-260).</summary>
    private static readonly string[] PageNames =
    [
        "odd", "even", "small", "big", "triple",
        "s_triple:1", "s_triple:2", "s_triple:3", "s_triple:4", "s_triple:5", "s_triple:6",
        "dice:1", "dice:2", "dice:3", "dice:4", "dice:5", "dice:6",
        "s_pair:1", "s_pair:2", "s_pair:3", "s_pair:4", "s_pair:5", "s_pair:6",
        "pair:12", "pair:13", "pair:14", "pair:15", "pair:16", "pair:23", "pair:24", "pair:25", "pair:26",
        "pair:34", "pair:35", "pair:36", "pair:45", "pair:46", "pair:56",
        "points:4", "points:5", "points:6", "points:7", "points:8", "points:9", "points:10",
        "points:11", "points:12", "points:13", "points:14", "points:15", "points:16", "points:17",
    ];

    /// <summary>
    /// Rounds of the Dealer's table 77783 as its frame 104 told them: the result and <c>win_options</c>, verbatim (H:\game-live\capture\
    /// c5-322-77783-2026-11-16T1611.jsonl, c5-322-bao-all-2026-11-16T1632.jsonl, c5-322-BAO-2026-11-16T1632.json, c5-322-BAO-2026-11-16T1637.json).
    /// </summary>
    public static TheoryData<string, string, string[]> DealerRounds() => new()
    {
        { "77783-1794845445083", "156", ["big", "even", "dice:1", "dice:5", "dice:6", "pair:15", "pair:16", "pair:56", "points:12"] },
        { "77783-1794845513121", "144", ["small", "odd", "dice:1", "dice:4", "s_pair:4", "pair:14", "points:9"] },
        { "77783-1794845577149", "156", ["big", "even", "dice:1", "dice:5", "dice:6", "pair:15", "pair:16", "pair:56", "points:12"] },
        { "77783-1794845638795", "256", ["big", "odd", "dice:2", "dice:5", "dice:6", "pair:25", "pair:26", "pair:56", "points:13"] },
        { "77783-1794845700428", "156", ["big", "even", "dice:1", "dice:5", "dice:6", "pair:15", "pair:16", "pair:56", "points:12"] },
        { "77783-1794845759262", "124", ["small", "odd", "dice:1", "dice:2", "dice:4", "pair:12", "pair:14", "pair:24", "points:7"] },
        { "77783-1794846727798", "445", ["big", "odd", "dice:4", "s_pair:4", "dice:5", "pair:45", "points:13"] },
        { "77783-1794846798236", "111", ["triple", "s_triple:1", "dice:1", "s_pair:1"] },
        { "77783-1794846995158", "444", ["triple", "s_triple:4", "dice:4", "s_pair:4", "points:12"] },
    };

    private readonly SicboLiveRules _rules = new();

    [Fact]
    public void Every_gate_on_every_result_returns_what_the_page_says_in_basis_points_of_the_stake()
    {
        var seen = 0;
        for (var a = 1; a <= 6; a++)
        {
            for (var b = 1; b <= 6; b++)
            {
                for (var c = 1; c <= 6; c++)
                {
                    var raw = $"{a}{b}{c}";
                    var returns = _rules.Returns(raw);
                    Assert.NotNull(returns);
                    Assert.Equal(52, returns.Count);
                    foreach (var name in PageNames)
                    {
                        Assert.True(SicboLiveGates.TryGateOf(name, out var gate), name);
                        Assert.True(returns.TryGetValue(gate, out var basisPoints), $"{raw}: no return for {name}");
                        Assert.Equal(PageMultiple(name, a, b, c) * 10_000, basisPoints);
                        seen++;
                    }
                }
            }
        }

        Assert.Equal(216 * 52, seen);
    }

    [Theory]
    [MemberData(nameof(DealerRounds))]
    public void A_round_the_dealer_played_wins_exactly_the_gates_its_table_named(string roundId, string result, string[] winOptions)
    {
        var returns = _rules.Returns(result);
        Assert.NotNull(returns);

        var winning = returns.Where(pair => pair.Value > 0).Select(pair => SicboLiveGates.NameOf(pair.Key)).Order(StringComparer.Ordinal);
        Assert.True(winning.SequenceEqual(winOptions.Order(StringComparer.Ordinal)), $"{roundId} ({result})");
    }

    [Fact]
    public void A_triple_wins_its_double_and_its_total_and_loses_tai_xiu_chan_le()
    {
        var returns = _rules.Returns("444")!;

        Assert.Equal(90_000, returns[Gate("s_pair:4")]);
        Assert.Equal(70_000, returns[Gate("points:12")]);
        Assert.Equal(300_000, returns[Gate("triple")]);
        Assert.Equal(1_500_000, returns[Gate("s_triple:4")]);
        Assert.Equal(40_000, returns[Gate("dice:4")]);
        foreach (var side in new[] { "big", "small", "even", "odd" })
        {
            Assert.Equal(0, returns[Gate(side)]);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("14")]
    [InlineData("1456")]
    [InlineData("1,4,5")]
    [InlineData("1-4-5")]
    [InlineData("045")]
    [InlineData("147")]
    [InlineData(" 145")]
    [InlineData("145 ")]
    [InlineData("１４５")]
    [InlineData("abc")]
    [InlineData("chicken-crab-gourd")]
    public void Anything_but_three_faces_is_not_a_result(string raw)
    {
        Assert.Null(_rules.Returns(raw));
        Assert.Null(SicboLiveGates.DiceOf(raw));
        Assert.Equal(raw, _rules.ResultWords(raw));
    }

    [Fact]
    public void Every_name_the_page_sends_is_one_stored_gate_and_back()
    {
        var gates = PageNames.Select(Gate).ToList();

        Assert.Equal(52, gates.Distinct().Count());
        Assert.Equal(Enumerable.Range(1, 52).Select(id => (short)id), gates.Order());
        Assert.Equal(_rules.Gates, SicboLiveGates.All);
        foreach (var name in PageNames)
        {
            Assert.Equal(name, SicboLiveGates.NameOf(Gate(name)));
        }

        foreach (var stranger in new[] { "BIG", "big ", "Big", "pair:21", "pair:11", "points:3", "points:18", "dice:0", "dice:7", "s_pair:7", "s_triple:0", "", null })
        {
            Assert.False(SicboLiveGates.TryGateOf(stranger, out _), stranger ?? "null");
        }
    }

    [Fact]
    public void The_limits_and_the_exclusive_pairs_are_the_ones_the_owner_approved()
    {
        Assert.Equal((short)322, _rules.GameId);
        Assert.Equal(0, _rules.RakeBp);
        Assert.True(_rules.Limits.AreSound);
        Assert.Equal(new LiveStakeLimits(10_000, 10_000, 500_000_000, 26_000_000_000), _rules.Limits);

        var pairs = _rules.ExclusiveGates.Select(pair => pair.Select(SicboLiveGates.NameOf).Order(StringComparer.Ordinal).ToArray()).ToList();
        Assert.Equal(2, pairs.Count);
        Assert.Contains(pairs, pair => pair.SequenceEqual(["big", "small"]));
        Assert.Contains(pairs, pair => pair.SequenceEqual(["even", "odd"]));
    }

    [Theory]
    [InlineData("big", 210)]
    [InlineData("even", 210)]
    [InlineData("s_pair:1", 144)]
    [InlineData("triple", 180)]
    [InlineData("s_triple:1", 150)]
    [InlineData("pair:12", 180)]
    [InlineData("dice:1", 199)]
    [InlineData("points:4", 153)]
    [InlineData("points:6", 160)]
    [InlineData("points:10", 189)]
    public void What_a_gate_gives_back_over_the_216_results_is_the_design_s_return(string name, int perStakeOver216)
    {
        long returned = 0;
        for (var a = 1; a <= 6; a++)
        {
            for (var b = 1; b <= 6; b++)
            {
                for (var c = 1; c <= 6; c++)
                {
                    returned += _rules.Returns($"{a}{b}{c}")![Gate(name)];
                }
            }
        }

        Assert.Equal(perStakeOver216 * 10_000L, returned);
    }

    [Theory]
    [InlineData("145", "1-4-5(Xỉu, Chẵn)")]
    [InlineData("156", "1-5-6(Tài, Chẵn)")]
    [InlineData("256", "2-5-6(Tài, Lẻ)")]
    [InlineData("444", "4-4-4(Bão)")]
    public void A_result_is_said_as_dice_and_side(string raw, string words) => Assert.Equal(words, _rules.ResultWords(raw));

    [Theory]
    [InlineData("big", "Tài")]
    [InlineData("small", "Xỉu")]
    [InlineData("even", "Chẵn")]
    [InlineData("odd", "Lẻ")]
    [InlineData("triple", "Bão Bất Kỳ")]
    [InlineData("s_triple:6", "Bão(6)")]
    [InlineData("s_pair:2", "Đôi(2)")]
    [InlineData("pair:35", "Cặp(3-5)")]
    [InlineData("dice:4", "BỐN")]
    [InlineData("points:11", "Tổng(11)")]
    public void A_gate_is_said_as_the_board_writes_it(string name, string words) => Assert.Equal(words, _rules.GateWords(Gate(name)));

    [Fact]
    public void A_gate_the_game_does_not_have_is_said_by_its_number() => Assert.Equal("Cửa 53", _rules.GateWords(53));

    private static short Gate(string name) =>
        SicboLiveGates.TryGateOf(name, out var gate) ? gate : throw new ArgumentException($"Not a gate: {name}", nameof(name));

    /// <summary>The rules image's "Trả thưởng" column, read off the wire name: N = the stake back N times, the stake included.</summary>
    private static int PageMultiple(string name, params int[] dice)
    {
        var sum = dice.Sum();
        var triple = dice[0] == dice[1] && dice[1] == dice[2];
        int Count(int face) => dice.Count(die => die == face);

        var colon = name.IndexOf(':', StringComparison.Ordinal);
        var kind = colon < 0 ? name : name[..colon];
        var arg = colon < 0 ? "" : name[(colon + 1)..];
        return kind switch
        {
            // "Tài: 11-17 điểm · Xỉu: 4-10 điểm · Chẵn/Lẻ: tổng 3 mặt", 1:2 — "Tài/Xỉu/Chẵn/Lẻ được tính thua khi ra bão bất kỳ".
            "big" => !triple && sum is >= 11 and <= 17 ? 2 : 0,
            "small" => !triple && sum is >= 4 and <= 10 ? 2 : 0,
            "even" => !triple && sum % 2 == 0 ? 2 : 0,
            "odd" => !triple && sum % 2 == 1 ? 2 : 0,
            // "Bão bất kỳ: 3 viên xúc xắc ra trùng số nhau", 1:30 · "Bão cụ thể", 1:150.
            "triple" => triple ? 30 : 0,
            "s_triple" => triple && dice[0] == arg[0] - '0' ? 150 : 0,
            // "Đôi: 2 trong 3 mặt xúc xắc ra trùng số đã cược", 1:9 (a triple too: the Dealer's round 843899).
            "s_pair" => Count(arg[0] - '0') >= 2 ? 9 : 0,
            // "2 xúc xắc: 2 trong 3 mặt xúc xắc ra một cặp số cụ thể", 1:6.
            "pair" => Count(arg[0] - '0') > 0 && Count(arg[1] - '0') > 0 ? 6 : 0,
            // "Mặt xúc xắc: điểm số đã cược xuất hiện 1 / 2 / 3 lần", 1:2 · 1:3 · 1:4.
            "dice" => Count(arg[0] - '0') switch { 0 => 0, 1 => 2, 2 => 3, _ => 4 },
            // "Tổng 4 hoặc 17" 1:51 … "Tổng 10 hoặc 11" 1:7 (a triple's total too: the Dealer's round 843902).
            "points" => sum == int.Parse(arg, System.Globalization.CultureInfo.InvariantCulture)
                ? sum switch { 4 or 17 => 51, 5 or 16 => 25, 6 or 15 => 16, 7 or 14 => 11, 8 or 13 => 8, _ => 7 }
                : 0,
            _ => throw new ArgumentException($"Not a page gate: {name}", nameof(name)),
        };
    }
}
