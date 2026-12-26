using Platform.Core.Time;
using Platform.Infrastructure.Bots;

namespace Platform.Infrastructure.Games.Crowd;

/// <summary>Which of a game's rankings a virtual top fills.</summary>
public enum CrowdTopBoard
{
    /// <summary>What each name won, net ("Tổng thắng").</summary>
    Wins,

    /// <summary>What each name took of the jackpot's pops ("Săn hũ").</summary>
    Jackpots,
}

/// <summary>One racer of a business day on a game's virtual top: a crowd name, the total it ends the day with, and how it gets there.</summary>
/// <param name="Pace">Above 1, it gets there late in the day; below 1, early (<see cref="CrowdRace"/>).</param>
/// <param name="Every">Its amount moves this often: a person's total moves when it wins, not with every second.</param>
/// <param name="First">When in the day it moves first, below <paramref name="Every"/>.</param>
public sealed record CrowdTopRacer(long PlayerId, string DisplayName, long Total, double Pace, TimeSpan Every, TimeSpan First);

/// <summary>A virtual jackpot of the game's history (SlotVirtualBoards, TrenDuoiVirtualPops): who took it, how much, when.</summary>
public sealed record CrowdTopPop(long PlayerId, string DisplayName, long Amount, DateTimeOffset At);

/// <summary>A business day of a game's virtual top: its racers, and the shape of the day their totals are shared out by.</summary>
public sealed record CrowdTopDay(IReadOnlyList<CrowdTopRacer> Racers, IReadOnlyList<short> Shape)
{
    /// <summary>The day's virtual jackpots, on top of what their winners race for.</summary>
    public IReadOnlyList<CrowdTopPop> Pops { get; init; } = [];

    /// <summary>
    /// The day with the game's virtual jackpots of it, those to come included: who takes one races from the day's start, in the place of a
    /// racer with one of the least totals when it is none of them, and its amount goes up by the jackpot when it pops. So the history's winner
    /// is on its day's board, with the jackpot or more.
    /// </summary>
    public CrowdTopDay With(IReadOnlyList<CrowdTopPop> pops)
    {
        ArgumentNullException.ThrowIfNull(pops);
        if (pops.Count == 0 || Racers.Count == 0)
        {
            return this;
        }

        var poppers = pops.Select(pop => pop.PlayerId).ToHashSet();
        var racing = Racers.Select(racer => racer.PlayerId).ToHashSet();
        var places = Racers.Where(racer => !poppers.Contains(racer.PlayerId)).OrderBy(racer => racer.Total).ThenBy(racer => racer.PlayerId);
        var given = pops.Where(pop => !racing.Contains(pop.PlayerId)).DistinctBy(pop => pop.PlayerId)
            .Zip(places, (pop, place) => (place.PlayerId, Racer: place with { PlayerId = pop.PlayerId, DisplayName = pop.DisplayName }))
            .ToDictionary(change => change.PlayerId, change => change.Racer);
        return this with { Racers = [.. Racers.Select(racer => given.GetValueOrDefault(racer.PlayerId, racer))], Pops = pops };
    }

    /// <summary>A day no name races.</summary>
    public static CrowdTopDay None { get; } = new([], CrowdDay.Shared);
}

/// <summary>A row of a virtual top: a racer, and what it has won so far over the days asked.</summary>
public sealed record CrowdTopWinner(long PlayerId, string DisplayName, long Won);

