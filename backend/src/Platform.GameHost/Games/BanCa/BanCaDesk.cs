using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Games.BanCa;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.BanCa;
using Platform.Protocol.BanCa;

namespace Platform.GameHost.Games.BanCa;

/// <summary>
/// One desk as this host runs it (docs/THIET-KE-BAN-CA.md §5): its fish world — a pure function of the desk's seed, so any host
/// running the desk tells the same fish — the sockets of its seats on this host and their shooting seats (<see cref="BanCaSeat"/>),
/// and what the database says of the rest. Every second it reads the desk's open sessions and its recent catches (any host's): a
/// seat that came tells the others 2003, a seat that went 2008. Every tick it tells each socket the world since it was last told
/// (<see cref="BanCaNarration"/>). It decides whether a hit can catch its fish now; the catches themselves are the database's.
/// Lock order: a seat's lock, then the desk's — the desk never calls a seat under its own.
/// </summary>
internal sealed class BanCaDesk(BanCaDeskRow row, RoomRules rules, IReadOnlyList<long> dragonInfo, BanCaServices services, ILoggerFactory loggers, CancellationToken stopping)
{
    /// <summary>A seat's hold renewed this often while its socket is here (it lapses <see cref="BanCaOptions.SeatHold"/> after).</summary>
    public static readonly TimeSpan HoldRenewal = TimeSpan.FromSeconds(20);

    /// <summary>The database read again this often: the seats and the catches of the other hosts.</summary>
    public static readonly TimeSpan Refresh = TimeSpan.FromSeconds(1);

    /// <summary>The catches' draws: a cryptographic generator (CLAUDE.md rule 15); the world's generator decides no money.</summary>

    /// <summary>
    /// The dragon's end (2043) is told this long after it swims out: every hit on it — any host's, decided within its window — is
    /// written by then, and a read of its rows from after that moment says how its visit ended.
    /// </summary>
    public const long DragonEndMarginMs = FishSchedule.HitMarginMs + 3_000;

    /// <summary>The levers read again this often: a room's return, the auto-lose dial, a pop order (docs §11).</summary>
    public static readonly TimeSpan LeversEvery = TimeSpan.FromSeconds(10);

    private readonly Lock _lock = new();
    private readonly FishSchedule _world = BanCaRules.Of(row.GameId).WorldOf(row.Seed, row.Room);

    /// <summary>The desk's version's rules (docs/THIET-KE-BAN-CA.md §2.6): its fish, its parades — the ones its world draws.</summary>
    public BanCaRules Version => _world.Rules;

    // The levers (docs §11): the room's rules (its return), the auto-lose dial, the room's pending pop order — as last read.
    private RoomRules _rules = rules;
    private readonly BanCaGuestTable? _guests = services.Crowd is { } crowd ? new BanCaGuestTable(crowd, new Random(), services.Wire) : null;
    private int _autoLose;
    private (long OrderId, long PlayerId)? _popOrder;

    // The gods' jackpots' pending pop orders (Hải Thần's room 4, V605, step P4d), by pot — as last read.
    private IReadOnlyDictionary<BanCaPot, (long OrderId, long PlayerId)> _godOrders = NoGodOrders;
    private long _leversReadAt;

    // Room 3's dragon (docs/THIET-KE-BAN-CA.md §10.1): the visit followed; each session's balls of it by number, with what each paid
    // (the database's rows and this host's commits merged — a row twice is the same row); the numbers its batches are still writing;
    // its pop; whether its end (2043) was told; the world's ms from which the last read of its rows started.
    private readonly Dictionary<long, Dictionary<int, long>> _balls = [];
    private readonly Dictionary<long, HashSet<int>> _ballsWriting = [];
    private DragonVisit? _visit;
    private (long SessionId, long Amount)? _dragonPop;

    // A pop this host decided whose batch is still being written: no second one is decided until it is (one pop a batch).
    private long? _dragonPopWriting;
    private bool _visitTold;
    private long _visitReadFrom = long.MinValue;

    // Room 4's golden frog (docs §10.1): its life and its stage as the desk knows them — the database's and this host's batches; a
    // decision steps it at once, the next read corrects — when its life began on the host's clock (its BuildTick: the entrance plays
    // 4 s), when a popped frog comes back; the awards of its life told, its pop told; the state its clients were told (stt 0..7).
    private readonly HashSet<(long SessionId, long BulletId)> _frogTold = [];
    private int _frogLife = 1;
    private int _frogStage;
    private long _frogBornAt = row.OpenedAt.ToUnixTimeMilliseconds();
    private long _frogBackAt;
    private bool _frogPopTold;
    private int _frogShown;

    // The frog's steps (a stage, a pop) this host decided and its batches are still writing, by session; and a count of every change
    // to them. A read of the database with none writing — before and after it — is the frog's truth: a step that did not stand
    // (another seat's came first, its batch was refused, its order was gone) is undone, never left to stall the frog.
    private readonly Dictionary<long, int> _frogWriting = [];
    private long _frogMoves;

    /// <summary>
    /// Hải Thần's Trấn Hải Thần (docs/THIET-KE-BAN-CA.md §2.8): the pieces broken of each boss as this desk holds them (its fish id; 5
    /// caught), its pieces decided here and being written (a session's count), and a count of this host's moves of them — a read of the
    /// database lowers a boss's pieces only when none of this host's was being written before or after it (as the frog's steps).
    /// </summary>
    private readonly Dictionary<long, int> _bossStages = [];
    private readonly Dictionary<long, int> _bossWriting = [];

    // Hải Thần's room 4, the gods (docs/THIET-KE-BAN-CA.md §2.9): the visit followed, from its warning; the golden god's items of it
    // told (2042), by session and bullet; a pop this host decided whose batch is still being written (one pop a visit); whether the
    // visit is over — popped (2043), vanished as its jackpot popped at another desk (2057) or swum out (no frame).
    private GodVisit? _god;
    private readonly HashSet<(long SessionId, long BulletId)> _godItemsTold = [];
    private long? _godPopWriting;
    private bool _godOver;

    // The pieces broken of each boss that are WRITTEN — this host's committed batches, a read of the database —, never one still being
    // written: what a seat sitting down is shown (lItm). It only grows: a written piece stays broken.
    private readonly Dictionary<long, int> _bossWritten = [];
    private long _bossMoves;
    private long _bossReadAt;
    private readonly long _worldStart = row.WorldStartedAt.ToUnixTimeMilliseconds();
    private readonly Dictionary<long, Watch> _watches = [];
    private readonly Dictionary<long, BanCaSeat> _players = [];
    private readonly Dictionary<long, long> _dying = [];
    private readonly HashSet<long> _killed = [];
    private readonly Dictionary<long, int> _kingPayouts = [];
    private readonly ConcurrentQueue<long> _released = new();
    private Dictionary<short, BanCaSeatRow> _seats = [];
    private long _refreshedAt;
    private long _frogReadAt;
    private long _emptySince = services.Time.GetUtcNow().ToUnixTimeMilliseconds();
    private bool _retired;

    public long DeskId => row.Id;

    /// <summary>
    /// The boss of the desk's room (<see cref="WorldPlan.Boss"/>): every branch of a boss's behaviour follows it, never the room's number —
    /// room 4 is Thiềm Thừ's frog and Hải Thần's gods.
    /// </summary>
    public RoomBoss Boss => _world.Plan.Boss;

    /// <summary>Every frame told to the desk's sockets here, as it is told (tests: a desk without sockets).</summary>
    internal Action<JsonObject>? Heard { get; init; }

    /// <summary>The room's rules as last read (its return the admin's, docs §11): read without the desk's lock.</summary>
    public RoomRules Rules => Volatile.Read(ref _rules);

    public bool IsRetired
    {
        get
        {
            lock (_lock)
            {
                return _retired;
            }
        }
    }

    /// <summary>The world's millisecond at a moment of the host's clock.</summary>
    public long WorldAt(long hostMs) => hostMs - _worldStart;

    /// <summary>
    /// A seat's socket sits down (3001): the desk reads its seats and catches and the session's own state, tells the socket 2001
    /// then 2002, and the others 2003 if the seat is new to them; the session shoots through its <see cref="BanCaSeat"/> — a new
    /// one, or the one it had here, told BEFORE the 2002 that its client drops its bullets with it. The socket is bound to its seat
    /// before its first frame: the client fires as soon as it has the 2002. Retired meanwhile: the caller opens the desk again. A
    /// session closed since its ticket admitted the socket is told 2008: its client goes back to the lobby.
    /// </summary>
    public async Task<(bool Retired, BanCaSeat? Seat)> AttachAsync(BanCaDeskSocket socket, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(socket);
        var hostNow = services.Time.GetUtcNow().ToUnixTimeMilliseconds();
        var (seats, kills) = await ReadAsync(WorldAt(hostNow), background: false, cancellationToken).ConfigureAwait(false);
        var session = await services.Database.BoundedAsync(ct => services.Store.ReadAsync(socket.SessionId, ct), cancellationToken).ConfigureAwait(false);
        var flying = await services.Database.BoundedAsync(ct => services.Store.ReadFlyingAsync(socket.SessionId, ct), cancellationToken).ConfigureAwait(false);
        var laser = session is null
            ? null
            : await services.Database.BoundedAsync(ct => services.Store.ReadHeldLaserAsync(session.PlayerId, ct), cancellationToken).ConfigureAwait(false);
        var gun = session is null || Boss != RoomBoss.Frog
            ? null
            : await services.Database.BoundedAsync(ct => services.Store.ReadGunAsync(socket.SessionId, ct), cancellationToken).ConfigureAwait(false);
        IReadOnlyList<BanCaPotRow> pots = Boss == RoomBoss.Gods
            ? await services.Database.BoundedAsync(ct => services.Store.ReadPotsAsync(row.GameId, row.Room, ct), cancellationToken).ConfigureAwait(false)
            : [];

        // The session's seat here, if it has one: its bullets in flight go back before the 2002 that drops them — a fire sent after
        // that 2002 is the client's own and stays.
        BanCaSeat? had;
        lock (_lock)
        {
            _players.TryGetValue(socket.SessionId, out had);
        }

        if (had is { IsOver: false })
        {
            had.Resync();
        }

        BanCaDeskSocket? replaced = null;
        BanCaSeat? started = null;
        BanCaSeat? player = null;
        List<BanCaSeat> gone;
        lock (_lock)
        {
            if (_retired)
            {
                return (true, null);
            }

            gone = Apply(seats, kills, hostNow);
            if (session is not { Open: true } || !_seats.TryGetValue(socket.Seat, out var mine) || mine.SessionId != socket.SessionId)
            {
                socket.Send(BanCaFrames.Exit(socket.Seat));
            }
            else
            {
                if (_watches.TryGetValue(socket.SessionId, out var old) && !ReferenceEquals(old.Socket, socket))
                {
                    replaced = old.Socket;
                }

                _watches[socket.SessionId] = new Watch(socket) { ToldUntil = WorldAt(hostNow), HeldAt = hostNow };
                if (_players.TryGetValue(socket.SessionId, out var current) && !current.IsOver)
                {
                    player = current;
                }
                else
                {
                    player = new BanCaSeat(this, session, flying, laser, gun, services, loggers.CreateLogger<BanCaSeat>());
                    _players[socket.SessionId] = player;
                    started = player;
                }

                socket.Seated(this, player);
                socket.Send(
                    services.Wire.WithGodCeilings(BanCaFrames.GameLogin(socket.Seat, row.Id, (int)row.Room, _rules.Bets, dragonInfo), pots),
                    Board(hostNow, socket.SessionId));
                if (Boss is RoomBoss.Dragon or RoomBoss.Frog && services.JackpotOf(row.GameId, row.Room) is { } jackpot)
                {
                    // The dragon's and the frog's rooms: their jackpot as last read here (the pump tells it again when it moves).
                    socket.Send(BanCaFrames.RoomJackpot(jackpot));
                }

                if (Boss == RoomBoss.Gods)
                {
                    // The gods' room: their two jackpots as last read here (2034, one a god; the pump tells them again when they move).
                    foreach (var frame in services.Wire.GodJackpots(BanCaWire.GameGodJackpot, GodJackpotsRead()))
                    {
                        socket.Send(frame);
                    }
                }
            }
        }

        foreach (var seat in gone)
        {
            seat.Stop();
        }

        if (player is null)
        {
            return (false, null);
        }

        started?.Start(stopping);

        // Another socket of the same session (the client reconnected before the old one was seen to drop): the newest wins.
        replaced?.Close(Closing.Replaced);
        await services.Database.BoundedAsync(ct => services.Store.HoldAsync(socket.SessionId, services.Options.SeatHold, ct), cancellationToken).ConfigureAwait(false);
        return (false, player);
    }

