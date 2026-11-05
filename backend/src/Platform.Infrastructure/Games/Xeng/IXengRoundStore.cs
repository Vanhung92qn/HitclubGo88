using Games.Xeng;

namespace Platform.Infrastructure.Games.Xeng;

/// <summary>What a Xeng game's driver and bet writer ask of the database; <see cref="XengRoundStore"/> is the one implementation.</summary>
public interface IXengRoundStore
{
    /// <summary>The client's gid: the rounds' game_id, and the game's row in game.lease and game.game_switch.</summary>
    short GameId { get; }

    Task<XengLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> RenewLeaseAsync(XengLease lease, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> OfferLeaseAsync(XengLease lease, CancellationToken cancellationToken);

    Task<XengRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken);

    Task<XengRoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken);

    Task<XengRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken);

    Task<XengStanding> ReadStandingAsync(CancellationToken cancellationToken);

    Task<XengRoundRecord?> OpenAsync(XengLease lease, RoundSchedule schedule, long minimumStake, CancellationToken cancellationToken);

    /// <summary>The close: the result, the levers, and the settlement and end the result needs under <paramref name="schedule"/>.</summary>
    Task<XengClose> CloseAsync(XengLease lease, long roundId, RoundSchedule schedule, CancellationToken cancellationToken);

    Task<bool> FreezeForVoidAsync(XengLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> FreezeMissedCloseAsync(XengLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> SettleAsync(XengLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> VoidAsync(XengLease lease, long roundId, CancellationToken cancellationToken);

    Task<XengBetBatchOutcome> PostBetBatchAsync(XengBetBatch batch, GateLimits limits, CancellationToken cancellationToken);

    Task<XengBetBatchOutcome?> ReadBetBatchFateAsync(XengBetBatch batch, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>>> ReadPlayerStakesAsync(long roundId, IReadOnlyCollection<long> players, CancellationToken cancellationToken);

    /// <summary>What one player holds in a round, gate by gate: their <c>pbd</c>.</summary>
    Task<IReadOnlyDictionary<int, long>> ReadPlayerRoundAsync(long roundId, long playerId, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<int, long>> ReadGateTotalsAsync(long roundId, CancellationToken cancellationToken);

    /// <summary>The results of the newest settled rounds, newest first (the table's history strip <c>rh</c>, the light's rest <c>p</c>).</summary>
    Task<IReadOnlyList<RoundResult>> ReadResultsAsync(int limit, CancellationToken cancellationToken);

    Task<IReadOnlyList<PlacedBet>> ReadRoundBetsAsync(long roundId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PlacedBet>> ReadBetsAfterAsync(long roundId, long afterBetId, CancellationToken cancellationToken);
}
