using System.Collections.Concurrent;
using Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu;

namespace Platform.GameHost.Tests;

/// <summary>The calls a round driver makes on its store, as a test's hook names them.</summary>
internal enum StoreCall
{
    TryAcquireLease,
    RenewLease,
    OfferLease,
    ReadLatestRound,
    ReadStanding,
    ReadSwitch,
    ReadRound,
    Open,
    Close,
    FreezeForVoid,
    FreezeMissedClose,
    Settle,
    Void,
    PostBetBatch,
    ReadBetBatchFate,
    Other,
}

/// <summary>
/// The real store behind a hook: every call first awaits <see cref="Before"/>, which lets it pass, holds it or fails it
/// — a database that is slow, unreachable, or answers one query with an error — and is recorded in <see cref="Calls"/>
/// when it goes through. For what a driver does when the database misbehaves at a chosen moment.
/// </summary>
internal sealed class HookedRounds(ITaiXiuRoundStore inner) : ITaiXiuRoundStore
{
    /// <summary>Awaited before each call, with the call's own token; what it throws is what the call throws.</summary>
    public Func<StoreCall, CancellationToken, Task> Before { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>
    /// A transition this says yes to is answered "not done" (false) without reaching the store: the database refusing it —
    /// not yet due on its clock, say — for as long as the test wants. A batch's fate, likewise, is answered "not sealed".
    /// </summary>
    public Func<StoreCall, bool> Refuses { get; set; } = _ => false;

    /// <summary>
    /// When set, what a batch's fate read finds — in place of the store's own read: null for "its round is still open".
    /// For a store behind this hook that holds no bets (the narrator's scripted rounds).
    /// </summary>
    public Func<BetBatch, BetBatchOutcome?>? Fate { get; set; }

    /// <summary>The calls that reached the store, in order.</summary>
    public ConcurrentQueue<StoreCall> Calls { get; } = new();

    public async Task<TaiXiuLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        await PassAsync(StoreCall.TryAcquireLease, cancellationToken);
        return await inner.TryAcquireLeaseAsync(host, holderId, lifetime, cancellationToken);
    }

    public async Task<bool> RenewLeaseAsync(TaiXiuLease lease, TimeSpan lifetime, CancellationToken cancellationToken)
    {
        await PassAsync(StoreCall.RenewLease, cancellationToken);
        return await inner.RenewLeaseAsync(lease, lifetime, cancellationToken);
    }

    public async Task<bool> OfferLeaseAsync(TaiXiuLease lease, CancellationToken cancellationToken)
    {
        await PassAsync(StoreCall.OfferLease, cancellationToken);
        return await inner.OfferLeaseAsync(lease, cancellationToken);
    }

