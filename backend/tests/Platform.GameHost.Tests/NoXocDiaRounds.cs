using Games.XocDia;
using Microsoft.Extensions.DependencyInjection;
using Platform.GameHost.Games.XocDia.Classic;
using Platform.GameHost.Games.XocDia.SevenGates;
using Platform.GameHost.Games.XocDia.TuLinh;
using Platform.Infrastructure.Games.XocDia;

namespace Platform.GameHost.Tests;

/// <summary>
/// A game host without a database, as the tests run it: every Xóc Đĩa version's stores replaced by ones of no round and no
/// line — under the version's key, as the host registers its own (XocDiaHosting) — in ONE line of the host's setup.
/// </summary>
internal static class NoXocDia
{
    /// <summary>The family's versions as a host registers them: its gid and its rooms.</summary>
    public static IReadOnlyList<(short GameId, short Rooms)> Versions { get; } =
        [
            (XocDiaTuLinhOptions.GameId, (short)XocDiaTuLinhOptions.AllRooms.Count),
            (XocDiaClassicOptions.Production.GameId, (short)XocDiaClassicOptions.Production.Tables.Count),
            (XocDiaVariants.SevenGatesGameId, (short)XocDiaClassicOptions.For(XocDiaSevenGatesHosting.Version).Tables.Count),
        ];

    /// <summary>
    /// Stores of no round and no line for every version — and a host that registers a version this list does not know stops
    /// here, rather than run a store over a database that is not there.
    /// </summary>
    public static IServiceCollection AddNoXocDia(this IServiceCollection services)
    {
        var registered = services
            .Where(descriptor => descriptor.ServiceType == typeof(IXocDiaRoundStore) && descriptor.IsKeyedService)
            .Select(descriptor => descriptor.ServiceKey)
            .ToHashSet();
        foreach (var (gameId, rooms) in Versions)
        {
            services.AddKeyedSingleton<IXocDiaRoundStore>(gameId, new NoXocDiaRounds(gameId, rooms));
            services.AddKeyedSingleton<IXocDiaChat>(gameId, new NoXocDiaChat(gameId));
            registered.Remove(gameId);
        }

        return registered.Count == 0
            ? services
            : throw new InvalidOperationException($"Xóc Đĩa versions {string.Join(", ", registered)} have no store of no round here: add them to NoXocDia.Versions.");
    }
}

/// <summary>
/// Xóc Đĩa's store for a game host without a database, as <see cref="NoTaiXiuRounds"/> is Tài Xỉu's: no round has ever
/// opened in any room, no lease can be taken, so no bet reaches a batch — and the driver and the narrator, which the host
/// runs whatever the test, never wait on a database that is not there. Their waits are set on the host's clock, and a read
/// that failed late set its next wait in the middle of what a test counts of that clock (RoomStandingTests). The round tests
/// run on the real store, over PostgreSQL.
/// </summary>
/// <param name="gameId">The version's gid: Tứ Linh's unless a test names another.</param>
/// <param name="rooms">The version's rooms: Tứ Linh's four unless a test names another number.</param>
internal sealed class NoXocDiaRounds(short gameId = XocDiaTuLinhOptions.GameId, short rooms = 4) : IXocDiaRoundStore
{
    private readonly IReadOnlyDictionary<short, XocDiaRoundRecord?> _noRounds =
        Enumerable.Range(0, rooms).ToDictionary(room => (short)room, _ => (XocDiaRoundRecord?)null);

    public short GameId => gameId;

    public short Rooms => rooms;

