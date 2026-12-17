using Games.BatMon;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.BatMon;

/// <summary>A Bát Môn round's status, as <c>game.batmon_round.status</c> holds it (V750).</summary>
public enum BatMonRoundStatus : short
{
    Open = 1,
    Closed = 2,
    Settled = 3,
    Voided = 4,
    Voiding = 5,
}

/// <summary>The game's lease as a driver holds it: its host, its holder id and the epoch it was taken at.</summary>
public sealed record BatMonLease(string Host, Guid HolderId, long Epoch);

/// <summary>
/// A round as its row has it. <see cref="Outcome"/> and <see cref="Bonus"/> exist from the close on (a closed or settled round), never
/// before: nothing about them can leak while bets are taken (docs/cong/go88/HOP-DONG-BAT-MON.md §7).
/// </summary>
public sealed record BatMonRoundRecord(
    long Id,
    long Counter,
    BatMonRoundStatus Status,
    DateTimeOffset OpensAt,
    DateTimeOffset ClosesAt,
    DateTimeOffset SettlesAt,
    DateTimeOffset EndsAt,
    DateTimeOffset? ClosedAt,
    DateTimeOffset? SettledAt,
    DateTimeOffset? VoidedAt,
    Outcome? Outcome,
    BonusCells? Bonus,
    bool Steered,
    bool Jackpot)
{
    public bool IsLive => Status is BatMonRoundStatus.Open or BatMonRoundStatus.Closed or BatMonRoundStatus.Voiding;
}

/// <summary>The game's newest round (null before the first) and the database's clock, read in one statement: the narrator's view.</summary>
public sealed record BatMonRoundSeen(BatMonRoundRecord? Round, DateTimeOffset Clock);

/// <summary>A settled round as a table's road shows it: its number and its outcome.</summary>
public sealed record BatMonPaidRound(long Id, long Counter, Outcome Outcome);

/// <summary>A pop of a settled round: when it was decided, what it popped, the round's outcome (its pattern) and its largest shares.</summary>
public sealed record BatMonJackpotLine(
    long PopId, long RoundId, DateTimeOffset DecidedAt, long Amount, Outcome Outcome, IReadOnlyList<JackpotShare> Winners);

/// <summary>The lease row, the game's newest round and the database's clock, read together.</summary>
public sealed record BatMonStanding(
    BatMonLease? Holder,
    DateTimeOffset AcquiredAt,
    DateTimeOffset ExpiresAt,
    bool Offered,
    BatMonRoundRecord? Latest,
    DateTimeOffset Clock)
{
    public bool IsHeldAs(BatMonLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return Holder is { } holder && holder.HolderId == lease.HolderId && holder.Epoch == lease.Epoch;
    }

    /// <summary>The newest round can only be refunded: frozen already, or still open though the lease was taken after its close.</summary>
    public bool OnlyARefundIsLeft =>
        Latest is { Status: BatMonRoundStatus.Voiding } || (Latest is { Status: BatMonRoundStatus.Open } open && AcquiredAt > open.ClosesAt);
}

/// <summary>Which of the admin's levers laid a round's outcome (docs/THIET-KE-ADMIN-CAN-THIEP.md; contract §8.3).</summary>
public enum BatMonLever
{
    SetResult = 1,

    AutoLose = 2,
}

/// <summary>
/// A close: whether it applied, and then the outcome and the X2 cells it wrote, the lever that laid the outcome (none for a fair draw or a
/// pop), and the round's jackpot ask as the close decided it (popped or cancelled; null without one, or with the jackpot off).
/// </summary>
public sealed record BatMonClose(bool Closed, Outcome? Outcome, BonusCells? Bonus, BatMonLever? Lever, JackpotPop? Jackpot)
{
    public static readonly BatMonClose NotClosed = new(false, null, null, null, null);

    /// <summary>The round closed popping: its outcome is the pattern on the ask's gate.</summary>
    public bool Popped => Jackpot is { Status: JackpotPopStatus.Popped };
}

/// <summary>
/// One bet request — <c>6002</c> (one gate) or <c>6010</c> (several, each once) — under the id the host gave it when it arrived: the
/// ledger's key, what a request whose outcome was not known is sent again under.
/// </summary>
public sealed record BatMonBetRequest(Guid RequestId, long RoundId, long LoginId, long PlayerId, IReadOnlyList<BetStake> Stakes)
{
    /// <summary>The coins the request moves.</summary>
    public long Total => Stakes.Sum(stake => stake.Amount);
}

public enum BatMonBetVerdict
{
    Taken = 1,

    /// <summary>The ledger had the request already (a resend of one whose outcome was not known): nothing was applied twice.</summary>
    AlreadyTaken = 2,

    Refused = 3,
}

/// <summary>
/// What became of a request. Taken: its bets, what the player now holds on each of the eight gates of the round, and the balance after.
/// Refused: why, and the balance read under its lock when the ledger read one. AlreadyTaken: the bets the ledger took.
/// </summary>
public sealed record BatMonBetOutcome(
    BatMonBetVerdict Verdict,
    BetRefusal? Refusal,
    IReadOnlyList<BatMonBetRecord> Bets,
    IReadOnlyList<long>? Holding,
    long? Balance);

/// <summary>A bet as its row has it.</summary>
public sealed record BatMonBetRecord(long Id, Guid RequestId, long RoundId, long PlayerId, int Gate, long Amount, DateTimeOffset PlacedAt);

/// <summary>The escrow, the positions and the bets of a round do not hold the same stakes: nothing is paid (rule 16).</summary>
public sealed class BatMonEscrowMismatchException(long roundId, string detail)
    : Exception($"Bát Môn round {roundId}: {detail}; nothing was paid.")
{
    public long RoundId { get; } = roundId;
}
