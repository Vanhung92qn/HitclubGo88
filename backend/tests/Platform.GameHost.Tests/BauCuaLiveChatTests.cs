using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Games.BauCua.Live;
using Microsoft.Extensions.Configuration;
using Platform.GameHost.Games.BauCua.Live;
using Platform.GameHost.Games.Live.Chat;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Tests;

/// <summary>
/// Bầu Cua Live's tip and chat, pure (docs/THIET-KE-BAU-CUA-LIVE.md §4.3–§4.4): a tip is one of the page's twelve gifts and nothing else; the
/// ranking is told as the page reads it; every guest line is one the page shows (no word over 8, no more than its box, the page's
/// emotions); the guests call the animal they just put chips on and only while the round takes bets, read a genuinely hot board, talk to the
/// dealer as "em"/"chị" — by her own name when the table shows one, never the word "dealer" —, idle words that fit the hour, never answer one
/// another, tip the dealer often — mostly the smallest gift, a quarter of the turns a burst of one small gift — under the tips' own ceiling,
/// react to a result they saw come, talk turn after turn whether or not a page is open here, and never say more than the room's ceiling.
/// </summary>
public sealed class BauCuaLiveChatTests
{
    private const int PerMinute = 4;
    private const int TipEvery = BauCuaLiveBotOptions.DefaultTipEverySeconds;
    private const int TipsPerMinute = BauCuaLiveBotOptions.DefaultTipsPerMinute;
    private static readonly long[] Gifts = [1_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000, 5_000_000, 10_000_000, 20_000_000];
    private static readonly string[] NotGifts = ["3000", "0", "-1000", "1000.5", "\"1000\"", "25000000", "null"];
    private static readonly string[] Animals = ["nai", "bầu", "gà", "cá", "cua", "tôm"];
    private static readonly string[] AnimalWords = ["Nai", "Bầu", "Gà", "Cá", "Cua", "Tôm"];
    private static readonly string?[] DealerNames = [null, "", "Dealer 05", "Linh", "Ngọc Anh", "Dealer Thảo"];
    private static readonly string?[] GenericDealerNames = [null, "", "   ", "Dealer", "Dealer 05", "DEALER", "dealer07", "D05", "Bàn-3", "Siêutênquádài", "Dealers"];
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
    public void Every_dealer_board_and_live_slang_line_fits_the_page_and_none_says_dealer_or_tags_a_name()
    {
        var random = new Random(77784);
        var seen = 0;
        for (var i = 0; i < 4_000; i++)
        {
            foreach (var line in new[]
            {
                BauCuaLiveChatComposer.Dealer(DealerNames[i % DealerNames.Length], random),
                BauCuaLiveChatComposer.BoardRead("Cua", random),
                BauCuaLiveChatComposer.Won(true, random),
                BauCuaLiveChatComposer.Lost(true, random),
                BauCuaLiveChatComposer.Idle(DayPart.Evening, true, random),
            })
            {
                Assert.NotNull(line);
                Assert.True(BauCuaLiveChatComposer.Fits(line!), line);
                Assert.DoesNotContain("Lộc Thú", line!, StringComparison.OrdinalIgnoreCase);
                // The owner, 2026-11-16: never the word "dealer", never an "@name" — people here do not chat that way.
                Assert.DoesNotContain("dealer", line!, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("@", line!, StringComparison.Ordinal);
                seen++;
            }

            foreach (var line in new[] { BauCuaLiveChatComposer.Call((short)(i % 6 + 1), i % 2 == 0, random), BauCuaLiveChatComposer.Idle(DayPart.Noon, false, random) })
            {
                Assert.True(line is null || (!line.Contains("dealer", StringComparison.OrdinalIgnoreCase) && !line.Contains('@', StringComparison.Ordinal)), line);
            }
        }

        // The check saw the lines it speaks of.
        Assert.Equal(20_000, seen);
        Assert.All(BauCuaLiveChatComposer.SmallTips, amount => Assert.Contains(amount, Gifts));
    }

    [Fact]
    public void A_dealer_line_calls_her_em_or_chi_by_her_own_name_and_a_generic_name_is_no_name()
    {
        var random = new Random(16);

        // Her own name: every line names her, as "em" mostly and "chị" now and then; an animal, when a line names one, is the page's.
        var em = 0;
        var chi = 0;
        for (var i = 0; i < 4_000; i++)
        {
            var line = BauCuaLiveChatComposer.Dealer("Linh", random)!;
            var words = line.Split(' ');
            Assert.Contains("Linh", words);
            Assert.True(words.Contains("em") || words.Contains("chị"), line);
            Assert.DoesNotContain("{", line, StringComparison.Ordinal);
            Assert.All(words.Where(word => AnimalWords.Contains(word, StringComparer.OrdinalIgnoreCase)), word => Assert.Contains(word, AnimalWords));
            em += words.Contains("em") ? 1 : 0;
            chi += words.Contains("chị") ? 1 : 0;
        }

        Assert.True(em > chi && chi > 0, $"em {em}, chị {chi}");

        // No name of her own: "em" or "chị" alone, and nothing of the table's generic name said.
        foreach (var generic in GenericDealerNames)
        {
            Assert.Null(BauCuaLiveChatComposer.PersonNameOf(generic));
            for (var i = 0; i < 300; i++)
            {
                var line = BauCuaLiveChatComposer.Dealer(generic, random)!;
                var words = line.Split(' ');
                Assert.True(words.Contains("em") || words.Contains("chị"), line);
                Assert.DoesNotContain("{", line, StringComparison.Ordinal);
                foreach (var part in (generic ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    Assert.DoesNotContain(part, words, StringComparer.OrdinalIgnoreCase);
                }
            }
        }

        // A person's name, the word "dealer" dropped, a decomposed letter kept: what the lines call her.
        Assert.Equal("Linh", BauCuaLiveChatComposer.PersonNameOf("Linh"));
        Assert.Equal("Ngọc Anh", BauCuaLiveChatComposer.PersonNameOf("  Ngọc  Anh "));
        Assert.Equal("Thảo", BauCuaLiveChatComposer.PersonNameOf("Dealer Thảo"));
        Assert.Equal("Thảo", BauCuaLiveChatComposer.PersonNameOf("DEALER Thảo"));
        Assert.Equal("Thảo".Normalize(NormalizationForm.FormD), BauCuaLiveChatComposer.PersonNameOf("Thảo".Normalize(NormalizationForm.FormD)));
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
        var pace = Pace(new Always());
        Assert.Empty(pace.Turn(Sight(1, Open(), plan, recent: hot)).Lines);
        Assert.Equal([new BauCuaLiveGuestLine("Ann", "Cua về nhiều ghê")], pace.Turn(Sight(2, Open(), plan, recent: hot)).Lines);

        // A balanced board: no animal is hot, nothing read.
        var cool = Pace(new Always());
        Assert.Empty(cool.Turn(Sight(1, Open(), plan, recent: balanced)).Lines);
        Assert.Empty(cool.Turn(Sight(2, Open(), plan, recent: balanced)).Lines);
    }

    [Fact]
    public void No_guest_answers_another()
    {
        string[] hot = [.. Enumerable.Repeat("crab-crab-crab", 6)];
        var plan = Plan();
        var pace = Pace(new Always());

        // Ann reads the board. Nobody answers her (the owner, 2026-11-16: people here do not chat that way) — before, Ben's "chuẩn" came five
        // seconds on: in the minute after, every chance hitting, the room says its idle lines alone — one every 10 s from the page's first
        // turn, the Always draw's (Ann to the dealer, "em" alone for the table's generic name) —, never a word on her read.
        Assert.Empty(pace.Turn(Sight(1, Open(), plan, recent: hot)).Lines);
        Assert.Equal([new BauCuaLiveGuestLine("Ann", "Cua về nhiều ghê")], pace.Turn(Sight(2, Open(), plan, recent: hot)).Lines);
        var after = new List<(int Second, BauCuaLiveGuestLine Line)>();
        for (var second = 3; second <= 60; second++)
        {
            after.AddRange(pace.Turn(Sight(second, Open(), plan, recent: hot)).Lines.Select(line => (second, line)));
        }

        var idle = new BauCuaLiveGuestLine("Ann", "em ơi lắc đẹp đi");
        Assert.Equal([(11, idle), (21, idle), (31, idle), (41, idle), (51, idle)], after);
    }

    [Fact]
    public void A_guest_tips_the_dealer_every_12_to_18_seconds_and_a_burst_is_one_small_gift_tapped_again()
    {
        // The Always draw: the first tip turn the least wait on (12 s), a burst (every chance hits) of the fewest (2) of the smallest gift,
        // half a second apart — told on the whole seconds 13 and 14; the next turn 12 s after the burst's last tip.
        var pace = Pace(new Always());
        var plan = Plan();
        for (var second = 1; second < 13; second++)
        {
            Assert.Empty(pace.Turn(Sight(second, Open(), plan)).Tips);
        }

        Assert.Equal([new BauCuaLiveGuestTip("Ann", 1_000)], pace.Turn(Sight(13, Open(), plan)).Tips);
        Assert.Equal([new BauCuaLiveGuestTip("Ann", 1_000)], pace.Turn(Sight(14, Open(), plan)).Tips);
        for (var second = 15; second < 26; second++)
        {
            Assert.Empty(pace.Turn(Sight(second, Open(), plan)).Tips);
        }

        Assert.Equal([new BauCuaLiveGuestTip("Ann", 1_000)], pace.Turn(Sight(26, Open(), plan)).Tips);
    }

    [Fact]
    public void A_tip_is_mostly_the_smallest_gift_and_over_10K_is_rare()
    {
        var random = new Random(41);
        const int Draws = 200_000;
        var counts = new Dictionary<long, int>();
        for (var i = 0; i < Draws; i++)
        {
            var tip = BauCuaLiveChatComposer.Tip(random);
            counts[tip] = counts.GetValueOrDefault(tip) + 1;
        }

        // The owner, 2026-11-16: 1K about 60 %, 5K 28 %, 10K 10 %, over 10K rare — every one a gift of the page's.
        Assert.All(counts.Keys, amount => Assert.Contains(amount, Gifts));
        Assert.InRange(counts[1_000] / (double)Draws, 0.585, 0.615);
        Assert.InRange(counts[5_000] / (double)Draws, 0.265, 0.295);
        Assert.InRange(counts[10_000] / (double)Draws, 0.09, 0.11);
        Assert.InRange(counts.Where(count => count.Key > 10_000).Sum(count => count.Value) / (double)Draws, 0.01, 0.03);
        Assert.Equal(1_000, BauCuaLiveChatComposer.TipShares.Sum(share => share.PerMille));

        // A burst's gift: the smallest mostly, else 5K.
        var burst = Enumerable.Range(0, 20_000).Select(_ => BauCuaLiveChatComposer.BurstTip(random)).ToList();
        Assert.All(burst, amount => Assert.Contains(amount, BauCuaLiveChatComposer.BurstTips));
        Assert.InRange(burst.Count(amount => amount == 1_000) / 20_000.0, 0.77, 0.83);
    }

    [Fact]
    public void Over_hours_tips_come_every_12_to_18_seconds_a_quarter_a_burst_of_one_small_gift_beyond_the_lines_ceiling()
    {
        var guests = Enumerable.Range(1, 60).Select(i => new BauCuaBot(10_000 + i, $"khach{i}")).ToList();
        var pace = Pace(new Random(323));
        var told = new List<(int Second, BauCuaLiveGuestTip Tip)>();
        const int Hours = 3;
        for (var second = 0; second < Hours * 3600; second++)
        {
            var turn = pace.Turn(new BauCuaLiveChatSight(Opens.AddSeconds(second), DayPart.Evening, null, null, [], guests, []));
            told.AddRange(turn.Tips.Select(tip => (second, tip)));
        }

        // A turn's tips are a moment apart (≤ 2 s, told on the next whole second; a tip the ceiling held back leaves a hole of a few); turns
        // are ≥ 12 s apart, the next waiting from a burst's last tip.
        var turns = new List<List<(int Second, BauCuaLiveGuestTip Tip)>>();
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
            Assert.InRange(turn.Count, 1, BauCuaLiveChatPace.TipBurstMost);
            Assert.Contains(turn[0].Tip.Amount, turn.Count > 1 ? BauCuaLiveChatComposer.BurstTips : BauCuaLiveChatComposer.SmallTips);
            Assert.Contains(turn[0].Tip.Name, guests.Select(guest => guest.DisplayName));
        });

        var bursts = turns.Count(turn => turn.Count > 1);
        Assert.InRange(bursts / (double)turns.Count, 0.18, 0.32);
        // A burst reaches its cap (owner 2026-11-17: tip bursts are 2–3); tips still come beyond the lines' budget, under their own ceiling.
        Assert.Contains(turns, turn => turn.Count >= BauCuaLiveChatPace.TipBurstMost);
        var starts = turns.Select(turn => turn[0].Second).ToList();
        Assert.InRange(starts.Zip(starts.Skip(1), (first, next) => next - first).Average(), 13, 19);
        Assert.InRange(told.Count / (double)Hours, 300, 600);
        Assert.True(turns.Select(turn => turn[0].Tip.Name).Distinct().Count() > 20);

        // The tips' own ceiling: never more in a minute than it lets through.
        Assert.InRange(MostInAMinute(told.Select(tip => tip.Second).ToList()), 1, TipsPerMinute + BauCuaLiveChatPace.TipBurstMost);
    }

