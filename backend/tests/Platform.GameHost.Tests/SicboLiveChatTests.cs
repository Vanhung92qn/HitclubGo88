using Games.Sicbo.Live;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Sicbo.Live;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// Sicbo Live's guests' chat, pure (docs/THIET-KE-SICBO-LIVE.md §4.5; the owner's round 3, 2026-11-16): every line one the page shows and of this
/// table — never the word "dealer", never the 407 table's Thiềm Thừ, the night's words only at night —, the dealer called by her own name when
/// she has one, the road read only as it is, the tips the page's gifts in the owner's shares, and the guests talk whether or not a page listens.
/// </summary>
public sealed class SicboLiveChatTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 17, 1, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Every_line_fits_the_page_and_this_table_and_never_says_dealer()
    {
        var random = new Random(322);
        var said = 0;
        foreach (var part in Enum.GetValues<DayPart>())
        {
            for (var i = 0; i < 400; i++)
            {
                foreach (var line in new[]
                         {
                             SicboLiveChatComposer.Idle(part, slang: i % 2 == 0, random),
                             SicboLiveChatComposer.Won(slang: i % 3 == 0, random),
                             SicboLiveChatComposer.Lost(slang: i % 3 == 1, random),
                             SicboLiveChatComposer.Call((short)(1 + (i % 52)), slang: i % 2 == 1, random),
                             SicboLiveChatComposer.Dealer(i % 2 == 0 ? "HINNY" : "Dealer 05", random),
                         })
                {
                    if (line is null)
                    {
                        continue;
                    }

                    said++;
                    Assert.True(line.Length is > 0 and <= SicboLiveChatComposer.MostLength, line);
                    Assert.DoesNotContain("dealer", line, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("thiềm", line, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("emo::", line, StringComparison.Ordinal);
                }
            }
        }

        Assert.True(said > 8_000, said.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void The_nights_words_are_said_only_at_night()
    {
        var random = new Random(7);
        var lateNight = new List<string>();
        for (var i = 0; i < 4_000; i++)
        {
            foreach (var part in new[] { DayPart.Morning, DayPart.Noon, DayPart.Afternoon })
            {
                if (SicboLiveChatComposer.Idle(part, slang: false, random) is { } line)
                {
                    Assert.DoesNotContain("thức", line, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("tối", line, StringComparison.OrdinalIgnoreCase);
                }
            }

            if (SicboLiveChatComposer.Idle(DayPart.Evening, slang: false, random) is { } evening)
            {
                Assert.DoesNotContain("thức", evening, StringComparison.OrdinalIgnoreCase);
            }

            if (SicboLiveChatComposer.Idle(DayPart.LateNight, slang: false, random) is { } late)
            {
                lateNight.Add(late);
            }
        }

        Assert.Contains(lateNight, line => line.Contains("thức", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void The_dealer_is_called_by_her_own_name_when_the_table_shows_one_and_em_or_chi_otherwise()
    {
        Assert.Equal("HINNY", SicboLiveChatComposer.PersonNameOf("HINNY"));
        Assert.Equal("Lisa", SicboLiveChatComposer.PersonNameOf("Dealer Lisa"));
        Assert.Null(SicboLiveChatComposer.PersonNameOf("Dealer 05"));
        Assert.Null(SicboLiveChatComposer.PersonNameOf(""));
        Assert.Null(SicboLiveChatComposer.PersonNameOf(null));

        var random = new Random(5);
        for (var i = 0; i < 300; i++)
        {
            var named = SicboLiveChatComposer.Dealer("Gol", random)!;
            Assert.Contains("Gol", named, StringComparison.Ordinal);
            var nameless = SicboLiveChatComposer.Dealer("Dealer 05", random)!;
            Assert.True(nameless.Contains("em", StringComparison.Ordinal) || nameless.Contains("chị", StringComparison.Ordinal), nameless);
        }
    }

    [Fact]
    public void The_road_is_read_as_it_is_a_streak_a_break_a_one_by_one_a_triple_or_nothing()
    {
        const string tai = "456";
        const string xiu = "123";
        var random = new Random(9);

        var streak = SicboLiveRoad.Of([tai, tai, tai, tai, xiu]);
        Assert.Equal((4, true), (streak.Run, streak.IsStreak));
        Assert.Contains("Tài", SicboLiveChatComposer.RoadRead(streak, random)!, StringComparison.Ordinal);

        var broke = SicboLiveRoad.Of([xiu, tai, tai, tai, xiu]);
        Assert.True(broke.JustBroke);
        Assert.False(broke.IsStreak);
        Assert.NotNull(SicboLiveChatComposer.RoadRead(broke, random));

        Assert.True(SicboLiveRoad.Of([tai, xiu, tai, xiu]).OneByOne);
        Assert.True(SicboLiveRoad.Of(["444", tai, tai, tai, tai]).TripleJustOut);
        Assert.Equal(0, SicboLiveRoad.Of(["444", tai, tai, tai, tai]).Run);

        // A triple breaks a run; a road with nothing worth saying is not read.
        Assert.Equal(1, SicboLiveRoad.Of([tai, "444", tai, tai, tai]).Run);
        Assert.Null(SicboLiveChatComposer.RoadRead(SicboLiveRoad.Of([tai, xiu, xiu, tai]), random));
        Assert.Null(SicboLiveChatComposer.RoadRead(SicboLiveRoad.Of(["1,2,3", "x"]), random));
    }

    [Fact]
    public void The_guests_tip_the_pages_gifts_mostly_the_smallest()
    {
        var random = new Random(11);
        var drawn = Enumerable.Range(0, 20_000).Select(_ => SicboLiveChatComposer.Tip(random)).ToList();

        Assert.All(drawn, amount => Assert.True(SicboLiveWire.Gifts.Contains(amount), amount.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        Assert.InRange(drawn.Count(amount => amount == 1_000) / 20_000.0, 0.57, 0.63);
        Assert.InRange(drawn.Count(amount => amount == 5_000) / 20_000.0, 0.25, 0.31);
        Assert.InRange(drawn.Count(amount => amount == 10_000) / 20_000.0, 0.08, 0.12);
        Assert.All(Enumerable.Range(0, 200).Select(_ => SicboLiveChatComposer.BurstTip(random)), amount => Assert.Contains(amount, SicboLiveChatComposer.BurstTips));
    }

    [Fact]
    public void The_guests_talk_whether_or_not_a_page_listens_and_a_tip_burst_repeats_one_gift_of_one_guest()
    {
        var pace = new SicboLiveChatPace(new SicboLiveRules(), linesPerMinute: 60, tipEverySeconds: 1, tipsPerMinute: 120, new Random(3));
        var guests = new List<SicboLiveGuest> { new(1, "an"), new(2, "binh") };

        // Owner 2026-11-17: the chat runs 24/7 — the pace has no "page open" gate. Over ten minutes the room says its lines and tips.
        var lines = 0;
        var tips = new List<SicboLiveGuestTip>();
        for (var second = 0; second < 600; second++)
        {
            var turn = pace.Turn(Sight(Now.AddSeconds(second), guests));
            lines += turn.Lines.Count;
            tips.AddRange(turn.Tips);
        }

        Assert.True(lines > 0, "the room says lines with no page open");
        Assert.True(tips.Count > 100, tips.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.All(tips, tip => Assert.Contains(tip.Amount, (IReadOnlySet<long>)SicboLiveWire.Gifts));
        Assert.All(tips, tip => Assert.Contains(tip.Name, guests.Select(guest => guest.DisplayName)));

        // A burst: the same guest, the same small gift, several times in a row within seconds.
        Assert.Contains(
            Enumerable.Range(0, tips.Count - 2),
            i => tips[i] == tips[i + 1] && tips[i + 1] == tips[i + 2] && SicboLiveChatComposer.BurstTips.Contains(tips[i].Amount));

        static SicboLiveChatSight Sight(DateTimeOffset now, IReadOnlyList<SicboLiveGuest> atTable) =>
            new(now, DayPart.Evening, null, null, [], atTable, []);
    }

    [Theory]
    [InlineData(17, 4, 12)]
    [InlineData(60, 7, 20)]
    [InlineData(500, 13, 21)]
    public void The_room_talks_at_the_live_pages_density_and_never_past_its_ceiling(int guestCount, double least, double most)
    {
        // The owner's 7th note of 2026-11-17 (Techplay's numbers for every C5 page): the room as busy as 305/306/321/329's. Half an hour of the
        // Dealer's rounds as table 77783 has them (capture of 2026-11-16: about a minute each, 31 s of betting - ours closes 3 s sooner -, the
        // result some 25 s later), a page open, the guests at the table (17 at dawn, 60 the old peak, 500 the new): the lines a minute on
        // average, and no minute past the ceiling and the burst. Measured: 4.79, 7.96, 14.82 (the result comes later in 322's minute than in
        // 321's, so fewer reactions fit before the next betting); the pace before the note said 1.29, 3.18, 9.18.
        var guests = Enumerable.Range(1, guestCount).Select(i => new SicboLiveGuest(i, $"g{i}")).ToList();
        var ceiling = SicboLiveBotOptions.DefaultChatPerMinute;
        Assert.Equal(20, ceiling);
        var pace = new SicboLiveChatPace(new SicboLiveRules(), ceiling, SicboLiveBotOptions.DefaultTipEverySeconds,
            SicboLiveBotOptions.DefaultTipsPerMinute, new Random(guestCount));
        var dice = new Random(7);
        var recent = new List<string>();
        var lines = new List<DateTimeOffset>();
        const int Minutes = 30;
        for (var index = 0; index < Minutes; index++)
        {
            var opens = Now.AddMinutes(index);
            var session = 843_000 + index;
            var result = string.Concat(Enumerable.Range(0, 3).Select(_ => (char)('1' + dice.Next(6))));
            var plan = SicboLiveVirtualPlan.ForRound(session, TimeSpan.FromSeconds(28), guests);
            for (var second = 0; second < 60; second++)
            {
                var at = opens.AddSeconds(second);
                var status = second < 28 ? LiveBetRoundStatus.Open : second < 56 ? LiveBetRoundStatus.Closed : LiveBetRoundStatus.Settled;
                var round = new LiveBetRoundRecord(session, SicboLiveRules.Id, session, status, opens, opens.AddSeconds(28), opens.AddSeconds(31),
                    null, null, null, null, null);
                var dealer = new LiveDealerRound(session, second >= 56, opens.AddSeconds(31), "Gol", second >= 56 ? result : null, null, opens);
                var table = new LiveTableRead(SicboLiveRules.Id, dealer, round, new Dictionary<short, long>(), 0, new Dictionary<short, int>());
                var turn = pace.Turn(new SicboLiveChatSight(at, DayPart.Evening, table, plan, guests, guests, [.. recent]));
                lines.AddRange(turn.Lines.Select(_ => at));
            }

            recent.Insert(0, result);
        }

        // The first two minutes warm the room up (the first idle line comes 10-20 s after a page opens).
        var counted = lines.Where(at => at >= Now.AddMinutes(2)).ToList();
        var perMinute = counted.Count / (double)(Minutes - 2);
        Assert.True(perMinute >= least && perMinute <= most, $"{guestCount} guests: {perMinute:0.00} lines a minute");
        foreach (var minute in counted.GroupBy(at => (at - Now).Ticks / TimeSpan.TicksPerMinute))
        {
            Assert.True(minute.Count() <= ceiling + SicboLiveChatPace.MostBurst, $"minute {minute.Key}: {minute.Count()}");
        }
    }

    [Fact]
    public void A_line_the_page_would_take_for_a_badge_or_an_emotion_does_not_fit()
    {
        Assert.False(SicboLiveChatComposer.Fits("emo::7 hi"));
        Assert.False(SicboLiveChatComposer.Fits("Čhello"));
        Assert.False(SicboLiveChatComposer.Fits(new string('a', 101)));
        Assert.False(SicboLiveChatComposer.Fits("  "));
        Assert.True(SicboLiveChatComposer.Fits("Tài đi ae"));
        Assert.True(SicboLiveChatComposer.FitsTheHour("ai còn thức ko", DayPart.LateNight));
        Assert.False(SicboLiveChatComposer.FitsTheHour("ai còn thức ko", DayPart.Evening));
    }
}
