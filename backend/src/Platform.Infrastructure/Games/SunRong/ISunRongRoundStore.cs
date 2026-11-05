using Games.SunRong;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.SunRong;

/// <summary>What Sun Rồng's driver, narrator and commands ask of the database; <see cref="SunRongRoundStore"/> is the one implementation.</summary>
public interface ISunRongRoundStore
{
    /// <summary>The client's gid: the rounds' game_id, and the game's row in game.lease and game.game_switch.</summary>
    short GameId { get; }

    Task<SunRongLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> RenewLeaseAsync(SunRongLease lease, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> OfferLeaseAsync(SunRongLease lease, CancellationToken cancellationToken);

    Task<SunRongRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken);

    Task<SunRongRoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken);

    Task<SunRongRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken);

    Task<SunRongStanding> ReadStandingAsync(CancellationToken cancellationToken);

    Task<SunRongRoundRecord?> OpenAsync(SunRongLease lease, RoundSchedule schedule, long minimumStake, long maximumStake, CancellationToken cancellationToken);

    /// <summary>
    /// Closes betting and writes the turn: <paramref name="drawn"/>, the wheel's own, unless a lever or the jackpot lays another; with
    /// <paramref name="jackpot"/> (the game's jackpot running) the round adds to the pool and its ask is decided.
    /// </summary>
    Task<SunRongClose> CloseAsync(SunRongLease lease, long roundId, Spin drawn, RoundSchedule schedule, JackpotClose? jackpot, CancellationToken cancellationToken);

    Task<bool> FreezeForVoidAsync(SunRongLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> FreezeMissedCloseAsync(SunRongLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> SettleAsync(SunRongLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> VoidAsync(SunRongLease lease, long roundId, CancellationToken cancellationToken);

    Task<SunRongBetOutcome> PlaceBetAsync(SunRongBetRequest request, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<int, long>> ReadPlayerStakesAsync(long roundId, long playerId, CancellationToken cancellationToken);

    Task<SunRongTableMoney> ReadTableMoneyAsync(long roundId, CancellationToken cancellationToken);

    Task<IReadOnlyList<SunRongPosition>> ReadPositionsAsync(long roundId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PlacedBet>> ReadRoundBetsAsync(long roundId, CancellationToken cancellationToken);
}