    /// <summary>The socket is gone: the seat stays — and writes what it holds — held <see cref="BanCaOptions.SeatHold"/> from now.</summary>
    public void Detach(BanCaDeskSocket socket)
    {
        lock (_lock)
        {
            if (_watches.TryGetValue(socket.SessionId, out var watch) && ReferenceEquals(watch.Socket, socket))
            {
                _watches.Remove(socket.SessionId);
                _released.Enqueue(socket.SessionId);
                if (_watches.Count == 0)
                {
                    _emptySince = services.Time.GetUtcNow().ToUnixTimeMilliseconds();
                }
            }
        }
    }

    /// <summary>
    /// The player leaves (2008), or is sent away: the seat writes what waits, the session closes — its bullets in flight refunded,
    /// its escrow back to the main account — and every seat hears 2008, the leaver too.
    /// </summary>
    public async Task ExitAsync(long sessionId, short seat, CancellationToken cancellationToken)
    {
        BanCaSeat? player;
        lock (_lock)
        {
            _players.TryGetValue(sessionId, out player);
        }

        if (player is not null)
        {
            await player.EndAsync().ConfigureAwait(false);
        }

        await services.Database.BoundedAsync(ct => services.Store.CloseAsync(sessionId, ct), cancellationToken).ConfigureAwait(false);
        lock (_lock)
        {
            _players.Remove(sessionId);
            ReleaseAll(sessionId);
            if (_seats.TryGetValue(seat, out var shown) && shown.SessionId == sessionId)
            {
                _seats.Remove(seat);
                Tell(BanCaFrames.Exit(seat));
            }
            else if (_watches.TryGetValue(sessionId, out var watch))
            {
                watch.Socket.Send(BanCaFrames.Exit(seat));
            }

            _watches.Remove(sessionId);
        }
    }

    /// <summary>2052: the app hidden — the client drops the world's frames, none are sent until it shows again.</summary>
    public void Hide(BanCaDeskSocket socket)
    {
        lock (_lock)
        {
            if (_watches.TryGetValue(socket.SessionId, out var watch) && ReferenceEquals(watch.Socket, socket))
            {
                watch.Hidden = true;
            }
        }
    }

    /// <summary>
    /// 2038 after a 2052: a full 2002 — the one frame that puts the fish back where they are (docs §5.2). The bullets the client
    /// drops with it are refunded first: a fire sent after the 2002 is the client's own and stays.
    /// </summary>
    public void Show(BanCaDeskSocket socket)
    {
        BanCaSeat? player = null;
        lock (_lock)
        {
            if (!_watches.TryGetValue(socket.SessionId, out var watch) || !ReferenceEquals(watch.Socket, socket) || !watch.Hidden)
            {
                return;
            }

            _players.TryGetValue(socket.SessionId, out player);
        }

        player?.Resync();
        lock (_lock)
        {
            if (_watches.TryGetValue(socket.SessionId, out var watch) && ReferenceEquals(watch.Socket, socket) && watch.Hidden)
            {
                var hostNow = services.Time.GetUtcNow().ToUnixTimeMilliseconds();
                watch.Hidden = false;
                watch.ToldUntil = WorldAt(hostNow);
                socket.Send(Board(hostNow, socket.SessionId));
            }
        }
    }

    /// <summary>
    /// Whether a hit on <paramref name="fishId"/> now catches it, and what comes with the catch (docs/THIET-KE-BAN-CA.md §2.2,
    /// §9.1): the fish of this world, within its window, not caught nor dying — then a cryptographic draw at the room's return. A
    /// plain fish by <see cref="CatchOdds.Decide"/>; a special one by what the hit is worth in all (<see cref="CatchOdds.CatchesWorth"/>):
    /// the squid with its laser unless <paramref name="holdsLaser"/>, the bomb with a blast of the screen's plain fish within a budget
    /// drawn now, the king with its payout and its soldiers alive, a school's leader with its followers alive; Hải Thần's Trấn Hải Thần
    /// by <see cref="MiniBoss.Hit"/>; a lucky fish by its times (§2.8). The dragon and the frog by their own decisions.
    /// A catch makes its fish and everything it takes along dying for every other hit here until its batch says; a hit on the king
    /// that does not catch it grows its payout, told to the desk at once (2055: a label, no money).
    /// </summary>
    public BanCaDecision Decide(long fishId, long sessionId, long bet, long hostNow, bool holdsLaser)
    {
        lock (_lock)
        {
            var worldNow = WorldAt(hostNow);
            FollowVisitLocked(worldNow);
            FollowGodLocked(worldNow);

            // The levers (docs §11), only while public sign-up is closed: the admin's pop order for this player's next boss hit, then
            // the auto-lose dial over every hit that would pay — then the room's return, then the draw.
            var levers = services.LeversOn();
            var ordered = levers && _popOrder is { } order && PlayerOfLocked(sessionId) == order.PlayerId ? _popOrder : null;
            if (Boss == RoomBoss.Frog && BanCaGame.FrogLifeOf(fishId) is not null)
            {
                return levers && ordered is null && AutoLoseLocked() ? BanCaDecision.Missed(FishKinds.GoldenFrog) : DecideFrogLocked(fishId, sessionId, bet, worldNow, hostNow, ordered);
            }

            if (FindLocked(fishId, worldNow) is not { } sighting || !AliveLocked(fishId, sighting, worldNow) || !Version.HasKind(sighting.Kind))
            {
                return BanCaDecision.Missed(FindLocked(fishId, worldNow)?.Kind ?? 0);
            }

            var kind = Version.KindOf(sighting.Kind);

            // A god's order (step P4d): for this player's next hit on that god — the dragon's way, never turned by the auto-lose dial.
            (long OrderId, long PlayerId)? godOrdered = levers && kind.Kind is FishKinds.GoldenGod or FishKinds.SilverGod
                && _godOrders.TryGetValue(kind.Kind == FishKinds.GoldenGod ? BanCaPot.Golden : BanCaPot.Silver, out var godOrder)
                && PlayerOfLocked(sessionId) == godOrder.PlayerId
                    ? godOrder
                    : null;
            if (levers && !(ordered is not null && kind.Kind == FishKinds.Dragon) && godOrdered is null && AutoLoseLocked())
            {
                return BanCaDecision.Missed(kind.Kind);
            }

            BanCaDecision decision;
            switch (kind.Role)
            {
                case FishRole.Fixed or FishRole.Ranged:
                    // A lucky fish (docs §2.8): caught L times less often, paid L times its multiplier.
                    var outcome = CatchOdds.Decide(kind, sighting.Lucky, _rules.RtpBasisPoints, services.Draws);
                    decision = outcome.Caught ? new BanCaDecision(kind.Kind, outcome.Multiplier, [], 0) { Lucky = sighting.Lucky } : BanCaDecision.Missed(kind.Kind);
                    break;

                case FishRole.LaserSquid:
                    decision = CatchOdds.CatchesWorth(SpecialFish.SquidWorth(holdsLaser), _rules.RtpBasisPoints, services.Draws)
                        ? new BanCaDecision(kind.Kind, SpecialFish.SquidMultiplier, [], holdsLaser ? 0 : SpecialFish.LaserBudget)
                        : BanCaDecision.Missed(kind.Kind);
                    break;

                case FishRole.BombFish:
                    if (!CatchOdds.CatchesWorth(SpecialFish.BombWorth, _rules.RtpBasisPoints, services.Draws))
                    {
                        decision = BanCaDecision.Missed(kind.Kind);
                        break;
                    }

                    var budget = SpecialFish.DrawBombBudget(services.Draws);
                    var screen = SpecialFish.Shuffled([.. OnScreenLocked(worldNow).Where(fish => fish.FishId != fishId)], services.Draws);
                    decision = new BanCaDecision(kind.Kind, SpecialFish.BombMultiplier, SpecialFish.Spend(Version, budget, screen, services.Draws), 0);
                    break;

                case FishRole.KingFish:
                    var payout = _kingPayouts.GetValueOrDefault(fishId, SpecialFish.KingFirstPayout);
                    var soldiers = SoldiersLocked(fishId, worldNow);
                    if (CatchOdds.CatchesWorth(SpecialFish.KingWorth(Version, payout, soldiers.Count), _rules.RtpBasisPoints, services.Draws))
                    {
                        decision = new BanCaDecision(kind.Kind, payout, soldiers, 0);
                        break;
                    }

                    var grown = SpecialFish.KingPayoutAfter(payout, 1);
                    if (grown != payout)
                    {
                        _kingPayouts[fishId] = grown;
                        Tell(BanCaFrames.KingPayout(fishId, grown, SpecialFish.KingLevel(grown)));
                    }

                    decision = BanCaDecision.Missed(kind.Kind);
                    break;

                case FishRole.Boss when kind.Kind == FishKinds.Dragon:
                    decision = DecideDragonLocked(fishId, sessionId, bet, ordered);
                    break;

                case FishRole.Boss when kind.Kind is FishKinds.GoldenGod or FishKinds.SilverGod:
                    decision = DecideGodLocked(fishId, sessionId, bet, kind.Kind, godOrdered);
                    break;

                case FishRole.MiniBoss:
                    decision = DecideMiniBossLocked(fishId, sessionId, worldNow);
                    break;

                case FishRole.SchoolLeader:
                    var followers = FollowersLocked(fishId, worldNow);
                    decision = CatchOdds.CatchesWorth(SpecialFish.LeaderWorth(Version, kind.Kind, followers.Select(fish => fish.Kind)), _rules.RtpBasisPoints, services.Draws)
                        ? new BanCaDecision(kind.Kind, kind.Multiplier, followers, 0)
                        : BanCaDecision.Missed(kind.Kind);
                    break;

                default:
                    decision = BanCaDecision.Missed(kind.Kind);
                    break;
            }

            if (decision.Multiplier > 0)
            {
                _dying[fishId] = sessionId;
                foreach (var victim in decision.Along)
                {
                    _dying[victim.FishId] = sessionId;
                }
            }

            return decision;
        }
    }

