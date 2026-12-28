using Games.Sicbo;

namespace Platform.Infrastructure.Games.Sicbo;

/// <summary>A round's status: the numbers of game.sicbo_round.status (V014).</summary>
public enum SicboRoundStatus : short
{
    Open = 1,
    Closed = 2,
    Settled = 3,
    Voided = 4,
    Voiding = 5,
}

/// <summary>The lease of game 407 as one process holds it: transitions name its holder and epoch.</summary>
public sealed record SicboLease(string Host, Guid HolderId, long Epoch);

/// <summary>
/// A round as its row has it. Its <see cref="Draw"/> passes the game's own rules when it is read: a bonus the dice do not win
/// throws. It is the result the round settles on — the one drawn at the open, or, once a close steered it
/// (<see cref="Steered"/>, V300), the one the close laid; <see cref="Md5"/> is the MD5 shown before the bets (the row's
/// column), which opens with what was drawn at the open — and so, in a steered round, not with <see cref="Draw"/>.
/// </summary>
public sealed record SicboRoundRecord(
    long Id,
    long Gn,
    SicboRoundStatus Status,
    long MinimumStake,
    RoundTimes Times,
    DateTimeOffset? ClosedAt,
    DateTimeOffset? SettledAt,
    DateTimeOffset? VoidedAt,
    RoundDraw Draw,
    string Md5,
    bool Steered)
{
    /// <summary>Live: its money is not done (open, closed, frozen to void).</summary>
    public bool IsLive => Status is SicboRoundStatus.Open or SicboRoundStatus.Closed or SicboRoundStatus.Voiding;
}

/// <summary>The newest round, if any, with the database's clock at the instant it was read.</summary>
public sealed record SicboRoundSeen(SicboRoundRecord? Round, DateTimeOffset Clock);

/// <summary>The lease's row and the newest round, read in one statement.</summary>
public sealed record SicboStanding(
    SicboLease? Holder,
    DateTimeOffset AcquiredAt,
    DateTimeOffset ExpiresAt,
    bool Offered,
    SicboRoundRecord? Latest,
    DateTimeOffset Clock)
{
    /// <summary>The lease is still the one acquired as <paramref name="lease"/>: nobody took it since — expired or not.</summary>
    public bool IsHeldAs(SicboLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return Holder is { } holder && holder.HolderId == lease.HolderId && holder.Epoch == lease.Epoch;
    }

    /// <summary>
    /// The lease's holder can only refund the newest round: it is frozen, or open under a lease taken after its close time
    /// (the store's AbsentAtClose) — as Tài Xỉu's GameStanding.
    /// </summary>
    public bool OnlyARefundIsLeft =>
        Latest is { Status: SicboRoundStatus.Voiding } || (Latest is { Status: SicboRoundStatus.Open } open && AcquiredAt > open.Times.Closes);
}

/// <summary>A batch of requests posted as one ledger transaction; <see cref="Key"/> is the same on every resend of it.</summary>
public sealed record SicboBetBatch(long RoundId, string Key, IReadOnlyList<BetRequest> Requests);

/// <summary>What a request came to.</summary>
public enum SicboBetFate
{
    /// <summary>Taken by this batch.</summary>
    Taken = 1,

    /// <summary>
    /// Nothing new taken: the round already held every total it names — a resend of a request taken before (its (round,
    /// player, idx) already in the round), or a request whose totals were all met.
    /// </summary>
    AlreadyTaken = 2,

    /// <summary>Refused; <see cref="SicboBetAnswer.Refusal"/> says why, when it is known.</summary>
    Refused = 3,
}

/// <summary>
/// One request's answer. <see cref="Stakes"/> is what its player holds on each gate of the round once the batch is in — the
/// client's <c>pbds</c> (BTGameStateTable.ts:265-283) — for a request that is in the round; empty for a refused one.
/// <see cref="Balance"/> is the player's main balance once the batch is in, as its transaction read it under lock — the
/// player row's <c>mn</c>; null when the answer was read rather than posted (a fate, a batch found applied).
/// </summary>
public sealed record SicboBetAnswer(SicboBetFate Fate, BetRefusal? Refusal, IReadOnlyDictionary<int, long> Stakes, long? Balance = null);

/// <summary>Every request of a batch, by request id.</summary>
public sealed record SicboBetBatchOutcome(IReadOnlyDictionary<Guid, SicboBetAnswer> Answers);

/// <summary>One player's stakes in a round by gate, and the highest request number (idx) of theirs it took; 0 when none.</summary>
public sealed record SicboPlayerStakes(IReadOnlyDictionary<int, long> Stakes, long LastIndex);

/// <summary>A bot that may sit at the table: a player of kind 2 with a live login, shown under its display name as anyone.</summary>
public sealed record SicboBot(long PlayerId, string DisplayName);

/// <summary>A crowd name (kind 3, no game's pool) the virtual top may race: its display name, and when it came to be (CrowdIdentity).</summary>
public sealed record SicboCrowdName(long PlayerId, string DisplayName, DateTimeOffset CreatedAt);

/// <summary>
/// What a close came to: whether it closed the round, and — when an admin lever ran (sign-up closed) — what it decided
/// (<see cref="CloseLevers.Decide"/>); <see cref="CloseDecision.Steered"/> says whether the round now settles on another
/// result than the one drawn at its open. <see cref="LeverFault"/> says why the levers did not run when a statement of theirs
/// or a set result was refused: the round closed on what it drew.
/// </summary>
/// <param name="RichGates">
/// What Tụ Phú Quý raised in this very close and the close's transaction wrote (<see cref="GateBonusDraw"/>, Sicbo Super
/// only): none for a version without it, and none when the round did not close. Returned so the caller can tell the
/// table AFTER the commit — never before (CLAUDE.md rule 19).
/// </param>
public sealed record SicboClose(
    bool Closed,
    CloseDecision? Lever,
    string? LeverFault = null,
    IReadOnlyList<RaisedGate>? RichGates = null)
{
    /// <summary>
    /// What rose, or null when nothing did: an EMPTY set is held as null, so a close that raised nothing equals one built
    /// without the argument at all — two lists of no gates are otherwise two different objects to a record's equality.
    /// Read it through <see cref="Raised"/>.
    /// </summary>
    public IReadOnlyList<RaisedGate>? RichGates { get; init; } = RichGates is { Count: > 0 } ? RichGates : null;

    /// <summary>The gates the close raised, ascending by gate; empty when none did. Never null.</summary>
    public IReadOnlyList<RaisedGate> Raised => RichGates ?? [];
}

/// <summary>A settlement or void found the escrow or the result not adding up: nothing was paid (CLAUDE.md rule 16).</summary>
public sealed class SicboEscrowMismatchException(long roundId, string detail)
    : Exception($"Sicbo round {roundId}: {detail}; nothing was paid.")
{
    public long RoundId { get; } = roundId;
}
