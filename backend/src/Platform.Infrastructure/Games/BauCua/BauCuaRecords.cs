using Games.BauCua;
using Games.BauCua.FourReels;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.BauCua;

/// <summary>A round's status: the numbers of game.baucua_round.status (V021).</summary>
public enum BauCuaRoundStatus : short
{
    Open = 1,
    Closed = 2,
    Settled = 3,
    Voided = 4,
    Voiding = 5,
}

/// <summary>
/// A round's six-digit lucky number (<c>game.baucua_round.jp_ticket</c>, V910): Bầu Cua Mini shows one for every round, and its
/// jackpot history reads it. Drawn at the open by the round's cryptographic source, kept as the schedule is.
/// </summary>
public static class BauCuaJackpotTicket
{
    /// <summary>The highest number: six digits, as the client pads them (RNGBaseUtil.formatJackpotNo, width 6).</summary>
    public const int Most = 999_999;

    /// <summary>How many there are.</summary>
    public const int Count = Most + 1;

    /// <summary>One from <paramref name="source"/>, each equally likely.</summary>
    public static int Draw(IRandomSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source.NextBelow(Count);
    }
}

/// <summary>The lease of a Bau Cua version's game as one process holds it: transitions name its holder and epoch.</summary>
public sealed record BauCuaLease(string Host, Guid HolderId, long Epoch);

/// <summary>
/// The slot reels of a round (the "minislot"), drawn at the open with the dice and kept on the round's row: Lộc Thú's two
/// (V032), or FourReels' four (2012, V640: <see cref="Third"/> and <see cref="Fourth"/>, both or neither).
/// </summary>
public readonly record struct BauCuaReels(Animal First, Animal Second, Animal? Third = null, Animal? Fourth = null)
{
    /// <summary>FourReels' four cells, as its rules drew them (<see cref="BauCuaFourReels.Draw"/>).</summary>
    public static BauCuaReels Of(BauCuaFourReels cells) => new(cells.First, cells.Second, cells.Third, cells.Fourth);

    /// <summary>Every cell, in order: two, or four.</summary>
    public IReadOnlyList<Animal> Animals => Third is { } third && Fourth is { } fourth ? [First, Second, third, fourth] : [First, Second];
}

/// <summary>
/// A round as its row has it: the three animals — and Lộc Thú's two reels, none for the classic's rounds and the rounds
/// before V032 — are drawn at the open and never change, but for the jackpot's one exception: a round without any position
/// whose operator's ask popped lays the asked gate's pattern at its close (V032, docs/THIET-KE-HU.md model A). FourReels' four
/// cells (2012, V640) are the other: a popped ask lays its gate's animal on all four at the close, over any bets, the dice kept.
/// </summary>
public sealed record BauCuaRoundRecord(
    long Id,
    long Gn,
    BauCuaRoundStatus Status,
    long MinimumStake,
    RoundTimes Times,
    DateTimeOffset? ClosedAt,
    DateTimeOffset? SettledAt,
    DateTimeOffset? VoidedAt,
    Dice Dice,
    BauCuaReels? Reels = null,
    int? JackpotTicket = null)
{
    /// <summary>Live: its money is not done (open, closed, frozen to void).</summary>
    public bool IsLive => Status is BauCuaRoundStatus.Open or BauCuaRoundStatus.Closed or BauCuaRoundStatus.Voiding;
}

/// <summary>
/// What a close did: whether the round closed, and the jackpot ask it decided — popped (its pattern laid as the round's
/// result) or cancelled with its reason — or none.
/// </summary>
public sealed record BauCuaClose(bool Closed, JackpotPop? Jackpot);

/// <summary>The newest round, if any, with the database's clock at the instant it was read.</summary>
public sealed record BauCuaRoundSeen(BauCuaRoundRecord? Round, DateTimeOffset Clock);

/// <summary>The lease's row and the newest round, read in one statement.</summary>
public sealed record BauCuaStanding(
    BauCuaLease? Holder,
    DateTimeOffset AcquiredAt,
    DateTimeOffset ExpiresAt,
    bool Offered,
    BauCuaRoundRecord? Latest,
    DateTimeOffset Clock)
{
    /// <summary>The lease is still the one acquired as <paramref name="lease"/>: nobody took it since — expired or not.</summary>
    public bool IsHeldAs(BauCuaLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return Holder is { } holder && holder.HolderId == lease.HolderId && holder.Epoch == lease.Epoch;
    }

    /// <summary>The holder can only refund the newest round: it is frozen, or open under a lease taken after its close time.</summary>
    public bool OnlyARefundIsLeft =>
        Latest is { Status: BauCuaRoundStatus.Voiding } || (Latest is { Status: BauCuaRoundStatus.Open } open && AcquiredAt > open.Times.Closes);
}

/// <summary>A batch of requests posted as one ledger transaction; <see cref="Key"/> is the same on every resend of it.</summary>
public sealed record BauCuaBetBatch(long RoundId, string Key, IReadOnlyList<BetRequest> Requests);

/// <summary>What a request came to.</summary>
public enum BauCuaBetFate
{
    /// <summary>Taken by this batch.</summary>
    Taken = 1,

    /// <summary>Already in the round: a resend of a request whose (round, player, idx) was taken before — nothing re-taken.</summary>
    AlreadyTaken = 2,

    /// <summary>Refused; <see cref="BauCuaBetAnswer.Refusal"/> says why, when it is known.</summary>
    Refused = 3,
}

/// <summary>
/// One request's answer. <see cref="Stakes"/> is what its player holds on each gate of the round once the batch is in, for
/// a request that is in the round; empty for a refused one. <see cref="Balance"/> is the player's main balance once the
/// batch is in, as its transaction read it under lock; null when the answer was read rather than posted.
/// </summary>
public sealed record BauCuaBetAnswer(BauCuaBetFate Fate, BetRefusal? Refusal, IReadOnlyDictionary<int, long> Stakes, long? Balance = null);

/// <summary>Every request of a batch, by request id.</summary>
public sealed record BauCuaBetBatchOutcome(IReadOnlyDictionary<Guid, BauCuaBetAnswer> Answers);

/// <summary>One player's stakes in a round by gate, and the highest request number (idx) of theirs it took; 0 when none.</summary>
public sealed record BauCuaPlayerStakes(IReadOnlyDictionary<int, long> Stakes, long LastIndex);

/// <summary>A settlement or void found the escrow or the result not adding up: nothing was paid (CLAUDE.md rule 16).</summary>
public sealed class BauCuaEscrowMismatchException(long roundId, string detail)
    : Exception($"Bau Cua round {roundId}: {detail}; nothing was paid.")
{
    public long RoundId { get; } = roundId;
}