    /// <summary>
    /// A hit on the dragon of the visit followed, not popped (docs §10.1): fewer than six balls of the visit (written or being
    /// written) — a ball by the bullet's level, the smallest number the session has not; six written — the pop's draw against the
    /// jackpot as last read here (none read yet: no pop, the brake closed).
    /// </summary>
    private BanCaDecision DecideDragonLocked(long fishId, long sessionId, long bet, (long OrderId, long PlayerId)? ordered)
    {
        var missed = BanCaDecision.Missed(FishKinds.Dragon);
        if (_visit is not { } visit || visit.FishId != fishId || _visitTold || _dragonPop is not null || _dragonPopWriting is not null)
        {
            return missed;
        }

        var held = _balls.GetValueOrDefault(sessionId);
        var writing = _ballsWriting.GetValueOrDefault(sessionId);
        if ((held?.Count ?? 0) + (writing?.Count ?? 0) < DragonBalls.ForJackpot - 1)
        {
            // The admin's order drops every ball: a sure drop, priced as one — the room's return of the bullet, not the rare
            // draw's (rtp / chance × bet would pay six forced balls more than the jackpot).
            var chance = ordered is null ? DragonBalls.ChanceOf(Math.Max(0, _rules.Bets.ToList().IndexOf(bet))) : DragonBalls.SureChanceBasisPoints;
            if (ordered is null && !DragonBalls.Drops(chance, services.Draws))
            {
                return missed;
            }

            var number = Enumerable.Range(1, DragonBalls.ForJackpot - 1).First(n => held?.ContainsKey(n) != true && writing?.Contains(n) != true);
            if (writing is null)
            {
                _ballsWriting[sessionId] = writing = [];
            }

            writing.Add(number);
            return missed with { Award = new BanCaAward(BanCaAwardKind.Ball, number, chance, _rules.RtpBasisPoints, null) };
        }

        if (held?.Count != DragonBalls.ForJackpot - 1 || writing is { Count: > 0 }
            || services.JackpotOf(row.GameId, RoomKind.Dragon) is not { } jackpot || jackpot <= 0
            || (ordered is null && !BossJackpots.Pops(bet, jackpot, _rules.RtpBasisPoints, services.Draws)))
        {
            return missed;
        }

        _dragonPopWriting = sessionId;
        return missed with { Pop = new BanCaPopAsk((short)RoomKind.Dragon, BanCaPopCause.DragonBall, null) { OrderId = ordered?.OrderId } };
    }

    /// <summary>
    /// A hit on the god of the visit followed, not over, no pop of it being written (docs/THIET-KE-BAN-CA.md §2.9): the golden god's
    /// (<see cref="GoldenGod.Hit"/>) an item — paid by the house, the jackpot as it was — or its jackpot; the silver god's
    /// (<see cref="SilverGod.Hit"/>) its jackpot. The pop's draw is against the jackpot as last read here: none read yet, no pop (the brake
    /// closed) — the golden god's items still drop, the silver god's hit misses without a draw. A god is never caught. The admin's order
    /// for the hitter (step P4d) pops the god's jackpot at once, against a jackpot read, without a draw.
    /// </summary>
    private BanCaDecision DecideGodLocked(long fishId, long sessionId, long bet, int kind, (long OrderId, long PlayerId)? ordered)
    {
        var missed = BanCaDecision.Missed(kind);
        if (_god is not { } god || god.FishId != fishId || _godOver || _godPopWriting is not null)
        {
            return missed;
        }

        var cause = god.Golden ? BanCaPopCause.GoldenGod : BanCaPopCause.SilverGod;
        long? jackpot = services.GodJackpotOf(row.GameId, god.Golden ? BanCaPot.Golden : BanCaPot.Silver) is { } read && read > 0 ? read : null;
        if (ordered is { } order && jackpot is not null)
        {
            // The admin's order (step P4d): this hit pops the god's jackpot, no draw, no item; the store takes the order under its lock.
            _godPopWriting = sessionId;
            return missed with { Pop = new BanCaPopAsk((short)row.Room, cause, null) { OrderId = order.OrderId } };
        }

        GodHit hit;
        if (god.Golden)
        {
            hit = GoldenGod.Hit(bet, jackpot ?? long.MaxValue, _rules.RtpBasisPoints, services.Draws);
        }
        else if (jackpot is { } silver)
        {
            hit = SilverGod.Hit(bet, silver, _rules.RtpBasisPoints, services.Draws);
        }
        else
        {
            return missed;
        }

        switch (hit.Kind)
        {
            case GodHitKind.Item:
                return missed with { Award = new BanCaAward(BanCaAwardKind.GodItem, hit.ItemId, null, null, hit.Multiplier) };

            case GodHitKind.Jackpot when jackpot is not null:
                _godPopWriting = sessionId;
                return missed with { Pop = new BanCaPopAsk((short)row.Room, cause, null) };

            default:
                return missed;
        }
    }

    /// <summary>
    /// A hit on Trấn Hải Thần (docs/THIET-KE-BAN-CA.md §2.8, <see cref="MiniBoss.Hit"/>) at the pieces broken this desk holds: a fin;
    /// its next piece — the desk's boss a piece further at once, the database arbitrating two seats (the piece names the pieces it was
    /// decided at); or its gem, worth 150 and its guards still alive, which catches it with them.
    /// </summary>
    private BanCaDecision DecideMiniBossLocked(long fishId, long sessionId, long worldNow)
    {
        var missed = BanCaDecision.Missed(MiniBoss.Kind);
        var broken = _bossStages.GetValueOrDefault(fishId);
        if (broken > MiniBoss.BreakOrder.Count)
        {
            return missed;
        }

        var guards = GuardsLocked(fishId, worldNow);
        var hit = MiniBoss.Hit(broken, MiniBoss.GemWorth(Version, guards.Select(guard => guard.Kind)), _rules.RtpBasisPoints, services.Draws);
        switch (hit.Item)
        {
            case MiniBossItem.None:
                return missed;

            case MiniBossItem.Fin:
                return missed with { Award = new BanCaAward(BanCaAwardKind.BossItem, (int)MiniBossItem.Fin, null, null, hit.Multiplier) };

            case MiniBossItem.Gem:
                return new BanCaDecision(MiniBoss.Kind, hit.Multiplier, guards, 0);

            default:
                _bossStages[fishId] = broken + 1;
                _bossWriting[sessionId] = _bossWriting.GetValueOrDefault(sessionId) + 1;
                _bossMoves++;
                return missed with { Award = new BanCaAward(BanCaAwardKind.BossItem, (int)hit.Item, null, null, hit.Multiplier) { FromStage = broken } };
        }
    }

    /// <summary>Trấn Hải Thần's guards still alive: the fish of its parade of the guards' kinds (parade 0: its slots 1–4).</summary>
    private List<Victim> GuardsLocked(long bossId, long worldNow)
    {
        var guards = new List<Victim>();
        if (_world.Phase(FishSchedule.PhaseOf(bossId)).Parade is not { } parade)
        {
            return guards;
        }

        foreach (var slot in parade.Slots)
        {
            if (MiniBoss.GuardKinds.Contains(slot.Kind) && _world.Find(slot.FishId) is { } sighting && AliveLocked(slot.FishId, sighting, worldNow))
            {
                guards.Add(new Victim(slot.FishId, slot.Kind, Version.KindOf(slot.Kind).Multiplier));
            }
        }

        return guards;
    }

    /// <summary>The frog's entrance (stt 0 within 4 s of its BuildTick: GoldenFrog1993.ts:142-213): it cannot be hit before it ends.</summary>
    public const long FrogEntranceMs = 4_000;

    /// <summary>
    /// A hit on the golden frog of its life, armoured or bare, not popped (docs §10.1, <see cref="GoldenFrog.Hit"/>): a coin, the next
    /// stage — the first one's roar taking the screen's plain fish within its ×60 — or the jackpot, against the jackpot as last read
    /// here (none read: no pop, the brake closed). A stage or a pop steps the desk's frog at once; the database arbitrates two seats.
    /// </summary>
    private BanCaDecision DecideFrogLocked(long fishId, long sessionId, long bet, long worldNow, long hostNow, (long OrderId, long PlayerId)? ordered)
    {
        var missed = BanCaDecision.Missed(FishKinds.GoldenFrog);
        FollowFrogLocked(hostNow);
        if (fishId != BanCaGame.FrogFishId(_frogLife) || _frogStage >= 4 || hostNow < _frogBornAt + FrogEntranceMs)
        {
            return missed;
        }

        if (ordered is { } order && services.JackpotOf(row.GameId, row.Room) is > 0)
        {
            // The admin's order: this hit pops the jackpot, from the stage the frog stands at.
            var popping = new BanCaPopAsk((short)row.Room, BanCaPopCause.FrogCritical, _frogStage) { OrderId = order.OrderId };
            _frogStage = 4;
            FrogSteppedLocked(sessionId);
            return missed with { Pop = popping };
        }

        var jackpot = services.JackpotOf(row.GameId, row.Room) is { } read && read > 0 ? read : long.MaxValue;
        var hit = GoldenFrog.Hit((FrogStage)_frogStage, bet, jackpot, _rules.RtpBasisPoints, services.Draws);
        switch (hit.Kind)
        {
            case FrogHitKind.Coin:
                return missed with { Award = new BanCaAward(BanCaAwardKind.Coin, 1, null, null, hit.Multiplier) };

            case FrogHitKind.Stage:
                var award = new BanCaAward(BanCaAwardKind.FrogStage, _frogStage + 1, null, null, hit.Multiplier) { FromStage = _frogStage };
                _frogStage++;
                FrogSteppedLocked(sessionId);
                if (award.Ordinal != 1)
                {
                    return missed with { Award = award };
                }

                var screen = SpecialFish.Shuffled([.. OnScreenLocked(worldNow)], services.Draws);
                var roar = SpecialFish.Spend(Version, GoldenFrog.WorthOf(FrogStage.LeftArmorGone), screen, services.Draws);
                foreach (var victim in roar)
                {
                    _dying[victim.FishId] = sessionId;
                }

                return missed with { Award = award, Along = roar };

            case FrogHitKind.Jackpot when jackpot != long.MaxValue:
                var pop = new BanCaPopAsk((short)row.Room, hit.Critical ? BanCaPopCause.FrogCritical : BanCaPopCause.FrogStage, _frogStage);
                _frogStage = 4;
                FrogSteppedLocked(sessionId);
                return missed with { Pop = pop };

            default:
                return missed;
        }
    }

