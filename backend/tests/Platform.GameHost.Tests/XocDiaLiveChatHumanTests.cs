using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Time;
using Games.XocDia.Live;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.XocDia.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// Xóc Đĩa Live's human-like chat (the owner, 2026-11-16): a guest reads the real road (cầu) only when it runs, its small talk fits the Vietnam
/// hour through the shared clock (live-shared-1 <see cref="ILiveChatClock"/>, <see cref="DayPart"/>), it speaks to the dealer as "em"/"chị" (by
/// name only when the session's name is a person's; never the word "dealer", never an "@name" reply — round 3), it tips the dealer often — small
/// page gifts, often a spam burst of the same one, outside the chat budget — and strong slang rides a bot's persona; the chat never goes over its
/// ceiling. Pure, seeded.
/// </summary>
public sealed class XocDiaLiveChatHumanTests
{
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    // 09:00 in Vietnam (UTC+7) — a morning hour, so no night words.
    private static readonly DateTimeOffset MorningUtc = new(2026, 11, 16, 2, 0, 0, TimeSpan.Zero);

    // The gifts a bot tip may be (XocDiaLiveChatComposer.TipGifts — the page's own values, the small ones): never money.
    private static readonly HashSet<long> Gifts = [1_000, 5_000, 10_000, 50_000, 100_000];

    // The gifts a spam burst repeats: small only (1 000 preferred, 5 000 now and then).
    private static readonly HashSet<long> BurstGifts = [1_000, 5_000];

    // --- the road, read from the page's recent results (red count 0..4; even reds = Chẵn, odd = Lẻ) ---

    [Fact]
    public void The_road_reads_the_streak_the_jump_and_the_all_red_all_white_runs()
    {
        var chan = XocDiaLiveCau.From(["2", "0", "4", "2", "1"]);   // E,E,E,E,O → Chẵn streak 4
        Assert.Equal((XocDiaLiveGate.Even, 4, false), (chan.Side, chan.Streak, chan.Alternating));
        Assert.True(chan.HasFeature);

        var le = XocDiaLiveCau.From(["3", "1", "3", "2"]);          // O,O,O,E → Lẻ streak 3
        Assert.Equal((XocDiaLiveGate.Odd, 3), (le.Side, le.Streak));

        Assert.True(XocDiaLiveCau.From(["1", "2", "1", "2", "1"]).Alternating);   // O,E,O,E,O
        Assert.Equal(2, XocDiaLiveCau.From(["4", "4", "3"]).AllRedStreak);
        Assert.Equal(2, XocDiaLiveCau.From(["0", "0", "2"]).AllWhiteStreak);

        // A short or absent road is nothing to call out; a result it cannot read ends the road there.
        Assert.False(XocDiaLiveCau.From(["2", "1"]).HasFeature);    // Chẵn streak 1
        Assert.Equal(XocDiaLiveCau.None, XocDiaLiveCau.From([]));
        Assert.Equal(1, XocDiaLiveCau.From(["4", "x", "4"]).AllRedStreak);   // breaks at "x"
    }

    // --- the composer reads the road only when it runs ---

    [Fact]
    public void With_no_road_a_guest_never_claims_one()
    {
        var random = new Random(7);
        foreach (var part in Enum.GetValues<DayPart>())
        {
            for (var i = 0; i < 3_000; i++)
            {
                var line = XocDiaLiveChatComposer.Idle(part, XocDiaLiveCau.None, i % 2 == 0, random).ToLowerInvariant();
                foreach (var claim in new[] { "bệt", "1-1", "nhảy", "đảo đều", "miết", "mấy ván liền", "quá trời" })
                {
                    Assert.DoesNotContain(claim, line);
                }
            }
        }
    }

    [Fact]
    public void A_running_side_reads_its_own_side_never_the_other_as_a_streak()
    {
        var random = new Random(9);
        var cau = new XocDiaLiveCau(XocDiaLiveGate.Even, 5, false, 0, 0);
        var sawChan = false;
        for (var i = 0; i < 5_000; i++)
        {
            var line = XocDiaLiveChatComposer.Idle(DayPart.Evening, cau, false, random).ToLowerInvariant();
            Assert.DoesNotContain("bệt lẻ", line);
            Assert.DoesNotContain("theo lẻ", line);
            sawChan |= line.Contains("bệt chẵn") || line.Contains("theo chẵn");
        }

        Assert.True(sawChan, "a long Chẵn run is sometimes read aloud");
    }

    // --- small talk fits the hour ---

