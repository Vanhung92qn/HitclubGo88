using System.Globalization;
using System.Text;
using Platform.GameHost.Games.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// The bot chat composer (P7a.3): every line it makes must be sendable (shows as one line, within the 50-char box), a call
/// must name the side it calls, and the frequent events must vary enough that a watcher does not see the same line twice.
/// Nothing it makes may name an off-platform site or a feature that no longer exists. One test also writes a human-readable
/// sample so the tone can be judged before the bots say any of it in production.
/// </summary>
public sealed class TaiXiuChatComposerTests
{
    private static readonly TaiXiuChatEvent[] AllEvents = Enum.GetValues<TaiXiuChatEvent>();

    private static readonly string[] Banned =
        ["xvideos", "pornhub", "thiendia", "pokego", "đại lý", "dai ly", "code", "http", ".com", "trả net", "cứu net", "đóng họ"];

    [Fact]
    public void Every_line_shows_as_one_line_within_the_box()
    {
        var rng = new Random(1);
        foreach (var chatEvent in AllEvents)
        {
            for (var i = 0; i < 5_000; i++)
            {
                var line = TaiXiuChatComposer.Compose(chatEvent, allowSlang: i % 2 == 0, rng);
                Assert.True(TaiXiuChatCommand.Showable(line), $"not showable: '{line}' ({chatEvent})");
                Assert.True(line.EnumerateRunes().Count() <= TaiXiuChatComposer.MaxLength, $"too long: '{line}' ({chatEvent})");
            }
        }
    }

    [Fact]
    public void A_call_never_reads_as_the_other_side()
    {
        var rng = new Random(2);
        for (var i = 0; i < 5_000; i++)
        {
            // Correct to the bot: a Tài call (full or terse: "t", "16", "bú tài") never carries 'x', the Xỉu marker; a Xỉu
            // call never carries "tài"/"tai". The side pools are built so the two can never be confused.
            var tai = TaiXiuChatComposer.Compose(TaiXiuChatEvent.CallTai, allowSlang: i % 3 == 0, rng);
            Assert.DoesNotContain("x", tai, StringComparison.OrdinalIgnoreCase);
            var xiu = TaiXiuChatComposer.Compose(TaiXiuChatEvent.CallXiu, allowSlang: i % 3 == 0, rng);
            Assert.DoesNotContain("tà", xiu, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("tai", xiu, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public void Many_lines_come_out_terse()
    {
        var rng = new Random(5);
        var terse = 0;
        for (var i = 0; i < 2_000; i++)
        {
            var line = TaiXiuChatComposer.Compose(TaiXiuChatEvent.CallTai, allowSlang: true, rng);
            if (line.EnumerateRunes().Count() <= 5)
            {
                terse++;
            }
        }

        // Most real calls are short ("t", "tài", "16"): a healthy share come out terse, not only full templates.
        Assert.True(terse > 500, $"only {terse}/2000 calls were terse");
    }

    [Fact]
    public void The_frequent_events_rarely_repeat()
    {
        // Thousands of distinct forms from a few KB of fragments: a watcher does not see the same line twice.
        foreach (var chatEvent in new[] { TaiXiuChatEvent.CallTai, TaiXiuChatEvent.CallXiu, TaiXiuChatEvent.Idle })
        {
            var rng = new Random(3);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < 5_000; i++)
            {
                seen.Add(TaiXiuChatComposer.Compose(chatEvent, allowSlang: true, rng));
            }

            Assert.True(seen.Count > 800, $"{chatEvent} made only {seen.Count} distinct lines in 5000");
        }
    }

    [Fact]
    public void Nothing_names_an_off_platform_site_or_a_dead_feature()
    {
        var rng = new Random(4);
        foreach (var chatEvent in AllEvents)
        {
            for (var i = 0; i < 3_000; i++)
            {
                var line = TaiXiuChatComposer.Compose(chatEvent, allowSlang: true, rng);
                foreach (var bad in Banned)
                {
                    Assert.DoesNotContain(bad, line, StringComparison.OrdinalIgnoreCase);
                }
            }
        }
    }

    /// <summary>Not an assertion: writes a sample to a temp file so a human can read the tone before it ships.</summary>
    [Fact]
    public void Sample_for_review()
    {
        var rng = new Random(7);
        var text = new StringBuilder();
        foreach (var chatEvent in AllEvents)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"== {chatEvent} ==");
            for (var i = 0; i < 12; i++)
            {
                text.AppendLine(TaiXiuChatComposer.Compose(chatEvent, allowSlang: i % 2 == 0, rng));
            }

            text.AppendLine();
        }

        var path = Path.Combine(Path.GetTempPath(), "taixiu_chat_sample.txt");
        File.WriteAllText(path, text.ToString(), new UTF8Encoding(false));
        Assert.True(File.Exists(path));
    }
}