    /// <summary>A step of the frog this host decided: marked until the batch carrying it is written or does not stand.</summary>
    private void FrogSteppedLocked(long sessionId)
    {
        _frogWriting[sessionId] = _frogWriting.GetValueOrDefault(sessionId) + 1;
        _frogMoves++;
    }

    /// <summary>A popped frog whose time is up comes back, its next life: told to every seat here (2006, its entrance).</summary>
    private void FollowFrogLocked(long hostNow)
    {
        if (Boss != RoomBoss.Frog || _frogStage != 4 || !_frogPopTold || hostNow < _frogBackAt)
        {
            return;
        }

        _frogLife++;
        _frogStage = 0;
        _frogBornAt = _frogBackAt;
        _frogTold.Clear();
        _frogPopTold = false;
        _frogShown = 0;
        Tell(BanCaFrames.CreateFish([FrogShownLocked()]));
    }

    /// <summary>The frog as the wire shows it: no path, its client state (our stages 0–3 are its 0, 2, 4, 7).</summary>
    private BanCaFishShown FrogShownLocked() =>
        new(BanCaGame.FrogFishId(_frogLife), FishKinds.GoldenFrog, _frogBornAt, []) { FrogState = ClientStateOf(_frogStage) };

    private static int ClientStateOf(int stage) => stage switch
    {
        1 => 2,
        2 => 4,
        3 => 7,
        _ => 0,
    };

    /// <summary>
    /// The frog's rows — read from the database (any host's) or written by a seat here: its row corrects the desk's frog (a newer life,
    /// a stage); each award of its life not told yet is told (2042), the stages in order through the client's states; its pop ends
    /// the life (2043) and sets when the next one comes.
    /// </summary>
    private void MergeFrogLocked(long frogFishId, BanCaFrogRow? frog, IEnumerable<BanCaFrogAward> awards, BanCaFrogPop? pop, long hostNow, bool settled = false)
    {
        if (frog is { } row && row.Life > _frogLife)
        {
            // A life this host did not see begin (it came back while nobody was here): its BuildTick long gone.
            _frogLife = row.Life;
            _frogStage = Math.Min(row.Stage, 3);
            _frogBornAt = hostNow - FrogEntranceMs;
            _frogTold.Clear();
            _frogPopTold = false;
            _frogShown = ClientStateOf(_frogStage);
        }

        if (frogFishId != BanCaGame.FrogFishId(_frogLife) || _frogPopTold)
        {
            return;
        }

        // A newer stage is taken from any read; a lower one only from a settled read (none of this host's steps being written before
        // or after it): a step decided here that did not stand is undone — the frog alive again at the stage the database holds.
        if (frog is { Stage: < 4 } known && known.Life == _frogLife && (known.Stage > _frogStage || (settled && known.Stage < _frogStage)))
        {
            _frogStage = known.Stage;
        }

        var seatOf = _seats.Values.ToDictionary(seat => seat.SessionId, seat => seat.Seat);
        foreach (var award in awards.OrderBy(award => award.Kind == BanCaAwardKind.FrogStage ? award.Ordinal : 0))
        {
            if (!_frogTold.Add((award.SessionId, award.BulletId)))
            {
                continue;
            }

            short seat = seatOf.TryGetValue(award.SessionId, out var found) ? found : (short)-1;
            if (award.Kind == BanCaAwardKind.Coin)
            {
                Tell(BanCaFrames.FrogAward(seat, _frogShown, 1, award.Won, award.Bet, null));
                continue;
            }

            _frogStage = Math.Max(_frogStage, award.Ordinal);
            switch (award.Ordinal)
            {
                case 1:
                    // The left armour cracks, then breaks: the roar, its fish dead and paid (lf only on this step, its seat a real one).
                    var roarer = seat >= 0 ? seat : seatOf.Values.DefaultIfEmpty((short)-1).Min();
                    TellFrogStepLocked(seat, 1, 0, 0, award.Bet, null);
                    if (roarer >= 0)
                    {
                        TellFrogStepLocked(roarer, 2, 0, seat >= 0 ? award.Roared.Sum(fish => fish.Won) : 0, award.Bet, seat >= 0 ? award.Roared : []);
                    }

                    break;
                case 2:
                    TellFrogStepLocked(seat, 3, 0, 0, award.Bet, null);
                    TellFrogStepLocked(seat, 4, 2, award.Won, award.Bet, null);
                    break;
                default:
                    TellFrogStepLocked(seat, 5, 0, 0, award.Bet, null);
                    TellFrogStepLocked(seat, 6, 3, award.Won, award.Bet, null);
                    TellFrogStepLocked(seat, 7, 0, 0, award.Bet, null);
                    break;
            }
        }

        if (pop is not null)
        {
            _frogPopTold = true;
            _frogStage = 4;
            _frogBackAt = (frog?.RearmsAt?.ToUnixTimeMilliseconds()) ?? hostNow + GoldenFrog.ReArmsAfterMs;
            if (seatOf.TryGetValue(pop.SessionId, out var winner))
            {
                var gun = pop.Gun;
                Tell(BanCaFrames.FrogPopped(winner, pop.Amount, Math.Max(1, gun?.Bullets - gun?.Fired ?? FrogCannon.Bullets), gun?.Bet ?? _rules.LeastBet, (gun?.ExpiresAt ?? services.Time.GetUtcNow().AddMilliseconds(FrogCannon.LastsMs)).ToUnixTimeMilliseconds()));
            }
            else
            {
                // Its winner left: the frog just goes.
                Tell(BanCaFrames.FrogGone());
            }
        }
    }

    /// <summary>One step of the client's frog — told only forward: a state it was told already is not told again.</summary>
    private void TellFrogStepLocked(short seat, int state, int item, long won, long bet, IReadOnlyList<(long FishId, long Won)>? roared)
    {
        if (state <= _frogShown)
        {
            return;
        }

        _frogShown = state;
        Tell(BanCaFrames.FrogAward(seat, state, item, won, bet, roared));
    }

    /// <summary>A free bullet's hit (docs §10.1): a plain fish alive, caught at the room's return, paid times the gun's multiplier drawn now.</summary>
    public BanCaDecision DecideCannon(long fishId, long sessionId, long hostNow)
    {
        lock (_lock)
        {
            var worldNow = WorldAt(hostNow);
            if (FindLocked(fishId, worldNow) is not { } sighting || !AliveLocked(fishId, sighting, worldNow) || !SpecialFish.Blastable(Version, sighting.Kind))
            {
                return BanCaDecision.Missed(FindLocked(fishId, worldNow)?.Kind ?? 0);
            }

            if (services.LeversOn() && AutoLoseLocked())
            {
                return BanCaDecision.Missed(sighting.Kind);
            }

            var outcome = CatchOdds.Decide(Version.KindOf(sighting.Kind), _rules.RtpBasisPoints, services.Draws);
            if (!outcome.Caught)
            {
                return BanCaDecision.Missed(sighting.Kind);
            }

            _dying[fishId] = sessionId;
            return new BanCaDecision(sighting.Kind, outcome.Multiplier, [], 0) { Boost = FrogCannon.DrawMultiplier(services.Draws) };
        }
    }

    /// <summary>The dragon visit a moment of the world belongs to: the phase's, from its warning on — a new one starts afresh; one whose end is not told yet is kept.</summary>
    private DragonVisit? FollowVisitLocked(long worldNow)
    {
        if (Boss != RoomBoss.Dragon)
        {
            return null;
        }

        var visit = _world.PhaseAt(Math.Max(worldNow, 0)).Dragon;
        if (visit is null || worldNow < visit.WarnAtMs || visit.FishId == _visit?.FishId || (_visit is not null && !_visitTold))
        {
            return _visit;
        }

        _visit = visit;
        _balls.Clear();
        _ballsWriting.Clear();
        _dragonPop = null;
        _dragonPopWriting = null;
        _visitTold = false;
        _visitReadFrom = long.MinValue;
        return _visit;
    }

    /// <summary>
    /// Balls and a pop of the visit — read from the database (any host's) or written by a seat here: merged by number, so a row
    /// seen twice counts once. New balls are told (2042) while the dragon swims; a pop ends the visit (2043, the jackpot's winner).
    /// </summary>
    private void MergeDragonLocked(long fishId, IEnumerable<(long SessionId, int Ordinal, long Won)> balls, (long SessionId, long Amount)? pop, long worldNow)
    {
        if (_visit is not { } visit || visit.FishId != fishId || _visitTold)
        {
            return;
        }

        var grown = new HashSet<long>();
        foreach (var (sessionId, ordinal, won) in balls)
        {
            if (!_balls.TryGetValue(sessionId, out var held))
            {
                _balls[sessionId] = held = [];
            }

            if (held.TryAdd(ordinal, won))
            {
                grown.Add(sessionId);
            }
        }

        if (pop is { } popped)
        {
            _dragonPop = popped;
            TellDragonEndLocked();
            return;
        }

        if (grown.Count > 0 && worldNow < visit.EndMs)
        {
            var told = _seats.Values.Where(seat => grown.Contains(seat.SessionId)).Select(seat => (seat.Seat, _balls[seat.SessionId].Count)).ToList();
            if (told.Count > 0)
            {
                Tell(BanCaFrames.DragonBalls(told));
            }
        }
    }

    /// <summary>
    /// The visit's end, once (2043): the dragon is gone for every hit and every 2002 here; the seats the client has, with what their
    /// balls paid, the winner's the jackpot. A winner who left no longer has a seat: the dragon just leaves.
    /// </summary>
    private void TellDragonEndLocked()
    {
        var visit = _visit!;
        _visitTold = true;
        _killed.Add(visit.FishId);
        var seatOf = _seats.Values.ToDictionary(seat => seat.SessionId, seat => seat.Seat);
        short? winner = _dragonPop is { } pop && seatOf.TryGetValue(pop.SessionId, out var won) ? won : null;
        var result = new List<(short Seat, long Won, int Balls)>();
        foreach (var (sessionId, seat) in seatOf.OrderBy(pair => pair.Value))
        {
            var held = _balls.GetValueOrDefault(sessionId);
            if (seat == winner)
            {
                result.Add((seat, _dragonPop!.Value.Amount, held?.Count ?? 0));
            }
            else if (held is { Count: > 0 })
            {
                result.Add((seat, held.Values.Sum(), held.Count));
            }
        }

        Tell(BanCaFrames.DragonEnd(winner, result));
    }

    /// <summary>The god visit a moment of the world belongs to: the phase's, from its warning on — a new one starts afresh.</summary>
    private GodVisit? FollowGodLocked(long worldNow)
    {
        if (Boss != RoomBoss.Gods)
        {
            return null;
        }

        var god = _world.PhaseAt(Math.Max(worldNow, 0)).God;
        if (god is null || worldNow < god.WarnAtMs || god.FishId == _god?.FishId)
        {
            return _god;
        }

        _god = god;
        _godItemsTold.Clear();
        _godPopWriting = null;
        _godOver = false;
        return _god;
    }

