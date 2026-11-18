using System.Text.RegularExpressions;
using Games.TaiXiu;
using Games.TaiXiu.Live;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Time;
using Platform.GameHost.Games.Live.Chat;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu.Live;
using Platform.Protocol.TaiXiu.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tài Xỉu Live's guests talk like people (owner, 2026-11-16: "chat bot giống người"; docs/THIET-KE-TAI-XIU-LIVE.md §12): the hour's words, "ai còn thức
/// ko" only late at night; the road named only as it really runs; calls that never back the other side; no guest answering another (no "@name");
/// the room's tips, often, 1K mostly and in bursts, under their own ceiling; words to the Dealer as "em"/"chị", by its real name, never "dealer"; a pace thick
/// around a result and thin mid-round — all under the minute's ceiling. No host, no database.
/// </summary>
public sealed class TaiXiuLiveChatTests
{
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
    private static readonly TimeSpan Betting = TimeSpan.FromSeconds(32);
    private static readonly IReadOnlyList<TaiXiuLiveGuestName> Guests = [.. Enumerable.Range(1, 50).Select(id => new TaiXiuLiveGuestName(id, $"khach{id}"))];

    private static readonly Regex Awake = new("(?i)thức", RegexOptions.CultureInvariant);

    /// <summary>
    /// 🔴 The owner's complaint: "ai còn thức ko" in broad daylight. Asked by day, the idle talk never asks who is still awake; late at night it may. The
    /// family's own bots (no hour given) keep every line as before.
    /// </summary>
    [Fact]
    public void Who_is_still_awake_is_asked_only_late_at_night()
    {
        var random = new Random(5);
        foreach (var part in new[] { DayPart.Morning, DayPart.Noon, DayPart.Afternoon, DayPart.Evening })
        {
            for (var i = 0; i < 20_000; i++)
            {
                var (text, _) = TaiXiuLiveChatComposer.Idle(part, slang: i % 2 == 0, random);
                Assert.DoesNotMatch(Awake, text);
            }
        }

        var atNight = Enumerable.Range(0, 20_000).Select(i => TaiXiuLiveChatComposer.Idle(DayPart.LateNight, slang: i % 2 == 0, random).Text).ToList();
        Assert.Contains(atNight, text => Awake.IsMatch(text));
        Assert.Contains(Enumerable.Range(0, 20_000).Select(_ => TaiXiuChatComposer.Compose(TaiXiuChatEvent.Idle, allowSlang: false, random)), text => Awake.IsMatch(text));
        Assert.DoesNotContain(
            Enumerable.Range(0, 20_000).Select(_ => TaiXiuChatComposer.Compose(TaiXiuChatEvent.Idle, allowSlang: false, random, lateNight: false)),
            text => Awake.IsMatch(text));
    }

    /// <summary>
    /// A call never backs the other side of its pair: a Tài bettor names Xỉu only to scorn it ("có cl xỉu"), and only with slang; its plea to the
    /// Dealer names its own gate. Every line, of every kind, fits the box.
    /// </summary>
    [Fact]
    public void A_call_never_backs_the_other_side_and_every_line_fits()
    {
        var random = new Random(9);
        var scorn = new Regex("(có cl|cc|cái gì|còn lâu|xa lắm|không có)", RegexOptions.CultureInvariant);
        foreach (var (gate, other) in new[] { (TaiXiuLiveGate.Tai, "(?i)x[ỉi]u"), (TaiXiuLiveGate.Xiu, "(?i)t[àa]i\\b"), (TaiXiuLiveGate.Even, "(?i)l[ẻe]\\b"), (TaiXiuLiveGate.Odd, "(?i)ch[ẵa]n") })
        {
            for (var i = 0; i < 20_000; i++)
            {
                var slang = i % 2 == 0;
                var line = TaiXiuLiveChatComposer.Call(gate, slang, random);
                Fits(line);
                if (Regex.IsMatch(line, other))
                {
                    Assert.True(slang && scorn.IsMatch(line), $"{gate}: {line}");
                }
            }
        }

        for (var i = 0; i < 5_000; i++)
        {
            Fits(TaiXiuLiveChatComposer.Reaction(won: i % 2 == 0, slang: i % 3 == 0, random));
            Fits(TaiXiuLiveChatComposer.More((TaiXiuLiveTalk)(i % 8), random));
            Fits(TaiXiuLiveChatComposer.Idle((DayPart)(i % 5), slang: true, random).Text);
        }
    }

