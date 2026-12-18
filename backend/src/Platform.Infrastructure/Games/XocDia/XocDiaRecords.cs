using Games.XocDia;
using Games.XocDia.SevenGates;

namespace Platform.Infrastructure.Games.XocDia;

/// <summary>A round's status: the numbers of game.xocdia_round.status (V023).</summary>
public enum XocDiaRoundStatus : short
{
    Open = 1,
    Closed = 2,
    Settled = 3,
    Voided = 4,
    Voiding = 5,
}

/// <summary>The lease of a version's game as one process holds it (one lease drives all its rooms). Transitions name its holder and epoch.</summary>
public sealed record XocDiaLease(string Host, Guid HolderId, long Epoch);

/// <summary>
/// A round as its row has it, in one room (its index). Its <see cref="Draw"/> is the four-coin result committed to at the open;
/// <see cref="Slot"/> the four cells of 2009's Phoenix jackpot, laid at its close while the jackpot runs (V803), null otherwise.
/// </summary>
public sealed record XocDiaRoundRecord(
    long Id,
    short Room,
    long Gn,
    XocDiaRoundStatus Status,
    long MinimumStake,
    RoundTimes Times,
    DateTimeOffset? ClosedAt,
    DateTimeOffset? SettledAt,
    DateTimeOffset? VoidedAt,
    RoundDraw Draw,
    IReadOnlyList<int>? Slot = null)
{
    /// <summary>Live: its money is not done (open, closed, frozen to void).</summary>
    public bool IsLive => Status is XocDiaRoundStatus.Open or XocDiaRoundStatus.Closed or XocDiaRoundStatus.Voiding;

    /// <summary>
    /// Whether the round popped its jackpot: its cells show the bowl's figure three or four times — which the database holds to be
    /// exactly when it popped (V803's trigger at COMMIT) —, so a host that reads the round knows it without reading the pop.
    /// </summary>
    public bool PoppedJackpot => Slot is { } cells && XocDiaSevenGatesSlot.Pops(cells, Draw.Coins.WhiteCount);
}

/// <summary>A room's newest round, if any, with the database's clock at the instant it was read.</summary>
public sealed record XocDiaRoundSeen(XocDiaRoundRecord? Round, DateTimeOffset Clock);

/// <summary>
/// Each of the version's rooms' newest round, if any (every room's index a key), with the database's clock of the one read —
/// and, for the version that keeps a jackpot, the jackpot as the same statement read it (<see cref="XocDiaJackpotSeen"/>).
/// </summary>
public sealed record XocDiaRoomsSeen(IReadOnlyDictionary<short, XocDiaRoundRecord?> Rounds, DateTimeOffset Clock, XocDiaJackpotSeen? Jackpot = null);

/// <summary>The lease's row (shared by the version's rooms), read with the database's clock.</summary>
public sealed record XocDiaLeaseStanding(
    XocDiaLease? Holder,
    DateTimeOffset AcquiredAt,
    DateTimeOffset ExpiresAt,
    bool Offered,
    DateTimeOffset Clock)
{
    /// <summary>The lease is still the one acquired as <paramref name="lease"/>: nobody took it since — expired or not.</summary>
    public bool IsHeldAs(XocDiaLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return Holder is { } holder && holder.HolderId == lease.HolderId && holder.Epoch == lease.Epoch;
    }
}

/// <summary>
/// A batch of bet requests posted as ONE ledger transaction; <see cref="Key"/> is the same on every resend of it (what the
/// ledger reads back on an unknown outcome). The requests are increments, each with its own server <c>RequestId</c>.
/// </summary>
public sealed record XocDiaBetBatch(long RoundId, string Key, IReadOnlyList<BetRequest> Requests);

/// <summary>What a request came to.</summary>
public enum XocDiaBetFate
{
    /// <summary>Taken by this batch (every accepted increment moves money — increments are never zero).</summary>
    Taken = 1,

    /// <summary>Refused; <see cref="XocDiaBetAnswer.Refusal"/> says why, when it is known.</summary>
    Refused = 3,
}

/// <summary>
/// One request's answer. <see cref="GateTotals"/> is what its player holds on each gate of the round once the batch is in —
/// the client's <c>teb</c>; empty for a refused one. <see cref="Balance"/> is the player's main balance once the batch is in,
/// as its transaction read it under lock (the client's <c>m</c>); null when the answer was read rather than posted.
/// </summary>
public sealed record XocDiaBetAnswer(XocDiaBetFate Fate, BetRefusal? Refusal, IReadOnlyDictionary<int, long> GateTotals, long? Balance = null);

/// <summary>Every request of a batch, by request id.</summary>
public sealed record XocDiaBetBatchOutcome(IReadOnlyDictionary<Guid, XocDiaBetAnswer> Answers);

/// <summary>A bet as the narrator tells it: its row, and its player's display name — the client finds a seat by the name.</summary>
public sealed record XocDiaNamedBet(long BetId, long PlayerId, string DisplayName, int Gate, long Amount);

/// <summary>A player's position in a round, with its display name: what it staked, and what it got back (null until settled).</summary>
public sealed record XocDiaRoundPlayer(long PlayerId, string DisplayName, long Stake, long? Returned);

/// <summary>
/// One round of a player's bet history in a room: its number, status and opening, what the player staked and got back, and
/// on each gate its stake. <see cref="WhiteCount"/> — the result — only once the round is SETTLED: a result is never told
/// before the plate is opened, nor of a round that was refunded.
/// </summary>
public sealed record XocDiaHistoryRound(
    long Gn, XocDiaRoundStatus Status, DateTimeOffset OpensAt, long Stake, long? Returned, int? WhiteCount, IReadOnlyDictionary<int, long> Gates);

/// <summary>A bettor of a room's ranking: its name and what it staked in the window.</summary>
public sealed record XocDiaTopBettor(long PlayerId, string DisplayName, long Total);

/// <summary>
/// A name of the crowd the virtual table's guests are drawn from (docs/THIET-KE-BOT-CHUNG.md §2.1): a player of kind 3 that is
/// no game's pool — a name, no wallet, no login — shown under its display name as anyone.
/// </summary>
public sealed record XocDiaCrowdName(long Id, DateTimeOffset CreatedAt, string DisplayName);

/// <summary>A settlement or void found the escrow or the result not adding up: nothing was paid (CLAUDE.md rule 16).</summary>
public sealed class XocDiaEscrowMismatchException(long roundId, string detail)
    : Exception($"Xóc Đĩa round {roundId}: {detail}; nothing was paid.")
{
    public long RoundId { get; } = roundId;
}
