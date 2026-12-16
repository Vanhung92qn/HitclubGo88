using Games.Keno.TwentyOfEighty;

namespace Platform.Infrastructure.Games.Keno.TwentyOfEighty;

/// <summary>A Keno 2415 round's status: the numbers of game.keno_twenty_of_eighty_round.status (V690).</summary>
public enum KenoTwentyOfEightyRoundStatus : short
{
    Open = 1,
    Closed = 2,
    Settled = 3,
    Voided = 4,
    Voiding = 5,
}

/// <summary>The lease of Keno 2415 as one process holds it: transitions name its holder and epoch.</summary>
public sealed record KenoTwentyOfEightyLease(string Host, Guid HolderId, long Epoch);

/// <summary>
/// A round as its row has it. It has no <see cref="Balls"/> until the close draws them or an admin lever lays them; from the close on
/// nothing changes (V690). The balls reach the wire only once the round is settled (docs/cong/go88/HOP-DONG-KENO.md §3.4).
/// </summary>
/// <param name="Counter">The table's number of the round: round.counter and round.name on the wire.</param>
/// <param name="Steered">One of the admin's levers chose the balls.</param>
public sealed record KenoTwentyOfEightyRoundRecord(
    long Id,
    short TableId,
    long Counter,
    KenoTwentyOfEightyRoundStatus Status,
    DateTimeOffset OpensAt,
    DateTimeOffset ClosesAt,
    DateTimeOffset SettlesAt,
    DateTimeOffset EndsAt,
    DateTimeOffset? ClosedAt,
    DateTimeOffset? SettledAt,
    DateTimeOffset? VoidedAt,
    TwentyOfEightyDraw? Balls,
    bool Steered)
{
    /// <summary>Live: its money is not done (open, closed, frozen to void).</summary>
    public bool IsLive => Status is KenoTwentyOfEightyRoundStatus.Open or KenoTwentyOfEightyRoundStatus.Closed or KenoTwentyOfEightyRoundStatus.Voiding;
}

/// <summary>The lease's row and the table's newest round, read in one statement, with the database's clock.</summary>
public sealed record KenoTwentyOfEightyStanding(
    KenoTwentyOfEightyLease? Holder,
    DateTimeOffset AcquiredAt,
    DateTimeOffset ExpiresAt,
    bool Offered,
    KenoTwentyOfEightyRoundRecord? Latest,
    DateTimeOffset Clock)
{
    /// <summary>The lease is still the one acquired as <paramref name="lease"/>: nobody took it since — expired or not.</summary>
    public bool IsHeldAs(KenoTwentyOfEightyLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return Holder is { } holder && holder.HolderId == lease.HolderId && holder.Epoch == lease.Epoch;
    }

    /// <summary>The holder can only refund the newest round: it is frozen, or open under a lease taken after its close time.</summary>
    public bool OnlyARefundIsLeft =>
        Latest is { Status: KenoTwentyOfEightyRoundStatus.Voiding } || (Latest is { Status: KenoTwentyOfEightyRoundStatus.Open } open && AcquiredAt > open.ClosesAt);
}

/// <summary>Which admin lever chose a close's balls (docs/THIET-KE-ADMIN-CAN-THIEP.md): a set result before auto-lose.</summary>
public enum KenoTwentyOfEightyLever
{
    /// <summary>The admin's pending twenty balls for the table (game.keno_twenty_of_eighty_result_override), one round.</summary>
    SetResult = 1,

    /// <summary>The standing auto-lose dial (game.result_control): the candidate draw the house keeps the most on.</summary>
    AutoLose = 2,
}

/// <summary>A close: whether it applied, the balls it wrote, the lever that chose them, if any.</summary>
public sealed record KenoTwentyOfEightyClose(bool Closed, TwentyOfEightyDraw? Balls, KenoTwentyOfEightyLever? Lever);

/// <summary>
/// One bet as the client sends it (docs/cong/go88/HOP-DONG-KENO.md §4.4): one gate and one amount a request, in coins.
/// </summary>
/// <param name="RequestId">Chosen by the host when the request arrives: the ledger key, kept on every resend of an outcome not known.</param>
/// <param name="Amount">Coins: a whole number of K (<see cref="TwentyOfEightyRules.CoinsOf"/>).</param>
public sealed record KenoTwentyOfEightyBetRequest(Guid RequestId, long RoundId, long LoginId, long PlayerId, TwentyOfEightyBetType Type, long Amount);

/// <summary>What a bet request came to.</summary>
public enum KenoTwentyOfEightyBetVerdict
{
    /// <summary>Taken by this call.</summary>
    Taken = 1,

    /// <summary>Taken before under the same request id: a resend, nothing taken now.</summary>
    AlreadyTaken = 2,

    /// <summary>Refused, nothing taken: <see cref="KenoTwentyOfEightyBetOutcome.Refusal"/> says why.</summary>
    Refused = 3,
}

/// <summary>Why a bet was refused.</summary>
public enum KenoTwentyOfEightyBetRefusal
{
    /// <summary>The round does not take bets now, on the database's clock: not yet open, closed, or gone.</summary>
    NotOpen = 1,

    /// <summary>The player's main balance, read under its lock, is below the stake.</summary>
    NotEnoughCoins = 2,

    /// <summary>The login that sent it is no longer live, or is not the player's.</summary>
    LoginNotLive = 3,
}

/// <summary>
/// What a bet came to. <see cref="Bet"/>: the row it was taken as, for a bet that is in the round. <see cref="Balance"/>: the player's main
/// balance once it is in (or as its transaction read it, for a refusal under lock); null when the outcome was read or refused before any lock.
/// </summary>
public sealed record KenoTwentyOfEightyBetOutcome(
    KenoTwentyOfEightyBetVerdict Verdict,
    KenoTwentyOfEightyBetRefusal? Refusal,
    KenoTwentyOfEightyBetRecord? Bet,
    long? Balance);

/// <summary>A bet as its row has it.</summary>
/// <param name="RateHundredths">What a win returns, the stake included, in hundredths: the rate the bet was taken at.</param>
public sealed record KenoTwentyOfEightyBetRecord(
    long Id,
    Guid RequestId,
    long RoundId,
    long PlayerId,
    TwentyOfEightyBetType Type,
    long Amount,
    int RateHundredths,
    DateTimeOffset PlacedAt);

/// <summary>A settlement or void found the escrow, the bets or the positions not adding up: nothing was paid (CLAUDE.md rule 16).</summary>
public sealed class KenoTwentyOfEightyEscrowMismatchException(long roundId, string detail)
    : Exception($"Keno 2415 round {roundId}: {detail}; nothing was paid.")
{
    public long RoundId { get; } = roundId;
}