    public async Task<RoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken)
    {
        await PassAsync(StoreCall.ReadLatestRound, cancellationToken);
        return await inner.ReadLatestRoundAsync(cancellationToken);
    }

    public async Task<RoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken)
    {
        await PassAsync(StoreCall.ReadLatestRound, cancellationToken);
        return await inner.ReadLatestRoundSeenAsync(cancellationToken);
    }

    public async Task<GameStanding> ReadStandingAsync(CancellationToken cancellationToken)
    {
        await PassAsync(StoreCall.ReadStanding, cancellationToken);
        return await inner.ReadStandingAsync(cancellationToken);
    }

    public async Task<RoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken)
    {
        await PassAsync(StoreCall.ReadRound, cancellationToken);
        return await inner.ReadRoundAsync(roundId, cancellationToken);
    }

    public async Task<IReadOnlyList<RoundRecord>> ReadHistoryAsync(int count, CancellationToken cancellationToken)
    {
        await PassAsync(StoreCall.Other, cancellationToken);
        return await inner.ReadHistoryAsync(count, cancellationToken);
    }

    public async Task<long?> ReadJackpotShownAsync(CancellationToken cancellationToken)
    {
        await PassAsync(StoreCall.Other, cancellationToken);
        return await inner.ReadJackpotShownAsync(cancellationToken);
    }

    public async Task<TaiXiuJackpotAtClose?> ReadJackpotAtCloseAsync(long roundId, CancellationToken cancellationToken)
    {
        await PassAsync(StoreCall.Other, cancellationToken);
        return await inner.ReadJackpotAtCloseAsync(roundId, cancellationToken);
    }

    public async Task<TaiXiuJackpotPage> ReadJackpotPopsAsync(int skip, int limit, CancellationToken cancellationToken)
    {
        await PassAsync(StoreCall.Other, cancellationToken);
        return await inner.ReadJackpotPopsAsync(skip, limit, cancellationToken);
    }

    public async Task<SideTotals> ReadSideTotalsAsync(long roundId, CancellationToken cancellationToken)
    {
        await PassAsync(StoreCall.Other, cancellationToken);
        return await inner.ReadSideTotalsAsync(roundId, cancellationToken);
    }

    public async Task<IReadOnlyList<PositionRecord>> ReadPositionsAsync(long roundId, CancellationToken cancellationToken)
    {
        await PassAsync(StoreCall.Other, cancellationToken);
        return await inner.ReadPositionsAsync(roundId, cancellationToken);
    }

    public async Task<PositionRecord?> ReadPositionAsync(long roundId, long playerId, CancellationToken cancellationToken)
    {
        await PassAsync(StoreCall.Other, cancellationToken);
        return await inner.ReadPositionAsync(roundId, playerId, cancellationToken);
    }

    /// <summary>The store's own read of many pairs — its one statement — behind the hook: one call, held or failed whole.</summary>
    public async Task<IReadOnlyDictionary<(long RoundId, long PlayerId), PositionRecord>> ReadPositionsAsync(
        IReadOnlyList<(long RoundId, long PlayerId)> pairs, CancellationToken cancellationToken)
    {
        await PassAsync(StoreCall.Other, cancellationToken);
        return await inner.ReadPositionsAsync(pairs, cancellationToken);
    }

    public async Task<IReadOnlyList<RefundedBettorRecord>> ReadRefundedBettorsAsync(
        long fromSid, long untilSid, DateTimeOffset since, CancellationToken cancellationToken)
    {
        await PassAsync(StoreCall.Other, cancellationToken);
        return await inner.ReadRefundedBettorsAsync(fromSid, untilSid, since, cancellationToken);
    }

    public async Task<SessionDetailRecord?> ReadSessionDetailAsync(long sid, int limit, CancellationToken cancellationToken)
    {
        await PassAsync(StoreCall.Other, cancellationToken);
        return await inner.ReadSessionDetailAsync(sid, limit, cancellationToken);
    }

    public async Task<IReadOnlyList<BetHistoryRecord>> ReadBetHistoryAsync(long playerId, int skip, int take, CancellationToken cancellationToken)
    {
        await PassAsync(StoreCall.Other, cancellationToken);
        return await inner.ReadBetHistoryAsync(playerId, skip, take, cancellationToken);
    }

    public async Task<RoundRecord?> OpenAsync(TaiXiuLease lease, RoundParameters parameters, CancellationToken cancellationToken)
    {
        await PassAsync(StoreCall.Open, cancellationToken);
        return await inner.OpenAsync(lease, parameters, cancellationToken);
    }

    public async Task<bool> CloseAsync(TaiXiuLease lease, long roundId, Dice dice, CancellationToken cancellationToken)
    {
        await PassAsync(StoreCall.Close, cancellationToken);
        return !Refuses(StoreCall.Close) && await inner.CloseAsync(lease, roundId, dice, cancellationToken);
    }

    public async Task<bool> FreezeForVoidAsync(TaiXiuLease lease, long roundId, CancellationToken cancellationToken)
    {
        await PassAsync(StoreCall.FreezeForVoid, cancellationToken);
        return !Refuses(StoreCall.FreezeForVoid) && await inner.FreezeForVoidAsync(lease, roundId, cancellationToken);
    }

    public async Task<bool> FreezeMissedCloseAsync(TaiXiuLease lease, long roundId, CancellationToken cancellationToken)
    {
        await PassAsync(StoreCall.FreezeMissedClose, cancellationToken);
        return !Refuses(StoreCall.FreezeMissedClose) && await inner.FreezeMissedCloseAsync(lease, roundId, cancellationToken);
    }

    public async Task<bool> SettleAsync(TaiXiuLease lease, long roundId, TimeSpan after, CancellationToken cancellationToken)
    {
        await PassAsync(StoreCall.Settle, cancellationToken);
        return !Refuses(StoreCall.Settle) && await inner.SettleAsync(lease, roundId, after, cancellationToken);
    }

    public async Task<bool> VoidAsync(TaiXiuLease lease, long roundId, CancellationToken cancellationToken)
    {
        await PassAsync(StoreCall.Void, cancellationToken);
        return !Refuses(StoreCall.Void) && await inner.VoidAsync(lease, roundId, cancellationToken);
    }

    public async Task<BetBatchOutcome> PostBetBatchAsync(BetBatch batch, CancellationToken cancellationToken)
    {
        await PassAsync(StoreCall.PostBetBatch, cancellationToken);
        return await inner.PostBetBatchAsync(batch, cancellationToken);
    }

    public async Task<BetBatchOutcome?> ReadBetBatchFateAsync(BetBatch batch, CancellationToken cancellationToken)
    {
        await PassAsync(StoreCall.ReadBetBatchFate, cancellationToken);
        if (Fate is { } fate)
        {
            return fate(batch);
        }

        return Refuses(StoreCall.ReadBetBatchFate) ? null : await inner.ReadBetBatchFateAsync(batch, cancellationToken);
    }

    private async Task PassAsync(StoreCall call, CancellationToken cancellationToken)
    {
        await Before(call, cancellationToken);
        Calls.Enqueue(call);
    }
}
