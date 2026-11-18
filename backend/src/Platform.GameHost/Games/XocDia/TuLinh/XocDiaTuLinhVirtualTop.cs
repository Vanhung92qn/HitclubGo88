using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.XocDia;
using Platform.Protocol.XocDia.TuLinh;

namespace Platform.GameHost.Games.XocDia.TuLinh;

/// <summary>One racer of a room's virtual top for a day: a crowd name, what it has staked by the day's end, and how late it gets there.</summary>
/// <param name="Pace">Above 1, it stakes late in the day; below 1, early: racers overtake one another as the day goes.</param>
internal sealed record XocDiaTuLinhRacer(long PlayerId, string DisplayName, long Total, double Pace);

/// <summary>
/// The rooms' virtual top (owner, 2026-10-16: "chưa có top ảo" — as Sicbo's and Bầu Cua's, <see cref="Sicbo.SicboVirtualTop"/>,
/// <see cref="BauCua.LocThu.BauCuaLocThuVirtualTop"/>): each room's biggest stakers of the day beside the real ones. Tứ Linh's ranking is what
/// was STAKED in the room today (1960, <see cref="XocDiaTuLinhRankCommand"/>), so a racer's amount only grows through the day — no
/// wobble down, as a winner's has. Display-only, as the virtual table it goes with: the crowd's names (kind 3) game 14 races
/// for the business day (<see cref="CrowdNames"/>, <c>Crowd:Uses:14:Racers</c>) — never at a seat or among the guests that day,
/// so no seat shows one with less than it is said to stake — each in ONE room for the day, <see cref="RacersPerRoom"/> at most
/// a room, each heading for its own day's total along the day's audience (the evening counts most, as the rooms are fullest
/// then), some early, some late, what each gets drawn from its own hash (<see cref="CrowdRace"/>), so a name come or gone moves its
/// own row only. Their amounts are a pure function of the day and the time; the day's names are read once — every host and colour
/// shows the same. Thread-safe.
/// </summary>
/// <remarks>
/// 🔴 The owner's rule, as Sicbo's (d2e0c04) and Bầu Cua's: the invented amounts appear ONLY in the ranking's answer (1960) —
/// never in chat, history, other rankings, bot reports, VIP or anything persisted. No row is written; a real player always keeps
/// its real amount. A switch of its own (<see cref="XocDiaTuLinhHosting.VirtualTopEnabledKey"/>) takes them off the board alone.
/// </remarks>
internal sealed class XocDiaTuLinhVirtualTop
{
    /// <summary>The most racers of a room a day.</summary>
    public const int RacersPerRoom = 20;

    /// <summary>
    /// The names game 14 races a day (<c>Crowd:Uses:14:Racers:Size</c>): some 30 a room, so that a room has its
    /// <see cref="RacersPerRoom"/> — at the least ten, a full ranking — on all but a day in many thousands (Poisson(30) &lt; 10).
    /// </summary>
    public const int RacerNames = 120;

    /// <summary>The k-th racer heads for the leader's total × k^-Decay: the tenth ~20 % of it (Bầu Cua's live table's, 2.6 of 13.2 million).</summary>
    public const double Decay = 0.7;

    /// <summary>How far a racer's total strays from its place's (×1 ± this), the leader's excepted.</summary>
    public const double TotalSpread = 0.15;

    /// <summary>The earliest a racer gets to its total: the day's share to this power.</summary>
    public const double EarliestPace = 0.6;

    /// <summary>The latest a racer gets to its total: the day's share to this power.</summary>
    public const double LatestPace = 1.6;

    // The day's audience is summed in steps this long (BotAudience's curve moves slowly).
    private static readonly TimeSpan Step = TimeSpan.FromMinutes(5);

    private const ulong RacerSalt = 0x5D5D_7090_0000_0001UL;
    private const ulong RoomSalt = 0x5D5D_7090_0000_0002UL;

    private readonly IXocDiaRoundStore _store;
    private readonly DatabaseWork _database;
    private readonly CrowdTimeline _uses;
    private readonly Func<bool> _tableOn;
    private readonly bool _topOn;
    private readonly IBotKnobs? _knobs;
    private readonly BusinessCalendar _calendar;
    private Today? _today;

    /// <param name="enabled">The top's switch: on only while the crowd's names race some for game 14 (<c>Crowd:Uses:14:Racers</c>).</param>
    public XocDiaTuLinhVirtualTop(IXocDiaRoundStore store, DatabaseWork database, CrowdTimeline uses, BusinessCalendar calendar, bool enabled)
        : this(store, database, uses, calendar, () => enabled, enabled, null)
    {
    }