    /// <summary>
    /// Items and a pop of the god visit — read from the database (any host's) or written by a seat here, a row seen twice told once:
    /// the golden god's new items to seats the client has, while it swims (2042, never the silver god's: <see cref="IBanCaWire.GodItems"/>);
    /// a pop ends the visit — 2043 to its winner's seat; a winner who left no longer has one, and a 2043 without its seat breaks the client
    /// (GoldenGod1999.js:188-259): the god just vanishes (2057). Never <c>w: false</c>.
    /// </summary>
    private void MergeGodLocked(long fishId, IEnumerable<(long SessionId, long BulletId, int ItemId, long Won)> items, (long SessionId, long Amount)? pop, long worldNow)
    {
        if (_god is not { } god || god.FishId != fishId || _godOver)
        {
            return;
        }

        var seatOf = _seats.Values.ToDictionary(seat => seat.SessionId, seat => seat.Seat);
        var told = new List<(int ItemId, short Seat, long Won)>();
        foreach (var (sessionId, bulletId, itemId, won) in items)
        {
            if (_godItemsTold.Add((sessionId, bulletId)) && worldNow < god.EndMs && seatOf.TryGetValue(sessionId, out var seat))
            {
                told.Add((itemId, seat, won));
            }
        }

        if (told.Count > 0 && services.Wire.GodItems(god, told) is { } dropped)
        {
            Tell(dropped);
        }

        if (pop is { } popped)
        {
            _godOver = true;
            _killed.Add(god.FishId);
            var end = seatOf.TryGetValue(popped.SessionId, out var winner) ? services.Wire.GodPopped(winner, popped.Amount) : services.Wire.GodGone();
            if (end is not null)
            {
                Tell(end);
            }
        }
    }

    /// <summary>
    /// The pops the host read (<see cref="BanCaJackpots"/>), any host's: a golden god's pop at another desk of the room, after this desk's
    /// golden god came, vanishes it here (2057, once) — its jackpot is the room's, popped; every hit on it from now misses (HĐ-B §5).
    /// </summary>
    public void GodsPoppedElsewhere(IReadOnlyList<BanCaPopNotice> pops)
    {
        ArgumentNullException.ThrowIfNull(pops);
        lock (_lock)
        {
            var hostNow = services.Time.GetUtcNow().ToUnixTimeMilliseconds();
            var worldNow = WorldAt(hostNow);
            if (FollowGodLocked(worldNow) is not { Golden: true } god || _godOver || worldNow < god.AtMs || worldNow > god.UntilMs
                || !pops.Any(pop => pop.Cause == BanCaPopCause.GoldenGod && pop.DeskId != row.Id && pop.At.ToUnixTimeMilliseconds() >= _worldStart + god.AtMs))
            {
                return;
            }

            _godOver = true;
            _killed.Add(god.FishId);
            if (services.Wire.GodGone() is { } gone)
            {
                Tell(gone);
            }
        }
    }

    /// <summary>A read of the god's rows begins: the visit it is about — come, not over —, or null: none to read.</summary>
    internal GodVisit? GodReadStarts(long worldNow)
    {
        lock (_lock)
        {
            return FollowGodLocked(worldNow) is { } god && !_godOver && worldNow >= god.AtMs ? god : null;
        }
    }

    /// <summary>
    /// The god's rows read at <paramref name="worldNow"/> (any host's): merged — its items, its pop. A read from its end and the margin
    /// on that found no pop: it swam out, every hit on it read — over, and nothing told; the client's god dies at its path's end
    /// (GoldenGod1999.js:121-133; SilverGod1999.js:15-20), and a <c>w: false</c> while a winner's popup is open breaks it.
    /// </summary>
    internal void GodRead(GodVisit god, BanCaGodRows rows, long worldNow)
    {
        ArgumentNullException.ThrowIfNull(god);
        ArgumentNullException.ThrowIfNull(rows);
        lock (_lock)
        {
            MergeGodLocked(god.FishId, rows.Items, rows.Pop, worldNow);
            if (god.FishId == _god?.FishId && !_godOver && worldNow >= god.EndMs + DragonEndMarginMs)
            {
                _godOver = true;
            }
        }
    }

    /// <summary>The gods' jackpots as last read here, by pot: those read.</summary>
    private Dictionary<BanCaPot, long> GodJackpotsRead()
    {
        var gods = new Dictionary<BanCaPot, long>();
        foreach (var pot in new[] { BanCaPot.Golden, BanCaPot.Silver })
        {
            if (services.GodJackpotOf(row.GameId, pot) is { } amount)
            {
                gods[pot] = amount;
            }
        }

        return gods;
    }

    /// <summary>The batch of a seat here written: the dragon's balls and pop it wrote are the visit's; the numbers it was writing are free again.</summary>
    public void BossesWritten(long sessionId, BanCaBatch batch, BanCaWritten written)
    {
        ArgumentNullException.ThrowIfNull(batch);
        ArgumentNullException.ThrowIfNull(written);
        lock (_lock)
        {
            BossesReleasedLocked(sessionId, batch);
            if (written.Pops.Count > 0 && batch.Hits.Any(hit => hit.Pop?.OrderId == _popOrder?.OrderId))
            {
                _popOrder = null;
            }

            if (written.Pops.Count > 0 && batch.Hits.Select(hit => hit.Pop?.OrderId).OfType<long>().ToHashSet() is { Count: > 0 } taken
                && _godOrders.Values.Any(order => taken.Contains(order.OrderId)))
            {
                // A god's order taken by this batch's pop: not again before the next read says what is pending.
                _godOrders = _godOrders.Where(order => !taken.Contains(order.Value.OrderId)).ToDictionary();
            }

            if (Boss == RoomBoss.Frog)
            {
                var hostNow = services.Time.GetUtcNow().ToUnixTimeMilliseconds();
                var frog = BanCaGame.FrogFishId(_frogLife);
                var roared = written.Along.Where(victim => victim.CauseFishId == frog).Select(victim => (victim.FishId, victim.Won)).ToList();
                var pop = written.Pops.FirstOrDefault(popped => popped.Cause != BanCaPopCause.DragonBall && popped.BossFishId == frog);
                MergeFrogLocked(
                    frog,
                    null,
                    written.Awards.Where(award => award.BossFishId == frog)
                        .Select(award => new BanCaFrogAward(sessionId, award.BulletId, award.Award.Kind, award.Award.Ordinal, award.Bet, award.Won,
                            award.Award is { Kind: BanCaAwardKind.FrogStage, Ordinal: 1 } ? roared : [])),
                    pop is null ? null : new BanCaFrogPop(sessionId, pop.Amount, pop.Cannon ?? written.Cannon),
                    hostNow);
            }

            // Trấn Hải Thần: the pieces the batch broke, its catch.
            foreach (var award in written.Awards)
            {
                if (award.Award is { Kind: BanCaAwardKind.BossItem, FromStage: int from })
                {
                    _bossStages[award.BossFishId] = Math.Max(_bossStages.GetValueOrDefault(award.BossFishId), from + 1);
                    _bossWritten[award.BossFishId] = Math.Max(_bossWritten.GetValueOrDefault(award.BossFishId), from + 1);
                }
            }

            foreach (var @catch in written.Caught.Where(@catch => @catch.FishKind == MiniBoss.Kind))
            {
                _bossStages[@catch.FishId] = MiniBoss.BreakOrder.Count + 1;
            }

            if (_visit is { } visit)
            {
                var worldNow = WorldAt(services.Time.GetUtcNow().ToUnixTimeMilliseconds());
                var pop = written.Pops.FirstOrDefault(popped => popped.Cause == BanCaPopCause.DragonBall && popped.BossFishId == visit.FishId);
                MergeDragonLocked(
                    visit.FishId,
                    written.Awards.Where(award => award.Award.Kind == BanCaAwardKind.Ball && award.BossFishId == visit.FishId).Select(award => (sessionId, award.Award.Ordinal, award.Won)),
                    pop is null ? null : (sessionId, pop.Amount),
                    worldNow);
            }

            // The gods: the golden god's items the batch wrote, a god's pop.
            if (_god is { } god)
            {
                var worldNow = WorldAt(services.Time.GetUtcNow().ToUnixTimeMilliseconds());
                var pop = written.Pops.FirstOrDefault(popped => popped.Cause is BanCaPopCause.GoldenGod or BanCaPopCause.SilverGod && popped.BossFishId == god.FishId);
                MergeGodLocked(
                    god.FishId,
                    written.Awards.Where(award => award.Award.Kind == BanCaAwardKind.GodItem && award.BossFishId == god.FishId)
                        .Select(award => (sessionId, award.BulletId, award.Award.Ordinal, award.Won)),
                    pop is null ? null : (sessionId, pop.Amount),
                    worldNow);
            }
        }
    }

    /// <summary>A batch of a seat here that did not stand: the balls it was writing are free numbers again.</summary>
    public void BossesReleased(long sessionId, BanCaBatch batch)
    {
        ArgumentNullException.ThrowIfNull(batch);
        lock (_lock)
        {
            BossesReleasedLocked(sessionId, batch);
        }
    }

    private void BossesReleasedLocked(long sessionId, BanCaBatch batch)
    {
        var frogSteps = batch.Hits.Count(hit => hit.Award is { Kind: BanCaAwardKind.FrogStage } || hit.Pop is { Cause: BanCaPopCause.FrogStage or BanCaPopCause.FrogCritical });
        if (frogSteps > 0 && _frogWriting.TryGetValue(sessionId, out var writingSteps))
        {
            if (writingSteps <= frogSteps)
            {
                _frogWriting.Remove(sessionId);
            }
            else
            {
                _frogWriting[sessionId] = writingSteps - frogSteps;
            }

            _frogMoves++;
        }

        var bossSteps = batch.Hits.Count(hit => hit.Award is { Kind: BanCaAwardKind.BossItem, FromStage: not null });
        if (bossSteps > 0 && _bossWriting.TryGetValue(sessionId, out var writingPieces))
        {
            if (writingPieces <= bossSteps)
            {
                _bossWriting.Remove(sessionId);
            }
            else
            {
                _bossWriting[sessionId] = writingPieces - bossSteps;
            }

            _bossMoves++;
        }

        if (_dragonPopWriting == sessionId && batch.Hits.Any(hit => hit.Pop is { Cause: BanCaPopCause.DragonBall }))
        {
            _dragonPopWriting = null;
        }

        if (_godPopWriting == sessionId && batch.Hits.Any(hit => hit.Pop is { Cause: BanCaPopCause.GoldenGod or BanCaPopCause.SilverGod }))
        {
            _godPopWriting = null;
        }

        if (_ballsWriting.TryGetValue(sessionId, out var writing))
        {
            foreach (var hit in batch.Hits)
            {
                if (hit.Award is { Kind: BanCaAwardKind.Ball } ball)
                {
                    writing.Remove(ball.Ordinal);
                }
            }
        }
    }

