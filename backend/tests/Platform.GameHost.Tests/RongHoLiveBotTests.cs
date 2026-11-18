using Games.RongHo.Live;
using Microsoft.Extensions.Configuration;
using Platform.Core.Time;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.Live.Shell;
using Platform.GameHost.Games.RongHo.Live;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.RongHo;

namespace Platform.GameHost.Tests;

/// <summary>
/// Rồng Hổ Live's virtual table, guests' chat, virtual tips and virtual top, pure (docs/THIET-KE-RONG-HO-LIVE.md §4.3, §4.5, §4.6 — the owner's
/// standard of 2026-11-16 for every live page, as Bầu Cua Live's): the same Dealer round draws the same chips everywhere, every chip one of the
/// page's on one of the four gates and down before our close; every guest line is one the page shows, never says "dealer" nor tags a name;
/// the dealer is "em"/"chị", by her own name when the table shows one; the road is read only for what it truly shows; idle words fit the hour;
/// no guest answers another; tips come often — mostly the smallest, a quarter a burst — and are only ever shown; the day's leader ends in the
/// owner's band.
/// </summary>
public sealed class RongHoLiveBotTests
{
    private static readonly DateTimeOffset Opens = new(2026, 11, 17, 12, 0, 0, TimeSpan.Zero);
    private static readonly long[] Gifts = [1_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 20_000_000];
    private static readonly long[] Chips = [10_000, 50_000, 100_000, 500_000, 1_000_000, 2_000_000, 5_000_000, 10_000_000, 20_000_000, 50_000_000];
    private static readonly RongHoBot Ann = new(501, "Ann");
    private static readonly RongHoBot Ben = new(502, "Ben");
    private static readonly string[] ColourGates = ["Rồng đen", "Hổ đen", "Rồng đỏ", "Hổ đỏ"];
    private static readonly string[] Outcomes = ["dragon", "tiger", "tie", "dragon", "tiger"];
    private static readonly IReadOnlyList<RongHoBot> Sixty = [.. Enumerable.Range(1, 60).Select(i => new RongHoBot(10_000 + i, $"khach{i}"))];

    [Fact]
    public void A_dealer_round_draws_the_same_chips_on_every_host_every_one_of_the_pages_on_a_gate_and_down_before_our_close()
    {
        var window = TimeSpan.FromSeconds(17);
        var one = RongHoLiveVirtualPlan.ForRound(1_010_622, window, Sixty);
        Assert.Equal(one.Bets, RongHoLiveVirtualPlan.ForRound(1_010_622, window, Sixty).Bets);
        Assert.NotEqual(one.Bets, RongHoLiveVirtualPlan.ForRound(1_010_623, window, Sixty).Bets);

        var bets = Enumerable.Range(0, 200).SelectMany(round => RongHoLiveVirtualPlan.ForRound(1_000_000 + round, window, Sixty).Bets).ToList();
        Assert.NotEmpty(bets);
        Assert.All(bets, bet =>
        {
            Assert.InRange(bet.Gate, (short)1, (short)4);
            Assert.Contains(bet.Amount, Chips);
            Assert.True(bet.At <= window * RongHoLiveVirtualPlan.LastShare, $"{bet.At} after our close's share");
        });

        // The owner's R6: Rồng and Hổ about the same and most of it, Hoà thin, Hoà đồng hoa thinner still — every gate seen.
        var byGate = bets.GroupBy(bet => bet.Gate).ToDictionary(gate => gate.Key, gate => gate.Count() / (double)bets.Count);
        Assert.InRange(byGate[1], 0.40, 0.50);
        Assert.InRange(byGate[2], 0.40, 0.50);
        Assert.InRange(byGate[3], 0.05, 0.11);
        Assert.InRange(byGate[4], 0.005, 0.04);
    }

