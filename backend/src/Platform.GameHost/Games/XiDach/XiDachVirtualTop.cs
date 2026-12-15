using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.XiDach;

namespace Platform.GameHost.Games.XiDach;

/// <summary>One racer of a day's virtual top: a crowd name, the total it ends the day with, and how late it gets there.</summary>
/// <param name="Pace">Above 1, it wins late in the day; below 1, early: racers overtake one another as the day goes.</param>
internal sealed record XiDachRacer(long PlayerId, string DisplayName, long Total, double Pace);

/// <summary>
/// The day's top winners shown beside the real ones (docs/THIET-KE-XI-HOANG-GIA.md §19.3, the owner's Q29: as Baccarat's — BaccaratVirtualTop): the
/// leader ends the day at about 300 million to a billion, the k-th about the leader's × k^-1.2, a real player ranked among them by amount.
/// Display only (<see cref="XiDachBotOptions.VirtualTopEnabled"/>): the crowd's names the bot layer gives game 422's top for the business day
/// (<see cref="CrowdNames"/>, Crowd:Uses:422:Racers) — never seated as guests that day —, at most <see cref="Racers"/> of them, each heading for
/// its own day's total along the day's shape (<see cref="BotAudience.OfDay"/>: the evening counts most), a little up and down from minute to
/// minute. A pure function of the day and the time over the day's names, read once a day: no row is written, every host shows the same.
/// </summary>
/// <remarks>
/// 🔴 As Baccarat's and Sicbo's: the invented amounts appear ONLY in Xì Hoàng Gia's top answer (<c>getTopWinnersInfo</c>, XiDachHoangGiaRest) — never in
/// chat, announcements, other rankings, history, reports or anything persisted. A real player always keeps its real amount.
/// </remarks>
/// <param name="gameId">The version's gid: its line of the crowd's split and its bot settings.</param>
internal sealed class XiDachVirtualTop(
    XiDachRoundStore store, short gameId, DatabaseWork database, BusinessCalendar calendar, CrowdTimeline uses, IBotKnobs? knobs = null, XiDachBotOptions? bots = null)
{
    /// <summary>The racers of a day: at most this many.</summary>
    public const int Racers = 20;

    public const long LeastLeaderTotal = 300_000_000;

    public const long MostLeaderTotal = 1_000_000_000;

    /// <summary>The k-th racer heads for the leader's total × k^-Decay.</summary>
    public const double Decay = 1.2;

    public const double TotalSpread = 0.15;

    public const double EarliestPace = 0.6;

    public const double LatestPace = 1.6;

    /// <summary>How far a racer's amount moves from minute to minute about its path (× 1 ± this).</summary>
    public const double Wobble = 0.03;

    /// <summary>The amounts' unit: whole thousands, as the table's chips.</summary>
    public const long Unit = 1_000;

    private static readonly TimeSpan Step = TimeSpan.FromMinutes(5);

    private const ulong RacerSalt = 0x5D1D_A422_0000_0001UL;
    private const ulong WobbleSalt = 0x5D1D_A422_0000_0002UL;

    private static readonly CrowdRace Race = new(RacerSalt, Racers, LeastLeaderTotal, MostLeaderTotal, Decay, TotalSpread, EarliestPace, LatestPace);

    private Today? _today;

    /// <summary>The virtual top winners at <paramref name="now"/>, best first: the day's racers that have won something.</summary>
    public async Task<IReadOnlyList<XiDachDayWinner>> StandingsAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        // The top off now — the bot settings' switch, or the option without them — or the game's bots hidden: no racer shows, the real
        // winners do.
        if (!Shows())
        {
            return [];
        }

        var day = calendar.BusinessDayOf(now);

        // The leader's range and the day's shape as the settings stood when the day began (docs/THIET-KE-QUAN-LY-BOT.md §3.1): a change
        // applies from the next day, and a day's racers never jump.
        var onDay = knobs?.OnDay(gameId, day, calendar);
        var race = RaceOn(onDay);
        var racers = Volatile.Read(ref _today) is { } today && today.Day == day && today.Race == race
            ? today.Racers
            : await RacersAsync(day, race, cancellationToken);
        var start = calendar.StartOf(day);
        var share = DayShare(start, calendar.StartOf(day.AddDays(1)), now, calendar.TimeZone, onDay);
        return Standings(day, racers, share, (long)((now - start) / TimeSpan.FromMinutes(1)));
    }

    private async Task<IReadOnlyList<XiDachRacer>> RacersAsync(DateOnly day, CrowdRace race, CancellationToken cancellationToken)
    {
        var crowd = await database.BoundedAsync(store.ReadCrowdNamesAsync, cancellationToken);
        var racers = RacersOf(day, NamesOf(gameId, day, crowd, uses, calendar), uses.OfDay(gameId, day, calendar)?.Racers ?? 0, race);
        Volatile.Write(ref _today, new Today(day, race, racers));
        return racers;
    }

    /// <summary>The names <paramref name="day"/>'s racers are drawn from, in id order: those CrowdNames gives the top of game <paramref name="gameId"/> that day; none without a Racers line.</summary>
    public static IReadOnlyList<XiDachCrowdName> NamesOf(short gameId, DateOnly day, IReadOnlyList<XiDachCrowdName> crowd, CrowdTimeline uses, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(crowd);
        ArgumentNullException.ThrowIfNull(uses);
        ArgumentNullException.ThrowIfNull(calendar);
        if (uses.OfDay(gameId, day, calendar) is not { Racers: > 0 })
        {
            return [];
        }

        var racing = CrowdNames.InUse(
                [.. crowd.Select(name => new CrowdIdentity(name.PlayerId, name.CreatedAt))], gameId, CrowdUseKind.Racers, calendar.StartOf(day), uses, calendar)
            .Select(identity => identity.Id)
            .ToHashSet();
        return [.. crowd.Where(name => racing.Contains(name.PlayerId))];
    }

    /// <summary>The racers of <paramref name="day"/> among <paramref name="names"/>: <see cref="Racers"/> at most, the first the leader, each with what its own hash draws.</summary>
    public static IReadOnlyList<XiDachRacer> RacersOf(DateOnly day, IReadOnlyList<XiDachCrowdName> names, long expected, CrowdRace? race = null) =>
        [.. (race ?? Race).RacersOf(day, names, name => name.PlayerId, expected).Select(racer => new XiDachRacer(racer.Name.PlayerId, racer.Name.DisplayName, racer.Total, racer.Pace))];

    /// <summary>
    /// What each racer has won when <paramref name="share"/> of the day has gone by, at the day's minute <paramref name="minute"/>: its total ×
    /// share^pace, moved by <see cref="Wobble"/> for the minute, in whole thousands — the racers with something to show, best first.
    /// </summary>
    public static IReadOnlyList<XiDachDayWinner> Standings(DateOnly day, IReadOnlyList<XiDachRacer> racers, double share, long minute)
    {
        ArgumentNullException.ThrowIfNull(racers);
        var winners = new List<XiDachDayWinner>(racers.Count);
        foreach (var racer in racers)
        {
            var wobble = 1 + (Wobble * ((2 * Uniform((ulong)day.DayNumber ^ WobbleSalt, (ulong)racer.PlayerId, (ulong)minute)) - 1));
            var won = (long)(racer.Total * Math.Pow(Math.Clamp(share, 0, 1), racer.Pace) * wobble) / Unit * Unit;
            if (won > 0)
            {
                winners.Add(new XiDachDayWinner(racer.PlayerId, racer.DisplayName, won));
            }
        }

        return [.. winners.OrderByDescending(winner => winner.Net).ThenBy(winner => winner.PlayerId)];
    }

    /// <summary>
    /// The share of the business day [<paramref name="dayStart"/>, <paramref name="dayEnd"/>) gone by at <paramref name="now"/>, weighted by the day's
    /// shape — the game's own under its bot settings as the day began (<paramref name="onDay"/>), shown whatever its bots were then.
    /// </summary>
    public static double DayShare(DateTimeOffset dayStart, DateTimeOffset dayEnd, DateTimeOffset now, TimeZoneInfo zone, BotGameSettings? onDay = null)
    {
        ArgumentNullException.ThrowIfNull(zone);
        if (now <= dayStart)
        {
            return 0;
        }

        if (now >= dayEnd)
        {
            return 1;
        }

        var shape = onDay is null ? null : onDay with { Visible = true };
        double gone = 0;
        double whole = 0;
        for (var from = dayStart; from < dayEnd; from += Step)
        {
            var to = from + Step < dayEnd ? from + Step : dayEnd;
            var stretch = (BotAudience.DayOf(shape, from, zone) + BotAudience.DayOf(shape, to, zone)) * (to - from).TotalSeconds;
            whole += stretch;
            if (now >= to)
            {
                gone += stretch;
            }
            else if (now > from)
            {
                gone += stretch * ((now - from) / (to - from));
            }
        }

        return whole > 0 ? gone / whole : 0;
    }

    /// <summary>
    /// Whether the top shows its racers now (docs/THIET-KE-QUAN-LY-BOT.md §3.3): the bot settings' <see cref="BotGameSettings.TopOn"/> while
    /// the game shows its bots, or <see cref="XiDachBotOptions.VirtualTopEnabled"/> without them — read at each answer, so the admin's switch
    /// applies at once.
    /// </summary>
    public bool Shows()
    {
        var configured = bots?.VirtualTopEnabled ?? true;
        return knobs?.Now(gameId) is { } now ? now.Visible && (now.TopOn ?? configured) : configured;
    }

    /// <summary>
    /// The race of a day under the bot settings as they stood when it began (<paramref name="onDay"/>): the leader between their
    /// <see cref="BotGameSettings.LeaderLeast"/> and <see cref="BotGameSettings.LeaderMost"/>; without them, between
    /// <see cref="LeastLeaderTotal"/> and <see cref="MostLeaderTotal"/>.
    /// </summary>
    internal static CrowdRace RaceOn(BotGameSettings? onDay) =>
        onDay is null
            ? Race
            : Race with { LeastLeaderTotal = onDay.LeaderLeast ?? LeastLeaderTotal, MostLeaderTotal = onDay.LeaderMost ?? MostLeaderTotal };

    private static double Uniform(ulong a, ulong b, ulong c) =>
        (BotPresence.Mix(BotPresence.Mix(BotPresence.Mix(a) ^ b) ^ c) >> 11) * (1.0 / (1UL << 53));

    private sealed record Today(DateOnly Day, CrowdRace Race, IReadOnlyList<XiDachRacer> Racers);
}
