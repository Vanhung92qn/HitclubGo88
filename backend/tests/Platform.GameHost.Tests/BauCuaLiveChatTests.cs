using System.Globalization;
using System.Text.Json.Nodes;
using Games.BauCua.Live;
using Platform.GameHost.Games.BauCua.Live;
using Platform.GameHost.Games.Live.Chat;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bầu Cua Live's tip and chat, pure (docs/THIET-KE-BAU-CUA-LIVE.md §4.3–§4.4): a tip is one of the page's twelve gifts and nothing else; the
/// ranking is told as the page reads it; every guest line is one the page shows (no word over 8, no more than its box, the page's
/// emotions); the guests call the animal they just put chips on and only while the round takes bets, read a genuinely hot board, talk to the
/// dealer, reply to one another, idle words that fit the hour, tip the dealer a small gift, react to a result they saw come, never talk to a
/// host with no page open, and never more than the room's ceiling.
/// </summary>
public sealed class BauCuaLiveChatTests
{
    private const int PerMinute = 4;
    private static readonly long[] Gifts = [1_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 20_000_000];
    private static readonly string[] NotGifts = ["3000", "0", "-1000", "1000.5", "\"1000\"", "25000000", "null"];
    private static readonly string[] Animals = ["nai", "bầu", "gà", "cá", "cua", "tôm"];
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi-VN");
    private static readonly DateTimeOffset Opens = new(2026, 11, 13, 12, 0, 0, TimeSpan.Zero);
    private static readonly BauCuaBot Ann = new(501, "Ann");
    private static readonly BauCuaBot Ben = new(502, "Ben");

    [Fact]
    public void A_tip_is_one_of_the_pages_twelve_gifts_and_nothing_else()
    {
        Assert.Equal(Gifts, BauCuaLiveWire.Gifts.Order());
        foreach (var gift in Gifts)
        {
            Assert.Equal(gift, BauCuaLiveSeat.GiftOf(Tip(gift.ToString(CultureInfo.InvariantCulture))));
        }

        foreach (var amount in NotGifts)
        {
            Assert.Null(BauCuaLiveSeat.GiftOf(Tip(amount)));
        }

        Assert.Null(BauCuaLiveSeat.GiftOf(new JsonObject { ["code"] = 201 }));
        Assert.Equal("Số dư của bạn không đủ", BauCuaLiveSeat.TipRefusalWords(LiveTipRefusal.InsufficientFunds));
    }

    [Fact]
    public void The_ranking_is_told_as_the_page_reads_it()
    {
        Assert.Equal(
            """{"code":114,"data":[{"displayName":"Ann","amount":30000},{"displayName":"Ben","amount":1000}]}""",
            BauCuaLiveFrames.TipRanking([new LiveTipper(1, "Ann", 30_000), new LiveTipper(2, "Ben", 1_000)]).ToJsonString());
        Assert.Equal("""{"code":114,"data":[]}""", BauCuaLiveFrames.TipRanking([]).ToJsonString());
    }

    [Fact]
    public void A_line_the_page_would_drop_does_not_fit()
    {
        Assert.True(BauCuaLiveChatComposer.Fits("Cua đi ae"));
        Assert.True(BauCuaLiveChatComposer.Fits("ngonnnnn"));
        Assert.False(BauCuaLiveChatComposer.Fits("ngonnnnnn"));
        Assert.False(BauCuaLiveChatComposer.Fits(new string('a', 4) + string.Concat(Enumerable.Repeat(" ae", 33))));
        Assert.False(BauCuaLiveChatComposer.Fits("emo::3"));
        Assert.False(BauCuaLiveChatComposer.Fits("  "));
    }

