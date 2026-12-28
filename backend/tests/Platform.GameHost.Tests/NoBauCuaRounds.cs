using Games.BauCua;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.BauCua.Bonus;
using Platform.GameHost.Games.BauCua.FourReels;
using Platform.GameHost.Games.BauCua.Mini;
using Platform.Infrastructure.Games.BauCua;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.GameHost.Tests;

/// <summary>
/// A game host without a database, as the tests run it: every Bầu Cua version's store replaced by one of no round — under the
/// version's key, as the host registers its own (BauCuaHosting) — in ONE line of the host's setup.
/// </summary>
internal static class NoBauCua
{
    /// <summary>The family's versions as every host registers them: their gids.</summary>
    public static IReadOnlyList<short> Versions { get; } = [BauCuaFourReelsOptions.GameId];

    /// <summary>
    /// The versions only a portal's host registers (AddPortalGames): Bầu Cua Bonus (3012) and Bầu Cua Mini (4012) on Hitclub and Go88. Every
    /// test host gets a store of no round for each too; a host that does not run the version never asks for it.
    /// </summary>
    public static IReadOnlyList<short> PortalVersions { get; } = [BauCuaBonusOptions.GameId, BauCuaMiniOptions.GameId];

    /// <summary>
    /// A store of no round for every version — and a host that registers a version these lists do not know stops here, rather
    /// than run a store over a database that is not there.
    /// </summary>
    public static IServiceCollection AddNoBauCua(this IServiceCollection services)
    {
        var registered = services
            .Where(descriptor => descriptor.ServiceType == typeof(IBauCuaRoundStore) && descriptor.IsKeyedService)
            .Select(descriptor => descriptor.ServiceKey)
            .ToHashSet();
        foreach (var gameId in Versions.Concat(PortalVersions))
        {
            services.AddKeyedSingleton<IBauCuaRoundStore>(gameId, new NoBauCuaRounds(gameId));
            registered.Remove(gameId);
        }

        return registered.Count == 0
            ? services
            : throw new InvalidOperationException($"Bầu Cua versions {string.Join(", ", registered)} have no store of no round here: add them to NoBauCua.Versions (every host's) or NoBauCua.PortalVersions.");
    }
}

/// <summary>
/// Bầu Cua's store for a game host without a database, as <see cref="NoTaiXiuRounds"/> is Tài Xỉu's: no round has ever
/// opened, no lease can be taken, so no bet reaches a batch — and the round view, the driver and the narrator, which the
/// host runs whatever the test, never wait on a database that is not there. Their waits are set on the host's clock, and a
/// read that fails late set its next wait in the middle of what a test counts of that clock (RoomStandingTests).
/// The round tests run on the real store, over PostgreSQL. It is the Bonus version's cells too (<see cref="IBauCuaBonusCells"/>), as
/// the real store is: BauCuaBonusHosting reads them from the store under the version's key — and with no round, there is no cell.
/// </summary>
/// <param name="gameId">The version's gid.</param>
internal sealed class NoBauCuaRounds(short gameId) : IBauCuaRoundStore, IBauCuaBonusCells
{
    public short GameId => gameId;

    public Task<BauCuaLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken) =>
        Task.FromResult<BauCuaLease?>(null);

    public Task<bool> RenewLeaseAsync(BauCuaLease lease, TimeSpan lifetime, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<bool> OfferLeaseAsync(BauCuaLease lease, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<BauCuaRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken) => Task.FromResult<BauCuaRoundRecord?>(null);

    public Task<BauCuaRoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new BauCuaRoundSeen(null, DateTimeOffset.UnixEpoch));

    public Task<BauCuaRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken) => Task.FromResult<BauCuaRoundRecord?>(null);

    public Task<BauCuaStanding> ReadStandingAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new BauCuaStanding(null, DateTimeOffset.MinValue, DateTimeOffset.MinValue, false, null, DateTimeOffset.UnixEpoch));

    public Task<BauCuaRoundRecord?> OpenAsync(BauCuaLease lease, RoundSchedule schedule, long minimumStake, Dice dice, CancellationToken cancellationToken) =>
        Task.FromResult<BauCuaRoundRecord?>(null);

    public Task<BauCuaRoundRecord?> OpenAsync(BauCuaLease lease, RoundSchedule schedule, long minimumStake, Dice dice, BauCuaReels? reels, CancellationToken cancellationToken) =>
        Task.FromResult<BauCuaRoundRecord?>(null);

    public Task<BauCuaRoundRecord?> OpenAsync(
        BauCuaLease lease,
        RoundSchedule schedule,
        long minimumStake,
        Dice dice,
        BauCuaReels? reels,
        int? jackpotTicket,
        CancellationToken cancellationToken) =>
        Task.FromResult<BauCuaRoundRecord?>(null);

    public Task<bool> CloseAsync(BauCuaLease lease, long roundId, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<BauCuaClose> CloseAsync(BauCuaLease lease, long roundId, JackpotClose? jackpot, CancellationToken cancellationToken) =>
        Task.FromResult(new BauCuaClose(false, null));

    public Task<bool> FreezeForVoidAsync(BauCuaLease lease, long roundId, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<bool> FreezeMissedCloseAsync(BauCuaLease lease, long roundId, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<bool> SettleAsync(BauCuaLease lease, long roundId, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<bool> VoidAsync(BauCuaLease lease, long roundId, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<BauCuaBetBatchOutcome> PostBetBatchAsync(BauCuaBetBatch batch, GateLimits limits, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("No round exists: no bet can reach a batch.");

    public Task<BauCuaBetBatchOutcome?> ReadBetBatchFateAsync(BauCuaBetBatch batch, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("No round exists: no bet can reach a batch.");

    public Task<IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>>> ReadPlayerStakesAsync(
        long roundId, IReadOnlyCollection<long> players, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>>>(new Dictionary<long, IReadOnlyDictionary<int, long>>());

    public Task<BauCuaPlayerStakes> ReadPlayerRoundAsync(long roundId, long playerId, CancellationToken cancellationToken) =>
        Task.FromResult(new BauCuaPlayerStakes(new Dictionary<int, long>(), 0));

    public Task<IReadOnlyDictionary<int, long>> ReadGateTotalsAsync(long roundId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<int, long>>(new Dictionary<int, long>());

    public Task<IReadOnlyList<PlacedBet>> ReadRoundBetsAsync(long roundId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PlacedBet>>([]);

    public Task<IReadOnlyList<PlacedBet>> ReadBetsAfterAsync(long roundId, long afterBetId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PlacedBet>>([]);

    public Task<IReadOnlyList<BonusCell>> ReadBonusAsync(long roundId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<BonusCell>>([]);

    public Task<IReadOnlyDictionary<long, IReadOnlyList<BonusCell>>> ReadBonusAsync(IReadOnlyCollection<long> roundIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<long, IReadOnlyList<BonusCell>>>(new Dictionary<long, IReadOnlyList<BonusCell>>());

    public Task<IReadOnlyList<BauCuaPaidRound>> ReadPaidRoundsAsync(int count, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<BauCuaPaidRound>>([]);
}
