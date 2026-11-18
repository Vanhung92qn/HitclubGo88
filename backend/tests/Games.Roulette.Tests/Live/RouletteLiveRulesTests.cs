using System.Globalization;
using Games.Roulette.Live;
using Platform.Core.Live;

namespace Games.Roulette.Tests.Live;

/// <summary>
/// Roulette C5's rules (docs/THIET-KE-ROULETTE-C5.md §3) over every number the ball can fall on, with and without lucky numbers, and every
/// one of the 156 gates the page can bet on. The oracle builds the page's gate names from the board itself (rows of three, the zero beside
/// the first column — the names the page's scene holds, docs/HOP-DONG-ROULETTE-C5.md §4), reads the numbers each covers off its NAME and
/// pays it from the page's own table (its rules image: "Cược đơn 1:30 – 1000", đôi 1:18, dãy 1:12, góc 1:9, hai hàng 1:6, cột / tá 1:3,
/// the even bets 1:2) — it never asks the family's gate table or paytable the rules use. The Dealer's table is the second judge: every round
/// captured from it must win exactly the outside gates its frame 104 named. Anything not in the one result form is not a result: null, so
/// the round is refunded and never paid on a guess.
/// </summary>
public sealed class RouletteLiveRulesTests
{
    private static readonly int[] Reds = [1, 3, 5, 7, 9, 12, 14, 16, 18, 19, 21, 23, 25, 27, 30, 32, 34, 36];

    /// <summary>Every name the page can send, built from the board.</summary>
    private static readonly string[] PageNames = BuildPageNames();

    private readonly RouletteLiveRules _rules = new();

    /// <summary>
    /// Rounds of the Dealer's table 77886 as its frames told them (H:\game-live\capture\c5-roulette-77886-2026-11-17T0643.jsonl): the 101
    /// <c>result</c> frame's number and multipliers, and the 104 frame's <c>win_options</c>, verbatim.
    /// </summary>
    public static TheoryData<long, string, string[]> DealerRounds() => new()
    {
        { 285214, "19|straight:33=40", ["straight:19", "red", "odd", "high", "dozen_2", "column_1"] },
        { 285215, "2|straight:15=40,straight:26=50,straight:36=50,straight:5=200", ["straight:2", "black", "even", "low", "dozen_1", "column_2"] },
        { 285216, "0|straight:16=200,straight:29=40,straight:9=200", ["straight:0"] },
        { 285217, "24|straight:18=50,straight:2=88,straight:22=40", ["straight:24", "black", "even", "high", "dozen_2", "column_3"] },
    };

    [Fact]
    public void Every_gate_on_every_number_with_or_without_lucky_numbers_returns_what_the_page_says()
    {
        var seen = 0;
        for (var number = 0; number <= 36; number++)
        {
            var other = (number + 7) % 37;
            foreach (var (raw, hitMultiplier) in new (string, int?)[]
            {
                (Text(number) + "|", null),
                (Text(number) + "|straight:" + Text(number) + "=200", 200),
                (Text(number) + "|straight:" + Text(other) + "=500", null),
                (Lucky(number, (number, 1000), (other, 40)), 1000),
            })
            {
                var returns = _rules.Returns(raw);
                Assert.NotNull(returns);
                Assert.Equal(156, returns.Count);
                foreach (var name in PageNames)
                {
                    Assert.True(RouletteLiveGates.TryGateOf(name, out var gate), name);
                    Assert.True(returns.TryGetValue(gate, out var basisPoints), $"{raw}: no return for {name}");
                    Assert.Equal(PageMultiple(name, number, hitMultiplier) * 10_000, basisPoints);
                    seen++;
                }
            }
        }

        Assert.Equal(37 * 4 * 156, seen);
    }