    [Fact]
    public void Every_guest_line_is_one_the_page_shows_and_a_call_names_its_animal()
    {
        var random = new Random(323);
        var said = 0;
        for (var i = 0; i < 3_000; i++)
        {
            var gate = (short)(i % 6 + 1);
            var slang = i % 2 == 0;
            foreach (var line in new[] { BauCuaLiveChatComposer.Call(gate, slang, random), BauCuaLiveChatComposer.Won(slang, random), BauCuaLiveChatComposer.Lost(slang, random), BauCuaLiveChatComposer.Idle(DayPart.Evening, slang, random) })
            {
                if (line is null)
                {
                    continue;
                }

                said++;
                Assert.True(BauCuaLiveChatComposer.Fits(line), line);
                Assert.DoesNotContain("Lộc Thú", line, StringComparison.OrdinalIgnoreCase);
            }

            if (BauCuaLiveChatComposer.Call(gate, slang, random) is { } call && !call.StartsWith("Anh em cứ theo tôi", StringComparison.Ordinal))
            {
                Assert.Contains(Animals[gate - 1], call.ToLower(Vietnamese), StringComparison.Ordinal);
            }
        }

        // The words nearly always fit: a line is drawn again until one does.
        Assert.InRange(said, 11_900, 12_000);
        Assert.Matches("^emo::(7|9|11|16)$", BauCuaLiveChatComposer.Emotion(BauCuaLiveChatComposer.WinEmotions, random));
        Assert.All(
            BauCuaLiveChatComposer.WinEmotions.Concat(BauCuaLiveChatComposer.LossEmotions).Concat(BauCuaLiveChatComposer.ThinkingEmotions).Concat(BauCuaLiveChatComposer.IdleEmotions),
            emotion => Assert.InRange(emotion, 1, 24));
    }

    [Fact]
    public void Every_dealer_board_reply_and_live_slang_line_fits_the_page()
    {
        var random = new Random(77784);
        for (var i = 0; i < 4_000; i++)
        {
            foreach (var line in new[]
            {
                BauCuaLiveChatComposer.Dealer(random),
                BauCuaLiveChatComposer.BoardRead("Cua", random),
                BauCuaLiveChatComposer.Won(true, random),
                BauCuaLiveChatComposer.Lost(true, random),
                BauCuaLiveChatComposer.Idle(DayPart.Evening, true, random),
            })
            {
                Assert.NotNull(line);
                Assert.True(BauCuaLiveChatComposer.Fits(line!), line);
                Assert.DoesNotContain("Lộc Thú", line!, StringComparison.OrdinalIgnoreCase);
            }
        }

        Assert.All(BauCuaLiveChatComposer.ReplyLines, reply => Assert.True(BauCuaLiveChatComposer.Fits(reply), reply));
        Assert.All(BauCuaLiveChatComposer.SmallTips, amount => Assert.Contains(amount, Gifts));
    }

    [Fact]
    public void An_idle_word_fits_the_part_of_the_day()
    {
        var random = new Random(44);
        var noon = new List<string>();
        var night = new List<string>();
        for (var i = 0; i < 4_000; i++)
        {
            if (BauCuaLiveChatComposer.Idle(DayPart.Noon, slang: false, random) is { } day)
            {
                noon.Add(day);
            }

            if (BauCuaLiveChatComposer.Idle(DayPart.LateNight, slang: false, random) is { } late)
            {
                night.Add(late);
            }
        }

        // The daytime never asks "ai còn thức ko" or "tối nay…"; the night does.
        Assert.DoesNotContain(noon, word => word.Contains("thức", StringComparison.Ordinal) || word.Contains("tối", StringComparison.Ordinal));
        Assert.Contains(night, word => word.Contains("thức", StringComparison.Ordinal));
    }

    [Fact]
    public void The_hot_gate_finds_a_real_streak_and_ignores_a_balanced_or_short_board()
    {
        // Crab in all six rounds, chicken in four of five: hot. Balanced, or fewer than four rounds: none.
        Assert.Equal((short)5, BauCuaLiveChatComposer.HotGate([.. Enumerable.Repeat("crab-crab-crab", 6)]));
        Assert.Equal((short)3, BauCuaLiveChatComposer.HotGate(["chicken-deer-fish", "chicken-gourd-shrimp", "chicken-crab-deer", "chicken-fish-gourd", "deer-shrimp-fish"]));
        Assert.Null(BauCuaLiveChatComposer.HotGate(["deer-gourd-chicken", "fish-crab-shrimp", "deer-fish-shrimp", "gourd-chicken-crab"]));
        Assert.Null(BauCuaLiveChatComposer.HotGate(["crab-crab-crab", "crab-crab-crab"]));
        Assert.Null(BauCuaLiveChatComposer.HotGate([]));
    }

