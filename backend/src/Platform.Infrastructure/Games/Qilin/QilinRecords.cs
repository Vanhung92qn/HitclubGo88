using Games.Qilin;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.Qilin;

/// <summary>A round's status: the numbers of game.qilin_round.status (V290).</summary>
public enum QilinRoundStatus : short
{
    Open = 1,
    Closed = 2,
    Settled = 3,
    Voided = 4,
    Voiding = 5,
}

/// <summary>Where a round's throw came from: game.qilin_round.source (V290).</summary>
public enum QilinThrowSource : short
{
    /// <summary>The dice: a plain draw of the cryptographic generator.</summary>
    Dice = 1,

    /// <summary>The admin's result for the round (docs/THIET-KE-QILIN.md §10).</summary>
    SetResult = 2,

    /// <summary>Auto-lose: the throw that keeps the house the most.</summary>
    AutoLose = 3,

    /// <summary>A jackpot pop: three gems of the pop's gate, the qilin stopping on a tile that wins it (docs/THIET-KE-QILIN.md §11).</summary>
    Jackpot = 4,
}

/// <summary>The lease of Kỳ Lân's game as one process holds it: transitions name its holder and epoch.</summary>
public sealed record QilinLease(string Host, Guid HolderId, long Epoch);

/// <summary>A round's throw as its row holds it, from the close on: the walk (start, dice, stop), the minislot's gems, where it came from.</summary>
public sealed record QilinThrow(Walk Walk, SlotGems Gems, QilinThrowSource Source)
{
    /// <summary>Three alike gems: the round popped the jackpot on that gate (V290 keeps it a gate the stop wins).</summary>
    public bool PopsJackpot => Gems.AllAlike;
}

/// <summary>
/// A round as its row has it. 🔴 Its throw is null until the close: the database holds no result while bets are taken (V290's CHECK),
/// so no read of an open round can carry one.
/// </summary>
/// <param name="StartPosition">Where the qilin stood when the round opened.</param>
public sealed record QilinRoundRecord(
    long Id,
    long Gn,
    QilinRoundStatus Status,
    long MinimumStake,
    long MaximumStake,
    RoundTimes Times,
    DateTimeOffset? ClosedAt,
    DateTimeOffset? SettledAt,
    DateTimeOffset? VoidedAt,
    int StartPosition,
    QilinThrow? Throw)
{
    /// <summary>Live: its money is not done (open, closed, frozen to void).</summary>
    public bool IsLive => Status is QilinRoundStatus.Open or QilinRoundStatus.Closed or QilinRoundStatus.Voiding;

    /// <summary>Where the round leaves the qilin: its stop once thrown, its start otherwise (open, or voided before throwing).</summary>
    public int Position => Throw?.Walk.End ?? StartPosition;
}

/// <summary>
/// The newest round, if any, with the database's clock and the jackpot's meter, all read in ONE statement.
/// </summary>
/// <param name="Pot">The game's jackpot pool (game.jackpot_pool.amount); null when the game has none.</param>
public sealed record QilinRoundSeen(QilinRoundRecord? Round, DateTimeOffset Clock, long? Pot);

/// <summary>A close: whether the round closed, and the throw it closed with.</summary>
/// <param name="Jackpot">The round's jackpot ask as its close decided it (popped or cancelled); null when it had none, or none was decided.</param>
public sealed record QilinClose(bool Closed, QilinThrow? Throw, JackpotPop? Jackpot = null);

/// <summary>The lease's row and the newest round, read in one statement.</summary>
public sealed record QilinStanding(
    QilinLease? Holder,
    DateTimeOffset AcquiredAt,
    DateTimeOffset ExpiresAt,
    bool Offered,
    QilinRoundRecord? Latest,
    DateTimeOffset Clock)
{
    /// <summary>The lease is still the one acquired as <paramref name="lease"/>: nobody took it since — expired or not.</summary>
    public bool IsHeldAs(QilinLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return Holder is { } holder && holder.HolderId == lease.HolderId && holder.Epoch == lease.Epoch;
    }

    /// <summary>The holder can only refund the newest round: it is frozen, or open under a lease taken after its close time.</summary>
    public bool OnlyARefundIsLeft =>
        Latest is { Status: QilinRoundStatus.Voiding } || (Latest is { Status: QilinRoundStatus.Open } open && AcquiredAt > open.Times.Closes);
}

/// <summary>
/// One betting request of a player: a chip on one gate (900) or the rebet of every gate (1953). Taken whole or refused whole, in
/// ONE ledger transaction (docs/THIET-KE-QILIN.md §8.1-8.2).
/// </summary>
/// <param name="RequestId">Chosen by the host when the request arrives and kept while it retries it: the key a resend meets.</param>
/// <param name="RoundId">The round the host pinned the request to; a retry names the same one.</param>
/// <param name="RoundNumber">The round's number as the host read it: another round's is refused as closed.</param>
public sealed record QilinBetRequest(Guid RequestId, long RoundId, long RoundNumber, long LoginId, long PlayerId, IReadOnlyList<BetStake> Stakes);

/// <summary>
/// What a request came to. <see cref="Holding"/> is what the player holds on each gate of the round (by id) once the request is in
/// — or as it stands, for a refused one. <see cref="Balance"/> is the main balance after the request, as its transaction read it
/// under lock; null when the request was found already applied, or refused before its transaction.
/// </summary>
public sealed record QilinBetOutcome(BetRefusal? Refusal, bool AlreadyTaken, IReadOnlyDictionary<int, long> Holding, long? Balance)
{
    /// <summary>The request is in the round: taken by this call or by an earlier attempt of it.</summary>
    public bool Taken => Refusal is null;
}

/// <summary>A gate's money in a round: its real stake, and how many players bet it.</summary>
public readonly record struct QilinGateTotal(int Gate, long Stake, long Players);

/// <summary>The money on the table: each gate bet (by id), and how many players bet the round.</summary>
public sealed record QilinTableMoney(IReadOnlyList<QilinGateTotal> Gates, long Bettors);

/// <summary>A player's position in a round: what it staked, and what the settlement gave back (null until it settled).</summary>
public readonly record struct QilinPosition(long PlayerId, long Stake, long? Returned);

/// <summary>A settlement or void found the escrow or the bets not adding up: nothing was paid (CLAUDE.md rule 16).</summary>
public sealed class QilinEscrowMismatchException(long roundId, string detail)
    : Exception($"Qilin round {roundId}: {detail}; nothing was paid.")
{
    public long RoundId { get; } = roundId;
}

/// <summary>A guest as the virtual table and the virtual top know it: its id and its name, never its money.</summary>
public sealed record QilinBot(long PlayerId, string DisplayName);

/// <summary>A crowd name (kind 3) as read: its id, its name, and when it was made, what CrowdNames places it by.</summary>
public readonly record struct QilinCrowdName(long Id, string DisplayName, DateTimeOffset CreatedAt)
{
    public CrowdIdentity Identity => new(Id, CreatedAt);
}
