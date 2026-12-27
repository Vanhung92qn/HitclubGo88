using Games.BauCua;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.BauCua;

/// <summary>What Bau Cua's driver and bet writer ask of the database; <see cref="BauCuaRoundStore"/> is the one implementation.</summary>
public interface IBauCuaRoundStore
{
    /// <summary>
    /// The Bầu Cua version whose rounds these are (CLAUDE.md, a game's family and its versions): the client's gid, the rounds'
    /// game_id, and the game's row in game.lease and game.game_switch.
    /// </summary>
    short GameId { get; }

    Task<BauCuaLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> RenewLeaseAsync(BauCuaLease lease, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> OfferLeaseAsync(BauCuaLease lease, CancellationToken cancellationToken);

    Task<BauCuaRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken);

    Task<BauCuaRoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken);

    Task<BauCuaRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken);

    Task<BauCuaStanding> ReadStandingAsync(CancellationToken cancellationToken);

    Task<BauCuaRoundRecord?> OpenAsync(BauCuaLease lease, RoundSchedule schedule, long minimumStake, Dice dice, CancellationToken cancellationToken);

    /// <summary>The open with Lộc Thú's two slot reels drawn with the dice (none for the classic).</summary>
    Task<BauCuaRoundRecord?> OpenAsync(BauCuaLease lease, RoundSchedule schedule, long minimumStake, Dice dice, BauCuaReels? reels, CancellationToken cancellationToken);

    /// <summary>
    /// The open with the version's six-digit lucky number too (Bầu Cua Mini 4012, V910): <paramref name="jackpotTicket"/> is given exactly
    /// when the version draws one, and the round keeps it as it keeps its schedule.
    /// </summary>
    Task<BauCuaRoundRecord?> OpenAsync(
        BauCuaLease lease, RoundSchedule schedule, long minimumStake, Dice dice, BauCuaReels? reels, int? jackpotTicket, CancellationToken cancellationToken);

    Task<bool> CloseAsync(BauCuaLease lease, long roundId, CancellationToken cancellationToken);

    /// <summary>The close deciding the version's jackpot in its transaction (docs/THIET-KE-HU.md model A); null: the plain close.</summary>
    Task<BauCuaClose> CloseAsync(BauCuaLease lease, long roundId, JackpotClose? jackpot, CancellationToken cancellationToken);

    Task<bool> FreezeForVoidAsync(BauCuaLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> FreezeMissedCloseAsync(BauCuaLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> SettleAsync(BauCuaLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> VoidAsync(BauCuaLease lease, long roundId, CancellationToken cancellationToken);

    Task<BauCuaBetBatchOutcome> PostBetBatchAsync(BauCuaBetBatch batch, GateLimits limits, CancellationToken cancellationToken);

    Task<BauCuaBetBatchOutcome?> ReadBetBatchFateAsync(BauCuaBetBatch batch, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>>> ReadPlayerStakesAsync(long roundId, IReadOnlyCollection<long> players, CancellationToken cancellationToken);

    Task<BauCuaPlayerStakes> ReadPlayerRoundAsync(long roundId, long playerId, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<int, long>> ReadGateTotalsAsync(long roundId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PlacedBet>> ReadRoundBetsAsync(long roundId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PlacedBet>> ReadBetsAfterAsync(long roundId, long afterBetId, CancellationToken cancellationToken);
}
