using System.Collections.Concurrent;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.LoDe;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.LoDe.Classic;

/// <summary>
/// The virtual winners Lô Đề's ranking (gid 302) shows beside the real ones (docs/THIET-KE-LO-DE.md §19; owner 2026-10-29:
/// "Chưa có bảng xếp hạng ảo"): Lô Đề Nhanh's racers (<see cref="LoDeVirtualTop.RacersOf"/>: the crowd's names CrowdNames gives
/// game 302's top for the day — Crowd:Uses:302:Racers —, the leader ending at 300 million to a billion) on the state lottery's
/// calendar. Each racer won on one station of its day (its own hash) and shows its whole total once that station's sheet is
/// kept — a lottery's win comes with its result, at once —; every station of a day gone by. Display-only: no row is written,
/// every host shows the same, the invented amounts in this ranking only (<see cref="LoDeVirtualTop"/>'s remarks). Thread-safe.
/// </summary>
/// <param name="topOn">The top's switch as configured: the bot settings' stands in for it.</param>
/// <param name="knobs">
/// The game's bot settings in force (docs/THIET-KE-QUAN-LY-BOT.md §3.3): their switch, and a day's leader range as it stood when the
/// business day began; where they say nothing, the option and the family's constants.
/// </param>
internal sealed class LoDeClassicVirtualTop(
    LoDeHistoryStore history, LoDeClassicStore classic, DatabaseWork database, BusinessCalendar calendar, CrowdTimeline uses, bool topOn = true, IBotKnobs? knobs = null)
{
    // The days around the newest asked whose racers this host keeps: a ranking asks for today or yesterday (LC:147).
    private const int KeptDays = 8;

    private const ulong StationSalt = 0x10DE_3020_0000_0001UL;

    private readonly ConcurrentDictionary<DateOnly, (long Least, long Most, IReadOnlyList<LoDeRacer> Racers)> _racers = new();

    /// <summary>
    /// Whether the ranking shows the racers now: the bot settings' switch, or the option's — read at each answer — and the game showing
    /// its bots.
    /// </summary>
    public bool Shows => knobs?.Now(LoDeClassicOptions.GameId) is { } now ? (now.TopOn ?? topOn) && now.Visible : topOn;

    /// <summary>
    /// <paramref name="day"/>'s virtual winners as of <paramref name="now"/>, best first: every racer of a day gone by; today, those
    /// whose station's sheet is kept; none of a day to come.
    /// </summary>
    public async Task<IReadOnlyList<LoDeStationWinner>> StandingsAsync(DateOnly day, IReadOnlyList<LoDeStation> stations, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(stations);
        var today = calendar.BusinessDayOf(now);
        if (day > today || knobs?.Now(LoDeClassicOptions.GameId) is { Visible: false })
        {
            return [];
        }

        var racers = await RacersAsync(day, cancellationToken);
        if (racers.Count == 0)
        {
            return [];
        }

        IReadOnlySet<string>? kept = null;
        if (day == today)
        {
            kept = (await database.BoundedAsync(ct => classic.ReadSheetsOfDayAsync(day, ct), cancellationToken))
                .Select(sheet => sheet.Station)
                .ToHashSet(StringComparer.Ordinal);
        }

        return Standings(day, racers, stations, kept);
    }

    /// <summary>
    /// The winners among <paramref name="racers"/> of <paramref name="day"/>: each on the station its hash names among the
    /// <paramref name="stations"/> drawing that day (in code order), its whole total in whole thousands — when
    /// <paramref name="kept"/> is given, only those whose station is in it —, best first (ties by id).
    /// </summary>
    public static IReadOnlyList<LoDeStationWinner> Standings(DateOnly day, IReadOnlyList<LoDeRacer> racers, IReadOnlyList<LoDeStation> stations, IReadOnlySet<string>? kept)
    {
        ArgumentNullException.ThrowIfNull(racers);
        ArgumentNullException.ThrowIfNull(stations);
        var drawing = stations.Where(station => station.DrawsOn(day)).OrderBy(station => station.Code, StringComparer.Ordinal).ToList();
        if (drawing.Count == 0)
        {
            return [];
        }

        var winners = new List<LoDeStationWinner>(racers.Count);
        foreach (var racer in racers)
        {
            var station = drawing[(int)(BotPresence.Mix(BotPresence.Mix((ulong)day.DayNumber ^ StationSalt) ^ (ulong)racer.PlayerId) % (ulong)drawing.Count)];
            var won = racer.Total / LoDeVirtualTop.Unit * LoDeVirtualTop.Unit;
            if (won > 0 && (kept is null || kept.Contains(station.Code)))
            {
                winners.Add(new LoDeStationWinner(racer.PlayerId, racer.DisplayName, won, station.Code));
            }
        }

        return [.. winners.OrderByDescending(winner => winner.Net).ThenBy(winner => winner.PlayerId)];
    }

    private async Task<IReadOnlyList<LoDeRacer>> RacersAsync(DateOnly day, CancellationToken cancellationToken)
    {
        var (least, most) = LoDeVirtualTop.LeaderOf(knobs?.OnDay(LoDeClassicOptions.GameId, day, calendar));
        if (_racers.TryGetValue(day, out var known) && known.Least == least && known.Most == most)
        {
            return known.Racers;
        }

        var crowd = await database.BoundedAsync(history.ReadCrowdNamesAsync, cancellationToken);
        var names = LoDeVirtualTop.NamesOf(LoDeClassicOptions.GameId, day, crowd, uses, calendar);
        var racers = LoDeVirtualTop.RacersOf(
            LoDeClassicOptions.GameId, day, names, uses.OfDay(LoDeClassicOptions.GameId, day, calendar)?.Racers ?? 0, least, most);
        // Two calls of one day may both read: the same names, the same racers.
        _racers[day] = (least, most, racers);
        foreach (var other in _racers.Keys.Where(other => Math.Abs(other.DayNumber - day.DayNumber) > KeptDays).ToList())
        {
            _racers.TryRemove(other, out _);
        }

        return racers;
    }
}
