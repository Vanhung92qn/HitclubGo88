using Games.TaiXiu;

namespace Platform.Infrastructure.Games.TaiXiu;

/// <summary>A round's status: the codes in <c>game.round.status</c> (V006).</summary>
public enum RoundStatus : short
{
    /// <summary>Taking bets.</summary>
    Open = 1,

    /// <summary>Bets frozen, dice drawn, every player's outcome stored; the money not yet paid.</summary>
    Closed = 2,

    /// <summary>Paid: escrow emptied to the players and the rake account.</summary>
    Settled = 3,

    /// <summary>Every stake refunded.</summary>
    Voided = 4,

    /// <summary>Bets frozen to be refunded; the money not yet back.</summary>
    Voiding = 5,
}

/// <summary>
/// The right to drive a game's rounds, as acquired: every transition names the <see cref="Epoch"/> it holds, and the
/// database refuses it once another acquisition bumped the epoch or the lease expired (THIET-KE-P5 §4.8).
/// </summary>
public sealed record TaiXiuLease(string Host, Guid HolderId, long Epoch);

/// <summary>A row of <c>game.round</c>.</summary>
public sealed record RoundRecord(
    long Id,
    long Sid,
    RoundStatus Status,
    RoundParameters Parameters,
    DateTimeOffset OpensAt,
    DateTimeOffset ClosesAt,
    DateTimeOffset? ClosedAt,
    DateTimeOffset? SettledAt,
    DateTimeOffset? VoidedAt,
    Dice? Dice,
    long? Matched);

/// <summary>
/// The game's newest round as one read found it — null before the first — and what the DATABASE's clock said in that read
/// (<c>clock_timestamp()</c>): the clock that stamped the round's own times, whatever the reading host's clock says.
/// </summary>
public sealed record RoundSeen(RoundRecord? Round, DateTimeOffset SeenAt);

/// <summary>
/// How the game stands at one reading of the database: whose its lease is and since when, and its newest round — read
/// in ONE statement, so the two are of the same instant. For what a draining driver SAYS of the round it leaves; nothing
/// is decided on it (every transition is fenced by the database when it is made).
/// </summary>
/// <param name="Holder">The lease as its row names it, expired or not; null before the first acquisition.</param>
/// <param name="AcquiredAt">When that lease was taken, on the database's clock.</param>
/// <param name="ExpiresAt">Until when it lets its holder act.</param>
/// <param name="Offered">Its holder is draining, and has offered it.</param>
/// <param name="Round">The newest round; null before the first.</param>
/// <param name="At">The database's clock at the reading.</param>
public sealed record GameStanding(TaiXiuLease? Holder, DateTimeOffset AcquiredAt, DateTimeOffset ExpiresAt, bool Offered, RoundRecord? Round, DateTimeOffset At)
{
    /// <summary>The lease is still the one acquired as <paramref name="lease"/>: nobody took it since — expired or not.</summary>
    public bool IsHeldAs(TaiXiuLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return Holder is { } holder && holder.HolderId == lease.HolderId && holder.Epoch == lease.Epoch;
    }

    /// <summary>
    /// The lease's holder can only refund the newest round: it is frozen to be refunded — or it is open under a lease
    /// taken after its close time: "no driver was there", so its close is refused for good and its freeze as missed is
    /// what applies (the store's AbsentAtClose). An open round past its close under a lease taken BEFORE that time is
    /// not one: its holder was there, and closes it, however late.
    /// </summary>
    public bool OnlyARefundIsLeft =>
        Round is { Status: RoundStatus.Voiding } || (Round is { Status: RoundStatus.Open } open && AcquiredAt > open.ClosesAt);
}

/// <summary>
/// A round's live totals (game.round_side): each side's money and players — the players as the room shows them (P7c §7): a
/// crowd pool's position replaced by the crowd names its chunks in the round are shown under.
/// </summary>
public readonly record struct SideTotals(long TaiStake, int TaiPlayers, long XiuStake, int XiuPlayers)
{
    /// <summary>What the crowd adds to Tài's players over the positions: its names shown, less its pool's position.</summary>
    public int TaiCrowd { get; init; }

    /// <summary>What the crowd adds to Xỉu's players over the positions: its names shown, less its pool's position.</summary>
    public int XiuCrowd { get; init; }
}

