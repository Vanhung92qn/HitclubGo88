using Games.XocDia.Live;
using Npgsql;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.XocDia.Live;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.XocDia.Live;

/// <summary>One racer of a day's virtual top: a crowd name, the total it ends the day with, and how late it gets there.</summary>
internal sealed record XocDiaLiveRacer(long PlayerId, string DisplayName, long Total, double Pace);

/// <summary>
/// The day's top winners Xóc Đĩa Live's table shows beside the real ones in its "BET" ranking (1960; docs/THIET-KE-XOC-DIA-LIVE.md §9.5) — Tài Xỉu
/// Live's virtual top for the same page, Sun Rồng's and Aviator's way: 20 racers a day, the leader ending it with 200–800 million (the owner's range,
/// approved for 305 and applied to both Sunwin pages). The names are those the bot layer gives game 306's top for the day (Crowd:Uses:306:Racers),
/// never among its guests that day.
/// </summary>
/// <remarks>
/// 🔴 The owner's rule, as Sicbo's: the invented amounts appear ONLY in this game's ranking answer (1960 "BET"), never in chat, history, reports or anything
/// persisted. No row is written; a real player keeps its real amount. Its own switch (<see cref="XocDiaLiveBotOptions.VirtualTopEnabled"/>) takes them
/// off the board alone.
/// </remarks>
internal sealed class XocDiaLiveVirtualTop(
    NpgsqlDataSource dataSource, DatabaseWork database, CrowdTimeline uses, BusinessCalendar calendar, IBotKnobs? knobs = null)
{
    /// <summary>The most racers of a day.</summary>
    public const int Racers = 20;

    /// <summary>The least the day's leader ends the day with.</summary>
    public const long LeastLeaderTotal = 200_000_000;

    /// <summary>The most the day's leader ends the day with.</summary>
    public const long MostLeaderTotal = 800_000_000;

    private const double Decay = 0.7;
    private const double TotalSpread = 0.15;
    private const double EarliestPace = 0.6;
    private const double LatestPace = 1.6;
    private const double Wobble = 0.03;

    private const long SmallestChip = 1_000;
    private const ulong RacerSalt = 0x0D1A_0306_70F0_0001UL;
    private const ulong WobbleSalt = 0x0D1A_0306_70F0_0002UL;

    // The day's audience is summed in steps this long (BotAudience's curve moves slowly).
    private static readonly TimeSpan Step = TimeSpan.FromMinutes(5);

    private static readonly CrowdRace Race = new(RacerSalt, Racers, LeastLeaderTotal, MostLeaderTotal, Decay, TotalSpread, EarliestPace, LatestPace);

    private Today? _today;

    /// <summary>
    /// Whether the "BET" ranking shows the racers at <paramref name="now"/>: the options' switch; with the bot settings (docs/THIET-KE-QUAN-LY-BOT.md
    /// §3.3), their top of the business day (a change waits for the next day) while the table is mounted and its bots are shown now.
    /// </summary>
    public bool Shows(XocDiaLiveBotOptions bots, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(bots);
        var onDay = knobs?.OnDay(XocDiaLiveRules.LiveGameId, calendar.BusinessDayOf(now), calendar);
        return LiveBotKnobs.TopOn(onDay, knobs?.Now(XocDiaLiveRules.LiveGameId), bots.Enabled, bots.VirtualTopEnabled);
    }

    /// <summary>
    /// The virtual top winners at <paramref name="now"/>, best first: the day's racers that have won something — their leader's range and the day's
    /// weighting those of the bot settings in force when the business day began, if the host has them.
    /// </summary>
    public async Task<IReadOnlyList<LiveWinner>> StandingsAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var day = calendar.BusinessDayOf(now);
        var onDay = knobs?.OnDay(XocDiaLiveRules.LiveGameId, day, calendar);
        var (least, most) = LiveBotKnobs.Leader(onDay, LeastLeaderTotal, MostLeaderTotal);
        var racers = Volatile.Read(ref _today) is { } today && today.Day == day && today.Least == least && today.Most == most
            ? today.Racers
            : await RacersAsync(day, least, most, cancellationToken);
        var start = calendar.StartOf(day);
        var share = DayShare(start, calendar.StartOf(day.AddDays(1)), now, calendar.TimeZone, onDay);
        return Standings(day, racers, share, (long)((now - start) / TimeSpan.FromMinutes(1)));
    }

    /// <summary>What each racer has won when <paramref name="share"/> of the day's audience has gone by, in whole thousands, best first (ties by id).</summary>
    public static IReadOnlyList<LiveWinner> Standings(DateOnly day, IReadOnlyList<XocDiaLiveRacer> racers, double share, long minute)
    {
        ArgumentNullException.ThrowIfNull(racers);
        var winners = new List<LiveWinner>(racers.Count);
        foreach (var racer in racers)
        {
            var wobble = 1 + (Wobble * ((2 * Uniform((ulong)day.DayNumber ^ WobbleSalt, (ulong)racer.PlayerId, (ulong)minute)) - 1));
            var won = (long)(racer.Total * Math.Pow(Math.Clamp(share, 0, 1), racer.Pace) * wobble) / SmallestChip * SmallestChip;
            if (won > 0)
            {
                winners.Add(new LiveWinner(racer.PlayerId, racer.DisplayName, won));
            }
        }

        return [.. winners.OrderByDescending(winner => winner.Amount).ThenBy(winner => winner.PlayerId)];
    }

    /// <summary>
    /// The share of the business day gone by at <paramref name="now"/>, weighted by the game's audience: rising fastest in the evening — by the day of
    /// the settings in force when the day began (<paramref name="onDay"/>), else the seed's.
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

        double gone = 0;
        double whole = 0;
        for (var from = dayStart; from < dayEnd; from += Step)
        {
            var to = from + Step < dayEnd ? from + Step : dayEnd;
            var stretch = (BotAudience.Count(XocDiaLiveRules.LiveGameId, from, zone, onDay) + BotAudience.Count(XocDiaLiveRules.LiveGameId, to, zone, onDay))
                * (to - from).TotalSeconds;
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

    private async Task<IReadOnlyList<XocDiaLiveRacer>> RacersAsync(DateOnly day, long leastLeader, long mostLeader, CancellationToken cancellationToken)
    {
        var store = new XocDiaLiveCrowdStore(dataSource);
        var crowd = await database.BoundedAsync(store.ReadCrowdNamesAsync, cancellationToken);
        var names = crowd.ToDictionary(name => name.Id, name => name.DisplayName);
        // Racers are drawn per business day: any instant of it gives the day's.
        IReadOnlyList<XocDiaLiveGuest> drawn =
        [
            .. CrowdNames.InUse([.. crowd.Select(name => name.Identity)], XocDiaLiveRules.LiveGameId, CrowdUseKind.Racers, calendar.StartOf(day), uses, calendar)
                .Select(identity => new XocDiaLiveGuest(identity.Id, names[identity.Id])),
        ];
        var racers = RacersOf(day, drawn, uses.OfDay(XocDiaLiveRules.LiveGameId, day, calendar)?.Racers ?? 0, leastLeader, mostLeader);
        // Two calls at the day's turn may both read: the same names, the same racers.
        Volatile.Write(ref _today, new Today(day, leastLeader, mostLeader, racers));
        return racers;
    }

    /// <summary>The day's racers among the names <paramref name="drawn"/> for it: what each ends the day with and how late (pure; the same on every host).</summary>
    internal static IReadOnlyList<XocDiaLiveRacer> RacersOf(
        DateOnly day, IReadOnlyList<XocDiaLiveGuest> drawn, long expected, long leastLeader = LeastLeaderTotal, long mostLeader = MostLeaderTotal)
    {
        ArgumentNullException.ThrowIfNull(drawn);
        return [.. (Race with { LeastLeaderTotal = leastLeader, MostLeaderTotal = mostLeader }).RacersOf(day, drawn, guest => guest.PlayerId, expected)
            .Select(racer => new XocDiaLiveRacer(racer.Name.PlayerId, racer.Name.DisplayName, racer.Total, racer.Pace))];
    }

    private static double Uniform(ulong a, ulong b, ulong c) =>
        (BotPresence.Mix(BotPresence.Mix(BotPresence.Mix(a) ^ b) ^ c) >> 11) * (1.0 / (1UL << 53));

    private sealed record Today(DateOnly Day, long Least, long Most, IReadOnlyList<XocDiaLiveRacer> Racers);
}