/// <summary>
/// The virtual top of any game's ranking (Phiếu B M4, 2026-12-18, for Tài Xỉu MD5; the owner, 2026-12-26: every game's): the crowd names it shows
/// beside the real players. The game's row in the bot settings says it all: <c>racers</c> names a business day, at most <see cref="Most"/> of
/// them shown — the names the crowd's split gives the game that day (<see cref="CrowdNames"/>), topped up to that many when the split's draw fell
/// short, so a board is never half empty —, the day's leader ending it between <c>leader_least</c> and <c>leader_most</c>, each total shared
/// out over the day by the game's own shape (<c>day_permille</c>). A week is its days from Monday summed; a day gone by stands as it ended.
/// <list type="bullet">
/// <item>An amount never goes down: it moves at the racer's own moments, along the day's share gone by, from a first small win on —
///   so the board is full a second after midnight too.</item>
/// <item>A day's racers and range go by the settings in force as it began, so a change waits for the next day and no amount jumps. A day that
///   began without racers takes the first settings within it that give the game some, and the days before a game's first racers ever go by
///   those: a board new today is full at once, its week and its past days too.</item>
/// <item>It shows while the settings in force show the game's bots, give it racers, and its top's switch is not off.</item>
/// </list>
/// 🔴 Pure, and display only: the invented amounts appear ONLY in a ranking's answer — never in a row, a report, a jackpot, chat or the ledger;
/// a real player keeps its real number.
/// </summary>
public static class CrowdTop
{
    /// <summary>The most racers of a day: a ranking's rows.</summary>
    public const int Most = 20;

    /// <summary>The day's leader ends it between these when the game's row says nothing.</summary>
    public const long LeastLeaderTotal = 50_000_000;
    public const long MostLeaderTotal = 200_000_000;

    /// <summary>The jackpot board's totals beside the wins board's: a pop's shares are fewer and smaller than a day's winnings.</summary>
    private const int JackpotsPart = 4;

    /// <summary>What a racer starts the day with, of its total.</summary>
    private const double FirstWin = 0.002;

    /// <summary>Amounts in whole thousands: a thousand reads as a person's total.</summary>
    private const long SmallestStep = 1_000;

    // Of the hash each game and board mixes its own number into: 2100's wins keep the racers they had before this was every game's.
    private const ulong RacerSalt = 0x3D5A_0000_70F1UL;
    private const ulong JackpotSalt = 0x3D5A_0000_7AC1UL;
    private const ulong StepSalt = 0x3D5A_0000_57E9UL;
    private const ulong FillSalt = 0x3D5A_0000_F111UL;

    // The day's fullness is summed in steps this long (its shape moves slowly: an hour's value interpolated to the next).
    private static readonly TimeSpan CurveStep = TimeSpan.FromMinutes(5);

    /// <summary>Whether the game's top shows at <paramref name="now"/>.</summary>
    public static bool Shows(short gameId, BotSettingsHistory settings, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return Races(settings.SettingsAt(now), gameId);
    }

    /// <summary>
    /// Business day <paramref name="day"/> of a game's top: its racers among <paramref name="names"/>, what each ends the day with and how. The
    /// same for the same names and settings, whatever the names' order; a name that comes or goes moves its own row alone.
    /// </summary>
    public static CrowdTopDay DayOf(
        short gameId, CrowdTopBoard board, DateOnly day, IReadOnlyList<CrowdName> names, BotSettingsHistory settings, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(names);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(calendar);
        if (VersionOf(gameId, day, settings, calendar) is not { } version || version.Of(gameId) is not { } row)
        {
            return CrowdTopDay.None;
        }

        var split = CrowdNames.InUse([.. names.Select(name => name.Identity)], gameId, CrowdUseKind.Racers, calendar.StartOf(day), version.Crowd, calendar)
            .Select(identity => identity.Id).ToHashSet();
        var drawn = names.Where(name => split.Contains(name.PlayerId)).ToList();
        var wanted = (int)Math.Min(row.Racers, Most);
        if (drawn.Count < wanted)
        {
            // The split draws each name on its own: 20 racers a day are 12 on some days and 27 on others (the race takes 20 of those).
            // The rest by the names' own draw, no big name.
            drawn.AddRange(names
                .Where(name => !split.Contains(name.PlayerId) && !CrowdBigNames.IsBigName(name.PlayerId))
                .Select(name => (Name: name, Draw: Hash(gameId, FillSalt, day, name.PlayerId, 0)))
                .OrderBy(name => name.Draw).ThenBy(name => name.Name.PlayerId)
                .Take(wanted - drawn.Count)
                .Select(name => name.Name));
        }

        var (least, most) = (row.LeaderLeast ?? LeastLeaderTotal, row.LeaderMost ?? Math.Max(MostLeaderTotal, row.LeaderLeast ?? 0));
        var part = board == CrowdTopBoard.Jackpots ? JackpotsPart : 1;
        var race = new CrowdRace(SaltOf(gameId, board == CrowdTopBoard.Jackpots ? JackpotSalt : RacerSalt), wanted, least / part, most / part,
            Decay: 0.7, TotalSpread: 0.15, EarliestPace: 0.6, LatestPace: 1.6);
        // Wins come every few minutes, a jackpot's share a few times a day.
        var (soonest, spread) = board == CrowdTopBoard.Jackpots ? (2 * 3_600, 4 * 3_600) : (3 * 60, 9 * 60);
        return new CrowdTopDay(
            [.. race.RacersOf(day, drawn, name => name.PlayerId, row.Racers).Select(racer =>
            {
                var id = racer.Name.PlayerId;
                var every = soonest + (int)(Hash(gameId, StepSalt, day, id, 1) % (ulong)spread);
                var first = (int)(Hash(gameId, StepSalt, day, id, 2) % (ulong)every);
                return new CrowdTopRacer(id, racer.Name.DisplayName, racer.Total, racer.Pace, TimeSpan.FromSeconds(every), TimeSpan.FromSeconds(first));
            })],
            row.Day);
    }

