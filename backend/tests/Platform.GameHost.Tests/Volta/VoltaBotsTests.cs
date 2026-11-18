using Games.Volta;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Volta;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Tests.Volta;

/// <summary>
/// The Volta pages' bots, pure (docs/THIET-KE-VOLTA.md §B.5.9): the virtual table's plan — the same on every host, one side a guest, every chip
/// the page's and down before our close —, the ranking that puts the racers beside the real winners, the guests' words and the board they read.
/// </summary>
public sealed class VoltaBotsTests
{
    private static readonly long[] PageChips = [1_000, 10_000, 50_000, 100_000, 500_000, 5_000_000, 20_000_000];

    private static readonly IReadOnlyList<VoltaGuest> Guests = [.. Enumerable.Range(1, 200).Select(i => new VoltaGuest(10_000 + i, $"khach{i}"))];

    [Fact]
    public void A_rounds_plan_is_the_same_on_every_host_one_side_a_guest_the_pages_chips_all_down_before_the_close()
    {
        var window = TimeSpan.FromSeconds(30);
        var plan = VoltaVirtualPlan.ForRound(313, 406_258, window, Guests);

        Assert.Equal(plan.Bets, VoltaVirtualPlan.ForRound(313, 406_258, window, Guests).Bets);
        Assert.NotEqual(plan.Bets, VoltaVirtualPlan.ForRound(313, 406_259, window, Guests).Bets);
        Assert.NotEqual(plan.Bets, VoltaVirtualPlan.ForRound(325, 406_258, window, Guests).Bets);

        // About 80 % of 200 bet; each guest once, on one side; amounts of the page's chips clicked one to three times; down within 90 % of the window.
        Assert.InRange(plan.Bets.Count, 130, 190);
        Assert.Equal(plan.Bets.Count, plan.Bets.Select(bet => bet.PlayerId).Distinct().Count());
        Assert.Contains(plan.Bets, bet => bet.Side == VoltaGate.Home);
        Assert.Contains(plan.Bets, bet => bet.Side == VoltaGate.Away);
        Assert.All(plan.Bets, bet =>
        {
            Assert.Contains(bet.Amount, PageChips.SelectMany(chip => new[] { chip, chip * 2, chip * 3 }));
            Assert.InRange(bet.At, TimeSpan.Zero, window * VoltaVirtualPlan.LastShare);
        });
        Assert.Equal(plan.Bets.OrderBy(bet => bet.At).ThenBy(bet => bet.PlayerId), plan.Bets);

        // Shown as the betting goes: nothing at its start, everything at its end.
        Assert.Equal(VoltaSideTotals.None, plan.ShownAt(TimeSpan.FromTicks(-1)));
        var all = plan.ShownAt(window);
        Assert.Equal(plan.Bets.Where(bet => bet.Side == VoltaGate.Home).Sum(bet => bet.Amount), all.HomeMoney);
        Assert.Equal(plan.Bets.Count, all.HomeUsers + all.AwayUsers);
        Assert.True(plan.ShownAt(window / 2).HomeMoney <= all.HomeMoney);
    }

    [Fact]
    public void A_round_with_no_window_or_no_bettor_has_no_chip()
    {
        Assert.Empty(VoltaVirtualPlan.ForRound(313, 1, TimeSpan.Zero, Guests).Bets);
        Assert.Empty(VoltaVirtualPlan.ForRound(313, 1, TimeSpan.FromSeconds(30), Guests, betChance: 0).Bets);
        Assert.Empty(VoltaVirtualPlan.ForRound(313, 1, TimeSpan.FromSeconds(30), []).Bets);
    }

    [Fact]
    public void The_ranking_is_the_real_winners_and_the_racers_together_best_first_cut_to_the_pages_rows()
    {
        LiveWinner[] real = [new(7, "anh", 5_000_000), new(8, "binh", 120_000_000)];
        LiveWinner[] racers = [new(101, "racer1", 300_000_000), new(102, "anh", 900_000_000), new(103, "racer3", 1_000_000)];

        Assert.Equal(
            [("racer1", 300_000_000L), ("binh", 120_000_000L), ("anh", 5_000_000L), ("racer3", 1_000_000L)],
            VoltaVirtualTop.Ranked(real, racers, 10));
        Assert.Equal([("racer1", 300_000_000L), ("binh", 120_000_000L)], VoltaVirtualTop.Ranked(real, racers, 2));
        Assert.Equal([("binh", 120_000_000L), ("anh", 5_000_000L)], VoltaVirtualTop.Ranked(real, [], 10));
    }

