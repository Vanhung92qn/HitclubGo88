using Platform.Core.Time;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.GameHost.Games.Bots;

/// <summary>What a crowd name is taken for in a game (docs/THIET-KE-BOT-CHUNG.md §2.2).</summary>
internal enum CrowdUseKind
{
    /// <summary>
    /// Names in a seated game's seats — the candidates for the table's richest places: one table at a time, each for a stay
    /// within its stint, as many on average whatever the hour.
    /// </summary>
    Seats,

    /// <summary>Standing guests of a seated game's table: one table at a time, each for a stay within its stint, as many as the room is full.</summary>
    Guests,

    /// <summary>Racers of a game's virtual top (Vinh danh ảo), for a whole business day.</summary>
    Racers,
}

/// <summary>
/// Where each crowd name (kind 3: a name, no wallet, no login) is at an instant (docs/THIET-KE-BOT-CHUNG.md §2.2; owner,
/// 2026-10-16, §6 question 3: a name shows in ONE place at a time): in ONE seated game's seats or among its standing guests,
/// in virtual tops for the day, or free — the names Tài Xỉu's crowd bets under. A PURE function of (name, clock,
/// <see cref="CrowdUses"/>, business calendar): every game on every host works out the same split with no database and no
/// coordination.
/// <list type="bullet">
/// <item><b>Racers</b> are drawn per business day and game: a name races in G's top that day with G's share. Two games'
///   racers may share a name (a big player tops several games); a racer of any game is in no seat, no guest and not free
///   that day.</item>
/// <item><b>Seats and guests.</b> A name holds its place for a stint (<see cref="StintMinutes"/>, staggered per name as a
///   bot's session in <see cref="BotPresence"/>). For each stint it draws one u in [0; 1) per place, each on its own
///   (<see cref="Draw"/>); the places go in order — by ascending game id, a game's seats before its guests — and the name is
///   the first one's whose u falls under its threshold: the place's share (<see cref="CrowdUses.Share"/>) over what the day's
///   racers (<see cref="CrowdUses.Placeable"/>) and the places ahead of it leave. So each place holds exactly its share, a
///   place's names depend on no place after it, and a change to a place moves about as much of each later place's names as
///   it changed, never all of them (a game with a lower id, once it comes, moves about its share of every later place's
///   names, once). A name a place takes shows while u is within the threshold × fullness: 1 for the seats, the room's
///   <see cref="BotAudience.Fullness"/> for the guests — so as a room empties its guests drawn highest leave one by one, as it
///   fills guests come — and is free otherwise; within a stint a name never changes place. A name a place holds shows there
///   for its stay only (<see cref="CrowdPlace.StayMinutes"/>, at a point drawn per name and stint); outside it, it is
///   nowhere.</item>
/// <item><b>Free</b>: neither racing today nor held by a seated game's place now.</item>
/// <item><b>Big names</b> (<see cref="CrowdSplit.IsBigName"/>) are Tài Xỉu's big entries' alone (P7d): held by no place, racing
///   in no top, never free — so a big name's session detail rows are its entries and nothing else.</item>
/// </list>
/// With as many names as <see cref="CrowdUses.Reserve"/>, a game shows about its seats' Size at any hour, its guests' Size ×
/// fullness, and about its racers' Size a day, each give or take its square root; more names or fewer scale them all. No use
/// configured: every name is free.
/// </summary>
internal static class CrowdNames
{
    /// <summary>How long a name holds its place — a seat, a game's guests, or none — before it draws again: a person's session.</summary>
    public const int StintMinutes = BotPresence.SessionMinutes;

    /// <summary><see cref="StintMinutes"/> in seconds.</summary>
    public const long StintSeconds = StintMinutes * 60L;

