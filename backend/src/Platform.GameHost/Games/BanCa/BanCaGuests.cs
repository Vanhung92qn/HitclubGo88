using System.Text.Json.Nodes;
using Games.BanCa;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.Infrastructure.Bots;
using Platform.Infrastructure.Games.BanCa;
using Platform.Infrastructure.Games.Crowd;
using Platform.Protocol.BanCa;

namespace Platform.GameHost.Games.BanCa;

/// <summary>
/// Bắn Cá's guests (docs/THIET-KE-BAN-CA.md §12, Q8; THIET-KE-BOT-CHUNG.md "loại 1", wholly virtual) on a host: whether they come
/// (<c>BanCa:Bots:Enabled</c>, off by default) and how many at a desk at the evening's peak (owner 2026-11-11: up to 3, the table full).
/// </summary>
internal sealed record BanCaBotOptions(bool Enabled, int MostPerDesk)
{
    public const string EnabledKey = "BanCa:Bots:Enabled";
    public const string MostPerDeskKey = "BanCa:Bots:MostPerDesk";

    public static BanCaBotOptions Off { get; } = new(false, 0);

    public static BanCaBotOptions FromConfiguration(IConfiguration configuration) => new(
        configuration.GetValue(EnabledKey, false),
        Math.Clamp(configuration.GetValue(MostPerDeskKey, 3), 0, 3));
}

/// <summary>A crowd name a desk may seat: who, and the money it sits down with (the seat band, drawn from its id).</summary>
internal sealed record BanCaGuestName(long Id, string DisplayName, long Money);

/// <summary>
/// The crowd's names a version of Bắn Cá takes for its seats (<see cref="CrowdUseKind.Seats"/> of its game id: Thiềm Thừ's
/// <c>Crowd:Uses:400</c>), as last read,
/// and which of them sit somewhere on this host — a name in one place at a time. Each name belongs to one room (<see cref="RoomOf"/>):
/// the three rooms never show the same people, and a desk picks among its room's free names at random, so coming back to a room does
/// not find the same faces each time (owner 2026-11-11). Without the game's line the guests never come. Within the configuration, the
/// admin's switch (V349, <see cref="Set"/>) turns them off or seats fewer; until it is read, the configuration alone. With the bot settings
/// (docs/THIET-KE-QUAN-LY-BOT.md §3.2: one source) they rule instead of that switch — shown or not, the most a desk
/// (<see cref="BotGameSettings.PerDeskMost"/>), the game's own day.
/// </summary>
internal sealed class BanCaCrowd(BanCaVersion version, BanCaBotOptions options, CrowdTimeline uses, BusinessCalendar calendar, IBotKnobs? knobs = null)
{
    /// <summary>How often the crowd's names are read again.</summary>
    public static readonly TimeSpan RosterEvery = TimeSpan.FromMinutes(5);

    /// <summary>How often the admin's switch is read again: turned off, the guests leave within this.</summary>
    public static readonly TimeSpan SettingsEvery = TimeSpan.FromSeconds(30);

    /// <summary>The rooms a name may belong to, in the order <see cref="RoomOf"/> deals them.</summary>
    private static readonly RoomKind[] Rooms = [RoomKind.Normal, RoomKind.Dragon, RoomKind.Frog];

    private readonly Lock _lock = new();
    private readonly HashSet<long> _seated = [];
    private IReadOnlyList<(CrowdIdentity Identity, string Name)> _known = [];
    private volatile BanCaBotSettings? _settings;

    /// <summary>The version whose seats this crowd takes: its guests' switch is that version's (V590).</summary>
    public short GameId => version.GameId;

    /// <summary>Whether this host may seat guests at all: its configuration and the game's line of the crowd's uses.</summary>
    public bool Configured => options.Enabled && options.MostPerDesk > 0 && uses.Of(version.GameId) is not null;

    /// <summary>Whether the guests come now: configured, and not turned off by the admin — or, with the bot settings, the game's bots shown.</summary>
    public bool Enabled
    {
        get
        {
            var settings = Knobs;
            return Configured && MostPerDeskBy(settings) > 0 && (settings is null ? _settings?.Enabled ?? true : settings.Visible);
        }
    }