    [Theory]
    [InlineData(VoltaGate.Home, "Napoli")]
    [InlineData(VoltaGate.Away, "Atletico Madrid")]
    public void A_call_names_the_side_its_guest_bet_and_every_line_fits_the_page(VoltaGate side, string team)
    {
        var random = new Random(7);
        for (var i = 0; i < 200; i++)
        {
            var line = VoltaChatComposer.Call(side, team, random);
            Assert.NotNull(line);
            Assert.True(VoltaChatComposer.Fits(line));
            var other = side == VoltaGate.Home ? "khách" : "nhà";
            Assert.DoesNotContain(other, line, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Every_word_a_guest_says_fits_the_page_never_the_dealer_never_an_emoji_and_the_nights_only_at_night()
    {
        var random = new Random(11);
        foreach (var part in Enum.GetValues<DayPart>())
        {
            for (var i = 0; i < 100; i++)
            {
                foreach (var line in new[]
                {
                    VoltaChatComposer.Idle(part, slang: i % 2 == 0, random),
                    VoltaChatComposer.Reaction(won: true, slang: i % 2 == 0, random),
                    VoltaChatComposer.Reaction(won: false, slang: i % 2 == 0, random),
                })
                {
                    Assert.NotNull(line);
                    Assert.True(VoltaChatComposer.Fits(line), line);
                }
            }
        }

        Assert.Contains("ai còn thức ko", VoltaChatComposer.HourWords(DayPart.LateNight));
        Assert.All(new[] { DayPart.Morning, DayPart.Noon, DayPart.Afternoon, DayPart.Evening },
            part => Assert.DoesNotContain("ai còn thức ko", VoltaChatComposer.HourWords(part)));
        Assert.False(VoltaChatComposer.Fits("em dealer ơi"));
        Assert.False(VoltaChatComposer.Fits("ngon \U0001F602"));
        Assert.False(VoltaChatComposer.Fits(new string('a', VoltaChatComposer.MostLength + 1)));
    }

    [Fact]
    public void The_room_never_says_the_same_words_twice_within_three_minutes_and_never_falls_silent()
    {
        // Idle lines only (no round): the smallest pools — the ones a count of lines would have stalled on.
        var pace = new VoltaChatPace(new global::Games.Volta.Classic.VoltaClassicRules(), linesPerMinute: 60, new Random(5));
        var start = new DateTimeOffset(2026, 11, 18, 12, 0, 0, TimeSpan.Zero);
        var said = new List<(DateTimeOffset At, string Text)>();
        for (var second = 0; second < 2 * 3600; second++)
        {
            var now = start.AddSeconds(second);
            foreach (var line in pace.Turn(new VoltaChatSight(now, DayPart.Evening, null, null, null, [], Guests, [])))
            {
                said.Add((now, line.Text));
            }
        }

        // One every 10–20 s for two hours, the last ten minutes too.
        Assert.InRange(said.Count, 300, 720);
        Assert.Contains(said, line => line.At >= start.AddHours(2).AddMinutes(-10));
        for (var i = 0; i < said.Count; i++)
        {
            for (var j = i + 1; j < said.Count && said[j].At - said[i].At < VoltaChatPace.RecentFor; j++)
            {
                Assert.NotEqual(said[i].Text, said[j].Text);
            }
        }
    }

    [Fact]
    public void The_board_is_read_as_the_page_shows_it_a_run_a_break_or_a_back_and_forth()
    {
        static string Home(int i) => $"A{i}\tB{i}\t1\t0";
        static string Away(int i) => $"A{i}\tB{i}\t0\t1";

        var run = VoltaRoad.Of([Home(1), Home(2), Home(3), Home(4), Away(5)]);
        Assert.Equal((VoltaGate.Home, 4, false), (run.Streak, run.Length, run.JustBroke));
        var broke = VoltaRoad.Of([Away(1), Home(2), Home(3), Home(4), Home(5)]);
        Assert.Equal(((VoltaGate?)null, true), (broke.Streak, broke.JustBroke));
        Assert.True(VoltaRoad.Of([Home(1), Away(2), Home(3), Away(4)]).OneByOne);
        Assert.Equal(VoltaRoad.None, VoltaRoad.Of([]));
        // A string that is no result ends what is read.
        Assert.Equal(VoltaRoad.None, VoltaRoad.Of(["junk", Home(1), Home(2), Home(3), Home(4)]));

        // A run under the long one is followed by its side's word; no run, no break, no back-and-forth: nothing to say.
        for (var seed = 0; seed < 50; seed++)
        {
            var said = VoltaChatComposer.Road(run, new Random(seed));
            Assert.NotNull(said);
            Assert.Contains("nhà", said, StringComparison.Ordinal);
        }

        Assert.Null(VoltaChatComposer.Road(VoltaRoad.Of([Home(1), Home(2), Away(3)]), new Random(3)));
    }
}
