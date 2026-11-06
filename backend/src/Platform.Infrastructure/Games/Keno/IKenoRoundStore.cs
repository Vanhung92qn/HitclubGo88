using Games.Keno;

namespace Platform.Infrastructure.Games.Keno;

/// <summary>What a Keno game's driver, bet writer and narrator ask of the database; <see cref="KenoRoundStore"/> is the one implementation.</summary>
public interface IKenoRoundStore
{
    /// <summary>The client's gid: the rounds' game_id, and the game's row in game.lease and game.game_switch.</summary>
    short GameId { get; }

    Task<KenoLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> RenewLeaseAsync(KenoLease lease, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> OfferLeaseAsync(KenoLease lease, CancellationToken cancellationToken);

    Task<KenoRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken);

    Task<KenoRoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken);

    Task<KenoRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken);

    Task<KenoStanding> ReadStandingAsync(CancellationToken cancellationToken);

    Task<KenoRoundRecord?> OpenAsync(KenoLease lease, RoundSchedule schedule, long minimumStake, CancellationToken cancellationToken);

    Task<KenoClose> CloseAsync(KenoLease lease, long roundId, CancellationToken cancellationToken);

    /// <summary>The close deciding the round's jackpot asks, with what the virtual table showed (docs/THIET-KE-KENO.md §4.15); null: the jackpots are off.</summary>
    Task<KenoClose> CloseAsync(KenoLease lease, long roundId, KenoJackpotClose? jackpot, CancellationToken cancellationToken);

    Task<bool> FreezeForVoidAsync(KenoLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> FreezeMissedCloseAsync(KenoLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> SettleAsync(KenoLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> VoidAsync(KenoLease lease, long roundId, CancellationToken cancellationToken);

    Task<KenoBetBatchOutcome> PostBetBatchAsync(KenoBetBatch batch, GateLimits limits, CancellationToken cancellationToken);

    Task<KenoBetBatchOutcome?> ReadBetBatchFateAsync(KenoBetBatch batch, CancellationToken cancellationToken);

    /// <summary>Buys an order of tickets: the client's <c>bet-number-request</c>. Resend one whose outcome was not known with the same request id.</summary>
    Task<KenoTicketOutcome> BuyTicketsAsync(KenoTicketRequest request, GateLimits limits, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>>> ReadPlayerStakesAsync(long roundId, IReadOnlyCollection<long> players, CancellationToken cancellationToken);

    Task<KenoPlayerRound> ReadPlayerRoundAsync(long roundId, long playerId, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<int, long>> ReadGateTotalsAsync(long roundId, CancellationToken cancellationToken);

    /// <summary>Every ticket of a round, in purchase order.</summary>
    Task<IReadOnlyList<PlacedTicket>> ReadRoundTicketsAsync(long roundId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PlacedBet>> ReadRoundBetsAsync(long roundId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PlacedBet>> ReadBetsAfterAsync(long roundId, long afterBetId, CancellationToken cancellationToken);

    /// <summary>The balls of the newest settled rounds, newest first: the road (<c>rh</c>), the previous result (<c>lhr</c>), hot and cold (<c>hc</c>), the statistics.</summary>
    Task<IReadOnlyList<Draw>> ReadResultsAsync(int limit, CancellationToken cancellationToken);

    /// <summary>A player's saved sets of numbers, newest first, at most <paramref name="limit"/>.</summary>
    Task<IReadOnlyList<IReadOnlyList<int>>> ReadSavedSetsAsync(long playerId, int limit, CancellationToken cancellationToken);
}