    /// <summary>A desk's most guests: the configuration's, or fewer where the admin's switch — or, with them, the bot settings — say so.</summary>
    public int MostPerDesk => MostPerDeskBy(Knobs);

    /// <summary>The admin's switch as read now (V349). Any thread.</summary>
    public void Set(BanCaBotSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
    }

    /// <summary>The crowd's names as read now. Any thread.</summary>
    public void Know(IReadOnlyList<(CrowdIdentity Identity, string Name)> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        lock (_lock)
        {
            _known = names;
        }
    }

    /// <summary>
    /// How many guests a desk with real players seats at <paramref name="now"/>: the desk's most scaled by the day's shape (0.28 in
    /// the small hours to 1 at 21–22h, <see cref="BotAudience.OfDay"/>; the game's own day under its bot settings), never fewer than one.
    /// </summary>
    public int WantedAt(DateTimeOffset now)
    {
        var settings = Knobs;
        var most = MostPerDeskBy(settings);
        return Math.Clamp((int)Math.Round(most * BotAudience.DayOf(settings, now, calendar.TimeZone)), Math.Min(1, most), most);
    }

    // The game's bot settings now; null without them (the configuration's: every test). Read at each use.
    private BotGameSettings? Knobs => knobs?.Now(version.GameId);

    // A desk's most under the settings, or the admin's switch without them: never above the configuration's.
    private int MostPerDeskBy(BotGameSettings? settings) =>
        Math.Min(options.MostPerDesk, settings is null ? _settings?.MostPerDesk ?? options.MostPerDesk : settings.PerDeskMost ?? options.MostPerDesk);

    /// <summary>
    /// A name of the game's seats now, of <paramref name="room"/>, sitting nowhere on this host, taken for a desk — picked at random
    /// among those — or null.
    /// </summary>
    public BanCaGuestName? Take(DateTimeOffset now, RoomKind room, Random random)
    {
        ArgumentNullException.ThrowIfNull(random);
        if (!Enabled)
        {
            return null;
        }

        lock (_lock)
        {
            var known = _known;
            var free = CrowdNames.InUse([.. known.Select(name => name.Identity)], version.GameId, CrowdUseKind.Seats, now, uses, calendar)
                .Where(identity => RoomOf(identity.Id) == room && !_seated.Contains(identity.Id))
                .ToList();
            if (free.Count == 0)
            {
                return null;
            }

            var picked = free[random.Next(free.Count)];
            _seated.Add(picked.Id);
            return new BanCaGuestName(picked.Id, known.First(name => name.Identity.Id == picked.Id).Name, SeatMoney(picked.Id));
        }
    }

    /// <summary>Whether the name still belongs to the game's seats now: its stint over, it leaves.</summary>
    public bool Stays(long id, DateTimeOffset now) => Enabled && CrowdNames.Shows(id, version.GameId, CrowdUseKind.Seats, now, uses, calendar);

    /// <summary>The name left its seat: another desk may take it.</summary>
    public void Release(long id)
    {
        lock (_lock)
        {
            _seated.Remove(id);
        }
    }

    /// <summary>The room a crowd name plays in: one of the three, drawn from its id — the same on every host, every day.</summary>
    public static RoomKind RoomOf(long id) => Rooms[(int)(Mix(id ^ 0x5DEECE66DL) % (ulong)Rooms.Length)];

    /// <summary>
    /// The money a guest sits down with: even in the logarithm over the seat band [<see cref="BotSeats.MinSeatMoney"/>,
    /// <see cref="BotSeats.MaxSeatMoney"/>], in whole thousands, drawn from its id.
    /// </summary>
    public static long SeatMoney(long id)
    {
        var uniform = Mix(id) / (double)ulong.MaxValue;
        var money = BotSeats.MinSeatMoney * Math.Pow((double)BotSeats.MaxSeatMoney / BotSeats.MinSeatMoney, uniform);
        return Math.Clamp((long)(Math.Round(money / 1_000) * 1_000), BotSeats.MinSeatMoney, BotSeats.MaxSeatMoney);
    }