    /// <summary>
    /// A laser's beam (2014 up, docs §9.1): of the fish its client named, in its order, the ones of this world alive and plain, spent
    /// against <paramref name="budget"/> — a ranged one's pay drawn now, a lucky one's whole pay or none (docs §2.8). They are dying for
    /// every other hit here until the batch says.
    /// </summary>
    public IReadOnlyList<Victim> Beam(IReadOnlyList<long> fishIds, int budget, long sessionId, long hostNow)
    {
        ArgumentNullException.ThrowIfNull(fishIds);
        lock (_lock)
        {
            var worldNow = WorldAt(hostNow);
            var candidates = new List<(long FishId, int Kind, int Lucky)>();
            foreach (var fishId in fishIds.Distinct())
            {
                if (FindLocked(fishId, worldNow) is { } sighting && AliveLocked(fishId, sighting, worldNow) && SpecialFish.Blastable(Version, sighting.Kind))
                {
                    candidates.Add((fishId, sighting.Kind, sighting.Lucky));
                }
            }

            var victims = SpecialFish.Spend(Version, budget, candidates, services.Draws);
            foreach (var victim in victims)
            {
                _dying[victim.FishId] = sessionId;
            }

            return victims;
        }
    }

    /// <summary>A fish a client named: of this world, in a phase no later than the next one — never a far id (the schedule would draw every phase up to it).</summary>
    private FishSighting? FindLocked(long fishId, long worldNow) => _world.FindUpTo(fishId, _world.PhaseAt(Math.Max(worldNow, 0)).Index + 1);

    /// <summary>The levers as the database says now (docs §11): the room's rules, the auto-lose dial, the room's pending pop order.</summary>
    public void UseLevers(BanCaLevers levers)
    {
        ArgumentNullException.ThrowIfNull(levers);
        lock (_lock)
        {
            Volatile.Write(ref _rules, levers.Rules);
            _autoLose = Math.Clamp(levers.AutoLosePercent, 0, 100);
            _popOrder = levers.PopOrder;
            _godOrders = levers.GodOrders;
        }
    }

    /// <summary>The levers forgotten (their read failed): nothing forced until a read comes back; the room's rules stay as last read.</summary>
    public void ForgetLevers()
    {
        lock (_lock)
        {
            _autoLose = 0;
            _popOrder = null;
            _godOrders = NoGodOrders;
        }
    }

    /// <summary>A read of the frog's rows begins: the frog it is about, and the count of this host's steps it starts from.</summary>
    internal (long FrogFishId, long Moves) FrogReadStarts(long hostNow)
    {
        lock (_lock)
        {
            FollowFrogLocked(hostNow);
            return (BanCaGame.FrogFishId(_frogLife), _frogWriting.Count == 0 ? _frogMoves : -1);
        }
    }

    /// <summary>The frog's rows read: merged, the truth when none of this host's steps was being written before or after the read.</summary>
    internal void FrogRead((long FrogFishId, long Moves) reading, BanCaFrogRows rows, long hostNow)
    {
        ArgumentNullException.ThrowIfNull(rows);
        lock (_lock)
        {
            var settled = reading.Moves >= 0 && reading.Moves == _frogMoves && _frogWriting.Count == 0;
            MergeFrogLocked(reading.FrogFishId, rows.Frog, rows.Awards, rows.Pop, hostNow, settled);
        }
    }

    /// <summary>
    /// A read of Trấn Hải Thần's row begins, while one marches in the parade now (Hải Thần's parade 0) and is not caught here: its fish
    /// id, and the count of this host's moves it starts from (−1: one of them is being written). Null: no boss to read.
    /// </summary>
    internal (long BossFishId, long Moves)? MiniBossReadStarts(long worldNow)
    {
        lock (_lock)
        {
            if (!Version.HasKind(MiniBoss.Kind) || _world.PhaseAt(Math.Max(worldNow, 0)).Parade is not { } parade
                || parade.Slots.FirstOrDefault(slot => slot.Kind == MiniBoss.Kind) is not { } boss || _killed.Contains(boss.FishId))
            {
                return null;
            }

            return (boss.FishId, _bossWriting.Count == 0 ? _bossMoves : -1);
        }
    }

    /// <summary>
    /// Trấn Hải Thần's row read (<paramref name="stage"/>: null, nothing of it written): more pieces broken are taken from any read; fewer
    /// only when none of this host's was being written before or after it — a piece decided here that did not stand is whole again.
    /// </summary>
    internal void MiniBossRead((long BossFishId, long Moves) reading, int? stage)
    {
        lock (_lock)
        {
            var settled = reading.Moves >= 0 && reading.Moves == _bossMoves && _bossWriting.Count == 0;
            var held = _bossStages.GetValueOrDefault(reading.BossFishId);
            var read = stage ?? 0;
            _bossWritten[reading.BossFishId] = Math.Max(_bossWritten.GetValueOrDefault(reading.BossFishId), read);
            if (read > held || (settled && read < held))
            {
                _bossStages[reading.BossFishId] = read;
            }
        }
    }

    /// <summary>The pieces of Trấn Hải Thần <paramref name="bossFishId"/> broken as this desk holds them now (tests).</summary>
    internal int MiniBossStageHeld(long bossFishId)
    {
        lock (_lock)
        {
            return _bossStages.GetValueOrDefault(bossFishId);
        }
    }

    /// <summary>The seats as a read of the database says (tests; the desk's own turns read them).</summary>
    internal void SeatsRead(IReadOnlyList<BanCaSeatRow> seats, long hostNow)
    {
        lock (_lock)
        {
            _ = Apply(seats, [], hostNow);
        }
    }

    /// <summary>The frog's stage as this desk holds it now (tests).</summary>
    internal int FrogStageHeld
    {
        get
        {
            lock (_lock)
            {
                return _frogStage;
            }
        }
    }

    /// <summary>The auto-lose dial's draw (a cryptographic one): this hit pays nothing.</summary>
    private bool AutoLoseLocked() => _autoLose > 0 && services.Draws.NextBelow(100) < _autoLose;

    /// <summary>The player a session here belongs to, as the seats read say.</summary>
    private long? PlayerOfLocked(long sessionId) => _seats.Values.FirstOrDefault(seat => seat.SessionId == sessionId)?.PlayerId;

    /// <summary>The king's payout as this desk has it now (2006, 2002): its first until a hit grows it.</summary>
    private int KingPayoutLocked(long fishId) => _kingPayouts.GetValueOrDefault(fishId, SpecialFish.KingFirstPayout);

    private bool AliveLocked(long fishId, FishSighting sighting, long worldNow) =>
        !_killed.Contains(fishId) && !_dying.ContainsKey(fishId) && worldNow >= sighting.FromMs && worldNow <= sighting.UntilMs;

    /// <summary>
    /// The plain fish a bomb's blast reaches (docs §9.1: "toàn bộ cá trên màn hình"): in a normal phase the fish whose path puts
    /// them on the widest screen now, in a parade every fish of it once it shows — alive, never a special fish, never a lucky one (§2.8).
    /// </summary>
    private List<(long FishId, int Kind)> OnScreenLocked(long worldNow)
    {
        var phase = _world.PhaseAt(Math.Max(worldNow, 0));
        var screen = new List<(long FishId, int Kind)>();
        if (phase.Parade is { } parade)
        {
            screen.AddRange(parade.Slots
                .Where(slot => SpecialFish.Blastable(Version, slot.Kind) && _world.Find(slot.FishId) is { } sighting && AliveLocked(slot.FishId, sighting, worldNow))
                .Select(slot => (slot.FishId, slot.Kind)));
            return screen;
        }

        foreach (var spawn in phase.Spawns)
        {
            if (spawn.AtMs > worldNow || worldNow >= spawn.EndMs || !SpecialFish.Blastable(Version, spawn.Kind) || spawn.Lucky != LuckyFish.None
                || _killed.Contains(spawn.FishId) || _dying.ContainsKey(spawn.FishId))
            {
                continue;
            }

            var point = spawn.Path.PositionAt((worldNow - spawn.AtMs) / 1000.0);
            if (point.X is >= Screen.WidestLeft and <= Screen.WidestRight && point.Y is >= 0 and <= Screen.Height)
            {
                screen.Add((spawn.FishId, spawn.Kind));
            }
        }

        return screen;
    }

    /// <summary>What the guests may aim at, at <paramref name="hostNow"/> (docs §12.2): for the tests.</summary>
    internal IReadOnlyList<BanCaGuestTarget> GuestSight(long hostNow)
    {
        lock (_lock)
        {
            var worldNow = WorldAt(hostNow);
            FollowVisitLocked(worldNow);
            FollowGodLocked(worldNow);
            return GuestSightLocked(worldNow, hostNow);
        }
    }

    /// <summary>
    /// What the guests may aim at now (docs §12.2), alive: the normal phase's fish on the design screen with their paths, special
    /// ones too (shot at, never caught); a parade's fish, the dragon of its visit and the golden frog, which only the client places —
    /// a guest locks those. Its worth is what a player's eye sees in it: a plain fish its highest multiple, a special one or a boss more.
    /// Never Hải Thần's gods (room 4): a guest's hit would be a draw on a real jackpot (step P4d).
    /// </summary>
    private List<BanCaGuestTarget> GuestSightLocked(long worldNow, long hostNow)
    {
        const double Margin = 40;
        var sight = new List<BanCaGuestTarget>();
        var phase = _world.PhaseAt(Math.Max(worldNow, 0));
        if (phase.Parade is { } parade)
        {
            if (worldNow >= parade.FromMs)
            {
                foreach (var slot in parade.Slots)
                {
                    if (_world.Find(slot.FishId) is { } sighting && AliveLocked(slot.FishId, sighting, worldNow))
                    {
                        sight.Add(new BanCaGuestTarget(slot.FishId, slot.Kind, GuestWorthOf(slot.Kind), SpecialFish.Blastable(Version, slot.Kind), static _ => null));
                    }
                }
            }
        }
        else
        {
            foreach (var spawn in phase.Spawns)
            {
                if (spawn.AtMs > worldNow || worldNow >= spawn.EndMs || _killed.Contains(spawn.FishId) || _dying.ContainsKey(spawn.FishId))
                {
                    continue;
                }

                var point = spawn.Path.PositionAt((worldNow - spawn.AtMs) / 1000.0);
                if (point.X is < Margin or > Screen.Width - Margin || point.Y is < Margin or > Screen.Height - Margin)
                {
                    continue;
                }

                var (path, from, until) = (spawn.Path, spawn.AtMs, spawn.EndMs);
                sight.Add(new BanCaGuestTarget(
                    spawn.FishId, spawn.Kind, GuestWorthOf(spawn.Kind), SpecialFish.Blastable(Version, spawn.Kind),
                    ms => ms >= from && ms < until ? path.PositionAt((ms - from) / 1000.0) : null));
            }

            if (_visit is { } visit && worldNow >= visit.AtMs + 3_000 && worldNow < visit.EndMs - 2_000)
            {
                sight.Add(new BanCaGuestTarget(visit.FishId, FishKinds.Dragon, GuestBossWorth, false, static _ => null));
            }
        }

        if (Boss == RoomBoss.Frog && _frogStage < 4 && hostNow >= _frogBornAt + FrogEntranceMs)
        {
            sight.Add(new BanCaGuestTarget(BanCaGame.FrogFishId(_frogLife), FishKinds.GoldenFrog, GuestBossWorth, false, static _ => BanCaAim.FrogPlace));
        }

        return sight;
    }