/// <summary>
/// A player's position in a round (game.round_player): its side and stake, and — once the round closed — what balancing
/// refunded, what it is paid and the rake taken (all three null before the close).
/// </summary>
public sealed record PositionRecord(long PlayerId, Side Side, long Stake, long? Refund, long? Payout, long? Rake);

/// <summary>One bet of a round with dice, as its session detail (1007) shows it.</summary>
/// <param name="Refund">What balancing gave back to this bet.</param>
public sealed record SessionBetRecord(Side Side, string DisplayName, long Amount, long Refund, DateTimeOffset PlacedAt);

/// <summary>A round with dice, and its newest bets in the order they were placed.</summary>
public sealed record SessionDetailRecord(RoundRecord Round, IReadOnlyList<SessionBetRecord> Bets);

/// <summary>One settled round of a player's bet history (1009): the player's side, stake and outcome in it.</summary>
/// <param name="PlacedAt">When the player's first bet of the round went in.</param>
public sealed record BetHistoryRecord(long Sid, Side Side, Dice Dice, long Stake, long Refund, long Payout, DateTimeOffset PlacedAt);

/// <summary>
/// The jackpot a round's close leaves to show with its dice (generation B's 1003, docs/cong/go88/HOP-DONG-TAI-XIU.md §3.4): the pool as its
/// row holds it now — back at its seed when the round popped —, and what the round popped, null when it popped nothing.
/// </summary>
public sealed record TaiXiuJackpotAtClose(long Pool, long? Popped);

/// <summary>A player who had bet in a round refunded whole: the round's session, and when it was refunded.</summary>
public sealed record RefundedBettorRecord(long Sid, DateTimeOffset VoidedAt, long PlayerId);

/// <summary>A chat line (game.chat_message), with its writer and the writer's display name as it is now.</summary>
/// <param name="PlayerId">Who wrote it: never sent to a client — a line told to nobody else is told to its writer's zones.</param>
/// <param name="WrittenAt">
/// When the DATABASE stamped it (<c>clock_timestamp()</c> as it was inserted): how long a line has waited is told against
/// the database's clock of a read (<see cref="ChatRead.SeenAt"/>), never a host's.
/// </param>
public sealed record ChatLineRecord(long Id, long PlayerId, string DisplayName, string Body, DateTimeOffset WrittenAt);

/// <summary>One read of the chat.</summary>
/// <param name="Lines">The lines read, oldest first.</param>
/// <param name="SeenAt">What the database's clock said in that read.</param>
/// <param name="Behind">How many more lines the read was asked for and left behind its limit.</param>
public sealed record ChatRead(IReadOnlyList<ChatLineRecord> Lines, DateTimeOffset SeenAt, int Behind);

/// <summary>
/// Bets sent to the ledger together. <see cref="Key"/> names this batch for good — a retry after an outcome that was not
/// known resends the SAME batch under the same key (CLAUDE.md rule 10) — and is unique to it: the writer that forms
/// batches puts its own instance and a counter in it.
/// </summary>
public sealed record BetBatch(long RoundId, string Key, IReadOnlyList<BetRequest> Bets);

/// <summary>What a taken bet answers the player with (1000): its player's total on the side, and the side's totals.</summary>
public readonly record struct BetReceipt(long PlayerSideStake, long SideStake, long SidePlayers);

/// <summary>
/// The fate of every bet of a batch: taken (with its receipt) or refused. A refusal without a reason is a bet the batch
/// was resent for after an unknown outcome, and that the first, applied attempt had refused: the reason was not kept.
/// </summary>
public sealed record BetBatchOutcome(IReadOnlyDictionary<Guid, BetReceipt> Taken, IReadOnlyDictionary<Guid, BetRefusal?> Refused);

/// <summary>
/// A round's escrow does not hold what its stored outcome pays out — a bug somewhere upstream. The settlement or void is
/// refused and the round stays where it was, for an operator to look at: money is never paid by numbers that do not add
/// up (CLAUDE.md rule 16).
/// </summary>
public sealed class EscrowMismatchException(long roundId, string detail)
    : Exception($"Round {roundId}: {detail}; nothing was paid.")
{
    public long RoundId { get; } = roundId;
}
