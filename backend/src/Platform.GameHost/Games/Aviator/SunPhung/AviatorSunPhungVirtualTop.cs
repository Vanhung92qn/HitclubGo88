using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Aviator;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.Aviator.SunPhung;

/// <summary>One racer of a day's virtual top: a crowd name, the total it ends the day with, and how late it gets there.</summary>
internal sealed record AviatorSunPhungRacer(long PlayerId, string DisplayName, long Total, double Pace);

/// <summary>
/// The day's top winners the virtual table shows beside the real ones (docs/THIET-KE-AVIATOR.md §14), Rồng Hổ's virtual top with the leader's total of a table whose stakes run higher:
/// a proposal, as the game was never measured live. The names are those the bot layer gives game 506's top for the day (Crowd:Uses:506:Racers), never among its guests that day.
/// </summary>
/// <remarks>
/// 🔴 The owner's rule, as Sicbo's (d2e0c04): the invented amounts appear ONLY in this game's top answer (1960), never in chat, history, reports or anything persisted. No row is written; a
/// real player keeps its real amount. Its own switch (<see cref="AviatorSunPhungBotOptions.VirtualTopEnabled"/>) takes them off the board alone.
/// </remarks>
/// <param name="knobs">
/// The game's bot settings in force (docs/THIET-KE-QUAN-LY-BOT.md §3.3): their switch, and the day's leader range and weighting as they stood
/// when the business day began; where they say nothing, the options and the constants.
/// </param>
internal sealed class AviatorSunPhungVirtualTop(
    [FromKeyedServices(AviatorSunPhungGame.GameId)] AviatorHistoryStore store, DatabaseWork database, CrowdTimeline uses, BusinessCalendar calendar, IBotKnobs knobs)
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

    /// <summary>
    /// Whether the day's top shows the racers now: the virtual table on, the top on — the bot settings' switch, or the option's — and the
    /// game showing its bots.
    /// </summary>
    public bool Shows(AviatorSunPhungBotOptions bots)
    {
        ArgumentNullException.ThrowIfNull(bots);
        return knobs.Now(AviatorSunPhungGame.GameId) is { } now ? bots.Enabled && (now.TopOn ?? bots.VirtualTopEnabled) && now.Visible : bots.VirtualTopEnabled;
    }

    /// <summary>
    /// The virtual top winners at <paramref name="now"/>, best first: the day's racers that have won something — none while the game shows no
    /// bot. The day's leader range and weighting are the bot settings' as the business day began: neither jumps within a day.
    /// </summary>
    public async Task<IReadOnlyList<AviatorWinner>> StandingsAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (knobs.Now(AviatorSunPhungGame.GameId) is { Visible: false })
        {
            return [];
        }

        var day = calendar.BusinessDayOf(now);
        var onDay = knobs.OnDay(AviatorSunPhungGame.GameId, day, calendar);
        var (least, most) = (onDay?.LeaderLeast ?? LeastLeaderTotal, onDay?.LeaderMost ?? MostLeaderTotal);
        var racers = Volatile.Read(ref _today) is { } today && today.Day == day && today.Least == least && today.Most == most
            ? today.Racers
            : await RacersAsync(day, least, most, cancellationToken);
        var start = calendar.StartOf(day);
        var share = DayShare(start, calendar.StartOf(day.AddDays(1)), now, calendar.TimeZone, onDay);
        return Standings(day, racers, share, (long)((now - start) / TimeSpan.FromMinutes(1)));
    }

    /// <summary>What each racer has won when <paramref name="share"/> of the day's audience has gone by, in whole thousands, best first (ties by id).</summary>
    public static IReadOnlyList<AviatorWinner> Standings(DateOnly day, IReadOnlyList<AviatorSunPhungRacer> racers, double share, long minute)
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
    public static double DayShare(DateTimeOffset dayStart, DateTimeOffset dayEnd, DateTimeOffset now, TimeZoneInfo zone) =>
        DayShare(dayStart, dayEnd, now, zone, null);

    /// <summary>
    /// The share of the business day gone by (as the overload without settings), weighted by the audience of the day's bot settings
    /// <paramref name="knobs"/> — their day and their peak, as if shown: the weighting is the day's shape, whether or not the game shows its
    /// bots then.
    /// </summary>
    public static double DayShare(DateTimeOffset dayStart, DateTimeOffset dayEnd, DateTimeOffset now, TimeZoneInfo zone, BotGameSettings? knobs)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var shown = knobs is { Visible: false } ? knobs with { Visible = true } : knobs;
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
            var stretch = (BotAudience.Count(AviatorSunPhungGame.GameId, from, zone, shown) + BotAudience.Count(AviatorSunPhungGame.GameId, to, zone, shown)) * (to - from).TotalSeconds;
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

    private async Task<IReadOnlyList<AviatorSunPhungRacer>> RacersAsync(DateOnly day, long least, long most, CancellationToken cancellationToken)
    {
        var crowd = await database.BoundedAsync(store.ReadCrowdIdentitiesAsync, cancellationToken);
        var names = crowd.ToDictionary(name => name.Id, name => name.DisplayName);
        // Racers are drawn per business day: any instant of it gives the day's.
        IReadOnlyList<AviatorBot> drawn =
        [
            .. CrowdNames.InUse([.. crowd.Select(name => name.Identity)], AviatorSunPhungGame.GameId, CrowdUseKind.Racers, calendar.StartOf(day), uses, calendar)
                .Select(identity => new AviatorBot(identity.Id, names[identity.Id])),
        ];
        IReadOnlyList<AviatorSunPhungRacer> racers =
        [
            .. RaceOf(least, most).RacersOf(day, drawn, bot => bot.PlayerId, uses.OfDay(AviatorSunPhungGame.GameId, day, calendar)?.Racers ?? 0)
                .Select(racer => new AviatorSunPhungRacer(racer.Name.PlayerId, racer.Name.DisplayName, racer.Total, racer.Pace)),
        ];
        // Two calls at the day's turn may both read: the same names, the same racers.
        Volatile.Write(ref _today, new Today(day, least, most, racers));
        return racers;
    }

    // The day's race: the leader ending between least and most — the constants' race unless the bot settings say otherwise.
    private static CrowdRace RaceOf(long least, long most) =>
        least == LeastLeaderTotal && most == MostLeaderTotal
            ? Race
            : new CrowdRace(RacerSalt, Racers, least, most, Decay, TotalSpread, EarliestPace, LatestPace);

    private static double Uniform(ulong a, ulong b, ulong c) =>
        (BotPresence.Mix(BotPresence.Mix(BotPresence.Mix(a) ^ b) ^ c) >> 11) * (1.0 / (1UL << 53));

    private sealed record Today(DateOnly Day, long Least, long Most, IReadOnlyList<AviatorSunPhungRacer> Racers);
}
