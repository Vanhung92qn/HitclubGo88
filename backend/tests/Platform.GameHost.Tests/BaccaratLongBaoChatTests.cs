using Games.Baccarat.LongBao;
using Platform.GameHost.Games.Baccarat.Live;
using Platform.GameHost.Games.Baccarat.LongBao;
using Platform.GameHost.Games.Live.Chat;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// Baccarat Long Bảo's guests in our chat room, pure (docs/THIET-KE-BACCARAT-LONG-BAO.md §7.2–§7.3): every line under the page's own 50 (it
/// refuses a person's line of 50 or more) and none says "dealer", the four gates the family has no words for called in their own, a line to the
/// dealer names her only by a person's name and only while it fits, the night's words only at night, the road read from this table's own
/// results only when it says so, a call of chips just put down while its round takes bets, a reaction by what the rules pay; tips every 12–18
/// s, a quarter of them a burst of one small gift, under their own ceiling; the guests talk whether or not a page is open here.
/// </summary>
public sealed class BaccaratLongBaoChatTests
{
    private const int TipsPerMinute = 24;

    private static readonly DateTimeOffset Opens = new(2026, 11, 18, 13, 0, 0, TimeSpan.Zero);
    private static readonly BaccaratLongBaoGuest Ann = new(10_001, "Ann");
    private static readonly BaccaratLongBaoGuest Ben = new(10_002, "Ben");