    /// <summary>A 64-bit mix of an id (splitmix64's finaliser).</summary>
    internal static ulong Mix(long id)
    {
        var mixed = unchecked((ulong)id * 0x9E3779B97F4A7C15UL);
        mixed = (mixed ^ (mixed >> 30)) * 0xBF58476D1CE4E5B9UL;
        mixed = (mixed ^ (mixed >> 27)) * 0x94D049BB133111EBUL;
        return mixed ^ (mixed >> 31);
    }
}

/// <summary>
/// A fish a guest may aim at, as its desk sees it now: what it is worth to a player's eye, whether a guest's bullet may catch it (a
/// plain fish only: never a boss, never a special fish — the jackpots and the features are the people's), and where it is at a
/// world millisecond — null where only the client places it (a parade's fish, the dragon), which a guest locks instead.
/// </summary>
internal sealed record BanCaGuestTarget(long FishId, int Kind, int Worth, bool Catchable, Func<long, PathPoint?> At);

/// <summary>
/// Where the seats' guns are and how a shot is aimed from them (docs/HOP-DONG-BAN-CA.md §6), on the world's 1280 × 720 design screen,
/// origin bottom left — the screen of a player at seat 0 or 1. PersisNodeContainer.prefab puts Player0..3 at (∓260, −360) and
/// (±260, +364) from the centre, each Gun 72 towards the sea; seats 2 and 3 sit at the top and see the world turned half a turn
/// (gfPlayerLayer.ts:140-145).
/// </summary>
internal static class BanCaAim
{
    /// <summary>The client's bullet speed, design units a second (gfBaseConfig.ts:106).</summary>
    public const double BulletSpeed = 938;

    /// <summary>The golden frog's place, as the client sits it (room 4's middle).</summary>
    public static readonly PathPoint FrogPlace = new(640, 400);

    public static PathPoint GunOf(short seat) => seat switch
    {
        0 => new PathPoint(380, 72),
        1 => new PathPoint(900, 72),
        2 => new PathPoint(900, 648),
        _ => new PathPoint(380, 648),
    };

    /// <summary>
    /// The angle a seat fires at to reach <paramref name="point"/>, in degrees in its own frame — the gun at the bottom, 0 to the
    /// right, 90 straight up (gfGameLayer.ts:93-110, gfUtilities.getRotation); a seat at the top is turned half a turn, and the
    /// others add 180 to draw it (gfGameLayer.ts:72-76). A point below the gun's horizon is shot flat along it, as the client's own
    /// <c>_updateAngle</c> does: the wire takes [0, 180].
    /// </summary>
    public static double AngleTo(short seat, PathPoint point)
    {
        var gun = GunOf(seat);
        var dx = point.X - gun.X;
        var dy = point.Y - gun.Y;
        if (seat >= 2)
        {
            dx = -dx;
            dy = -dy;
        }

        var degrees = Math.Atan2(dy, dx) * 180 / Math.PI;
        if (degrees < 0)
        {
            degrees = degrees > -90 ? 0 : 180;
        }

        return Math.Round(degrees, 2);
    }

    /// <summary>How long a bullet flies from a seat's gun to a point, in milliseconds.</summary>
    public static long FlightMs(short seat, PathPoint point)
    {
        var gun = GunOf(seat);
        var dx = point.X - gun.X;
        var dy = point.Y - gun.Y;
        return (long)Math.Ceiling(Math.Sqrt((dx * dx) + (dy * dy)) / BulletSpeed * 1000);
    }

    /// <summary>
    /// Where to aim at a fish swimming <paramref name="at"/>: where it will be when the bullet gets there (the flight to where it is,
    /// then to where that flight takes it), and the flight; null when the server does not know where it is.
    /// </summary>
    public static (PathPoint Point, long FlightMs)? Lead(short seat, Func<long, PathPoint?> at, long worldNow)
    {
        ArgumentNullException.ThrowIfNull(at);
        if (at(worldNow) is not { } now)
        {
            return null;
        }

        var flight = FlightMs(seat, now);
        var ahead = at(worldNow + flight) ?? now;
        return (ahead, FlightMs(seat, ahead));
    }
}