    /// <param name="tableOn">Whether the virtual table is on — the top's master switch —, asked at each use (the table's names are the bot settings').</param>
    /// <param name="topOn">The top's own switch, as configured: the bot settings' stands in for it.</param>
    /// <param name="knobs">
    /// The game's bot settings in force (docs/THIET-KE-QUAN-LY-BOT.md §3.3): their switch, and the day's leader range of the normal rooms and
    /// the day's weighting as they stood when the business day began; where they say nothing, the options and the constants.
    /// </param>
    public XocDiaTuLinhVirtualTop(
        IXocDiaRoundStore store, DatabaseWork database, CrowdTimeline uses, BusinessCalendar calendar, Func<bool> tableOn, bool topOn, IBotKnobs? knobs)
    {
        ArgumentNullException.ThrowIfNull(uses);
        ArgumentNullException.ThrowIfNull(tableOn);
        _store = store;
        _database = database;
        _uses = uses;
        _calendar = calendar;
        _tableOn = tableOn;
        _topOn = topOn;
        _knobs = knobs;
    }

    // The switches — the bot settings' top switch, or the option's; the game showing its bots — and whether the newest bot settings race
    // names for game 14: read at each use, as the settings change live.
    public bool Enabled =>
        (_knobs?.Now(XocDiaTuLinhOptions.GameId) is { } now ? _tableOn() && (now.TopOn ?? _topOn) && now.Visible : _tableOn() && _topOn)
        && _uses.Of(XocDiaTuLinhWire.GameId) is { Racers: > 0 };

    /// <summary>
    /// What a room's day's leader stakes by the day's end, the least and the most: Hoàng Kim Long's seats click 2 million at the
    /// median (up to 50) and a small room's 100 thousand (up to 5 million) — a few clicks a round in most rounds, some 650 rounds
    /// of an evening for the room's biggest (server-58, 2026-10-16: the owner sets these).
    /// </summary>
    public static (long Least, long Most) LeaderTotal(XocDiaTuLinhRoom room) => LeaderTotal(room, null);

    /// <summary>
    /// What a room's day's leader stakes by the day's end (as the overload without settings): the normal rooms' by the day's bot settings
    /// <paramref name="knobs"/> where they say; Hoàng Kim Long's always its own, a room of another scale.
    /// </summary>
    public static (long Least, long Most) LeaderTotal(XocDiaTuLinhRoom room, BotGameSettings? knobs) =>
        room == XocDiaTuLinhRoom.HoangKimLong
            ? (3_000_000_000, 8_000_000_000)
            : (knobs?.LeaderLeast ?? 200_000_000, knobs?.LeaderMost ?? 500_000_000);

    /// <summary>The virtual top stakers of <paramref name="room"/> at <paramref name="now"/>, most first: the day's racers that have staked something.</summary>
    /// <remarks>None while the game shows no bot; the day's leader range and weighting are the bot settings' as the business day began.</remarks>
    public async Task<IReadOnlyList<XocDiaTopBettor>> StandingsAsync(XocDiaTuLinhRoom room, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (_knobs?.Now(XocDiaTuLinhOptions.GameId) is { Visible: false })
        {
            return [];
        }

        var day = _calendar.BusinessDayOf(now);
        var onDay = _knobs?.OnDay(XocDiaTuLinhOptions.GameId, day, _calendar);
        var leader = LeaderTotal(XocDiaTuLinhRoom.HoaChuTuoc, onDay);
        var racers = Volatile.Read(ref _today) is { } today && today.Day == day && today.Leader == leader
            ? today.Racers
            : await RacersAsync(day, onDay, cancellationToken);
        var start = _calendar.StartOf(day);
        return Standings(racers[room], DayShare(start, _calendar.StartOf(day.AddDays(1)), now, _calendar.TimeZone, onDay));
    }

    /// <summary>
    /// The racers of <paramref name="day"/> in each room: the names of <paramref name="crowd"/> (in id order, as read) that
    /// <see cref="CrowdNames"/> gives game 14's top that day, each in the room the day draws for it, <see cref="RacersPerRoom"/>
    /// of a room's at most, the first the leader, each with what its own hash draws in its room (<see cref="CrowdRace.RacersOf"/>,
    /// a room's part of <c>Crowd:Uses:14:Racers</c> expected).
    /// </summary>
    public static IReadOnlyDictionary<XocDiaTuLinhRoom, IReadOnlyList<XocDiaTuLinhRacer>> RacersOf(
        DateOnly day, IReadOnlyList<XocDiaCrowdName> crowd, CrowdTimeline uses, BusinessCalendar calendar) => RacersOf(day, crowd, uses, calendar, null);

