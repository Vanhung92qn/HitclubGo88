using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Crowd;
using Platform.Protocol.BauCua.Mini;

namespace Platform.GameHost.Games.BauCua.Mini;

/// <summary>
/// The crowd names Bầu Cua Mini's top shows beside the day's real winners (docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md §7; the owner,
/// 2026-12-26: every game's ranking has them): the shared virtual top (<see cref="CrowdTop"/>) by the game's row of the bot settings —
/// how many race, between what the day's leader ends, the top's own switch —, so the page "Bot &amp; bàn ảo" steers it as every other
/// game's. The day's racers are drawn once from the names as read then, and again when a version of the settings comes; every host and
/// colour shows the same. Without settings from the database (tests, a developer's machine) the real winners stand alone. Thread-safe.
/// </summary>
/// <remarks>
/// 🔴 Display only: the invented amounts are in this one answer (<c>getTopWinnersInfo</c>) and nowhere else — no row, no report, no
/// ledger entry; a real player keeps its real number.
/// </remarks>
internal sealed class BauCuaMiniVirtualTop(BauCuaHistoryStore store, DatabaseWork database, BotSettingsCache settings, BusinessCalendar calendar)
{
    private Kept? _kept;

    /// <summary>What the racers of <paramref name="now"/>'s business day have won by then, best first; none while the top does not show.</summary>
    public async Task<IReadOnlyList<CrowdTopWinner>> StandingsAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (settings.History is not { } history || !CrowdTop.Shows(BauCuaMiniWire.GameId, history, now))
        {
            return [];
        }

        var day = calendar.BusinessDayOf(now);
        if (Volatile.Read(ref _kept) is not { } kept || kept.Day != day || !ReferenceEquals(kept.Settings, history))
        {
            var names = await database.BoundedAsync(store.ReadCrowdIdentitiesAsync, cancellationToken);
            kept = new Kept(day, history, CrowdTop.DayOf(
                BauCuaMiniWire.GameId,
                CrowdTopBoard.Wins,
                day,
                [.. names.Select(name => new CrowdName(name.Id, name.DisplayName, name.CreatedAt))],
                history,
                calendar));
            // Two calls at the day's turn may both read: the same names, the same racers.
            Volatile.Write(ref _kept, kept);
        }

        return CrowdTop.StandingsAt(day, now, kept.Racers, calendar);
    }

    private sealed record Kept(DateOnly Day, BotSettingsHistory Settings, CrowdTopDay Racers);
}
