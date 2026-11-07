using System.Text.Json.Nodes;
using Games.BanCa;
using Platform.Core.Time;
using Platform.GameHost.Games.Bots;
using Platform.GameHost.Games.Cc30;
using Platform.Infrastructure.Games.BanCa;
using Platform.Infrastructure.Games.Crowd;
using Platform.Protocol.BanCa;

namespace Platform.GameHost.Games.BanCa;

/// <summary>
/// Bắn Cá's guests (docs/THIET-KE-BAN-CA.md §12, Q8; THIET-KE-BOT-CHUNG.md "loại 1", wholly virtual) on a host: whether they come
/// (<c>BanCa:Bots:Enabled</c>, off by default) and how many at a desk at most.
/// </summary>
internal sealed record BanCaBotOptions(bool Enabled, int MostPerDesk)
{
    public const string EnabledKey = "BanCa:Bots:Enabled";
    public const string MostPerDeskKey = "BanCa:Bots:MostPerDesk";

    public static BanCaBotOptions Off { get; } = new(false, 0);

    public static BanCaBotOptions FromConfiguration(IConfiguration configuration) => new(
        configuration.GetValue(EnabledKey, false),
        Math.Clamp(configuration.GetValue(MostPerDeskKey, 2), 0, 3));
}

/// <summary>A crowd name a desk may seat: who, and the money it sits down with (the seat band, drawn from its id).</summary>
internal sealed record BanCaGuestName(long Id, string DisplayName, long Money);

/// <summary>
/// The crowd's names Bắn Cá takes for its seats (<see cref="CrowdUseKind.Seats"/> of game 400: <c>Crowd:Uses:400</c>), as last read,
/// and which of them sit somewhere on this host — a name in one place at a time. Without that line the guests never come.
/// </summary>
internal sealed class BanCaCrowd(BanCaBotOptions options, CrowdUses uses, BusinessCalendar calendar)
{
    /// <summary>How often the crowd's names are read again.</summary>
    public static readonly TimeSpan RosterEvery = TimeSpan.FromMinutes(5);

    private readonly Lock _lock = new();
    private readonly HashSet<long> _seated = [];
    private IReadOnlyList<(CrowdIdentity Identity, string Name)> _known = [];

    public bool Enabled => options.Enabled && options.MostPerDesk > 0 && uses.Of(BanCaGame.GameId) is not null;

    public int MostPerDesk => options.MostPerDesk;

    /// <summary>The crowd's names as read now. Any thread.</summary>
    public void Know(IReadOnlyList<(CrowdIdentity Identity, string Name)> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        lock (_lock)
        {
            _known = names;
        }
    }

    /// <summary>A name of the game's seats now, sitting nowhere on this host, taken for a desk — or null.</summary>
    public BanCaGuestName? Take(DateTimeOffset now)
    {
        if (!Enabled)
        {
            return null;
        }

        lock (_lock)
        {
            var known = _known;
            foreach (var identity in CrowdNames.InUse([.. known.Select(name => name.Identity)], BanCaGame.GameId, CrowdUseKind.Seats, now, uses, calendar))
            {
                if (_seated.Add(identity.Id))
                {
                    return new BanCaGuestName(identity.Id, known.First(name => name.Identity.Id == identity.Id).Name, SeatMoney(identity.Id));
                }
            }

            return null;
        }
    }

    /// <summary>Whether the name still belongs to the game's seats now: its stint over, it leaves.</summary>
    public bool Stays(long id, DateTimeOffset now) => Enabled && CrowdNames.Shows(id, BanCaGame.GameId, CrowdUseKind.Seats, now, uses, calendar);

    /// <summary>The name left its seat: another desk may take it.</summary>
    public void Release(long id)
    {
        lock (_lock)
        {
            _seated.Remove(id);
        }
    }