    /// <summary>No god's pop order: a desk not of the gods, or its levers forgotten.</summary>
    private static readonly IReadOnlyDictionary<BanCaPot, (long OrderId, long PlayerId)> NoGodOrders = new Dictionary<BanCaPot, (long OrderId, long PlayerId)>();

    /// <summary>What a boss is worth to a guest's eye: more than any fish.</summary>
    private const int GuestBossWorth = 300;

    private int GuestWorthOf(int kind) => !Version.HasKind(kind) ? 1 : kind switch
    {
        FishKinds.LaserSquid => SpecialFish.SquidMultiplier,
        FishKinds.BombFish => SpecialFish.BombWorth,
        FishKinds.KingFish => 150,
        _ => Math.Max(1, Math.Max(Version.KindOf(kind).Multiplier, Version.KindOf(kind).MaxMultiplier)),
    };

    /// <summary>The king's soldiers still alive: the eight fish of kind 11 drawn right before it (FishSchedule.DrawKing).</summary>
    private List<Victim> SoldiersLocked(long kingId, long worldNow)
    {
        var soldiers = new List<Victim>();
        for (var id = Math.Max(1, kingId - SpecialFish.KingSoldiers); id < kingId; id++)
        {
            if (_world.Find(id) is { Kind: SpecialFish.SoldierKind } sighting && AliveLocked(id, sighting, worldNow))
            {
                soldiers.Add(new Victim(id, sighting.Kind, Version.KindOf(sighting.Kind).MultiplierValues[0]));
            }
        }

        return soldiers;
    }

    /// <summary>A school's leader's followers still alive (parade 4's schools); none for a leader out of a parade.</summary>
    private List<Victim> FollowersLocked(long leaderId, long worldNow)
    {
        var followers = new List<Victim>();
        var phase = _world.Phase(FishSchedule.PhaseOf(leaderId));
        if (phase.Parade is not { } parade || parade.Shape.SchoolLedFrom((int)((leaderId - 1) % FishSchedule.FishIdsPerPhase)) is not { } school)
        {
            return followers;
        }

        for (var slot = school.FirstFollower; slot < school.FirstFollower + school.Followers; slot++)
        {
            var fish = parade.Slots[slot];
            if (_world.Find(fish.FishId) is { } sighting && AliveLocked(fish.FishId, sighting, worldNow))
            {
                followers.Add(new Victim(fish.FishId, fish.Kind, Version.KindOf(fish.Kind).MultiplierValues[0]));
            }
        }

        return followers;
    }

    /// <summary>The batch with the catch committed: the fish is dead, here and in the database.</summary>
    public void Caught(long fishId, long sessionId)
    {
        lock (_lock)
        {
            if (_dying.TryGetValue(fishId, out var by) && by == sessionId)
            {
                _dying.Remove(fishId);
            }

            _killed.Add(fishId);
        }
    }

    /// <summary>The catch did not stand (another host's came first, the batch failed): the fish is alive again for the hits here.</summary>
    public void Release(long fishId, long sessionId)
    {
        lock (_lock)
        {
            if (_dying.TryGetValue(fishId, out var by) && by == sessionId)
            {
                _dying.Remove(fishId);
            }
        }
    }

    /// <summary>One frame to every socket of the desk here.</summary>
    public void TellAll(JsonObject frame)
    {
        lock (_lock)
        {
            Tell(frame);
        }
    }

    /// <summary>One frame to every socket here but the session's own (the shooter's echo of 2005 is dropped by its client).</summary>
    public void TellOthers(JsonObject frame, long sessionId)
    {
        lock (_lock)
        {
            foreach (var (session, watch) in _watches)
            {
                if (session != sessionId && !watch.Hidden)
                {
                    watch.Socket.Send(frame);
                }
            }
        }
    }

    /// <summary>One frame to the session's socket here, if it has one.</summary>
    public void TellSession(long sessionId, JsonObject frame)
    {
        lock (_lock)
        {
            if (_watches.TryGetValue(sessionId, out var watch))
            {
                watch.Socket.Send(frame);
            }
        }
    }

    /// <summary>The session's socket told 3000 <c>{code}</c> and closed: the seat could not go on.</summary>
    public void KickSeat(long sessionId, int code)
    {
        lock (_lock)
        {
            if (_watches.TryGetValue(sessionId, out var watch))
            {
                watch.Socket.Kick(code, Closing.ServerError);
            }
        }
    }

