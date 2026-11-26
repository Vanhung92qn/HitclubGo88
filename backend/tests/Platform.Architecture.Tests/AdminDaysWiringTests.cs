using System.Text.RegularExpressions;

namespace Platform.Architecture.Tests;

/// <summary>
/// The admin pages that read raw rows refuse a day before the oldest the compaction leaves whole (docs/THIET-KE-VONG-DOI-DU-LIEU.md
/// §12 step 11) through one rule, AdminDays.Answers: each of their handlers goes through it, and a span check of its own is left only
/// on the pages that read the daily statistics (Sicbo's and Trên Dưới's periods, the mini slots' watch, the Slot section's statistics).
/// </summary>
public sealed class AdminDaysWiringTests
{
    // The pages of raw rows, file by file: the call that takes each through the rule, and how many there are.
    private static readonly (string File, string Call, int Count)[] RawPages =
    [
        ("AdminBanCaEndpoints.cs", "AdminDays.Answers(", 1),              // the sessions, the stats and the players: one RangeOf
        ("AdminCardTableEndpoints.cs", "AdminDays.Answers(", 1),          // card-stats and card-players: one RangeOf
        ("AdminCc30SlotEndpoints.cs", "AdminDays.Answers(", 1),           // a cc30 slot's board
        ("AdminGameEndpoints.cs", "AdminDays.Answers(", 1),               // the Lô Đề boards
        ("AdminSlotEndpoints.cs", "AdminDays.Answers(", 1),               // a mini slot's board (not its watch)
        ("AdminSlotSectionEndpoints.cs", "RawRangeOf(http, admin.Today)", 4), // the plays, the players, a player, the jackpots
    ];

    // The files that keep a span check of their own: the daily statistics' pages, and the Slot section's RangeOf the rule wraps.
    private static readonly string[] SpanChecks =
        ["AdminSicboEndpoints.cs", "AdminSlotEndpoints.cs", "AdminSlotSectionEndpoints.cs", "AdminTrenDuoiEndpoints.cs"];

    [Fact]
    public void Every_admin_page_of_raw_rows_goes_through_the_one_rule_of_days()
    {
        var admin = Path.Combine(RepositoryLayout.BackendRoot, "src", "Platform.Admin");
        foreach (var (file, call, count) in RawPages)
        {
            var text = File.ReadAllText(Path.Combine(admin, file));
            var found = Regex.Count(text, Regex.Escape(call));
            Assert.True(found == count, $"{file}: {call} found {found} times, {count} expected");
        }

        var span = new Regex(@"to\.DayNumber\s*-\s*from\.DayNumber\s*>=", RegexOptions.CultureInvariant);
        var spans = Directory.EnumerateFiles(admin, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(path => span.IsMatch(File.ReadAllText(path)))
            .Select(path => Path.GetFileName(path))
            .Order(StringComparer.Ordinal)
            .ToList();
        Assert.Equal(SpanChecks, spans);
        Assert.Contains("RangeOf(http, today, AdminDays.MostDays) is { } range && AdminDays.Answers(range.From, range.To, today)",
            File.ReadAllText(Path.Combine(admin, "AdminSlotSectionEndpoints.cs")), StringComparison.Ordinal);
    }
}