/// <summary>
/// A guest's way of playing, fixed by its name's id — so a name comes back the same player (owner 2026-11-11: "giống người thật"):
/// its auto-fire pace (the client's turbo 0.15 s or plain 0.25 s, <c>fs</c>), how often it locks a big fish, how much it goes for
/// the big ones, how long it holds the fire and rests between, how often it rests long, and the level it likes.
/// </summary>
internal sealed record BanCaGuestStyle(
    int GapMs, double LockLove, double Greed, int BurstLeastMs, int BurstMostMs, int PauseLeastMs, int PauseMostMs, int LongPausePercent, int BetPlace)
{
    /// <summary>The levels a guest likes, by place in the room's list: most play at the lowest two.</summary>
    private static readonly int[] PlaceWeights = [45, 30, 15, 7, 3];

    public static BanCaGuestStyle Of(long id)
    {
        var draw = new Random(unchecked((int)BanCaCrowd.Mix(id ^ 0x2545F4914F6CDD1DL)));
        var roll = draw.Next(100);
        var place = 0;
        while (place < PlaceWeights.Length - 1 && roll >= PlaceWeights[place])
        {
            roll -= PlaceWeights[place];
            place++;
        }

        var burstLeast = draw.Next(2_500, 6_000);
        var pauseLeast = draw.Next(300, 900);
        return new BanCaGuestStyle(
            GapMs: draw.Next(100) < 40 ? 150 : 250,
            LockLove: 0.2 + (draw.NextDouble() * 0.7),
            Greed: 0.3 + draw.NextDouble(),
            BurstLeastMs: burstLeast,
            BurstMostMs: burstLeast + draw.Next(5_000, 12_000),
            PauseLeastMs: pauseLeast,
            PauseMostMs: pauseLeast + draw.Next(1_000, 3_000),
            LongPausePercent: draw.Next(5, 16),
            BetPlace: place);
    }
}

/// <summary>A guest's shot as 2005 tells it: its bullet, its angle in the guest's frame, its level, the fish it locks (−1: none), its fire type.</summary>
internal sealed record BanCaGuestShot(long BulletId, double Angle, long Bet, long LockedFish, int FireType);

/// <summary>A guest's bullet that landed: the fish it was fired at (0: none) and the level it was fired at.</summary>
internal readonly record struct BanCaGuestLanding(long FishId, long Bet);

/// <summary>
/// A guest at a desk's seat, played as a person plays (docs §12.2): bursts of auto-fire at its pace with rests between, now and
/// then a long one; a fish picked by what it is worth to it, aimed where it will be, a big one — a boss, a parade's fish — locked;
/// a new fish every few seconds or when it dies; its level now and then a step up or down; at most 20 bullets in the air, as a
/// player's client allows. Its money is in memory only; its draws decide no money (<see cref="Random"/>).
/// </summary>
internal sealed class BanCaGuest
{
    /// <summary>A player's bullets in the air at most (gfBaseConfig.ts:85).</summary>
    public const int MostInFlight = 20;

    /// <summary>How long a guest keeps to one fish before it may pick another.</summary>
    public const int LeastHoldMs = 1_500;

    public const int MostHoldMs = 6_000;

    /// <summary>A locked bullet's flight when the server does not know where its fish is.</summary>
    public const int LeastLockedFlightMs = 350;

    public const int MostLockedFlightMs = 900;

    /// <summary>A guest looks at its level this often, and changes it now and then.</summary>
    public const int LeastBetLookMs = 20_000;

    public const int MostBetLookMs = 90_000;

    /// <summary>A guest's level leaves it at least this many bullets of money.</summary>
    public const int LeastBullets = 150;

    /// <summary>A rest long enough to look away from the screen.</summary>
    public const int LeastLongPauseMs = 4_000;

    public const int MostLongPauseMs = 12_000;

    private readonly Queue<(long LandsAt, long FishId, long Bet)> _flying = new();
    private readonly Random _random;
    private long _nextBullet;
    private long _burstUntil;
    private long _restUntil;
    private long _holdUntil;
    private long _betLookAt;
    private double _drift;

