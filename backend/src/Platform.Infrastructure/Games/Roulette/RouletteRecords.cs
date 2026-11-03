using Games.Roulette;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.Roulette;

/// <summary>A round's status: the numbers of game.roulette_round.status (V190).</summary>
public enum RouletteRoundStatus : short
{
    Open = 1,
    Closed = 2,
    Settled = 3,
    Voided = 4,
    Voiding = 5,
}

/// <summary>The lease of a Roulette game as one process holds it: transitions name its holder and epoch.</summary>
public sealed record RouletteLease(string Host, Guid HolderId, long Epoch);

/// <summary>
/// A round as its row has it. It has no <see cref="Result"/> until the close draws one or an admin lever lays it; from the
/// close on nothing changes (V190).
/// </summary>
/// <param name="Result">Where the ball lands, 0..36; never on the wire before phase 4.</param>
/// <param name="Steered">One of the admin's levers chose the result.</param>
/// <param name="LuckyNumbers">The numbers the Wealth God scattered gold on (<see cref="WealthGod"/>); secret as the result is.</param>
public sealed record RouletteRoundRecord(
    long Id,
    long Gn,
    RouletteRoundStatus Status,
    long MinimumStake,
    RoundTimes Times,
    DateTimeOffset? ClosedAt,
    DateTimeOffset? SettledAt,
    DateTimeOffset? VoidedAt,
    int? Result,
    bool Steered,
    IReadOnlyList<int>? LuckyNumbers = null)
{
    /// <summary>Live: its money is not done (open, closed, frozen to void).</summary>
    public bool IsLive => Status is RouletteRoundStatus.Open or RouletteRoundStatus.Closed or RouletteRoundStatus.Voiding;
}

/// <summary>The newest round, if any, with the database's clock at the instant it was read.</summary>
public sealed record RouletteRoundSeen(RouletteRoundRecord? Round, DateTimeOffset Clock);

/// <summary>The lease's row and the newest round, read in one statement.</summary>
public sealed record RouletteStanding(
    RouletteLease? Holder,
    DateTimeOffset AcquiredAt,
    DateTimeOffset ExpiresAt,
    bool Offered,
    RouletteRoundRecord? Latest,
    DateTimeOffset Clock)
{
    /// <summary>The lease is still the one acquired as <paramref name="lease"/>: nobody took it since — expired or not.</summary>
    public bool IsHeldAs(RouletteLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return Holder is { } holder && holder.HolderId == lease.HolderId && holder.Epoch == lease.Epoch;
    }

    /// <summary>The holder can only refund the newest round: it is frozen, or open under a lease taken after its close time.</summary>
    public bool OnlyARefundIsLeft =>
        Latest is { Status: RouletteRoundStatus.Voiding } || (Latest is { Status: RouletteRoundStatus.Open } open && AcquiredAt > open.Times.Closes);
}

/// <summary>Which admin lever chose a close's number (docs/THIET-KE-ROULETTE.md §4.13): set result before auto-lose.</summary>
public enum RouletteLever
{
    /// <summary>The admin's pending number (game.roulette_result_override), one round.</summary>
    SetResult = 1,

    /// <summary>The standing auto-lose dial (game.result_control): a number that keeps the house the most.</summary>
    AutoLose = 2,

    /// <summary>An operator's ask that popped the jackpot (game.jackpot_pop): the ball lands on its number.</summary>
    Jackpot = 3,
}

/// <summary>A settled round as the road and the statistics draw it: its number, whether the Wealth God came, whether the jackpot popped.</summary>
public readonly record struct RouletteRoadRow(int Number, bool Lucky, bool Popped);

/// <summary>A close: whether it applied, the number it wrote, and the lever that chose it, if any.</summary>
/// <param name="Jackpot">The round's ask, as the close decided it; null when it had none.</param>
public sealed record RouletteClose(bool Closed, int? Result, RouletteLever? Lever, JackpotPop? Jackpot = null);

/// <summary>A batch of requests posted as one ledger transaction; <see cref="Key"/> is the same on every resend of it.</summary>
public sealed record RouletteBetBatch(long RoundId, string Key, IReadOnlyList<BetRequest> Requests);

/// <summary>What a request came to.</summary>
public enum RouletteBetFate
{
    /// <summary>Taken by this batch.</summary>
    Taken = 1,

    /// <summary>
    /// Already in the round: a resend of a request whose (round, player, idx) was taken before, or a request whose totals the
    /// player already holds — nothing taken.
    /// </summary>
    AlreadyTaken = 2,

    /// <summary>Refused; <see cref="RouletteBetAnswer.Refusal"/> says why, when it is known.</summary>
    Refused = 3,
}

/// <summary>
/// One request's answer. <see cref="Stakes"/> is what its player holds on each gate of the round once the batch is in, for a
/// request that is in the round; empty for a refused one. <see cref="Balance"/> is the player's main balance once the batch is
/// in, as its transaction read it under lock; null when the answer was read rather than posted.
/// </summary>
public sealed record RouletteBetAnswer(RouletteBetFate Fate, BetRefusal? Refusal, IReadOnlyDictionary<int, long> Stakes, long? Balance = null);

/// <summary>Every request of a batch, by request id.</summary>
public sealed record RouletteBetBatchOutcome(IReadOnlyDictionary<Guid, RouletteBetAnswer> Answers);

/// <summary>One player's live stakes in a round by gate, and the highest request number (idx) of theirs it ever took; 0 when none.</summary>
public sealed record RoulettePlayerStakes(IReadOnlyDictionary<int, long> Stakes, long LastIndex);

/// <summary>
/// The client's <c>cancel-bet</c>, as it arrives: it names no gate — it takes back all the player has in the round
/// (GameState3959.ts:193-232).
/// </summary>
/// <param name="RequestId">Chosen by the host when it arrives: the ledger key, kept on every resend of an outcome not known.</param>
/// <param name="CommandId">The client's command: a copy of it is answered from the first, never done again.</param>
public sealed record RouletteCancelRequest(Guid RequestId, long RoundId, long LoginId, long PlayerId, string CommandId);

/// <summary>Why a cancel moved nothing. The client hears them all as <c>0049</c>.</summary>
public enum RouletteCancelRefusal
{
    /// <summary>The round no longer takes bets, or has not begun to.</summary>
    BettingClosed = 1,

    /// <summary>The login that sent it has ended, or is not the player's.</summary>
    SessionEnded = 2,

    /// <summary>The player holds nothing in the round.</summary>
    NothingToCancel = 3,
}

/// <summary>What a cancel came to.</summary>
/// <param name="Refusal">Null when it was done, now or by an earlier copy.</param>
/// <param name="Cancelled">What came back, gate by gate: the client's <c>cbd</c>; empty when refused.</param>
/// <param name="Stakes">What the player holds once it is done: empty, unless a later bet came in after an earlier copy.</param>
public sealed record RouletteCancelOutcome(
    RouletteCancelRefusal? Refusal,
    IReadOnlyDictionary<int, long> Cancelled,
    IReadOnlyDictionary<int, long> Stakes)
{
    /// <summary>The money that came back.</summary>
    public long Amount => Cancelled.Values.Sum();
}

/// <summary>A settlement, void or cancel found the escrow or the bets not adding up: nothing was paid (CLAUDE.md rule 16).</summary>
public sealed class RouletteEscrowMismatchException(long roundId, string detail)
    : Exception($"Roulette round {roundId}: {detail}; nothing was paid.")
{
    public long RoundId { get; } = roundId;
}