    /// <summary>The road is what the results drew: a run of four or more is "bệt", one of four or more just ended is "gãy", alternating is "1-1".</summary>
    [Fact]
    public void The_road_reads_runs_breaks_and_one_by_one()
    {
        var tai = TaiXiuLiveRoad.Of([Side.Tai, Side.Tai, Side.Tai, Side.Tai, Side.Xiu]);
        Assert.Equal((Side.Tai, 4, 1), (tai.Head!.Value, tai.Run, tai.BrokenRun));
        Assert.True(tai.IsStreak);
        Assert.False(tai.JustBroke);

        Assert.False(TaiXiuLiveRoad.Of([Side.Tai, Side.Tai, Side.Tai, Side.Xiu]).IsStreak);
        var broke = TaiXiuLiveRoad.Of([Side.Xiu, Side.Tai, Side.Tai, Side.Tai, Side.Tai]);
        Assert.True(broke.JustBroke);
        Assert.False(TaiXiuLiveRoad.Of([Side.Xiu, Side.Tai, Side.Tai, Side.Tai]).JustBroke);
        Assert.True(TaiXiuLiveRoad.Of([Side.Tai, Side.Xiu, Side.Tai, Side.Xiu]).OneByOne);
        Assert.False(TaiXiuLiveRoad.Of([Side.Tai, Side.Xiu, Side.Xiu, Side.Tai]).OneByOne);
        Assert.Equal(TaiXiuLiveRoad.None, TaiXiuLiveRoad.Of([]));
    }

    /// <summary>
    /// 🔴 A streak is never named unless real: a Tài run speaks of Tài ("bệt tài", "theo bệt tài") and never of a Xỉu run; a broken run says it broke;
    /// a road that shows nothing says nothing.
    /// </summary>
    [Fact]
    public void The_road_says_only_what_it_shows()
    {
        var random = new Random(13);
        var taiRun = TaiXiuLiveRoad.Of([Side.Tai, Side.Tai, Side.Tai, Side.Tai, Side.Tai, Side.Xiu]);
        for (var i = 0; i < 5_000; i++)
        {
            var line = TaiXiuLiveChatComposer.Road(taiRun, random);
            Assert.NotNull(line);
            Fits(line);
            Assert.DoesNotMatch("(?i)bệt x", line);
        }

        var broke = TaiXiuLiveRoad.Of([Side.Xiu, Side.Tai, Side.Tai, Side.Tai, Side.Tai]);
        // A broken run is no run any more: never "đang bệt" or "bệt tài/xỉu" ("hết bệt" says it ended).
        Assert.All(Enumerable.Range(0, 2_000).Select(_ => TaiXiuLiveChatComposer.Road(broke, random)), line => Assert.DoesNotMatch("(?i)(đang bệt|bệt (t|x))", line!));
        Assert.Null(TaiXiuLiveChatComposer.Road(TaiXiuLiveRoad.Of([Side.Tai, Side.Tai, Side.Xiu, Side.Xiu, Side.Tai]), random));
        Assert.Null(TaiXiuLiveChatComposer.Road(TaiXiuLiveRoad.None, random));
    }

