using System.Text.Json.Nodes;
using System.Threading.Channels;
using Games.BanCa;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.BanCa;
using Platform.Protocol.BanCa;
using Platform.Protocol.BanCa.HaiThan;

namespace Platform.GameHost.Games.BanCa;

/// <summary>
/// One player's seat at a desk on this host (docs/THIET-KE-BAN-CA.md §6.4, §7): its bullets (<see cref="BulletBook"/>), the
/// commands waiting for their batch, and the one batch being written.
/// <list type="bullet">
/// <item>A fire is taken or dropped at once, in memory: a bet the room offers, a client's pace, and what the escrow holds less the
///   fires not yet charged. Taken, it is drawn for the other seats (2005) at once — a picture, never a promise of money.</item>
/// <item>A hit is decided at once: its bullet in flight at its own level, its fish catchable now at the desk, a cryptographic
///   draw. A catch makes the fish "dying" for everyone here until its batch says caught (dead: 2007 to the desk) or not.</item>
/// <item>The batch is written when its first hit has waited <see cref="HitWait"/>, its first fire <see cref="ShotWait"/>, at
///   <see cref="FlushAt"/> commands, or at once when asked; one at a time. An outcome not known is written again — the same
///   batch, same number, same content — until known (CLAUDE.md rule 10).</item>
/// <item>After every batch: 2007 for its catches, then 2037 with the escrow it left, to the whole desk (docs §6.5); a fire the
///   escrow could not pay tries a top-up from the main account, and only then tells the player 205.</item>
/// </list>
/// Lock order: the seat, then the desk — the desk never calls a seat under its own lock.
/// </summary>
internal sealed partial class BanCaSeat
{
    /// <summary>Commands in one batch at most: written at once when reached.</summary>
    public const int FlushAt = 64;

    public static readonly TimeSpan HitWait = TimeSpan.FromMilliseconds(150);

    public static readonly TimeSpan ShotWait = TimeSpan.FromMilliseconds(300);

    /// <summary>A batch whose outcome stays unknown is written again this many times before the seat gives up (3000 503).</summary>
    private const int WriteAttempts = 8;

    private static readonly TimeSpan FirstRetry = TimeSpan.FromMilliseconds(200);

    private static readonly TimeSpan LastRetry = TimeSpan.FromSeconds(5);

