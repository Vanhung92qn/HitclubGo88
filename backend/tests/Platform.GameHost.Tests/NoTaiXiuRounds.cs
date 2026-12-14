using Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>
/// Tài Xỉu's store for a game host without a database (SocketProtocolTests): no round has ever opened, no lease can be
/// taken, so no bet reaches a batch. The round tests run on the real store, over PostgreSQL.
/// </summary>
internal sealed class NoTaiXiuRounds : ITaiXiuRoundStore
{
    public Task<TaiXiuLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken) =>
        Task.FromResult<TaiXiuLease?>(null);

    public Task<bool> RenewLeaseAsync(TaiXiuLease lease, TimeSpan lifetime, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<bool> OfferLeaseAsync(TaiXiuLease lease, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<RoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken) => Task.FromResult<RoundRecord?>(null);

    public Task<RoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new RoundSeen(null, DateTimeOffset.UnixEpoch));

    public Task<GameStanding> ReadStandingAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new GameStanding(null, DateTimeOffset.MinValue, DateTimeOffset.MinValue, false, null, DateTimeOffset.UnixEpoch));

    public Task<RoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken) => Task.FromResult<RoundRecord?>(null);

    public Task<IReadOnlyList<RoundRecord>> ReadHistoryAsync(int count, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<RoundRecord>>([]);

    public Task<long?> ReadJackpotShownAsync(CancellationToken cancellationToken) => Task.FromResult<long?>(null);

    public Task<TaiXiuJackpotAtClose?> ReadJackpotAtCloseAsync(long roundId, CancellationToken cancellationToken) => Task.FromResult<TaiXiuJackpotAtClose?>(null);

    public Task<TaiXiuJackpotPage> ReadJackpotPopsAsync(int skip, int limit, CancellationToken cancellationToken) =>
        Task.FromResult(new TaiXiuJackpotPage([], 0, 0));

    public Task<SideTotals> ReadSideTotalsAsync(long roundId, CancellationToken cancellationToken) => Task.FromResult(new SideTotals(0, 0, 0, 0));

    public Task<IReadOnlyList<PositionRecord>> ReadPositionsAsync(long roundId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PositionRecord>>([]);

    public Task<PositionRecord?> ReadPositionAsync(long roundId, long playerId, CancellationToken cancellationToken) =>
        Task.FromResult<PositionRecord?>(null);

    public Task<IReadOnlyDictionary<(long RoundId, long PlayerId), PositionRecord>> ReadPositionsAsync(
        IReadOnlyList<(long RoundId, long PlayerId)> pairs, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<(long RoundId, long PlayerId), PositionRecord>>(new Dictionary<(long RoundId, long PlayerId), PositionRecord>());

    public Task<IReadOnlyList<RefundedBettorRecord>> ReadRefundedBettorsAsync(
        long fromSid, long untilSid, DateTimeOffset since, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<RefundedBettorRecord>>([]);

    public Task<SessionDetailRecord?> ReadSessionDetailAsync(long sid, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<SessionDetailRecord?>(null);

    public Task<IReadOnlyList<BetHistoryRecord>> ReadBetHistoryAsync(long playerId, int skip, int take, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<BetHistoryRecord>>([]);

    public Task<RoundRecord?> OpenAsync(TaiXiuLease lease, RoundParameters parameters, CancellationToken cancellationToken) =>
        Task.FromResult<RoundRecord?>(null);

    public Task<bool> CloseAsync(TaiXiuLease lease, long roundId, Dice dice, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<bool> FreezeForVoidAsync(TaiXiuLease lease, long roundId, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<bool> FreezeMissedCloseAsync(TaiXiuLease lease, long roundId, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<bool> SettleAsync(TaiXiuLease lease, long roundId, TimeSpan after, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<bool> VoidAsync(TaiXiuLease lease, long roundId, CancellationToken cancellationToken) => Task.FromResult(false);

    public Task<BetBatchOutcome> PostBetBatchAsync(BetBatch batch, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("No round exists: no bet can reach a batch.");

    public Task<BetBatchOutcome?> ReadBetBatchFateAsync(BetBatch batch, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("No round exists: no bet can reach a batch.");
}

/// <summary>Tài Xỉu's chat for a game host without a database: nothing was ever written, and nothing can be.</summary>
internal sealed class NoTaiXiuChat : ITaiXiuChat
{
    public Task PostAsync(long playerId, string body, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("No database: a chat line has nowhere to go.");

    public Task<ChatRead> ReadNewestAsync(int count, CancellationToken cancellationToken) =>
        Task.FromResult(new ChatRead([], DateTimeOffset.UnixEpoch, 0));

    public Task<ChatRead> ReadUnseenAsync(long after, IReadOnlyList<long> seen, int limit, bool newest, CancellationToken cancellationToken) =>
        Task.FromResult(new ChatRead([], DateTimeOffset.UnixEpoch, 0));
}
