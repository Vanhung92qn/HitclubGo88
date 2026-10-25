using Platform.Core.Ledger;

namespace Platform.GameHost.Realtime;

/// <summary>
/// The players' balances as the lobbies ask for them — a LogIn's read, a cmd 310 — read together when they ask together
/// (<see cref="CoalescingReader{TKey, TValue}"/>): at every new round, at every close and at every reveal the whole house
/// asks at the same instant (docs/THIET-KE-P4.md §4.6). One read an ask, 10,000 lobbies held all 24 permits of the
/// database door for a second, three times a round, and waited 0.7 s for their balance at the median (V16 run 2,
/// docs/NHAT-KY.md).
/// </summary>
/// <remarks>
/// The two numbers, from the door (<see cref="DatabaseGate.Permits"/> = 24, below a pool of 40; docs/THIET-KE-P4.md §4.3)
/// and from what was measured (BalanceReadBenchmarkTests; docs/NHAT-KY.md, 2026-10-10):
/// <list type="bullet">
/// <item><see cref="ReadsInFlight"/> = 4. A read in flight holds one permit and one connection, so the balances hold 4
///   of the 24 however many lobbies ask — and 8 more at the very worst, of commands left behind at a read's budget
///   (<see cref="CoalescedRead.PermitsAtWorst"/>: 12). What that leaves the socket openings, the LogIns' authentication
///   and the games' requests is written once, at the door, for every reader of the host together
///   (<see cref="DatabaseGate.ReadersAtWorst"/>: 18 of the 24 at the very worst, with the positions' reader); the pool's
///   sum is unchanged — these reads were inside the 24 before.
///   Not 2: with the pool's workers asleep, telling an ask its answer wakes one — some 10 us an ask — and two lanes
///   could not tell a herd as fast as it asked: 10,000 asks at once waited 64-123 ms at p99 inside the reader, four
///   lanes 11-34 ms (25,000: 135-172 against 20-34). Not 8: in a herd on a busy pool four lanes already answer as fast
///   as eight (p99 20-25 ms from ask to answer delivered), and each lane that finds an ask alone sends a statement for
///   it — two lanes 620 statements for 10,000 asks, four 1,400-1,800, eight 5,100-5,400, half of one read an ask.</item>
/// <item><see cref="PlayersPerRead"/> = 1,000. A statement's price is its players': some 3 to 6 us each, and 0.6 ms
///   for the statement — 3-6 ms for 1,000, 33-62 ms for 10,000, during which none of its asks is answered. A larger read
///   buys under a tenth in throughput (160-175 players a millisecond a lane from 500 players up; four lanes 560) and is a
///   larger thing to fail or to hang; 1,000 is the size this read already runs at for the lobbies' resync
///   (<see cref="LobbyPush.ResyncBatch"/>). At the host's cap of 25,000 sockets a herd all at once is 25 reads: 45 ms of
///   statements on four lanes.</item>
/// </list>
/// </remarks>
internal sealed class BalanceReader(ILedgerAccounts ledger, DatabaseWork database, RealtimeMetrics metrics, TimeProvider time, ILogger<BalanceReader> logger)
    : CoalescingReader<long, PlayerBalances>("Balances", PlayersPerRead, ReadsInFlight, database, time, logger)
{
    /// <summary>Players in one read at most.</summary>
    public const int PlayersPerRead = 1_000;

    /// <summary>Reads at once at most: the permits of the database door the balances' lanes may hold.</summary>
    public const int ReadsInFlight = 4;

    /// <summary>Main and safe of each player with their positions, one snapshot for them all (<see cref="ILedgerAccounts.ReadPlayerBalancesAsync"/>).</summary>
    protected override async Task<IReadOnlyDictionary<long, PlayerBalances>> ReadAsync(IReadOnlyList<long> keys, CancellationToken cancellationToken) =>
        (await ledger.ReadPlayerBalancesAsync(keys, cancellationToken)).ToDictionary(balances => balances.PlayerId);

    /// <summary>
    /// A player with one account of its two fails the whole statement (<see cref="LedgerInvariantViolationException"/>):
    /// its own LogIn must fail for it, not those of the players read with it.
    /// </summary>
    protected override bool IsOneKeysOwn(Exception failure) => failure is LedgerInvariantViolationException;

    /// <summary>Every player has both accounts from sign-up (one transaction): a missing one is a broken invariant, never a 0.</summary>
    protected override Exception Unanswered(long key) => new InvalidOperationException($"Player {key} has no ledger accounts.");

    protected override void Reading(int keys) => metrics.BalancesRead(keys);

    protected override void ReadReturned(TimeSpan took) => metrics.BalanceReadReturned(took);

    protected override void ReadLeftBehind() => metrics.BalanceReadLeftBehind();

    protected override void Asked(string outcome, TimeSpan waited) => metrics.BalanceAsked(outcome, waited);
}