    [Fact]
    public void The_tips_ceiling_holds_however_often_the_turns_come()
    {
        var guests = Enumerable.Range(1, 10).Select(i => new BauCuaBot(20_000 + i, $"khach{i}")).ToList();
        var pace = Pace(new Random(7), tipEvery: 1, tipsPerMinute: 6);
        var told = new List<int>();
        for (var second = 0; second < 3600; second++)
        {
            told.AddRange(pace.Turn(new BauCuaLiveChatSight(Opens.AddSeconds(second), DayPart.Evening, null, null, [], guests, [])).Tips.Select(_ => second));
        }

        // A turn every 1–1.5 s would tell thousands an hour; the ceiling holds them to 6 a minute, its burst of 8 at once — and is what binds.
        Assert.InRange(told.Count, 300, (6 * 60) + BauCuaLiveChatPace.TipBurstMost);
        Assert.InRange(MostInAMinute(told), 1, 6 + BauCuaLiveChatPace.TipBurstMost);
    }

    [Fact]
    public void The_cadence_is_clamped_to_a_sane_range_and_read_from_configuration()
    {
        Assert.Equal(1, Pace(new Always(), perMinute: 0).LinesPerMinute);
        Assert.Equal(60, Pace(new Always(), perMinute: 999).LinesPerMinute);
        Assert.Equal(PerMinute, Pace(new Always()).LinesPerMinute);
        Assert.Equal(TimeSpan.FromSeconds(1), Pace(new Always(), tipEvery: 0).TipEvery);
        Assert.Equal(TimeSpan.FromHours(1), Pace(new Always(), tipEvery: 99_999).TipEvery);
        Assert.Equal(TimeSpan.FromSeconds(12), Pace(new Always()).TipEvery);
        Assert.Equal(1, Pace(new Always(), tipsPerMinute: 0).TipsPerMinute);
        Assert.Equal(120, Pace(new Always(), tipsPerMinute: 999).TipsPerMinute);
        Assert.Equal((20, 12, 24), (BauCuaLiveBotOptions.DefaultChatPerMinute, BauCuaLiveBotOptions.DefaultTipEverySeconds, BauCuaLiveBotOptions.DefaultTipsPerMinute));

        var tuned = BauCuaLiveBotOptions.From(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [BauCuaLiveBotOptions.ChatPerMinuteKey] = "6",
            [BauCuaLiveBotOptions.TipEverySecondsKey] = "20",
            [BauCuaLiveBotOptions.TipsPerMinuteKey] = "30",
        }).Build());
        Assert.Equal((6, 20, 30), (tuned.ChatPerMinute, tuned.TipEverySeconds, tuned.TipsPerMinute));
        var untouched = BauCuaLiveBotOptions.From(new ConfigurationBuilder().Build());
        Assert.Equal((20, 12, 24), (untouched.ChatPerMinute, untouched.TipEverySeconds, untouched.TipsPerMinute));
    }

    [Fact]
    public void A_guest_calls_the_chips_it_just_put_down_while_the_round_takes_bets()
    {
        var pace = Pace(new Always());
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
        var pace = Pace(new Always());
        var plan = Plan(Bet(Ann, gate: 3, 10_000, seconds: 2), Bet(Ben, gate: 1, 10_000, seconds: 8));

        Assert.Empty(pace.Turn(Sight(2, Open(), plan)).Lines);
        Assert.Empty(pace.Turn(Sight(3, Open() with { Status = LiveBetRoundStatus.Closed }, plan)).Lines);

        // A page opens here with chips down for seconds: not called.
        var late = Pace(new Always());
        Assert.Empty(late.Turn(Sight(12, Open(), plan)).Lines);
        Assert.Empty(late.Turn(Sight(13, Open(), plan)).Lines);
    }

    [Fact]
    public void A_guest_reacts_to_a_result_it_saw_come_by_what_the_rules_pay_it()
    {
        var plan = Plan(Bet(Ann, gate: 3, 10_000, seconds: 20), Bet(Ben, gate: 1, 10_000, seconds: 20), Bet(Ben, gate: 2, 10_000, seconds: 20));
        var pace = Pace(new Always());

        // Chips of seconds ago when the page came: no call. The Dealer shows two chickens and a crab: Ann won (😍), Ben lost (😓) — once,
        // nothing more before the first idle line (10 s after the page's first turn, second 50).
        Assert.Empty(pace.Turn(Sight(40, Open() with { Status = LiveBetRoundStatus.Closed }, plan, Dealer(result: null))).Lines);
        Assert.Empty(pace.Turn(Sight(45, Open() with { Status = LiveBetRoundStatus.Closed }, plan, Dealer("chicken-chicken-crab"))).Lines);
        Assert.Equal(
            [new BauCuaLiveGuestLine("Ann", "emo::7"), new BauCuaLiveGuestLine("Ben", "emo::2")],
            pace.Turn(Sight(46, Open() with { Status = LiveBetRoundStatus.Settled }, plan, Dealer("chicken-chicken-crab"))).Lines);
        Assert.Empty(pace.Turn(Sight(49, Open() with { Status = LiveBetRoundStatus.Settled }, plan, Dealer("chicken-chicken-crab"))).Lines);

        // A result that was out before the page came is not reacted to.
        var late = Pace(new Always());
        Assert.Empty(late.Turn(Sight(45, Open() with { Status = LiveBetRoundStatus.Settled }, plan, Dealer("chicken-chicken-crab"))).Lines);
        Assert.Empty(late.Turn(Sight(50, Open() with { Status = LiveBetRoundStatus.Settled }, plan, Dealer("chicken-chicken-crab"))).Lines);
    }

    [Fact]
    public void The_guests_talk_turn_after_turn_whether_or_not_a_page_is_open()
    {
        // Owner 2026-11-17: the chat runs 24/7 — the pace has no "page open" gate (the gamehost's chatter always ticks, and a page opening
        // replays the room's recent lines). A guest at the table speaks an idle line every 10 s, turn after turn from the page's first turn
        // (the Always draw: Ann to the dealer, "em" alone for the table's generic name).
        var pace = Pace(new Always());
        var plan = Plan();
        var idle = new BauCuaLiveGuestLine("Ann", "em ơi lắc đẹp đi");
        var said = new List<(int Second, BauCuaLiveGuestLine Line)>();
        for (var second = 1; second <= 41; second++)
        {
            said.AddRange(pace.Turn(Sight(second, Open(), plan)).Lines.Select(line => (second, line)));
        }

        Assert.Equal([(11, idle), (21, idle), (31, idle), (41, idle)], said);
    }

    [Fact]
    public void The_idle_dealer_line_calls_the_dealer_the_table_shows_by_her_own_name()
    {
        var plan = Plan();

        var named = Pace(new Always());
        Assert.Empty(named.Turn(Sight(4, Open(), plan, Dealer(result: null, name: "Linh"))).Lines);
        Assert.Equal([new BauCuaLiveGuestLine("Ann", "em Linh xinh quá")], named.Turn(Sight(4 + 10, Open(), plan, Dealer(result: null, name: "Linh"))).Lines);

        // A generic name, or none: "em" alone.
        foreach (var generic in new string?[] { "Dealer 05", null })
        {
            var plain = Pace(new Always());
            Assert.Empty(plain.Turn(Sight(4, Open(), plan, Dealer(result: null, name: generic))).Lines);
            Assert.Equal([new BauCuaLiveGuestLine("Ann", "em ơi lắc đẹp đi")], plain.Turn(Sight(4 + 10, Open(), plan, Dealer(result: null, name: generic))).Lines);
        }
    }

    [Fact]
    public void Over_hours_the_room_hears_a_lively_but_bounded_chat_and_the_guests_tip_often()
    {
        var rules = new BauCuaLiveRules();
        var guests = Enumerable.Range(1, 60).Select(i => new BauCuaBot(10_000 + i, $"khach{i}")).ToList();
        var pace = Pace(new Random(77784));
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
            var dealer = new LiveDealerRound(session, result is not null, round.DealerClosesAt, "Linh", result, null, round.OpensAt);
            var turn = pace.Turn(new BauCuaLiveChatSight(Opens.AddSeconds(second), DayPart.Evening, Table(round, dealer), plan, guests, guests, []));
            lines.AddRange(turn.Lines);
            tips.AddRange(turn.Tips);
        }

        Assert.InRange(lines.Count, 12 * Hours, (pace.LinesPerMinute * 60 * Hours) + BauCuaLiveChatPace.MostBurst);
        Assert.All(lines, line => Assert.True(line.Text.StartsWith("emo::", StringComparison.Ordinal) || BauCuaLiveChatComposer.Fits(line.Text), line.Text));
        Assert.All(lines, line => Assert.DoesNotContain("dealer", line.Text, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(lines, line => line.Text.Split(' ').Contains("Linh"));
        Assert.All(lines, line => Assert.Contains(line.Name, guests.Select(guest => guest.DisplayName)));
        Assert.True(lines.Select(line => line.Name).Distinct().Count() > 10);

        // The guests tip often — each a gift of the page's from a guest at the table — and the tips never eat into the lines' ceiling.
        Assert.InRange(tips.Count / (double)Hours, 300, 600);
        Assert.All(tips, tip => Assert.Contains(tip.Amount, BauCuaLiveChatComposer.SmallTips));
        Assert.All(tips, tip => Assert.Contains(tip.Name, guests.Select(guest => guest.DisplayName)));
    }

    [Theory]
    [InlineData(17, 4, 12)]
    [InlineData(60, 7, 20)]
    [InlineData(500, 16, 21)]
    public void The_room_talks_at_the_live_pages_density_and_never_past_its_ceiling(int guestCount, double least, double most)
    {
        // The owner's 7th note of 2026-11-17 ("chat ảo RẤT ít", every C5 page): the first pace said about a line a minute and never reached its
        // ceiling of 4. Half an hour of the Dealer's rounds (55 s each: 47 s of betting, the result at 52 s), a page open, the guests at the
        // table (17 at dawn; 60, the first size, and 500, the new one, at the evening's peak), the road the page shows (newest first): the lines
        // a minute on average, and no minute past the default ceiling and the burst. Seeded: 5.71, 9.75 and 18.11 lines a minute; the first
        // pace with the same table, 1.32, 2.68 and 8.04.
        var guests = Enumerable.Range(1, guestCount).Select(i => new BauCuaBot(30_000 + i, $"khach{i}")).ToList();
        var ceiling = BauCuaLiveBotOptions.DefaultChatPerMinute;
        var pace = Pace(new Random(guestCount), perMinute: ceiling);
        var recent = new List<string>();
        var lines = new List<int>();
        BauCuaLiveVirtualRound? plan = null;
        const int Minutes = 30;
        for (var second = 0; second < Minutes * 60; second++)
        {
            var session = 2_000 + (second / 55);
            var into = second % 55;
            var round = new LiveBetRoundRecord(
                session, BauCuaLiveRules.Id, session, into < 47 ? LiveBetRoundStatus.Open : into < 53 ? LiveBetRoundStatus.Closed : LiveBetRoundStatus.Settled,
                Opens.AddSeconds(second - into), Opens.AddSeconds(second - into + 47), Opens.AddSeconds(second - into + 50), null, null, null, null, null);
            if (plan?.SessionId != session)
            {
                plan = BauCuaLiveVirtualPlan.ForRound(session, TimeSpan.FromSeconds(47), guests);
            }

            var dice = new Random(session);
            var drawn = string.Join('-', Enumerable.Range(0, 3).Select(_ => BauCuaLiveAnimals.WireNames[dice.Next(6)]));
            var result = into >= 52 ? drawn : null;
            var dealer = new LiveDealerRound(session, result is not null, round.DealerClosesAt, "Linh", result, null, round.OpensAt);
            var turn = pace.Turn(new BauCuaLiveChatSight(Opens.AddSeconds(second), DayPart.Evening, Table(round, dealer), plan, guests, guests, [.. recent]));
            lines.AddRange(turn.Lines.Select(_ => second));
            if (into == 54)
            {
                recent.Insert(0, drawn);
            }
        }

        // The first two minutes warm the room up (the first idle line comes 10–20 s after a page opens).
        var counted = lines.Where(second => second >= 120).ToList();
        var perMinute = counted.Count / (double)(Minutes - 2);
        Assert.InRange(perMinute, least, most);
        Assert.InRange(MostInAMinute(counted), 1, ceiling + BauCuaLiveChatPace.MostBurst);
    }

    private static int MostInAMinute(List<int> seconds)
    {
        var most = 0;
        for (int first = 0, last = 0; last < seconds.Count; last++)
        {
            while (seconds[last] - seconds[first] >= 60)
            {
                first++;
            }

            most = Math.Max(most, last - first + 1);
        }

        return most;
    }

    private static BauCuaLiveChatPace Pace(Random random, int perMinute = PerMinute, int tipEvery = TipEvery, int tipsPerMinute = TipsPerMinute) =>
        new(new BauCuaLiveRules(), perMinute, tipEvery, tipsPerMinute, random);

    private static JsonObject Tip(string amount) =>
        JsonNode.Parse($$"""{"amount":{{amount}},"code":201,"roomId":"bau_cua_77784","tableId":"77784","gameId":"bc_77784"}""")!.AsObject();

    private static BauCuaLiveGuestBet Bet(BauCuaBot guest, short gate, long amount, int seconds) => new(guest.PlayerId, gate, amount, TimeSpan.FromSeconds(seconds));

    private static BauCuaLiveVirtualRound Plan(params BauCuaLiveGuestBet[] bets) => new(861_818, TimeSpan.FromSeconds(47), bets);

    private static LiveBetRoundRecord Open() =>
        new(7, BauCuaLiveRules.Id, 861_818, LiveBetRoundStatus.Open, Opens, Opens.AddSeconds(47), Opens.AddSeconds(50), null, null, null, null, null);

    private static LiveDealerRound Dealer(string? result, string? name = "Dealer") => new(861_818, result is not null, Opens.AddSeconds(50), name, result, null, Opens);

    private static BauCuaLiveChatSight Sight(int seconds, LiveBetRoundRecord round, BauCuaLiveVirtualRound plan, LiveDealerRound? dealer = null, IReadOnlyList<string>? recent = null, DayPart part = DayPart.Evening) =>
        new(Opens.AddSeconds(seconds), part, Table(round, dealer ?? Dealer(result: null)), plan, [Ann, Ben], [Ann, Ben], recent ?? []);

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