    /// <summary>
    /// The top over business days <paramref name="first"/> to <paramref name="last"/> at <paramref name="now"/>: each day's standings summed by
    /// name, best first, ties by id; none while the top does not show. <paramref name="dayOf"/> gives a day (<see cref="DayOf"/>, which a caller
    /// may keep for the day).
    /// </summary>
    public static IReadOnlyList<CrowdTopWinner> Over(
        short gameId, DateOnly first, DateOnly last, DateTimeOffset now, Func<DateOnly, CrowdTopDay> dayOf, BotSettingsHistory settings, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(dayOf);
        ArgumentNullException.ThrowIfNull(calendar);
        if (!Shows(gameId, settings, now))
        {
            return [];
        }

        var sums = new Dictionary<long, CrowdTopWinner>();
        for (var day = first; day <= last; day = day.AddDays(1))
        {
            foreach (var winner in StandingsAt(day, now, dayOf(day), calendar))
            {
                sums[winner.PlayerId] = sums.TryGetValue(winner.PlayerId, out var known) ? known with { Won = known.Won + winner.Won } : winner;
            }
        }

        return [.. sums.Values.OrderByDescending(winner => winner.Won).ThenBy(winner => winner.PlayerId)];
    }

    /// <summary>What each racer of <paramref name="day"/> has won at <paramref name="now"/>, in whole thousands and its jackpots, best first (ties by id).</summary>
    public static IReadOnlyList<CrowdTopWinner> StandingsAt(DateOnly day, DateTimeOffset now, CrowdTopDay racers, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(racers);
        ArgumentNullException.ThrowIfNull(calendar);
        var start = calendar.StartOf(day);
        var end = calendar.StartOf(day.AddDays(1));
        if (now < start || racers.Racers.Count == 0)
        {
            return [];
        }

        var curve = now < end ? new DayCurve(start, end, calendar.TimeZone, racers.Shape) : null;
        var winners = new List<CrowdTopWinner>(racers.Racers.Count);
        foreach (var racer in racers.Racers)
        {
            var share = 1.0;
            if (curve is not null)
            {
                var gone = now - start;
                var moved = gone < racer.First ? TimeSpan.Zero : racer.First + (racer.Every * Math.Floor((gone - racer.First) / racer.Every));
                share = FirstWin + ((1 - FirstWin) * Math.Pow(curve.At(moved), racer.Pace));
            }

            var popped = racers.Pops.Where(pop => pop.PlayerId == racer.PlayerId && pop.At <= now).Sum(pop => pop.Amount);
            winners.Add(new CrowdTopWinner(
                racer.PlayerId, racer.DisplayName, Math.Max(SmallestStep, (long)(racer.Total * share) / SmallestStep * SmallestStep) + popped));
        }

        return [.. winners.OrderByDescending(winner => winner.Won).ThenBy(winner => winner.PlayerId)];
    }

