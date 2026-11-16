using System.Text.RegularExpressions;
using Games.TaiXiu;
using Games.TaiXiu.Live;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Platform.Core.Time;
using Platform.GameHost.Games.TaiXiu;
using Platform.GameHost.Games.TaiXiu.Live;
using Platform.Protocol.TaiXiu.Live;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tài Xỉu Live's guests talk like people (owner, 2026-11-16: "chat bot giống người"; docs/THIET-KE-TAI-XIU-LIVE.md §12): the hour's words, "ai còn thức
/// ko" only late at night; the road named only as it really runs; calls that never back the other side; answers from other guests a few seconds
/// after a line; the room's tips; a pace thick around a result and thin mid-round — all under the minute's ceiling. No host, no database.
/// </summary>
public sealed class TaiXiuLiveChatTests
{
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);
    private static readonly TimeSpan Betting = TimeSpan.FromSeconds(32);
    private static readonly IReadOnlyList<TaiXiuLiveGuestName> Guests = [.. Enumerable.Range(1, 50).Select(id => new TaiXiuLiveGuestName(id, $"khach{id}"))];

    private static readonly Regex Awake = new("(?i)thức", RegexOptions.CultureInvariant);

    [Theory]
    [InlineData(0, "LateNight")]
    [InlineData(4, "LateNight")]
    [InlineData(5, "Morning")]
    [InlineData(10, "Morning")]
    [InlineData(11, "Noon")]
    [InlineData(12, "Noon")]
    [InlineData(13, "Afternoon")]
    [InlineData(17, "Afternoon")]
    [InlineData(18, "Evening")]
    [InlineData(23, "Evening")]
    public void The_day_is_cut_as_the_core_cuts_it(int hour, string part) => Assert.Equal(part, TaiXiuLiveChatComposer.PartOf(hour).ToString());

    /// <summary>
    /// 🔴 The owner's complaint: "ai còn thức ko" in broad daylight. Asked by day, the idle talk never asks who is still awake; late at night it may. The
    /// family's own bots (no hour given) keep every line as before.
    /// </summary>
    [Fact]
    public void Who_is_still_awake_is_asked_only_late_at_night()
    {
        var random = new Random(5);
        foreach (var part in new[] { TaiXiuLiveDayPart.Morning, TaiXiuLiveDayPart.Noon, TaiXiuLiveDayPart.Afternoon, TaiXiuLiveDayPart.Evening })
        {
            for (var i = 0; i < 20_000; i++)
            {
                var (text, _) = TaiXiuLiveChatComposer.Idle(part, slang: i % 2 == 0, random);
                Assert.DoesNotMatch(Awake, text);
            }
        }

        var atNight = Enumerable.Range(0, 20_000).Select(i => TaiXiuLiveChatComposer.Idle(TaiXiuLiveDayPart.LateNight, slang: i % 2 == 0, random).Text).ToList();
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
            Fits(TaiXiuLiveChatComposer.Reply((TaiXiuLiveTalk)(i % 8), TaiXiuLiveGate.Tai, "một-cái-tên-rất-dài-của-khách-quen-lâu-năm", random));
            Fits(TaiXiuLiveChatComposer.More((TaiXiuLiveTalk)(i % 8), random));
            Fits(TaiXiuLiveChatComposer.Idle((TaiXiuLiveDayPart)(i % 5), slang: true, random).Text);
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
        var chatter = new TaiXiuLiveBotChatter(new TaiXiuLiveBotOptions(true, true, 20), clock, Calendar, NullLogger.Instance, new Random(21));
        var heard = Simulate(chatter, clock, TimeSpan.FromHours(1), TaiXiuLiveRoad.Of([Side.Tai, Side.Xiu, Side.Xiu, Side.Tai, Side.Tai, Side.Xiu]));

        Assert.InRange(heard.Count(line => line.Line.TipAmount is null), 400, 20 * 60 + 5);
        Assert.DoesNotContain(heard, line => line.Line.Text.Contains("bệt", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(heard, line => Awake.IsMatch(line.Line.Text));

        // Answers by name, 3–8 s after the named guest spoke.
        var answers = heard.Where(line => line.Line.Text.StartsWith('@')).ToList();
        Assert.NotEmpty(answers);
        Assert.All(answers, answer =>
        {
            var named = answer.Line.Text[1..].Split(' ')[0];
            Assert.NotEqual(named, answer.Line.DisplayName);
            Assert.Contains(heard, line => line.Line.DisplayName == named && answer.At - line.At >= TimeSpan.FromSeconds(3) && answer.At - line.At <= TimeSpan.FromSeconds(8) + TaiXiuLiveBotChatter.MostWait);
        });

        // Tips: a few an hour, each a gift of the page's.
        var tips = heard.Where(line => line.Line.TipAmount is not null).ToList();
        Assert.InRange(tips.Count, 3, 40);
        Assert.All(tips, tip => Assert.Contains(tip.Line.TipAmount!.Value, TaiXiuLiveWire.TipAmounts));

        // Thick around a result (its 15 s), thin mid-round (the 15 s before betting ends).
        var around = heard.Count(line => Phase(line.At) is >= ResultAt and < ResultAt + 15);
        var middle = heard.Count(line => Phase(line.At) is >= 12 and < 27);
        Assert.True(around > middle * 1.3, $"{around} lines around results, {middle} mid-round");
    }

    /// <summary>On a road that runs, the guests speak of it — of the side that runs.</summary>
    [Fact]
    public void A_running_road_is_talked_of()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 16, 13, 0, 0, TimeSpan.Zero)); // 20:00 in Vietnam.
        var chatter = new TaiXiuLiveBotChatter(new TaiXiuLiveBotOptions(true, true, 20), clock, Calendar, NullLogger.Instance, new Random(34));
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