    [Fact]
    public void A_board_read_names_the_hot_animal_only_when_the_board_is_hot()
    {
        string[] hot = [.. Enumerable.Repeat("crab-crab-crab", 6)];
        string[] balanced = ["deer-gourd-chicken", "fish-crab-shrimp", "deer-fish-shrimp", "gourd-chicken-crab"];
        var plan = Plan();

        // The board read is scheduled half a second on; the next turn says it, naming the hot animal (Cua).
        var pace = new BauCuaLiveChatPace(new BauCuaLiveRules(), PerMinute, new Always());
        Assert.Empty(pace.Turn(Sight(1, Open(), plan, recent: hot)).Lines);
        Assert.Equal([new BauCuaLiveGuestLine("Ann", "Cua về nhiều ghê")], pace.Turn(Sight(2, Open(), plan, recent: hot)).Lines);

        // A balanced board: no animal is hot, nothing read.
        var cool = new BauCuaLiveChatPace(new BauCuaLiveRules(), PerMinute, new Always());
        Assert.Empty(cool.Turn(Sight(1, Open(), plan, recent: balanced)).Lines);
        Assert.Empty(cool.Turn(Sight(2, Open(), plan, recent: balanced)).Lines);
    }

    [Fact]
    public void A_reply_lands_a_few_seconds_after_a_line_from_another_guest()
    {
        string[] hot = [.. Enumerable.Repeat("crab-crab-crab", 6)];
        var plan = Plan();
        var pace = new BauCuaLiveChatPace(new BauCuaLiveRules(), PerMinute, new Always());

        Assert.Empty(pace.Turn(Sight(1, Open(), plan, recent: hot)).Lines);
        // Ann reads the board; Ben replies five seconds on (the Always draw: ReplyLines[0], five seconds).
        Assert.Equal([new BauCuaLiveGuestLine("Ann", "Cua về nhiều ghê")], pace.Turn(Sight(2, Open(), plan, recent: hot)).Lines);
        Assert.Empty(pace.Turn(Sight(6, Open(), plan, recent: hot)).Lines);
        Assert.Equal([new BauCuaLiveGuestLine("Ben", "chuẩn")], pace.Turn(Sight(7, Open(), plan, recent: hot)).Lines);
        // A reply is not itself replied to: nothing a few seconds after it.
        Assert.Empty(pace.Turn(Sight(12, Open(), plan, recent: hot)).Lines);
    }

    [Fact]
    public void A_guest_tips_the_dealer_a_small_gift_now_and_then()
    {
        var pace = new BauCuaLiveChatPace(new BauCuaLiveRules(), 60, new Always());
        var plan = Plan();
        BauCuaLiveGuestTip? tipped = null;
        for (var second = 1; second <= 400 && tipped is null; second++)
        {
            foreach (var tip in pace.Turn(Sight(second, Open(), plan)).Tips)
            {
                tipped = tip;
            }
        }

        Assert.NotNull(tipped);
        Assert.Contains(tipped!.Value.Amount, BauCuaLiveChatComposer.SmallTips);
        Assert.Contains(tipped!.Value.Name, new[] { Ann.DisplayName, Ben.DisplayName });
    }

    [Fact]
    public void The_cadence_is_clamped_to_a_sane_range()
    {
        Assert.Equal(1, new BauCuaLiveChatPace(new BauCuaLiveRules(), 0, new Always()).LinesPerMinute);
        Assert.Equal(60, new BauCuaLiveChatPace(new BauCuaLiveRules(), 999, new Always()).LinesPerMinute);
        Assert.Equal(PerMinute, new BauCuaLiveChatPace(new BauCuaLiveRules(), PerMinute, new Always()).LinesPerMinute);
        Assert.Equal(PerMinute, BauCuaLiveBotOptions.DefaultChatPerMinute);
    }

    [Fact]
    public void A_guest_calls_the_chips_it_just_put_down_while_the_round_takes_bets()
    {
        var pace = new BauCuaLiveChatPace(new BauCuaLiveRules(), PerMinute, new Always());
        var plan = Plan(Bet(Ann, gate: 3, 10_000, seconds: 2), Bet(Ann, gate: 3, 10_000, seconds: 2), Bet(Ben, gate: 1, 50_000, seconds: 2), Bet(Ben, gate: 5, 10_000, seconds: 2));

        Assert.Empty(pace.Turn(Sight(1, Open(), plan)).Lines);
        Assert.Empty(pace.Turn(Sight(2, Open(), plan)).Lines);
        // Said half a second on: a thinking face (the page's 😲) of each, once.
        Assert.Equal([new BauCuaLiveGuestLine("Ann", "emo::13"), new BauCuaLiveGuestLine("Ben", "emo::13")], pace.Turn(Sight(3, Open(), plan)).Lines);
        Assert.Empty(pace.Turn(Sight(4, Open(), plan)).Lines);
    }

