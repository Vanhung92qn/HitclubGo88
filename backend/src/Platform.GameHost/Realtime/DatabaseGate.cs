namespace Platform.GameHost.Realtime;

/// <summary>
/// The one door for the database work sockets cause — the admission query, a LogIn's reads, a balance refresh
/// (docs/THIET-KE-P4.md §4.3): at most <see cref="Permits"/> queries at once, below the host's connection pool (40), so the
/// sockets can never take every connection — 5,000 of them retrying together after an outage queue here, not in the pool.
/// Waiting for a permit counts against the query's own budget (<see cref="DatabaseWork.DatabaseBudget"/>, the admission's
/// budget): past it, the query fails as if the database had not answered — the same path, the same retry.
/// </summary>
internal sealed class DatabaseGate(RealtimeMetrics metrics, TimeProvider time) : IDisposable
{
    /// <summary>Below the pool's 40: the rest is for the listener of the bus, its sender, health checks and the ledger.</summary>
    public const int Permits = 24;

    /// <summary>The background lane: the sweep and last_used_at (§4.5.4) never take a player's permit.</summary>
    public const int BackgroundPermits = 2;

    /// <summary>
    /// What the host's coalescing readers hold of the <see cref="Permits"/> at the very worst — the ONE place the sum is
    /// written; the readers' own texts and docs/THIET-KE-P4.md §4.3 quote it. A reader holds a permit for each statement
    /// in flight and for each command it left behind, until the driver returns it (8 s after it started, for statements
    /// bounded as theirs are): one a lane, and <see cref="CoalescedRead.LeftBehindALane"/> more a lane — three a lane.
    /// <list type="table">
    /// <item><term>balances (<see cref="BalanceReader"/>)</term><description>4 lanes: 4 in flight + 8 left behind = 12</description></item>
    /// <item><term>positions (<see cref="Games.TaiXiu.TaiXiuPositionReader"/>)</term><description>2 lanes: 2 in flight + 4 left behind = 6</description></item>
    /// <item><term>both</term><description>18 of the 24 — reached only while 18 connections dead without a reset are in
    /// their hands at once; 6 with every database healthy</description></item>
    /// </list>
    /// So at the very worst 6 permits are left to the door's other users — the admission, a LogIn's two reads, the chat,
    /// a session's detail and the bet history — and 18 while no statement hangs. The money is not behind this door: bets,
    /// settlements and the lease have connections the door does not count (the pool's 40, less these 24 and the 2 below).
    /// </summary>
    public const int ReadersAtWorst =
        (BalanceReader.ReadsInFlight + Games.TaiXiu.TaiXiuPositionReader.ReadsInFlight) * (1 + CoalescedRead.LeftBehindALane);

    /// <summary>
    /// The LogIns' reads of where their players stand with the card tables (SocketSession.Rooms.cs; docs/THIET-KE-P6.md
    /// §5.8), on a host that holds tables: this many of the <see cref="Permits"/> at once at the most, however many
    /// logins ask. One statement a login — the seat registry answers for one player at a time (seam 1), so these reads
    /// cannot be read together as the balances are — and after a colour switch every lobby logs in at once: without a
    /// cap they queued at the door in front of the admissions and the authentications, each holding a permit (the shape
    /// V16 run 1 measured: one more read a login, 24 of 24 at 200 logins a second; review rw1, M2). They wait for one of
    /// these lanes instead, within their own budget.
    /// </summary>
    /// <remarks>
    /// Taken from what <see cref="ReadersAtWorst"/> leaves the door's other users: of 18 while no statement hangs, and of
    /// 6 at the very worst — where 2 are then left for the admission and a LogIn's authentication. A standing read is
    /// bounded and gives its permit back at its budget (<see cref="DatabaseWork.DatabaseBudget"/>): it leaves no
    /// statement behind.
    /// </remarks>
    public const int StandingPermits = 4;

    private readonly SemaphoreSlim _permits = new(Permits, Permits);
    private readonly SemaphoreSlim _background = new(BackgroundPermits, BackgroundPermits);
    private readonly SemaphoreSlim _standing = new(StandingPermits, StandingPermits);

    /// <summary>Queries running now.</summary>
    public int InUse => Permits - _permits.CurrentCount;

    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var waiting = time.GetTimestamp();
        await _permits.WaitAsync(cancellationToken);
        metrics.GateWaited(time.GetElapsedTime(waiting));
        try
        {
            return await query(cancellationToken);
        }
        finally
        {
            _permits.Release();
        }
    }

    /// <summary>One query of background work, on its own lane; the wait counts against the caller's token like the other.</summary>
    public async Task<T> RunBackgroundAsync<T>(Func<CancellationToken, Task<T>> query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        await _background.WaitAsync(cancellationToken);
        try
        {
            return await query(cancellationToken);
        }
        finally
        {
            _background.Release();
        }
    }

    /// <summary>
    /// One read of a player's standing with the card tables: through one of the <see cref="StandingPermits"/> lanes,
    /// then through the door as any query — it holds a permit of the <see cref="Permits"/> while it runs. The wait for
    /// a lane counts against the caller's token like the wait for a permit.
    /// </summary>
    public async Task<T> RunStandingAsync<T>(Func<CancellationToken, Task<T>> query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        await _standing.WaitAsync(cancellationToken);
        try
        {
            return await RunAsync(query, cancellationToken);
        }
        finally
        {
            _standing.Release();
        }
    }

    public void Dispose()
    {
        _permits.Dispose();
        _background.Dispose();
        _standing.Dispose();
    }
}
