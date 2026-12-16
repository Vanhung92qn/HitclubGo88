using Games.Aviator;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.Aviator;

/// <summary>What Aviator's driver and commands ask of the database; <see cref="AviatorRoundStore"/> is the one implementation.</summary>
public interface IAviatorRoundStore
{
    /// <summary>The client's gid: the rounds' game_id, and the game's row in game.lease and game.game_switch.</summary>
    short GameId { get; }

    Task<AviatorLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> RenewLeaseAsync(AviatorLease lease, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> OfferLeaseAsync(AviatorLease lease, CancellationToken cancellationToken);

    Task<AviatorRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken);

    Task<AviatorRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken);

    Task<AviatorRoundView?> ReadLatestViewAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<AviatorBetRow>> ReadRoundBetsAsync(long roundId, CancellationToken cancellationToken);

    /// <summary>A player's bets of a round, by panel, with their automatic rates.</summary>
    Task<IReadOnlyList<AviatorOwnBet>> ReadOwnBetsAsync(long roundId, long playerId, CancellationToken cancellationToken);

    Task<AviatorRoundRecord?> OpenAsync(AviatorLease lease, RoundSchedule schedule, long scriptSeed, CancellationToken cancellationToken);

    Task<bool> CloseAsync(AviatorLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> FlyAsync(AviatorLease lease, long roundId, AviatorFlightDraw draw, CancellationToken cancellationToken);

    /// <summary>The take-off deciding the game's jackpot ask, <paramref name="jackpot"/> what the virtual table showed (null: no jackpot).</summary>
    Task<bool> FlyAsync(AviatorLease lease, long roundId, AviatorFlightDraw draw, JackpotClose? jackpot, CancellationToken cancellationToken);

    Task<bool> FreezeAbsentAsync(AviatorLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> FreezeForDrainAsync(AviatorLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> SettleAsync(AviatorLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> VoidAsync(AviatorLease lease, long roundId, CancellationToken cancellationToken);

    Task<long?> ReadBettingRoundAsync(CancellationToken cancellationToken);

    Task<AviatorBetOutcome> PlaceBetAsync(AviatorBetRequest request, long roundId, CancellationToken cancellationToken);

    Task<AviatorCashOutOutcome> CashOutAsync(long playerId, int panel, CancellationToken cancellationToken);

    Task<IReadOnlyList<AviatorAutoPaid>> PayDueAutoCashOutsAsync(long roundId, CancellationToken cancellationToken);

    Task<AviatorAutoFate> SetAutoRateAsync(long playerId, int panel, int? rate, CancellationToken cancellationToken);
}