    [Fact]
    public void Small_talk_fits_the_hour()
    {
        Banned(DayPart.Morning, ["khuya", "đêm dài", "tối nay", "tối rảnh", "2-3h sáng", "trưa", "chiều"]);
        Seen(DayPart.Morning, ["sáng", "cà phê"]);
        Banned(DayPart.Evening, ["khuya", "sáng sớm", "cà phê", "trưa", "chiều rảnh", "2-3h sáng"]);
        Seen(DayPart.Evening, ["tối"]);
        Seen(DayPart.LateNight, ["khuya"]);
        Seen(DayPart.Noon, ["trưa"]);
    }

    // --- strong slang rides the persona ---

    [Fact]
    public void Strong_slang_only_rides_a_slangy_persona()
    {
        var strong = new[] { "vl", "vãi", "vcl", "bú", "dcm", "clmm", "vợ ơi", "bu vào", "cmnr" };
        var random = new Random(13);
        for (var i = 0; i < 6_000; i++)
        {
            var line = XocDiaLiveChatComposer.Idle(DayPart.Evening, XocDiaLiveCau.None, slang: false, random).ToLowerInvariant();
            foreach (var s in strong)
            {
                Assert.DoesNotContain(s, line);
            }
        }

        var slangy = false;
        for (var i = 0; i < 6_000 && !slangy; i++)
        {
            var line = XocDiaLiveChatComposer.Idle(DayPart.Evening, XocDiaLiveCau.None, slang: true, random).ToLowerInvariant();
            slangy = strong.Any(line.Contains);
        }

        Assert.True(slangy, "a slangy persona sometimes swears");
    }

    // --- every line a player could type ---

    [Fact]
    public void Every_line_fits_the_box_and_carries_no_rich_text_bracket_no_dealer_word_no_at()
    {
        var random = new Random(17);
        var running = new XocDiaLiveCau(XocDiaLiveGate.Odd, 4, true, 3, 0);
        for (var i = 0; i < 3_000; i++)
        {
            var slang = i % 2 == 0;
            Check(XocDiaLiveChatComposer.Lost(slang, random));
            foreach (var gate in Enum.GetValues<XocDiaLiveGate>())
            {
                Check(XocDiaLiveChatComposer.Call(gate, random));
                Check(XocDiaLiveChatComposer.Won(gate, slang, random));
            }

            foreach (var part in Enum.GetValues<DayPart>())
            {
                Check(XocDiaLiveChatComposer.Idle(part, XocDiaLiveCau.None, slang, random));
                Check(XocDiaLiveChatComposer.Idle(part, running, slang, random));
                Check(XocDiaLiveChatComposer.Idle(part, XocDiaLiveCau.None, slang, random, "Dealer 05"));
                Check(XocDiaLiveChatComposer.Idle(part, running, slang, random, "Hương"));
            }
        }
    }

    // --- the dealer gets tipped often, small gifts mostly, never money (the owner, 2026-11-16) ---

    [Fact]
    public void A_single_tip_leans_hard_on_the_smallest_gift()
    {
        var random = new Random(31);
        var counts = new Dictionary<long, int>();
        const int draws = 50_000;
        for (var i = 0; i < draws; i++)
        {
            var gift = XocDiaLiveChatComposer.TipGift(random);
            Assert.Contains(gift, Gifts);
            counts[gift] = counts.GetValueOrDefault(gift) + 1;
        }

        double Share(long gift) => 100.0 * counts.GetValueOrDefault(gift) / draws;

        // 1 000 ~60 %, 5 000 ~28 %, 10 000 ~10 %, above 10 000 rare.
        Assert.InRange(Share(1_000), 56, 64);
        Assert.InRange(Share(5_000), 24, 32);
        Assert.InRange(Share(10_000), 8, 12);
        Assert.InRange(Share(50_000) + Share(100_000), 0.5, 4);
    }

    [Fact]
    public void A_guest_tips_the_dealer_often_as_a_tipline_never_a_chat()
    {
        var time = new FakeTimeProvider(MorningUtc);
        var chatter = Chatter(time, perMinute: 600);
        var guests = Guests(200);

        var tips = 0;
        var chats = 0;
        for (var i = 0; i < 600; i++)   // 20 virtual minutes
        {
            foreach (var line in chatter.Look(null, TimeSpan.Zero, guests, XocDiaLiveCau.None))
            {
                if (line.TipAmount > 0)
                {
                    tips++;
                    Assert.Equal(string.Empty, line.Text);   // a tip carries no text — it renders as a TIP line, not a chat line
                    Assert.Contains(line.TipAmount, Gifts);
                    Assert.Contains(guests, guest => guest.DisplayName == line.DisplayName);
                }
                else
                {
                    chats++;
                }
            }

            time.Advance(TimeSpan.FromSeconds(2));
        }

        // A tip event every 12–18 s (XocDiaLiveBotOptions.DefaultTipEverySeconds 15), bursts of 2–3 on top (owner 2026-11-17: the smaller burst cut tips to
        // ~102 here, from ~190): still far more than round 2's ~64 at 30 s, let alone the first ~9 at 90–180 s.
        Assert.InRange(tips, 90, 400);
        Assert.True(chats > 0, "the table still talks beside the tips");
    }