    [Fact]
    public void Every_guest_line_is_under_the_pages_fifty_and_none_says_dealer()
    {
        var random = new Random(328);
        var seen = 0;
        for (var i = 0; i < 4_000; i++)
        {
            var slang = i % 2 == 0;
            string?[] lines =
            [
                BaccaratLongBaoChatComposer.Call((short)((i % 9) + 1), slang, random),
                BaccaratLongBaoChatComposer.Won(slang, random),
                BaccaratLongBaoChatComposer.Lost(slang, random),
                BaccaratLongBaoChatComposer.Idle((DayPart)(i % 5), slang, random),
                BaccaratLongBaoChatComposer.Dealer(
                    (i % 4) switch { 0 => "JUJUBE", 1 => "Dealer 05", 2 => "Maximiliana Alexandrina Konstantinopolous", _ => null }, random),
            ];
            foreach (var line in lines)
            {
                Assert.NotNull(line);
                Assert.True(line.Length <= 49, line);
                Assert.True(BaccaratLongBaoChatComposer.Fits(line), line);
                Assert.DoesNotContain("dealer", line, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("@", line, StringComparison.Ordinal);
                seen++;
            }
        }

        Assert.Equal(20_000, seen);
        Assert.False(BaccaratLongBaoChatComposer.Fits(new string('a', 50)));
        Assert.True(BaccaratLongBaoChatComposer.Fits(new string('a', 49)));
        Assert.False(BaccaratLongBaoChatComposer.Fits("emo::3 ae"));
        Assert.False(BaccaratLongBaoChatComposer.Fits("   "));
        Assert.False(BaccaratLongBaoChatComposer.Fits("em Dealer ơi"));
        Assert.Equal("emo::", BaccaratLongBaoChatComposer.Emotion([7], random)[..5]);
    }

    [Fact]
    public void The_four_new_gates_are_called_in_their_own_words_and_the_long_bao_names_its_side()
    {
        var random = new Random(8);
        for (var i = 0; i < 300; i++)
        {
            Assert.Contains("đôi", BaccaratLongBaoChatComposer.Call(6, false, random)!, StringComparison.Ordinal);
            var perfect = BaccaratLongBaoChatComposer.Call(7, false, random)!;
            Assert.True(perfect.Contains("hoàn hảo", StringComparison.Ordinal) || perfect.Contains("đồng chất", StringComparison.Ordinal), perfect);
            var player = BaccaratLongBaoChatComposer.Call(8, false, random)!;
            Assert.Contains("Con", player, StringComparison.Ordinal);
            Assert.DoesNotContain("Cái", player, StringComparison.Ordinal);
            var banker = BaccaratLongBaoChatComposer.Call(9, false, random)!;
            Assert.Contains("Cái", banker, StringComparison.Ordinal);
            Assert.DoesNotContain("Con", banker, StringComparison.Ordinal);
        }

        Assert.Throws<ArgumentOutOfRangeException>(() => BaccaratLongBaoChatComposer.Call(10, false, random));
    }

    [Fact]
    public void A_dealer_line_calls_her_em_or_chi_by_her_own_name_only_while_it_fits_and_a_generic_name_is_no_name()
    {
        var random = new Random(5);
        for (var i = 0; i < 500; i++)
        {
            var named = BaccaratLongBaoChatComposer.Dealer("JUJUBE", random)!;
            Assert.Contains("JUJUBE", named, StringComparison.Ordinal);
            Assert.True(named.Contains("em ", StringComparison.Ordinal) || named.Contains("chị ", StringComparison.Ordinal), named);
            var nameless = BaccaratLongBaoChatComposer.Dealer("Dealer 05", random)!;
            Assert.DoesNotContain("05", nameless, StringComparison.Ordinal);
            Assert.True(nameless.Contains("em", StringComparison.Ordinal) || nameless.Contains("chị", StringComparison.Ordinal), nameless);

            // A name so long no line with it fits the page: "em"/"chị" alone, never cut.
            var tooLong = BaccaratLongBaoChatComposer.Dealer("Maximiliana Alexandrina Konstantinopolous", random)!;
            Assert.DoesNotContain("Maximiliana", tooLong, StringComparison.Ordinal);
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
                var line = BaccaratLongBaoChatComposer.Idle(part, slang: false, random)!;
                Assert.DoesNotContain("thức", line, StringComparison.Ordinal);
                Assert.DoesNotContain("tối", line, StringComparison.Ordinal);
            }
        }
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
    public void The_road_is_read_from_this_tables_own_results_only_when_it_says_so(string[] newestFirst, string expected)
    {
        var board = BaccaratLongBaoChatComposer.BoardOf([.. newestFirst.Select(Raw)]);
        Assert.Equal(expected, board is null ? "" : $"{board.Kind} {board.Side} {board.Count}");
        if (board is not null)
        {
            var line = BaccaratLongBaoChatComposer.BoardRead(board, new Random(1))!;
            Assert.True(BaccaratLongBaoChatComposer.Fits(line));
        }

        // Baccarat Live's strings are no result of this table: they say nothing of its road.
        Assert.Null(BaccaratLongBaoChatComposer.BoardOf(["2-0-s1v10:s2v13-s3v1:s2v7-", "2-0-s1v10:s2v13-s3v1:s2v7-", "2-0-s1v10:s2v13-s3v1:s2v7-", "2-0-s1v10:s2v13-s3v1:s2v7-"]));
    }

    [Fact]
    public void An_unreadable_result_ends_what_the_road_says()
    {
        Assert.Null(BaccaratLongBaoChatComposer.BoardOf([Raw("B"), Raw("B"), "garbage", Raw("B"), Raw("B")]));
        Assert.NotNull(BaccaratLongBaoResult.TryRead(Raw("B")));
        Assert.NotNull(BaccaratLongBaoResult.TryRead(Raw("P")));
        Assert.NotNull(BaccaratLongBaoResult.TryRead(Raw("T")));
        Assert.NotNull(BaccaratLongBaoResult.TryRead(Raw("Pp")));
    }

    [Fact]
    public void A_tip_is_one_of_the_pages_gifts_mostly_the_smallest()
    {
        var random = new Random(11);
        const int Draws = 100_000;
        var counts = new Dictionary<long, int>();
        for (var i = 0; i < Draws; i++)
        {
            var tip = BaccaratLongBaoChatComposer.Tip(random);
            Assert.True(BaccaratLiveWire.Gifts.Contains(tip), $"{tip} is no gift of the page");
            counts[tip] = counts.GetValueOrDefault(tip) + 1;
        }

        Assert.InRange(counts[1_000] / (double)Draws, 0.585, 0.615);
        Assert.InRange(counts[5_000] / (double)Draws, 0.265, 0.295);
        Assert.InRange(counts[10_000] / (double)Draws, 0.09, 0.11);
        Assert.InRange(counts.Where(count => count.Key > 10_000).Sum(count => count.Value) / (double)Draws, 0.01, 0.03);
    }

    [Fact]
    public void Over_hours_tips_come_every_12_to_18_seconds_a_quarter_a_burst_of_one_small_gift_beyond_the_lines_ceiling()
    {
        var guests = Enumerable.Range(1, 60).Select(i => new BaccaratLongBaoGuest(10_000 + i, $"khach{i}")).ToList();
        var pace = Pace(new Random(328));
        var told = new List<(int Second, BaccaratLongBaoGuestTip Tip)>();
        const int Hours = 3;
        for (var second = 0; second < Hours * 3600; second++)
        {
            var turn = pace.Turn(new BaccaratLongBaoChatSight(Opens.AddSeconds(second), DayPart.Evening, null, null, [], guests, []));
            told.AddRange(turn.Tips.Select(tip => (second, tip)));
        }

        var turns = new List<List<(int Second, BaccaratLongBaoGuestTip Tip)>>();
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
            Assert.InRange(turn.Count, 1, BaccaratLongBaoChatPace.TipBurstMost);
            Assert.Contains(turn[0].Tip.Amount, turn.Count > 1 ? BaccaratLiveChatComposer.BurstTips : BaccaratLiveChatComposer.SmallTips);
        });
        Assert.InRange(turns.Count(turn => turn.Count > 1) / (double)turns.Count, 0.18, 0.32);
        var starts = turns.Select(turn => turn[0].Second).ToList();
        Assert.InRange(starts.Zip(starts.Skip(1), (first, next) => next - first).Average(), 13, 19);
    }

    [Fact]
    public void The_guests_talk_whether_or_not_a_page_is_open()
    {
        var pace = Pace(new Random(3));
        var lines = 0;
        var tips = 0;
        for (var second = 0; second < 600; second++)
        {
            var turn = pace.Turn(new BaccaratLongBaoChatSight(Opens.AddSeconds(second), DayPart.Evening, null, null, [Ann, Ben], [Ann, Ben], []));
            lines += turn.Lines.Count;
            tips += turn.Tips.Count;
        }

        Assert.True(lines > 0, "the room says idle lines with no page open");
        Assert.True(tips > 0, "the guests tip with no page open");
    }

    [Fact]
    public void A_guest_calls_the_chips_it_just_put_down_while_the_round_takes_bets_and_never_once_it_closed()
    {
        var plan = new BaccaratLongBaoVirtualRound(242_738, TimeSpan.FromSeconds(27),
            [new BaccaratLongBaoGuestBet(Ann.PlayerId, BaccaratLongBaoGates.Stored(BaccaratLongBaoGate.BankerDragon), 50_000, TimeSpan.FromSeconds(2))]);
        var open = Round(LiveBetRoundStatus.Open);
        var calling = Pace(new Always());
        Assert.Empty(calling.Turn(Sight(2, open, plan)).Lines); // said a moment after the chips, not at once.
        Assert.Contains(calling.Turn(Sight(3, open, plan)).Lines, line => line.Name == "Ann");

        var pace = Pace(new Always());
        Assert.Empty(pace.Turn(Sight(2, open, plan)).Lines);
        Assert.Empty(pace.Turn(Sight(3, Round(LiveBetRoundStatus.Closed), plan)).Lines);
    }

    [Fact]
    public void A_guest_reacts_to_a_result_it_saw_come_by_what_the_rules_pay_it()
    {
        var plan = new BaccaratLongBaoVirtualRound(242_738, TimeSpan.FromSeconds(27),
        [
            new BaccaratLongBaoGuestBet(Ann.PlayerId, BaccaratLongBaoGates.Stored(BaccaratLongBaoGate.Banker), 50_000, TimeSpan.FromSeconds(2)),
            new BaccaratLongBaoGuestBet(Ben.PlayerId, BaccaratLongBaoGates.Stored(BaccaratLongBaoGate.Player), 50_000, TimeSpan.FromSeconds(2)),
        ]);
        var pace = Pace(new Always());
        var closed = Round(LiveBetRoundStatus.Closed);
        pace.Turn(Sight(30, closed, plan, Dealer(null)));
        var heard = new List<BaccaratLongBaoGuestLine>();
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
        var guests = Enumerable.Range(1, guestCount).Select(i => new BaccaratLongBaoGuest(10_000 + i, $"khach{i}")).ToList();
        var ceiling = BaccaratLongBaoBotOptions.DefaultChatPerMinute;
        Assert.Equal(20, ceiling);
        var pace = new BaccaratLongBaoChatPace(new BaccaratLongBaoRules(), ceiling, BaccaratLongBaoBotOptions.DefaultTipEverySeconds,
            BaccaratLongBaoBotOptions.DefaultTipsPerMinute, new Random(guestCount));
        var results = new Random(7);
        string[] winners = ["B", "B", "P", "P", "T", "Pp"];
        var recent = new List<string>();
        var lines = new List<DateTimeOffset>();
        const int Minutes = 30;
        for (var index = 0; index < Minutes; index++)
        {
            var opens = Opens.AddMinutes(index);
            var session = 242_000 + index;
            var result = Raw(winners[results.Next(winners.Length)]);
            var plan = BaccaratLongBaoVirtualPlan.ForRound(session, TimeSpan.FromSeconds(27), guests);
            for (var second = 0; second < 60; second++)
            {
                var at = opens.AddSeconds(second);
                var status = second < 27 ? LiveBetRoundStatus.Open : second < 45 ? LiveBetRoundStatus.Closed : LiveBetRoundStatus.Settled;
                var round = new LiveBetRoundRecord(session, BaccaratLongBaoRules.Id, session, status, opens, opens.AddSeconds(27), opens.AddSeconds(30), null, null, null, null, null);
                var dealer = new LiveDealerRound(session, second >= 45, opens.AddSeconds(30), "JUJUBE", second >= 45 ? result : null, null, opens);
                var table = new LiveTableRead(BaccaratLongBaoRules.Id, dealer, round, new Dictionary<short, long>(), 0, new Dictionary<short, int>());
                var turn = pace.Turn(new BaccaratLongBaoChatSight(at, DayPart.Evening, table, plan, guests, guests, [.. recent]));
                lines.AddRange(turn.Lines.Select(_ => at));
                Assert.All(turn.Lines, line => Assert.True(line.Text.Length <= 49, line.Text));
            }

            recent.Insert(0, result);
        }

        var counted = lines.Where(at => at >= Opens.AddMinutes(2)).ToList();
        var perMinute = counted.Count / (double)(Minutes - 2);
        Assert.InRange(perMinute, least, most);
        foreach (var minute in counted.GroupBy(at => (at - Opens).Ticks / TimeSpan.TicksPerMinute))
        {
            Assert.True(minute.Count() <= ceiling + BaccaratLongBaoChatPace.MostBurst, $"minute {minute.Key}: {minute.Count()}");
        }
    }

    private static BaccaratLongBaoChatPace Pace(Random random, int tipEvery = 12, int tipsPerMinute = TipsPerMinute) =>
        new(new BaccaratLongBaoRules(), linesPerMinute: 4, tipEverySeconds: tipEvery, tipsPerMinute: tipsPerMinute, random);

    // A round's result by its winner, in this table's form: Banker's natural 8 over 0, Player's natural 9 over 4, a tie at 6 on three cards
    // each, Player's natural 8 on a pair of fours over Banker's 3.
    private static string Raw(string winner) => winner switch
    {
        "B" => "s1v10-s2v13|s3v1-s2v7|banker::1.95-banker_dragon:natural_win:2",
        "P" => "s2v9-s2v10|s2v4-s4v11|player::2-player_dragon:natural_win:2",
        "T" => "s1v11-s1v4-s2v2|s4v1-s2v2-s1v3|tie::9",
        "Pp" => "s1v4-s3v4|s3v1-s2v2|player::2-player_dragon:natural_win:2-player_pair::12-either_pair::6",
        _ => throw new ArgumentOutOfRangeException(nameof(winner)),
    };

    private static LiveBetRoundRecord Round(LiveBetRoundStatus status) =>
        new(7, BaccaratLongBaoRules.Id, 242_738, status, Opens, Opens.AddSeconds(27), Opens.AddSeconds(30), null, null, null, null, null);

    private static LiveDealerRound Dealer(string? result) => new(242_738, result is not null, Opens.AddSeconds(30), "JUJUBE", result, null, Opens);

    private static BaccaratLongBaoChatSight Sight(int seconds, LiveBetRoundRecord round, BaccaratLongBaoVirtualRound plan, LiveDealerRound? dealer = null) =>
        new(Opens.AddSeconds(seconds), DayPart.Evening,
            new LiveTableRead(BaccaratLongBaoRules.Id, dealer ?? Dealer(null), round, new Dictionary<short, long>(), 0, new Dictionary<short, int>()),
            plan, [Ann, Ben], [Ann, Ben], []);

    /// <summary>A random source whose every draw is its least: every chance hits, every share picks its first, every delay its shortest.</summary>
    private sealed class Always : Random
    {
        public override int Next(int maxValue) => 0;

        public override int Next(int minValue, int maxValue) => minValue;

        public override double NextDouble() => 0;
    }
}