    /// <summary>
    /// The money a guest sits down with: even in the logarithm over the seat band [<see cref="BotSeats.MinSeatMoney"/>,
    /// <see cref="BotSeats.MaxSeatMoney"/>], in whole thousands, drawn from its id.
    /// </summary>
    public static long SeatMoney(long id)
    {
        var mixed = unchecked((ulong)id * 0x9E3779B97F4A7C15UL);
        mixed = (mixed ^ (mixed >> 30)) * 0xBF58476D1CE4E5B9UL;
        mixed = (mixed ^ (mixed >> 27)) * 0x94D049BB133111EBUL;
        var uniform = (mixed ^ (mixed >> 31)) / (double)ulong.MaxValue;
        var money = BotSeats.MinSeatMoney * Math.Pow((double)BotSeats.MaxSeatMoney / BotSeats.MinSeatMoney, uniform);
        return Math.Clamp((long)(Math.Round(money / 1_000) * 1_000), BotSeats.MinSeatMoney, BotSeats.MaxSeatMoney);
    }
}

/// <summary>A guest at a desk's seat: its name, its level, its money in memory, its next shot, its bullets in the air.</summary>
internal sealed class BanCaGuest(BanCaGuestName name, short seat, long bet, long hostNow, Random random)
{
    /// <summary>Between two shots: a player holding the fire button now and then.</summary>
    public const int LeastGapMs = 350;

    public const int MostGapMs = 1_400;

    /// <summary>A bullet's flight before it hits.</summary>
    public const int LeastFlightMs = 300;

    public const int MostFlightMs = 1_100;

    private readonly Queue<long> _landing = new();
    private long _nextBullet = hostNow;

    public BanCaGuestName Name { get; } = name;

    public short Seat { get; } = seat;

    public long Bet { get; } = bet;

    public long Money { get; private set; } = name.Money;

    public long NextShotAt { get; private set; } = hostNow + random.Next(LeastGapMs, MostGapMs);

    public long ToldWalletAt { get; set; } = hostNow;

    /// <summary>A shot now: its bullet id and angle, its bet spent; null when its money is short of a bullet.</summary>
    public (long BulletId, double Angle)? Shoot(long hostNow)
    {
        NextShotAt = hostNow + random.Next(LeastGapMs, MostGapMs);
        if (Money < Bet)
        {
            return null;
        }

        Money -= Bet;
        var bulletId = ++_nextBullet;
        _landing.Enqueue(hostNow + random.Next(LeastFlightMs, MostFlightMs));
        return (bulletId, random.Next(-80, 81) + Math.Round(random.NextDouble(), 2));
    }

    /// <summary>How many of its bullets have landed by now.</summary>
    public int Landed(long hostNow)
    {
        var landed = 0;
        while (_landing.TryPeek(out var at) && at <= hostNow)
        {
            _landing.Dequeue();
            landed++;
        }

        return landed;
    }

    /// <summary>A catch's pay, into its money in memory.</summary>
    public void Won(long amount) => Money += amount;
}

/// <summary>What a turn of a desk's guests does: the frames to tell, the fish they killed.</summary>
internal sealed record BanCaGuestTurn(IReadOnlyList<JsonObject> Frames, IReadOnlyList<long> Killed);

/// <summary>
/// A desk's guests (docs §12): at its empty seats while real players shoot there — their money in memory only, their shots and
/// catches told as a player's (2003, 2005, 2007, 2037, 2008), no row in the database, no entry in the ledger. A catch kills its fish
/// on this host's screens: the world is one, and a fish a guest caught is not there for a real bullet — it flies on to another; a
/// real hit landing on it before the 2007 reached that screen misses, as against another player's catch. On another host, or after
/// a restart, the guests are gone and what they caught may swim again in a 2002 — accepted. A real player who sits takes the seat: the guest leaves first. Guests shoot plain fish only: never a boss, never a
/// special fish — the jackpots and the features are the people's. Driven by its desk, under the desk's lock; its draws decide no
/// money (<see cref="Random"/>).
/// </summary>
internal sealed class BanCaGuestTable(BanCaCrowd crowd, Random random)
{
    /// <summary>A guest's money told again this often (2037): the others' screens show it.</summary>
    public const int WalletEveryMs = 5_000;