    /// <summary>
    /// The share of a business day gone by at <paramref name="now"/>, weighted by how full <paramref name="shape"/> has the room: rising fastest
    /// in the evening.
    /// </summary>
    public static double DayShare(DateTimeOffset dayStart, DateTimeOffset dayEnd, DateTimeOffset now, TimeZoneInfo zone, IReadOnlyList<short> shape) =>
        now <= dayStart ? 0 : now >= dayEnd ? 1 : new DayCurve(dayStart, dayEnd, zone, shape).At(now - dayStart);

    // The settings a day goes by: those in force as it began, or the first after it that held and gave the game racers — within the day, or
    // whenever they came when the game had none before.
    private static BotSettings? VersionOf(short gameId, DateOnly day, BotSettingsHistory settings, BusinessCalendar calendar)
    {
        var start = calendar.StartOf(day);
        var atStart = settings.SettingsAt(start);
        if (Races(atStart, gameId))
        {
            return atStart;
        }

        var first = settings.Versions
            .Where(version => version.EffectiveAt > start && Races(version, gameId) && ReferenceEquals(settings.SettingsAt(version.EffectiveAt), version))
            .MinBy(version => version.EffectiveAt);
        return first is not null
            && (first.EffectiveAt < calendar.StartOf(day.AddDays(1)) || !settings.Versions.Any(version => version.EffectiveAt <= start && Races(version, gameId)))
            ? first
            : null;
    }

    private static bool Races(BotSettings version, short gameId) => version.Of(gameId) is { Visible: true, Racers: >= 1, TopOn: not false };

    // A game's own salt: its gid read as hexadecimal digits over the board's.
    private static ulong SaltOf(short gameId, ulong salt)
    {
        var digits = 0UL;
        var shift = 0;
        for (var rest = (int)gameId; rest > 0; rest /= 10)
        {
            digits |= (ulong)(rest % 10) << shift;
            shift += 4;
        }

        return (digits << 48) | salt;
    }

    private static ulong Hash(short gameId, ulong salt, DateOnly day, long playerId, ulong part) =>
        CrowdMix.Mix(CrowdMix.Mix(CrowdMix.Mix(CrowdMix.Mix(((ulong)playerId * 0x9E3779B97F4A7C15UL) ^ SaltOf(gameId, salt)) ^ ((ulong)day.DayNumber * 0xC2B2AE3D27D4EB4FUL))
            ^ (part * 0xD6E8FEB86659FD93UL)));

    /// <summary>A day's share gone by at any instant of it, its fullness summed once.</summary>
    private sealed class DayCurve
    {
        private readonly TimeSpan _length;
        private readonly double[] _gone;

        public DayCurve(DateTimeOffset start, DateTimeOffset end, TimeZoneInfo zone, IReadOnlyList<short> shape)
        {
            _length = end - start;
            _gone = new double[(int)Math.Ceiling(_length / CurveStep) + 1];
            var before = CrowdDay.At(shape, start, zone);
            for (var i = 1; i < _gone.Length; i++)
            {
                var after = CrowdDay.At(shape, start + (CurveStep * i), zone);
                _gone[i] = _gone[i - 1] + before + after;
                before = after;
            }
        }

        public double At(TimeSpan gone)
        {
            var whole = _gone[^1];
            if (gone <= TimeSpan.Zero || whole <= 0)
            {
                return 0;
            }

            if (gone >= _length)
            {
                return 1;
            }

            var step = gone / CurveStep;
            var at = (int)step;
            return (_gone[at] + ((_gone[at + 1] - _gone[at]) * (step - at))) / whole;
        }
    }
}