    public Task<XocDiaLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken) =>
        Task.FromResult<XocDiaLease?>(null);

    public Task<bool> RenewLeaseAsync(XocDiaLease lease, TimeSpan lifetime, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<bool> OfferLeaseAsync(XocDiaLease lease, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<XocDiaLeaseStanding> ReadLeaseStandingAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new XocDiaLeaseStanding(null, DateTimeOffset.MinValue, DateTimeOffset.MinValue, false, DateTimeOffset.UnixEpoch));

    public Task<XocDiaRoundSeen> ReadLatestRoundSeenAsync(short room, CancellationToken cancellationToken) =>
        Task.FromResult(new XocDiaRoundSeen(null, DateTimeOffset.UnixEpoch));

    public Task<XocDiaRoomsSeen> ReadLatestRoundsSeenAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new XocDiaRoomsSeen(_noRounds, DateTimeOffset.UnixEpoch));

    public Task<XocDiaRoundRecord?> ReadLatestRoundAsync(short room, CancellationToken cancellationToken) => Task.FromResult<XocDiaRoundRecord?>(null);

    public Task<XocDiaRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken) => Task.FromResult<XocDiaRoundRecord?>(null);

    public Task<XocDiaRoundRecord?> OpenAsync(
        XocDiaLease lease, short room, RoundSchedule schedule, long minimumStake, RoundDraw draw, CancellationToken cancellationToken) =>
        Task.FromResult<XocDiaRoundRecord?>(null);

    public Task<bool> CloseAsync(XocDiaLease lease, long roundId, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<bool> FreezeForVoidAsync(XocDiaLease lease, long roundId, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<bool> FreezeMissedCloseAsync(XocDiaLease lease, long roundId, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<bool> SettleAsync(XocDiaLease lease, long roundId, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<bool> VoidAsync(XocDiaLease lease, long roundId, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<XocDiaBetBatchOutcome> PostBetBatchAsync(XocDiaBetBatch batch, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("No round exists: no bet can reach a batch.");

    public Task<XocDiaBetBatchOutcome?> ReadBetBatchFateAsync(XocDiaBetBatch batch, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("No round exists: no bet can reach a batch.");

    public Task<IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>>> ReadPlayerStakesAsync(
        long roundId, IReadOnlyCollection<long> players, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<long, IReadOnlyDictionary<int, long>>>(new Dictionary<long, IReadOnlyDictionary<int, long>>());

    public Task<IReadOnlyDictionary<int, long>> ReadGateTotalsAsync(long roundId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<int, long>>(new Dictionary<int, long>());

    public Task<IReadOnlyList<PlacedBet>> ReadRoundBetsAsync(long roundId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PlacedBet>>([]);

    public Task<IReadOnlyList<PlacedBet>> ReadBetsAfterAsync(long roundId, long afterBetId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PlacedBet>>([]);

    public Task<IReadOnlyList<XocDiaNamedBet>> ReadNamedBetsAfterAsync(long roundId, long afterBetId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<XocDiaNamedBet>>([]);

    public Task<IReadOnlyList<XocDiaRoundPlayer>> ReadRoundPlayersAsync(long roundId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<XocDiaRoundPlayer>>([]);

    public Task<IReadOnlyList<XocDiaHistoryRound>> ReadPlayerHistoryAsync(short room, long playerId, int limit, int skip, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<XocDiaHistoryRound>>([]);

    public Task<IReadOnlyList<XocDiaTopBettor>> ReadTopBettorsAsync(
        short room, DateTimeOffset openedFrom, DateTimeOffset openedUntil, int count, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<XocDiaTopBettor>>([]);

    public Task<IReadOnlyList<XocDiaRoundRecord>> ReadShownRoundsAsync(short room, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<XocDiaRoundRecord>>([]);

    public Task<IReadOnlyList<XocDiaCrowdName>> ReadCrowdNamesAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<XocDiaCrowdName>>([]);
}

/// <summary>Xóc Đĩa's chat for a game host without a database: nothing was ever written, and nothing can be.</summary>
internal sealed class NoXocDiaChat(short gameId = XocDiaTuLinhOptions.GameId) : IXocDiaChat
{
    public short GameId => gameId;

    public Task PostAsync(short room, long playerId, string body, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("No database: a chat line has nowhere to go.");

    public Task<long> ReadNewestIdAsync(CancellationToken cancellationToken) => Task.FromResult(0L);

    public Task<XocDiaChatRead> ReadUnseenAsync(long after, IReadOnlyList<long> seen, int limit, CancellationToken cancellationToken) =>
        Task.FromResult(new XocDiaChatRead([], DateTimeOffset.UnixEpoch, 0));
}