    [Fact]
    public void Tips_burst_as_a_run_of_the_same_small_gift_outside_the_chat_budget()
    {
        var time = new FakeTimeProvider(MorningUtc);
        var chatter = Chatter(time, perMinute: 1);   // the chat starved: one line a minute
        var guests = Guests(50);

        var tips = new List<(int Second, string Name, long Amount)>();
        var chats = 0;
        const int seconds = 3_600;
        for (var second = 0; second < seconds; second++)
        {
            foreach (var line in chatter.Look(null, TimeSpan.Zero, guests, XocDiaLiveCau.None))
            {
                if (line.TipAmount > 0)
                {
                    tips.Add((second, line.DisplayName, line.TipAmount));
                }
                else
                {
                    chats++;
                }
            }

            time.Advance(TimeSpan.FromSeconds(1));
        }

        // The chat keeps to its ceiling (a minute's worth and the first token), the tips do not count against it.
        Assert.InRange(chats, 1, (seconds / 60) + 2);
        Assert.True(tips.Count > 2 * chats, $"tips ride their own schedule: {tips.Count} tips beside {chats} chat lines");

        // A burst: one guest, the same small gift, again within a few seconds (single tips are 12–18 s apart) — runs of two or three (owner 2026-11-17).
        var bursts = tips.Zip(tips.Skip(1))
            .Where(pair => pair.First.Name == pair.Second.Name && pair.First.Amount == pair.Second.Amount && pair.Second.Second - pair.First.Second <= 2)
            .ToList();
        Assert.NotEmpty(bursts);
        Assert.All(bursts, pair => Assert.Contains(pair.First.Amount, BurstGifts));
        var longest = 1;
        var run = 1;
        for (var i = 1; i < tips.Count; i++)
        {
            var same = tips[i].Name == tips[i - 1].Name && tips[i].Amount == tips[i - 1].Amount && tips[i].Second - tips[i - 1].Second <= 2;
            run = same ? run + 1 : 1;
            longest = Math.Max(longest, run);
        }

        Assert.True(longest >= XocDiaLiveBotChatter.TipBurstMost, $"a burst reaches {XocDiaLiveBotChatter.TipBurstMost} tips: longest {longest}");

        // Mostly 1 000 through it all.
        Assert.True(tips.Count(tip => tip.Amount == 1_000) > tips.Count / 2, "1 000 is most of the tips");
    }

    // --- the guests speak to the dealer as "em" / "chị", by the session's name only when it is a person's (round 3) ---

    [Fact]
    public void A_dealer_name_is_used_only_when_it_is_a_persons()
    {
        foreach (var person in new[] { "Hương", "Ahhri", "Mai Anh", " Lan " })
        {
            Assert.True(XocDiaLiveChatComposer.IsPersonName(person), person);
        }

        foreach (var generic in new string?[] { null, "", "  ", "Dealer", "dealer", "Dealer 05", "DEALER_07", "05", "A", "<b>Hương</b>", "Lan.2" })
        {
            Assert.False(XocDiaLiveChatComposer.IsPersonName(generic), generic ?? "null");
        }
    }

    [Fact]
    public void A_word_to_the_dealer_names_a_person_em_first_chi_for_variety()
    {
        var random = new Random(41);
        var em = 0;
        var chi = 0;
        for (var i = 0; i < 4_000; i++)
        {
            var line = XocDiaLiveChatComposer.Dealer("Hương", random);
            Assert.Contains("hương", line.ToLower(System.Globalization.CultureInfo.GetCultureInfo("vi-VN")));
            Check(line);
            var lower = line.ToLowerInvariant();
            em += lower.StartsWith("em ", StringComparison.Ordinal) ? 1 : 0;
            chi += lower.StartsWith("chị ", StringComparison.Ordinal) ? 1 : 0;
        }

        Assert.Equal(4_000, em + chi);   // only "em" / "chị", nothing else
        Assert.True(chi > 0, "\"chị\" for variety");
        Assert.True(em > chi, $"\"em\" first: {em} em beside {chi} chị");

        // A generic label, or no name: still "em" / "chị", never the label, never a hole.
        foreach (var none in new string?[] { null, "", "  ", "Dealer", "Dealer 05", "<b>Hương</b>" })
        {
            for (var i = 0; i < 500; i++)
            {
                var line = XocDiaLiveChatComposer.Dealer(none, random);
                var lower = line.ToLowerInvariant();
                Assert.True(lower.StartsWith("em ", StringComparison.Ordinal) || lower.StartsWith("chị ", StringComparison.Ordinal), line);
                Assert.DoesNotContain("{0}", line);
                Assert.DoesNotContain("05", line);
                Assert.DoesNotContain("hương", lower);
                Check(line);
            }
        }
    }