    public BanCaGuest(BanCaGuestName name, short seat, IReadOnlyList<long> bets, long hostNow, Random random)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(bets);
        ArgumentNullException.ThrowIfNull(random);
        Name = name;
        Seat = seat;
        Style = BanCaGuestStyle.Of(name.Id);
        _random = random;
        _nextBullet = hostNow;
        Money = name.Money;
        Bet = Affordable(bets, Math.Min(Style.BetPlace, bets.Count - 1));
        _restUntil = hostNow + random.Next(400, 1_800);
        _betLookAt = hostNow + random.Next(LeastBetLookMs, MostBetLookMs);
        _drift = random.Next(40, 141);
        NextShotAt = _restUntil;
        ToldWalletAt = hostNow;
    }

    public BanCaGuestName Name { get; }

    public short Seat { get; }

    public BanCaGuestStyle Style { get; }

    /// <summary>The level it shoots at now.</summary>
    public long Bet { get; private set; }

    public long Money { get; private set; }

    /// <summary>The fish it plays for now (0: none), and whether it locks it.</summary>
    public long Target { get; private set; }

    public bool Locked { get; private set; }

    public long NextShotAt { get; private set; }

    public long ToldWalletAt { get; set; }

    public int InFlight => _flying.Count;

    /// <summary>Its money is short of the room's smallest bullet: it leaves.</summary>
    public bool Broke(IReadOnlyList<long> bets) => Money < bets[0];

    /// <summary>
    /// What it does now: a shot when one is due (a burst on, a bullet free, its money enough), else null. A burst over, it rests; a
    /// rest over, a burst begins.
    /// </summary>
    public BanCaGuestShot? Act(long hostNow, long worldNow, IReadOnlyList<BanCaGuestTarget> sight, IReadOnlyList<long> bets)
    {
        ArgumentNullException.ThrowIfNull(sight);
        ArgumentNullException.ThrowIfNull(bets);
        if (hostNow < NextShotAt)
        {
            return null;
        }

        if (hostNow < _restUntil)
        {
            NextShotAt = _restUntil;
            return null;
        }

        if (_burstUntil <= _restUntil)
        {
            // A rest is over: a burst begins.
            _burstUntil = hostNow + _random.Next(Style.BurstLeastMs, Style.BurstMostMs);
        }
        else if (hostNow >= _burstUntil)
        {
            _restUntil = hostNow + (_random.Next(100) < Style.LongPausePercent
                ? _random.Next(LeastLongPauseMs, MostLongPauseMs)
                : _random.Next(Style.PauseLeastMs, Style.PauseMostMs));
            NextShotAt = _restUntil;
            return null;
        }

        LookAtTheLevel(hostNow, bets);
        if (Money < Bet)
        {
            Bet = Affordable(bets, 0);
            if (Money < Bet)
            {
                return null;
            }
        }

        NextShotAt = hostNow + (long)(Style.GapMs * (0.9 + (_random.NextDouble() * 0.25)));
        if (_flying.Count >= MostInFlight)
        {
            return null;
        }

        var target = Pick(hostNow, sight);
        double angle;
        long flight;
        if (target is not null && BanCaAim.Lead(Seat, target.At, worldNow) is { } lead)
        {
            angle = BanCaAim.AngleTo(Seat, lead.Point);
            flight = lead.FlightMs + _random.Next(20, 120);
        }
        else if (target is not null)
        {
            // Locked on a fish only the client places: the bullet follows it there.
            Locked = true;
            angle = BanCaAim.AngleTo(Seat, target.Kind == FishKinds.GoldenFrog ? BanCaAim.FrogPlace : new PathPoint(640, 380));
            flight = _random.Next(LeastLockedFlightMs, MostLockedFlightMs);
        }
        else
        {
            // Nothing to play for: a spray that sweeps the sea, its bullets bouncing off the walls to nothing.
            _drift = Math.Clamp(_drift + _random.Next(-12, 13), 15, 165);
            angle = Math.Round(_drift, 2);
            flight = _random.Next(LeastLockedFlightMs, MostLockedFlightMs);
        }

        Money -= Bet;
        var bulletId = ++_nextBullet;
        _flying.Enqueue((hostNow + flight, target?.FishId ?? 0, Bet));
        return new BanCaGuestShot(bulletId, angle, Bet, Locked && target is not null ? target.FishId : -1, Locked && target is not null ? 0 : 1);
    }

    /// <summary>Its bullets that have landed by now, each with the fish it was fired at and its level.</summary>
    public List<BanCaGuestLanding> Landed(long hostNow)
    {
        var landed = new List<BanCaGuestLanding>();
        while (_flying.TryPeek(out var bullet) && bullet.LandsAt <= hostNow)
        {
            _flying.Dequeue();
            landed.Add(new BanCaGuestLanding(bullet.FishId, bullet.Bet));
        }

        return landed;
    }

    /// <summary>A catch's pay, into its money in memory; a big one may make it raise its level.</summary>
    public void Won(long amount, long bet)
    {
        Money += amount;
        if (bet > 0 && amount >= 20 * bet && _random.Next(100) < 30)
        {
            _betLookAt = 0;
        }
    }

    /// <summary>Its fish now: the one it plays for while it swims and its hold lasts, else one picked by what it is worth to it.</summary>
    private BanCaGuestTarget? Pick(long hostNow, IReadOnlyList<BanCaGuestTarget> sight)
    {
        if (Target != 0 && hostNow < _holdUntil && sight.FirstOrDefault(fish => fish.FishId == Target) is { } kept)
        {
            return kept;
        }

        Target = 0;
        Locked = false;
        if (sight.Count == 0)
        {
            return null;
        }

        var weights = sight.Select(fish => Math.Pow(Math.Max(1, fish.Worth), Style.Greed)).ToList();
        var roll = _random.NextDouble() * weights.Sum();
        var picked = sight[^1];
        for (var i = 0; i < sight.Count; i++)
        {
            roll -= weights[i];
            if (roll <= 0)
            {
                picked = sight[i];
                break;
            }
        }

        Target = picked.FishId;
        _holdUntil = hostNow + _random.Next(LeastHoldMs, MostHoldMs);
        Locked = picked.Worth >= 10 ? _random.NextDouble() < Style.LockLove : _random.NextDouble() < Style.LockLove / 4;
        return picked;
    }

    /// <summary>Now and then a step towards the level it likes, or a step either way; never one its money cannot hold.</summary>
    private void LookAtTheLevel(long hostNow, IReadOnlyList<long> bets)
    {
        if (hostNow < _betLookAt)
        {
            return;
        }

        _betLookAt = hostNow + _random.Next(LeastBetLookMs, MostBetLookMs);
        var place = Math.Max(0, bets.ToList().IndexOf(Bet));
        var liked = Math.Min(Style.BetPlace, bets.Count - 1);
        var step = place < liked ? 1 : place > liked ? -1 : _random.Next(3) - 1;
        if (_random.Next(100) < 50)
        {
            Bet = Affordable(bets, Math.Clamp(place + step, 0, bets.Count - 1));
        }
    }

    /// <summary>The level at <paramref name="place"/>, or the highest below it that leaves the money <see cref="LeastBullets"/> bullets.</summary>
    private long Affordable(IReadOnlyList<long> bets, int place)
    {
        for (var at = place; at > 0; at--)
        {
            if (bets[at] * LeastBullets <= Money)
            {
                return bets[at];
            }
        }

        return bets[0];
    }
}

