using Games.Sicbo;

namespace Platform.Infrastructure.Games.Sicbo;

/// <summary>What Sicbo's driver and bet writer ask of the database; <see cref="SicboRoundStore"/> is the one implementation.</summary>
public interface ISicboRoundStore
{
    /// <summary>The canonical game id of the version whose rounds this store keeps (<see cref="SicboVariants"/>).</summary>
    short GameId { get; }

    Task<SicboLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> RenewLeaseAsync(SicboLease lease, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> OfferLeaseAsync(SicboLease lease, CancellationToken cancellationToken);

    Task<SicboRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken);

    Task<SicboRoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken);

    Task<SicboRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken);

    Task<SicboStanding> ReadStandingAsync(CancellationToken cancellationToken);

    Task<SicboRoundRecord?> OpenAsync(SicboLease lease, RoundSchedule schedule, long minimumStake, RoundDraw draw, CancellationToken cancellationToken);

    Task<SicboClose> CloseAsync(SicboLease lease, long roundId, RoundSchedule schedule, CancellationToken cancellationToken);

    Task<bool> FreezeForVoidAsync(SicboLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> FreezeMissedCloseAsync(SicboLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> SettleAsync(SicboLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> VoidAsync(SicboLease lease, long roundId, CancellationToken cancellationToken);

    Task<SicboBetBatchOutcome> PostBetBatchAsync(SicboBetBatch batch, GateLimits limits, CancellationToken cancellationToken);

    Task<SicboBetBatchOutcome?> ReadBetBatchFateAsync(SicboBetBatch batch, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>>> ReadPlayerStakesAsync(long roundId, IReadOnlyCollection<long> players, CancellationToken cancellationToken);

    Task<SicboPlayerStakes> ReadPlayerRoundAsync(long roundId, long playerId, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<int, long>> ReadGateTotalsAsync(long roundId, CancellationToken cancellationToken);

    /// <summary>
    /// The gates "Tụ Phú Quý" raised in the round, ascending; empty for a version that raises none. Read from what the close
    /// wrote and never redrawn, so a host that restarts mid-round settles and tells the gates the round already has.
    /// </summary>
    Task<IReadOnlyList<RaisedGate>> ReadRichGatesAsync(long roundId, CancellationToken cancellationToken);

    Task<IReadOnlyList<SicboRoundRecord>> ReadShownRoundsAsync(int limit, CancellationToken cancellationToken);

    Task<IReadOnlyList<PlacedBet>> ReadRoundBetsAsync(long roundId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PlacedBet>> ReadBetsAfterAsync(long roundId, long afterBetId, CancellationToken cancellationToken);

    Task<IReadOnlyList<SicboBot>> ReadBotsAsync(CancellationToken cancellationToken);

    /// <summary>The crowd's names (kind 3, no test account, no game's pool), by id: the virtual table's guests once Crowd:Uses names Sicbo's.</summary>
    Task<IReadOnlyList<SicboCrowdName>> ReadCrowdNamesAsync(CancellationToken cancellationToken);
}