    [Fact]
    public void The_table_speaks_to_the_dealer_by_the_name_it_is_given_never_by_a_label()
    {
        Assert.True(Said("Ahhri").Count(line => line.Contains("ahhri", StringComparison.OrdinalIgnoreCase)) >= 3, "a person's name is said now and then");

        var labelled = Said("Dealer 05");
        Assert.NotEmpty(labelled);
        Assert.DoesNotContain(labelled, line => line.Contains("dealer", StringComparison.OrdinalIgnoreCase) || line.Contains("05", StringComparison.Ordinal));
        Assert.Contains(labelled, line => line.StartsWith("em ", StringComparison.OrdinalIgnoreCase) || line.StartsWith("chị ", StringComparison.OrdinalIgnoreCase));

        static List<string> Said(string dealerName)
        {
            var time = new FakeTimeProvider(MorningUtc);
            var chatter = Chatter(time, perMinute: 600);
            var guests = Guests(200);
            var lines = new List<string>();
            for (var i = 0; i < 600; i++)
            {
                lines.AddRange(chatter.Look(null, TimeSpan.Zero, guests, XocDiaLiveCau.None, dealerName).Where(line => line.TipAmount == 0).Select(line => line.Text));
                time.Advance(TimeSpan.FromSeconds(2));
            }

            return lines;
        }
    }

    // --- the day-part wiring: by morning no night words ---

    [Fact]
    public void By_morning_the_wired_clock_keeps_the_night_words_away()
    {
        var time = new FakeTimeProvider(MorningUtc);
        var chatter = Chatter(time, perMinute: 600);
        var guests = Guests(200);
        var lines = new List<string>();
        for (var i = 0; i < 400; i++)
        {
            foreach (var line in chatter.Look(null, TimeSpan.Zero, guests, XocDiaLiveCau.None))
            {
                if (line.TipAmount == 0)
                {
                    lines.Add(line.Text.ToLowerInvariant());
                }
            }

            time.Advance(TimeSpan.FromSeconds(3));
        }

        Assert.NotEmpty(lines);
        Assert.DoesNotContain(lines, line => line.Contains("khuya") || line.Contains("đêm dài") || line.Contains("tối nay") || line.Contains("2-3h sáng"));
        Assert.Contains(lines, line => line.Contains("sáng") || line.Contains("cà phê"));
    }

    private static void Banned(DayPart part, string[] banned)
    {
        var random = new Random(23);
        for (var i = 0; i < 4_000; i++)
        {
            var line = XocDiaLiveChatComposer.Idle(part, XocDiaLiveCau.None, false, random).ToLowerInvariant();
            foreach (var word in banned)
            {
                Assert.DoesNotContain(word, line);
            }
        }
    }

    private static void Seen(DayPart part, string[] wanted)
    {
        var random = new Random(29);
        var seen = false;
        for (var i = 0; i < 6_000 && !seen; i++)
        {
            var line = XocDiaLiveChatComposer.Idle(part, XocDiaLiveCau.None, false, random).ToLowerInvariant();
            seen = wanted.Any(line.Contains);
        }

        Assert.True(seen, $"{part} small talk shows one of [{string.Join(", ", wanted)}]");
    }

    private static void Check(string line)
    {
        Assert.InRange(line.Length, 1, XocDiaLiveChatComposer.MostLength);
        Assert.DoesNotContain('<', line);
        Assert.DoesNotContain('>', line);
        Assert.DoesNotContain("dealer", line, StringComparison.OrdinalIgnoreCase);   // only "em" / "chị" (the owner, round 3)
        Assert.DoesNotContain('@', line);                                            // no "@name" replies
    }

    private static XocDiaLiveBotChatter Chatter(FakeTimeProvider time, int perMinute) =>
        new(new XocDiaLiveBotOptions { Enabled = true, ChatEnabled = true, ChatPerMinute = perMinute },
            time, new LiveChatClock(time, Calendar), NullLogger.Instance, new Random(1));

    private static List<XocDiaLiveGuest> Guests(int count) => [.. Enumerable.Range(1, count).Select(id => new XocDiaLiveGuest(1_000 + id, "Khách " + id))];

    private static XocDiaLiveVirtualRound Round(long sessionId, IReadOnlyList<XocDiaLiveGuest> guests) =>
        new(sessionId, TimeSpan.FromSeconds(40), [.. guests.Select(guest => new XocDiaLiveGuestBet(guest.PlayerId, guest.DisplayName, XocDiaLiveGate.Even, 10_000, TimeSpan.FromSeconds(1)))]);
}