    // The crowd's own salts — neither the bots' (BotPresence) nor the Tài Xỉu room's shifts (CrowdSplit.Present) — so where a
    // name stands says nothing of whether Tài Xỉu's room would have had it.
    private const ulong StintSalt = 0x43524F57445F5354UL;
    private const ulong PlaceSalt = 0x43524F57445F4755UL;
    private const ulong StaySalt = 0x43524F57445F5359UL;
    private const ulong RacerSalt = 0x43524F57445F5241UL;

    /// <summary>The stint of <paramref name="identityId"/> that holds <paramref name="now"/>: [From; Until).</summary>
    public static (DateTimeOffset From, DateTimeOffset Until) Stint(long identityId, DateTimeOffset now)
    {
        var from = StintFrom(identityId, Window(identityId, now));
        return (from, from.AddSeconds(StintSeconds));
    }

    /// <summary>
    /// The seated game's place — its seats or its guests — that holds <paramref name="identityId"/> at <paramref name="now"/>,
    /// shown there now or not yet or no more within the stint; null when free, racing today, or a big name.
    /// </summary>
    public static (long GameId, CrowdUseKind Kind)? HeldBy(long identityId, DateTimeOffset now, CrowdUses uses, BusinessCalendar calendar) =>
        Moment.At(now, uses, calendar).Held(identityId) is { } held ? (held.Place.GameId, held.Place.Kind) : null;

    /// <summary>
    /// The stay of <paramref name="identityId"/> in its place — when it came and when it leaves — that holds
    /// <paramref name="now"/>, or null when it is in no seat and among no guests now.
    /// </summary>
    public static (DateTimeOffset From, DateTimeOffset Until)? Stay(long identityId, DateTimeOffset now, CrowdUses uses, BusinessCalendar calendar) =>
        Moment.At(now, uses, calendar).Stay(identityId);

    /// <summary>
    /// Whether <paramref name="identityId"/> is one of <paramref name="gameId"/>'s <paramref name="kind"/> at <paramref name="now"/>:
    /// in its seats or among its guests now, or among its racers today. For one name; <see cref="InUse"/> is quicker for a list.
    /// </summary>
    public static bool Shows(long identityId, long gameId, CrowdUseKind kind, DateTimeOffset now, CrowdUses uses, BusinessCalendar calendar) =>
        Moment.At(now, uses, calendar).Shows(identityId, gameId, kind);

    /// <summary>
    /// Whether <paramref name="identityId"/> is free at <paramref name="now"/>: racing nowhere today, held by no game's place now,
    /// and no big name.
    /// </summary>
    public static bool IsFree(long identityId, DateTimeOffset now, CrowdUses uses, BusinessCalendar calendar) =>
        Moment.At(now, uses, calendar).IsFree(identityId);

    /// <summary>
    /// The names of <paramref name="identities"/> that are <paramref name="gameId"/>'s <paramref name="kind"/> at
    /// <paramref name="now"/>: its seats' names now, its standing guests now — already as many as its room's fullness calls
    /// for — or its racers of the business day; a seated game shows them as they are. None for a game that takes none.
    /// </summary>
    public static List<CrowdIdentity> InUse(
        IReadOnlyList<CrowdIdentity> identities, long gameId, CrowdUseKind kind, DateTimeOffset now, CrowdUses uses, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(identities);
        var moment = Moment.At(now, uses, calendar);
        var inUse = new List<CrowdIdentity>();
        foreach (var identity in identities)
        {
            if (moment.Shows(identity.Id, gameId, kind))
            {
                inUse.Add(identity);
            }
        }

        return inUse;
    }

    /// <summary>
    /// The names of <paramref name="identities"/> free at <paramref name="now"/>: all of them but the big names when no use is
    /// configured.
    /// </summary>
    public static List<CrowdIdentity> Free(IReadOnlyList<CrowdIdentity> identities, DateTimeOffset now, CrowdUses uses, BusinessCalendar calendar)
    {
        ArgumentNullException.ThrowIfNull(identities);
        var moment = Moment.At(now, uses, calendar);
        var free = new List<CrowdIdentity>(identities.Count);
        foreach (var identity in identities)
        {
            if (moment.IsFree(identity.Id))
            {
                free.Add(identity);
            }
        }

        return free;
    }

