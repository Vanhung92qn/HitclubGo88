using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Live;
using Platform.GameHost.Games.Live.C5;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Live.Money;

namespace Platform.GameHost.Games.Baccarat.LongBao;

/// <summary>A racer of Baccarat Long Bảo's ranking: a crowd name, what it ends the day with, and how early in the day it gets there.</summary>
internal sealed record BaccaratLongBaoRacer(long PlayerId, string DisplayName, long Total, double Pace);

/// <summary>
/// The virtual top of Baccarat Long Bảo's win ranking (docs/THIET-KE-BACCARAT-LONG-BAO.md §7.4; as 324's, the owner's Q10): 20 crowd names a
/// day racing beside the real winners — the leader ending the day with 200–800 million by default, the bot settings' range of the business
/// day when given — the invented amounts in the ranking's answer alone (the core merges, sorts and cuts it). Each racer's amount grows with
/// the day's audience (BotAudience), at its own pace. Pure but for the crowd's names.
/// </summary>
internal sealed class BaccaratLongBaoVirtualTop(
    BaccaratLongBaoBotOptions options, BaccaratLongBaoCrowd crowd, BusinessCalendar calendar, IBotKnobs? knobs = null) : IC5VirtualRacers
{
    public const int Racers = 20;
    public const long LeastLeaderTotal = 200_000_000;
    public const long MostLeaderTotal = 800_000_000;

    private const double Decay = 0.7;
    private const double TotalSpread = 0.15;
    private const double EarliestPace = 0.6;
    private const double LatestPace = 1.6;
    private const double Wobble = 0.03;

    /// <summary>The page's smallest chip: a racer's amount is a whole number of them.</summary>
    private const long SmallestChip = 10_000;

    private const ulong RacerSalt = 0xBA0C_0A00_0328_70F1UL;
    private const ulong WobbleSalt = 0xBA0C_0A00_0328_70F2UL;
    private const short GameId = global::Games.Baccarat.LongBao.BaccaratLongBaoRules.Id;

    // The day's audience is summed in steps this long (BotAudience's curve moves slowly).
    private static readonly TimeSpan Step = TimeSpan.FromMinutes(5);

    private static readonly CrowdRace Race = new(RacerSalt, Racers, LeastLeaderTotal, MostLeaderTotal, Decay, TotalSpread, EarliestPace, LatestPace);

    public bool Enabled => options.VirtualTopEnabled;

    short IC5VirtualRacers.GameId => GameId;

    public IReadOnlyList<C5Racer> RacersOf(DateOnly businessDay, DateTimeOffset now) =>
        [.. StandingsAt(businessDay, now).Select(winner => new C5Racer(winner.DisplayName, winner.Amount))];

    /// <summary>The racers' amounts at <paramref name="now"/> of <paramref name="day"/>, best first; none while off.</summary>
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
        var share = DayShare(start, calendar.StartOf(day.AddDays(1)), now, calendar.TimeZone, LiveBotKnobs.DayShape(onDay));
        var (least, most) = LiveBotKnobs.Leader(onDay, LeastLeaderTotal, MostLeaderTotal);
        return Standings(day, RacersOf(day, crowd.RacersOn(day), crowd.RacersADayOn(day), least, most), share, (long)((now - start) / TimeSpan.FromMinutes(1)));
    }

    public static IReadOnlyList<LiveWinner> Standings(DateOnly day, IReadOnlyList<BaccaratLongBaoRacer> racers, double share, long minute)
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

    /// <summary>The share of the day's audience already gone by at <paramref name="now"/>: 0 at its start, 1 at its end.</summary>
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
            var stretch = (BotAudience.Count(GameId, from, zone, onDay) + BotAudience.Count(GameId, to, zone, onDay)) * (to - from).TotalSeconds;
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

    internal static IReadOnlyList<BaccaratLongBaoRacer> RacersOf(
        DateOnly day, IReadOnlyList<BaccaratLongBaoGuest> drawn, long expected, long leastLeader = LeastLeaderTotal, long mostLeader = MostLeaderTotal)
    {
        ArgumentNullException.ThrowIfNull(drawn);
        return [.. (Race with { LeastLeaderTotal = leastLeader, MostLeaderTotal = mostLeader }).RacersOf(day, drawn, name => name.PlayerId, expected)
            .Select(racer => new BaccaratLongBaoRacer(racer.Name.PlayerId, racer.Name.DisplayName, racer.Total, racer.Pace))];
    }

    private static double Uniform(ulong a, ulong b, ulong c) =>
        (BotPresence.Mix(BotPresence.Mix(BotPresence.Mix(a) ^ b) ^ c) >> 11) * (1.0 / (1UL << 53));
}
