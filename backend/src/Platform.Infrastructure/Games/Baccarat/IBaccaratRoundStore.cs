using Games.Baccarat;

namespace Platform.Infrastructure.Games.Baccarat;

/// <summary>What a Baccarat game's driver and bet writer ask of the database; <see cref="BaccaratRoundStore"/> is the one implementation.</summary>
public interface IBaccaratRoundStore
{
    /// <summary>The client's gid: the rounds' game_id, and the game's row in game.lease and game.game_switch.</summary>
    short GameId { get; }

    Task<BaccaratLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> RenewLeaseAsync(BaccaratLease lease, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> OfferLeaseAsync(BaccaratLease lease, CancellationToken cancellationToken);

    Task<BaccaratRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken);

    Task<BaccaratRoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken);

    Task<BaccaratRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken);

    Task<BaccaratStanding> ReadStandingAsync(CancellationToken cancellationToken);

    Task<BaccaratRoundRecord?> OpenAsync(BaccaratLease lease, RoundSchedule schedule, long minimumStake, RoundDraw draw, CancellationToken cancellationToken);

    Task<BaccaratClose> CloseAsync(BaccaratLease lease, long roundId, RoundSchedule schedule, CancellationToken cancellationToken);

    Task<bool> FreezeForVoidAsync(BaccaratLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> FreezeMissedCloseAsync(BaccaratLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> SettleAsync(BaccaratLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> VoidAsync(BaccaratLease lease, long roundId, CancellationToken cancellationToken);

    Task<BaccaratBetBatchOutcome> PostBetBatchAsync(BaccaratBetBatch batch, GateLimits limits, CancellationToken cancellationToken);

    Task<BaccaratBetBatchOutcome?> ReadBetBatchFateAsync(BaccaratBetBatch batch, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>>> ReadPlayerStakesAsync(long roundId, IReadOnlyCollection<long> players, CancellationToken cancellationToken);

    Task<BaccaratPlayerStakes> ReadPlayerRoundAsync(long roundId, long playerId, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<int, long>> ReadGateTotalsAsync(long roundId, CancellationToken cancellationToken);

    /// <summary>The newest rounds that have shown their coup and were not refunded, newest first (the table's road, <c>rh2</c>).</summary>
    Task<IReadOnlyList<BaccaratRoundRecord>> ReadShownRoundsAsync(int limit, CancellationToken cancellationToken);

    Task<IReadOnlyList<PlacedBet>> ReadRoundBetsAsync(long roundId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PlacedBet>> ReadBetsAfterAsync(long roundId, long afterBetId, CancellationToken cancellationToken);
}
