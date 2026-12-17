using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.C5;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.XocDia.C5;

/// <summary>One racer of a day's virtual top: a crowd name, the total it ends the day with, and how late it gets there.</summary>
internal sealed record XocDiaC5Racer(long PlayerId, string DisplayName, long Total, double Pace);

/// <summary>
/// The day's top winners a C5 Xóc Đĩa page shows beside the real ones in its "Xếp hạng" (the owner's XC6, 2026-11-17, as every live page: the real
/// winners of the day and 20 racers): Bầu Cua Live's way, 20 racers a day, the day's leader ending it with 200–800 million. The names are those the
/// bot layer gives the version's top for the day (<c>Crowd:Uses:{gid}:Racers</c>), never among its guests that day.
/// </summary>
/// <remarks>
/// Synchronous and read from memory: the names are the crowd's as the roster last read them (every 5 minutes). The core's C5 ranking (C5Ranking,
/// live-core-7: <c>GET /api100/gameapi/public/ranking?gameId={gid}</c> on the game host) asks it as the game's <see cref="IC5VirtualRacers"/>,
/// merges it with the day's real winners, ranks and cuts.
/// <para>🔴 The invented amounts appear ONLY in this game's ranking answer, never in chat, history, reports or anything persisted. No row is
/// written; a real player keeps its real amount.</para>
/// </remarks>
internal sealed class XocDiaC5VirtualTop<TVersion>(
    XocDiaC5BotOptions<TVersion> options, XocDiaC5Crowd<TVersion> crowd, BusinessCalendar calendar, IBotKnobs? knobs = null)
    : IC5VirtualRacers
    where TVersion : IXocDiaC5Version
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

    /// <summary>Amounts in whole thousands: a thousand reads as a person's total.</summary>
    private const long SmallestStep = 1_000;

    private const ulong RacerSalt = 0x0C5D_1A00_0321_70F1UL;
    private const ulong WobbleSalt = 0x0C5D_1A00_0321_70F2UL;

    // The day's audience is summed in steps this long (BotAudience's curve moves slowly).
    private static readonly TimeSpan Step = TimeSpan.FromMinutes(5);

    private static readonly CrowdRace Race = new(RacerSalt ^ (ulong)TVersion.Table.GameId, Racers, LeastLeaderTotal, MostLeaderTotal, Decay, TotalSpread, EarliestPace, LatestPace);

    public bool Enabled => options.VirtualTopEnabled;

    public short GameId => TVersion.Table.GameId;

    /// <summary>The day's racers as the core's ranking takes them: each name and what it has won so far (none while off).</summary>
    public IReadOnlyList<C5Racer> RacersOf(DateOnly businessDay, DateTimeOffset now) =>
        [.. StandingsAt(businessDay, now).Select(winner => new C5Racer(winner.DisplayName, winner.Amount))];

    /// <summary>The virtual top winners of <paramref name="day"/> at <paramref name="now"/>, best first; none while off or before the names were read.</summary>
    public IReadOnlyList<LiveWinner> StandingsAt(DateOnly day, DateTimeOffset now)
    {
        // The top switch in force now rules (docs/THIET-KE-QUAN-LY-BOT.md §3.3), a game whose bots are hidden showing none; the leader's range
        // goes by the business day's settings (a change of it waits for the next day: the amounts never jump).
        var onDay = knobs?.OnDay(GameId, day, calendar);
        if (!LiveBotKnobs.TopOn(knobs?.Now(GameId), options.Enabled, Enabled))
        {
            return [];
        }

        var start = calendar.StartOf(day);
        var share = DayShare(GameId, start, calendar.StartOf(day.AddDays(1)), now, calendar.TimeZone, LiveBotKnobs.DayShape(onDay));
        var (least, most) = LiveBotKnobs.Leader(onDay, LeastLeaderTotal, MostLeaderTotal);
        return Standings(day, RacersOf(day, crowd.RacersOn(day), crowd.RacersADayOn(day), least, most), share, (long)((now - start) / TimeSpan.FromMinutes(1)));
    }

    /// <summary>What each racer has won when <paramref name="share"/> of the day's audience has gone by, in whole thousands, best first (ties by id).</summary>
    public static IReadOnlyList<LiveWinner> Standings(DateOnly day, IReadOnlyList<XocDiaC5Racer> racers, double share, long minute)
    {
        ArgumentNullException.ThrowIfNull(racers);
        var winners = new List<LiveWinner>(racers.Count);
        foreach (var racer in racers)
        {
            var wobble = 1 + (Wobble * ((2 * Uniform((ulong)day.DayNumber ^ WobbleSalt, (ulong)racer.PlayerId, (ulong)minute)) - 1));
            var won = (long)(racer.Total * Math.Pow(Math.Clamp(share, 0, 1), racer.Pace) * wobble) / SmallestStep * SmallestStep;
            if (won > 0)
            {
                winners.Add(new LiveWinner(racer.PlayerId, racer.DisplayName, won));
            }
        }

        return [.. winners.OrderByDescending(winner => winner.Amount).ThenBy(winner => winner.PlayerId)];
    }

    /// <summary>The share of the business day gone by at <paramref name="now"/>, weighted by the game's audience: rising fastest in the evening.</summary>
    public static double DayShare(short gameId, DateTimeOffset dayStart, DateTimeOffset dayEnd, DateTimeOffset now, TimeZoneInfo zone, BotGameSettings? onDay = null)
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
            var stretch = (BotAudience.Count(gameId, from, zone, onDay) + BotAudience.Count(gameId, to, zone, onDay)) * (to - from).TotalSeconds;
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

    /// <summary>The day's racers among the names <paramref name="drawn"/> for it: what each ends the day with and how late (pure; the same on every host).</summary>
    internal static IReadOnlyList<XocDiaC5Racer> RacersOf(
        DateOnly day, IReadOnlyList<XocDiaC5Guest> drawn, long expected, long leastLeader = LeastLeaderTotal, long mostLeader = MostLeaderTotal)
    {
        ArgumentNullException.ThrowIfNull(drawn);
        return [.. (Race with { LeastLeaderTotal = leastLeader, MostLeaderTotal = mostLeader }).RacersOf(day, drawn, name => name.PlayerId, expected)
            .Select(racer => new XocDiaC5Racer(racer.Name.PlayerId, racer.Name.DisplayName, racer.Total, racer.Pace))];
    }

    private static double Uniform(ulong a, ulong b, ulong c) =>
        (BotPresence.Mix(BotPresence.Mix(BotPresence.Mix(a) ^ b) ^ c) >> 11) * (1.0 / (1UL << 53));
}