    [Theory]
    [MemberData(nameof(DealerRounds))]
    public void A_round_the_dealer_played_wins_exactly_the_outside_gates_its_table_named(long round, string raw, string[] winOptions)
    {
        var returns = _rules.Returns(raw);
        Assert.NotNull(returns);

        // The table names the straight bet and the outside gates that win; the inside bets it leaves out.
        var winning = returns
            .Where(pair => pair.Value > 0)
            .Select(pair => RouletteLiveGates.NameOf(pair.Key))
            .Where(name => !name.Contains(':', StringComparison.Ordinal) || name.StartsWith("straight:", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal);
        Assert.True(winning.SequenceEqual(winOptions.Order(StringComparer.Ordinal)), $"round {round} ({raw})");
    }

    [Fact]
    public void A_lucky_number_lifts_its_own_straight_bet_and_nothing_else()
    {
        var returns = _rules.Returns("2|straight:2=88,straight:5=200")!;

        Assert.Equal(880_000, returns[Gate("straight:2")]);
        Assert.Equal(0, returns[Gate("straight:5")]);
        Assert.Equal(180_000, returns[Gate("split:2_5")]);
        Assert.Equal(120_000, returns[Gate("trio:0_2_3")]);
        Assert.Equal(20_000, returns[Gate("black")]);

        var plain = _rules.Returns("2|straight:5=200")!;
        Assert.Equal(300_000, plain[Gate("straight:2")]);
    }

    [Fact]
    public void Zero_wins_its_straight_its_splits_and_the_trios_and_loses_every_outside_bet()
    {
        var returns = _rules.Returns("0|")!;
        var winning = returns.Where(pair => pair.Value > 0).Select(pair => RouletteLiveGates.NameOf(pair.Key)).Order(StringComparer.Ordinal);

        Assert.Equal(["split:0_1", "split:0_2", "split:0_3", "straight:0", "trio:0_1_2", "trio:0_2_3"], winning);
    }

    [Theory]
    [InlineData("19")]
    [InlineData("")]
    [InlineData("|")]
    [InlineData("37|")]
    [InlineData("-1|")]
    [InlineData("07|")]
    [InlineData("00|")]
    [InlineData(" 7|")]
    [InlineData("7 |")]
    [InlineData("7| straight:7=200")]
    [InlineData("7|straight:7=200 ")]
    [InlineData("7||")]
    [InlineData("7|straight:7=200|")]
    [InlineData("7|straight:7=29")]
    [InlineData("7|straight:7=1001")]
    [InlineData("7|straight:7=1000000")]
    [InlineData("7|straight:7=0200")]
    [InlineData("7|straight:7=200,")]
    [InlineData("7|,straight:7=200")]
    [InlineData("7|straight:8=200,straight:7=50")]
    [InlineData("7|straight:5=200,straight:15=40")]
    [InlineData("7|straight:7=200,straight:7=300")]
    [InlineData("7|straight:37=200")]
    [InlineData("7|straight:07=200")]
    [InlineData("7|straight:7=")]
    [InlineData("7|=200")]
    [InlineData("7|straight:=200")]
    [InlineData("7|7=200")]
    [InlineData("7|7:200")]
    [InlineData("7|split:7_8=200")]
    [InlineData("7|Straight:7=200")]
    [InlineData("7|straight:7:200")]
    [InlineData("１９|")]
    [InlineData("19|straight:5=２００")]
    [InlineData("red|")]
    public void Anything_but_the_one_result_form_is_not_a_result(string raw)
    {
        Assert.Null(_rules.Returns(raw));
        Assert.Null(RouletteLiveResult.TryRead(raw));
        Assert.Equal(raw, _rules.ResultWords(raw));
    }

    [Theory]
    [InlineData("0|")]
    [InlineData("36|")]
    [InlineData("19|straight:33=40")]
    [InlineData("2|straight:15=40,straight:26=50,straight:36=50,straight:5=200")]
    [InlineData("17|straight:0=30,straight:17=1000,straight:36=888")]
    public void A_result_reads_back_to_its_own_form(string raw)
    {
        var result = RouletteLiveResult.TryRead(raw);

        Assert.NotNull(result);
        Assert.Equal(raw, result.Write());
        Assert.Equal(raw, RouletteLiveResult.Of(result.Number, result.Lucky).Write());
    }

    [Fact]
    public void A_result_from_parts_is_written_in_order_and_refuses_what_cannot_be()
    {
        Assert.Equal("4|straight:12=200,straight:3=50", RouletteLiveResult.Of(4, new Dictionary<int, int> { [3] = 50, [12] = 200 }).Write());
        Assert.Equal("4|", RouletteLiveResult.Of(4, new Dictionary<int, int>()).Write());
        Assert.Throws<ArgumentOutOfRangeException>(() => RouletteLiveResult.Of(37, new Dictionary<int, int>()));
        Assert.Throws<ArgumentOutOfRangeException>(() => RouletteLiveResult.Of(4, new Dictionary<int, int> { [3] = 29 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => RouletteLiveResult.Of(4, new Dictionary<int, int> { [37] = 50 }));
        Assert.Null(RouletteLiveResult.TryRead(null));
        Assert.Null(RouletteLiveResult.TryReadLightning(null));
        Assert.Empty(RouletteLiveResult.TryReadLightning("")!);
        Assert.Equal(new Dictionary<int, int> { [5] = 200, [15] = 40 }, RouletteLiveResult.TryReadLightning("straight:15=40,straight:5=200"));
        Assert.Null(RouletteLiveResult.TryReadLightning("straight:5=200,straight:15=40"));
    }

    [Fact]
    public void Every_name_the_page_sends_is_one_stored_gate_and_back()
    {
        var gates = PageNames.Select(Gate).ToList();

        Assert.Equal(156, PageNames.Length);
        Assert.Equal(156, gates.Distinct().Count());
        Assert.Equal(gates.Order(), RouletteLiveGates.All);
        Assert.Equal(_rules.Gates, RouletteLiveGates.All);
        Assert.DoesNotContain((short)137, RouletteLiveGates.All); // the basket 0-1-2-3: the page's cell for it is switched off
        foreach (var name in PageNames)
        {
            Assert.Equal(name, RouletteLiveGates.NameOf(Gate(name)));
        }

        Assert.Equal((short)18, RouletteLiveGates.StraightOf(17));
        Assert.Equal(Gate("straight:17"), RouletteLiveGates.StraightOf(17));

        foreach (var stranger in new[]
        {
            "trio:0_3_2", "corner:0_1_2_3", "straight:0_1_2_3", "STRAIGHT:1", "straight:37", "straight:01", "straight: 1", "split:1_3",
            "split:2_1", "split:3_4", "street:2_3_4", "corner:3_4_6_7", "six_line:2_3_4_5_6_7", "dozen_4", "column_0", "red ", "Red", "",
            null,
        })
        {
            Assert.False(RouletteLiveGates.TryGateOf(stranger, out _), stranger ?? "null");
        }
    }

    [Fact]
    public void The_limits_are_the_ones_the_owner_approved_and_no_gate_excludes_another()
    {
        Assert.Equal((short)435, _rules.GameId);
        Assert.Equal(0, _rules.RakeBp);
        Assert.True(_rules.Limits.AreSound);
        Assert.Equal(new LiveStakeLimits(10_000, 10_000, 500_000_000, 3_000_000_000), _rules.Limits);
        Assert.Empty(_rules.ExclusiveGates);
    }

    [Theory]
    [InlineData("straight:17", "Đơn 17")]
    [InlineData("split:0_1", "Đôi 0-1")]
    [InlineData("street:1_2_3", "Dãy 1-2-3")]
    [InlineData("trio:0_2_3", "Ba 0-2-3")]
    [InlineData("corner:1_2_4_5", "Góc 1-2-4-5")]
    [InlineData("six_line:31_32_33_34_35_36", "Hai Hàng 31-32-33-34-35-36")]
    [InlineData("column_2", "Cột 2")]
    [InlineData("dozen_3", "Tá 25-36")]
    [InlineData("red", "Đỏ")]
    [InlineData("black", "Đen")]
    [InlineData("even", "Chẵn")]
    [InlineData("odd", "Lẻ")]
    [InlineData("low", "Xỉu")]
    [InlineData("high", "Tài")]
    public void A_gate_is_said_as_the_page_says_it(string name, string words) =>
        Assert.Equal(words, _rules.GateWords(Gate(name)));

    [Theory]
    [InlineData("19|", "19 Đỏ")]
    [InlineData("17|", "17 Đen")]
    [InlineData("2|straight:5=200", "2 Đen")]
    [InlineData("0|straight:9=200", "0")]
    [InlineData("19|straight:19=200,straight:36=50", "19 Đỏ · X200")]
    public void A_result_is_said_with_its_colour_and_its_lucky_multiplier(string raw, string words) =>
        Assert.Equal(words, _rules.ResultWords(raw));

    [Fact]
    public void An_unknown_gate_is_said_by_its_number() => Assert.Equal("Cửa 137", _rules.GateWords(137));

    /// <summary>
    /// The core composes the result a lightning table settles on (live-core-11, <see cref="LiveLightning"/>); the rules read that very string,
    /// and what the rules write the core reads back whole. A multiplier the core keeps (1..10 000) but the page's guide does not print
    /// (30..1000), or a key that is not a straight bet, is no result of this version: refunded, never paid.
    /// </summary>
    [Fact]
    public void The_result_the_core_composes_is_the_one_the_rules_read()
    {
        var lightning = LiveLightning.Canonical([new("straight:5", 200), new("straight:15", 40), new("straight:36", 1000), new("straight:0", 30)])!;
        Assert.Equal("straight:0=30,straight:15=40,straight:36=1000,straight:5=200", lightning);
        var read = RouletteLiveResult.TryRead(LiveLightning.Compose("5", lightning));
        Assert.NotNull(read);
        Assert.Equal((5, 200), (read.Number, read.Lucky[5]));
        Assert.Equal(4, read.Lucky.Count);
        Assert.Equal(LiveLightning.Compose("5", lightning), read.Write());
        Assert.True(LiveLightning.TryRead(read.Write(), out var result, out var entries));
        Assert.Equal(("5", 4), (result, entries.Count));
        Assert.Equal(new Dictionary<int, int> { [5] = 200, [15] = 40, [36] = 1000, [0] = 30 }, RouletteLiveResult.TryReadLightning(lightning));
        Assert.Empty(RouletteLiveResult.TryReadLightning("")!);
        Assert.NotNull(RouletteLiveResult.TryRead(LiveLightning.Compose("19", "")));

        // The core keeps these; this version does not pay on them.
        Assert.Null(RouletteLiveResult.TryRead(LiveLightning.Compose("5", "straight:5=2000")));
        Assert.Null(RouletteLiveResult.TryRead(LiveLightning.Compose("5", "straight:5=29")));
        Assert.Null(RouletteLiveResult.TryRead(LiveLightning.Compose("5", "split:5_8=50")));
        Assert.Null(RouletteLiveResult.TryRead(LiveLightning.Compose("37", "straight:5=50")));
        Assert.Null(RouletteLiveResult.TryReadLightning("straight:5=2000"));
        Assert.Null(_rules.Returns(LiveLightning.Compose("5", "straight:5=2000")));
    }

    /// <summary>
    /// Why a result is not one of this version (live-core-12, <see cref="ILiveResultDiagnosis"/>): the code an admin page groups by and the
    /// part that did not read — the core logs them when it refunds the round.
    /// </summary>
    [Theory]
    [InlineData("", "empty", "")]
    [InlineData("12", "lightning-missing", "12")]
    [InlineData("|straight:5=50", "not-a-number", "")]
    [InlineData("07|", "not-a-number", "07")]
    [InlineData(" 7|", "not-a-number", " 7")]
    [InlineData("x|straight:5=50", "not-a-number", "x")]
    [InlineData("37|", "number-out-of-range", "37")]
    [InlineData("19|straight:5=200,straight:15=40", "lightning-unreadable", "straight:5=200,straight:15=40")]
    [InlineData("19|straight:5=50,", "lightning-unreadable", "straight:5=50,")]
    [InlineData("19|straight:5=050", "lightning-unreadable", "straight:5=050")]
    [InlineData("19|split:5_8=50", "key-not-straight", "split:5_8=50")]
    [InlineData("19|straight:37=50", "key-not-straight", "straight:37=50")]
    [InlineData("19|straight:05=50", "key-not-straight", "straight:05=50")]
    [InlineData("19|straight:5=2000", "multiplier-out-of-range", "straight:5=2000")]
    [InlineData("19|straight:15=40,straight:5=29", "multiplier-out-of-range", "straight:5=29")]
    public void A_result_this_version_cannot_read_is_named_with_the_part_that_did_not_read(string raw, string code, string detail)
    {
        var problem = ((ILiveResultDiagnosis)_rules).Diagnose(raw);
        Assert.NotNull(problem);
        Assert.Equal((code, detail), (problem.Code, problem.Detail));
        Assert.False(string.IsNullOrWhiteSpace(problem.Words));
        Assert.True(problem.Code.All(char.IsAscii));
        Assert.Null(_rules.Returns(raw));
    }

    /// <summary>
    /// The diagnosis says nothing exactly when the rules price the result — over every number with and without lucky numbers, the strings
    /// above, the Dealer's captured rounds and ten thousand random strings (none of which may throw) — and its detail stays short.
    /// </summary>
    [Fact]
    public void The_diagnosis_is_silent_exactly_when_the_rules_price_the_result_and_never_throws()
    {
        var raws = new List<string>
        {
            "", "|", "19|", "19||", "a|b|c", "19|straight:5=50|", new string('9', 600) + "|", "19|" + new string('x', 600),
            "19|straight:19=1000", "19|straight:19=1001", "19|straight:19=30", "19|straight:19=29", "19|straight:19=10000",
        };
        for (var number = 0; number <= 36; number++)
        {
            raws.Add(LiveLightning.Compose(number.ToString(CultureInfo.InvariantCulture), ""));
            raws.Add(LiveLightning.Compose(number.ToString(CultureInfo.InvariantCulture), $"straight:{number}=200"));
            raws.Add(LiveLightning.Compose(number.ToString(CultureInfo.InvariantCulture), LiveLightning.Canonical(
                [new($"straight:{(number + 1) % 37}", 1000), new($"straight:{(number + 7) % 37}", 30)])!));
        }

        var random = new Random(435);
        const string alphabet = "0123456789|,=:straightsplitx -";
        for (var i = 0; i < 10_000; i++)
        {
            raws.Add(new string([.. Enumerable.Range(0, random.Next(0, 40)).Select(_ => alphabet[random.Next(alphabet.Length)])]));
        }

        var priced = 0;
        foreach (var raw in raws)
        {
            var problem = ((ILiveResultDiagnosis)_rules).Diagnose(raw);
            var returns = _rules.Returns(raw);
            Assert.True((problem is null) == (returns is not null), $"'{raw}': diagnosis {problem?.Code ?? "none"} but returns {(returns is null ? "none" : "priced")}");
            Assert.True((problem is null) == (RouletteLiveResult.TryRead(raw) is not null), raw);
            Assert.True(problem is null || problem.Detail.Length <= RouletteLiveResult.MostDetailLength + 1, raw);
            priced += problem is null ? 1 : 0;
        }

        Assert.True(priced >= 111, $"only {priced} priced: the check saw too few readable results");
    }

    private static short Gate(string name) =>
        RouletteLiveGates.TryGateOf(name, out var gate) ? gate : throw new InvalidOperationException($"No gate {name}.");

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);

    /// <summary>A result in the core's form, written here without the rules' writer: <c>straight:N=M</c>, keys in ordinal order.</summary>
    private static string Lucky(int number, params (int Number, int Multiplier)[] lucky) =>
        Text(number) + "|" + string.Join(',', lucky
            .Select(pair => ($"straight:{Text(pair.Number)}", pair.Multiplier))
            .OrderBy(pair => pair.Item1, StringComparer.Ordinal)
            .Select(pair => $"{pair.Item1}={Text(pair.Multiplier)}"));

    /// <summary>What the page's own table says a bet on <paramref name="name"/> returns, in stakes, when the ball falls on <paramref name="number"/>.</summary>
    private static int PageMultiple(string name, int number, int? hitMultiplier)
    {
        var (kind, covered) = Covered(name);
        if (!covered.Contains(number))
        {
            return 0;
        }

        return kind switch
        {
            "straight" => hitMultiplier ?? 30,
            "split" => 18,
            "street" or "trio" => 12,
            "corner" => 9,
            "six_line" => 6,
            "column" or "dozen" => 3,
            _ => 2,
        };
    }

    /// <summary>The numbers a name covers, read off the name and the board.</summary>
    private static (string Kind, int[] Numbers) Covered(string name)
    {
        var colon = name.IndexOf(':', StringComparison.Ordinal);
        if (colon >= 0)
        {
            return (name[..colon], [.. name[(colon + 1)..].Split('_').Select(int.Parse)]);
        }

        var one = Enumerable.Range(1, 36);
        return name switch
        {
            "red" => ("red", Reds),
            "black" => ("black", [.. one.Except(Reds)]),
            "odd" => ("odd", [.. one.Where(n => n % 2 == 1)]),
            "even" => ("even", [.. one.Where(n => n % 2 == 0)]),
            "low" => ("low", [.. one.Where(n => n <= 18)]),
            "high" => ("high", [.. one.Where(n => n >= 19)]),
            _ when name.StartsWith("dozen_", StringComparison.Ordinal) => ("dozen", Dozen(int.Parse(name[6..], CultureInfo.InvariantCulture))),
            _ when name.StartsWith("column_", StringComparison.Ordinal) => ("column", [.. one.Where(n => (n - 1) % 3 == int.Parse(name[7..], CultureInfo.InvariantCulture) - 1)]),
            _ => throw new InvalidOperationException(name),
        };
    }

    private static int[] Dozen(int k) => [.. Enumerable.Range((12 * (k - 1)) + 1, 12)];

    /// <summary>
    /// The board: numbers 1..36 in rows of three (n, n+1, n+2 for n = 1, 4, …, 34), zero beside the first row. A split joins two numbers next
    /// to each other in a row or a column, or zero and 1, 2, 3; a corner the four of two rows' adjacent pair; a six line two whole rows.
    /// </summary>
    private static string[] BuildPageNames()
    {
        var names = new List<string>();
        names.AddRange(Enumerable.Range(0, 37).Select(n => $"straight:{n}"));
        names.AddRange(["split:0_1", "split:0_2", "split:0_3"]);
        for (var n = 1; n <= 36; n++)
        {
            if (n % 3 != 0)
            {
                names.Add($"split:{n}_{n + 1}");
            }

            if (n <= 33)
            {
                names.Add($"split:{n}_{n + 3}");
            }
        }

        names.AddRange(["trio:0_1_2", "trio:0_2_3"]);
        for (var row = 1; row <= 34; row += 3)
        {
            names.Add($"street:{row}_{row + 1}_{row + 2}");
            if (row <= 31)
            {
                names.Add($"corner:{row}_{row + 1}_{row + 3}_{row + 4}");
                names.Add($"corner:{row + 1}_{row + 2}_{row + 4}_{row + 5}");
                names.Add($"six_line:{row}_{row + 1}_{row + 2}_{row + 3}_{row + 4}_{row + 5}");
            }
        }

        names.AddRange(["red", "black", "even", "odd", "low", "high", "dozen_1", "dozen_2", "dozen_3", "column_1", "column_2", "column_3"]);
        return [.. names];
    }
}