    /// <summary>
    /// An hour of a busy table on a road that never runs: no line says "bệt"; other guests answer by name a few seconds after a line; guests tip the
    /// Dealer the page's gifts now and then; the room talks more around a result than in the middle of the betting; never past the ceiling.
    /// </summary>
    [Fact]
    public void An_hour_of_the_table_talks_like_a_room()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 16, 7, 0, 0, TimeSpan.Zero)); // 14:00 in Vietnam.
        var chatter = new TaiXiuLiveBotChatter(new TaiXiuLiveBotOptions(true, true, 20), clock, new LiveChatClock(clock, Calendar), NullLogger.Instance, new Random(21));
        var heard = Simulate(chatter, clock, TimeSpan.FromHours(1), TaiXiuLiveRoad.Of([Side.Tai, Side.Xiu, Side.Xiu, Side.Tai, Side.Tai, Side.Xiu]));

        Assert.InRange(heard.Count(line => line.Line.TipAmount is null), 400, 20 * 60 + 5);
        Assert.DoesNotContain(heard, line => line.Line.Text.Contains("bệt", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(heard, line => Awake.IsMatch(line.Line.Text));

        // 🔴 The owner, 2026-11-16: nobody in a real room answers "@name", nor says "dealer" — no guest answers another, every word to the Dealer
        // says "em" or "chị". A guest still adds a word to its own line now and then (5–10 s after, its own name).
        Assert.DoesNotContain(heard, line => line.Line.Text.Contains('@'));
        Assert.DoesNotContain(heard, line => line.Line.Text.Contains("dealer", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(heard, line => Regex.IsMatch(line.Line.Text, "^(em|chị) "));

        // Tips: a turn every 12–18 s (a burst a third of the time), each a gift of the page's.
        var tips = heard.Where(line => line.Line.TipAmount is not null).ToList();
        Assert.InRange(tips.Count, 350, 800);
        Assert.All(tips, tip => Assert.Contains(tip.Line.TipAmount!.Value, TaiXiuLiveWire.TipAmounts));

        // Thick around a result (its 15 s), thin mid-round (the 15 s before betting ends).
        var around = heard.Count(line => Phase(line.At) is >= ResultAt and < ResultAt + 15);
        var middle = heard.Count(line => Phase(line.At) is >= 12 and < 27);
        Assert.True(around > middle * 1.3, $"{around} lines around results, {middle} mid-round");
    }

    /// <summary>
    /// 🔴 The owner, 2026-11-16: far more tips (a turn every 12–18 s), 1K mostly, and often a burst of the same small gift. An hour of the table: the gifts by weight —
    /// 1K the most, then 5K, then 10K, more than 10K rare; bursts of the same 1K or 5K two to three times (owner 2026-11-17), half a second to two apart; and the tips
    /// never fill the room — at most their own ceiling in any minute, far fewer than the lines.
    /// </summary>
    [Fact]
    public void Tips_come_often_1K_mostly_and_now_and_then_in_a_burst_of_one_gift()
    {
        Assert.Equal(TimeSpan.FromSeconds(15), TaiXiuLiveBotOptions.DefaultTipEvery);
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 16, 12, 0, 0, TimeSpan.Zero)); // 19:00 in Vietnam.
        var chatter = new TaiXiuLiveBotChatter(new TaiXiuLiveBotOptions(true, true, 20), clock, new LiveChatClock(clock, Calendar), NullLogger.Instance, new Random(47));
        var heard = Simulate(chatter, clock, TimeSpan.FromHours(1), TaiXiuLiveRoad.None);
        var tips = heard.Where(line => line.Line.TipAmount is not null).ToList();
        Assert.All(tips, tip => Assert.Contains(tip.Line.TipAmount!.Value, TaiXiuLiveWire.TipAmounts));

        long Count(Func<long, bool> amount) => tips.Count(tip => amount(tip.Line.TipAmount!.Value));
        var (ones, fives, tens, more) = (Count(a => a == 1_000), Count(a => a == 5_000), Count(a => a == 10_000), Count(a => a > 10_000));
        Assert.True(ones >= tips.Count * 0.55, $"1K {ones} of {tips.Count}");
        Assert.True(ones > fives && fives > tens && tens > more, $"1K {ones}, 5K {fives}, 10K {tens}, more {more}");
        Assert.True(more <= tips.Count * 0.03, $"more than 10K {more} of {tips.Count}");

        // Bursts: a guest's tips of one gift in a row, half a second to two apart (100 ms looks): 1K or 5K, two to six.
        var bursts = new List<List<(TimeSpan At, TaiXiuLiveGuestLine Line)>>();
        foreach (var tip in tips)
        {
            if (bursts.Count > 0 && bursts[^1][^1] is var last && last.Line.DisplayName == tip.Line.DisplayName && last.Line.TipAmount == tip.Line.TipAmount
                && tip.At - last.At <= TaiXiuLiveBotChatter.TipBurstGap.Most + TimeSpan.FromMilliseconds(100))
            {
                bursts[^1].Add(tip);
            }
            else
            {
                bursts.Add([tip]);
            }
        }

        var burst = bursts.Where(run => run.Count > 1).ToList();
        Assert.True(burst.Count >= 40, $"{burst.Count} bursts in an hour");
        Assert.All(burst, run =>
        {
            Assert.InRange(run.Count, TaiXiuLiveBotChatter.TipBurstLeast, TaiXiuLiveBotChatter.TipBurstMost);
            Assert.Contains(run[0].Line.TipAmount!.Value, new long[] { 1_000, 5_000 });
            Assert.All(run.Zip(run.Skip(1)), pair => Assert.InRange(pair.Second.At - pair.First.At, TimeSpan.FromMilliseconds(400), TaiXiuLiveBotChatter.TipBurstGap.Most + TimeSpan.FromMilliseconds(100)));
        });
        Assert.Contains(burst, run => run.Count >= TaiXiuLiveBotChatter.TipBurstMost);

        // Never only tips: within their ceiling in any minute, and fewer than the lines.
        Assert.All(tips, tip => Assert.InRange(tips.Count(other => other.At >= tip.At && other.At < tip.At + TimeSpan.FromMinutes(1)), 1, TaiXiuLiveBotChatter.TipsPerMinute + TaiXiuLiveBotChatter.TipBurstMost));
        Assert.True(tips.Count < heard.Count - tips.Count, $"{tips.Count} tips, {heard.Count - tips.Count} lines");
    }

    /// <summary>The tips go apart from the lines' ceiling: a table held to 3 lines a minute still tips as often, and its lines keep their ceiling.</summary>
    [Fact]
    public void Tips_go_apart_from_the_lines_ceiling()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 16, 12, 0, 0, TimeSpan.Zero));
        var chatter = new TaiXiuLiveBotChatter(new TaiXiuLiveBotOptions(true, true, 3), clock, new LiveChatClock(clock, Calendar), NullLogger.Instance, new Random(52));
        var heard = Simulate(chatter, clock, TimeSpan.FromMinutes(30), TaiXiuLiveRoad.None);
        Assert.InRange(heard.Count(line => line.Line.TipAmount is null), 60, (3 * 30) + 3);
        Assert.InRange(heard.Count(line => line.Line.TipAmount is not null), 150, 500);
    }

    /// <summary>
    /// 🔴 The owner, 2026-11-16: the guests speak to the Dealer by its real name — "em Linh xinh quá" mostly, "chị Linh cho em xin vía" now and then,
    /// "Linh ơi mở tài đi" for its own gate — and never say "dealer" (it sounds like a bot). No person's name known (none, blank, or one with "Dealer"
    /// in it, "Dealer 05"): "em" or "chị" alone ("em ơi mở tài đi", "chị cho con tài phát"), never a hole where the name would be. A name is
    /// trimmed; one too long for the box gives the words without it, never a line cut.
    /// </summary>
    [Fact]
    public void Words_to_the_Dealer_name_it_when_the_table_knows_it()
    {
        var random = new Random(11);
        var named = Enumerable.Range(0, 10_000).Select(_ => TaiXiuLiveChatComposer.ToDealer("Linh", random)).ToList();
        var share = named.Count(line => line.Contains("Linh", StringComparison.Ordinal)) / (double)named.Count;
        Assert.InRange(share, 0.55, 0.75);
        Assert.True(named.Count(line => line.Contains("em Linh", StringComparison.Ordinal)) > named.Count(line => line.Contains("chị Linh", StringComparison.Ordinal)));
        Assert.Contains(named, line => line.Contains("chị Linh", StringComparison.Ordinal));
        Assert.Contains(named, line => line.StartsWith("Linh ơi", StringComparison.Ordinal));
        Assert.All(named, line => Fits(line));
        Assert.DoesNotContain(named, line => line.Contains('{') || line.Contains("dealer", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(Enumerable.Range(0, 200).Select(_ => TaiXiuLiveChatComposer.ToDealer("  Linh  ", random)), line => line.Contains("em Linh ", StringComparison.Ordinal));

        foreach (var none in new[] { null, "", "   ", "Dealer 05", "DEALER_LINH", "dealer" })
        {
            Assert.Null(TaiXiuLiveChatComposer.NameOf(none));
            var lines = Enumerable.Range(0, 2_000).Select(_ => TaiXiuLiveChatComposer.ToDealer(none, random))
                .Concat(Enumerable.Range(0, 4_000).Select(_ => TaiXiuLiveChatComposer.Call(TaiXiuLiveGate.Xiu, slang: true, random, none)))
                .Concat(Enumerable.Range(0, 2_000).Select(i => TaiXiuLiveChatComposer.Reaction(won: i % 2 == 0, slang: true, random, none))).ToList();
            Assert.All(lines, line => Fits(line));
            Assert.DoesNotContain(lines, line => line.Contains('{') || line.Contains("  ", StringComparison.Ordinal) || line.StartsWith(' ') || line.StartsWith("ơi", StringComparison.Ordinal)
                || line.Contains("dealer", StringComparison.OrdinalIgnoreCase) || line.Contains("05", StringComparison.Ordinal) || line.Contains("LINH", StringComparison.Ordinal));
            Assert.Contains(lines, line => Regex.IsMatch(line, "^(em|chị) "));
        }

        var tooLong = new string('x', TaiXiuChatComposer.MaxLength - 2);
        Assert.All(Enumerable.Range(0, 2_000).Select(_ => TaiXiuLiveChatComposer.ToDealer(tooLong, random)), line =>
        {
            Fits(line);
            Assert.DoesNotContain("xx", line, StringComparison.Ordinal);
        });

        // A plea by name names its own gate only; a result is now and then said to the Dealer by name.
        var calls = Enumerable.Range(0, 20_000).Select(_ => TaiXiuLiveChatComposer.Call(TaiXiuLiveGate.Tai, slang: false, random, "Linh")).ToList();
        Assert.Contains(calls, line => line.Contains("Linh", StringComparison.Ordinal) && line.Contains("tài", StringComparison.Ordinal));
        Assert.DoesNotContain(calls, line => line.Contains("Linh", StringComparison.Ordinal) && line.Contains("xỉu", StringComparison.Ordinal));
        Assert.DoesNotContain(calls, line => line.Contains("dealer", StringComparison.OrdinalIgnoreCase));
        Assert.All(calls, line => Fits(line));
        Assert.Contains(Enumerable.Range(0, 2_000).Select(_ => TaiXiuLiveChatComposer.Reaction(won: true, slang: false, random, "Linh")), line => line.Contains("Linh", StringComparison.Ordinal));
        Assert.Contains(Enumerable.Range(0, 2_000).Select(_ => TaiXiuLiveChatComposer.Reaction(won: false, slang: true, random, "Linh")), line => line.Contains("Linh", StringComparison.Ordinal));
    }

    /// <summary>
    /// The table speaks to the Dealer at it: its name as the narrator last read it — a new Dealer's name once the shift changes, the old one's no
    /// more; a round that names none, or no person ("Dealer 05"), "em" or "chị" alone — never "dealer".
    /// </summary>
    [Fact]
    public void The_table_speaks_to_the_Dealer_at_it_by_name()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 16, 12, 0, 0, TimeSpan.Zero));
        var chatter = new TaiXiuLiveBotChatter(new TaiXiuLiveBotOptions(true, true, 20), clock, new LiveChatClock(clock, Calendar), NullLogger.Instance, new Random(63));
        chatter.SeeDealer("Linh");
        var linh = Simulate(chatter, clock, TimeSpan.FromMinutes(10), TaiXiuLiveRoad.None);
        Assert.True(linh.Count(line => line.Line.Text.Contains("Linh", StringComparison.Ordinal)) >= 10, "the guests never named Linh");

        chatter.SeeDealer("Mai");
        var mai = Simulate(chatter, clock, TimeSpan.FromMinutes(10), TaiXiuLiveRoad.None);
        Assert.True(mai.Count(line => line.Line.Text.Contains("Mai", StringComparison.Ordinal)) >= 10, "the guests never named Mai");
        Assert.DoesNotContain(mai, line => line.At > TimeSpan.FromSeconds(20) && line.Line.Text.Contains("Linh", StringComparison.Ordinal));

        chatter.SeeDealer("Dealer 05");
        var nobody = Simulate(chatter, clock, TimeSpan.FromMinutes(10), TaiXiuLiveRoad.None);
        Assert.DoesNotContain(nobody, line => line.At > TimeSpan.FromSeconds(20) && (line.Line.Text.Contains("Mai", StringComparison.Ordinal) || line.Line.Text.Contains('{')));
        Assert.DoesNotContain(linh.Concat(mai).Concat(nobody), line => line.Line.Text.Contains("dealer", StringComparison.OrdinalIgnoreCase) || line.Line.Text.Contains("05", StringComparison.Ordinal));
        Assert.Contains(nobody, line => Regex.IsMatch(line.Line.Text, "^(em|chị) "));
    }

    /// <summary>On a road that runs, the guests speak of it — of the side that runs.</summary>
    [Fact]
    public void A_running_road_is_talked_of()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 16, 13, 0, 0, TimeSpan.Zero)); // 20:00 in Vietnam.
        var chatter = new TaiXiuLiveBotChatter(new TaiXiuLiveBotOptions(true, true, 20), clock, new LiveChatClock(clock, Calendar), NullLogger.Instance, new Random(34));
        var heard = Simulate(chatter, clock, TimeSpan.FromMinutes(20), TaiXiuLiveRoad.Of([Side.Xiu, Side.Xiu, Side.Xiu, Side.Xiu, Side.Xiu, Side.Tai]));
        Assert.Contains(heard, line => Regex.IsMatch(line.Line.Text, "(?i)bệt x[ỉi]u|x[ỉi]u (đang bệt|liên tục|tiếp)"));
        Assert.DoesNotContain(heard, line => line.Line.Text.Contains("bệt tài", StringComparison.OrdinalIgnoreCase));
    }

    // The 58 s of a Dealer round as the chatter is told it: bets in our 32 s window, the result at 45 s. Whole milliseconds: a double's remainder
    // would start a round twice.
    private const long RoundMs = 58_000;
    private const double ResultAt = 45;

    private static double Phase(TimeSpan at) => ((long)at.TotalMilliseconds % RoundMs) / 1_000.0;

    private static List<(TimeSpan At, TaiXiuLiveGuestLine Line)> Simulate(TaiXiuLiveBotChatter chatter, FakeTimeProvider clock, TimeSpan length, TaiXiuLiveRoad road)
    {
        var heard = new List<(TimeSpan, TaiXiuLiveGuestLine)>();
        var start = clock.GetUtcNow();
        long session = 0;
        IReadOnlyList<TaiXiuLiveVirtualBet> plan = [];
        var placed = 0;
        var finished = false;
        chatter.Tick(session, Guests);
        for (var at = TimeSpan.Zero; at < length; at += TimeSpan.FromMilliseconds(100))
        {
            var phase = Phase(at);
            if ((long)at.TotalMilliseconds % RoundMs == 0)
            {
                session++;
                plan = TaiXiuLiveVirtualPlan.ForRound(session, Betting, Guests);
                placed = 0;
                finished = false;
            }

            var due = plan.Skip(placed).TakeWhile(bet => bet.PlacedMs <= phase * 1_000).ToList();
            if (due.Count > 0)
            {
                placed += due.Count;
                chatter.Placed(session, due);
            }

            if (!finished && phase >= ResultAt)
            {
                finished = true;
                chatter.Finished([.. plan.GroupBy(bet => bet.PlayerId).Select(guest => new TaiXiuLiveGuestResult(guest.Key, guest.Sum(bet => bet.Stake), guest.Key % 2 == 0 ? 2 * guest.Sum(bet => bet.Stake) : 0))], road);
            }

            clock.SetUtcNow(start + at);
            foreach (var line in chatter.Tick(session, Guests))
            {
                heard.Add((at, line));
            }
        }

        return heard;
    }

    private static void Fits(string? line)
    {
        Assert.False(string.IsNullOrWhiteSpace(line));
        Assert.InRange(line!.EnumerateRunes().Count(), 1, TaiXiuChatComposer.MaxLength);
        Assert.DoesNotContain('\n', line);
    }
}
