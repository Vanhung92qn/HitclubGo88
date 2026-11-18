using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.LoDe;

namespace Platform.GameHost.Games.LoDe;

/// <summary>One racer of a day's virtual top: a crowd name, the total it ends the day with, and how late it gets there.</summary>
/// <param name="Pace">Above 1, it wins late in the day; below 1, early: racers overtake one another as the day goes.</param>
internal sealed record LoDeRacer(long PlayerId, string DisplayName, long Total, double Pace);

/// <summary>
/// The day's top winners a Lô Đề game's ranking shows beside the real ones (docs/THIET-KE-LO-DE.md §18; owner 2026-10-29:
/// "Xếp hạng, bot chat ảo" — Sicbo's and Baccarat's virtual top, BaccaratVirtualTop): the leader ends the day at about 300
/// million to a billion, the tenth at tens of millions, a real winner ranked among them by amount. Display-only: the crowd's
/// names (kind 3) the bot layer gives the game's top for the business day (<see cref="CrowdNames"/>,
/// Crowd:Uses:&lt;gid&gt;:Racers) — never in its chat room that day —, at most <see cref="Racers"/> of them, racing for the
/// top: each heads for its own day's total along the day's audience (<see cref="BotAudience"/>: the evening counts most),
/// some early, some late, a little up and down from minute to minute. Their amounts are a pure function of the day and the
/// time; the day's names are read once (<see cref="LoDeHistoryStore.ReadCrowdNamesAsync"/>) — no row is written, and every
/// host and colour shows the same. What each racer gets is drawn from its own hash (<see cref="CrowdRace"/>), so a name come
/// or gone moves its own row only. The family's: the game is a parameter. Thread-safe.
/// </summary>
/// <remarks>
/// 🔴 The owner's rule, as Sicbo's and Baccarat's — do not "fix" it back: the invented amounts appear ONLY in the game's
/// ranking answer (<c>/winner-list</c>) — never in chat, announcements, other rankings, history, bot reports, VIP or anything
/// persisted (docs/THIET-KE-BOT-CHUNG.md §1.2: Lô Đề shows nobody's tickets by name). No row is written; a real player always
/// keeps its real amount. A switch of its own takes the invented amounts off the board alone.
/// </remarks>
/// <param name="topOn">The top's switch as configured: the bot settings' stands in for it.</param>
/// <param name="knobs">
/// The game's bot settings in force (docs/THIET-KE-QUAN-LY-BOT.md §3.3): their switch, and the day's leader range and weighting as they
/// stood when the business day began; where they say nothing, the option and the constants.
/// </param>
internal sealed class LoDeVirtualTop(
    LoDeHistoryStore store, DatabaseWork database, short gameId, BusinessCalendar calendar, CrowdTimeline uses, bool topOn = true, IBotKnobs? knobs = null)
{
    /// <summary>The racers of a day: at most this many — CrowdNames gives the game's top about as many names, give or take.</summary>
    public const int Racers = 20;

    /// <summary>The least the day's leader ends the day with.</summary>
    public const long LeastLeaderTotal = 300_000_000;

    /// <summary>The most the day's leader ends the day with.</summary>
    public const long MostLeaderTotal = 1_000_000_000;

    /// <summary>The k-th racer heads for the leader's total × k^-Decay: the tenth ~6 % of it, tens of millions.</summary>
    public const double Decay = 1.2;

    /// <summary>How far a racer's total strays from its place's (×1 ± this), the leader's excepted.</summary>
    public const double TotalSpread = 0.15;

    /// <summary>The earliest a racer gets to its total: the day's share to this power.</summary>
    public const double EarliestPace = 0.6;

    /// <summary>The latest a racer gets to its total: the day's share to this power.</summary>
    public const double LatestPace = 1.6;

    /// <summary>How far a racer's amount moves from minute to minute about its path (× 1 ± this): wins and losses.</summary>
    public const double Wobble = 0.03;

    /// <summary>The amounts are whole thousands: a ticket's smallest stake a number.</summary>
    public const long Unit = 1_000;

    // The day's audience is summed in steps this long (BotAudience's curve moves slowly).
    private static readonly TimeSpan Step = TimeSpan.FromMinutes(5);

    // The family's salts; the game's id is mixed in, so the same name stands apart in each game's top.
    private const ulong RacerSalt = 0x10DE_7090_0000_0001UL;
    private const ulong WobbleSalt = 0x10DE_7090_0000_0002UL;

    private Today? _today;

    /// <summary>
    /// Whether the ranking shows the racers now: the bot settings' switch, or the option's — read at each answer, so the top goes on and
    /// off live — and the game showing its bots.
    /// </summary>
    public bool Shows => knobs?.Now(gameId) is { } now ? (now.TopOn ?? topOn) && now.Visible : topOn;

    /// <summary>
    /// The virtual top winners at <paramref name="now"/>, best first: the day's racers that have won something — none while the game shows
    /// no bot. The day's leader range and weighting are the bot settings' as the business day began: neither jumps within a day.
    /// </summary>
    public async Task<IReadOnlyList<LoDeWinner>> StandingsAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (knobs?.Now(gameId) is { Visible: false })
        {
            return [];
        }

        var day = calendar.BusinessDayOf(now);
        var onDay = knobs?.OnDay(gameId, day, calendar);
        var (least, most) = LeaderOf(onDay);
        var racers = Volatile.Read(ref _today) is { } today && today.Day == day && today.Least == least && today.Most == most
            ? today.Racers
            : await RacersAsync(day, least, most, cancellationToken);
        var start = calendar.StartOf(day);
        var share = DayShare(gameId, start, calendar.StartOf(day.AddDays(1)), now, calendar.TimeZone, onDay);
        return Standings(gameId, day, racers, share, (long)((now - start) / TimeSpan.FromMinutes(1)));
    }

    /// <summary>The day's leader range: the day's bot settings' where they say, the constants otherwise.</summary>
    public static (long Least, long Most) LeaderOf(BotGameSettings? onDay) => (onDay?.LeaderLeast ?? LeastLeaderTotal, onDay?.LeaderMost ?? MostLeaderTotal);

    private async Task<IReadOnlyList<LoDeRacer>> RacersAsync(DateOnly day, long least, long most, CancellationToken cancellationToken)
    {
        var crowd = await database.BoundedAsync(store.ReadCrowdNamesAsync, cancellationToken);
        var racers = RacersOf(gameId, day, NamesOf(gameId, day, crowd, uses, calendar), uses.OfDay(gameId, day, calendar)?.Racers ?? 0, least, most);
        // Two calls at the day's turn may both read: the same names, the same racers.
        Volatile.Write(ref _today, new Today(day, least, most, racers));
        return racers;
    }

    /// <summary>
    /// The names <paramref name="day"/>'s racers are drawn from, in id order: the names of <paramref name="crowd"/> that
    /// <see cref="CrowdNames"/> gives game <paramref name="gameId"/>'s top that day — none of them a seat, a guest or one of Tài
    /// Xỉu's crowd anywhere that day; without a Racers line for the game, none: the ranking shows the real winners alone.
    /// </summary>
    public static IReadOnlyList<LoDeCrowdName> NamesOf(
        short gameId, DateOnly day, IReadOnlyList<LoDeCrowdName> crowd, CrowdTimeline uses, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(crowd);
        ArgumentNullException.ThrowIfNull(uses);
        ArgumentNullException.ThrowIfNull(calendar);
        if (uses.OfDay(gameId, day, calendar) is not { Racers: > 0 })
        {
            return [];
        }

        // Racers are drawn per business day: any instant of it gives the day's.
        var racing = CrowdNames.InUse(
                [.. crowd.Select(name => new CrowdIdentity(name.PlayerId, name.CreatedAt))],
                gameId,
                CrowdUseKind.Racers,
                calendar.StartOf(day),
                uses,
                calendar)
            .Select(identity => identity.Id)
            .ToHashSet();
        return [.. crowd.Where(name => racing.Contains(name.PlayerId))];
    }

    /// <summary>
    /// The racers of <paramref name="day"/> among <paramref name="names"/> — the day's names (<see cref="NamesOf"/>), about
    /// <paramref name="expected"/> of them —: <see cref="Racers"/> at most, the first the leader, each with what its own hash
    /// draws (<see cref="CrowdRace.RacersOf"/>).
    /// </summary>
    public static IReadOnlyList<LoDeRacer> RacersOf(short gameId, DateOnly day, IReadOnlyList<LoDeCrowdName> names, long expected) =>
        RacersOf(gameId, day, names, expected, LeastLeaderTotal, MostLeaderTotal);

    /// <summary>The racers of <paramref name="day"/> (as the overload without a range), the leader ending the day between <paramref name="least"/> and <paramref name="most"/>.</summary>
    public static IReadOnlyList<LoDeRacer> RacersOf(short gameId, DateOnly day, IReadOnlyList<LoDeCrowdName> names, long expected, long least, long most) =>
        RacersOf(new CrowdRace(RacerSalt ^ (ulong)gameId, Racers, least, most, Decay, TotalSpread, EarliestPace, LatestPace), day, names, expected);

    /// <summary>
    /// What each racer has won when <paramref name="share"/> of the day's audience has gone by, at the day's minute
    /// <paramref name="minute"/>: its total × share^pace, moved by <see cref="Wobble"/> for the minute, in whole
    /// <see cref="Unit"/>s — the racers with something to show, best first (ties by id).
    /// </summary>
    public static IReadOnlyList<LoDeWinner> Standings(short gameId, DateOnly day, IReadOnlyList<LoDeRacer> racers, double share, long minute)
    {
        ArgumentNullException.ThrowIfNull(racers);
        var winners = new List<LoDeWinner>(racers.Count);
        foreach (var racer in racers)
        {
            var wobble = 1 + (Wobble * ((2 * Uniform((ulong)day.DayNumber ^ WobbleSalt ^ (ulong)gameId, (ulong)racer.PlayerId, (ulong)minute)) - 1));
            var won = (long)(racer.Total * Math.Pow(Math.Clamp(share, 0, 1), racer.Pace) * wobble) / Unit * Unit;
            if (won > 0)
            {
                winners.Add(new LoDeWinner(racer.PlayerId, racer.DisplayName, won));
            }
        }

        return [.. winners.OrderByDescending(winner => winner.Net).ThenBy(winner => winner.PlayerId)];
    }

    /// <summary>
    /// The share of the business day [<paramref name="dayStart"/>, <paramref name="dayEnd"/>) gone by at <paramref name="now"/>,
    /// weighted by game <paramref name="gameId"/>'s audience (<see cref="BotAudience"/>): 0 at the start, 1 at the end, rising
    /// fastest in the evening; 0 all day for a game without an audience curve.
    /// </summary>
    public static double DayShare(short gameId, DateTimeOffset dayStart, DateTimeOffset dayEnd, DateTimeOffset now, TimeZoneInfo zone) =>
        DayShare(gameId, dayStart, dayEnd, now, zone, null);

    /// <summary>
    /// The share of the business day gone by (as the overload without settings), weighted by the audience of the day's bot settings
    /// <paramref name="knobs"/> — their day and their peak, as if shown: the weighting is the day's shape, whether or not the game shows its
    /// bots then.
    /// </summary>
    public static double DayShare(short gameId, DateTimeOffset dayStart, DateTimeOffset dayEnd, DateTimeOffset now, TimeZoneInfo zone, BotGameSettings? knobs)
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
            var audience = BotAudience.Count(gameId, from, zone, shown) + BotAudience.Count(gameId, to, zone, shown);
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

    private static IReadOnlyList<LoDeRacer> RacersOf(CrowdRace race, DateOnly day, IReadOnlyList<LoDeCrowdName> names, long expected) =>
        [.. race.RacersOf(day, names, name => name.PlayerId, expected)
            .Select(racer => new LoDeRacer(racer.Name.PlayerId, racer.Name.DisplayName, racer.Total, racer.Pace))];

    // A uniform draw in [0, 1) from the three values' hash.
    private static double Uniform(ulong a, ulong b, ulong c) =>
        (BotPresence.Mix(BotPresence.Mix(BotPresence.Mix(a) ^ b) ^ c) >> 11) * (1.0 / (1UL << 53));

    // The racers of the day this host last read the crowd for.
    private sealed record Today(DateOnly Day, long Least, long Most, IReadOnlyList<LoDeRacer> Racers);
}
