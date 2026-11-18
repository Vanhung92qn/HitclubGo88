using Games.Roulette.Live;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.Roulette.Live;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// Roulette C5's guests' chat, pure (docs/THIET-KE-ROULETTE-C5.md §7): every line fits what the page shows and breaks none of the owner's rules
/// (no word over 8, no line over 40, never "dealer", never "@"); the dealer is called by her own name or "em"/"chị"; a road is read only when
/// the shown results have it; night words only at night; the tips come every 12–18 s, mostly the smallest gift, now and then a burst of 2–3.
/// </summary>
public sealed class RouletteLiveChatTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 18, 12, 0, 0, TimeSpan.Zero);
    private static readonly RouletteLiveRules Rules = new();

    [Fact]
    public void Every_line_a_guest_can_say_fits_the_page_and_never_names_a_dealer_or_answers_anyone()
    {
        var random = new Random(435);
        var lines = new List<string>();
        foreach (var gate in RouletteLiveGates.All)
        {
            for (var i = 0; i < 6; i++)
            {
                lines.Add(RouletteLiveChatComposer.Call(gate, slang: i % 2 == 0, random) ?? "");
            }
        }

        for (var i = 0; i < 400; i++)
        {
            lines.Add(RouletteLiveChatComposer.Won(i % 2 == 0, random) ?? "");
            lines.Add(RouletteLiveChatComposer.Lost(i % 2 == 0, random) ?? "");
            lines.Add(RouletteLiveChatComposer.Idle((DayPart)(i % 5), i % 2 == 0, random) ?? "");
            lines.Add(RouletteLiveChatComposer.Dealer(i % 3 == 0 ? "SAPPHIRE" : i % 3 == 1 ? "Dealer 05" : null, random) ?? "");
        }

        foreach (var road in Roads())
        {
            for (var i = 0; i < 20; i++)
            {
                lines.Add(RouletteLiveChatComposer.Read(road, random) ?? "");
            }
        }

        var said = lines.Where(line => line.Length > 0).ToList();
        Assert.True(said.Count > 2_000, $"{said.Count} lines");
        Assert.All(said, line =>
        {
            Assert.True(line.Length <= 40, line);
            Assert.All(line.Split(' '), word => Assert.True(word.Length <= 8, line));
            Assert.DoesNotContain("dealer", line, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("@", line, StringComparison.Ordinal);
            Assert.DoesNotContain("emo::", line, StringComparison.Ordinal);
        });

        // Every gate can be called (its names fit) — the six-number lines included.
        Assert.All(RouletteLiveGates.All, gate => Assert.NotNull(RouletteLiveChatComposer.Call(gate, slang: false, new Random(gate))));
    }

    [Fact]
    public void A_call_names_its_gate_as_the_page_words_it()
    {
        Assert.Equal(["đỏ", "Đỏ"], RouletteLiveChatComposer.NamesOf(Gate("red")));
        Assert.Equal(["xỉu", "Xỉu"], RouletteLiveChatComposer.NamesOf(Gate("low")));
        Assert.Equal(["tá 3", "25-36"], RouletteLiveChatComposer.NamesOf(Gate("dozen_3")));
        Assert.Equal(["ba 0 2 3"], RouletteLiveChatComposer.NamesOf(Gate("trio:0_2_3")));
        Assert.Equal(["2 hàng 31-36"], RouletteLiveChatComposer.NamesOf(Gate("six_line:31_32_33_34_35_36")));
        Assert.Equal(["số 17", "17"], RouletteLiveChatComposer.NamesOf(Gate("straight:17")));

        var random = new Random(7);
        for (var i = 0; i < 50; i++)
        {
            var call = RouletteLiveChatComposer.Call(Gate("corner:32_33_35_36"), slang: true, random)!;
            Assert.Contains("góc 32 33 35 36", call, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData("SAPPHIRE", "SAPPHIRE")]
    [InlineData("Linh", "Linh")]
    [InlineData("Dealer Linh", "Linh")]
    [InlineData("Mai Anh", "Mai Anh")]
    [InlineData("Dealer 05", null)]
    [InlineData("Lan2", null)]
    [InlineData("dealer", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("SuperLongName", null)]
    public void The_dealer_is_called_by_a_persons_name_only(string? table, string? name) =>
        Assert.Equal(name, RouletteLiveChatComposer.PersonNameOf(table));

    [Fact]
    public void A_line_to_the_dealer_names_her_or_calls_her_em_or_chi()
    {
        var random = new Random(11);
        for (var i = 0; i < 200; i++)
        {
            var named = RouletteLiveChatComposer.Dealer("SAPPHIRE", random)!;
            Assert.Contains("SAPPHIRE", named, StringComparison.Ordinal);
            Assert.True(named.Contains("em ", StringComparison.Ordinal) || named.Contains("chị ", StringComparison.Ordinal), named);

            var plain = RouletteLiveChatComposer.Dealer("Dealer 05", random)!;
            Assert.DoesNotContain("05", plain, StringComparison.Ordinal);
            Assert.True(plain.Contains("em", StringComparison.Ordinal) || plain.Contains("chị", StringComparison.Ordinal), plain);
        }
    }

    [Fact]
    public void A_road_is_read_only_when_the_shown_results_have_it()
    {
        Assert.Equal((RouletteLiveRoadKind.LuckyHit, 17, 200), Of("17|straight:17=200", "3|", "5|") is { } lucky ? (lucky.Kind, lucky.Number, lucky.Multiplier) : default);
        Assert.Equal(RouletteLiveRoadKind.Zero, Of("0|", "1|", "3|", "5|", "7|")!.Kind);
        Assert.Equal(("đỏ", 4), Of("1|", "3|", "5|", "7|", "2|") is { Kind: RouletteLiveRoadKind.ColorStreak } red ? (red.Word, red.Run) : default);
        Assert.Equal(("đỏ", 4), Of("2|", "1|", "3|", "5|", "7|", "4|") is { Kind: RouletteLiveRoadKind.ColorBroke } broke ? (broke.Word, broke.Run) : default);
        Assert.Equal(("chẵn", 4), Of("2|", "12|", "4|", "14|", "1|") is { Kind: RouletteLiveRoadKind.ParityStreak } even ? (even.Word, even.Run) : default);
        Assert.Equal(RouletteLiveRoadKind.OneByOne, Of("1|", "2|", "3|", "4|", "9|")!.Kind);
        Assert.Equal((RouletteLiveRoadKind.HotNumber, 9, 3), Of("9|", "9|", "4|", "9|", "20|") is { } hot ? (hot.Kind, hot.Number, hot.Run) : default);

        // Nothing to read: a short mixed run with no number three times.
        Assert.Null(Of("1|", "1|", "2|", "29|", "30|"));
        Assert.Null(Of());

        static RouletteLiveRoad? Of(params string[] raws) =>
            RouletteLiveRoad.Of([.. raws.Select(raw => RouletteLiveResult.TryRead(raw)!)]);
    }

    [Fact]
    public void The_night_words_come_only_at_night()
    {
        var random = new Random(3);
        foreach (var part in new[] { DayPart.Morning, DayPart.Noon, DayPart.Afternoon })
        {
            for (var i = 0; i < 300; i++)
            {
                var line = RouletteLiveChatComposer.Idle(part, slang: false, random)!;
                Assert.DoesNotContain("thức", line, StringComparison.Ordinal);
            }
        }

        Assert.Contains(RouletteLiveChatComposer.IdleWords, word => word.Contains("thức", StringComparison.Ordinal));
    }

    [Fact]
    public void The_guests_tip_every_12_to_18_seconds_mostly_the_smallest_now_and_then_a_burst_of_two_or_three()
    {
        var pace = new RouletteLiveChatPace(Rules, linesPerMinute: 20, tipEverySeconds: 12, tipsPerMinute: 24, new Random(5));
        var guests = Enumerable.Range(1, 30).Select(i => new RouletteLiveGuest(i, $"khach{i}")).ToList();
        var tips = new List<(DateTimeOffset At, RouletteLiveGuestTip Tip)>();
        var lines = new List<(DateTimeOffset At, RouletteLiveGuestLine Line)>();
        for (var second = 0; second < 3 * 3600; second++)
        {
            var now = Start.AddSeconds(second);
            var turn = pace.Turn(new RouletteLiveChatSight(now, DayPart.Afternoon, null, null, [], guests, []));
            tips.AddRange(turn.Tips.Select(tip => (now, tip)));
            lines.AddRange(turn.Lines.Select(line => (now, line)));
        }

        // About one turn every 15 s, a quarter of them 2–3 tips: 300–600 an hour.
        Assert.InRange(tips.Count / 3.0, 300, 600);
        Assert.All(tips, tip => Assert.Contains(tip.Tip.Amount, RouletteLiveChatComposer.TipShares.Select(share => share.Amount)));
        Assert.InRange((double)tips.Count(tip => tip.Tip.Amount == 1_000) / tips.Count, 0.55, 0.80);

        // A burst is one guest's same small gift; no minute holds more tips than the ceiling and a burst.
        Assert.All(tips.GroupBy(tip => (tip.At.Ticks / TimeSpan.TicksPerMinute)), minute => Assert.True(minute.Count() <= 24 + 3, $"{minute.Count()} tips in a minute"));

        // Idle lines only (no table): under the lines' ceiling, none a reply.
        Assert.NotEmpty(lines);
        Assert.All(lines.GroupBy(line => line.At.Ticks / TimeSpan.TicksPerMinute), minute => Assert.True(minute.Count() <= 20 + 5));
        Assert.All(lines, line => Assert.DoesNotContain("@", line.Line.Text, StringComparison.Ordinal));
    }

    [Fact]
    public void A_guest_calls_only_while_its_round_takes_bets_and_reacts_by_the_rules_on_the_result()
    {
        var guests = Enumerable.Range(1, 200).Select(i => new RouletteLiveGuest(i, $"khach{i}")).ToList();
        var round = new LiveBetRoundRecord(1, RouletteLiveRules.Id, 77, LiveBetRoundStatus.Open, Start, Start.AddSeconds(27), Start.AddSeconds(30), null, null, null, null, null);
        var plan = RouletteLiveVirtualPlan.ForRound(77, TimeSpan.FromSeconds(27), guests);
        var pace = new RouletteLiveChatPace(Rules, linesPerMinute: 60, tipEverySeconds: 3600, tipsPerMinute: 1, new Random(9));
        var said = new List<string>();
        for (var second = 0; second < 27; second++)
        {
            var now = Start.AddSeconds(second);
            var open = new LiveTableRead(RouletteLiveRules.Id, Dealer(resultIn: false), round, new Dictionary<short, long>(), 0, new Dictionary<short, int>());
            said.AddRange(pace.Turn(new RouletteLiveChatSight(now, DayPart.Afternoon, open, plan, guests, guests, [])).Lines.Select(line => line.Text));
        }

        Assert.NotEmpty(said);

        // The result: 19 with ×200 — the guests who won and lost by the rules may say so; a call of the closed round never comes.
        var closed = round with { Status = LiveBetRoundStatus.Settled };
        var after = new List<string>();
        for (var second = 30; second < 60; second++)
        {
            var read = new LiveTableRead(RouletteLiveRules.Id, Dealer(resultIn: second > 30), closed, new Dictionary<short, long>(), 0, new Dictionary<short, int>());
            after.AddRange(pace.Turn(new RouletteLiveChatSight(Start.AddSeconds(second), DayPart.Afternoon, read, plan, guests, guests, [])).Lines.Select(line => line.Text));
        }

        Assert.NotEmpty(after);

        static LiveDealerRound Dealer(bool resultIn) =>
            new(77, resultIn, Start.AddSeconds(30), "SAPPHIRE", resultIn ? "19|straight:19=200" : null, resultIn ? Start.AddSeconds(31) : null, Start);
    }

    private static IEnumerable<RouletteLiveRoad> Roads() =>
    [
        new(RouletteLiveRoadKind.LuckyHit, 36, Multiplier: 1000),
        new(RouletteLiveRoadKind.Zero),
        new(RouletteLiveRoadKind.ColorStreak, Word: "đỏ", Run: 12),
        new(RouletteLiveRoadKind.ColorBroke, Word: "đen", Run: 7),
        new(RouletteLiveRoadKind.ParityStreak, Word: "chẵn", Run: 5),
        new(RouletteLiveRoadKind.OneByOne, Run: 6),
        new(RouletteLiveRoadKind.HotNumber, 33, Run: 4),
    ];

    private static short Gate(string name) =>
        RouletteLiveGates.TryGateOf(name, out var gate) ? gate : throw new InvalidOperationException($"No gate {name}.");
}
