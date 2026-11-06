namespace Games.BanCa;

/// <summary>Where a bullet is in its life (docs/THIET-KE-BAN-CA.md §2.5).</summary>
public enum BulletStage
{
    /// <summary>Taken from the player's fire (2005); its bet is in the batch being written, not yet charged.</summary>
    Fired,

    /// <summary>Its bet is charged (its batch committed); it may still hit.</summary>
    Charged,

    /// <summary>A hit (2007) was decided for it; the batch that writes the result is not committed yet.</summary>
    Hitting,

    /// <summary>It hit a fish and did not catch it: done, nothing paid.</summary>
    Missed,

    /// <summary>It caught its fish: done, paid.</summary>
    Caught,

    /// <summary>The client dropped it unflown (a resync, a leave, a lost socket): its bet came back.</summary>
    Refunded,

    /// <summary>Its bet could not be charged (not enough money, or its batch failed): it never existed for money.</summary>
    Refused,
}

/// <summary>Why a fire is not taken: no money moves for it, and a hit of that bullet will count for nothing.</summary>
public enum FireRefusal
{
    None,

    /// <summary>The bullet id is known already (the client's ids are its clock's milliseconds, one per shot).</summary>
    Duplicate,

    /// <summary>More bullets in flight than the client can have (20) and a margin.</summary>
    TooMany,

    /// <summary>Faster than any client fires (a tap every ~40 ms, gfTouchListener.ts:56-58).</summary>
    TooFast,

    /// <summary>A bullet level the room does not offer.</summary>
    BadBet,
}

/// <summary>
/// A seat's bullets, in memory: the rules of their life, so that a bullet resolves exactly once — missed, caught or refunded —
/// and a hit counts only for a bullet whose bet is charged, or charged in the same batch as the hit. The database holds the
/// same facts under constraints (one row per bullet, one resolution, one catch per fish); this book is what the seat decides
/// with before writing. It is never the truth about money (CLAUDE.md rule 12): a batch's outcome comes back to it, failures
/// included.
/// </summary>
public sealed class BulletBook
{
    /// <summary>The client holds at most 20 of its bullets in flight (gfBaseConfig.ts:85); hits and charges lag a little.</summary>
    public const int MostInFlight = 24;

    /// <summary>The fastest a genuine client fires over time: taps ~40 ms apart, a margin under it — one fire earned per this.</summary>
    public const long LeastGapMs = 25;

    /// <summary>
    /// Fires taken at once: the network bunches a client's frames, and the server sees them when they come — a pace measured
    /// fire by fire on the server's clock would drop genuine fires (drawn by the client, never charged, their hits void).
    /// </summary>
    public const int PaceBurst = 10;

    /// <summary>Resolved bullets kept to recognise a late repeat; older repeats meet the database's key instead.</summary>
    private const int Remembered = 4_096;

    private readonly Dictionary<long, Bullet> _bullets = [];
    private readonly Queue<long> _resolved = new();
    private long _paceCreditMs = PaceBurst * LeastGapMs;
    private long _paceAtMs = long.MinValue;

    /// <summary>Bullets still able to hit or be refunded: fired, charged or hitting.</summary>
    public int InFlight { get; private set; }

    /// <summary>Takes a fire of <paramref name="bulletId"/> at <paramref name="bet"/>, if a genuine client could have sent it.</summary>
    public FireRefusal Fire(long bulletId, long bet, long atMs, RoomRules room)
    {
        ArgumentNullException.ThrowIfNull(room);
        if (!room.Offers(bet))
        {
            return FireRefusal.BadBet;
        }

        if (_bullets.ContainsKey(bulletId))
        {
            return FireRefusal.Duplicate;
        }

        if (InFlight >= MostInFlight)
        {
            return FireRefusal.TooMany;
        }

        // A bucket: the time since the last fire earns credit, up to a burst; a fire spends one gap of it.
        var credit = _paceAtMs == long.MinValue
            ? _paceCreditMs
            : Math.Min(PaceBurst * LeastGapMs, _paceCreditMs + Math.Max(0, atMs - _paceAtMs));
        if (credit < LeastGapMs)
        {
            return FireRefusal.TooFast;
        }

        _paceCreditMs = credit - LeastGapMs;
        _paceAtMs = atMs;
        _bullets[bulletId] = new Bullet(bet, BulletStage.Fired);
        InFlight++;
        return FireRefusal.None;
    }

