using Platform.Core.Live;

namespace Platform.Infrastructure.Games.Live.Money;

/// <summary>The codes of <c>game.live_bet_round.status</c> (V356): open, closed (bets frozen), settled, voided, frozen to void.</summary>
public enum LiveBetRoundStatus : short
{
    Open = 1,
    Closed = 2,
    Settled = 3,
    Voided = 4,
    Voiding = 5,
}

/// <summary>
/// What became of one bet request of a live round, as the database tells it (<see cref="LiveBetStore.ReadRequestFateAsync"/>,
/// live-core-12): what a page that polls a request's status is answered — never "not taken" for a request that may yet be (rule 10).
/// </summary>
public enum LiveRequestFate
{
    /// <summary>In the round: a line of it is (a request is taken whole or refused whole).</summary>
    Taken = 1,

    /// <summary>Not in the round, and it never will be: the round no longer takes bets, and none of its lines is in it.</summary>
    NotTaken = 2,

    /// <summary>Not known yet: the round still takes bets (the writer may still send it, under the same key), or is no longer here.</summary>
    Unknown = 3,
}

/// <summary>Why a live round was frozen to void (<c>game.live_bet_round.void_reason</c>, docs/THIET-KE-LIVE.md §5.6).</summary>
public enum LiveVoidReason : short
{
    /// <summary>The Dealer's result did not come within the void-after of our close.</summary>
    NoResultInTime = 1,

    /// <summary>The Dealer's result was recorded before our close: it may have been seen while we still took bets.</summary>
    ResultBeforeClose = 2,

    /// <summary>The Dealer's result is not one the game's rules can read: never paid on a guess.</summary>
    UnreadableResult = 3,

    /// <summary>An operator voided it (live-void, V358): a round nothing else would end.</summary>
    Operator = 4,
}

/// <summary>A live game's lease as its holder holds it (game.lease, the epoch it was acquired at).</summary>
public sealed record LiveLease(short GameId, string Host, Guid HolderId, long Epoch);

/// <summary>A live round of ours as its row has it.</summary>
public sealed record LiveBetRoundRecord(
    long Id,
    short GameId,
    long SessionId,
    LiveBetRoundStatus Status,
    DateTimeOffset OpensAt,
    DateTimeOffset ClosesAt,
    DateTimeOffset DealerClosesAt,
    DateTimeOffset? ClosedAt,
    DateTimeOffset? SettledAt,
    DateTimeOffset? VoidedAt,
    LiveVoidReason? VoidReason,
    string? ResultRaw);

/// <summary>
/// How a game's rounds are laid when the driver opens them (docs/THIET-KE-LIVE.md §5.3, the owner's Q2: configuration, per gid):
/// our close is the Dealer's close less <see cref="CloseMargin"/>, a round with less than <see cref="LeastWindow"/> of it left when
/// seen is not opened, and a closed round with no Dealer result <see cref="VoidAfter"/> after our close is refunded.
/// </summary>
public sealed record LiveRoundTiming(TimeSpan CloseMargin, TimeSpan LeastWindow, TimeSpan VoidAfter)
{
    /// <summary>The owner's values (2026-11-12): a 3-second margin, 5 seconds at least, 10 minutes to the void.</summary>
    public static LiveRoundTiming Default { get; } = new(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(10));

    /// <summary>Whether these can be played under: a margin of zero or more, a window longer than nothing, a void after a minute at least.</summary>
    public bool AreSound =>
        CloseMargin >= TimeSpan.Zero && LeastWindow > TimeSpan.Zero && VoidAfter >= TimeSpan.FromMinutes(1) && VoidAfter <= MostVoidAfter;

    /// <summary>
    /// The longest a closed round may wait for its Dealer's result: well inside the hour after which the reconciliation calls a round not
    /// ended stuck (LivestreamGameKeepsItsSchedule), so a round waiting as told is never reported (review of C2.6).
    /// </summary>
    public static readonly TimeSpan MostVoidAfter = TimeSpan.FromMinutes(30);
}

/// <summary>What a game's driver has to do next for one of its rounds, as one read saw it.</summary>
public enum LiveRoundDue
{
    /// <summary>Open, its close has come: close it.</summary>
    Close,

    /// <summary>Closed, the Dealer's result is in, recorded after our close: settle it on that result.</summary>
    Settle,

    /// <summary>Open or closed, the Dealer's result was recorded before our close: freeze it to void.</summary>
    FreezeResultBeforeClose,

    /// <summary>Closed, no Dealer result within the void-after: freeze it to void.</summary>
    FreezeNoResult,

    /// <summary>Closed, the Dealer's result is in but the game's rules cannot read it: freeze it to void, never pay on a guess.</summary>
    FreezeUnreadable,

    /// <summary>Frozen: refund it.</summary>
    Refund,
}

/// <summary>A round of a game and what is due for it, with the Dealer's result if it is in.</summary>
public sealed record LiveRoundStep(long RoundId, LiveRoundDue Due, string? ResultRaw);

/// <summary>A batch of bet requests for one round: ONE ledger transaction, keyed by <see cref="Key"/> (the writer's, stable across resends).</summary>
public sealed record LiveBetBatch(long RoundId, string Key, IReadOnlyList<LiveBetRequest> Requests);

/// <summary>What became of a bet request.</summary>
public enum LiveBetFate
{
    /// <summary>Taken by this batch.</summary>
    Taken,

    /// <summary>Already in the round (a batch resent, or read back after an outcome that was not known).</summary>
    AlreadyTaken,

    /// <summary>Not taken: see the refusal (none when the round closed before the batch was ever applied).</summary>
    Refused,
}

/// <summary>
/// The answer to one request of a batch, read in the batch's transaction (or after it): its fate, why it was refused, the player's
/// totals on each gate of the round as they stand, and their main balance under the lock (null when read back outside it).
/// </summary>
public sealed record LiveBetAnswer(LiveBetFate Fate, LiveBetRefusal? Refusal, IReadOnlyDictionary<short, long> Stakes, long? Balance);

/// <summary>The answers to every request of a batch, by request id.</summary>
public sealed record LiveBetBatchOutcome(IReadOnlyDictionary<Guid, LiveBetAnswer> Answers);

/// <summary>
/// A live round's money does not add up — its escrow does not hold its stakes, or its bets and positions disagree: nothing is paid
/// and the round stays where it is, for the reconciliation to show and an operator to look at (CLAUDE.md §3.2 rule 16: a brake fails
/// closed).
/// </summary>
public sealed class LiveEscrowMismatchException(long roundId, string detail)
    : Exception($"Live round {roundId}: {detail}; nothing is paid.")
{
    public long RoundId { get; } = roundId;
}