    [Fact]
    public void A_call_is_not_said_once_its_round_closed_nor_of_chips_put_down_a_while_ago()
    {
        var pace = new BauCuaLiveChatPace(new BauCuaLiveRules(), PerMinute, new Always());
        var plan = Plan(Bet(Ann, gate: 3, 10_000, seconds: 2), Bet(Ben, gate: 1, 10_000, seconds: 8));

        Assert.Empty(pace.Turn(Sight(2, Open(), plan)).Lines);
        Assert.Empty(pace.Turn(Sight(3, Open() with { Status = LiveBetRoundStatus.Closed }, plan)).Lines);

        // A page opens here with chips down for seconds: not called.
        var late = new BauCuaLiveChatPace(new BauCuaLiveRules(), PerMinute, new Always());
        Assert.Empty(late.Turn(Sight(12, Open(), plan)).Lines);
        Assert.Empty(late.Turn(Sight(13, Open(), plan)).Lines);
    }

    [Fact]
    public void A_guest_reacts_to_a_result_it_saw_come_by_what_the_rules_pay_it()
    {
        var plan = Plan(Bet(Ann, gate: 3, 10_000, seconds: 20), Bet(Ben, gate: 1, 10_000, seconds: 20), Bet(Ben, gate: 2, 10_000, seconds: 20));
        var pace = new BauCuaLiveChatPace(new BauCuaLiveRules(), PerMinute, new Always());

        // Chips of seconds ago when the page came: no call. The Dealer shows two chickens and a crab: Ann won (😍), Ben lost (😓).
        Assert.Empty(pace.Turn(Sight(40, Open() with { Status = LiveBetRoundStatus.Closed }, plan, Dealer(result: null))).Lines);
        Assert.Empty(pace.Turn(Sight(45, Open() with { Status = LiveBetRoundStatus.Closed }, plan, Dealer("chicken-chicken-crab"))).Lines);
        Assert.Equal(
            [new BauCuaLiveGuestLine("Ann", "emo::7"), new BauCuaLiveGuestLine("Ben", "emo::2")],
            pace.Turn(Sight(46, Open() with { Status = LiveBetRoundStatus.Settled }, plan, Dealer("chicken-chicken-crab"))).Lines);
        Assert.Empty(pace.Turn(Sight(50, Open() with { Status = LiveBetRoundStatus.Settled }, plan, Dealer("chicken-chicken-crab"))).Lines);

        // A result that was out before the page came is not reacted to.
        var late = new BauCuaLiveChatPace(new BauCuaLiveRules(), PerMinute, new Always());
        Assert.Empty(late.Turn(Sight(45, Open() with { Status = LiveBetRoundStatus.Settled }, plan, Dealer("chicken-chicken-crab"))).Lines);
        Assert.Empty(late.Turn(Sight(50, Open() with { Status = LiveBetRoundStatus.Settled }, plan, Dealer("chicken-chicken-crab"))).Lines);
    }

    [Fact]
    public void Nobody_talks_to_a_host_with_no_page_open_and_an_idle_line_waits_a_while()
    {
        var pace = new BauCuaLiveChatPace(new BauCuaLiveRules(), PerMinute, new Always());
        var plan = Plan(Bet(Ann, gate: 3, 10_000, seconds: 2));
        Assert.Empty(pace.Turn(Sight(2, Open(), plan)).Lines);
        Assert.Empty(pace.Turn(Sight(3, Open(), plan, watched: false)).Lines);
        Assert.Empty(pace.Turn(Sight(4, Open(), plan)).Lines);

        // Idle: two minutes after the page is watched again, a guest at the table — now and then to the dealer (the Always draw picks that).
        Assert.Empty(pace.Turn(Sight(4 + 119, Open(), plan)).Lines);
        Assert.Equal([new BauCuaLiveGuestLine("Ann", "dealer lắc đẹp đi")], pace.Turn(Sight(4 + 120, Open(), plan)).Lines);
    }

