using Games.XocDia;
using Games.XocDia.C5Live;
using Platform.Core.Live;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.XocDia.C5;
using Platform.GameHost.Games.XocDia.C5Live;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// The C5 Xóc Đĩa page's bots, pure (docs/THIET-KE-XOC-DIA-C5.md §6; the owner's round 3 of 2026-11-16 for every live page, XC6 of 2026-11-17):
/// what a guest says always fits the page (no word over 8 — the page drops the whole line —, no line over its box's 60), never the word "dealer",
/// the dealer by her own name when the table shows a person's; the road is read only when it is there; a night line only at night; virtual tips
/// often, mostly 1K, now and then a burst of one small gift, under their own ceiling; the guests talk whether or not a page is open; the virtual table the
/// same on every host, never a chip after our close; the day's racers.
/// </summary>
public sealed class XocDiaC5BotsTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 17, 13, 0, 0, TimeSpan.Zero);
    private static readonly XocDiaC5LiveRules Rules = new();

    [Fact]
    public void Every_line_a_guest_says_fits_the_page_and_never_says_dealer()
    {
        var random = new Random(321);
        var said = 0;
        for (var i = 0; i < 4_000; i++)
        {
            var slang = i % 2 == 0;
            foreach (var line in new[]
                     {
                         XocDiaC5ChatComposer.Call(Gates.All[i % 7], slang, random),
                         XocDiaC5ChatComposer.Won(Gates.All[i % 7], slang, random),
                         XocDiaC5ChatComposer.Lost(slang, random),
                         XocDiaC5ChatComposer.Idle((DayPart)(i % 5), slang, random),
                         XocDiaC5ChatComposer.Dealer(i % 3 == 0 ? "Cheez" : i % 3 == 1 ? "Dealer 05" : null, random),
                     })
            {
                Assert.NotNull(line);
                Assert.True(line.Length <= 60, line);
                Assert.All(line.Split(' '), word => Assert.True(word.Length <= 8, line));
                Assert.DoesNotContain("dealer", line, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("@", line, StringComparison.Ordinal);
                said++;
            }
        }

        Assert.Equal(4_000 * 5, said);
    }

    [Fact]
    public void A_line_the_page_would_drop_or_that_says_dealer_never_fits()
    {
        Assert.True(XocDiaC5ChatComposer.Fits("chẵn đi ae"));
        Assert.True(XocDiaC5ChatComposer.Fits(string.Join(' ', Enumerable.Repeat("chẵn", 12))));
        Assert.False(XocDiaC5ChatComposer.Fits("ngonnnnnn ae"));
        Assert.False(XocDiaC5ChatComposer.Fits(string.Join(' ', Enumerable.Repeat("chẵn", 12)) + " a"));
        Assert.False(XocDiaC5ChatComposer.Fits("em dealer ơi"));
        Assert.False(XocDiaC5ChatComposer.Fits("emo::7 ae"));
        Assert.False(XocDiaC5ChatComposer.Fits("   "));
    }

    [Fact]
    public void The_dealer_is_called_em_or_chi_by_her_own_name_only_when_the_table_shows_a_persons()
    {
        Assert.Equal("Cheez", XocDiaC5ChatComposer.PersonNameOf("Cheez"));
        Assert.Equal("Cheez", XocDiaC5ChatComposer.PersonNameOf("Dealer Cheez"));
        Assert.Null(XocDiaC5ChatComposer.PersonNameOf("Dealer 05"));
        Assert.Null(XocDiaC5ChatComposer.PersonNameOf(""));
        Assert.Null(XocDiaC5ChatComposer.PersonNameOf(null));
        Assert.Null(XocDiaC5ChatComposer.PersonNameOf("Superlongname"));

        var random = new Random(7);
        var named = Enumerable.Range(0, 300).Select(_ => XocDiaC5ChatComposer.Dealer("Cheez", random)!).ToList();
        Assert.All(named, line => Assert.Contains("Cheez", line, StringComparison.Ordinal));
        Assert.Contains(named, line => line.StartsWith("em ", StringComparison.Ordinal));
        Assert.Contains(named, line => line.StartsWith("chị ", StringComparison.Ordinal));

        var nameless = Enumerable.Range(0, 300).Select(_ => XocDiaC5ChatComposer.Dealer("Dealer 05", random)!).ToList();
        Assert.All(nameless, line => Assert.True(line.StartsWith("em ", StringComparison.Ordinal) || line.StartsWith("chị ", StringComparison.Ordinal), line));
        Assert.All(nameless, line => Assert.DoesNotContain("05", line, StringComparison.Ordinal));
    }

    [Fact]
    public void A_night_line_is_said_only_at_night()
    {
        var random = new Random(5);
        foreach (var part in new[] { DayPart.Morning, DayPart.Noon, DayPart.Afternoon })
        {
            Assert.All(Enumerable.Range(0, 1_000).Select(_ => XocDiaC5ChatComposer.Idle(part, slang: false, random)!),
                line => Assert.DoesNotContain("thức", line, StringComparison.Ordinal));
        }

        Assert.Contains(Enumerable.Range(0, 2_000).Select(_ => XocDiaC5ChatComposer.Idle(DayPart.LateNight, slang: false, random)!),
            line => line.Contains("thức", StringComparison.Ordinal));
    }

    [Fact]
    public void The_road_says_only_what_the_page_shows()
    {
        // Newest first, as the opening frame's history: four Chẵn in a row is a run of Chẵn.
        var run = XocDiaC5Road.From(["2", "0", "4", "2", "1"]);
        Assert.Equal((Gate.Even, 4), (run.Side, run.Streak));
        Assert.True(run.HasFeature);
        Assert.Contains("chẵn", XocDiaC5ChatComposer.Road(run, new Random(1))!, StringComparison.Ordinal);

        // A Lẻ after three Chẵn: the run broke.
        var broke = XocDiaC5Road.From(["1", "2", "0", "2", "1"]);
        Assert.Equal((Gate.Even, 3), (broke.BrokenSide, broke.BrokenStreak));
        Assert.True(broke.HasFeature);

        // One by one, and 4 Đỏ twice in a row.
        Assert.True(XocDiaC5Road.From(["1", "2", "3", "0"]).Alternating);
        Assert.Equal(2, XocDiaC5Road.From(["4", "4", "1"]).FourRedStreak);
        Assert.Equal(3, XocDiaC5Road.From(["0", "0", "0"]).FourWhiteStreak);

        // Nothing there: nothing said. The road stops at a result the page could not read.
        var plain = XocDiaC5Road.From(["2", "1", "1", "2"]);
        Assert.False(plain.HasFeature);
        Assert.Null(XocDiaC5ChatComposer.Road(plain, new Random(1)));
        Assert.Equal(2, XocDiaC5Road.From(["2", "0", "x", "2", "2"]).Streak);
        Assert.False(XocDiaC5Road.From([]).HasFeature);
    }

    [Fact]
    public void Virtual_tips_come_often_mostly_one_thousand_now_and_then_a_burst_and_never_past_their_own_ceiling()
    {
        var random = new Random(11);
        var draws = Enumerable.Range(0, 20_000).Select(_ => XocDiaC5ChatComposer.Tip(random)).ToList();
        Assert.All(draws, amount => Assert.True(XocDiaC5Wire.Gifts.Contains(amount), amount.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Assert.InRange(draws.Count(amount => amount == 1_000) / 20_000.0, 0.55, 0.65);
        Assert.InRange(draws.Count(amount => amount == 5_000) / 20_000.0, 0.24, 0.32);
        Assert.InRange(draws.Count(amount => amount > 10_000) / 20_000.0, 0.005, 0.04);

        // An hour of a page open, guests at the table, nobody betting: tips every 12–18 s, some in bursts of one gift, under 24 a minute.
        var pace = new XocDiaC5ChatPace(Rules, linesPerMinute: 4, tipEverySeconds: 12, tipsPerMinute: 24, new Random(3));
        var guests = new[] { new XocDiaC5Guest(1, "Lan"), new XocDiaC5Guest(2, "Hùng") };
        var tips = new List<(DateTimeOffset At, XocDiaC5GuestTip Tip)>();
        for (var second = 0; second < 3_600; second++)
        {
            var at = Now.AddSeconds(second);
            var turn = pace.Turn(new XocDiaC5ChatSight(at, DayPart.Afternoon, null, null, [], guests, []));
            tips.AddRange(turn.Tips.Select(tip => (at, tip)));
            Assert.All(turn.Lines, line => Assert.DoesNotContain("@", line.Text, StringComparison.Ordinal));
        }

        Assert.InRange(tips.Count, 300, 700);
        foreach (var minute in tips.GroupBy(tip => (tip.At - Now).Ticks / TimeSpan.TicksPerMinute))
        {
            Assert.True(minute.Count() <= 24 + XocDiaC5ChatPace.TipBurstMost, $"minute {minute.Key}: {minute.Count()}");
        }

        // A burst: the same small gift from one guest within two seconds of the last, at least twice in the hour.
        var bursts = tips.Zip(tips.Skip(1)).Count(pair => pair.First.Tip == pair.Second.Tip && pair.Second.At - pair.First.At <= TimeSpan.FromSeconds(2));
        Assert.True(bursts >= 2, bursts.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void The_guests_talk_and_tip_whether_or_not_a_page_is_open()
    {
        // Owner 2026-11-17: the chat runs 24/7 — the pace has no "page open" gate. With a guest at the table but no round, the room still
        // says lines and tips over ten minutes.
        var pace = new XocDiaC5ChatPace(Rules, 60, 1, 120, new Random(4));
        var lines = 0;
        var tips = 0;
        for (var second = 0; second < 600; second++)
        {
            var turn = pace.Turn(new XocDiaC5ChatSight(Now.AddSeconds(second), DayPart.Evening, null, null, [], [new XocDiaC5Guest(1, "Lan")], []));
            lines += turn.Lines.Count;
            tips += turn.Tips.Count;
        }

        Assert.True(lines > 0, "the room says lines with no page open");
        Assert.True(tips > 0, "the guests tip with no page open");
    }

    [Fact]
    public void The_virtual_table_is_the_same_on_every_host_and_shows_no_chip_after_our_close()
    {
        var guests = Enumerable.Range(1, 60).Select(i => new XocDiaC5Guest(i, $"g{i}")).ToList();
        var window = TimeSpan.FromSeconds(57);
        var plan = XocDiaC5VirtualPlan.ForRound(9_000_000_000_000_123, window, guests);
        Assert.Equal(plan.Bets, XocDiaC5VirtualPlan.ForRound(9_000_000_000_000_123, window, guests).Bets);
        Assert.NotEqual(plan.Bets, XocDiaC5VirtualPlan.ForRound(9_000_000_000_000_124, window, guests).Bets);
        Assert.NotEmpty(plan.Bets);
        Assert.All(plan.Bets, bet =>
        {
            Assert.True(bet.At <= window * XocDiaC5VirtualPlan.LastShare, bet.At.ToString());
            Assert.InRange(bet.Gate, (short)1, (short)7);
            Assert.Contains(bet.Amount, XocDiaC5VirtualPlan.Chips.Select(chip => chip.Amount));
        });

        // What every page is shown: nothing at the opening, everything by our close; added to our players' money and number.
        Assert.Equal((0, 0), (plan.ShownAt(TimeSpan.Zero - TimeSpan.FromTicks(1)).Totals.Count, plan.ShownAt(TimeSpan.Zero - TimeSpan.FromTicks(1)).Players));
        var (totals, players) = plan.ShownAt(window);
        Assert.Equal(plan.Bets.Sum(bet => bet.Amount), totals.Values.Sum());
        Assert.Equal(plan.Bets.Select(bet => bet.PlayerId).Distinct().Count(), players);
        var scene = new XocDiaC5Scene(5, "betting", 10, "Cheez", null, new Dictionary<short, long> { [3] = 10_000 }, 1, null);
        var shown = XocDiaC5Frames.WithGuests(scene, totals, players);
        Assert.Equal(10_000 + totals.GetValueOrDefault((short)3), shown.TableBets[3]);
        Assert.Equal(1 + players, shown.Players);
    }

    [Fact]
    public void The_days_racers_climb_through_the_day_and_never_past_their_total()
    {
        var day = new DateOnly(2026, 11, 17);
        var racers = XocDiaC5VirtualTop<XocDiaC5Live>.RacersOf(day, [.. Enumerable.Range(1, 20).Select(i => new XocDiaC5Guest(i, $"racer{i}"))], 20);
        Assert.Equal(20, racers.Count);
        Assert.InRange(racers.Max(racer => racer.Total), XocDiaC5VirtualTop<XocDiaC5Live>.LeastLeaderTotal, XocDiaC5VirtualTop<XocDiaC5Live>.MostLeaderTotal);

        var morning = XocDiaC5VirtualTop<XocDiaC5Live>.Standings(day, racers, 0.2, 300);
        var night = XocDiaC5VirtualTop<XocDiaC5Live>.Standings(day, racers, 1.0, 1_400);
        Assert.True(morning.Sum(winner => winner.Amount) < night.Sum(winner => winner.Amount));
        Assert.All(night, winner => Assert.True(winner.Amount <= racers.Single(racer => racer.PlayerId == winner.PlayerId).Total * 1.04, winner.DisplayName));
        Assert.All(night, winner => Assert.Equal(0, winner.Amount % 1_000));
        Assert.Empty(XocDiaC5VirtualTop<XocDiaC5Live>.Standings(day, racers, 0, 0));
    }

    [Fact]
    public void A_call_is_said_only_while_its_round_takes_bets()
    {
        var round = new LiveBetRoundRecord(77, 321, 5, LiveBetRoundStatus.Open, Now, Now.AddSeconds(57), Now.AddSeconds(60), null, null, null, null, null);
        var guests = Enumerable.Range(1, 400).Select(i => new XocDiaC5Guest(i, $"g{i}")).ToList();
        var plan = XocDiaC5VirtualPlan.ForRound(round.SessionId, TimeSpan.FromSeconds(57), guests);
        var pace = new XocDiaC5ChatPace(Rules, 60, 3_600, 1, new Random(9));
        var calls = 0;
        for (var second = 0; second <= 57; second++)
        {
            var at = Now.AddSeconds(second);
            var table = new LiveTableRead(321, new LiveDealerRound(5, false, Now.AddSeconds(60), "Cheez", null, null, null), round, new Dictionary<short, long>(), 0, new Dictionary<short, int>());
            calls += pace.Turn(new XocDiaC5ChatSight(at, DayPart.Evening, table, plan, guests, guests, [])).Lines.Count;
        }

        // Closed: whatever is still waiting is not said. Nobody stands at the table now, so no idle line (every 10-20 s) speaks either: a line
        // here could only be a call left waiting.
        var closed = round with { Status = LiveBetRoundStatus.Closed };
        for (var second = 58; second < 70; second++)
        {
            var table = new LiveTableRead(321, new LiveDealerRound(5, false, Now.AddSeconds(60), "Cheez", null, null, null), closed, new Dictionary<short, long>(), 0, new Dictionary<short, int>());
            var turn = pace.Turn(new XocDiaC5ChatSight(Now.AddSeconds(second), DayPart.Evening, table, plan, guests, [], []));
            Assert.Empty(turn.Lines);
        }

        Assert.True(calls > 0);
    }

    [Theory]
    [InlineData(17, 4, 12)]
    [InlineData(60, 7, 20)]
    [InlineData(500, 16, 21)]
    public void The_room_talks_at_the_live_pages_density_and_never_past_its_ceiling(int guestCount, double least, double most)
    {
        // The owner's 7th note of 2026-11-17 ("chat ảo RẤT ít"): the first pace said about a line a minute and never reached its ceiling of 4.
        // Half an hour of the Dealer's rounds as the page has them (a minute each: 31 s of betting, the result at 50 s), a page open, the
        // guests at the table (17 at dawn, 60 and 500 at the evening's peak): the lines a minute on average, and no minute past the ceiling
        // and the burst.
        var guests = Enumerable.Range(1, guestCount).Select(i => new XocDiaC5Guest(i, $"g{i}")).ToList();
        var ceiling = XocDiaC5BotOptions<XocDiaC5Live>.DefaultChatPerMinute;
        Assert.Equal(20, ceiling);
        var pace = new XocDiaC5ChatPace(Rules, ceiling, XocDiaC5BotOptions<XocDiaC5Live>.DefaultTipEverySeconds,
            XocDiaC5BotOptions<XocDiaC5Live>.DefaultTipsPerMinute, new Random(guestCount));
        var results = new Random(7);
        var recent = new List<string>();
        var lines = new List<DateTimeOffset>();
        const int Minutes = 30;
        for (var index = 0; index < Minutes; index++)
        {
            var opens = Now.AddMinutes(index);
            var session = 1_000 + index;
            var result = results.Next(5).ToString(System.Globalization.CultureInfo.InvariantCulture);
            var plan = XocDiaC5VirtualPlan.ForRound(session, TimeSpan.FromSeconds(31), guests);
            for (var second = 0; second < 60; second++)
            {
                var at = opens.AddSeconds(second);
                var status = second < 31 ? LiveBetRoundStatus.Open : second < 50 ? LiveBetRoundStatus.Closed : LiveBetRoundStatus.Settled;
                var round = new LiveBetRoundRecord(session, 321, session, status, opens, opens.AddSeconds(31), opens.AddSeconds(34), null, null, null, null, null);
                var dealer = new LiveDealerRound(session, second >= 50, opens.AddSeconds(34), "Cheez", second >= 50 ? result : null, null, opens);
                var table = new LiveTableRead(321, dealer, round, new Dictionary<short, long>(), 0, new Dictionary<short, int>());
                var turn = pace.Turn(new XocDiaC5ChatSight(at, DayPart.Evening, table, plan, guests, guests, [.. recent]));
                lines.AddRange(turn.Lines.Select(_ => at));
            }

            recent.Insert(0, result);
        }

        // The first two minutes warm the room up (the first idle line comes 10-20 s after a page opens).
        var counted = lines.Where(at => at >= Now.AddMinutes(2)).ToList();
        var perMinute = counted.Count / (double)(Minutes - 2);
        Assert.InRange(perMinute, least, most);
        foreach (var minute in counted.GroupBy(at => (at - Now).Ticks / TimeSpan.TicksPerMinute))
        {
            Assert.True(minute.Count() <= ceiling + XocDiaC5ChatPace.MostBurst, $"minute {minute.Key}: {minute.Count()}");
        }
    }
}
