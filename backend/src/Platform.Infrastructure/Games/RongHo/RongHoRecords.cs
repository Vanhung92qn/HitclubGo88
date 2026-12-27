using Games.RongHo;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.RongHo;

/// <summary>A round's status: the numbers of game.rongho_round.status (V100).</summary>
public enum RongHoRoundStatus : short
{
    Open = 1,
    Closed = 2,
    Settled = 3,
    Voided = 4,
    Voiding = 5,
}

/// <summary>The lease of Rồng Hổ's game as one process holds it: transitions name its holder and epoch.</summary>
public sealed record RongHoLease(string Host, Guid HolderId, long Epoch);

/// <summary>
/// A round as its row has it: the two cards are dealt at the open, with the five gems of a version that has a slot and the
/// commitment of a version that publishes one; the close may lay other cards — auto-lose, the admin's set result, a jackpot
/// pop (V100) — and from the close on they never change. 🔴 <see cref="Gems"/> is the Dual bundle's (507) and
/// <see cref="Commitment"/> the Ktek bundle's (2507): neither version has both, and V1075's CHECKs say so.
/// </summary>
/// <param name="Commitment">The hash published at the open, or null for a version without one.</param>
/// <param name="Steered">The close laid other cards than the open drew: the published hash no longer opens with them.</param>
public sealed record RongHoRoundRecord(
    long Id,
    long Gn,
    RongHoRoundStatus Status,
    long MinimumStake,
    RoundTimes Times,
    DateTimeOffset? ClosedAt,
    DateTimeOffset? SettledAt,
    DateTimeOffset? VoidedAt,
    Coup Coup,
    SlotGems? Gems,
    RoundCommitment? Commitment = null,
    bool Steered = false)
{
    /// <summary>Live: its money is not done (open, closed, frozen to void).</summary>
    public bool IsLive => Status is RongHoRoundStatus.Open or RongHoRoundStatus.Closed or RongHoRoundStatus.Voiding;
}

/// <summary>The newest round, if any, with the database's clock at the instant it was read.</summary>
public sealed record RongHoRoundSeen(RongHoRoundRecord? Round, DateTimeOffset Clock);

/// <summary>A close: whether the round closed, and its jackpot ask as the close decided it (none when it had none).</summary>
public sealed record RongHoClose(bool Closed, JackpotPop? Jackpot);

/// <summary>The lease's row and the newest round, read in one statement.</summary>
public sealed record RongHoStanding(
    RongHoLease? Holder,
    DateTimeOffset AcquiredAt,
    DateTimeOffset ExpiresAt,
    bool Offered,
    RongHoRoundRecord? Latest,
    DateTimeOffset Clock)
{
    /// <summary>The lease is still the one acquired as <paramref name="lease"/>: nobody took it since — expired or not.</summary>
    public bool IsHeldAs(RongHoLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return Holder is { } holder && holder.HolderId == lease.HolderId && holder.Epoch == lease.Epoch;
    }

    /// <summary>The holder can only refund the newest round: it is frozen, or open under a lease taken after its close time.</summary>
    public bool OnlyARefundIsLeft =>
        Latest is { Status: RongHoRoundStatus.Voiding } || (Latest is { Status: RongHoRoundStatus.Open } open && AcquiredAt > open.Times.Closes);
}

/// <summary>A batch of requests posted as one ledger transaction; <see cref="Key"/> is the same on every resend of it.</summary>
public sealed record RongHoBetBatch(long RoundId, string Key, IReadOnlyList<BetRequest> Requests);

/// <summary>What a request came to.</summary>
public enum RongHoBetFate
{
    /// <summary>Taken by this batch.</summary>
    Taken = 1,

    /// <summary>Already in the round: a resend of a request whose (round, player, idx) was taken before — nothing re-taken.</summary>
    AlreadyTaken = 2,

    /// <summary>Refused; <see cref="RongHoBetAnswer.Refusal"/> says why, when it is known.</summary>
    Refused = 3,
}

/// <summary>
/// One request's answer. <see cref="Stakes"/> is what its player holds on each gate of the round once the batch is in, for
/// a request that is in the round; empty for a refused one. <see cref="Balance"/> is the player's main balance once the
/// batch is in, as its transaction read it under lock; null when the answer was read rather than posted.
/// </summary>
public sealed record RongHoBetAnswer(RongHoBetFate Fate, BetRefusal? Refusal, IReadOnlyDictionary<int, long> Stakes, long? Balance = null);

/// <summary>Every request of a batch, by request id.</summary>
public sealed record RongHoBetBatchOutcome(IReadOnlyDictionary<Guid, RongHoBetAnswer> Answers);

/// <summary>One player's stakes in a round by gate, and the highest request number (idx) of theirs it took; 0 when none.</summary>
public sealed record RongHoPlayerStakes(IReadOnlyDictionary<int, long> Stakes, long LastIndex);

/// <summary>A settlement or void found the escrow or the bets not adding up: nothing was paid (CLAUDE.md rule 16).</summary>
public sealed class RongHoEscrowMismatchException(long roundId, string detail)
    : Exception($"Rong Ho round {roundId}: {detail}; nothing was paid.")
{
    public long RoundId { get; } = roundId;
}