    // Each name's stint boundaries are shifted by its own offset, so the crowd never draws again all at the same tick.
    private static long Offset(long identityId) => (long)(BotPresence.Mix((ulong)identityId ^ StintSalt) % (ulong)StintSeconds);

    private static long Window(long identityId, DateTimeOffset now) =>
        Math.DivRem(now.ToUnixTimeSeconds() + Offset(identityId), StintSeconds, out var remainder) - (remainder < 0 ? 1 : 0);

    private static DateTimeOffset StintFrom(long identityId, long window) =>
        DateTimeOffset.FromUnixTimeSeconds((window * StintSeconds) - Offset(identityId));

    /// <summary>
    /// The draw of <paramref name="identityId"/> for one place in its stint numbered <paramref name="window"/>: uniform in
    /// [0; 1), steady within the stint, on its own for every place — and the same on every host: a fixed mix (BotPresence.Mix),
    /// no per-process seed, so two hosts, or both colours during a switch, seat the same names.
    /// </summary>
    public static double Draw(long identityId, long window, long gameId, CrowdUseKind kind) => Uniform(Pick(identityId, window, gameId, kind));

    // The name's draw for a place and a stint: steady within the stint, varied across stints and places.
    private static ulong Pick(long identityId, long window, long gameId, CrowdUseKind kind) =>
        BotPresence.Mix(
            BotPresence.Mix(((ulong)identityId * 0x9E3779B97F4A7C15UL) ^ ((ulong)window * 0xC2B2AE3D27D4EB4FUL) ^ PlaceSalt)
            ^ ((ulong)gameId * 0x165667B19E3779F9UL) ^ (((ulong)kind + 1) * 0xD6E8FEB86659FD93UL));

    // A uniform draw in [0; 1) from a well-mixed 64-bit value: its top 53 bits.
    private static double Uniform(ulong value) => (value >> 11) * (1.0 / (1UL << 53));

    /// <summary>
    /// One place in the order the places draw names: its game, seats or guests, how long a name stays, the threshold its own
    /// draw must fall under for the place to take the name, and how far under it the place holds names now.
    /// </summary>
    private readonly record struct Place(long GameId, CrowdUseKind Kind, long StaySeconds, double Threshold, double Reach);

    /// <summary>
    /// One instant, worked out once for every name: its business day (the racers'), and how far under its threshold each
    /// game's place holds names now.
    /// </summary>
    private sealed class Moment
    {
        private readonly DateTimeOffset _now;
        private readonly ulong _day;
        private readonly (long GameId, double Share)[] _racers;
        private readonly Place[] _places;

        private Moment(DateTimeOffset now, ulong day, (long, double)[] racers, Place[] places)
        {
            _now = now;
            _day = day;
            _racers = racers;
            _places = places;
        }

        public static Moment At(DateTimeOffset now, CrowdUses uses, BusinessCalendar calendar)
        {
            ArgumentNullException.ThrowIfNull(uses);
            ArgumentNullException.ThrowIfNull(calendar);
            var racers = new List<(long, double)>();
            var places = new List<Place>();

            // The share of the names that reach the next place: neither racing today nor taken by a place ahead of it.
            var left = uses.Placeable;
            foreach (var use in uses.Uses)
            {
                if (use.Racers > 0)
                {
                    racers.Add((use.GameId, uses.Share(use, CrowdUseKind.Racers)));
                }

                // A game's seats before its guests. The seats are as many at any hour; the guests as many as the room is full.
                foreach (var (kind, place) in new[] { (CrowdUseKind.Seats, use.Seats), (CrowdUseKind.Guests, use.Guests) })
                {
                    if (place.Size == 0)
                    {
                        continue;
                    }

                    // Of the names that reach it, the place takes share ÷ left: exactly its share of them all.
                    var share = uses.Share(use, kind);
                    var threshold = share / left;
                    var fullness = kind == CrowdUseKind.Guests ? BotAudience.Fullness(use.GameId, now, calendar.TimeZone) : 1;
                    places.Add(new Place(use.GameId, kind, place.StaySeconds, threshold, threshold * fullness));
                    left -= share;
                }
            }

            return new Moment(now, (ulong)calendar.BusinessDayOf(now).DayNumber, [.. racers], [.. places]);
        }

