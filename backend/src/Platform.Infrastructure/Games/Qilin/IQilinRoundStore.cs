using Games.Qilin;

namespace Platform.Infrastructure.Games.Qilin;

/// <summary>What Kỳ Lân's driver, narrator and commands ask of the database; <see cref="QilinRoundStore"/> is the one implementation.</summary>
public interface IQilinRoundStore
{
    /// <summary>The client's gid: the rounds' game_id, and the game's row in game.lease and game.game_switch.</summary>
    short GameId { get; }

    Task<QilinLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> RenewLeaseAsync(QilinLease lease, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> OfferLeaseAsync(QilinLease lease, CancellationToken cancellationToken);

    Task<QilinRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken);

    Task<QilinRoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken);

    Task<QilinRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken);

    Task<QilinStanding> ReadStandingAsync(CancellationToken cancellationToken);

    Task<QilinRoundRecord?> OpenAsync(QilinLease lease, RoundSchedule schedule, long minimumStake, long maximumStake, CancellationToken cancellationToken);

    /// <summary>Closes betting and writes the throw: <paramref name="dice"/> walked from the round's start, the minislot's <paramref name="gems"/>.</summary>
    Task<QilinClose> CloseAsync(QilinLease lease, long roundId, Dice dice, SlotGems gems, RoundSchedule schedule, CancellationToken cancellationToken);

    Task<bool> FreezeForVoidAsync(QilinLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> FreezeMissedCloseAsync(QilinLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> SettleAsync(QilinLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> VoidAsync(QilinLease lease, long roundId, CancellationToken cancellationToken);

    Task<QilinBetOutcome> PlaceBetAsync(QilinBetRequest request, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<int, long>> ReadPlayerStakesAsync(long roundId, long playerId, CancellationToken cancellationToken);

    Task<QilinTableMoney> ReadTableMoneyAsync(long roundId, CancellationToken cancellationToken);

    Task<IReadOnlyList<QilinPosition>> ReadPositionsAsync(long roundId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PlacedBet>> ReadRoundBetsAsync(long roundId, CancellationToken cancellationToken);
}