    [Fact]
    public void The_table_shows_the_chips_as_the_betting_goes_and_off_it_shows_nobody()
    {
        RongHoLiveGuestBet[] bets = [new(1, 1, 10_000, TimeSpan.FromSeconds(1)), new(2, 2, 50_000, TimeSpan.FromSeconds(5)), new(1, 4, 10_000, TimeSpan.FromSeconds(9))];
        var plan = new RongHoLiveVirtualRound(9, TimeSpan.FromSeconds(17), bets);
        Assert.Equal("1=10000 2=50000 players 2", Shown(plan.ShownAt(TimeSpan.FromSeconds(6))));
        Assert.Equal("1=10000 2=50000 4=10000 players 2", Shown(plan.ShownAt(TimeSpan.FromSeconds(17))));

        var scene = RongHoLiveScene.None with { TableBets = new Dictionary<short, long> { [1] = 100_000 }, Players = 1 };
        var merged = RongHoLiveFrames.WithGuests(scene, new Dictionary<short, long> { [1] = 10_000, [3] = 20_000 }, 2);
        Assert.Equal("1=110000 3=20000 players 3", Shown((merged.TableBets, merged.Players)));

        var off = new RongHoLiveVirtualTable(new RongHoLiveCrowd(new RongHoLiveBotOptions(), null!, Vietnam()));
        var round = Open();
        Assert.Null(off.PlanOf(round));
        Assert.Equal(0, off.ShownAt(round, Opens.AddSeconds(5)).Players);

        static string Shown((IReadOnlyDictionary<short, long> Totals, int Players) shown) =>
            string.Join(' ', shown.Totals.OrderBy(gate => gate.Key).Select(gate => $"{gate.Key}={gate.Value}")) + $" players {shown.Players}";
    }