    /// <summary>
    /// A hit of <paramref name="bulletId"/>: its bet when the bullet may still hit (fired in the batch being written, or
    /// charged), and the bullet is now <see cref="BulletStage.Hitting"/>; null for an unknown, refused or finished bullet —
    /// a second hit of one bullet counts for nothing.
    /// </summary>
    public long? Hit(long bulletId)
    {
        if (!_bullets.TryGetValue(bulletId, out var bullet) || bullet.Stage is not (BulletStage.Fired or BulletStage.Charged))
        {
            return null;
        }

        bullet.Stage = BulletStage.Hitting;
        return bullet.Bet;
    }

    public BulletStage? StageOf(long bulletId) => _bullets.TryGetValue(bulletId, out var bullet) ? bullet.Stage : null;

    /// <summary>Its batch charged the bet. A bullet already hitting stays so: its hit is in the same batch or the next.</summary>
    public void Charged(long bulletId)
    {
        var bullet = Get(bulletId);
        if (bullet.Stage == BulletStage.Fired)
        {
            bullet.Stage = BulletStage.Charged;
        }
        else if (bullet.Stage != BulletStage.Hitting)
        {
            throw new InvalidOperationException($"Bullet {bulletId} charged while {bullet.Stage}.");
        }
    }

    /// <summary>Its batch could not charge the bet: the bullet never existed for money, and neither did its hit.</summary>
    public void Refused(long bulletId) => Finish(bulletId, BulletStage.Refused, BulletStage.Fired, BulletStage.Hitting);

    /// <summary>The batch with its hit committed: caught, or missed (a catch another player wrote first is a miss).</summary>
    public void Resolved(long bulletId, bool caught) => Finish(bulletId, caught ? BulletStage.Caught : BulletStage.Missed, BulletStage.Hitting);

    /// <summary>The batch with its hit failed: the bullet may hit again, as before the hit.</summary>
    public void HitUndone(long bulletId, bool charged)
    {
        var bullet = Get(bulletId);
        if (bullet.Stage != BulletStage.Hitting)
        {
            throw new InvalidOperationException($"Bullet {bulletId} undone while {bullet.Stage}.");
        }

        bullet.Stage = charged ? BulletStage.Charged : BulletStage.Fired;
    }

    /// <summary>
    /// The bullets the client has just dropped unflown — charged and not hitting — to refund. They stay counted in flight
    /// until <see cref="Refunded"/>, so that a refund in doubt holds them.
    /// </summary>
    public IReadOnlyList<(long BulletId, long Bet)> Refundable() =>
        [.. _bullets.Where(pair => pair.Value.Stage == BulletStage.Charged).Select(pair => (pair.Key, pair.Value.Bet))];

    public void Refunded(long bulletId) => Finish(bulletId, BulletStage.Refunded, BulletStage.Charged);

    private Bullet Get(long bulletId) =>
        _bullets.TryGetValue(bulletId, out var bullet) ? bullet : throw new InvalidOperationException($"No bullet {bulletId}.");

    private void Finish(long bulletId, BulletStage end, params BulletStage[] from)
    {
        var bullet = Get(bulletId);
        if (!from.Contains(bullet.Stage))
        {
            throw new InvalidOperationException($"Bullet {bulletId} cannot go from {bullet.Stage} to {end}.");
        }

        bullet.Stage = end;
        InFlight--;
        _resolved.Enqueue(bulletId);
        while (_resolved.Count > Remembered)
        {
            _bullets.Remove(_resolved.Dequeue());
        }
    }

    private sealed class Bullet(long bet, BulletStage stage)
    {
        public long Bet { get; } = bet;

        public BulletStage Stage { get; set; } = stage;
    }
}
