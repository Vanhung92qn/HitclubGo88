using Games.Xeng;

namespace Platform.Infrastructure.Games.Xeng;

/// <summary>A round's status: the numbers of game.xeng_round.status (V250).</summary>
public enum XengRoundStatus : short
{
    Open = 1,
    Closed = 2,
    Settled = 3,
    Voided = 4,
    Voiding = 5,
}

/// <summary>The lease of a Xeng game as one process holds it: transitions name its holder and epoch.</summary>
public sealed record XengLease(string Host, Guid HolderId, long Epoch);

/// <summary>
/// A round as its row has it. It has no <see cref="Result"/> until the close draws one or an admin lever lays it; from the close
/// on nothing changes (V250). Reading a row rebuilds its result with <see cref="RoundResult.Of"/>: a row against the rules cannot
/// be read, let alone paid.
/// </summary>
/// <param name="Result">The score and the cells the light stops on; never on the wire before phase 3.</param>
/// <param name="Steered">One of the admin's levers chose the result.</param>
public sealed record XengRoundRecord(
    long Id,
    long Gn,
    XengRoundStatus Status,
    long MinimumStake,
    RoundTimes Times,
    DateTimeOffset? ClosedAt,
    DateTimeOffset? SettledAt,
    DateTimeOffset? VoidedAt,
    RoundResult? Result,
    bool Steered)
{
    /// <summary>Live: its money is not done (open, closed, frozen to void).</summary>
    public bool IsLive => Status is XengRoundStatus.Open or XengRoundStatus.Closed or XengRoundStatus.Voiding;
}

/// <summary>The newest round, if any, with the database's clock at the instant it was read.</summary>
public sealed record XengRoundSeen(XengRoundRecord? Round, DateTimeOffset Clock);

/// <summary>The lease's row and the newest round, read in one statement.</summary>
public sealed record XengStanding(
    XengLease? Holder,
    DateTimeOffset AcquiredAt,
    DateTimeOffset ExpiresAt,
    bool Offered,
    XengRoundRecord? Latest,
    DateTimeOffset Clock)
{
    /// <summary>The lease is still the one acquired as <paramref name="lease"/>: nobody took it since — expired or not.</summary>
    public bool IsHeldAs(XengLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return Holder is { } holder && holder.HolderId == lease.HolderId && holder.Epoch == lease.Epoch;
    }

    /// <summary>The holder can only refund the newest round: it is frozen, or open under a lease taken after its close time.</summary>
    public bool OnlyARefundIsLeft =>
        Latest is { Status: XengRoundStatus.Voiding } || (Latest is { Status: XengRoundStatus.Open } open && AcquiredAt > open.Times.Closes);
}

/// <summary>Which admin lever chose a close's result (docs/THIET-KE-XENG.md §4.11): set result before auto-lose.</summary>
public enum XengLever
{
    /// <summary>The admin's pending order (game.xeng_result_override), one round.</summary>
    SetResult = 1,

    /// <summary>The standing auto-lose dial (game.result_control): a result that keeps the house the most.</summary>
    AutoLose = 2,
}

/// <summary>A close: whether it applied, the result it wrote, and the lever that chose it, if any.</summary>
public sealed record XengClose(bool Closed, RoundResult? Result, XengLever? Lever);

/// <summary>A batch of requests posted as one ledger transaction; <see cref="Key"/> is the same on every resend of it.</summary>
public sealed record XengBetBatch(long RoundId, string Key, IReadOnlyList<BetRequest> Requests);

/// <summary>What a request came to.</summary>
public enum XengBetFate
{
    /// <summary>Taken by this batch.</summary>
    Taken = 1,

    /// <summary>
    /// Already in the round: a resend of a request whose (round, player, command id) was taken before, or a request whose totals
    /// the player already holds — nothing taken.
    /// </summary>
    AlreadyTaken = 2,

    /// <summary>Refused; <see cref="XengBetAnswer.Refusal"/> says why, when it is known.</summary>
    Refused = 3,
}

/// <summary>
/// One request's answer. <see cref="Stakes"/> is what its player holds on each gate of the round once the batch is in, for a request
/// that is in the round; empty for a refused one. <see cref="Balance"/> is the player's main balance once the batch is in, as its
/// transaction read it under lock; null when the answer was read rather than posted.
/// </summary>
public sealed record XengBetAnswer(XengBetFate Fate, BetRefusal? Refusal, IReadOnlyDictionary<int, long> Stakes, long? Balance = null);

/// <summary>Every request of a batch, by request id.</summary>
public sealed record XengBetBatchOutcome(IReadOnlyDictionary<Guid, XengBetAnswer> Answers);

/// <summary>A settlement or void found the escrow or the bets not adding up: nothing was paid (CLAUDE.md rule 16).</summary>
public sealed class XengEscrowMismatchException(long roundId, string detail)
    : Exception($"Xeng round {roundId}: {detail}; nothing was paid.")
{
    public long RoundId { get; } = roundId;
}
