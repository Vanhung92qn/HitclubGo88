using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Time;
using Games.XocDia.Live;
using Platform.GameHost.Games.XocDia.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// Xóc Đĩa Live's human-like chat (the owner, 2026-11-16): a guest reads the real road (cầu) only when it runs, its small talk fits the Vietnam
/// hour, the table replies to itself a few seconds on, and strong slang rides a bot's persona — never over the ceiling. Pure, seeded.
/// </summary>
public sealed class XocDiaLiveChatHumanTests
{
    private static readonly TimeZoneInfo Vietnam = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId).TimeZone;

    // 09:00 in Vietnam (UTC+7) — a morning hour, so no night words.
    private static readonly DateTimeOffset MorningUtc = new(2026, 11, 16, 2, 0, 0, TimeSpan.Zero);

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
        foreach (var part in Enum.GetValues<XocDiaLiveDayPart>())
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
            var line = XocDiaLiveChatComposer.Idle(XocDiaLiveDayPart.Evening, cau, false, random).ToLowerInvariant();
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
        Banned(XocDiaLiveDayPart.Morning, ["khuya", "đêm dài", "tối nay", "tối rảnh", "2-3h sáng", "trưa", "chiều"]);
        Seen(XocDiaLiveDayPart.Morning, ["sáng", "cà phê"]);
        Banned(XocDiaLiveDayPart.Evening, ["khuya", "sáng sớm", "cà phê", "trưa", "chiều rảnh", "2-3h sáng"]);
        Seen(XocDiaLiveDayPart.Evening, ["tối"]);
        Seen(XocDiaLiveDayPart.LateNight, ["khuya"]);
        Seen(XocDiaLiveDayPart.Noon, ["trưa"]);
    }

    // --- strong slang rides the persona ---

    [Fact]
    public void Strong_slang_only_rides_a_slangy_persona()
    {
        var strong = new[] { "vl", "vãi", "vcl", "bú", "dcm", "clmm", "vợ ơi", "bu vào", "cmnr" };
        var random = new Random(13);
        for (var i = 0; i < 6_000; i++)
        {
            var line = XocDiaLiveChatComposer.Idle(XocDiaLiveDayPart.Evening, XocDiaLiveCau.None, slang: false, random).ToLowerInvariant();
            foreach (var s in strong)
            {
                Assert.DoesNotContain(s, line);
            }
        }

        var slangy = false;
        for (var i = 0; i < 6_000 && !slangy; i++)
        {
            var line = XocDiaLiveChatComposer.Idle(XocDiaLiveDayPart.Evening, XocDiaLiveCau.None, slang: true, random).ToLowerInvariant();
            slangy = strong.Any(line.Contains);
        }

        Assert.True(slangy, "a slangy persona sometimes swears");
    }

    // --- every line a player could type ---

    [Fact]
    public void Every_line_fits_the_box_and_carries_no_rich_text_bracket()
    {
        var random = new Random(17);
        var running = new XocDiaLiveCau(XocDiaLiveGate.Odd, 4, true, 3, 0);
        for (var i = 0; i < 3_000; i++)
        {
            var slang = i % 2 == 0;
            Check(XocDiaLiveChatComposer.Lost(slang, random));
            Check(XocDiaLiveChatComposer.Reply(slang, random));
            foreach (var gate in Enum.GetValues<XocDiaLiveGate>())
            {
                Check(XocDiaLiveChatComposer.Call(gate, random));
                Check(XocDiaLiveChatComposer.Won(gate, slang, random));
            }

            foreach (var part in Enum.GetValues<XocDiaLiveDayPart>())
            {
                Check(XocDiaLiveChatComposer.Idle(part, XocDiaLiveCau.None, slang, random));
                Check(XocDiaLiveChatComposer.Idle(part, running, slang, random));
            }
        }
    }

    // --- the table replies to itself ---

    [Fact]
    public void The_table_replies_to_itself_a_few_seconds_on()
    {
        var replies = XocDiaLiveChatComposer.ReplyWords.Concat(XocDiaLiveChatComposer.ReplySlang)
            .Where(word => word is not "kkk")   // "kkk" is also idle small talk and idle tails; the rest is reply-only
            .Select(word => word.ToLowerInvariant()).ToHashSet();

        var time = new FakeTimeProvider(MorningUtc);
        var chatter = Chatter(time, perMinute: 600);
        var guests = Guests(200);
        var round = Round(7, guests);

        chatter.Finished(round, reds: 3);   // guests bet Chẵn; three red → Lẻ wins → they react
        var saidReply = false;
        for (var i = 0; i < 40 && !saidReply; i++)
        {
            foreach (var line in chatter.Look(null, TimeSpan.Zero, guests, XocDiaLiveCau.None))
            {
                saidReply |= replies.Contains(line.Text.ToLowerInvariant());
            }

            time.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.True(saidReply, "a told line draws a reply from a different guest within a few seconds");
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
                lines.Add(line.Text.ToLowerInvariant());
            }

            time.Advance(TimeSpan.FromSeconds(3));
        }

        Assert.NotEmpty(lines);
        Assert.DoesNotContain(lines, line => line.Contains("khuya") || line.Contains("đêm dài") || line.Contains("tối nay") || line.Contains("2-3h sáng"));
        Assert.Contains(lines, line => line.Contains("sáng") || line.Contains("cà phê"));
    }

    private static void Banned(XocDiaLiveDayPart part, string[] banned)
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

    private static void Seen(XocDiaLiveDayPart part, string[] wanted)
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
    }

    private static XocDiaLiveBotChatter Chatter(FakeTimeProvider time, int perMinute) =>
        new(new XocDiaLiveBotOptions { Enabled = true, ChatEnabled = true, ChatPerMinute = perMinute }, time, NullLogger.Instance, new Random(1), Vietnam);

    private static List<XocDiaLiveGuest> Guests(int count) => [.. Enumerable.Range(1, count).Select(id => new XocDiaLiveGuest(1_000 + id, "Khách " + id))];

    private static XocDiaLiveVirtualRound Round(long sessionId, IReadOnlyList<XocDiaLiveGuest> guests) =>
        new(sessionId, TimeSpan.FromSeconds(40), [.. guests.Select(guest => new XocDiaLiveGuestBet(guest.PlayerId, guest.DisplayName, XocDiaLiveGate.Even, 10_000, TimeSpan.FromSeconds(1)))]);
}
