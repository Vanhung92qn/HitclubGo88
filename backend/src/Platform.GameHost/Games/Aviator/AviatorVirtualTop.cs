using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.Aviator;

/// <summary>One racer of a day's virtual top: a crowd name, the total it ends the day with, and how late it gets there.</summary>
internal sealed record AviatorRacer(long PlayerId, string DisplayName, long Total, double Pace);

/// <summary>
/// The day's top winners the virtual table shows beside the real ones (docs/THIET-KE-AVIATOR.md §14), Rồng Hổ's virtual top with the leader's total of a table whose stakes run higher:
/// a proposal, as the game was never measured live. The names are those the bot layer gives game 506's top for the day (Crowd:Uses:506:Racers), never among its guests that day.
/// </summary>
/// <remarks>
/// 🔴 The owner's rule, as Sicbo's (d2e0c04): the invented amounts appear ONLY in this game's top answer (1960), never in chat, history, reports or anything persisted. No row is written; a
/// real player keeps its real amount. Its own switch (<see cref="AviatorBotOptions.VirtualTopEnabled"/>) takes them off the board alone.
/// </remarks>
internal sealed class AviatorVirtualTop(
    [FromKeyedServices(AviatorGame.GameId)] AviatorHistoryStore store, DatabaseWork database, CrowdTimeline uses, BusinessCalendar calendar)
{
    /// <summary>The most racers of a day.</summary>
    public const int Racers = 20;

    /// <summary>The least the day's leader ends the day with.</summary>
    public const long LeastLeaderTotal = 20_000_000;

    /// <summary>The most the day's leader ends the day with.</summary>
    public const long MostLeaderTotal = 80_000_000;

    private const double Decay = 0.7;
    private const double TotalSpread = 0.15;
    private const double EarliestPace = 0.6;
    private const double LatestPace = 1.6;
    private const double Wobble = 0.03;

    private const long SmallestChip = 1_000;
    private const ulong RacerSalt = 0xA71A_70F0_0000_0001UL;
    private const ulong WobbleSalt = 0xA71A_70F0_0000_0002UL;

    // The day's audience is summed in steps this long (BotAudience's curve moves slowly).
    private static readonly TimeSpan Step = TimeSpan.FromMinutes(5);

    private static readonly CrowdRace Race = new(RacerSalt, Racers, LeastLeaderTotal, MostLeaderTotal, Decay, TotalSpread, EarliestPace, LatestPace);

    private Today? _today;

    /// <summary>The virtual top winners at <paramref name="now"/>, best first: the day's racers that have won something.</summary>
    public async Task<IReadOnlyList<AviatorWinner>> StandingsAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var day = calendar.BusinessDayOf(now);
        var racers = Volatile.Read(ref _today) is { } today && today.Day == day
            ? today.Racers
            : await RacersAsync(day, cancellationToken);
        var start = calendar.StartOf(day);
        var share = DayShare(start, calendar.StartOf(day.AddDays(1)), now, calendar.TimeZone);
        return Standings(day, racers, share, (long)((now - start) / TimeSpan.FromMinutes(1)));
    }

    /// <summary>What each racer has won when <paramref name="share"/> of the day's audience has gone by, in whole thousands, best first (ties by id).</summary>
    public static IReadOnlyList<AviatorWinner> Standings(DateOnly day, IReadOnlyList<AviatorRacer> racers, double share, long minute)
    {
        ArgumentNullException.ThrowIfNull(racers);
        var winners = new List<AviatorWinner>(racers.Count);
        foreach (var racer in racers)
        {
            var wobble = 1 + (Wobble * ((2 * Uniform((ulong)day.DayNumber ^ WobbleSalt, (ulong)racer.PlayerId, (ulong)minute)) - 1));
            var won = (long)(racer.Total * Math.Pow(Math.Clamp(share, 0, 1), racer.Pace) * wobble) / SmallestChip * SmallestChip;
            if (won > 0)
            {
                winners.Add(new AviatorWinner(racer.PlayerId, racer.DisplayName, won));
            }
        }

        return [.. winners.OrderByDescending(winner => winner.Net).ThenBy(winner => winner.PlayerId)];
    }

    /// <summary>The share of the business day gone by at <paramref name="now"/>, weighted by the game's audience: rising fastest in the evening.</summary>
    public static double DayShare(DateTimeOffset dayStart, DateTimeOffset dayEnd, DateTimeOffset now, TimeZoneInfo zone)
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
            var stretch = (BotAudience.Count(AviatorGame.GameId, from, zone) + BotAudience.Count(AviatorGame.GameId, to, zone)) * (to - from).TotalSeconds;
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

    private async Task<IReadOnlyList<AviatorRacer>> RacersAsync(DateOnly day, CancellationToken cancellationToken)
    {
        var crowd = await database.BoundedAsync(store.ReadCrowdIdentitiesAsync, cancellationToken);
        var names = crowd.ToDictionary(name => name.Id, name => name.DisplayName);
        // Racers are drawn per business day: any instant of it gives the day's.
        IReadOnlyList<AviatorBot> drawn =
        [
            .. CrowdNames.InUse([.. crowd.Select(name => name.Identity)], AviatorGame.GameId, CrowdUseKind.Racers, calendar.StartOf(day), uses, calendar)
                .Select(identity => new AviatorBot(identity.Id, names[identity.Id])),
        ];
        IReadOnlyList<AviatorRacer> racers =
        [
            .. Race.RacersOf(day, drawn, bot => bot.PlayerId, uses.OfDay(AviatorGame.GameId, day, calendar)?.Racers ?? 0)
                .Select(racer => new AviatorRacer(racer.Name.PlayerId, racer.Name.DisplayName, racer.Total, racer.Pace)),
        ];
        // Two calls at the day's turn may both read: the same names, the same racers.
        Volatile.Write(ref _today, new Today(day, racers));
        return racers;
    }

    private static double Uniform(ulong a, ulong b, ulong c) =>
        (BotPresence.Mix(BotPresence.Mix(BotPresence.Mix(a) ^ b) ^ c) >> 11) * (1.0 / (1UL << 53));

    private sealed record Today(DateOnly Day, IReadOnlyList<AviatorRacer> Racers);
}
