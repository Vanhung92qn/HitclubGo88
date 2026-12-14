using Games.TaiXiu;
using Platform.Infrastructure.Games.TaiXiu.Classic;

namespace Platform.Infrastructure.Games.TaiXiu;

/// <summary>
/// Tài Xỉu's rounds as the game host uses them: <see cref="TaiXiuRoundStore"/> on PostgreSQL. An interface for the same
/// reason as the identity service and the ledger's accounts: the socket tests run the real host pipeline without a
/// database, on a store that has no round.
/// </summary>
public interface ITaiXiuRoundStore
{
    Task<TaiXiuLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> RenewLeaseAsync(TaiXiuLease lease, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> OfferLeaseAsync(TaiXiuLease lease, CancellationToken cancellationToken);

    Task<RoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The newest round, with the database's clock as it read it: how long ago a time the database stamped was is told
    /// against THAT clock, never against the reading host's (docs/THIET-KE-P5.md, P5-R9).
    /// </summary>
    Task<RoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken);

    /// <summary>Whose the lease is and the newest round, in one statement: what a draining driver's last line says.</summary>
    Task<GameStanding> ReadStandingAsync(CancellationToken cancellationToken);

    Task<RoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken);

    /// <summary>The game's last <paramref name="count"/> rounds with dice (closed or settled), oldest first.</summary>
    Task<IReadOnlyList<RoundRecord>> ReadHistoryAsync(int count, CancellationToken cancellationToken);

    /// <summary>
    /// The game's jackpot as it shows now — the amount of its row in game.jackpot_pool (V576): a number beside the game, never money
    /// (docs/THIET-KE-HU.md). Null when the database holds no pool for the game. Read for a wire that shows the jackpot alone
    /// (generation B's <c>tJpV</c>).
    /// </summary>
    Task<long?> ReadJackpotShownAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The jackpot as <paramref name="roundId"/>'s close left it, in one statement: the pool now and what the round popped
    /// (<see cref="TaiXiuJackpotAtClose"/>). Null when the database holds no pool for the game. Read for a wire that shows the jackpot
    /// alone, once the close committed (generation B's 1003: <c>tJpV</c>, <c>iJp</c>, <c>jpV</c>).
    /// </summary>
    Task<TaiXiuJackpotAtClose?> ReadJackpotAtCloseAsync(long roundId, CancellationToken cancellationToken);

    /// <summary>
    /// A page of the jackpot's pops of rounds that ended, newest first, and how many each side has had
    /// (<see cref="TaiXiuClassicJackpotHistoryStore.ReadPopsAsync"/>): generation B's 1013.
    /// </summary>
    Task<TaiXiuJackpotPage> ReadJackpotPopsAsync(int skip, int limit, CancellationToken cancellationToken);

    Task<SideTotals> ReadSideTotalsAsync(long roundId, CancellationToken cancellationToken);

    /// <summary>Every position of a round, by player.</summary>
    Task<IReadOnlyList<PositionRecord>> ReadPositionsAsync(long roundId, CancellationToken cancellationToken);

    Task<PositionRecord?> ReadPositionAsync(long roundId, long playerId, CancellationToken cancellationToken);

    /// <summary>
    /// The bettors of the game's rounds refunded whole since <paramref name="since"/>, among the sessions from
    /// <paramref name="fromSid"/> to <paramref name="untilSid"/>, both included: one record a round and a player, by
    /// session. For the notice a bettor who was away is owed (E8-i).
    /// </summary>
    Task<IReadOnlyList<RefundedBettorRecord>> ReadRefundedBettorsAsync(long fromSid, long untilSid, DateTimeOffset since, CancellationToken cancellationToken);

    /// <summary>
    /// Session <paramref name="sid"/> with its newest <paramref name="limit"/> bets in placement order — only once it is
    /// settled; null otherwise. Not as soon as it has dice: between its close and its settlement the client is still
    /// shaking them (6 s), and its statistics popup would show the result before the bowl opens. For a session refunded
    /// whole: the newest settled session before it, if there is one — the caller answers under THAT session's number.
    /// </summary>
    Task<SessionDetailRecord?> ReadSessionDetailAsync(long sid, int limit, CancellationToken cancellationToken);

    /// <summary>The player's settled rounds, newest first: <paramref name="take"/> of them after the first <paramref name="skip"/>.</summary>
    Task<IReadOnlyList<BetHistoryRecord>> ReadBetHistoryAsync(long playerId, int skip, int take, CancellationToken cancellationToken);

    Task<RoundRecord?> OpenAsync(TaiXiuLease lease, RoundParameters parameters, CancellationToken cancellationToken);

    Task<bool> CloseAsync(TaiXiuLease lease, long roundId, Dice dice, CancellationToken cancellationToken);

    /// <summary>
    /// Freezes an open round to be refunded because the game stops — only while the round is not yet due to close on the
    /// database's clock. A round that is due is closed (<see cref="CloseAsync"/>) or, under a lease taken after its close
    /// time, frozen as missed (<see cref="FreezeMissedCloseAsync"/>): for one round and one lease at most one of the three applies.
    /// </summary>
    Task<bool> FreezeForVoidAsync(TaiXiuLease lease, long roundId, CancellationToken cancellationToken);

    /// <summary>
    /// Freezes an open round to be refunded when — and only when — the lease was taken after the round's close time: no
    /// driver was there when betting had to close. Under such a lease <see cref="CloseAsync"/> is refused.
    /// </summary>
    Task<bool> FreezeMissedCloseAsync(TaiXiuLease lease, long roundId, CancellationToken cancellationToken);

    /// <param name="after">The least time since the round closed, on the database's clock; before it the answer is false.</param>
    Task<bool> SettleAsync(TaiXiuLease lease, long roundId, TimeSpan after, CancellationToken cancellationToken);

    Task<bool> VoidAsync(TaiXiuLease lease, long roundId, CancellationToken cancellationToken);

    Task<BetBatchOutcome> PostBetBatchAsync(BetBatch batch, CancellationToken cancellationToken);

    /// <summary>
    /// What became of a batch whose outcome is not known, once nothing can change it any more — READ, never posted: which
    /// of its bets are in the round. Null while the round is still open: an attempt in flight may commit yet.
    /// </summary>
    Task<BetBatchOutcome?> ReadBetBatchFateAsync(BetBatch batch, CancellationToken cancellationToken);

    /// <summary>
    /// The positions of many (round, player) pairs at once — for each what <see cref="ReadPositionAsync"/> answers, the
    /// pairs without a position left out: for the zones that ask for their snapshot together (the game host's
    /// TaiXiuPositionReader). ONE statement for all of them: that is the member's whole point, so it has no default —
    /// one that read pair by pair made a thousand statements of a read, under one permit and one budget, for any store
    /// whose own method stopped matching this signature, with every test green (review B2-3). A store that has no
    /// statement for it says what it does instead.
    /// </summary>
    Task<IReadOnlyDictionary<(long RoundId, long PlayerId), PositionRecord>> ReadPositionsAsync(
        IReadOnlyList<(long RoundId, long PlayerId)> pairs, CancellationToken cancellationToken);
}
