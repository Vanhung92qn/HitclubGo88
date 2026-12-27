using Games.LongTu;

namespace Platform.Infrastructure.Games.LongTu;

/// <summary>
/// What Long Tu's driver, its narrator and its REST ask of the database; <see cref="LongTuRoundStore"/> is the one implementation. The game
/// is <see cref="global::Games.LongTu.LongTuGame.GameId"/>. 🔴 No read here hands over a card that has not been turned over, nor a round's
/// result or key before the round is settled (docs/cong/go88/HOP-DONG-LONG-TU.md §7).
/// </summary>
public interface ILongTuRoundStore
{
    Task<LongTuLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> RenewLeaseAsync(LongTuLease lease, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> OfferLeaseAsync(LongTuLease lease, CancellationToken cancellationToken);

    Task<LongTuStanding> ReadStandingAsync(CancellationToken cancellationToken);

    /// <summary>The game's newest round, whatever its status; null before the first.</summary>
    Task<LongTuRoundRecord?> ReadLatestRoundAsync(CancellationToken cancellationToken);

    /// <summary>The game's newest round (null before the first) and the database's clock, read in one statement: the narrator's view.</summary>
    Task<LongTuRoundSeen> ReadLatestRoundSeenAsync(CancellationToken cancellationToken);

    /// <summary>The game's <paramref name="count"/> newest settled rounds, newest first: the road (<c>15000 htr</c>).</summary>
    Task<IReadOnlyList<LongTuPaidRound>> ReadPaidRoundsAsync(int count, CancellationToken cancellationToken);

    /// <summary>A round of the game by its id; null when it is not one.</summary>
    Task<LongTuRoundRecord?> ReadRoundAsync(long roundId, CancellationToken cancellationToken);

    Task<LongTuRoundRecord?> OpenAsync(LongTuLease lease, CancellationToken cancellationToken);

    Task<LongTuClose> CloseAsync(LongTuLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> FreezeForVoidAsync(LongTuLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> FreezeMissedCloseAsync(LongTuLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> SettleAsync(LongTuLease lease, long roundId, CancellationToken cancellationToken);

    Task<bool> VoidAsync(LongTuLease lease, long roundId, CancellationToken cancellationToken);

    /// <summary>
    /// Takes one request: the client's <c>15002</c>, a first attempt. Resend one whose outcome was not known by
    /// <see cref="PlaceBetAgainAsync"/>, under the same request id — never by this, whose look before the ledger cannot see a request still
    /// committing.
    /// </summary>
    Task<LongTuBetOutcome> PlaceBetAsync(LongTuBetRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Sends a request again under the id of an attempt whose outcome was not known (CLAUDE.md rule 10). Nothing is looked at before the
    /// ledger: it claims the request's key first — it waits for the first attempt while that one may still commit, then answers the bet it
    /// took (<see cref="LongTuBetVerdict.AlreadyTaken"/>), or decides the request afresh under the round's lock. A refusal from here is the
    /// truth.
    /// </summary>
    Task<LongTuBetOutcome> PlaceBetAgainAsync(LongTuBetRequest request, CancellationToken cancellationToken);

    /// <summary>What <paramref name="playerId"/> holds on each of the six cells of the round (<see cref="CellIndex"/>; zeros when nothing).</summary>
    Task<IReadOnlyList<long>> ReadHoldingAsync(long roundId, long playerId, CancellationToken cancellationToken);

    /// <summary>What the whole table holds on each of the six cells of the round, the players on each, and the players who bet.</summary>
    Task<LongTuTable> ReadTableAsync(long roundId, CancellationToken cancellationToken);

    /// <summary>What each player of a round staked on each cell: the other players the client shows (<c>15000 ps</c>, <c>15007</c>).</summary>
    Task<IReadOnlyDictionary<long, IReadOnlyList<long>>> ReadHoldingsAsync(long roundId, CancellationToken cancellationToken);

    /// <summary>
    /// What each player of a settled round got back, the stake included: the narrator's <c>15006 p.wm</c>. Every player who bet in the
    /// round, whatever its status — a refunded round's bettors are told too —, but 🔴 the amount is 0 until the round is settled.
    /// </summary>
    Task<IReadOnlyDictionary<long, LongTuPlayerReturn>> ReadReturnsAsync(long roundId, CancellationToken cancellationToken);
}