/// <summary>What a turn of a desk's guests does: the frames to tell, the fish they killed.</summary>
internal sealed record BanCaGuestTurn(IReadOnlyList<JsonObject> Frames, IReadOnlyList<long> Killed);

/// <summary>
/// A desk's guests (docs §12): at its empty seats while real players shoot there — their money in memory only, their shots and
/// catches told as a player's (2003, 2005, 2007, 2037, 2008), no row in the database, no entry in the ledger. They come one at a time
/// as people sit (the first within a few seconds), as many as the day's hour wants (<see cref="BanCaCrowd.WantedAt"/>), and each
/// plays as a person does (<see cref="BanCaGuest"/>). A bullet that lands on the fish it was fired at may catch it, at the room's
/// return; a catch kills its fish on this host's screens: the world is one, and a fish a guest caught is not there for a real
/// bullet. On another host, or after a restart, the guests are gone and what they caught may swim again in a 2002 — accepted. A
/// real player who sits takes the seat: the guest leaves first. Driven by its desk, under the desk's lock; its draws decide no money.
/// </summary>
internal sealed class BanCaGuestTable(BanCaCrowd crowd, Random random, IBanCaWire wire)
{
    /// <summary>A guest's money told again this often (2037): the others' screens show it.</summary>
    public const int WalletEveryMs = 5_000;

