using System.Globalization;
using Platform.Core.Time;
using Platform.Infrastructure.Lobby;

namespace Platform.Infrastructure.Maintenance;

/// <summary>
/// A maintenance window as the lobby ticker tells it (V561, docs/THIET-KE-VONG-DOI-DU-LIEU.md §23): the game it closes (null: the whole
/// site), its times, and whether it runs now by the database's clock.
/// </summary>
public sealed record MaintenanceNotice(short? GameId, DateTimeOffset StartsAt, DateTimeOffset EndsAt, bool Running);

/// <summary>
/// The words of the maintenance schedule (V561, §23): a game's name, and the lobby ticker's line for a window that runs or begins within
/// <see cref="NoticeLead"/>. Times are told in the business calendar's zone, through its one conversion (CLAUDE.md rule 14).
/// </summary>
public static class MaintenanceWords
{
    /// <summary>How long before a window the ticker tells it (the owner's Q3 default: two hours).</summary>
    public static readonly TimeSpan NoticeLead = TimeSpan.FromHours(2);

    /// <summary>
    /// The windows the ticker tells, by the database's clock: not cancelled, not over, beginning within <see cref="NoticeLead"/> ($1, in
    /// seconds) or running; the soonest first, the site before a game at the same time. At most <see cref="LobbyTickerLines.MostLines"/>.
    /// </summary>
    public static readonly string NoticesSql = string.Create(
        CultureInfo.InvariantCulture,
        $"""
        SELECT w.game_id, w.starts_at, w.ends_at, w.starts_at <= clock_timestamp() AS running
          FROM game.maintenance_window AS w
         WHERE w.cancelled_at IS NULL
           AND w.ends_at > clock_timestamp()
           AND w.starts_at <= clock_timestamp() + make_interval(secs => $1)
         ORDER BY w.starts_at, w.game_id NULLS FIRST, w.id
         LIMIT {LobbyTickerLines.MostLines}
        """);

    /// <summary>What the lobby history calls a game it does not name ("Game bài"): never told as a game's name here.</summary>
    private static readonly string Unnamed = HistoryWords.ServiceOf(long.MinValue);

    /// <summary>
    /// A game's name as players read it: the lobby history's (HistoryWords.ServiceOf), and for the games it does not name, the project's
    /// own — Lô Đề (302) and the Hitclub and Go88 Lô Đề Siêu Tốc (2303: gameNameConvert's "Lô Đề Siêu Tốc 1 Phút" without its minutes,
    /// T606/GamePlayManager.ts, Go88 :153, Hitclub :154; the lead, 2026-12-18). A game no one names is "Game #id", never a wrong name.
    /// </summary>
    public static string NameOf(short gameId) => gameId switch
    {
        302 => "Lô Đề",
        2303 => "Lô Đề Siêu Tốc",
        _ => HistoryWords.ServiceOf(gameId) is var name && name != Unnamed ? name : $"Game #{gameId}",
    };

    /// <summary>
    /// The ticker's line for a window: the whole site or a game, beginning or running. Never over <see cref="LobbyTickerLines.MostLength"/>:
    /// the shorter form, then none (null), when a name makes it longer.
    /// </summary>
    public static string? TickerLine(MaintenanceNotice notice, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(notice);
        ArgumentNullException.ThrowIfNull(calendar);
        var until = TimeOf(notice.EndsAt, calendar);
        var span = SpanOf(notice.StartsAt, notice.EndsAt, calendar);
        string[] forms = notice switch
        {
            { GameId: null, Running: true } => [$"Hệ thống đang bảo trì đến {until}. Mong bạn thông cảm!", $"Hệ thống đang bảo trì đến {until}."],
            { GameId: null } => [$"Hệ thống sẽ bảo trì {span}. Mong bạn thông cảm!", $"Hệ thống sẽ bảo trì {span}."],
            { GameId: { } game, Running: true } => [$"{NameOf(game)} đang tạm đóng để bảo trì đến {until}.", $"{NameOf(game)} bảo trì đến {until}."],
            { GameId: { } game } => [$"{NameOf(game)} sẽ tạm đóng để bảo trì {span}.", $"{NameOf(game)} bảo trì {span}."],
        };

        return forms.FirstOrDefault(line => line.Length <= LobbyTickerLines.MostLength);
    }

    /// <summary>The ticker's lines for the windows, in their order; a window no form fits is left out.</summary>
    public static IReadOnlyList<string> TickerLines(IEnumerable<MaintenanceNotice> notices, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(notices);
        var lines = new List<string>();
        foreach (var notice in notices)
        {
            if (TickerLine(notice, calendar) is { } line)
            {
                lines.Add(line);
            }
        }

        return lines;
    }

    /// <summary>"HH:mm ngày dd/MM" in the business calendar's zone.</summary>
    private static string TimeOf(DateTimeOffset instant, BusinessCalendar calendar)
    {
        var local = calendar.LocalTimeOf(instant);
        return string.Create(CultureInfo.InvariantCulture, $"{local:HH:mm} ngày {local:dd/MM}");
    }

    /// <summary>"từ HH:mm đến HH:mm ngày dd/MM" within a day, both dates otherwise.</summary>
    private static string SpanOf(DateTimeOffset starts, DateTimeOffset ends, BusinessCalendar calendar)
    {
        var from = calendar.LocalTimeOf(starts);
        var to = calendar.LocalTimeOf(ends);
        return from.Date == to.Date
            ? string.Create(CultureInfo.InvariantCulture, $"từ {from:HH:mm} đến {to:HH:mm} ngày {to:dd/MM}")
            : string.Create(CultureInfo.InvariantCulture, $"từ {from:HH:mm} ngày {from:dd/MM} đến {to:HH:mm} ngày {to:dd/MM}");
    }
}
