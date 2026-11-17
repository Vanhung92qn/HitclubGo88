using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Live.Money;
using Platform.Infrastructure.Games.TaiXiu.Live;

namespace Platform.GameHost.Games.TaiXiu.Live;

/// <summary>One racer of a day's virtual top: a crowd name, the total it ends the day with, and how late it gets there.</summary>
internal sealed record TaiXiuLiveRacer(long PlayerId, string DisplayName, long Total, double Pace);

/// <summary>
/// The day's winners board (1960 <c>t: "BET"</c>, "Xếp Hạng / Tiền Thắng") as the virtual table fills it beside the real winners
/// (docs/THIET-KE-TAI-XIU-LIVE.md §15; the owner, 2026-11-13: a virtual board, its leader ending the day between 200 and 800 million): Sun Rồng's
/// virtual top. The names are those the bot layer gives game 305's top for the day (Crowd:Uses:305:Racers), never among its guests that day.
/// </summary>
/// <remarks>
/// 🔴 The owner's rule, as Sicbo's and Sun Rồng's: the invented amounts appear ONLY in this game's board (1960), never in chat, history, reports or
/// anything persisted. No row is written; a real player keeps its real amount. Its own switch (<see cref="TaiXiuLiveBotOptions.VirtualTopEnabled"/>)
/// takes them off the board alone.
/// </remarks>
internal sealed class TaiXiuLiveVirtualTop(
    TaiXiuLiveCrowdStore store, DatabaseWork database, CrowdTimeline uses, BusinessCalendar calendar, IBotKnobs? knobs = null)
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
    private const ulong RacerSalt = 0x7305_70F0_0000_0001UL;
    private const ulong WobbleSalt = 0x7305_70F0_0000_0002UL;

    // The day's audience is summed in steps this long (BotAudience's curve moves slowly).
    private static readonly TimeSpan Step = TimeSpan.FromMinutes(5);

    private static readonly CrowdRace Race = new(RacerSalt, Racers, LeastLeaderTotal, MostLeaderTotal, Decay, TotalSpread, EarliestPace, LatestPace);

    private Today? _today;

    /// <summary>
    /// Whether the board shows the racers at <paramref name="now"/>: the options' switch; with the bot settings (docs/THIET-KE-QUAN-LY-BOT.md §3.3),
    /// their top of the business day (a change waits for the next day) while the table is mounted and its bots are shown now.
    /// </summary>
    public bool Shows(TaiXiuLiveBotOptions bots, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(bots);
        var onDay = knobs?.OnDay(TaiXiuLiveNarrator.GameId, calendar.BusinessDayOf(now), calendar);
        return LiveBotKnobs.TopOn(onDay, knobs?.Now(TaiXiuLiveNarrator.GameId), bots.Enabled, bots.VirtualTopEnabled);
    }

    /// <summary>
    /// The virtual winners at <paramref name="now"/>, best first: the day's racers that have won something — their leader's range and the day's
    /// weighting those of the bot settings in force when the business day began, if the host has them.
    /// </summary>
    public async Task<IReadOnlyList<LiveWinner>> StandingsAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var day = calendar.BusinessDayOf(now);
        var onDay = knobs?.OnDay(TaiXiuLiveNarrator.GameId, day, calendar);
        var (least, most) = LiveBotKnobs.Leader(onDay, LeastLeaderTotal, MostLeaderTotal);
        var racers = Volatile.Read(ref _today) is { } today && today.Day == day && today.Least == least && today.Most == most
            ? today.Racers
            : await RacersAsync(day, least, most, cancellationToken);
        var start = calendar.StartOf(day);
        var share = DayShare(start, calendar.StartOf(day.AddDays(1)), now, calendar.TimeZone, onDay);
        return Standings(day, racers, share, (long)((now - start) / TimeSpan.FromMinutes(1)));
    }

    /// <summary>What each racer has won when <paramref name="share"/> of the day's audience has gone by, in whole thousands, best first (ties by id).</summary>
    public static IReadOnlyList<LiveWinner> Standings(DateOnly day, IReadOnlyList<TaiXiuLiveRacer> racers, double share, long minute)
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
    /// The board's <paramref name="count"/> best of the real winners and the racers together, by amount, ties by player id, ranked from 1 — a real
    /// player with its real amount.
    /// </summary>
    public static IReadOnlyList<LiveWinner> Ranked(IReadOnlyList<LiveWinner> winners, IReadOnlyList<LiveWinner> racers, int count)
    {
        ArgumentNullException.ThrowIfNull(winners);
        ArgumentNullException.ThrowIfNull(racers);
        return [.. winners.Concat(racers).OrderByDescending(winner => winner.Amount).ThenBy(winner => winner.PlayerId).Take(count)];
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
            var stretch = (BotAudience.Count(TaiXiuLiveNarrator.GameId, from, zone, onDay) + BotAudience.Count(TaiXiuLiveNarrator.GameId, to, zone, onDay))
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

    private async Task<IReadOnlyList<TaiXiuLiveRacer>> RacersAsync(DateOnly day, long leastLeader, long mostLeader, CancellationToken cancellationToken)
    {
        var crowd = await database.BoundedAsync(store.ReadCrowdNamesAsync, cancellationToken);
        var names = crowd.ToDictionary(name => name.PlayerId, name => name.DisplayName);
        // Racers are drawn per business day: any instant of it gives the day's.
        IReadOnlyList<TaiXiuLiveGuestName> drawn =
        [
            .. CrowdNames.InUse(
                    [.. crowd.Select(name => new CrowdIdentity(name.PlayerId, name.CreatedAt))],
                    TaiXiuLiveNarrator.GameId,
                    CrowdUseKind.Racers,
                    calendar.StartOf(day),
                    uses,
                    calendar)
                .Select(identity => new TaiXiuLiveGuestName(identity.Id, names[identity.Id])),
        ];
        IReadOnlyList<TaiXiuLiveRacer> racers =
        [
            .. (Race with { LeastLeaderTotal = leastLeader, MostLeaderTotal = mostLeader })
                .RacersOf(day, drawn, racer => racer.PlayerId, uses.OfDay(TaiXiuLiveNarrator.GameId, day, calendar)?.Racers ?? 0)
                .Select(racer => new TaiXiuLiveRacer(racer.Name.PlayerId, racer.Name.DisplayName, racer.Total, racer.Pace)),
        ];
        // Two calls at the day's turn may both read: the same names, the same racers.
        Volatile.Write(ref _today, new Today(day, leastLeader, mostLeader, racers));
        return racers;
    }

    private static double Uniform(ulong a, ulong b, ulong c) =>
        (BotPresence.Mix(BotPresence.Mix(BotPresence.Mix(a) ^ b) ^ c) >> 11) * (1.0 / (1UL << 53));

    private sealed record Today(DateOnly Day, long Least, long Most, IReadOnlyList<TaiXiuLiveRacer> Racers);
}