    /// <summary>
    /// One turn of the desk: the database read again when due, then each socket told the world since its last turn; the holds of
    /// the seats here renewed when due, and of the seats whose socket left; a seat that has not fired for
    /// <see cref="BanCaOptions.IdleKick"/> sent away (2019) and paid back.
    /// </summary>
    public async Task TickAsync(long hostNow, CancellationToken cancellationToken)
    {
        var worldNow = WorldAt(hostNow);
        var gone = new List<BanCaSeat>();
        if (hostNow - _refreshedAt >= Refresh.TotalMilliseconds)
        {
            DragonVisit? visit;
            lock (_lock)
            {
                visit = FollowVisitLocked(worldNow) is { } followed && !_visitTold ? followed : null;
            }

            var god = GodReadStarts(worldNow);
            var (seats, kills) = await ReadAsync(worldNow, background: true, cancellationToken).ConfigureAwait(false);
            var dragon = visit is null
                ? null
                : await services.Database.BackgroundAsync(ct => services.Store.ReadDragonAsync(row.Id, visit.FishId, ct), cancellationToken).ConfigureAwait(false);
            var godRows = god is null
                ? null
                : await services.Database.BackgroundAsync(ct => services.Store.ReadGodAsync(row.Id, god.FishId, ct), cancellationToken).ConfigureAwait(false);
            lock (_lock)
            {
                gone = Apply(seats, kills, hostNow);
                if (visit is not null && dragon is not null)
                {
                    MergeDragonLocked(visit.FishId, dragon.Balls, dragon.Pop, worldNow);
                    _visitReadFrom = Math.Max(_visitReadFrom, worldNow);
                }
            }

            if (god is not null && godRows is not null)
            {
                GodRead(god, godRows, worldNow);
            }
        }

        if (hostNow - _leversReadAt >= LeversEvery.TotalMilliseconds)
        {
            _leversReadAt = hostNow;
            BanCaLevers levers;
            try
            {
                levers = await services.Database.BackgroundAsync(ct => services.Store.ReadLeversAsync(row.GameId, row.Room, ct), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                // A lever not read forces nothing (rule 16, docs §11): no order, no dial, until a read comes back.
                ForgetLevers();
                throw;
            }

            UseLevers(levers);
        }

        if (Boss == RoomBoss.Frog && hostNow - _frogReadAt >= Refresh.TotalMilliseconds)
        {
            _frogReadAt = hostNow;
            var reading = FrogReadStarts(hostNow);
            var rows = await services.Database.BackgroundAsync(ct => services.Store.ReadFrogAsync(row.Id, reading.FrogFishId, ct), cancellationToken).ConfigureAwait(false);
            FrogRead(reading, rows, hostNow);
        }

        if (hostNow - _bossReadAt >= Refresh.TotalMilliseconds && MiniBossReadStarts(worldNow) is { } bossReading)
        {
            _bossReadAt = hostNow;
            var stage = await services.Database.BackgroundAsync(ct => services.Store.ReadMiniBossAsync(row.Id, bossReading.BossFishId, ct), cancellationToken).ConfigureAwait(false);
            MiniBossRead(bossReading, stage);
        }

        lock (_lock)
        {
            FollowFrogLocked(hostNow);
            if (_visit is { } visit && !_visitTold && worldNow >= visit.EndMs + DragonEndMarginMs && _visitReadFrom >= visit.EndMs + DragonEndMarginMs)
            {
                TellDragonEndLocked();
            }


            // The guests (docs §12): only while real players shoot here; their catches are dead on this host's screens.
            if (_guests is { } guests)
            {
                var turn = guests.Turn(hostNow, worldNow, services.Time.GetUtcNow(), _watches.Count > 0, _seats.Keys.ToHashSet(), _rules, Version, () => GuestSightLocked(worldNow, hostNow));
                _killed.UnionWith(turn.Killed);
                foreach (var frame in turn.Frames)
                {
                    Tell(frame);
                }
            }
        }

        foreach (var seat in gone)
        {
            seat.Stop();
        }

        var holds = new List<long>();
        List<BanCaSeat> players;
        lock (_lock)
        {
            foreach (var watch in _watches.Values)
            {
                if (!watch.Hidden)
                {
                    var frames = BanCaNarration.Between(_world, _worldStart, watch.ToldUntil, worldNow, _killed, services.Wire, KingPayoutLocked);
                    if (frames.Count > 0)
                    {
                        watch.Socket.Send([.. frames]);
                    }

                    watch.ToldUntil = worldNow;
                }

                if (hostNow - watch.HeldAt >= HoldRenewal.TotalMilliseconds)
                {
                    watch.HeldAt = hostNow;
                    holds.Add(watch.Socket.SessionId);
                }
            }

            players = [.. _players.Values];
        }

        while (_released.TryDequeue(out var sessionId))
        {
            holds.Add(sessionId);
        }

        foreach (var sessionId in holds)
        {
            await services.Database.BackgroundAsync(ct => services.Store.HoldAsync(sessionId, services.Options.SeatHold, ct), cancellationToken).ConfigureAwait(false);
        }

        foreach (var idle in players.Where(player => hostNow - player.LastFireAt >= services.Options.IdleKick.TotalMilliseconds))
        {
            // 2019 before anything else: the client closes for good, shows 207, and goes back to the lobby (gfNetworkSocket.ts:224-227).
            TellSession(idle.SessionId, BanCaFrames.SentAwayIdle());
            await ExitAsync(idle.SessionId, idle.Seat, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>The host drains: every seat here writes what waits and stops; the sessions stay open for the other colour.</summary>
    public async Task DrainAsync()
    {
        List<BanCaSeat> players;
        lock (_lock)
        {
            players = [.. _players.Values];
        }

        await Task.WhenAll(players.Select(player => player.EndAsync())).ConfigureAwait(false);
    }

    /// <summary>Retired when no socket sat here for <paramref name="idleFor"/>: its world stops being told; a new socket opens it again.</summary>
    public bool TryRetire(long hostNow, TimeSpan idleFor)
    {
        lock (_lock)
        {
            if (_watches.Count == 0 && _players.Count == 0 && _released.IsEmpty && hostNow - _emptySince >= idleFor.TotalMilliseconds)
            {
                _retired = true;
                _guests?.Clear();
            }

            return _retired;
        }
    }

    /// <summary>The seats and recent catches: on the gate's background lane for a tick, as a socket's own work for a sitting down.</summary>
    private async Task<(IReadOnlyList<BanCaSeatRow> Seats, IReadOnlyList<long> Kills)> ReadAsync(long worldNow, bool background, CancellationToken cancellationToken)
    {
        var from = BanCaNarration.RecentFishFrom(_world, worldNow);
        Func<CancellationToken, Task<IReadOnlyList<BanCaSeatRow>>> seats = ct => services.Store.ReadSeatsAsync(row.Id, ct);
        Func<CancellationToken, Task<IReadOnlyList<long>>> kills = ct => services.Store.ReadKillsAsync(row.Id, from, ct);
        return background
            ? (await services.Database.BackgroundAsync(seats, cancellationToken).ConfigureAwait(false),
               await services.Database.BackgroundAsync(kills, cancellationToken).ConfigureAwait(false))
            : (await services.Database.BoundedAsync(seats, cancellationToken).ConfigureAwait(false),
               await services.Database.BoundedAsync(kills, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// What the database says now, under the lock: the catches added (those of old phases forgotten), a seat that went told 2008 —
    /// its own socket too, which then leaves — and its shooting seat returned to be stopped (outside the lock); a seat that came
    /// told 2003 to the others.
    /// </summary>
    private List<BanCaSeat> Apply(IReadOnlyList<BanCaSeatRow> seats, IReadOnlyList<long> kills, long hostNow)
    {
        _refreshedAt = hostNow;
        var from = BanCaNarration.RecentFishFrom(_world, WorldAt(hostNow));
        _killed.RemoveWhere(fishId => fishId < from);
        foreach (var boss in _bossStages.Keys.Where(fishId => fishId < from).ToList())
        {
            _bossStages.Remove(boss);
        }

        foreach (var boss in _bossWritten.Keys.Where(fishId => fishId < from).ToList())
        {
            _bossWritten.Remove(boss);
        }

        _killed.UnionWith(kills);
        foreach (var fishId in kills)
        {
            _dying.Remove(fishId);
        }

        var gone = new List<BanCaSeat>();
        var fresh = seats.ToDictionary(seat => seat.Seat);
        foreach (var (seat, was) in _seats)
        {
            if (!fresh.TryGetValue(seat, out var now) || now.SessionId != was.SessionId)
            {
                Tell(BanCaFrames.Exit(seat));
                _watches.Remove(was.SessionId);
                if (_players.Remove(was.SessionId, out var player))
                {
                    gone.Add(player);
                }

                ReleaseAll(was.SessionId);
            }
        }

        foreach (var (seat, now) in fresh)
        {
            if (!_seats.TryGetValue(seat, out var was) || was.SessionId != now.SessionId)
            {
                // A guest at that seat leaves first (docs §12): its 2008, then the player's 2003.
                if (_guests?.Vacate(seat) is { } guestLeft)
                {
                    Tell(guestLeft);
                }

                var shown = BanCaFrames.PlayerEnter(Shown(now, selfSessionId: 0));
                foreach (var watch in _watches.Values.Where(watch => watch.Socket.SessionId != now.SessionId))
                {
                    watch.Socket.Send(shown);
                }
            }
        }

        _seats = fresh;
        return gone;
    }

    private void ReleaseAll(long sessionId)
    {
        foreach (var fishId in _dying.Where(pair => pair.Value == sessionId).Select(pair => pair.Key).ToList())
        {
            _dying.Remove(fishId);
        }

        _ballsWriting.Remove(sessionId);
        if (_frogWriting.Remove(sessionId))
        {
            _frogMoves++;
        }

        if (_bossWriting.Remove(sessionId))
        {
            _bossMoves++;
        }

        if (_dragonPopWriting == sessionId)
        {
            _dragonPopWriting = null;
        }

        if (_godPopWriting == sessionId)
        {
            _godPopWriting = null;
        }
    }

    /// <summary>
    /// A seat here whose writer ended without its batches (refused, given up): what it decided and never wrote — fish dying by it,
    /// balls, the frog's steps, a pop — is released for every other hit here.
    /// </summary>
    public void SeatWriterEnded(long sessionId)
    {
        lock (_lock)
        {
            ReleaseAll(sessionId);
        }
    }

    private JsonObject Board(long hostNow, long selfSessionId)
    {
        // The dragon's visit followed first: a seat sitting down before the desk's first turn sees its tray (dgbtyp).
        FollowVisitLocked(WorldAt(hostNow));
        FollowGodLocked(WorldAt(hostNow));
        FollowFrogLocked(hostNow);
        var room = BanCaNarration.Room(_world, _worldStart, WorldAt(hostNow), _killed, services.Wire, KingPayoutLocked, fishId => _bossWritten.GetValueOrDefault(fishId));
        if (Boss == RoomBoss.Frog && _frogStage < 4)
        {
            room = room with { Fish = [.. room.Fish, FrogShownLocked() with { FrogState = _frogShown }] };
        }

        return services.Wire.Board(
            hostNow,
            room,
            [.. _seats.Values.Select(seat => Shown(seat, selfSessionId)), .. _guests?.Guests.Where(guest => !_seats.ContainsKey(guest.Seat)).Select(_guests.Shown) ?? []]);
    }

    /// <summary>
    /// A seat as the frames show it: what it holds — its shooting seat's escrow when it shoots here, the database's otherwise —
    /// and its gun's level, 0 for the player's own seat (the client takes the level it remembers).
    /// </summary>
    private BanCaSeatShown Shown(BanCaSeatRow seat, long selfSessionId)
    {
        _players.TryGetValue(seat.SessionId, out var player);
        return new BanCaSeatShown(
            seat.Seat,
            seat.PlayerId,
            seat.DisplayName,
            services.Wire.AvatarOf(seat.PlayerId, seat.AvatarId),
            player?.Escrow ?? seat.Holds,
            seat.SessionId == selfSessionId ? 0 : player?.BulletLevel ?? _rules.LeastBet)
        {
            LaserBet = player?.LaserBet,
            FrogGun = player?.FrogGun,
            DragonBalls = _visit is not null && !_visitTold ? _balls.GetValueOrDefault(seat.SessionId)?.Count ?? 0 : null,
        };
    }

    /// <summary>One frame to every socket of the desk here, under the lock.</summary>
    private void Tell(JsonObject frame)
    {
        Heard?.Invoke(frame);
        foreach (var watch in _watches.Values)
        {
            watch.Socket.Send(frame);
        }
    }

    /// <summary>A seat's socket on this host and what it was told.</summary>
    private sealed class Watch(BanCaDeskSocket socket)
    {
        public BanCaDeskSocket Socket { get; } = socket;

        /// <summary>The world's millisecond the socket was told up to.</summary>
        public long ToldUntil { get; set; }

        public bool Hidden { get; set; }

        /// <summary>When its seat's hold was last renewed (the host's clock).</summary>
        public long HeldAt { get; set; }
    }
}


/// <summary>
/// What the desk decided of a hit (<see cref="BanCaDesk.Decide"/>): the fish's kind; the multiplier its catch pays (0: a miss);
/// the fish it takes along; the budget of the laser it grants, or 0.
/// </summary>
internal sealed record BanCaDecision(int Kind, int Multiplier, IReadOnlyList<Victim> Along, int GrantsLaser)
{
    public static BanCaDecision Missed(int kind) => new(kind, 0, [], 0);

    /// <summary>What a hit on a boss won — a dragon ball, a coin, a frog's stage (docs §10.1), a fin or a piece of Trấn Hải Thần (§2.8) — or null.</summary>
    public BanCaAward? Award { get; init; }

    /// <summary>The jackpot a hit on a boss pops, or null.</summary>
    public BanCaPopAsk? Pop { get; init; }

    /// <summary>The frog gun's multiplier drawn for a free bullet's catch; 1 otherwise.</summary>
    public int Boost { get; init; } = 1;

    /// <summary>The times of a lucky fish caught (docs §2.8), already in <see cref="Multiplier"/>; 1 otherwise.</summary>
    public int Lucky { get; init; } = LuckyFish.None;
}

/// <summary>
/// The desks this host runs: one opened when a socket of its first seat sits down here, told every <see cref="TickMs"/>, retired
/// once nobody sat here for <see cref="IdleFor"/>. One loop for them all, as the host's other narrators; a desk whose turn fails is
/// told again at the next. A participant of the drain BEFORE the sockets: every seat writes what waits, then the sockets go.
/// </summary>
internal sealed partial class BanCaDesks(BanCaServices services, TimeProvider time, ILoggerFactory loggers) : BackgroundService, IDrainParticipant
{
    public const int TickMs = 100;

    public static readonly TimeSpan IdleFor = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<long, BanCaDesk> _desks = new();
    private readonly CancellationTokenSource _stopping = new();
    private readonly ILogger _logger = loggers.CreateLogger<BanCaDesks>();

    // Set by the first of StopAsync and Dispose to cancel the desks: the other leaves _stopping alone. A host can dispose this before
    // it is stopped (the test host's factory stops a host whose entry point has already let its services go), and a CancelAsync on the
    // disposed source threw from the host's stop.
    private int _stopped;

    public int Count => _desks.Count;

    /// <summary>The desk of a session, open on this host: read from the database the first time (its world needs only its row).</summary>
    public async Task<BanCaDesk> OpenAsync(long deskId, CancellationToken cancellationToken)
    {
        if (_desks.TryGetValue(deskId, out var open) && !open.IsRetired)
        {
            return open;
        }

        var row = await services.Database.BoundedAsync(ct => services.Store.ReadDeskAsync(deskId, ct), cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException($"No desk {deskId}.");
        var rooms = await services.Database.BoundedAsync(ct => services.Store.ReadRoomsAsync(row.GameId, ct), cancellationToken).ConfigureAwait(false);
        var desk = new BanCaDesk(row, Rooms.Of(rooms, row.Room), DragonBalls.InfoPage(Rooms.Of(rooms, RoomKind.Dragon)), services, loggers, _stopping.Token);
        return _desks.AddOrUpdate(deskId, desk, (_, found) => found.IsRetired ? desk : found);
    }

    /// <summary>A retired desk is forgotten: the next opening reads it again.</summary>
    public void Forget(BanCaDesk desk) => _desks.TryRemove(new KeyValuePair<long, BanCaDesk>(desk.DeskId, desk));

    public async Task DrainAsync(CancellationToken cancellationToken)
    {
        await Task.WhenAll(_desks.Values.Select(desk => desk.DrainAsync())).WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _stopped, 1) == 0)
        {
            await _stopping.CancelAsync().ConfigureAwait(false);
        }

        await base.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    public override void Dispose()
    {
        if (Interlocked.Exchange(ref _stopped, 1) == 0)
        {
            // Disposed before it was stopped: the desks end here, not on a source nobody can cancel any more.
            _stopping.Cancel();
        }

        _stopping.Dispose();
        base.Dispose();
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(TickMs), time, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }

            var hostNow = time.GetUtcNow().ToUnixTimeMilliseconds();
            foreach (var desk in _desks.Values)
            {
                try
                {
                    await desk.TickAsync(hostNow, stoppingToken).ConfigureAwait(false);
                    if (desk.TryRetire(hostNow, IdleFor))
                    {
                        Forget(desk);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // The desk is told again at the next turn: what it did not tell stays owed (its sockets' marks did not move).
                    Log.TurnFailed(_logger, desk.DeskId, ex.GetType().Name, DatabaseWork.Describe(ex));
                }
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Bắn Cá desk {DeskId}: a turn failed ({Kind}: {Reason}); the next turn tries again")]
        public static partial void TurnFailed(ILogger logger, long deskId, string kind, string reason);
    }
}