        public bool Shows(long identityId, long gameId, CrowdUseKind kind) => kind switch
        {
            CrowdUseKind.Seats or CrowdUseKind.Guests =>
                Held(identityId) is { } held && held.Place.GameId == gameId && held.Place.Kind == kind && StayOf(identityId, held) is not null,
            CrowdUseKind.Racers => !CrowdSplit.IsBigName(identityId) && Races(identityId, gameId),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "A crowd name is a seat, a guest or a racer."),
        };

        public bool IsFree(long identityId) => !CrowdSplit.IsBigName(identityId) && !Racing(identityId) && Taken(identityId) is null;

        public (DateTimeOffset From, DateTimeOffset Until)? Stay(long identityId) =>
            Held(identityId) is { } held ? StayOf(identityId, held) : null;

        // The game's place that holds the name now, with its stint and its draw for that place: none for a racer of the day, nor
        // for a big name (Tài Xỉu's big entries' alone).
        public (Place Place, long Window, ulong Pick)? Held(long identityId) =>
            CrowdSplit.IsBigName(identityId) || Racing(identityId) ? null : Taken(identityId);

        // The first place, in order, whose own draw of the name falls under its threshold — while the place holds that far
        // under it now. A place that took the name keeps it from every place after it, held now or not: within a stint a name
        // never moves from one game to another as rooms fill and empty.
        private (Place Place, long Window, ulong Pick)? Taken(long identityId)
        {
            if (_places.Length == 0)
            {
                return null;
            }

            var window = Window(identityId, _now);
            foreach (var place in _places)
            {
                var pick = Pick(identityId, window, place.GameId, place.Kind);
                var u = Uniform(pick);
                if (u < place.Threshold)
                {
                    return u < place.Reach ? (place, window, pick) : null;
                }
            }

            return null;
        }

        // The name's stay in its place if it is held now: drawn once for the stint, as a bot's table window.
        private (DateTimeOffset From, DateTimeOffset Until)? StayOf(long identityId, (Place Place, long Window, ulong Pick) held)
        {
            var stay = Math.Min(StintSeconds, held.Place.StaySeconds);
            var slack = StintSeconds - stay;
            var start = slack == 0 ? 0 : (long)(BotPresence.Mix(held.Pick ^ StaySalt) % (ulong)(slack + 1));
            var comes = StintFrom(identityId, held.Window).AddSeconds(start);
            var leaves = comes.AddSeconds(stay);
            return _now >= comes && _now < leaves ? (comes, leaves) : null;
        }

        private bool Racing(long identityId)
        {
            foreach (var racer in _racers)
            {
                if (Draws(identityId, racer))
                {
                    return true;
                }
            }

            return false;
        }

        private bool Races(long identityId, long gameId)
        {
            foreach (var racer in _racers)
            {
                if (racer.GameId == gameId)
                {
                    return Draws(identityId, racer);
                }
            }

            return false;
        }

        // Drawn per (name, day, game): racing in one game's top says nothing of another's.
        private bool Draws(long identityId, (long GameId, double Share) racer) =>
            Uniform(BotPresence.Mix(
                BotPresence.Mix((ulong)identityId ^ RacerSalt) ^ (_day * 0x9E3779B97F4A7C15UL) ^ ((ulong)racer.GameId * 0xC2B2AE3D27D4EB4FUL)))
            < racer.Share;
    }
}
