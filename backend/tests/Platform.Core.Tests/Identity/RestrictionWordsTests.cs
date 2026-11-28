using Platform.Core.Identity;
using Platform.Core.Time;

namespace Platform.Core.Tests.Identity;

/// <summary>
/// What a banned player reads (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §8, the owner's words, approved as they are): each sentence is the
/// design's own, read from its §8 — a word changed in the code or in the design turns this red — and a ban's time is the business
/// calendar's, through its one conversion (CLAUDE.md rule 14): an until past midnight UTC is told on the next Vietnamese day.
/// </summary>
public sealed class RestrictionWordsTests
{
    private static readonly BusinessCalendar Vietnam = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    // 18:30 UTC on 28/11 is 01:30 on 29/11 in Asia/Ho_Chi_Minh: the day turns over between the two clocks.
    private static readonly DateTimeOffset PastMidnight = new(2026, 11, 28, 18, 30, 0, TimeSpan.Zero);

    [Fact]
    public void An_until_past_midnight_utc_is_told_at_its_vietnamese_time_and_day()
    {
        Assert.Equal(new DateTimeOffset(2026, 11, 29, 1, 30, 0, TimeSpan.FromHours(7)), Vietnam.LocalTimeOf(PastMidnight));
        Assert.Equal("Bạn đang bị khoá chat tới 01:30 ngày 29/11.", IdentityMessages.ChatBannedUntil(PastMidnight, Vietnam));
        Assert.Equal("Bạn đang bị tạm ngưng chơi game này tới 01:30 ngày 29/11.", IdentityMessages.GameBannedUntil(PastMidnight, Vietnam));
    }

    [Fact]
    public void Every_sentence_a_banned_player_reads_is_the_one_the_owner_approved()
    {
        var approved = ApprovedWords();
        Assert.Contains(IdentityMessages.ChatBanned, approved);
        Assert.Contains(IdentityMessages.GameBanned, approved);
        Assert.Contains(Template(IdentityMessages.ChatBannedUntil(PastMidnight, Vietnam)), approved);
        Assert.Contains(Template(IdentityMessages.GameBannedUntil(PastMidnight, Vietnam)), approved);
    }

    /// <summary>A sentence with a time, as §8 writes it: the time "01:30 ngày 29/11" put back as "HH:mm ngày dd/MM".</summary>
    private static string Template(string told) => told.Replace("01:30 ngày 29/11", "HH:mm ngày dd/MM", StringComparison.Ordinal);

    /// <summary>The sentences quoted in §8 of the design: each between straight quotes on the rows of its table.</summary>
    private static HashSet<string> ApprovedWords()
    {
        var text = File.ReadAllText(Path.Combine(RepositoryRoot(), "docs", "THIET-KE-CHI-TIET-NGUOI-CHOI.md"));
        var start = text.IndexOf("## 8. Chữ người chơi thấy", StringComparison.Ordinal);
        var end = text.IndexOf("\n## 9.", start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, "§8 of the design was not found");
        var quoted = System.Text.RegularExpressions.Regex.Matches(text[start..end], "\"([^\"]+)\"").Select(match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        Assert.True(quoted.Count >= 6, $"{quoted.Count} sentences read from §8");
        return quoted;
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "backend", "src")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The repository's root was not found.");
    }
}
