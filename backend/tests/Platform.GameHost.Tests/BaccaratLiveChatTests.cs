using Games.Baccarat;
using Games.Baccarat.Live;
using Platform.GameHost.Games.Baccarat.Live;
using Platform.GameHost.Games.Live.Chat;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// Baccarat Live's guests in our chat room, pure (docs/THIET-KE-BACCARAT-LIVE.md §7; 323's round-4 standard): every line fits the page's
/// box and none says "dealer", a line to the dealer names her only by a person's name, the night's words only at night, the road is read only
/// when it says so, a call is of chips the guest just put down while its round takes bets, a reaction is by what the rules pay; tips every
/// 12–18 s, a quarter of them a burst of one small gift, under their own ceiling; the guests talk whether or not a page is open here.
/// </summary>
public sealed class BaccaratLiveChatTests
{
    private const int TipsPerMinute = 24;

    private static readonly DateTimeOffset Opens = new(2026, 11, 17, 13, 0, 0, TimeSpan.Zero);
    private static readonly BaccaratLiveGuest Ann = new(10_001, "Ann");
    private static readonly BaccaratLiveGuest Ben = new(10_002, "Ben");

    [Fact]
    public void Every_guest_line_fits_the_page_and_none_says_dealer()
    {
        var random = new Random(324);
        var seen = 0;
        for (var i = 0; i < 4_000; i++)
        {
            var slang = i % 2 == 0;
            string?[] lines =
            [
                BaccaratLiveChatComposer.Call((short)((i % 5) + 1), slang, random),
                BaccaratLiveChatComposer.Won(slang, random),
                BaccaratLiveChatComposer.Lost(slang, random),
                BaccaratLiveChatComposer.Idle((DayPart)(i % 5), slang, random),
                BaccaratLiveChatComposer.Dealer(i % 3 == 0 ? "HONNEY" : i % 3 == 1 ? "Dealer 05" : null, random),
            ];
            foreach (var line in lines)
            {
                Assert.NotNull(line);
                Assert.True(BaccaratLiveChatComposer.Fits(line), line);
                Assert.DoesNotContain("dealer", line, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("@", line, StringComparison.Ordinal);
                seen++;
            }
        }

        Assert.Equal(20_000, seen);
        Assert.False(BaccaratLiveChatComposer.Fits(new string('a', 101)));
        Assert.False(BaccaratLiveChatComposer.Fits("emo::3 ae"));
        Assert.False(BaccaratLiveChatComposer.Fits("   "));
        Assert.Equal("emo::", BaccaratLiveChatComposer.Emotion([7], random)[..5]);
    }

    [Fact]
    public void A_dealer_line_calls_her_em_or_chi_by_her_own_name_and_a_generic_name_is_no_name()
    {
        Assert.Equal("HONNEY", BaccaratLiveChatComposer.PersonNameOf("HONNEY"));
        Assert.Equal("Andrea", BaccaratLiveChatComposer.PersonNameOf("Dealer Andrea"));
        Assert.Null(BaccaratLiveChatComposer.PersonNameOf("Dealer 05"));
        Assert.Null(BaccaratLiveChatComposer.PersonNameOf("dealer"));
        Assert.Null(BaccaratLiveChatComposer.PersonNameOf(""));
        Assert.Null(BaccaratLiveChatComposer.PersonNameOf(null));

        var random = new Random(5);
        for (var i = 0; i < 500; i++)
        {
            var named = BaccaratLiveChatComposer.Dealer("Amelie", random)!;
            Assert.Contains("Amelie", named, StringComparison.Ordinal);
            Assert.True(named.Contains("em ", StringComparison.Ordinal) || named.Contains("chị ", StringComparison.Ordinal), named);
            var nameless = BaccaratLiveChatComposer.Dealer("Dealer 05", random)!;
            Assert.DoesNotContain("05", nameless, StringComparison.Ordinal);
            Assert.True(nameless.Contains("em", StringComparison.Ordinal) || nameless.Contains("chị", StringComparison.Ordinal), nameless);
        }
    }

    [Fact]
    public void An_idle_word_of_the_night_is_said_only_at_night()
    {
        var random = new Random(9);
        foreach (var part in new[] { DayPart.Morning, DayPart.Noon, DayPart.Afternoon })
        {
            for (var i = 0; i < 2_000; i++)
            {
                var line = BaccaratLiveChatComposer.Idle(part, slang: false, random)!;
                Assert.DoesNotContain("thức", line, StringComparison.Ordinal);
                Assert.DoesNotContain("tối", line, StringComparison.Ordinal);
            }
        }

        Assert.Contains(BaccaratLiveChatComposer.IdleWords, word => word.Contains("thức", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(new[] { "B", "B", "T", "B", "B", "P" }, "Streak Banker 4")]
    [InlineData(new[] { "P", "P", "P", "P", "P", "B" }, "Streak Player 5")]
    [InlineData(new[] { "P", "B", "B", "B", "P" }, "Broke Banker 3")]
    [InlineData(new[] { "P", "B", "P", "B", "B" }, "PingPong Player 4")]
    [InlineData(new[] { "T", "P", "P", "T", "B", "P" }, "Ties Tie 2")]
    [InlineData(new[] { "Pp", "B", "P", "P", "B" }, "Pair Player 1")]
    [InlineData(new[] { "P", "B", "B", "P", "P" }, "")]
    [InlineData(new[] { "B", "B", "B" }, "")]
    [InlineData(new string[0], "")]
    public void The_road_is_read_only_when_it_says_so(string[] newestFirst, string expected)
    {
        var board = BaccaratLiveChatComposer.BoardOf([.. newestFirst.Select(Raw)]);
        Assert.Equal(expected, board is null ? "" : $"{board.Kind} {board.Side} {board.Count}");
        if (board is not null)
        {
            var line = BaccaratLiveChatComposer.BoardRead(board, new Random(1))!;
            Assert.True(BaccaratLiveChatComposer.Fits(line));
        }
    }

    [Fact]
    public void An_unreadable_result_ends_what_the_road_says()
    {
        var board = BaccaratLiveChatComposer.BoardOf([Raw("B"), Raw("B"), "garbage", Raw("B"), Raw("B")]);
        Assert.Null(board);
    }

    [Fact]
    public void A_tip_is_one_of_the_pages_gifts_mostly_the_smallest_and_a_burst_repeats_a_small_one()
    {
        var random = new Random(11);
        const int Draws = 100_000;
        var counts = new Dictionary<long, int>();
        for (var i = 0; i < Draws; i++)
        {
            var tip = BaccaratLiveChatComposer.Tip(random);
            Assert.True(BaccaratLiveWire.Gifts.Contains(tip), $"{tip} is no gift of the page");
            counts[tip] = counts.GetValueOrDefault(tip) + 1;
        }

        Assert.InRange(counts[1_000] / (double)Draws, 0.585, 0.615);
        Assert.InRange(counts[5_000] / (double)Draws, 0.265, 0.295);
        Assert.InRange(counts[10_000] / (double)Draws, 0.09, 0.11);
        Assert.InRange(counts.Where(count => count.Key > 10_000).Sum(count => count.Value) / (double)Draws, 0.01, 0.03);
        var burst = Enumerable.Range(0, 20_000).Select(_ => BaccaratLiveChatComposer.BurstTip(random)).ToList();
        Assert.All(burst, amount => Assert.Contains(amount, BaccaratLiveChatComposer.BurstTips));
        Assert.InRange(burst.Count(amount => amount == 1_000) / 20_000.0, 0.77, 0.83);
    }

    [Fact]
    public void Over_hours_tips_come_every_12_to_18_seconds_a_quarter_a_burst_of_one_small_gift_beyond_the_lines_ceiling()
    {
        var guests = Enumerable.Range(1, 60).Select(i => new BaccaratLiveGuest(10_000 + i, $"khach{i}")).ToList();
        var pace = Pace(new Random(324));
        var told = new List<(int Second, BaccaratLiveGuestTip Tip)>();
        const int Hours = 3;
        for (var second = 0; second < Hours * 3600; second++)
        {
            var turn = pace.Turn(new BaccaratLiveChatSight(Opens.AddSeconds(second), DayPart.Evening, null, null, [], guests, []));
            told.AddRange(turn.Tips.Select(tip => (second, tip)));
        }

        var turns = new List<List<(int Second, BaccaratLiveGuestTip Tip)>>();
        foreach (var tip in told)
        {
            if (turns.Count == 0 || tip.Second - turns[^1][^1].Second > 6)
            {
                turns.Add([]);
            }

            turns[^1].Add(tip);
        }

        Assert.All(turns, turn =>
        {
            Assert.Single(turn.Select(tip => tip.Tip.Name).Distinct());
            Assert.Single(turn.Select(tip => tip.Tip.Amount).Distinct());
            Assert.InRange(turn.Count, 1, BaccaratLiveChatPace.TipBurstMost);
            Assert.Contains(turn[0].Tip.Amount, turn.Count > 1 ? BaccaratLiveChatComposer.BurstTips : BaccaratLiveChatComposer.SmallTips);
        });
        Assert.InRange(turns.Count(turn => turn.Count > 1) / (double)turns.Count, 0.18, 0.32);
        Assert.Contains(turns, turn => turn.Count >= BaccaratLiveChatPace.TipBurstMost);
        var starts = turns.Select(turn => turn[0].Second).ToList();
        Assert.InRange(starts.Zip(starts.Skip(1), (first, next) => next - first).Average(), 13, 19);
        Assert.InRange(MostInAMinute([.. told.Select(tip => tip.Second)]), 1, TipsPerMinute + BaccaratLiveChatPace.TipBurstMost);
    }

    [Fact]
    public void The_guests_talk_whether_or_not_a_page_is_open()
    {
        // Owner 2026-11-17: the chat runs 24/7 — the pace has no "page open" gate. With guests at the table but no round, the room still
        // says its idle lines and tips over ten minutes.
        var pace = Pace(new Random(3));
        var lines = 0;
        var tips = 0;
        for (var second = 0; second < 600; second++)
        {
            var turn = pace.Turn(new BaccaratLiveChatSight(Opens.AddSeconds(second), DayPart.Evening, null, null, [Ann, Ben], [Ann, Ben], []));
            lines += turn.Lines.Count;
            tips += turn.Tips.Count;
        }

        Assert.True(lines > 0, "the room says idle lines with no page open");
        Assert.True(tips > 0, "the guests tip with no page open");
    }

    [Fact]
    public void A_guest_calls_the_chips_it_just_put_down_while_the_round_takes_bets_and_never_once_it_closed()
    {
        var plan = new BaccaratLiveVirtualRound(720_010, TimeSpan.FromSeconds(27), [new BaccaratLiveGuestBet(Ann.PlayerId, (short)Gate.Banker, 50_000, TimeSpan.FromSeconds(2))]);
        var open = Round(LiveBetRoundStatus.Open);
        var calling = Pace(new Always());
        Assert.Empty(calling.Turn(Sight(2, open, plan)).Lines); // said a moment after the chips, not at once.
        Assert.Contains(calling.Turn(Sight(3, open, plan)).Lines, line => line.Name == "Ann");

        // The same chips, the round closed before the call was due: not said.
        var pace = Pace(new Always());
        Assert.Empty(pace.Turn(Sight(2, open, plan)).Lines);
        Assert.Empty(pace.Turn(Sight(3, Round(LiveBetRoundStatus.Closed), plan)).Lines);
    }

    [Fact]
    public void A_guest_reacts_to_a_result_it_saw_come_by_what_the_rules_pay_it()
    {
        var plan = new BaccaratLiveVirtualRound(720_010, TimeSpan.FromSeconds(27),
            [new BaccaratLiveGuestBet(Ann.PlayerId, (short)Gate.Banker, 50_000, TimeSpan.FromSeconds(2)), new BaccaratLiveGuestBet(Ben.PlayerId, (short)Gate.Player, 50_000, TimeSpan.FromSeconds(2))]);
        var pace = Pace(new Always());
        var closed = Round(LiveBetRoundStatus.Closed);
        pace.Turn(Sight(30, closed, plan, Dealer(null)));
        var heard = new List<BaccaratLiveGuestLine>();
        for (var second = 31; second < 40; second++)
        {
            heard.AddRange(pace.Turn(Sight(second, closed, plan, Dealer(Raw("B")))).Lines);
        }

        Assert.Contains(heard, line => line.Name == "Ann");
        Assert.Contains(heard, line => line.Name == "Ben");
    }

    [Theory]
    [InlineData(17, 4, 12)]
    [InlineData(60, 7, 20)]
    [InlineData(500, 16, 21)]
    public void The_room_talks_at_the_C5_pages_density_and_never_past_its_ceiling(int guestCount, double least, double most)
    {
        // The C5 pages' standard the owner set from Techplay (2026-11-17, "chat ảo RẤT ít"): 323's first pace said about a line a minute and
        // never reached its ceiling of 4. Half an hour of the Dealer's rounds as the page has them (a minute each: 27 s of our betting, the
        // result at 45 s), a page open, the guests at the table (17 at dawn, 60 and 500 at the evening's peak): the lines a minute on average,
        // and no minute past the ceiling and the burst.
        var guests = Enumerable.Range(1, guestCount).Select(i => new BaccaratLiveGuest(10_000 + i, $"khach{i}")).ToList();
        var ceiling = BaccaratLiveBotOptions.DefaultChatPerMinute;
        Assert.Equal(20, ceiling);
        var pace = new BaccaratLiveChatPace(new BaccaratLiveRules(), ceiling, BaccaratLiveBotOptions.DefaultTipEverySeconds,
            BaccaratLiveBotOptions.DefaultTipsPerMinute, new Random(guestCount));
        var results = new Random(7);
        string[] winners = ["B", "B", "P", "P", "T", "Pp"];
        var recent = new List<string>();
        var lines = new List<DateTimeOffset>();
        const int Minutes = 30;
        for (var index = 0; index < Minutes; index++)
        {
            var opens = Opens.AddMinutes(index);
            var session = 720_000 + index;
            var result = Raw(winners[results.Next(winners.Length)]);
            var plan = BaccaratLiveVirtualPlan.ForRound(session, TimeSpan.FromSeconds(27), guests);
            for (var second = 0; second < 60; second++)
            {
                var at = opens.AddSeconds(second);
                var status = second < 27 ? LiveBetRoundStatus.Open : second < 45 ? LiveBetRoundStatus.Closed : LiveBetRoundStatus.Settled;
                var round = new LiveBetRoundRecord(session, BaccaratLiveRules.Id, session, status, opens, opens.AddSeconds(27), opens.AddSeconds(30), null, null, null, null, null);
                var dealer = new LiveDealerRound(session, second >= 45, opens.AddSeconds(30), "HONNEY", second >= 45 ? result : null, null, opens);
                var table = new LiveTableRead(BaccaratLiveRules.Id, dealer, round, new Dictionary<short, long>(), 0, new Dictionary<short, int>());
                var turn = pace.Turn(new BaccaratLiveChatSight(at, DayPart.Evening, table, plan, guests, guests, [.. recent]));
                lines.AddRange(turn.Lines.Select(_ => at));
            }

            recent.Insert(0, result);
        }

        // The first two minutes warm the room up (the first idle line comes 10-20 s after a page opens).
        var counted = lines.Where(at => at >= Opens.AddMinutes(2)).ToList();
        var perMinute = counted.Count / (double)(Minutes - 2);
        Assert.InRange(perMinute, least, most);
        foreach (var minute in counted.GroupBy(at => (at - Opens).Ticks / TimeSpan.TicksPerMinute))
        {
            Assert.True(minute.Count() <= ceiling + BaccaratLiveChatPace.MostBurst, $"minute {minute.Key}: {minute.Count()}");
        }
    }

    private static BaccaratLiveChatPace Pace(Random random, int tipEvery = 12, int tipsPerMinute = TipsPerMinute) =>
        new(new BaccaratLiveRules(), linesPerMinute: 4, tipEverySeconds: tipEvery, tipsPerMinute: tipsPerMinute, random);

    private static int MostInAMinute(IReadOnlyList<int> seconds)
    {
        var most = 0;
        for (var i = 0; i < seconds.Count; i++)
        {
            most = Math.Max(most, seconds.Skip(i).TakeWhile(second => second < seconds[i] + 60).Count());
        }

        return most;
    }

    // A round's result by its winner: Banker (A + 7 = 8 over 0), Player (9 over 4), Tie (0 – 0), Player with a pair of fives over Banker's 8.
    private static string Raw(string winner) => winner switch
    {
        "B" => "2-0-s1v10:s2v13-s3v1:s2v7-",
        "P" => "1-0-s2v9:s2v10-s2v4:s4v11-",
        "T" => "3-0-s1v6:s2v4:s3v12-s4v1:s3v12:s3v9-",
        "Pp" => "1-1-s1v4:s3v4-s3v1:s2v2-",
        _ => throw new ArgumentOutOfRangeException(nameof(winner)),
    };

    private static LiveBetRoundRecord Round(LiveBetRoundStatus status) =>
        new(7, BaccaratLiveRules.Id, 720_010, status, Opens, Opens.AddSeconds(27), Opens.AddSeconds(30), null, null, null, null, null);

    private static LiveDealerRound Dealer(string? result) => new(720_010, result is not null, Opens.AddSeconds(30), "HONNEY", result, null, Opens);

    private static BaccaratLiveChatSight Sight(int seconds, LiveBetRoundRecord round, BaccaratLiveVirtualRound plan, LiveDealerRound? dealer = null) =>
        new(Opens.AddSeconds(seconds), DayPart.Evening,
            new LiveTableRead(BaccaratLiveRules.Id, dealer ?? Dealer(null), round, new Dictionary<short, long>(), 0, new Dictionary<short, int>()),
            plan, [Ann, Ben], [Ann, Ben], []);

    /// <summary>A random source whose every draw is its least: every chance hits, every share picks its first, every delay its shortest.</summary>
    private sealed class Always : Random
    {
        public override int Next(int maxValue) => 0;

        public override int Next(int minValue, int maxValue) => minValue;

        public override double NextDouble() => 0;
    }
}
