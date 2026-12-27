using Platform.Core.Time;
using Platform.Infrastructure.Lobby;
using Platform.Infrastructure.Maintenance;

namespace Platform.GameHost.Tests;

/// <summary>
/// The lobby ticker's words for a maintenance window (B10, V561, docs/THIET-KE-VONG-DOI-DU-LIEU.md §23): what closes — the whole site or a game
/// by the name players read — from when to when in Vietnam's time; every game production runs has a real name, and its every line fits the
/// ticker as written.
/// </summary>
public sealed class MaintenanceWordsTests
{
    private static readonly BusinessCalendar Calendar = BusinessCalendar.FromTimeZoneId(BusinessCalendar.DefaultTimeZoneId);

    /// <summary>
    /// Every game id production runs (game.game_switch on 2026-12-12, less 404, 501 and 508: V730; less 13, 402 and 408: V731; less the
    /// sixteen slot games of V732; less 415, 422 and 426: V733; less 427 and 507: V734; less 9, 12, 14, 16, 303 and 506: V735;
    /// less 305, 306, 325 and 329: V736) — and the Hitclub and Go88 versions the switch holds, from V571 to V790 (2026-12-18; the
    /// database's own list is checked against the names by LobbyGameNamesTests), with Mèo Tài Lộc 605 from V860, The Witcher 620 from V960,
    /// Hắc Thoại Ngộ Không 621 from V1001, Ăn Khế Trả Vàng 624 from V1025, Sơn Tinh Thuỷ Tinh 625 from V1030, Ngũ Long 627 from V1035
    /// and Nhịp Điệu Sân Cỏ 631 from V1060.
    /// </summary>
    private static readonly short[] ProductionGames =
    [
        1, 2, 4, 5, 6, 7, 8, 100, 199, 206, 302, 313, 320, 321, 322, 323, 324, 327, 328, 400, 407, 420, 435,
        601, 602, 603, 604, 605, 620, 621, 624, 625, 627, 631, 2001, 2002, 2004, 2005, 2007, 2008, 2009, 2012, 2100, 2202, 2204, 2303, 2305, 2306, 2400, 2415, 2422,
        2506, 3001, 3012,
    ];

    /// <summary>
    /// Sunwin's own card versions, which share their names with the Hitclub and Go88 versions of the same games: no portal reaches both —
    /// the generation-B tables take 2001, 3001, 2002, 2004, 2005, 2007 and 2008, "never Sunwin's" (SocketDialects.SimmsJsonTables).
    /// </summary>
    private static readonly short[] SunwinCardVersions = [1, 2, 4, 5, 7, 8];

    [Fact]
    public void The_lines_say_what_closes_from_when_to_when_in_Vietnams_time()
    {
        var starts = new DateTimeOffset(2026, 12, 13, 3, 0, 0, TimeSpan.Zero); // 10:00 in Vietnam
        var ends = new DateTimeOffset(2026, 12, 13, 5, 30, 0, TimeSpan.Zero);  // 12:30
        Assert.Equal("Hệ thống sẽ bảo trì từ 10:00 đến 12:30 ngày 13/12. Mong bạn thông cảm!", Line(null, starts, ends, running: false));
        Assert.Equal("Hệ thống đang bảo trì đến 12:30 ngày 13/12. Mong bạn thông cảm!", Line(null, starts, ends, running: true));
        Assert.Equal("Sâm Lốc sẽ tạm đóng để bảo trì từ 10:00 đến 12:30 ngày 13/12.", Line(2, starts, ends, running: false));
        Assert.Equal("Tài Xỉu đang tạm đóng để bảo trì đến 12:30 ngày 13/12.", Line(100, starts, ends, running: true));
        Assert.Equal(
            "Lô Đề sẽ tạm đóng để bảo trì từ 23:00 ngày 13/12 đến 01:00 ngày 14/12.",
            Line(302, new DateTimeOffset(2026, 12, 13, 16, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 12, 13, 18, 0, 0, TimeSpan.Zero), running: false));
        Assert.Equal("Game #9999 sẽ tạm đóng để bảo trì từ 10:00 đến 12:30 ngày 13/12.", Line(9999, starts, ends, running: false));
        Assert.Equal("Tài Xỉu MD5 đang tạm đóng để bảo trì đến 12:30 ngày 13/12.", Line(2100, starts, ends, running: true));
        Assert.Equal("Lô Đề Siêu Tốc sẽ tạm đóng để bảo trì từ 10:00 đến 12:30 ngày 13/12.", Line(2303, starts, ends, running: false));
    }

    [Fact]
    public void Every_game_production_runs_has_a_name_of_its_own()
    {
        // The lobby history names every game but the two Lô Đề (302, 2303), which the schedule names itself; "Game bài", its name for a
        // game it does not know, is never told as a game's.
        var names = ProductionGames.Select(MaintenanceWords.NameOf).ToArray();
        Assert.All(names, name => Assert.False(name.StartsWith("Game ", StringComparison.Ordinal), name));
        var reachedTogether = ProductionGames.Except(SunwinCardVersions).Select(MaintenanceWords.NameOf).ToArray();
        Assert.Equal(reachedTogether.Length, reachedTogether.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal("Lô Đề", MaintenanceWords.NameOf(302));
        Assert.Equal("Lô Đề Siêu Tốc", MaintenanceWords.NameOf(2303));
    }

    [Fact]
    public void Every_line_of_every_game_fits_the_ticker_as_written()
    {
        // The longest span: across midnight, both dates told.
        var starts = new DateTimeOffset(2026, 12, 31, 16, 0, 0, TimeSpan.Zero); // 23:00 on the 31st in Vietnam
        var ends = starts.AddHours(2);                                          // 01:00 on the 1st
        foreach (var game in ProductionGames)
        {
            foreach (var running in new[] { false, true })
            {
                var line = Line(game, starts, ends, running);
                Assert.NotNull(line);
                Assert.Null(LobbyTickerLines.RefusalOf(line, null));
                Assert.StartsWith(MaintenanceWords.NameOf(game) + " ", line, StringComparison.Ordinal);
                Assert.Contains(" tạm đóng để bảo trì ", line, StringComparison.Ordinal); // the long form: no name makes it fall back
            }
        }
    }

    private static string? Line(short? game, DateTimeOffset starts, DateTimeOffset ends, bool running) =>
        MaintenanceWords.TickerLine(new MaintenanceNotice(game, starts, ends, running), Calendar);
}