    [Fact]
    public void Every_guest_line_fits_the_page_and_none_says_dealer_nor_tags_a_name()
    {
        var random = new Random(320);
        var lines = new List<string?>();
        for (var i = 0; i < 4_000; i++)
        {
            lines.Add(RongHoLiveChatComposer.Call((short)(1 + (i % 4)), slang: i % 3 == 0, random));
            lines.Add(RongHoLiveChatComposer.Won(i % 2 == 0, random));
            lines.Add(RongHoLiveChatComposer.Lost(i % 2 == 0, random));
            lines.Add(RongHoLiveChatComposer.Idle(i % 5 == 0 ? DayPart.LateNight : DayPart.Afternoon, i % 2 == 0, random));
            lines.Add(RongHoLiveChatComposer.Dealer(i % 3 == 0 ? "HINNY" : i % 3 == 1 ? "Dealer 05" : null, random));
            lines.Add(RongHoLiveChatComposer.RoadRead(new RongHoLiveRoad((RongHoLiveRoadKind)(i % 3), i % 2 == 0 ? RongHoLiveGate.Dragon : RongHoLiveGate.Tiger), random));
        }

        Assert.All(lines, line =>
        {
            Assert.NotNull(line);
            Assert.True(RongHoLiveChatComposer.Fits(line), line);
            Assert.DoesNotContain("dealer", line, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("@", line, StringComparison.Ordinal);
        });

        // A call of Hoà đồng hoa names it; the family's colour gates are never named by this version's guests.
        Assert.All(Enumerable.Range(0, 200).Select(_ => RongHoLiveChatComposer.Call(4, slang: false, random)!), line => Assert.Contains("đồng hoa", line, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(lines, line => ColourGates.Any(colour => line!.Contains(colour, StringComparison.OrdinalIgnoreCase)));
        Assert.Throws<ArgumentOutOfRangeException>(() => RongHoLiveChatComposer.Call(5, slang: false, random));
    }

    [Fact]
    public void The_dealer_is_em_or_chi_by_her_own_name_and_a_generic_name_is_no_name()
    {
        Assert.Equal("Hinny", RongHoLiveChatComposer.PersonNameOf("HINNY"));
        Assert.Equal("Rose", RongHoLiveChatComposer.PersonNameOf("Dealer Rose"));
        Assert.Equal("Ngọc Anh", RongHoLiveChatComposer.PersonNameOf("NGỌC ANH"));
        foreach (var generic in new string?[] { null, "", "  ", "Dealer", "Dealer 05", "DEALER", "dealer07", "D05", "Bàn-3" })
        {
            Assert.Null(RongHoLiveChatComposer.PersonNameOf(generic));
        }

        var random = new Random(314);
        var named = Enumerable.Range(0, 300).Select(_ => RongHoLiveChatComposer.Dealer("HINNY", random)!).ToList();
        Assert.All(named, line => Assert.Contains("Hinny", line, StringComparison.Ordinal));
        Assert.All(named, line => Assert.True(line.StartsWith("em ", StringComparison.Ordinal) || line.StartsWith("chị ", StringComparison.Ordinal) || line.StartsWith("yêu em", StringComparison.Ordinal), line));
        Assert.Contains(named, line => line.StartsWith("chị ", StringComparison.Ordinal));

        var plain = Enumerable.Range(0, 300).Select(_ => RongHoLiveChatComposer.Dealer("Dealer 05", random)!).ToList();
        Assert.All(plain, line => Assert.True(line.Contains("em", StringComparison.Ordinal) || line.Contains("chị", StringComparison.Ordinal), line));

        // A name that would make the line long: said without it.
        Assert.All(Enumerable.Range(0, 50).Select(_ => RongHoLiveChatComposer.Dealer("Abcdefghijklmnopqrstuvwxyzabcdefghijklmnopqrst", random)!),
            line => Assert.DoesNotContain("Abcdefghij", line, StringComparison.Ordinal));
    }

    [Fact]
    public void An_idle_word_about_the_night_is_said_only_at_night()
    {
        var random = new Random(1);
        var day = Enumerable.Range(0, 3_000).Select(_ => RongHoLiveChatComposer.Idle(DayPart.Morning, slang: false, random)!).ToList();
        Assert.DoesNotContain(day, line => line.Contains("thức", StringComparison.Ordinal) || line.Contains("tối", StringComparison.Ordinal));
        var night = Enumerable.Range(0, 3_000).Select(_ => RongHoLiveChatComposer.Idle(DayPart.LateNight, slang: false, random)!).ToList();
        Assert.Contains(night, line => line.Contains("thức", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("dragon,dragon,dragon,dragon,tiger", "Streak:Dragon")]
    [InlineData("tiger,tiger,tiger,tiger", "Streak:Tiger")]
    [InlineData("dragon,dragon,dragon,tiger", "")]
    [InlineData("tiger,dragon,dragon,dragon,dragon,tie", "Broke:Dragon")]
    [InlineData("tie,dragon,dragon,dragon,dragon", "Broke:Dragon")]
    [InlineData("tiger,dragon,dragon,dragon", "")]
    [InlineData("dragon,tiger,dragon,tiger,tiger", "OneByOne:Dragon")]
    [InlineData("tiger,dragon,tie,dragon,tiger", "")]
    [InlineData("dragon,tiger,dragon", "")]
    [InlineData("suited_tie,tie,tie,tie", "")]
    [InlineData("dragon,dragon,Dragon,dragon,dragon", "")]
    public void The_road_is_read_only_for_what_the_page_shows(string newestFirst, string read)
    {
        var road = RongHoLiveChatComposer.RoadOf(newestFirst.Split(','));
        Assert.Equal(read, road is { } said ? $"{said.Kind}:{said.Side}" : "");
    }

    [Fact]
    public void No_guest_answers_another_and_the_guests_talk_whether_or_not_a_page_is_open()
    {
        var pace = Pace(new Random(5));
        var lines = new List<RongHoLiveGuestLine>();
        for (var second = 0; second < 3_600; second++)
        {
            lines.AddRange(pace.Turn(Sight(second, Open(), Plan())).Lines);
        }

        Assert.NotEmpty(lines);
        Assert.All(lines, line => Assert.DoesNotContain("@", line.Text, StringComparison.Ordinal));

        // Owner 2026-11-17: the chat runs 24/7 — the pace has no "page open" gate. Over ten minutes with guests at the table, the room talks.
        var busy = Pace(new Random(6));
        var said = Enumerable.Range(0, 600).Sum(second => busy.Turn(Sight(second, Open(), Plan())).Lines.Count);
        Assert.True(said > 0, "the guests talk with no page open");
    }

    [Fact]
    public void Over_hours_the_room_hears_a_lively_bounded_chat_reads_a_true_road_and_the_guests_tip_often_shown_only()
    {
        var rules = new RongHoLiveRules();
        var pace = Pace(new Random(314));
        var lines = new List<RongHoLiveGuestLine>();
        var tips = new List<(int Second, RongHoLiveGuestTip Tip)>();
        var results = new List<string>();
        const int Hours = 3;
        for (var second = 0; second < Hours * 3600; second++)
        {
            // A Dealer round every 45 s as captured: betting 20 s (ours closes 3 s before), the result 12 s after.
            var session = 1_000 + (second / 45);
            var into = second % 45;
            if (into == 32)
            {
                results.Insert(0, Outcomes[new Random(session).Next(Outcomes.Length)]);
            }

            var round = new LiveBetRoundRecord(
                session, RongHoLiveRules.Id, session, into < 17 ? LiveBetRoundStatus.Open : into < 33 ? LiveBetRoundStatus.Closed : LiveBetRoundStatus.Settled,
                Opens.AddSeconds(second - into), Opens.AddSeconds(second - into + 17), Opens.AddSeconds(second - into + 20), null, null, null, null, null);
            var plan = RongHoLiveVirtualPlan.ForRound(session, TimeSpan.FromSeconds(17), Sixty);
            var dealer = new LiveDealerRound(session, into >= 32, round.DealerClosesAt, "HINNY", into >= 32 ? results[0] : null, null, round.OpensAt);
            var turn = pace.Turn(new RongHoLiveChatSight(Opens.AddSeconds(second), DayPart.Evening, Table(round, dealer), plan, Sixty, Sixty, [.. results.Take(12)]));
            lines.AddRange(turn.Lines);
            tips.AddRange(turn.Tips.Select(tip => (second, tip)));
        }

        Assert.InRange(lines.Count, 12 * Hours, (pace.LinesPerMinute * 60 * Hours) + RongHoLiveChatPace.MostBurst);
        Assert.All(lines, line => Assert.True(line.Text.StartsWith("emo::", StringComparison.Ordinal) || RongHoLiveChatComposer.Fits(line.Text), line.Text));
        Assert.Contains(lines, line => line.Text.Contains("Hinny", StringComparison.Ordinal));
        Assert.True(lines.Select(line => line.Name).Distinct().Count() > 10);

        // Tips: about every 12–18 s, a gift of the page's, mostly the smallest; a quarter of the turns a burst of one gift.
        Assert.InRange(tips.Count / (double)Hours, 300, 800);
        Assert.All(tips, tip => Assert.Contains(tip.Tip.Amount, Gifts));
        Assert.InRange(tips.Count(tip => tip.Tip.Amount == 1_000) / (double)tips.Count, 0.55, 0.85);
        Assert.InRange(tips.Count(tip => tip.Tip.Amount > 10_000) / (double)tips.Count, 0, 0.03);
        Assert.Contains(tips.GroupBy(tip => (tip.Tip.Name, tip.Second / 20)), burst => burst.Count() >= 3 && burst.Select(tip => tip.Tip.Amount).Distinct().Count() == 1);
    }

    [Theory]
    [InlineData(17, 4, 12)]
    [InlineData(60, 7, 20)]
    [InlineData(500, 15, 21)]
    public void The_room_talks_at_the_live_pages_density_and_never_past_its_ceiling(int guestCount, double least, double most)
    {
        // The owner's 7th note of 2026-11-17, for every C5 game ("chat ảo RẤT ít"): the first pace, Bầu Cua Live's, said about a line a minute
        // and never reached its ceiling of 4. Half an hour of the Dealer's rounds as captured (45 s: our betting 17 s, the result at 32 s), a
        // page open, the guests at the table (17 at dawn, 60 and 500 at the evening's peak): the lines a minute on average, and no minute past
        // the ceiling and the burst.
        IReadOnlyList<RongHoBot> guests = [.. Enumerable.Range(1, guestCount).Select(i => new RongHoBot(20_000 + i, $"khach{i}"))];
        var ceiling = RongHoLiveBotOptions.DefaultChatPerMinute;
        Assert.Equal(20, ceiling);
        var pace = new RongHoLiveChatPace(new RongHoLiveRules(), ceiling, RongHoLiveBotOptions.DefaultTipEverySeconds,
            RongHoLiveBotOptions.DefaultTipsPerMinute, new Random(guestCount));
        var results = new List<string>();
        var said = new List<int>();
        const int Minutes = 30;
        for (var second = 0; second < Minutes * 60; second++)
        {
            var session = 2_000 + (second / 45);
            var into = second % 45;
            if (into == 32)
            {
                results.Insert(0, Outcomes[new Random(session).Next(Outcomes.Length)]);
            }

            var round = new LiveBetRoundRecord(
                session, RongHoLiveRules.Id, session, into < 17 ? LiveBetRoundStatus.Open : into < 33 ? LiveBetRoundStatus.Closed : LiveBetRoundStatus.Settled,
                Opens.AddSeconds(second - into), Opens.AddSeconds(second - into + 17), Opens.AddSeconds(second - into + 20), null, null, null, null, null);
            var plan = RongHoLiveVirtualPlan.ForRound(session, TimeSpan.FromSeconds(17), guests);
            var dealer = new LiveDealerRound(session, into >= 32, round.DealerClosesAt, "HINNY", into >= 32 ? results[0] : null, null, round.OpensAt);
            var turn = pace.Turn(new RongHoLiveChatSight(Opens.AddSeconds(second), DayPart.Evening, Table(round, dealer), plan, guests, guests, [.. results.Take(12)]));
            said.AddRange(turn.Lines.Select(_ => second));
        }

        // The first two minutes warm the room up (the first idle line comes 10-20 s after a page opens).
        var counted = said.Where(second => second >= 120).ToList();
        Assert.InRange(counted.Count / (double)(Minutes - 2), least, most);
        Assert.All(counted.GroupBy(second => second / 60), minute => Assert.True(minute.Count() <= ceiling + RongHoLiveChatPace.MostBurst, $"minute {minute.Key}: {minute.Count()}"));
    }

    [Fact]
    public void Nine_in_ten_guests_at_the_table_put_chips_down_a_round_and_507_keeps_its_own_share()
    {
        // The owner's 7th note of 2026-11-17, every C5 game: the page's count is of those who put chips down - 9 in 10 of the guests at the
        // table, as the other live pages'. Rồng Hổ 507's measured share is its own table's and stays as it is.
        var rounds = Enumerable.Range(0, 400).Select(round => RongHoLiveVirtualPlan.ForRound(3_000_000 + round, TimeSpan.FromSeconds(17), Sixty)).ToList();
        var share = rounds.Average(round => round.Bets.Select(bet => bet.PlayerId).Distinct().Count() / (double)Sixty.Count);
        Assert.InRange(share, 0.87, 0.93);
        Assert.Equal(0.57, Platform.GameHost.Games.RongHo.RongHoLiveShape.BetChance);
    }

    [Fact]
    public void The_cadence_is_read_from_configuration_and_off_unless_set()
    {
        var off = RongHoLiveBotOptions.From(new ConfigurationBuilder().Build());
        Assert.False(off.Enabled || off.ChatOn || off.VirtualTopEnabled);
        Assert.Equal((20, 12, 24), (off.ChatPerMinute, off.TipEverySeconds, off.TipsPerMinute));

        var on = RongHoLiveBotOptions.From(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [RongHoLiveBotOptions.EnabledKey] = "true",
            [RongHoLiveBotOptions.ChatEnabledKey] = "true",
            [RongHoLiveBotOptions.VirtualTopEnabledKey] = "true",
            [RongHoLiveBotOptions.TipEverySecondsKey] = "20",
        }).Build());
        Assert.True(on.ChatOn && on.VirtualTopEnabled);
        Assert.Equal(20, on.TipEverySeconds);

        // The virtual top only with the table.
        Assert.False(RongHoLiveBotOptions.From(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [RongHoLiveBotOptions.VirtualTopEnabledKey] = "true",
        }).Build()).VirtualTopEnabled);
    }

    [Fact]
    public void The_days_leader_ends_it_in_the_owners_band_and_grows_through_the_day_in_whole_thousands()
    {
        IReadOnlyList<RongHoBot> drawn = [.. Enumerable.Range(1, RongHoLiveVirtualTop.Racers).Select(i => new RongHoBot(9_000 + i, "đua " + i))];
        var day = new DateOnly(2026, 11, 17);
        var racers = RongHoLiveVirtualTop.RacersOf(day, drawn, RongHoLiveVirtualTop.Racers);
        Assert.Equal(racers, RongHoLiveVirtualTop.RacersOf(day, drawn, RongHoLiveVirtualTop.Racers));
        Assert.InRange(racers.Max(racer => racer.Total), RongHoLiveVirtualTop.LeastLeaderTotal, RongHoLiveVirtualTop.MostLeaderTotal);

        var morning = RongHoLiveVirtualTop.Standings(day, racers, 0.2, 100);
        var evening = RongHoLiveVirtualTop.Standings(day, racers, 0.9, 1_200);
        Assert.All(evening, winner => Assert.Equal(0, winner.Amount % 1_000));
        Assert.True(evening.Sum(winner => winner.Amount) > morning.Sum(winner => winner.Amount));
    }

    private static RongHoLiveChatPace Pace(Random random) =>
        new(new RongHoLiveRules(), RongHoLiveBotOptions.DefaultChatPerMinute, RongHoLiveBotOptions.DefaultTipEverySeconds, RongHoLiveBotOptions.DefaultTipsPerMinute, random);

    private static RongHoLiveVirtualRound Plan(params RongHoLiveGuestBet[] bets) => new(1_010_622, TimeSpan.FromSeconds(17), bets);

    private static LiveBetRoundRecord Open() =>
        new(7, RongHoLiveRules.Id, 1_010_622, LiveBetRoundStatus.Open, Opens, Opens.AddSeconds(17), Opens.AddSeconds(20), null, null, null, null, null);

    private static RongHoLiveChatSight Sight(int seconds, LiveBetRoundRecord round, RongHoLiveVirtualRound plan) =>
        new(Opens.AddSeconds(seconds), DayPart.Evening, Table(round, new LiveDealerRound(1_010_622, false, Opens.AddSeconds(20), "HINNY", null, null, Opens)),
            plan, [Ann, Ben], [Ann, Ben], []);

    private static LiveTableRead Table(LiveBetRoundRecord round, LiveDealerRound dealer) =>
        new(RongHoLiveRules.Id, dealer, round, new Dictionary<short, long>(), 0, new Dictionary<short, int>());

    private static BusinessCalendar Vietnam() => BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
}
