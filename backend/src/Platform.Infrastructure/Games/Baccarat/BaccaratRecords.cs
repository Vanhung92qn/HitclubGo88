using Games.Baccarat;

namespace Platform.Infrastructure.Games.Baccarat;

/// <summary>A round's status: the numbers of game.baccarat_round.status (V150).</summary>
public enum BaccaratRoundStatus : short
{
    Open = 1,
    Closed = 2,
    Settled = 3,
    Voided = 4,
    Voiding = 5,
}

/// <summary>The lease of a Baccarat game as one process holds it: transitions name its holder and epoch.</summary>
public sealed record BaccaratLease(string Host, Guid HolderId, long Epoch);

/// <summary>
/// A round as its row has it: the coup, the key and the MD5 are dealt at the open; the close may lay another coup — the
/// admin's set result, auto-lose — and mark the round <see cref="Steered"/>; from the close on nothing changes (V150).
/// </summary>
/// <param name="Steered">The close laid another coup: <see cref="Md5"/> is the dealt coup's and no longer opens with this one.</param>
public sealed record BaccaratRoundRecord(
    long Id,
    long Gn,
    BaccaratRoundStatus Status,
    long MinimumStake,
    RoundTimes Times,
    DateTimeOffset? ClosedAt,
    DateTimeOffset? SettledAt,
    DateTimeOffset? VoidedAt,
    Coup Coup,
    string Key,
    int KeyIndex,
    string Md5,
    bool Steered)
{
    /// <summary>Live: its money is not done (open, closed, frozen to void).</summary>
    public bool IsLive => Status is BaccaratRoundStatus.Open or BaccaratRoundStatus.Closed or BaccaratRoundStatus.Voiding;
}

/// <summary>The newest round, if any, with the database's clock at the instant it was read.</summary>
public sealed record BaccaratRoundSeen(BaccaratRoundRecord? Round, DateTimeOffset Clock);

/// <summary>The lease's row and the newest round, read in one statement.</summary>
public sealed record BaccaratStanding(
    BaccaratLease? Holder,
    DateTimeOffset AcquiredAt,
    DateTimeOffset ExpiresAt,
    bool Offered,
    BaccaratRoundRecord? Latest,
    DateTimeOffset Clock)
{
    /// <summary>The lease is still the one acquired as <paramref name="lease"/>: nobody took it since — expired or not.</summary>
    public bool IsHeldAs(BaccaratLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return Holder is { } holder && holder.HolderId == lease.HolderId && holder.Epoch == lease.Epoch;
    }

    /// <summary>The holder can only refund the newest round: it is frozen, or open under a lease taken after its close time.</summary>
    public bool OnlyARefundIsLeft =>
        Latest is { Status: BaccaratRoundStatus.Voiding } || (Latest is { Status: BaccaratRoundStatus.Open } open && AcquiredAt > open.Times.Closes);
}

/// <summary>Which admin lever a close laid its coup by (docs/THIET-KE-BACCARAT.md §4.11): set result before auto-lose.</summary>
public enum BaccaratLever
{
    /// <summary>The admin's pending result (game.baccarat_result_override), one round.</summary>
    SetResult = 1,

    /// <summary>The standing auto-lose dial (game.result_control): the classes that keep the house the most.</summary>
    AutoLose = 2,
}

/// <summary>
/// What a lever asked of a close and what it came to. <see cref="Steered"/> is false when the dealt coup was already of a
/// class asked for — nothing to lay, the MD5 still opens — or when no coup of the classes was found within
/// <see cref="CoupSearch.MostDeals"/> deals: the dealt coup stands (a failing brake fails closed, CLAUDE.md rule 16).
/// </summary>
public sealed record BaccaratSteer(BaccaratLever Lever, IReadOnlyList<OutcomeClass> Asked, bool Steered, bool Found);

/// <summary>A close: whether it applied, and the lever it ran, if any.</summary>
public sealed record BaccaratClose(bool Closed, BaccaratSteer? Steer);

/// <summary>A batch of requests posted as one ledger transaction; <see cref="Key"/> is the same on every resend of it.</summary>
public sealed record BaccaratBetBatch(long RoundId, string Key, IReadOnlyList<BetRequest> Requests);

/// <summary>What a request came to.</summary>
public enum BaccaratBetFate
{
    /// <summary>Taken by this batch.</summary>
    Taken = 1,

    /// <summary>
    /// Already in the round: a resend of a request whose (round, player, idx) was taken before, or a request whose totals the
    /// player already holds — nothing taken.
    /// </summary>
    AlreadyTaken = 2,

    /// <summary>Refused; <see cref="BaccaratBetAnswer.Refusal"/> says why, when it is known.</summary>
    Refused = 3,
}

/// <summary>
/// One request's answer. <see cref="Stakes"/> is what its player holds on each gate of the round once the batch is in, for
/// a request that is in the round; empty for a refused one. <see cref="Balance"/> is the player's main balance once the
/// batch is in, as its transaction read it under lock; null when the answer was read rather than posted.
/// </summary>
public sealed record BaccaratBetAnswer(BaccaratBetFate Fate, BetRefusal? Refusal, IReadOnlyDictionary<int, long> Stakes, long? Balance = null);

/// <summary>Every request of a batch, by request id.</summary>
public sealed record BaccaratBetBatchOutcome(IReadOnlyDictionary<Guid, BaccaratBetAnswer> Answers);

/// <summary>One player's stakes in a round by gate, and the highest request number (idx) of theirs it took; 0 when none.</summary>
public sealed record BaccaratPlayerStakes(IReadOnlyDictionary<int, long> Stakes, long LastIndex);

/// <summary>A settlement or void found the escrow or the bets not adding up: nothing was paid (CLAUDE.md rule 16).</summary>
public sealed class BaccaratEscrowMismatchException(long roundId, string detail)
    : Exception($"Baccarat round {roundId}: {detail}; nothing was paid.")
{
    public long RoundId { get; } = roundId;
}
