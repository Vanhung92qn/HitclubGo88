using Games.TaiXiu;
using Games.TaiXiu.C5Jackpot;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.TaiXiu.C5Jackpot;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tài Xỉu Jackpot's virtual table, its guests' chat and tips and its virtual top, pure (docs/THIET-KE-TAI-XIU-JACKPOT.md §4.3, §4.6, §4.7): the same
/// round gives the same chips on every host, none after our close, one gate of each pair; every line the page can show, never "dealer", the night's
/// words only at night, the board read only as it is, the dealer by her own name when she has one; tips the page's gifts, bursts of one gift, under
/// their own ceiling; the racers' day.
/// </summary>
public sealed class TaiXiuC5JackpotBotsTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 17, 13, 0, 0, TimeSpan.Zero);
    private static readonly TaiXiuC5JackpotRules Rules = new();

    private static readonly IReadOnlyList<TaiXiuC5JackpotGuest> Guests =
        [.. Enumerable.Range(1, 60).Select(i => new TaiXiuC5JackpotGuest(10_000 + i, $"guest{i:00}"))];

    [Fact]
    public void A_round_draws_the_same_chips_on_every_host_and_another_round_others()
    {
        var once = TaiXiuC5JackpotVirtualPlan.ForRound(553_720, TimeSpan.FromSeconds(17), Guests);
        var again = TaiXiuC5JackpotVirtualPlan.ForRound(553_720, TimeSpan.FromSeconds(17), Guests);
        var next = TaiXiuC5JackpotVirtualPlan.ForRound(553_721, TimeSpan.FromSeconds(17), Guests);

        Assert.Equal(once.Bets, again.Bets);
        Assert.NotEqual(once.Bets, next.Bets);
        Assert.InRange(once.Bets.Select(bet => bet.PlayerId).Distinct().Count(), 40, 60);
    }

    [Fact]
    public void Every_chip_is_the_pages_down_before_our_close_and_a_guest_holds_one_gate_of_each_pair()
    {
        for (var session = 1L; session <= 200; session++)
        {
            var round = TaiXiuC5JackpotVirtualPlan.ForRound(session, TimeSpan.FromSeconds(17), Guests);
            Assert.All(round.Bets, bet =>
            {
                Assert.InRange(bet.At, TimeSpan.Zero, TimeSpan.FromSeconds(17 * 0.9));
                Assert.True(bet.Amount >= 10_000 && bet.Amount % 10_000 == 0, $"{bet.Amount} is no sum of the page's chips");
                Assert.Contains(bet.Gate, TaiXiuC5JackpotWire.Gates);
            });
            foreach (var guest in round.Bets.GroupBy(bet => bet.PlayerId))
            {
                var gates = guest.Select(bet => bet.Gate).ToHashSet();
                Assert.False(gates.Contains(1) && gates.Contains(2), "a guest on both Tài and Xỉu");
                Assert.False(gates.Contains(3) && gates.Contains(4), "a guest on both Chẵn and Lẻ");
            }
        }
    }

    [Fact]
    public void The_table_shows_the_chips_down_so_far_and_each_gates_players()
    {
        var round = TaiXiuC5JackpotVirtualPlan.ForRound(553_720, TimeSpan.FromSeconds(17), Guests);

        var (before, nobody) = round.ShownAt(TimeSpan.FromSeconds(-1));
        var (all, players) = round.ShownAt(TimeSpan.FromSeconds(17));

        Assert.Empty(before);
        Assert.Empty(nobody);
        Assert.Equal(round.Bets.Sum(bet => bet.Amount), all.Values.Sum());
        Assert.All(players, gate => Assert.Equal(round.Bets.Where(bet => bet.Gate == gate.Key).Select(bet => bet.PlayerId).Distinct().Count(), gate.Value));
        Assert.Empty(TaiXiuC5JackpotVirtualPlan.ForRound(1, TimeSpan.Zero, Guests).Bets);
    }

    [Fact]
    public void Every_line_a_guest_says_fits_the_page_and_never_says_dealer()
    {
        var random = new Random(327);
        var lines = new List<string?>();
        for (var i = 0; i < 400; i++)
        {
            foreach (var gate in TaiXiuC5JackpotWire.Gates)
            {
                lines.Add(TaiXiuC5JackpotChatComposer.Call(gate, i % 2 == 0, random));
            }

            lines.Add(TaiXiuC5JackpotChatComposer.Won(i % 2 == 0, random));
            lines.Add(TaiXiuC5JackpotChatComposer.Lost(i % 2 == 0, random));
            lines.Add(TaiXiuC5JackpotChatComposer.Idle((DayPart)(i % 5), i % 2 == 0, random));
            lines.Add(TaiXiuC5JackpotChatComposer.Dealer(i % 3 == 0 ? "FIONA" : i % 3 == 1 ? "Dealer 05" : null, random));
        }

        Assert.All(lines, line =>
        {
            Assert.NotNull(line);
            Assert.True(TaiXiuC5JackpotChatComposer.Fits(line), line);
            Assert.DoesNotContain("dealer", line, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public void The_nights_words_come_only_at_night()
    {
        var random = new Random(5);
        foreach (var part in new[] { DayPart.Morning, DayPart.Noon, DayPart.Afternoon })
        {
            for (var i = 0; i < 300; i++)
            {
                var line = TaiXiuC5JackpotChatComposer.Idle(part, slang: false, random)!;
                Assert.DoesNotContain("thức", line, StringComparison.Ordinal);
                Assert.DoesNotContain("khuya", line, StringComparison.Ordinal);
            }
        }

        Assert.Contains("ai còn thức ko", TaiXiuC5JackpotChatComposer.HourWords(DayPart.LateNight));
    }

    [Theory]
    [InlineData("FIONA", "FIONA")]
    [InlineData("dealer Linh", "Linh")]
    [InlineData("Dealer 05", null)]
    [InlineData("Linh2", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void The_dealer_is_called_by_her_own_name_only_when_the_table_shows_a_persons_name(string? dealerName, string? name) =>
        Assert.Equal(name, TaiXiuC5JackpotChatComposer.PersonNameOf(dealerName));

    [Fact]
    public void A_named_dealer_is_named_in_a_line_to_her_and_an_unnamed_one_is_em_or_chi()
    {
        var random = new Random(9);
        Assert.All(Enumerable.Range(0, 50).Select(_ => TaiXiuC5JackpotChatComposer.Dealer("FIONA", random)!), line => Assert.Contains("FIONA", line, StringComparison.Ordinal));
        Assert.All(
            Enumerable.Range(0, 50).Select(_ => TaiXiuC5JackpotChatComposer.Dealer("Dealer 05", random)!),
            line => Assert.True(line.Contains("em", StringComparison.Ordinal) || line.Contains("chị", StringComparison.Ordinal), line));
    }

    [Fact]
    public void The_board_is_read_as_the_page_shows_it()
    {
        // Newest first: Tài Tài Tài Tài (13, 12, 11, 14) — a run of four.
        var streak = TaiXiuC5JackpotRoad.Of(["4,4,5", "3,4,5", "2,4,5", "4,4,6", "1,1,2"]);
        Assert.Equal((Side.Tai, 4, false, false), (streak.Streak, streak.Length, streak.JustBroke, streak.OneByOne));

        // A Xỉu after four Tài: the run just broke.
        var broke = TaiXiuC5JackpotRoad.Of(["1,1,2", "4,4,5", "3,4,5", "2,4,5", "4,4,6"]);
        Assert.Equal((null, 0, true), (broke.Streak, broke.Length, broke.JustBroke));

        // Tài, Xỉu, Tài, Xỉu: back and forth.
        Assert.True(TaiXiuC5JackpotRoad.Of(["4,4,5", "1,1,2", "4,4,5", "1,1,2"]).OneByOne);

        // Three of a side is no run; an unreadable result ends what is read; nothing to read is nothing said.
        Assert.Null(TaiXiuC5JackpotRoad.Of(["4,4,5", "3,4,5", "2,4,5", "1,1,2"]).Streak);
        Assert.Null(TaiXiuC5JackpotRoad.Of(["4,4,5", "3,4,5", "455", "2,4,5", "4,4,6"]).Streak);
        Assert.Null(TaiXiuC5JackpotChatComposer.Road(TaiXiuC5JackpotRoad.Of(["4,4,5", "1,1,2", "1,1,2"]), new Random(1)));
        Assert.All(Enumerable.Range(0, 40).Select(seed => TaiXiuC5JackpotChatComposer.Road(streak, new Random(seed))!), line => Assert.True(TaiXiuC5JackpotChatComposer.Fits(line), line));
    }

    [Fact]
    public void Guests_tip_the_pages_gifts_often_in_bursts_of_one_gift_under_their_own_ceiling_and_nothing_with_nobody_watching()
    {
        var pace = new TaiXiuC5JackpotChatPace(Rules, linesPerMinute: 4, tipEverySeconds: 12, tipsPerMinute: 24, new Random(327));
        var tips = new List<(DateTimeOffset At, TaiXiuC5JackpotGuestTip Tip)>();
        var lines = 0;
        for (var second = 0; second < 600; second++)
        {
            var at = Now.AddSeconds(second);
            var turn = pace.Turn(Sight(at, watched: true));
            tips.AddRange(turn.Tips.Select(tip => (at, tip)));
            lines += turn.Lines.Count;
        }

        // Ten minutes, a turn every 12–18 s and a quarter of them bursts: 33–50 turns, more tips; never more than the ceiling's 24 a minute and its 8.
        Assert.InRange(tips.Count, 33, 240);
        Assert.All(tips, tip => Assert.True(TaiXiuC5JackpotWire.Gifts.Contains(tip.Tip.Amount), $"{tip.Tip.Amount} is no gift of the page's"));
        Assert.All(tips, tip => Assert.Contains(tip.Tip.Name, Guests.Select(guest => guest.DisplayName)));
        Assert.True(tips.Count(tip => tip.Tip.Amount == 1_000) > tips.Count / 2, "1K is the most of the tips");
        Assert.True(lines <= 4 * 10 + TaiXiuC5JackpotChatPace.MostBurst, $"{lines} lines in ten minutes");
        foreach (var minute in tips.GroupBy(tip => (tip.At - Now).Ticks / TimeSpan.TicksPerMinute))
        {
            Assert.True(minute.Count() <= 24 + TaiXiuC5JackpotChatPace.TipBurstMost, $"{minute.Count()} tips in a minute");
        }

        var quiet = new TaiXiuC5JackpotChatPace(Rules, 4, 12, 24, new Random(1));
        for (var second = 0; second < 600; second++)
        {
            Assert.Same(TaiXiuC5JackpotChatTurn.Nothing, quiet.Turn(Sight(Now.AddSeconds(second), watched: false)));
        }
    }

    [Fact]
    public void A_burst_taps_one_small_gift_again_and_again()
    {
        var pace = new TaiXiuC5JackpotChatPace(Rules, 4, 12, 120, new Random(11));
        var tips = new List<(DateTimeOffset At, TaiXiuC5JackpotGuestTip Tip)>();
        for (var second = 0; second < 3_600; second++)
        {
            var at = Now.AddSeconds(second);
            tips.AddRange(pace.Turn(Sight(at, watched: true)).Tips.Select(tip => (at, tip)));
        }

        // Tips seconds apart by one name: a burst — one gift, the smallest two only.
        var bursts = 0;
        for (var i = 1; i < tips.Count; i++)
        {
            if (tips[i].Tip.Name == tips[i - 1].Tip.Name && tips[i].At - tips[i - 1].At <= TimeSpan.FromSeconds(3))
            {
                bursts++;
                Assert.Equal(tips[i - 1].Tip.Amount, tips[i].Tip.Amount);
                Assert.Contains(tips[i].Tip.Amount, TaiXiuC5JackpotChatComposer.BurstTips);
            }
        }

        Assert.True(bursts > 0, "no burst in an hour");
    }

    [Theory]
    [InlineData(17, 4, 12)]
    [InlineData(60, 7, 20)]
    [InlineData(500, 11, 21)]
    public void The_room_talks_at_the_live_pages_density_and_never_past_its_ceiling(int guestCount, double least, double most)
    {
        // The owner's 7th note of 2026-11-17 ("chat ảo RẤT ít", Techplay's numbers for every C5 game): the first pace said about a line a minute
        // and never reached its ceiling of 4. Half an hour of the Dealer's rounds as the page has them (a minute each: 19 s of betting, ours
        // closing at 17 s, the result at 54 s), a page open, the guests at the table (17 at dawn, 60 and 500 at the evening's peak): the lines a
        // minute on average, and no minute past the ceiling and the burst.
        var guests = Enumerable.Range(1, guestCount).Select(i => new TaiXiuC5JackpotGuest(10_000 + i, $"g{i}")).ToList();
        var ceiling = TaiXiuC5JackpotBotOptions.DefaultChatPerMinute;
        Assert.Equal(20, ceiling);
        var pace = new TaiXiuC5JackpotChatPace(Rules, ceiling, TaiXiuC5JackpotBotOptions.DefaultTipEverySeconds,
            TaiXiuC5JackpotBotOptions.DefaultTipsPerMinute, new Random(guestCount));
        var dice = new Random(7);
        var recent = new List<string>();
        var lines = new List<DateTimeOffset>();
        const int Minutes = 30;
        for (var index = 0; index < Minutes; index++)
        {
            var opens = Now.AddMinutes(index);
            var session = 1_000 + index;
            var result = string.Join(',', Enumerable.Range(0, 3).Select(_ => dice.Next(1, 7)));
            var plan = TaiXiuC5JackpotVirtualPlan.ForRound(session, TimeSpan.FromSeconds(17), guests);
            for (var second = 0; second < 60; second++)
            {
                var at = opens.AddSeconds(second);
                var status = second < 17 ? LiveBetRoundStatus.Open : second < 54 ? LiveBetRoundStatus.Closed : LiveBetRoundStatus.Settled;
                var round = new LiveBetRoundRecord(session, TaiXiuC5JackpotRules.Gid, session, status, opens, opens.AddSeconds(17), opens.AddSeconds(19), null, null, null, null, null);
                var dealer = new LiveDealerRound(session, second >= 54, opens.AddSeconds(19), "FIONA", second >= 54 ? result : null, null, opens);
                var table = new LiveTableRead(TaiXiuC5JackpotRules.Gid, dealer, round, new Dictionary<short, long>(), 0, new Dictionary<short, int>());
                var turn = pace.Turn(new TaiXiuC5JackpotChatSight(at, true, DayPart.Evening, table, plan, guests, guests, [.. recent]));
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
            Assert.True(minute.Count() <= ceiling + TaiXiuC5JackpotChatPace.MostBurst, $"minute {minute.Key}: {minute.Count()}");
        }
    }

    [Fact]
    public void The_racers_day_is_nothing_while_off_and_the_same_on_every_host()
    {
        var day = new DateOnly(2026, 11, 17);
        var racers = TaiXiuC5JackpotVirtualTop.RacersOf(day, Guests, 20);
        Assert.Equal(racers, TaiXiuC5JackpotVirtualTop.RacersOf(day, Guests, 20));
        Assert.Equal(20, racers.Count);

        var early = TaiXiuC5JackpotVirtualTop.Standings(day, racers, 0.1, 60);
        var late = TaiXiuC5JackpotVirtualTop.Standings(day, racers, 1, 1_439);
        Assert.InRange(late[0].Amount, TaiXiuC5JackpotVirtualTop.LeastLeaderTotal * 0.8, TaiXiuC5JackpotVirtualTop.MostLeaderTotal * 1.1);
        Assert.True(early.Sum(winner => winner.Amount) < late.Sum(winner => winner.Amount));
        Assert.All(late, winner => Assert.Equal(0, winner.Amount % 1_000));
        Assert.Empty(TaiXiuC5JackpotVirtualTop.Standings(day, racers, 0, 0));
    }

    private static TaiXiuC5JackpotChatSight Sight(DateTimeOffset now, bool watched) =>
        new(now, watched, DayPart.Evening, Table: null, Plan: null, RoundGuests: [], AtTable: Guests, RecentResults: []);
}