    [Fact]
    public void Over_hours_the_room_hears_a_lively_but_bounded_chat_with_the_odd_tip()
    {
        var rules = new BauCuaLiveRules();
        var guests = Enumerable.Range(1, 60).Select(i => new BauCuaBot(10_000 + i, $"khach{i}")).ToList();
        var pace = new BauCuaLiveChatPace(rules, PerMinute, new Random(77784));
        var lines = new List<BauCuaLiveGuestLine>();
        var tips = new List<BauCuaLiveGuestTip>();
        const int Hours = 3;
        for (var second = 0; second < Hours * 3600; second++)
        {
            // A Dealer round every 55 s: betting 47 s (ours closes before the Dealer's), the result at 52 s.
            var session = 1_000 + (second / 55);
            var into = second % 55;
            var round = new LiveBetRoundRecord(
                session, BauCuaLiveRules.Id, session, into < 47 ? LiveBetRoundStatus.Open : into < 53 ? LiveBetRoundStatus.Closed : LiveBetRoundStatus.Settled,
                Opens.AddSeconds(second - into), Opens.AddSeconds(second - into + 47), Opens.AddSeconds(second - into + 50), null, null, null, null, null);
            var plan = BauCuaLiveVirtualPlan.ForRound(session, TimeSpan.FromSeconds(47), guests);
            var dice = new Random(session);
            var result = into >= 52 ? string.Join('-', Enumerable.Range(0, 3).Select(_ => BauCuaLiveAnimals.WireNames[dice.Next(6)])) : null;
            var dealer = new LiveDealerRound(session, result is not null, round.DealerClosesAt, "Dealer", result, null, round.OpensAt);
            var turn = pace.Turn(new BauCuaLiveChatSight(Opens.AddSeconds(second), true, DayPart.Evening, Table(round, dealer), plan, guests, guests, []));
            lines.AddRange(turn.Lines);
            tips.AddRange(turn.Tips);
        }

        Assert.InRange(lines.Count, 12 * Hours, (pace.LinesPerMinute * 60 * Hours) + BauCuaLiveChatPace.MostBurst);
        Assert.All(lines, line => Assert.True(line.Text.StartsWith("emo::", StringComparison.Ordinal) || BauCuaLiveChatComposer.Fits(line.Text), line.Text));
        Assert.All(lines, line => Assert.Contains(line.Name, guests.Select(guest => guest.DisplayName)));
        Assert.True(lines.Select(line => line.Name).Distinct().Count() > 10);

        // The odd virtual tip, each a small gift from a guest at the table.
        Assert.NotEmpty(tips);
        Assert.All(tips, tip => Assert.Contains(tip.Amount, BauCuaLiveChatComposer.SmallTips));
        Assert.All(tips, tip => Assert.Contains(tip.Name, guests.Select(guest => guest.DisplayName)));
    }

    private static JsonObject Tip(string amount) =>
        JsonNode.Parse($$"""{"amount":{{amount}},"code":201,"roomId":"bau_cua_77784","tableId":"77784","gameId":"bc_77784"}""")!.AsObject();

    private static BauCuaLiveGuestBet Bet(BauCuaBot guest, short gate, long amount, int seconds) => new(guest.PlayerId, gate, amount, TimeSpan.FromSeconds(seconds));

    private static BauCuaLiveVirtualRound Plan(params BauCuaLiveGuestBet[] bets) => new(861_818, TimeSpan.FromSeconds(47), bets);

    private static LiveBetRoundRecord Open() =>
        new(7, BauCuaLiveRules.Id, 861_818, LiveBetRoundStatus.Open, Opens, Opens.AddSeconds(47), Opens.AddSeconds(50), null, null, null, null, null);

    private static LiveDealerRound Dealer(string? result) => new(861_818, result is not null, Opens.AddSeconds(50), "Dealer", result, null, Opens);

    private static BauCuaLiveChatSight Sight(int seconds, LiveBetRoundRecord round, BauCuaLiveVirtualRound plan, LiveDealerRound? dealer = null, bool watched = true, IReadOnlyList<string>? recent = null, DayPart part = DayPart.Evening) =>
        new(Opens.AddSeconds(seconds), watched, part, Table(round, dealer ?? Dealer(result: null)), plan, [Ann, Ben], [Ann, Ben], recent ?? []);

    private static LiveTableRead Table(LiveBetRoundRecord round, LiveDealerRound dealer) =>
        new(BauCuaLiveRules.Id, dealer, round, new Dictionary<short, long>(), 0, new Dictionary<short, int>());

    /// <summary>A random source whose every draw is its least: every chance hits, every share picks its first, every delay its shortest.</summary>
    private sealed class Always : Random
    {
        public override int Next(int maxValue) => 0;

        public override int Next(int minValue, int maxValue) => minValue;

        public override double NextDouble() => 0;
    }
}