    private readonly Dictionary<short, BanCaGuest> _guests = [];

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
        return frames;
    }

    /// <summary>A guest as 2002 and 2003 show it.</summary>
    public static BanCaSeatShown Shown(BanCaGuest guest) =>
        new(guest.Seat, guest.Name.Id, guest.Name.DisplayName, Cc30Rest.AvatarOf(guest.Name.Id), guest.Money, guest.Bet);

    /// <summary>
    /// One turn: a guest whose stint is over or whose money ran short leaves; with real players here, a free seat takes a guest (up
    /// to the desk's most); each guest shoots when due, and each bullet that landed hits a plain fish on the screen — caught at the
    /// room's return, by a draw of its own. Nobody real here: every guest leaves.
    /// </summary>
    public BanCaGuestTurn Turn(long hostNow, DateTimeOffset now, bool peopleHere, IReadOnlySet<short> taken, RoomRules rules, Func<IReadOnlyList<(long FishId, int Kind)>> screen)
    {
        ArgumentNullException.ThrowIfNull(taken);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(screen);
        if (!peopleHere || !crowd.Enabled)
        {
            return new BanCaGuestTurn(Clear(), []);
        }

        var frames = new List<JsonObject>();
        var killed = new List<long>();
        foreach (var guest in _guests.Values.ToList())
        {
            if (!crowd.Stays(guest.Name.Id, now))
            {
                frames.Add(Vacate(guest.Seat)!);
            }
        }

        for (short seat = 0; seat < 4 && _guests.Count < crowd.MostPerDesk; seat++)
        {
            if (taken.Contains(seat) || _guests.ContainsKey(seat) || crowd.Take(now) is not { } name)
            {
                continue;
            }

            // The room's lower levels, as a player who stays a while shoots.
            var guest = new BanCaGuest(name, seat, rules.Bets[random.Next(Math.Min(3, rules.Bets.Count))], hostNow, random);
            _guests[seat] = guest;
            frames.Add(BanCaFrames.PlayerEnter(Shown(guest)));
        }

        var draws = new GuestDraws(random);
        List<(long FishId, int Kind)>? onScreen = null;
        foreach (var guest in _guests.Values.ToList())
        {
            if (hostNow >= guest.NextShotAt)
            {
                if (guest.Shoot(hostNow) is not { } shot)
                {
                    frames.Add(Vacate(guest.Seat)!);
                    continue;
                }

                frames.Add(BanCaFrames.Fire(guest.Seat, shot.Angle, guest.Bet, -1, shot.BulletId, 0));
            }

            for (var landed = guest.Landed(hostNow); landed > 0; landed--)
            {
                onScreen ??= [.. screen()];
                var targets = onScreen.Where(fish => SpecialFish.Blastable(fish.Kind) && !killed.Contains(fish.FishId)).ToList();
                if (targets.Count == 0)
                {
                    break;
                }

                var (fishId, kind) = targets[random.Next(targets.Count)];
                var outcome = CatchOdds.Decide(FishKinds.Of(kind), rules.RtpBasisPoints, draws);
                if (!outcome.Caught)
                {
                    continue;
                }

                var won = checked(guest.Bet * outcome.Multiplier);
                guest.Won(won);
                killed.Add(fishId);
                frames.Add(BanCaFrames.Caught(guest.Seat, fishId, won, guest.Bet, guest.Money));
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

/// <summary>Reads the crowd's names every <see cref="BanCaCrowd.RosterEvery"/> while the guests may come. A reading that fails is tried at the next.</summary>
internal sealed partial class BanCaCrowdRoster(BanCaCrowd crowd, BanCaSessionStore store, TimeProvider time, ILogger<BanCaCrowdRoster> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!crowd.Enabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(BanCaCrowd.RosterEvery, time);
        try
        {
            do
            {
                try
                {
                    var names = await store.ReadCrowdNamesAsync(stoppingToken).ConfigureAwait(false);
                    crowd.Know([.. names.Select(name => (new CrowdIdentity(name.Id, name.CreatedAt), name.DisplayName))]);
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "The Bắn Cá guests' names could not be read: {Reason}")]
    private static partial void LogReadFailed(ILogger logger, string reason);
}
