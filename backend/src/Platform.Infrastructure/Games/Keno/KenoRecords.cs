using Games.Keno;

namespace Platform.Infrastructure.Games.Keno;

/// <summary>A round's status: the numbers of game.keno_round.status (V240).</summary>
public enum KenoRoundStatus : short
{
    Open = 1,
    Closed = 2,
    Settled = 3,
    Voided = 4,
    Voiding = 5,
}

/// <summary>The lease of a Keno game as one process holds it: transitions name its holder and epoch.</summary>
public sealed record KenoLease(string Host, Guid HolderId, long Epoch);

/// <summary>
/// A round as its row has it. It has no <see cref="Balls"/> until the close draws them or an admin lever lays them; from the close on
/// nothing changes (V240).
/// </summary>
/// <param name="Balls">The ten balls in falling order; never on the wire before <see cref="RoundTimes.Reveals"/>.</param>
/// <param name="Steered">One of the admin's levers chose the balls.</param>
public sealed record KenoRoundRecord(
    long Id,
    long Gn,
    KenoRoundStatus Status,
    long MinimumStake,
    RoundTimes Times,
    DateTimeOffset? ClosedAt,
    DateTimeOffset? SettledAt,
    DateTimeOffset? VoidedAt,
    Draw? Balls,
    bool Steered)
{
    /// <summary>Live: its money is not done (open, closed, frozen to void).</summary>
    public bool IsLive => Status is KenoRoundStatus.Open or KenoRoundStatus.Closed or KenoRoundStatus.Voiding;
}

/// <summary>The newest round, if any, with the database's clock at the instant it was read.</summary>
public sealed record KenoRoundSeen(KenoRoundRecord? Round, DateTimeOffset Clock);

/// <summary>The lease's row and the newest round, read in one statement.</summary>
public sealed record KenoStanding(
    KenoLease? Holder,
    DateTimeOffset AcquiredAt,
    DateTimeOffset ExpiresAt,
    bool Offered,
    KenoRoundRecord? Latest,
    DateTimeOffset Clock)
{
    /// <summary>The lease is still the one acquired as <paramref name="lease"/>: nobody took it since — expired or not.</summary>
    public bool IsHeldAs(KenoLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return Holder is { } holder && holder.HolderId == lease.HolderId && holder.Epoch == lease.Epoch;
    }

    /// <summary>The holder can only refund the newest round: it is frozen, or open under a lease taken after its close time.</summary>
    public bool OnlyARefundIsLeft =>
        Latest is { Status: KenoRoundStatus.Voiding } || (Latest is { Status: KenoRoundStatus.Open } open && AcquiredAt > open.Times.Closes);
}

/// <summary>Which admin lever chose a close's balls (docs/THIET-KE-KENO.md §4.13): set result before auto-lose.</summary>
public enum KenoLever
{
    /// <summary>The admin's pending set of ten (game.keno_result_override), one round.</summary>
    SetResult = 1,

    /// <summary>The standing auto-lose dial (game.result_control): the candidate draw that keeps the house the most.</summary>
    AutoLose = 2,

    /// <summary>
    /// An operator's jackpot ask (game.jackpot_pop, pools 4156 / 4158): the balls hold every number of a ticket of its tier, the rest drawn
    /// (<see cref="JackpotPops.Plan"/>; docs/THIET-KE-KENO.md §4.15). After a set result, before auto-lose.
    /// </summary>
    Jackpot = 3,
}

/// <summary>
/// A close: whether it applied, the balls it wrote, the lever that chose them, if any. <see cref="Frozen"/>: instead of closing, the round
/// was frozen to be refunded — no draw could miss every jackpot ticket (<see cref="Jackpots.Avoiding"/>; a brake that fails, closes).
/// <see cref="Popped"/>: the jackpot ask the close popped (<see cref="KenoLever.Jackpot"/>), its pool the tier's.
/// </summary>
public sealed record KenoClose(bool Closed, Draw? Balls, KenoLever? Lever, bool Frozen = false, Jackpot.JackpotPop? Popped = null);

/// <summary>A batch of side bet requests posted as one ledger transaction; <see cref="Key"/> is the same on every resend of it.</summary>
public sealed record KenoBetBatch(long RoundId, string Key, IReadOnlyList<BetRequest> Requests);

/// <summary>What a side bet request came to.</summary>
public enum KenoBetFate
{
    /// <summary>Taken by this batch.</summary>
    Taken = 1,

    /// <summary>Already in the round: a resend of a request taken before, or a request whose totals the player already holds — nothing taken.</summary>
    AlreadyTaken = 2,

    /// <summary>Refused; <see cref="KenoBetAnswer.Refusal"/> says why, when it is known.</summary>
    Refused = 3,
}

/// <summary>
/// One request's answer. <see cref="Stakes"/> is what its player holds on each gate of the round once the batch is in, for a request that is
/// in the round; empty for a refused one. <see cref="Balance"/> is the player's main balance once the batch is in, as its transaction read it
/// under lock; null when the answer was read rather than posted.
/// </summary>
public sealed record KenoBetAnswer(KenoBetFate Fate, BetRefusal? Refusal, IReadOnlyDictionary<int, long> Stakes, long? Balance = null);

/// <summary>Every request of a batch, by request id.</summary>
public sealed record KenoBetBatchOutcome(IReadOnlyDictionary<Guid, KenoBetAnswer> Answers);

/// <summary>
/// The client's <c>bet-number-request</c>, as it arrives (docs/HOP-DONG-KENO.md §3.2): every ticket it buys, bought or refused WHOLE.
/// </summary>
/// <param name="RequestId">Chosen by the host when it arrives: the ledger key, kept on every resend of an outcome not known.</param>
/// <param name="CommandId">The client's command: what the ticket rows remember buying them.</param>
public sealed record KenoTicketRequest(Guid RequestId, long RoundId, long LoginId, long PlayerId, string CommandId, IReadOnlyList<TicketLine> Lines);

/// <summary>
/// What an order came to: bought now, already bought (a resend), or refused (<see cref="Refusal"/>). <see cref="Tickets"/> is every ticket
/// the player holds in the round once it is done; <see cref="Balance"/> the main balance its transaction read under lock, less what it took
/// — null when the outcome was read, not posted.
/// </summary>
public sealed record KenoTicketOutcome(TicketVerdict Verdict, TicketRefusal? Refusal, IReadOnlyList<HeldTicket> Tickets, long? Balance = null);

/// <summary>One player's round: side stakes by gate, the highest request number (idx) of theirs it took (0 when none), their tickets by index.</summary>
public sealed record KenoPlayerRound(IReadOnlyDictionary<int, long> Stakes, long LastIndex, IReadOnlyList<HeldTicket> Tickets);

/// <summary>A settlement or void found the escrow, the bets or the tickets not adding up: nothing was paid (CLAUDE.md rule 16).</summary>
public sealed class KenoEscrowMismatchException(long roundId, string detail)
    : Exception($"Keno round {roundId}: {detail}; nothing was paid.")
{
    public long RoundId { get; } = roundId;
}
