using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Volta;

/// <summary>One racer of a day's virtual top: a crowd name, the total it ends the day with, and how late it gets there.</summary>
internal sealed record VoltaRacer(long PlayerId, string DisplayName, long Total, double Pace);

/// <summary>
/// The day's top winners a Volta page shows beside the real ones in its "BXH" (docs/THIET-KE-VOLTA.md §B.5.9; Q-V9: as the other live pages — the
/// day's real winners and 20 racers, the day's leader ending it with 200–800 million). The names are those the bot layer gives the version's top
/// for the day, never among its guests that day.
/// </summary>
/// <remarks>
/// Synchronous and read from memory: the names are the crowd's as <see cref="VoltaCrowdRoster"/> last read them. The version's ranking merges it with
/// the day's real winners (<see cref="Ranked"/>), ranks and cuts to the page's rows.
/// <para>
/// 🔴 The invented amounts appear ONLY in the ranking answer, never in chat, history, reports or anything persisted. No row is written; a real
/// player keeps its real amount.
/// </para>
/// </remarks>
internal sealed class VoltaVirtualTop(VoltaCrowd crowd, BusinessCalendar calendar, IBotKnobs? knobs = null)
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

    private const ulong RacerSalt = 0x0313_7017_A000_70F1UL;
    private const ulong WobbleSalt = 0x0313_7017_A000_70F2UL;

    // The day's audience is summed in steps this long (BotAudience's curve moves slowly).
    private static readonly TimeSpan Step = TimeSpan.FromMinutes(5);

    private static readonly CrowdRace Race = new(RacerSalt, Racers, LeastLeaderTotal, MostLeaderTotal, Decay, TotalSpread, EarliestPace, LatestPace);

    /// <summary>
    /// The day's real winners and the racers together, best first, the page's <paramref name="rows"/>: a real player keeps its real amount, a
    /// racer's name taken by a real winner is not shown twice.
    /// </summary>
    public static IReadOnlyList<(string Name, long Amount)> Ranked(IReadOnlyList<LiveWinner> real, IReadOnlyList<LiveWinner> racers, int rows)
    {
        ArgumentNullException.ThrowIfNull(real);
        ArgumentNullException.ThrowIfNull(racers);
        var names = real.Select(winner => winner.DisplayName).ToHashSet(StringComparer.Ordinal);
        return [.. real.Concat(racers.Where(racer => !names.Contains(racer.DisplayName)))
            .OrderByDescending(winner => winner.Amount)
            .ThenBy(winner => winner.PlayerId)
            .Take(rows)
            .Select(winner => (winner.DisplayName, winner.Amount))];
    }

    /// <summary>
    /// The virtual top winners of game <paramref name="gameId"/> on business day <paramref name="day"/> at <paramref name="now"/>, best first: the
    /// day's racers that have won something; none while off, or before the crowd's names were first read.
    /// </summary>
    public IReadOnlyList<LiveWinner> StandingsAt(short gameId, DateOnly day, DateTimeOffset now)
    {
        // The top switch in force now rules (docs/THIET-KE-QUAN-LY-BOT.md §3.3), a game whose bots are hidden showing none; the leader's range
        // goes by the business day's settings (a change of it waits for the next day: the amounts never jump).
        var options = crowd.OptionsOf(gameId);
        var onDay = knobs?.OnDay(gameId, day, calendar);
        if (options is null || !LiveBotKnobs.TopOn(knobs?.Now(gameId), options.Enabled, options.VirtualTopEnabled))
        {
            return [];
        }

        var start = calendar.StartOf(day);
        var share = DayShare(gameId, start, calendar.StartOf(day.AddDays(1)), now, calendar.TimeZone, LiveBotKnobs.DayShape(onDay));
        var (least, most) = LiveBotKnobs.Leader(onDay, LeastLeaderTotal, MostLeaderTotal);
        return Standings(
            day, RacersOf(day, crowd.RacersOn(gameId, day), crowd.RacersADayOn(gameId, day), least, most), share,
            (long)((now - start) / TimeSpan.FromMinutes(1)));
    }

    /// <summary>What each racer has won when <paramref name="share"/> of the day's audience has gone by, in whole thousands, best first (ties by id).</summary>
    public static IReadOnlyList<LiveWinner> Standings(DateOnly day, IReadOnlyList<VoltaRacer> racers, double share, long minute)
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
    internal static IReadOnlyList<VoltaRacer> RacersOf(
        DateOnly day, IReadOnlyList<VoltaGuest> drawn, long expected, long leastLeader = LeastLeaderTotal, long mostLeader = MostLeaderTotal)
    {
        ArgumentNullException.ThrowIfNull(drawn);
        return [.. (Race with { LeastLeaderTotal = leastLeader, MostLeaderTotal = mostLeader }).RacersOf(day, drawn, name => name.PlayerId, expected)
            .Select(racer => new VoltaRacer(racer.Name.PlayerId, racer.Name.DisplayName, racer.Total, racer.Pace))];
    }

    private static double Uniform(ulong a, ulong b, ulong c) =>
        (BotPresence.Mix(BotPresence.Mix(BotPresence.Mix(a) ^ b) ^ c) >> 11) * (1.0 / (1UL << 53));
}
