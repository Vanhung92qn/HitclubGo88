using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.Roulette;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.Roulette;

/// <summary>One racer of a day's virtual top: a crowd name, the total it ends the day with, and how late it gets there.</summary>
/// <param name="Pace">Above 1, it wins late in the day; below 1, early: racers overtake one another as the day goes.</param>
internal sealed record RouletteRacer(long PlayerId, string DisplayName, long Total, double Pace);

/// <summary>
/// The day's top winners the virtual table shows beside the real ones (docs/THIET-KE-ROULETTE.md §4.14; owner Q6, 2026-11-01:
/// "vinh danh ảo", as Sicbo's — SicboVirtualTop, owner 2026-10-14: "top lấy từ bot như tài xỉu"): the leader ends the day at
/// about 300 million to a billion, the tenth at tens of millions, a real player ranked among them by amount. Display-only, as
/// the virtual table it goes with (<see cref="RouletteBotOptions.VirtualTopEnabled"/>): the crowd's names (kind 3) the bot
/// layer gives the game's top for the business day (<see cref="CrowdNames"/>, Crowd:Uses:&lt;gid&gt;:Racers) — never at its
/// seats or among its guests that day, so no seat shows one of them with less than it is said to have won —, at most
/// <see cref="Racers"/> of them, racing for the top: each heads for its own day's total along the day's audience (the
/// evening counts most, as the table is fullest then), some early, some late, a little up and down from minute to minute.
/// Their amounts are a pure function of the day and the time; the day's names are read once
/// (<see cref="RouletteHistoryStore.ReadCrowdNamesAsync"/>) — no row is written, and every host and colour shows the same.
/// What each racer gets is drawn from its own hash (<see cref="CrowdRace"/>), so a name come or gone moves its own row only.
/// Thread-safe.
/// </summary>
/// <remarks>
/// 🔴 The owner's rule, as Sicbo's (d2e0c04) — do not "fix" it back: the invented amounts appear ONLY in Roulette's top
/// answer (<c>getTopWinnersInfo</c>, RouletteRest) — never in chat, announcements, other rankings, history, bot reports, VIP
/// or anything persisted. No row is written; a real player always keeps its real amount. A switch of its own
/// (<see cref="RouletteBotOptions.VirtualTopEnabled"/>) takes the invented amounts off the board alone.
/// </remarks>
internal sealed class RouletteVirtualTop(
    RouletteHistoryStore store, DatabaseWork database, RouletteOptions options, BusinessCalendar calendar, CrowdTimeline uses, IBotKnobs? knobs = null, RouletteBotOptions? bots = null)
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

    // The day's audience is summed in steps this long (BotAudience's curve moves slowly).
    private static readonly TimeSpan Step = TimeSpan.FromMinutes(5);

    private const ulong RacerSalt = 0x3959_7090_0000_0001UL;
    private const ulong WobbleSalt = 0x3959_7090_0000_0002UL;

    private static readonly CrowdRace Race = new(RacerSalt, Racers, LeastLeaderTotal, MostLeaderTotal, Decay, TotalSpread, EarliestPace, LatestPace);

    private Today? _today;

    /// <summary>The virtual top winners at <paramref name="now"/>, best first: the day's racers that have won something.</summary>
    public async Task<IReadOnlyList<RouletteDayWinner>> StandingsAsync(DateTimeOffset now, CancellationToken cancellationToken)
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
        var onDay = knobs?.OnDay(options.GameId, day, calendar);
        var race = RaceOn(onDay);
        var racers = Volatile.Read(ref _today) is { } today && today.Day == day && today.Race == race
            ? today.Racers
            : await RacersAsync(day, race, cancellationToken);
        var start = calendar.StartOf(day);
        var share = DayShare(options.GameId, start, calendar.StartOf(day.AddDays(1)), now, calendar.TimeZone, onDay);
        return Standings(day, racers, share, (long)((now - start) / TimeSpan.FromMinutes(1)));
    }

    private async Task<IReadOnlyList<RouletteRacer>> RacersAsync(DateOnly day, CrowdRace race, CancellationToken cancellationToken)
    {
        var crowd = await database.BoundedAsync(store.ReadCrowdNamesAsync, cancellationToken);
        var racers = RacersOf(day, NamesOf(options.GameId, day, crowd, uses, calendar), uses.OfDay(options.GameId, day, calendar)?.Racers ?? 0, race);
        // Two calls at the day's turn may both read: the same names, the same racers.
        Volatile.Write(ref _today, new Today(day, race, racers));
        return racers;
    }

    /// <summary>
    /// The names <paramref name="day"/>'s racers are drawn from, in id order: the names of <paramref name="crowd"/> that
    /// <see cref="CrowdNames"/> gives game <paramref name="gameId"/>'s top that day — none of them a seat, a guest or one of Tài
    /// Xỉu's crowd anywhere that day; without a Racers line for the game, none: the top shows the real winners alone.
    /// </summary>
    public static IReadOnlyList<RouletteCrowdName> NamesOf(
        short gameId, DateOnly day, IReadOnlyList<RouletteCrowdName> crowd, CrowdTimeline uses, BusinessCalendar calendar)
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
    public static IReadOnlyList<RouletteRacer> RacersOf(DateOnly day, IReadOnlyList<RouletteCrowdName> names, long expected, CrowdRace? race = null) =>
        [.. (race ?? Race).RacersOf(day, names, name => name.PlayerId, expected)
            .Select(racer => new RouletteRacer(racer.Name.PlayerId, racer.Name.DisplayName, racer.Total, racer.Pace))];

    /// <summary>
    /// What each racer has won when <paramref name="share"/> of the day's audience has gone by, at the day's minute
    /// <paramref name="minute"/>: its total × share^pace, moved by <see cref="Wobble"/> for the minute, in whole thousands —
    /// the racers with something to show, best first (ties by id).
    /// </summary>
    public static IReadOnlyList<RouletteDayWinner> Standings(DateOnly day, IReadOnlyList<RouletteRacer> racers, double share, long minute)
    {
        ArgumentNullException.ThrowIfNull(racers);
        var winners = new List<RouletteDayWinner>(racers.Count);
        foreach (var racer in racers)
        {
            var wobble = 1 + (Wobble * ((2 * Uniform((ulong)day.DayNumber ^ WobbleSalt, (ulong)racer.PlayerId, (ulong)minute)) - 1));
            var won = (long)(racer.Total * Math.Pow(Math.Clamp(share, 0, 1), racer.Pace) * wobble) / RouletteChips.Smallest * RouletteChips.Smallest;
            if (won > 0)
            {
                winners.Add(new RouletteDayWinner(racer.PlayerId, racer.DisplayName, won));
            }
        }

        return [.. winners.OrderByDescending(winner => winner.Net).ThenBy(winner => winner.PlayerId)];
    }

    /// <summary>
    /// The share of the business day [<paramref name="dayStart"/>, <paramref name="dayEnd"/>) gone by at <paramref name="now"/>,
    /// weighted by game <paramref name="gameId"/>'s audience (<see cref="BotAudience"/>): 0 at the start, 1 at the end, rising
    /// fastest in the evening.
    /// </summary>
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

        // The game's own day and peak under the settings — shown, whatever the bots were as the day began: shown or hidden goes by now.
        var shape = onDay is null ? null : onDay with { Visible = true };
        double gone = 0;
        double whole = 0;
        for (var from = dayStart; from < dayEnd; from += Step)
        {
            var to = from + Step < dayEnd ? from + Step : dayEnd;
            var audience = BotAudience.Count(gameId, from, zone, shape) + BotAudience.Count(gameId, to, zone, shape);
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

    /// <summary>
    /// Whether the top shows its racers now (docs/THIET-KE-QUAN-LY-BOT.md §3.3): the bot settings' <see cref="BotGameSettings.TopOn"/> while
    /// the game shows its bots, or <see cref="RouletteBotOptions.VirtualTopEnabled"/> without them — read at each answer, so the admin's switch
    /// applies at once.
    /// </summary>
    public bool Shows()
    {
        var configured = bots?.VirtualTopEnabled ?? true;
        return knobs?.Now(options.GameId) is { } now ? now.Visible && (now.TopOn ?? configured) : configured;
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

    // A uniform draw in [0, 1) from the three values' hash.
    private static double Uniform(ulong a, ulong b, ulong c) =>
        (BotPresence.Mix(BotPresence.Mix(BotPresence.Mix(a) ^ b) ^ c) >> 11) * (1.0 / (1UL << 53));

    // The racers of the day this host last read the crowd for.
    private sealed record Today(DateOnly Day, CrowdRace Race, IReadOnlyList<RouletteRacer> Racers);
}