    /// <summary>The first guest sits this soon after people come; the next ones come this far apart.</summary>
    public const int LeastFirstMs = 800;

    public const int MostFirstMs = 4_000;

    public const int LeastNextMs = 4_000;

    public const int MostNextMs = 25_000;

    /// <summary>Shots a guest may fire in one turn of the desk (a turbo pace is faster than a turn).</summary>
    private const int MostShotsATurn = 2;

    private readonly Dictionary<short, BanCaGuest> _guests = [];
    private long? _nextArrivalAt;

    public IReadOnlyCollection<BanCaGuest> Guests => _guests.Values;

    /// <summary>A real player sat at <paramref name="seat"/>: the guest there leaves first — its 2008, then the player's 2003.</summary>
    public JsonObject? Vacate(short seat)
    {
        if (!_guests.Remove(seat, out var guest))
        {
            return null;
        }

        crowd.Release(guest.Name.Id);
        return BanCaFrames.Exit(seat);
    }

    /// <summary>Every guest leaves (the desk retires, nobody real is left): their 2008s.</summary>
    public IReadOnlyList<JsonObject> Clear()
    {
        var frames = _guests.Keys.Select(BanCaFrames.Exit).ToList();
        foreach (var guest in _guests.Values)
        {
            crowd.Release(guest.Name.Id);
        }

        _guests.Clear();
        _nextArrivalAt = null;
        return frames;
    }

    /// <summary>A guest as 2002 and 2003 show it: the avatar its name's id gives, as the host's bundle names it (a guest chose none).</summary>
    public BanCaSeatShown Shown(BanCaGuest guest) =>
        new(guest.Seat, guest.Name.Id, guest.Name.DisplayName, wire.AvatarOf(guest.Name.Id, null), guest.Money, guest.Bet);

