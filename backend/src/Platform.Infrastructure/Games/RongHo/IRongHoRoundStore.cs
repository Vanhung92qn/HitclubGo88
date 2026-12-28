using Games.RongHo;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.RongHo;

/// <summary>What Rồng Hổ's driver and bet writer ask of the database; <see cref="RongHoRoundStore"/> is the one implementation.</summary>
public interface IRongHoRoundStore
{
    /// <summary>The client's gid: the rounds' game_id, and the game's row in game.lease and game.game_switch.</summary>
    short GameId { get; }

    Task<RongHoLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> RenewLeaseAsync(RongHoLease lease, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> OfferLeaseAsync(RongHoLease lease, CancellationToken cancellationToken);

    Task<RongHoRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken);

    Task<RongHoRoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken);

    Task<RongHoRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken);

    Task<RongHoStanding> ReadStandingAsync(CancellationToken cancellationToken);

    Task<RongHoRoundRecord?> OpenAsync(
        RongHoLease lease,
        RoundSchedule schedule,
        long minimumStake,
        Coup coup,
        SlotGems? gems,
        RoundCommitment? commitment,
        CancellationToken cancellationToken);

    Task<bool> CloseAsync(RongHoLease lease, long roundId, CancellationToken cancellationToken);

    /// <summary>The close deciding the game's jackpot ask in its transaction (model A): what the virtual table showed goes with it.</summary>
    Task<RongHoClose> CloseAsync(RongHoLease lease, long roundId, JackpotClose? jackpot, CancellationToken cancellationToken);

    Task<bool> FreezeForVoidAsync(RongHoLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> FreezeMissedCloseAsync(RongHoLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> SettleAsync(RongHoLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> VoidAsync(RongHoLease lease, long roundId, CancellationToken cancellationToken);

    Task<RongHoBetBatchOutcome> PostBetBatchAsync(RongHoBetBatch batch, GateLimits limits, CancellationToken cancellationToken);

    Task<RongHoBetBatchOutcome?> ReadBetBatchFateAsync(RongHoBetBatch batch, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>>> ReadPlayerStakesAsync(long roundId, IReadOnlyCollection<long> players, CancellationToken cancellationToken);

    Task<RongHoPlayerStakes> ReadPlayerRoundAsync(long roundId, long playerId, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<int, long>> ReadGateTotalsAsync(long roundId, CancellationToken cancellationToken);

    /// <summary>
    /// The newest rounds that have shown their cards and were not refunded, newest first: the table's road (<c>rh</c>) and
    /// the key of the round before this one (<c>lMd5</c>).
    /// </summary>
    Task<IReadOnlyList<RongHoRoundRecord>> ReadShownRoundsAsync(int limit, CancellationToken cancellationToken);

    Task<IReadOnlyList<PlacedBet>> ReadRoundBetsAsync(long roundId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PlacedBet>> ReadBetsAfterAsync(long roundId, long afterBetId, CancellationToken cancellationToken);
}
