using Games.SunRong;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.SunRong;

/// <summary>A round's status: the numbers of game.sunrong_round.status (V230).</summary>
public enum SunRongRoundStatus : short
{
    Open = 1,
    Closed = 2,
    Settled = 3,
    Voided = 4,
    Voiding = 5,
}

/// <summary>Where a round's turn came from: game.sunrong_round.source (V230).</summary>
public enum SunRongTurnSource : short
{
    /// <summary>The wheel: a plain draw of the cryptographic generator.</summary>
    Wheel = 1,

    /// <summary>The admin's result for the round (docs/THIET-KE-SUN-RONG.md §9).</summary>
    SetResult = 2,

    /// <summary>Auto-lose: the colour that keeps the house the most.</summary>
    AutoLose = 3,

    /// <summary>A jackpot pop: three gems of the pop's colour, the wheel on it (docs/THIET-KE-SUN-RONG.md §10).</summary>
    Jackpot = 4,
}

/// <summary>The lease of Sun Rồng's game as one process holds it: transitions name its holder and epoch.</summary>
public sealed record SunRongLease(string Host, Guid HolderId, long Epoch);

/// <summary>A round's turn as its row holds it, from the close on: the spin and where it came from.</summary>
public sealed record SunRongTurn(Spin Spin, SunRongTurnSource Source)
{
    /// <summary>The colour the wheel stopped on: the winning gate.</summary>
    public Gem Gem => Spin.Gem;
}

/// <summary>
/// A round as its row has it. 🔴 Its turn is null until the close: the database holds no result while bets are taken (V230's
/// CHECK), so no read of an open round can carry one.
/// </summary>
public sealed record SunRongRoundRecord(
    long Id,
    long Gn,
    SunRongRoundStatus Status,
    long MinimumStake,
    long MaximumStake,
    RoundTimes Times,
    DateTimeOffset? ClosedAt,
    DateTimeOffset? SettledAt,
    DateTimeOffset? VoidedAt,
    SunRongTurn? Turn)
{
    /// <summary>Live: its money is not done (open, closed, frozen to void).</summary>
    public bool IsLive => Status is SunRongRoundStatus.Open or SunRongRoundStatus.Closed or SunRongRoundStatus.Voiding;
}

/// <summary>
/// The newest round, if any, with the database's clock and the jackpot's meter, all read in ONE statement: the meter is what it was
/// when the round was as it reads (a pop puts the pool back at its seed in the very transaction that closes its round).
/// </summary>
/// <param name="Pot">The game's jackpot pool (game.jackpot_pool.amount); null when the game has none.</param>
public sealed record SunRongRoundSeen(SunRongRoundRecord? Round, DateTimeOffset Clock, long? Pot);

/// <summary>A guest as the virtual table and the virtual top know it: its id and its name, never its money.</summary>
public sealed record SunRongBot(long PlayerId, string DisplayName);

/// <summary>A crowd name (kind 3) as read: its id, its name, and when it was made, what CrowdNames places it by.</summary>
public readonly record struct SunRongCrowdName(long Id, string DisplayName, DateTimeOffset CreatedAt)
{
    public CrowdIdentity Identity => new(Id, CreatedAt);
}

/// <summary>A close: whether the round closed, and the turn it closed with.</summary>
public sealed record SunRongClose(bool Closed, SunRongTurn? Turn, JackpotPop? Jackpot = null);

/// <summary>The lease's row and the newest round, read in one statement.</summary>
public sealed record SunRongStanding(
    SunRongLease? Holder,
    DateTimeOffset AcquiredAt,
    DateTimeOffset ExpiresAt,
    bool Offered,
    SunRongRoundRecord? Latest,
    DateTimeOffset Clock)
{
    /// <summary>The lease is still the one acquired as <paramref name="lease"/>: nobody took it since — expired or not.</summary>
    public bool IsHeldAs(SunRongLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return Holder is { } holder && holder.HolderId == lease.HolderId && holder.Epoch == lease.Epoch;
    }

    /// <summary>The holder can only refund the newest round: it is frozen, or open under a lease taken after its close time.</summary>
    public bool OnlyARefundIsLeft =>
        Latest is { Status: SunRongRoundStatus.Voiding } || (Latest is { Status: SunRongRoundStatus.Open } open && AcquiredAt > open.Times.Closes);
}

/// <summary>
/// One betting request of a player: a chip on one colour (1952) or the rebet of every colour (1953). Taken whole or refused
/// whole, in ONE ledger transaction (docs/THIET-KE-SUN-RONG.md §6.1-6.2).
/// </summary>
/// <param name="RequestId">Chosen by the host when the request arrives and kept while it retries it: the key a resend meets.</param>
/// <param name="RoundId">The round the host pinned the request to; a retry names the same one.</param>
/// <param name="RoundNumber">The round number the client sent (<c>sid</c>): another round's is refused as closed.</param>
public sealed record SunRongBetRequest(Guid RequestId, long RoundId, long RoundNumber, long LoginId, long PlayerId, IReadOnlyList<BetStake> Stakes);

/// <summary>
/// What a request came to. <see cref="Holding"/> is what the player holds on each colour of the round (by code) once the
/// request is in — or as it stands, for a refused one. <see cref="Balance"/> is the main balance after the request, as its
/// transaction read it under lock; null when the request was found already applied, or refused before its transaction.
/// </summary>
public sealed record SunRongBetOutcome(BetRefusal? Refusal, bool AlreadyTaken, IReadOnlyDictionary<int, long> Holding, long? Balance)
{
    /// <summary>The request is in the round: taken by this call or by an earlier attempt of it.</summary>
    public bool Taken => Refusal is null;
}

/// <summary>A colour's money in a round: its real stake, and how many players bet it.</summary>
public readonly record struct SunRongGateTotal(int GemCode, long Stake, long Players);

/// <summary>The money on the table: each colour bet (by code), and how many players bet the round.</summary>
public sealed record SunRongTableMoney(IReadOnlyList<SunRongGateTotal> Gates, long Bettors);

/// <summary>A player's position in a round: what it staked, and what the settlement gave back (null until it settled).</summary>
public readonly record struct SunRongPosition(long PlayerId, long Stake, long? Returned);

/// <summary>A settlement or void found the escrow or the bets not adding up: nothing was paid (CLAUDE.md rule 16).</summary>
public sealed class SunRongEscrowMismatchException(long roundId, string detail)
    : Exception($"Sun Rong round {roundId}: {detail}; nothing was paid.")
{
    public long RoundId { get; } = roundId;
}
