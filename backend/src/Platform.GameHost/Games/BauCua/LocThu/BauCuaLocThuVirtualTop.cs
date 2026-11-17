using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.BauCua;
using Platform.Protocol.BauCua;
using Platform.Protocol.BauCua.LocThu;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.BauCua.LocThu;

/// <summary>One racer of a day's virtual top: a crowd bot, the total it ends the day with, and how late it gets there.</summary>
/// <param name="Pace">Above 1, it wins late in the day; below 1, early: racers overtake one another as the day goes.</param>
internal sealed record BauCuaLocThuRacer(long PlayerId, string DisplayName, long Total, double Pace);

/// <summary>
/// The day's top winners the virtual table shows beside the real ones (owner, 2026-10-15: bots in the day's top as in Tài
/// Xỉu; docs/THIET-KE-BAU-CUA.md §4.11) — Sicbo's virtual top (<see cref="Sicbo.SicboVirtualTop"/>) at the scale of the live
/// table, whose leader had 13.2 million at 22:00 and its tenth 2.6 million, about rank^-0.7: the leader ends the day at 15 to
/// 40 million. Display-only, as the virtual table it goes with (<see cref="BauCuaBotOptions.VirtualTopEnabled"/>): the crowd's
/// names (kind 3) the bot layer gives game 16's top for the business day (<see cref="CrowdNames"/>, Crowd:Uses:16:Racers) —
/// never at its seats or among its guests that day, so no seat shows one of them with less than it is said to have won —, at
/// most <see cref="Racers"/> of them, racing for the top: each heads for its own day's total along the day's audience (the
/// evening counts most, as the table is fullest then), some early, some late, a little up and down from minute to minute.
/// Their amounts are a pure function of the day and the time; the day's names are read once
/// (<see cref="BauCuaHistoryStore.ReadCrowdIdentitiesAsync"/>) — every host and colour shows the same. What each racer gets is
/// drawn from its own hash (<see cref="CrowdRace"/>), so a name come or gone moves its own row only. Thread-safe.
/// </summary>
/// <remarks>
/// 🔴 The owner's rule, as Sicbo's (d2e0c04) — do not "fix" it back: the invented amounts appear ONLY in Bầu Cua's top
/// answer (FETCH_TOP 1960, <see cref="BauCuaLocThuTop"/>) — never in chat, announcements, other rankings, history, bot reports, VIP
/// or anything persisted. No row is written; a real player always keeps its real amount. A switch of its own
/// (<see cref="BauCuaBotOptions.VirtualTopEnabled"/>) takes the invented amounts off the board alone — and with the bot settings in force,
/// theirs (docs/THIET-KE-QUAN-LY-BOT.md §3.3): their switch, and the day's leader range as it stood when the business day began.
/// </remarks>
internal sealed class BauCuaLocThuVirtualTop(
    [FromKeyedServices(BauCuaLocThuOptions.GameId)] BauCuaHistoryStore store, DatabaseWork database, CrowdTimeline uses, BusinessCalendar calendar, IBotKnobs knobs)
{
    /// <summary>The most racers of a day.</summary>
    public const int Racers = 20;

    /// <summary>The least the day's leader ends the day with: the live table's had 13.2 million at 22:00.</summary>
    public const long LeastLeaderTotal = 15_000_000;

    /// <summary>The most the day's leader ends the day with.</summary>
    public const long MostLeaderTotal = 40_000_000;

    /// <summary>The k-th racer heads for the leader's total × k^-Decay: the tenth ~20 % of it, as on the live table (2.6 of 13.2 million).</summary>
    public const double Decay = 0.7;

    /// <summary>How far a racer's total strays from its place's (×1 ± this), the leader's excepted.</summary>
    public const double TotalSpread = 0.15;

    /// <summary>The earliest a racer gets to its total: the day's share to this power.</summary>
    public const double EarliestPace = 0.6;

    /// <summary>The latest a racer gets to its total: the day's share to this power.</summary>
    public const double LatestPace = 1.6;

    /// <summary>How far a racer's amount moves from minute to minute about its path (× 1 ± this): wins and losses.</summary>
    public const double Wobble = 0.03;

    // The day's audience is summed in steps this long (BotAudience's curve moves slowly).
    private static readonly TimeSpan Step = TimeSpan.FromMinutes(5);

    // The amounts are whole numbers of the table's smallest chip, 1K, as an amount won at it is.
    private static readonly long SmallestChip = BauCuaLocThuWire.Chips[0];

    private const ulong RacerSalt = 0xBA0C_0A70_0000_0001UL;
    private const ulong WobbleSalt = 0xBA0C_0A70_0000_0002UL;

    private static readonly CrowdRace Race = new(RacerSalt, Racers, LeastLeaderTotal, MostLeaderTotal, Decay, TotalSpread, EarliestPace, LatestPace);

    private Today? _today;

    /// <summary>
    /// Whether the day's top shows the racers now: the virtual table on, the top on — the bot settings' switch, or the option's — and
    /// the game showing its bots.
    /// </summary>
    public bool Shows(BauCuaBotOptions bots)
    {
        ArgumentNullException.ThrowIfNull(bots);
        return knobs.Now(BauCuaLocThuOptions.GameId) is { } now ? bots.Enabled && (now.TopOn ?? bots.VirtualTopEnabled) && now.Visible : bots.VirtualTopEnabled;
    }

    /// <summary>
    /// The virtual top winners at <paramref name="now"/>, best first: the day's racers that have won something — none while the game
    /// shows no bot. The day's leader range and the day's weighting are the bot settings' as the business day began, so neither jumps
    /// within a day.
    /// </summary>
    public async Task<IReadOnlyList<BauCuaWinner>> StandingsAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (knobs.Now(BauCuaLocThuOptions.GameId) is { Visible: false })
        {
            return [];
        }

        var day = calendar.BusinessDayOf(now);
        var onDay = knobs.OnDay(BauCuaLocThuOptions.GameId, day, calendar);
        var (least, most) = (onDay?.LeaderLeast ?? LeastLeaderTotal, onDay?.LeaderMost ?? MostLeaderTotal);
        var racers = Volatile.Read(ref _today) is { } today && today.Day == day && today.Least == least && today.Most == most
            ? today.Racers
            : await RacersAsync(day, least, most, cancellationToken);
        var start = calendar.StartOf(day);
        var share = DayShare(start, calendar.StartOf(day.AddDays(1)), now, calendar.TimeZone, onDay);
        return Standings(day, racers, share, (long)((now - start) / TimeSpan.FromMinutes(1)));
    }

    private async Task<IReadOnlyList<BauCuaLocThuRacer>> RacersAsync(DateOnly day, long least, long most, CancellationToken cancellationToken)
    {
        var crowd = await database.BoundedAsync(store.ReadCrowdIdentitiesAsync, cancellationToken);
        var racers = RacersOf(day, NamesOf(day, crowd, uses, calendar), uses.OfDay(BauCuaLocThuWire.GameId, day, calendar)?.Racers ?? 0, least, most);
        // Two calls at the day's turn may both read: the same names, the same racers.
        Volatile.Write(ref _today, new Today(day, least, most, racers));
        return racers;
    }

    /// <summary>
    /// The names <paramref name="day"/>'s racers are drawn from: the crowd's names <see cref="CrowdNames"/> gives game 16's top
    /// that day (<c>Crowd:Uses:16:Racers</c>) — none of them at its seats or among its guests that day; without the line, none.
    /// </summary>
    public static IReadOnlyList<BauCuaBot> NamesOf(DateOnly day, IReadOnlyList<BauCuaCrowdName> crowd, CrowdTimeline uses, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(crowd);
        ArgumentNullException.ThrowIfNull(uses);
        ArgumentNullException.ThrowIfNull(calendar);
        var displayNames = crowd.ToDictionary(name => name.Id, name => name.DisplayName);
        // Racers are drawn per business day: any instant of it gives the day's.
        return
        [
            .. CrowdNames.InUse([.. crowd.Select(name => name.Identity)], BauCuaLocThuWire.GameId, CrowdUseKind.Racers, calendar.StartOf(day), uses, calendar)
                .Select(identity => new BauCuaBot(identity.Id, displayNames[identity.Id])),
        ];
    }

    /// <summary>
    /// The racers of <paramref name="day"/> among <paramref name="names"/> — the day's names (<see cref="NamesOf"/>), about
    /// <paramref name="expected"/> of them (<c>Crowd:Uses:16:Racers</c>) —: <see cref="Racers"/> at most, the first the leader,
    /// each with what its own hash draws (<see cref="CrowdRace.RacersOf"/>).
    /// </summary>
    public static IReadOnlyList<BauCuaLocThuRacer> RacersOf(DateOnly day, IReadOnlyList<BauCuaBot> names, long expected) =>
        RacersOf(day, names, expected, LeastLeaderTotal, MostLeaderTotal);

    /// <summary>The day's racers (as the overload without a range), the leader ending the day between <paramref name="least"/> and <paramref name="most"/>.</summary>
    public static IReadOnlyList<BauCuaLocThuRacer> RacersOf(DateOnly day, IReadOnlyList<BauCuaBot> names, long expected, long least, long most)
    {
        var race = least == LeastLeaderTotal && most == MostLeaderTotal
            ? Race
            : new CrowdRace(RacerSalt, Racers, least, most, Decay, TotalSpread, EarliestPace, LatestPace);
        return
        [
            .. race.RacersOf(day, names, bot => bot.PlayerId, expected)
                .Select(racer => new BauCuaLocThuRacer(racer.Name.PlayerId, racer.Name.DisplayName, racer.Total, racer.Pace)),
        ];
    }

    /// <summary>
    /// What each racer has won when <paramref name="share"/> of the day's audience has gone by, at the day's minute
    /// <paramref name="minute"/>: its total × share^pace, moved by <see cref="Wobble"/> for the minute, in whole thousands —
    /// the racers with something to show, best first (ties by id).
    /// </summary>
    public static IReadOnlyList<BauCuaWinner> Standings(DateOnly day, IReadOnlyList<BauCuaLocThuRacer> racers, double share, long minute)
    {
        ArgumentNullException.ThrowIfNull(racers);
        var winners = new List<BauCuaWinner>(racers.Count);
        foreach (var racer in racers)
        {
            var wobble = 1 + (Wobble * ((2 * Uniform((ulong)day.DayNumber ^ WobbleSalt, (ulong)racer.PlayerId, (ulong)minute)) - 1));
            var won = (long)(racer.Total * Math.Pow(Math.Clamp(share, 0, 1), racer.Pace) * wobble) / SmallestChip * SmallestChip;
            if (won > 0)
            {
                winners.Add(new BauCuaWinner(racer.PlayerId, racer.DisplayName, won));
            }
        }

        return [.. winners.OrderByDescending(winner => winner.Net).ThenBy(winner => winner.PlayerId)];
    }

    /// <summary>
    /// The share of the business day [<paramref name="dayStart"/>, <paramref name="dayEnd"/>) gone by at <paramref name="now"/>,
    /// weighted by Bầu Cua's audience (<see cref="BotAudience"/>, game 16): 0 at the start, 1 at the end, rising fastest in the
    /// evening.
    /// </summary>
    public static double DayShare(DateTimeOffset dayStart, DateTimeOffset dayEnd, DateTimeOffset now, TimeZoneInfo zone) =>
        DayShare(dayStart, dayEnd, now, zone, null);

    /// <summary>
    /// The share of the business day gone by (as the overload without settings), weighted by the audience of the day's bot settings
    /// <paramref name="knobs"/> — their day and their peak, as if shown: the weighting is the day's shape, whether or not the game shows
    /// its bots then.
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
            var audience = BotAudience.Count(BauCuaLocThuWire.GameId, from, zone, shown) + BotAudience.Count(BauCuaLocThuWire.GameId, to, zone, shown);
            var stretch = audience * (to - from).TotalSeconds;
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

    // A uniform draw in [0, 1) from the three values' hash.
    private static double Uniform(ulong a, ulong b, ulong c) =>
        (BotPresence.Mix(BotPresence.Mix(BotPresence.Mix(a) ^ b) ^ c) >> 11) * (1.0 / (1UL << 53));

    // The racers of the day this host last read the crowd for.
    private sealed record Today(DateOnly Day, long Least, long Most, IReadOnlyList<BauCuaLocThuRacer> Racers);
}
