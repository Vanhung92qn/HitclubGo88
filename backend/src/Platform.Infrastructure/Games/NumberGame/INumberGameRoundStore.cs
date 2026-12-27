namespace Platform.Infrastructure.Games.NumberGame;

/// <summary>
/// What Number Game 609's driver, REST and narrator ask of the database; <see cref="NumberGameRoundStore"/> is the one implementation.
/// One lease covers the game's six tables (<see cref="global::Games.NumberGame.NumberGameTable.All"/>), and a round runs as three
/// segments: open the round, then for each segment close it (its ball is drawn and fixed) and settle it (the money moves and the next
/// segment opens, or the round ends).
/// </summary>
public interface INumberGameRoundStore
{
    Task<NumberGameLease?> TryAcquireLeaseAsync(string host, Guid holderId, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> RenewLeaseAsync(NumberGameLease lease, TimeSpan lifetime, CancellationToken cancellationToken);

    Task<bool> OfferLeaseAsync(NumberGameLease lease, CancellationToken cancellationToken);

    Task<NumberGameStanding> ReadStandingAsync(CancellationToken cancellationToken);

    /// <summary>A table's newest round and its segments, whatever their status; null before the table's first round.</summary>
    Task<NumberGameRoundState?> ReadLatestRoundAsync(short tableId, CancellationToken cancellationToken);

    /// <summary>A round of the game and its segments by the round's id; null when it is not one.</summary>
    Task<NumberGameRoundState?> ReadRoundAsync(long roundId, CancellationToken cancellationToken);

    /// <summary>The round a segment belongs to, and all three of its segments; null when the id is no segment of this game.</summary>
    Task<NumberGameRoundState?> ReadRoundOfSegmentAsync(long segmentId, CancellationToken cancellationToken);

    /// <summary>Opens the table's next round with its three windows, the first of them taking bets.</summary>
    Task<NumberGameRoundState?> OpenAsync(NumberGameLease lease, short tableId, CancellationToken cancellationToken);

    /// <summary>Closes a window (1 → 2) and fixes its ball. No money moves.</summary>
    Task<NumberGameClose> CloseSegmentAsync(NumberGameLease lease, long segmentId, CancellationToken cancellationToken);

    /// <summary>
    /// Settles a closed window (2 → 3) in ONE ledger transaction, and in the same breath opens the next window or ends the round.
    /// </summary>
    Task<bool> SettleSegmentAsync(NumberGameLease lease, long segmentId, CancellationToken cancellationToken);

    /// <summary>Freezes a running round to void it (1 → 5) when the game stops with nobody to hand it to, before its window is due.</summary>
    Task<bool> FreezeForVoidAsync(NumberGameLease lease, long roundId, CancellationToken cancellationToken);

    /// <summary>Freezes a running round whose close was MISSED (1 → 5): the lease was taken after the close time.</summary>
    Task<bool> FreezeMissedCloseAsync(NumberGameLease lease, long roundId, CancellationToken cancellationToken);

    /// <summary>Refunds every stake of a frozen round that has not been paid out yet (5 → 4), in ONE ledger transaction.</summary>
    Task<bool> VoidAsync(NumberGameLease lease, long roundId, CancellationToken cancellationToken);

    /// <summary>
    /// Takes one bet: the client's <c>bet</c>, a first attempt. Resend one whose outcome was not known by
    /// <see cref="PlaceBetAgainAsync"/>, under the same request id — never by this, whose look before the ledger cannot see a bet still
    /// committing.
    /// </summary>
    Task<NumberGameBetOutcome> PlaceBetAsync(NumberGameBetRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Sends a bet again under the request id of an attempt whose outcome was not known (CLAUDE.md §3.2 rule 10). Nothing is looked at
    /// before the ledger: it claims the bet's key first — it waits for the first attempt while that one may still commit, then answers
    /// the bet it took (<see cref="NumberGameBetVerdict.AlreadyTaken"/>), or decides the bet afresh under the segment's lock.
    /// </summary>
    Task<NumberGameBetOutcome> PlaceBetAgainAsync(NumberGameBetRequest request, CancellationToken cancellationToken);

    /// <summary>A bet by the request it was taken under; null when no bet was.</summary>
    Task<NumberGameBetRecord?> ReadBetAsync(Guid requestId, CancellationToken cancellationToken);
}