    /// <summary>
    /// One turn: a guest whose stint is over or whose money ran short leaves; with real players here a guest comes when one is due
    /// (up to what the hour wants); each guest acts, and each of its bullets that landed may catch the plain fish it was fired at,
    /// by a draw of its own at the room's return, as its version's catalogue has the fish. <paramref name="sight"/> is what the guests
    /// may aim at now, asked only when one acts.
    /// Nobody real here: every guest leaves.
    /// </summary>
    public BanCaGuestTurn Turn(
        long hostNow, long worldNow, DateTimeOffset now, bool peopleHere, IReadOnlySet<short> taken, RoomRules rules, BanCaRules version, Func<IReadOnlyList<BanCaGuestTarget>> sight)
    {
        ArgumentNullException.ThrowIfNull(taken);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(sight);
        if (!peopleHere || !crowd.Enabled)
        {
            return new BanCaGuestTurn(Clear(), []);
        }

        var frames = new List<JsonObject>();
        var killed = new List<long>();
        _nextArrivalAt ??= hostNow + random.Next(LeastFirstMs, MostFirstMs);
        foreach (var guest in _guests.Values.ToList())
        {
            if (!crowd.Stays(guest.Name.Id, now) || guest.Broke(rules.Bets))
            {
                frames.Add(Vacate(guest.Seat)!);

                // A seat just left stays empty a while, as at a real table.
                _nextArrivalAt = Math.Max(_nextArrivalAt.Value, hostNow + random.Next(LeastNextMs, MostNextMs));
            }
        }

        if (_guests.Count > crowd.MostPerDesk)
        {
            // The admin seats fewer now: one leaves a turn.
            var seats = _guests.Keys.ToList();
            frames.Add(Vacate(seats[random.Next(seats.Count)])!);
        }
        if (hostNow >= _nextArrivalAt && _guests.Count < crowd.WantedAt(now))
        {
            var free = Enumerable.Range(0, 4).Select(seat => (short)seat).Where(seat => !taken.Contains(seat) && !_guests.ContainsKey(seat)).ToList();
            if (free.Count > 0 && crowd.Take(now, rules.Kind, random) is { } name)
            {
                var guest = new BanCaGuest(name, free[random.Next(free.Count)], rules.Bets, hostNow, random);
                _guests[guest.Seat] = guest;
                frames.Add(BanCaFrames.PlayerEnter(Shown(guest)));
            }

            _nextArrivalAt = hostNow + random.Next(LeastNextMs, MostNextMs);
        }

        var draws = new GuestDraws(random);
        IReadOnlyList<BanCaGuestTarget>? seen = null;
        foreach (var guest in _guests.Values.ToList())
        {
            for (var shots = 0; shots < MostShotsATurn && hostNow >= guest.NextShotAt; shots++)
            {
                seen ??= sight();
                var aimable = killed.Count == 0 ? seen : [.. seen.Where(fish => !killed.Contains(fish.FishId))];
                if (guest.Act(hostNow, worldNow, aimable, rules.Bets) is not { } shot)
                {
                    break;
                }

                frames.Add(BanCaFrames.Fire(guest.Seat, shot.Angle, shot.Bet, shot.LockedFish, shot.BulletId, shot.FireType));
            }

            foreach (var landing in guest.Landed(hostNow))
            {
                seen ??= sight();
                if (killed.Contains(landing.FishId) || seen.FirstOrDefault(fish => fish.FishId == landing.FishId) is not { Catchable: true } fish)
                {
                    continue;
                }

                var outcome = CatchOdds.Decide(version.KindOf(fish.Kind), rules.RtpBasisPoints, draws);
                if (!outcome.Caught)
                {
                    continue;
                }

                var won = checked(landing.Bet * outcome.Multiplier);
                guest.Won(won, landing.Bet);
                killed.Add(fish.FishId);
                frames.Add(BanCaFrames.Caught(guest.Seat, fish.FishId, won, landing.Bet, guest.Money));
            }

            if (hostNow - guest.ToldWalletAt >= WalletEveryMs)
            {
                guest.ToldWalletAt = hostNow;
                frames.Add(BanCaFrames.Wallet(guest.Seat, guest.Money));
            }
        }

        return new BanCaGuestTurn(frames, killed);
    }

    /// <summary>The guests' draws as the rules ask them: no money hangs on them.</summary>
    private sealed class GuestDraws(Random random) : IRandomSource
    {
        public int NextBelow(int exclusiveMax) => random.Next(exclusiveMax);
    }
}

/// <summary>
/// Reads the admin's switch every <see cref="BanCaCrowd.SettingsEvery"/> and the crowd's names every <see cref="BanCaCrowd.RosterEvery"/>
/// while this host may seat guests. A reading that fails is tried at the next; the switch keeps what it last read.
/// </summary>
internal sealed partial class BanCaCrowdRoster(BanCaCrowd crowd, BanCaSessionStore store, TimeProvider time, ILogger<BanCaCrowdRoster> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!crowd.Configured)
        {
            return;
        }

        using var timer = new PeriodicTimer(BanCaCrowd.SettingsEvery, time);
        DateTimeOffset? namesAt = null;
        try
        {
            do
            {
                try
                {
                    if (await store.ReadBotSettingsAsync(crowd.GameId, stoppingToken).ConfigureAwait(false) is { } settings)
                    {
                        crowd.Set(settings);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    LogReadFailed(logger, ex.Message);
                }

                if (namesAt is { } at && time.GetUtcNow() - at < BanCaCrowd.RosterEvery)
                {
                    continue;
                }

                try
                {
                    var names = await store.ReadCrowdNamesAsync(stoppingToken).ConfigureAwait(false);
                    crowd.Know([.. names.Select(name => (new CrowdIdentity(name.Id, name.CreatedAt), name.DisplayName))]);
                    namesAt = time.GetUtcNow();
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    LogReadFailed(logger, ex.Message);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping.
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The Bắn Cá guests' names or switch could not be read: {Reason}")]
    private static partial void LogReadFailed(ILogger logger, string reason);
}