    private readonly Lock _lock = new();
    private readonly BulletBook _bullets = new();
    private readonly List<BanCaShot> _shots = [];
    private readonly List<BanCaHit> _hits = [];
    private readonly List<BanCaLaserShot> _lasers = [];
    private readonly Dictionary<long, double> _laserAngles = [];
    private readonly HashSet<long> _refunds = [];
    private readonly HashSet<long> _dropWhenCharged = [];
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });
    private readonly BanCaDesk _desk;
    private readonly BanCaServices _services;
    private readonly ILogger _logger;
    private long _escrow;
    private long _pendingStakes;
    private int _nextSeq;
    private long _firstPendingAt = -1;
    private long _firstHitAt = -1;
    private bool _flushNow;
    private long _lastFireAt;
    private long _bulletLevel;
    private bool _short;
    private bool _toldShort;
    private bool _ending;
    private HashSet<long> _inFlightShots = [];
    private BanCaLaser? _laser;
    private bool _grantPending;

    // The frog gun (docs §10.1): what the seat knows of the session's gun, its free bullets waiting for their batch, the bullets
    // fired with it (their hits are free bullets' hits), whether the client was told the gun is gone.
    private readonly List<long> _cannonShots = [];
    private readonly HashSet<long> _cannonBullets = [];
    private BanCaCannon? _gun;
    private bool _gunGoneTold;
    private Task _loop = Task.CompletedTask;

    /// <param name="session">The session as its row says now: what its escrow holds, the batch it is at.</param>
    /// <param name="flying">Bullets the database holds in flight: their client dropped them (it was sent a 2002) — refunded first.</param>
    /// <param name="laser">The laser the player holds (docs §9.1: kept 24 hours, across leaving), or null.</param>
    public BanCaSeat(BanCaDesk desk, BanCaSessionRow session, IReadOnlyList<BanCaRefund> flying, BanCaLaser? laser, BanCaCannon? gun, BanCaServices services, ILogger logger)
    {
        _gun = gun;
        _desk = desk;
        _laser = laser;
        _services = services;
        _logger = logger;
        SessionId = session.Id;
        Seat = session.Seat;
        _escrow = session.Holds;
        _nextSeq = session.BatchSeq + 1;
        _bulletLevel = desk.Rules.LeastBet;
        _lastFireAt = services.Time.GetUtcNow().ToUnixTimeMilliseconds();
        foreach (var bullet in flying)
        {
            _refunds.Add(bullet.BulletId);
        }

        if (_refunds.Count > 0)
        {
            _flushNow = true;
        }
    }

    public long SessionId { get; }

    public short Seat { get; }

    /// <summary>What the escrow holds as the last batch (or top-up) left it: the seat's own wallet in 2002. Read without the seat's lock.</summary>
    public long Escrow => Volatile.Read(ref _escrow);

    /// <summary>The level the seat last fired: what the other seats' guns show (2002, 2003). Read without the seat's lock.</summary>
    public long BulletLevel => Volatile.Read(ref _bulletLevel);

    /// <summary>The bet of the laser the player holds, not fired yet, or null: its gun on the seat (2002, 2003). Read without the seat's lock.</summary>
    public long? LaserBet => Volatile.Read(ref _laser)?.Bet;

    /// <summary>The frog gun the player holds, live — its bullets left, its bet, its end — or null (2002, 2003). Read without the seat's lock.</summary>
    public (int Left, long Bet, long EndsAt)? FrogGun =>
        Volatile.Read(ref _gun) is { Live: true, Left: > 0 } gun ? (gun.Left, gun.Bet, gun.ExpiresAt.ToUnixTimeMilliseconds()) : null;

    /// <summary>
    /// 2005 with <c>sid</c> 64: a free bullet of the frog gun (docs §11) — at the gun's bet, while it has bullets not yet spent and its
    /// time; no wallet check (the client makes none). On the read loop: never waits.
    /// </summary>
    public void FireCannon(long bulletId, double angle, long lockedFish, long fireType)
    {
        var hostNow = _services.Time.GetUtcNow().ToUnixTimeMilliseconds();
        JsonObject? relay = null;
        lock (_lock)
        {
            if (_ending || _gun is not { Live: true } gun || gun.Left - _cannonShots.Count <= 0 || hostNow >= gun.ExpiresAt.ToUnixTimeMilliseconds()
                || _bullets.Fire(bulletId, gun.Bet, hostNow, _desk.Rules) != FireRefusal.None)
            {
                return;
            }

            _cannonShots.Add(bulletId);
            _cannonBullets.Add(bulletId);
            _lastFireAt = hostNow;
            Pending(hostNow, hit: false);
            relay = BanCaFrames.Fire(Seat, angle, gun.Bet, lockedFish, bulletId, fireType, BanCaWire.FrogGunSkill);
        }

        _desk.TellOthers(relay, SessionId);
        Wake();
    }

    /// <summary>2057: the winner closed the frog's popup — the gun's end, for its countdown. On the read loop.</summary>
    public void GunTime()
    {
        if (Volatile.Read(ref _gun) is { Live: true } gun)
        {
            _desk.TellSession(SessionId, BanCaFrames.FrogGunTime(gun.ExpiresAt.ToUnixTimeMilliseconds()));
        }
    }

    /// <summary>2056: the gun's countdown ended on the client — every seat here hides it.</summary>
    public void GunGone() => _desk.TellAll(BanCaFrames.FrogGunGone(Seat));

    public void Start(CancellationToken stop) => _loop = Task.Run(() => RunAsync(stop), CancellationToken.None);

    /// <summary>2005: a fire. On the socket's read loop: never waits.</summary>
    public void Fire(long bulletId, long bet, double angle, long lockedFish, long fireType)
    {
        var hostNow = _services.Time.GetUtcNow().ToUnixTimeMilliseconds();
        JsonObject? relay = null;
        lock (_lock)
        {
            if (_ending || _bullets.Fire(bulletId, bet, hostNow, _desk.Rules) != FireRefusal.None)
            {
                // Dropped: no money moves for it, and a hit of that bullet counts for nothing.
                return;
            }

            _lastFireAt = hostNow;
            if (_escrow - _pendingStakes < bet)
            {
                _bullets.Refused(bulletId);
                _short = true;
                _flushNow = true;
            }
            else
            {
                _shots.Add(new BanCaShot(bulletId, bet));
                _pendingStakes += bet;
                Volatile.Write(ref _bulletLevel, bet);
                Pending(hostNow, hit: false);
                relay = BanCaFrames.Fire(Seat, angle, bet, lockedFish, bulletId, fireType);
            }
        }

        if (relay is not null)
        {
            _desk.TellOthers(relay, SessionId);
        }

        Wake();
    }

    /// <summary>
    /// 2007: a hit of a fish by one of the seat's bullets — paid, if it catches, at the bullet's own level whatever <c>mult</c> the
    /// client names (docs §2.5). On the read loop: never waits.
    /// </summary>
    public void Hit(long bulletId, long fishId)
    {
        var hostNow = _services.Time.GetUtcNow().ToUnixTimeMilliseconds();
        lock (_lock)
        {
            if (_ending)
            {
                return;
            }

            if (_bullets.Hit(bulletId) is not { } bet)
            {
                return;
            }

            if (_cannonBullets.Contains(bulletId))
            {
                var shot = _desk.DecideCannon(fishId, SessionId, hostNow);
                _hits.Add(new BanCaHit(bulletId, fishId, shot.Kind, shot.Multiplier) { Cannon = true, Boost = shot.Multiplier > 0 ? shot.Boost : 1 });
                Pending(hostNow, hit: true);
                Wake();
                return;
            }

            // A laser held, or granted by a catch whose batch is not written yet: another squid brings none (SpecialFish.SquidWorth).
            var decision = _desk.Decide(fishId, SessionId, bet, hostNow, holdsLaser: _laser is not null || _grantPending);
            _hits.Add(new BanCaHit(bulletId, fishId, decision.Kind, decision.Multiplier)
            {
                Along = decision.Along,
                GrantsLaser = decision.GrantsLaser,
                Award = decision.Award,
                Pop = decision.Pop,
                Lucky = decision.Lucky,
            });
            _grantPending |= decision.GrantsLaser > 0;
            Pending(hostNow, hit: true);
        }

        Wake();
    }

    /// <summary>
    /// 2014 up with <c>sid</c> 1: the player fires its laser at <paramref name="angle"/>, its client naming the fish its beam crosses
    /// (docs §9.1). Held: the desk spends its budget on them, the batch is written at once, and the beam is told after its COMMIT.
    /// Not held (fired already, expired, never granted): the shooter is answered with an empty beam at once — a gun left waiting
    /// stays locked (gfOneShotGunSkill.ts:43). On the read loop: never waits.
    /// </summary>
    public void Laser(double angle, IReadOnlyList<long> fishIds)
    {
        ArgumentNullException.ThrowIfNull(fishIds);
        var hostNow = _services.Time.GetUtcNow().ToUnixTimeMilliseconds();
        JsonObject? unheld = null;
        lock (_lock)
        {
            if (_ending || _laser is not { } laser)
            {
                unheld = BanCaFrames.Skill(Seat, BanCaWire.LaserSkill, angle, [], 0, _bulletLevel, _escrow);
            }
            else
            {
                _lasers.Add(new BanCaLaserShot(laser.LaserId, _desk.Beam(fishIds, laser.Budget, SessionId, hostNow)));
                _laserAngles[laser.LaserId] = angle;
                Volatile.Write(ref _laser, null);
                _lastFireAt = hostNow;
                _flushNow = true;
            }
        }

        if (unheld is not null)
        {
            _desk.TellSession(SessionId, unheld);
            return;
        }

        Wake();
    }

    /// <summary>
    /// The player was just sent a 2002: its client dropped every bullet in flight without a hit (gfPoolManager.ts:51-52,
    /// 240-245). Those not hitting are refunded — the fires not yet written in the same batch, those being charged as soon as
    /// their batch says so.
    /// </summary>
    public void Resync()
    {
        lock (_lock)
        {
            foreach (var shot in _shots)
            {
                _refunds.Add(shot.BulletId);
            }

            foreach (var (bulletId, _) in _bullets.Refundable())
            {
                _refunds.Add(bulletId);
            }

            _dropWhenCharged.UnionWith(_inFlightShots);
            _flushNow = true;
        }

        Wake();
    }

    /// <summary>When the seat last fired (the host's clock, ms): a seat silent for <see cref="IdleKick"/> is sent away.</summary>
    public long LastFireAt
    {
        get
        {
            lock (_lock)
            {
                return _lastFireAt;
            }
        }
    }

    /// <summary>
    /// The seat stops taking commands; what waits is written, the batch in flight ends. Then the session may close (a leave, an idle
    /// seat) or not (a drain: the client comes back on the other colour with its ticket).
    /// </summary>
    public async Task EndAsync()
    {
        lock (_lock)
        {
            _ending = true;
            _flushNow = true;
        }

        Wake();
        await _loop.ConfigureAwait(false);
    }

    private void Pending(long hostNow, bool hit)
    {
        if (_firstPendingAt < 0)
        {
            _firstPendingAt = hostNow;
        }

        if (hit && _firstHitAt < 0)
        {
            _firstHitAt = hostNow;
        }

        if (_shots.Count + _hits.Count + _refunds.Count + _lasers.Count + _cannonShots.Count >= FlushAt)
        {
            _flushNow = true;
        }
    }

    /// <summary>The writer's loop looks again: one wake waits at most, more are the same wake.</summary>
    private void Wake() => _wake.Writer.TryWrite(true);

    /// <summary>Until woken, or <paramref name="wait"/> passed (none: until woken).</summary>
    private async Task WaitAsync(TimeSpan? wait, CancellationToken stop)
    {
        if (wait is null)
        {
            await _wake.Reader.ReadAsync(stop).ConfigureAwait(false);
            return;
        }

        using var timer = new CancellationTokenSource(wait.Value, _services.Time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(stop, timer.Token);
        try
        {
            await _wake.Reader.ReadAsync(either.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested)
        {
            // The wait is over: the batch is due.
        }
    }

    private async Task RunAsync(CancellationToken stop)
    {
        try
        {
            while (true)
            {
                TimeSpan? wait;
                bool done;
                lock (_lock)
                {
                    var pending = _shots.Count + _hits.Count + _refunds.Count + _lasers.Count + _cannonShots.Count > 0 || _short;
                    done = _ending && !pending;
                    wait = pending ? DueIn(_services.Time.GetUtcNow().ToUnixTimeMilliseconds()) : null;
                }

                if (done)
                {
                    return;
                }

                if (wait is null || wait > TimeSpan.Zero)
                {
                    await WaitAsync(wait, stop).ConfigureAwait(false);
                }
                else if (!await FlushAsync(stop).ConfigureAwait(false))
                {
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            // The host stops: what was not written was never charged; the session is the database's.
        }
    }

    private TimeSpan DueIn(long hostNow)
    {
        if (_flushNow || _short)
        {
            return TimeSpan.Zero;
        }

        var due = _firstHitAt >= 0 ? _firstHitAt + (long)HitWait.TotalMilliseconds : _firstPendingAt + (long)ShotWait.TotalMilliseconds;
        return TimeSpan.FromMilliseconds(Math.Max(0, due - hostNow));
    }

    /// <summary>One batch written and told; a top-up when a fire found the escrow short. False: the seat is over.</summary>
    private async Task<bool> FlushAsync(CancellationToken stop)
    {
        BanCaBatch? batch = null;
        lock (_lock)
        {
            if (_shots.Count + _hits.Count + _refunds.Count + _lasers.Count + _cannonShots.Count > 0)
            {
                batch = new BanCaBatch(SessionId, _desk.DeskId, _nextSeq, [.. _shots], [.. _hits], [.. _refunds])
                {
                    Lasers = [.. _lasers],
                    CannonShots = [.. _cannonShots],
                    Gods = _desk.Boss == RoomBoss.Gods,
                };
                _inFlightShots = [.. _shots.Select(shot => shot.BulletId)];
                _shots.Clear();
                _hits.Clear();
                _refunds.Clear();
                _lasers.Clear();
                _cannonShots.Clear();
            }

            _firstPendingAt = -1;
            _firstHitAt = -1;
            _flushNow = false;
        }

        if (batch is not null && !await WriteAndTellAsync(batch, stop).ConfigureAwait(false))
        {
            return false;
        }

        bool topUp;
        lock (_lock)
        {
            topUp = _short && _escrow < _desk.Rules.LeastBet;
            _short = false;
        }

        if (topUp)
        {
            await TopUpAsync(stop).ConfigureAwait(false);
        }

        return true;
    }

    private async Task<bool> WriteAndTellAsync(BanCaBatch batch, CancellationToken stop)
    {
        var write = await WriteAsync(batch, stop).ConfigureAwait(false);
        if (write is null)
        {
            // Not known after every attempt: the seat stops here. The batch is in the database or not; the session stays open,
            // held by nobody, and the sweep closes it — paying back what its rows say.
            Log.GaveUp(_logger, SessionId, batch.Seq);
            ReleaseAll(batch);
            EndWriting();
            _desk.KickSeat(SessionId, BanCaWire.KickCodes.Maintenance);
            return false;
        }

        if (write.Written is not { } written)
        {
            // Closed (a leave on another socket, the sweep), or moved by another writer: nothing of this batch applied. The seat
            // takes no more commands — nothing it would decide could be written — and another writer's socket is the session's now.
            Log.Refused(_logger, SessionId, batch.Seq, write.Failure);
            ReleaseAll(batch);
            EndWriting();
            if (write.Failure == BanCaWriteFailure.Stale)
            {
                _desk.KickSeat(SessionId, BanCaWire.KickCodes.Elsewhere);
            }
            else if (write.Failure == BanCaWriteFailure.LoginEnded)
            {
                // The login ended (a lock, a forced logout): the client goes back to the lobby, as the bus's kick sends it. The
                // session, held by no socket now, is closed by the sweep and its escrow paid back — the existing close.
                _desk.KickSeat(SessionId, BanCaWire.KickCodes.Unauthenticated);
            }

            return false;
        }

        var frames = new List<JsonObject>();
        var mine = new List<JsonObject>();
        var others = new List<JsonObject>();
        var gunGone = false;
        var release = new List<long>();
        var caught = new List<BanCaCatch>();
        lock (_lock)
        {
            _nextSeq = written.Seq + 1;

            // The frog gun's free bullets: fired (charged nothing) or refused; the gun as the batch left it — one its pop granted too.
            foreach (var bulletId in written.CannonFired)
            {
                _bullets.Charged(bulletId);
            }

            foreach (var bulletId in written.CannonRefused.Distinct())
            {
                if (_bullets.StageOf(bulletId) is BulletStage.Fired or BulletStage.Hitting)
                {
                    _bullets.Refused(bulletId);
                }

                _cannonBullets.Remove(bulletId);
            }

            if (written.Cannon is { } gunAfter)
            {
                Volatile.Write(ref _gun, gunAfter);
                if (gunAfter is { Live: true, Left: > 0 })
                {
                    _gunGoneTold = false;
                }
            }
            _pendingStakes -= batch.Shots.Sum(shot => shot.Bet);
            var stakeOf = batch.Shots.ToDictionary(shot => shot.BulletId, shot => shot.Bet);
            foreach (var bulletId in written.Charged)
            {
                _bullets.Charged(bulletId);
                if (_dropWhenCharged.Remove(bulletId) && _bullets.StageOf(bulletId) == BulletStage.Charged)
                {
                    _refunds.Add(bulletId);
                    _flushNow = true;
                }
            }

            foreach (var bulletId in written.Refused.Distinct())
            {
                if (_bullets.StageOf(bulletId) is BulletStage.Fired or BulletStage.Hitting)
                {
                    _bullets.Refused(bulletId);
                    _short |= stakeOf.ContainsKey(bulletId);
                }
            }

            var multipliers = batch.Hits.GroupBy(hit => hit.BulletId).ToDictionary(group => group.Key, group => group.First());
            foreach (var @catch in written.Caught)
            {
                _bullets.Resolved(@catch.BulletId, caught: true);
                caught.Add(@catch);
            }

            // A boss's award or pop resolved its bullet too: nothing was caught.
            foreach (var bulletId in written.Awards.Select(award => award.BulletId).Concat(written.Pops.Select(pop => pop.BulletId)))
            {
                _bullets.Resolved(bulletId, caught: false);
            }

            foreach (var bulletId in written.Missed)
            {
                _bullets.Resolved(bulletId, caught: false);
                if (multipliers.TryGetValue(bulletId, out var hit) && hit.Multiplier > 0)
                {
                    release.Add(hit.FishId);
                }
            }

            foreach (var bulletId in written.Void.Distinct())
            {
                if (_bullets.StageOf(bulletId) == BulletStage.Hitting)
                {
                    _bullets.Refused(bulletId);
                }

                if (multipliers.TryGetValue(bulletId, out var hit) && hit.Multiplier > 0)
                {
                    release.Add(hit.FishId);
                }
            }

            foreach (var refund in written.Refunded)
            {
                if (_bullets.StageOf(refund.BulletId) == BulletStage.Charged)
                {
                    _bullets.Refunded(refund.BulletId);
                }

                _dropWhenCharged.Remove(refund.BulletId);
            }

            _inFlightShots = [];
            if (written.Escrow > _escrow)
            {
                _toldShort = false;
            }

            _escrow = written.Escrow;
            if (batch.Hits.Any(hit => hit.GrantsLaser > 0))
            {
                _grantPending = false;
                if (written.Granted.Count > 0)
                {
                    Volatile.Write(ref _laser, written.Granted[^1]);
                }
            }

            // Trấn Hải Thần's fins and pieces the batch WROTE (a piece another seat broke first is not among them: no frame), each its
            // 2007 with mnbi — before the catches, so a gem of the same batch comes after the pieces it followed.
            foreach (var award in written.Awards.Where(award => award.Award.Kind == BanCaAwardKind.BossItem))
            {
                frames.Add(BanCaHaiThanFrames.MiniBossItem(Seat, award.BossFishId, award.Won, award.Bet, written.Escrow, award.Award.Ordinal));
            }

            var gunLeft = _gun is { Live: true } held ? held.Left : 0;
            foreach (var @catch in caught)
            {
                if (@catch.Cannon)
                {
                    // Its shooter's copy alone with the gun's count and multiplier: another client given them throws (docs §11).
                    mine.Add(BanCaFrames.CannonCaught(Seat, @catch.FishId, @catch.Won, @catch.Bet, written.Escrow, (gunLeft, @catch.Boost)));
                    others.Add(BanCaFrames.CannonCaught(Seat, @catch.FishId, @catch.Won, @catch.Bet, written.Escrow, null));
                }
                else
                {
                    frames.AddRange(CatchFrames(@catch, written));
                }
            }

            var gunTouched = written.CannonFired.Count > 0 || batch.Hits.Any(hit => hit.Cannon);
            if (gunTouched && gunLeft > 0 && !caught.Any(@catch => @catch.Cannon))
            {
                // Free bullets resolved without a catch: the count, told to the shooter (fid 0, nothing paid).
                mine.Add(BanCaFrames.CannonCaught(Seat, 0, 0, _gun!.Bet, written.Escrow, (gunLeft, 1)));
            }

            if (gunTouched && gunLeft == 0 && !_gunGoneTold)
            {
                _gunGoneTold = true;
                gunGone = true;
            }

            foreach (var fired in written.Lasers)
            {
                var angle = _laserAngles.Remove(fired.LaserId, out var ag) ? ag : 0;
                var beam = fired.Killed.Select(victim => (victim.FishId, victim.Won)).ToList();
                frames.Add(BanCaFrames.Skill(Seat, BanCaWire.LaserSkill, angle, beam, fired.Killed.Sum(victim => victim.Won), fired.Fired ? fired.Bet : _bulletLevel, written.Escrow));
            }

            if (written.Staked + written.Won + written.RefundedAmount > 0)
            {
                frames.Add(BanCaFrames.Wallet(Seat, written.Escrow));
            }
        }

        // After the COMMIT only queued frames (rule 19): the catches first, then the wallet (docs §8.1). What came along a catch or
        // with a beam and was paid is dead; what was decided and not paid (another killed it first, the catch did not stand) lives.
        foreach (var @catch in caught)
        {
            _desk.Caught(@catch.FishId, SessionId);
        }

        var paidAlong = written.Along.Select(victim => victim.FishId).Concat(written.Lasers.SelectMany(fired => fired.Killed).Select(victim => victim.FishId)).ToHashSet();
        foreach (var fishId in paidAlong)
        {
            _desk.Caught(fishId, SessionId);
        }

        foreach (var victim in batch.Hits.SelectMany(hit => hit.Along).Concat(batch.Lasers.SelectMany(shot => shot.Beam)))
        {
            if (!paidAlong.Contains(victim.FishId))
            {
                release.Add(victim.FishId);
            }
        }

        foreach (var fishId in release)
        {
            _desk.Release(fishId, SessionId);
        }

        // The bosses' awards and pops: the desk tells them (2042, 2043) before the wallet — a jackpot's popup then counts it.
        _desk.BossesWritten(SessionId, batch, written);
        foreach (var frame in mine)
        {
            _desk.TellSession(SessionId, frame);
        }

        foreach (var frame in others)
        {
            _desk.TellOthers(frame, SessionId);
        }

        if (gunGone)
        {
            _desk.TellAll(BanCaFrames.FrogGunGone(Seat));
        }

        foreach (var frame in frames)
        {
            _desk.TellAll(frame);
        }

        return true;
    }

    /// <summary>
    /// The frames of a catch, to the whole desk (docs §7.2, §9): the king and a school's leader with the fish they took along as
    /// <c>lf</c> (an array, even empty: FishManager1993.ts:102-108); the squid with the laser it granted (<c>sid</c> 1); the bomb,
    /// then its blast (2014 <c>sid</c> 5) with the fish it killed; Trấn Hải Thần, caught by its gem, with the guards that died with it
    /// (<c>mnbi</c>, its <c>grw</c> the whole: docs/cong/go88/HOP-DONG-BAN-CA.md §4.5); every other fish its 2007 alone.
    /// </summary>
    private List<JsonObject> CatchFrames(BanCaCatch @catch, BanCaWritten written)
    {
        var along = written.Along.Where(victim => victim.CauseFishId == @catch.FishId).Select(victim => (victim.FishId, victim.Won)).ToList();
        var role = _desk.Version.HasKind(@catch.FishKind) ? _desk.Version.KindOf(@catch.FishKind).Role : FishRole.Fixed;
        switch (role)
        {
            case FishRole.KingFish or FishRole.SchoolLeader:
                return [BanCaFrames.Caught(Seat, @catch.FishId, @catch.Won, @catch.Bet, written.Escrow, along, null)];
            case FishRole.LaserSquid:
                var granted = written.Granted.Any(laser => laser.SquidFishId == @catch.FishId);
                return [BanCaFrames.Caught(Seat, @catch.FishId, @catch.Won, @catch.Bet, written.Escrow, null, granted ? BanCaWire.LaserSkill : null)];
            case FishRole.BombFish:
                return
                [
                    BanCaFrames.Caught(Seat, @catch.FishId, @catch.Won, @catch.Bet, written.Escrow),
                    BanCaFrames.Skill(Seat, BanCaWire.BombSkill, null, along, along.Sum(victim => victim.Won), @catch.Bet, written.Escrow),
                ];
            case FishRole.MiniBoss:
                return [BanCaHaiThanFrames.MiniBossCaught(Seat, @catch.FishId, @catch.Won + along.Sum(victim => victim.Won), @catch.Bet, written.Escrow, along)];
            default:
                return [BanCaFrames.Caught(Seat, @catch.FishId, @catch.Won, @catch.Bet, written.Escrow)];
        }
    }

    /// <summary>
    /// The writer ended without its batch: the seat takes no more commands, what waited is dropped (never charged), and what the
    /// seat decided for it is released at the desk.
    /// </summary>
    private void EndWriting()
    {
        lock (_lock)
        {
            _ending = true;
            _shots.Clear();
            _hits.Clear();
            _refunds.Clear();
            _lasers.Clear();
            _cannonShots.Clear();
            _short = false;
        }

        _desk.SeatWriterEnded(SessionId);
    }

    /// <summary>A batch that did not stand: every fish it decided — caught, taken along, in a beam — lives again here.</summary>
    private void ReleaseAll(BanCaBatch batch)
    {
        _desk.BossesReleased(SessionId, batch);
        foreach (var hit in batch.Hits.Where(hit => hit.Multiplier > 0))
        {
            _desk.Release(hit.FishId, SessionId);
            foreach (var victim in hit.Along)
            {
                _desk.Release(victim.FishId, SessionId);
            }
        }

        foreach (var victim in batch.Lasers.SelectMany(shot => shot.Beam))
        {
            _desk.Release(victim.FishId, SessionId);
        }
    }

    /// <summary>The batch written, again with the same content while its outcome is not known; null after every attempt.</summary>
    private async Task<BanCaWrite?> WriteAsync(BanCaBatch batch, CancellationToken stop)
    {
        var pause = FirstRetry;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await _services.Database.BoundedAsync(ct => _services.Store.WriteAsync(batch, ct), stop).ConfigureAwait(false);
            }
            catch (Exception ex) when (!stop.IsCancellationRequested && ex is not OutOfMemoryException)
            {
                if (attempt >= WriteAttempts)
                {
                    Log.NotKnown(_logger, ex, SessionId, batch.Seq, attempt);
                    return null;
                }

                Log.WritingAgain(_logger, SessionId, batch.Seq, attempt, DatabaseWork.Describe(ex));
                await Task.Delay(pause, _services.Time, stop).ConfigureAwait(false);
                pause = TimeSpan.FromTicks(Math.Min(pause.Ticks * 2, LastRetry.Ticks));
            }
        }
    }

    /// <summary>
    /// A fire found the escrow short of the room's smallest bullet: what the main account received meanwhile comes in (2037);
    /// nothing came ⇒ 205, once until the wallet grows again — its OK button leaves the room (gfPopupPrompt.ts:188-200).
    /// </summary>
    private async Task TopUpAsync(CancellationToken stop)
    {
        BanCaTopUp? topUp;
        try
        {
            topUp = await _services.Database.BoundedAsync(ct => _services.Store.TopUpAsync(SessionId, ct), stop).ConfigureAwait(false);
        }
        catch (Exception ex) when (!stop.IsCancellationRequested && ex is not OutOfMemoryException)
        {
            // Nothing to tell: the next refused fire tries again. A top-up applied without its answer shows in the next 2037.
            Log.TopUpFailed(_logger, SessionId, DatabaseWork.Describe(ex));
            return;
        }

        JsonObject frame;
        bool toEveryone;
        lock (_lock)
        {
            // The escrow as the database has it (rule 12): a top-up applied earlier whose answer was lost shows here too, when nothing
            // more came — the seat then fires again instead of being told it is short.
            if (topUp is { } answer && answer.Escrow > _escrow)
            {
                _escrow = answer.Escrow;
                _toldShort = false;
                frame = BanCaFrames.Wallet(Seat, answer.Escrow);
                toEveryone = true;
            }
            else if (!_toldShort)
            {
                _toldShort = true;
                frame = BanCaFrames.GameError(BanCaWire.Codes.NotEnoughToFire);
                toEveryone = false;
            }
            else
            {
                return;
            }
        }

        if (toEveryone)
        {
            _desk.TellAll(frame);
        }
        else
        {
            _desk.TellSession(SessionId, frame);
        }
    }

    /// <summary>Whether the seat's loop has ended (given up, refused, or stopped): a socket that sits down again gets a new seat.</summary>
    public bool IsOver => _loop.IsCompleted && _loop != Task.CompletedTask;

    /// <summary>The session is closed elsewhere (another socket's leave, the sweep): the seat stops; what waits was never charged.</summary>
    public void Stop()
    {
        lock (_lock)
        {
            _ending = true;
            _shots.Clear();
            _hits.Clear();
            _refunds.Clear();
            _short = false;
        }

        Wake();
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "Bắn Cá session {SessionId}: batch {Seq} not known after attempt {Attempt} ({Reason}); written again, the same batch")]
        public static partial void WritingAgain(ILogger logger, long sessionId, int seq, int attempt, string reason);

        [LoggerMessage(Level = LogLevel.Error, Message = "Bắn Cá session {SessionId}: batch {Seq} still not known after {Attempt} attempts; the seat stops, the sweep settles the session")]
        public static partial void NotKnown(ILogger logger, Exception exception, long sessionId, int seq, int attempt);

        [LoggerMessage(Level = LogLevel.Error, Message = "Bắn Cá session {SessionId}: the seat gave up on batch {Seq}")]
        public static partial void GaveUp(ILogger logger, long sessionId, int seq);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Bắn Cá session {SessionId}: batch {Seq} refused ({Failure}); the seat ends")]
        public static partial void Refused(ILogger logger, long sessionId, int seq, BanCaWriteFailure failure);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Bắn Cá session {SessionId}: a top-up failed ({Reason})")]
        public static partial void TopUpFailed(ILogger logger, long sessionId, string reason);
    }
}
