using Games.Roulette;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.Roulette;

/// <summary>What a Roulette game's driver and bet writer ask of the database; <see cref="RouletteRoundStore"/> is the one implementation.</summary>
public interface IRouletteRoundStore
{
    /// <summary>The client's gid: the rounds' game_id, and the game's row in game.lease and game.game_switch.</summary>
    short GameId { get; }

    Task<RouletteLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> RenewLeaseAsync(RouletteLease lease, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> OfferLeaseAsync(RouletteLease lease, CancellationToken cancellationToken);

    Task<RouletteRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken);

    Task<RouletteRoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken);

    Task<RouletteRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken);

    Task<RouletteStanding> ReadStandingAsync(CancellationToken cancellationToken);

    Task<RouletteRoundRecord?> OpenAsync(RouletteLease lease, RoundSchedule schedule, long minimumStake, CancellationToken cancellationToken);

    Task<RouletteClose> CloseAsync(RouletteLease lease, long roundId, CancellationToken cancellationToken);

    /// <summary>The close, deciding the game's jackpot in its transaction when <paramref name="jackpot"/> is given (what the virtual table showed by the close): null while the jackpot does not run.</summary>
    Task<RouletteClose> CloseAsync(RouletteLease lease, long roundId, JackpotClose? jackpot, CancellationToken cancellationToken);

    Task<bool> FreezeForVoidAsync(RouletteLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> FreezeMissedCloseAsync(RouletteLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> SettleAsync(RouletteLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> VoidAsync(RouletteLease lease, long roundId, CancellationToken cancellationToken);

    Task<RouletteBetBatchOutcome> PostBetBatchAsync(RouletteBetBatch batch, GateLimits limits, CancellationToken cancellationToken);

    Task<RouletteBetBatchOutcome?> ReadBetBatchFateAsync(RouletteBetBatch batch, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>>> ReadPlayerStakesAsync(long roundId, IReadOnlyCollection<long> players, CancellationToken cancellationToken);

    /// <summary>Takes back all a player has in the round: the client's <c>cancel-bet</c>. Resend one whose outcome was not known with the same request id.</summary>
    Task<RouletteCancelOutcome> CancelBetsAsync(RouletteCancelRequest request, CancellationToken cancellationToken);

    Task<RoulettePlayerStakes> ReadPlayerRoundAsync(long roundId, long playerId, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<int, long>> ReadGateTotalsAsync(long roundId, CancellationToken cancellationToken);

    /// <summary>Where the ball landed in the newest settled rounds, newest first (the table's road <c>rh</c>, its hot and cold numbers <c>hc</c>).</summary>
    Task<IReadOnlyList<int>> ReadResultsAsync(int limit, CancellationToken cancellationToken);

    /// <summary>The newest settled rounds as the road and the statistics draw them, newest first.</summary>
    Task<IReadOnlyList<RouletteRoadRow>> ReadRoadAsync(int limit, CancellationToken cancellationToken);

    Task<IReadOnlyList<PlacedBet>> ReadRoundBetsAsync(long roundId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PlacedBet>> ReadBetsAfterAsync(long roundId, long afterBetId, CancellationToken cancellationToken);
}