    /// <summary>The racers of <paramref name="day"/> in each room (as the overload without settings), the leaders' range by the day's bot settings <paramref name="knobs"/>.</summary>
    public static IReadOnlyDictionary<XocDiaTuLinhRoom, IReadOnlyList<XocDiaTuLinhRacer>> RacersOf(
        DateOnly day, IReadOnlyList<XocDiaCrowdName> crowd, CrowdTimeline uses, BusinessCalendar calendar, BotGameSettings? knobs)
    {
        ArgumentNullException.ThrowIfNull(crowd);
        ArgumentNullException.ThrowIfNull(uses);
        ArgumentNullException.ThrowIfNull(calendar);
        var expected = Math.Max(1, (uses.OfDay(XocDiaTuLinhWire.GameId, day, calendar)?.Racers ?? 0) / XocDiaTuLinhOptions.AllRooms.Count);
        // Racers are drawn per business day: any instant of it gives the day's.
        var racing = CrowdNames.InUse([.. crowd.Select(name => new CrowdIdentity(name.Id, name.CreatedAt))], XocDiaTuLinhWire.GameId, CrowdUseKind.Racers, calendar.StartOf(day), uses, calendar)
            .Select(identity => identity.Id)
            .ToHashSet();
        var named = crowd.Where(name => racing.Contains(name.Id)).ToList();
        return XocDiaTuLinhOptions.AllRooms.ToDictionary(
            room => room,
            room => RoomRacers(day, room, [.. named.Where(name => RoomOf(name.Id, day) == room)], expected, knobs));
    }

    /// <summary>
    /// What each racer has staked when <paramref name="share"/> of the day's audience has gone by: its total × share^pace, in whole
    /// thousands — the racers with something to show, most first (ties by id).
    /// </summary>
    public static IReadOnlyList<XocDiaTopBettor> Standings(IReadOnlyList<XocDiaTuLinhRacer> racers, double share)
    {
        ArgumentNullException.ThrowIfNull(racers);
        var staked = new List<XocDiaTopBettor>(racers.Count);
        foreach (var racer in racers)
        {
            var total = (long)(racer.Total * Math.Pow(Math.Clamp(share, 0, 1), racer.Pace)) / XocDiaTuLinhChips.Smallest * XocDiaTuLinhChips.Smallest;
            if (total > 0)
            {
                staked.Add(new XocDiaTopBettor(racer.PlayerId, racer.DisplayName, total));
            }
        }

        return [.. staked.OrderByDescending(racer => racer.Total).ThenBy(racer => racer.PlayerId)];
    }

    /// <summary>
    /// The share of the business day [<paramref name="dayStart"/>, <paramref name="dayEnd"/>) gone by at <paramref name="now"/>,
    /// weighted by Xóc Đĩa's audience (<see cref="BotAudience"/>, game 14): 0 at the start, 1 at the end, rising fastest in the
    /// evening.
    /// </summary>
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
            var audience = BotAudience.Count(XocDiaTuLinhWire.GameId, from, zone, shown) + BotAudience.Count(XocDiaTuLinhWire.GameId, to, zone, shown);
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

    private async Task<IReadOnlyDictionary<XocDiaTuLinhRoom, IReadOnlyList<XocDiaTuLinhRacer>>> RacersAsync(
        DateOnly day, BotGameSettings? onDay, CancellationToken cancellationToken)
    {
        var crowd = await _database.BoundedAsync(_store.ReadCrowdNamesAsync, cancellationToken);
        var racers = RacersOf(day, crowd, _uses, _calendar, onDay);
        // Two calls at the day's turn may both read: the same names, the same racers.
        Volatile.Write(ref _today, new Today(day, LeaderTotal(XocDiaTuLinhRoom.HoaChuTuoc, onDay), racers));
        return racers;
    }

    // A room's racers: RacersPerRoom of its names at most (all of fewer), each with what its own hash draws in the room, the first
    // the leader.
    private static IReadOnlyList<XocDiaTuLinhRacer> RoomRacers(
        DateOnly day, XocDiaTuLinhRoom room, IReadOnlyList<XocDiaCrowdName> names, long expected, BotGameSettings? knobs)
    {
        var (least, most) = LeaderTotal(room, knobs);
        var race = new CrowdRace(RacerSalt ^ ((ulong)room << 48), RacersPerRoom, least, most, Decay, TotalSpread, EarliestPace, LatestPace);
        return [.. race.RacersOf(day, names, name => name.Id, expected)
            .Select(racer => new XocDiaTuLinhRacer(racer.Name.Id, racer.Name.DisplayName, racer.Total, racer.Pace))];
    }

    // The room a racer races in for the day: one room a day, the four alike.
    private static XocDiaTuLinhRoom RoomOf(long nameId, DateOnly day) =>
        XocDiaTuLinhOptions.AllRooms[(int)(BotPresence.Mix(BotPresence.Mix((ulong)nameId ^ RoomSalt) ^ (ulong)day.DayNumber) % (ulong)XocDiaTuLinhOptions.AllRooms.Count)];

    // The racers of the day this host last read the crowd for.
    private sealed record Today(DateOnly Day, (long Least, long Most) Leader, IReadOnlyDictionary<XocDiaTuLinhRoom, IReadOnlyList<XocDiaTuLinhRacer>> Racers);
}
