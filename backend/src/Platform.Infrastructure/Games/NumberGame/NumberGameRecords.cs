using Games.NumberGame;

namespace Platform.Infrastructure.Games.NumberGame;

/// <summary>A Number Game 609 round's status: the numbers of game.number_game_round.status (V900).</summary>
public enum NumberGameRoundStatus : short
{
    /// <summary>A segment of it is open or closed: its money is not done.</summary>
    Running = 1,

    /// <summary>All three balls out and paid.</summary>
    Settled = 3,

    Voided = 4,

    /// <summary>Frozen to void: no more bets, the unsettled stakes wait to be refunded.</summary>
    Voiding = 5,
}

/// <summary>A segment's status: the numbers of game.number_game_segment.status (V900).</summary>
public enum NumberGameSegmentStatus : short
{
    /// <summary>Written at the round's open, waiting its turn.</summary>
    Pending = 0,

    /// <summary>Taking bets.</summary>
    Open = 1,

    /// <summary>Its ball drawn and fixed, not yet paid. 🔴 The ball reaches no wire at this status (contract §3.4).</summary>
    Closed = 2,

    /// <summary>Paid, and the ball published.</summary>
    Settled = 3,

    Voided = 4,
}

/// <summary>The lease of Number Game 609 as one process holds it — one lease for all six tables; transitions name its holder and epoch.</summary>
public sealed record NumberGameLease(string Host, Guid HolderId, long Epoch);

/// <summary>A round as its row has it: the table, its number, and the rhythm every segment of it runs on.</summary>
/// <param name="Counter">The table's number of the round.</param>
/// <param name="SegmentSeconds">How long each of its three windows takes bets.</param>
public sealed record NumberGameRoundRecord(
    long Id,
    short TableId,
    long Counter,
    NumberGameRoundStatus Status,
    DateTimeOffset OpensAt,
    short SegmentSeconds,
    DateTimeOffset EndsAt,
    DateTimeOffset? SettledAt,
    DateTimeOffset? VoidedAt)
{
    /// <summary>Live: its money is not done (running, or frozen to void).</summary>
    public bool IsLive => Status is NumberGameRoundStatus.Running or NumberGameRoundStatus.Voiding;

    /// <summary>The table this round is of.</summary>
    public NumberGameTable Table => NumberGameTable.ById(TableId);
}

/// <summary>
/// One of a round's three betting windows as its row has it. <see cref="Id"/> is what the wire carries as <c>odds.id</c> and what a bet
/// comes back under as <c>ball_id</c>. It has no <see cref="Ball"/> until its close draws one or an admin lever lays it, and from the
/// close on nothing changes (V900).
/// </summary>
/// <param name="Steered">One of the admin's levers chose the ball.</param>
public sealed record NumberGameSegmentRecord(
    long Id,
    long RoundId,
    short TableId,
    short Segment,
    NumberGameSegmentStatus Status,
    DateTimeOffset OpensAt,
    DateTimeOffset ClosesAt,
    short? Ball,
    bool Steered,
    DateTimeOffset? ClosedAt,
    DateTimeOffset? SettledAt)
{
    /// <summary>🔴 Whether the ball may go out: only a settled segment's does (contract §3.4).</summary>
    public short? PublishedBall => Status == NumberGameSegmentStatus.Settled ? Ball : null;
}

/// <summary>A round and its three segments, in order, read together.</summary>
public sealed record NumberGameRoundState(NumberGameRoundRecord Round, IReadOnlyList<NumberGameSegmentRecord> Segments)
{
    /// <summary>The window now taking bets, if any.</summary>
    public NumberGameSegmentRecord? Open => Segments.FirstOrDefault(s => s.Status == NumberGameSegmentStatus.Open);

    /// <summary>The window whose ball is drawn and not yet paid, if any.</summary>
    public NumberGameSegmentRecord? Closed => Segments.FirstOrDefault(s => s.Status == NumberGameSegmentStatus.Closed);

    /// <summary>The segment of that number (1..3).</summary>
    public NumberGameSegmentRecord At(int segment) =>
        Segments.FirstOrDefault(s => s.Segment == segment)
        ?? throw new ArgumentOutOfRangeException(nameof(segment), segment, $"Round {Round.Id} has no segment {segment}.");

    /// <summary>🔴 The balls that may go out, in order, stopping at the first that may not (contract §3.4).</summary>
    public IReadOnlyList<int> PublishedBalls => Segments
        .OrderBy(s => s.Segment)
        .TakeWhile(s => s.PublishedBall is not null)
        .Select(s => (int)s.PublishedBall!.Value)
        .ToList();

    /// <summary>Every ball already drawn, published or not: what the next draw comes out of, and what a settlement reads.</summary>
    public NumberGamePool Pool => NumberGamePool.After(
        NumberGameBoard.Of(Round.Table.Variant),
        Segments.OrderBy(s => s.Segment).TakeWhile(s => s.Ball is not null).Select(s => (int)s.Ball!.Value));
}

/// <summary>The lease's row and the database's clock, read in one statement.</summary>
public sealed record NumberGameStanding(
    NumberGameLease? Holder,
    DateTimeOffset AcquiredAt,
    DateTimeOffset ExpiresAt,
    bool Offered,
    DateTimeOffset Clock)
{
    /// <summary>The lease is still the one acquired as <paramref name="lease"/>: nobody took it since — expired or not.</summary>
    public bool IsHeldAs(NumberGameLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return Holder is { } holder && holder.HolderId == lease.HolderId && holder.Epoch == lease.Epoch;
    }
}

/// <summary>Which admin lever chose a close's ball (docs/THIET-KE-ADMIN-CAN-THIEP.md): a set result before auto-lose.</summary>
public enum NumberGameLever
{
    /// <summary>The admin's pending balls for the table (game.number_game_result_override), one round.</summary>
    SetResult = 1,

    /// <summary>The standing auto-lose dial (game.result_control): of the balls still in the drum, one the house keeps most on.</summary>
    AutoLose = 2,
}

/// <summary>A close: whether it applied, the ball it wrote, the lever that chose it, if any.</summary>
public sealed record NumberGameClose(bool Closed, short? Ball, NumberGameLever? Lever);

/// <summary>
/// One bet as the client sends it (docs/cong/go88/HOP-DONG-NUMBER-GAME.md §4.4): one gate and one amount a request, in coins, into the
/// segment the client named as <c>odds_id</c>.
/// </summary>
/// <param name="RequestId">Chosen by the host when the request arrives: the ledger key, kept on every resend of an outcome not known.</param>
/// <param name="SegmentId">The window it goes into: the wire's <c>odds_id</c>.</param>
/// <param name="Bet">The gate, already read off the wire for the version and the segment (<see cref="NumberGameBetTypes.TryParse"/>).</param>
/// <param name="Amount">Coins: a whole number of K (<see cref="NumberGameRules.CoinsOf"/>).</param>
/// <param name="ClientRateHundredths">What the client showed, for comparing only: the server pays its own rate (the lead, 2026-12-27).</param>
/// <param name="ClientNote">
/// The client's own <c>bet_desc</c> (§4.4), kept word for word to be given back as <c>odddesc</c> in the bet history. The server reads
/// part [1] of it in ONE place only — a Mini table's first window, where both Warrior buttons send <c>next_l</c> (defect N4) — and that
/// reading happens before the request is made (<see cref="NumberGameBetTypes.TryParse"/>): here it is data, never a decision.
/// </param>
public sealed record NumberGameBetRequest(
    Guid RequestId,
    long SegmentId,
    long LoginId,
    long PlayerId,
    NumberGameBet Bet,
    long Amount,
    int ClientRateHundredths,
    string ClientNote)
{
    /// <summary>The longest note the row holds (V900's check): the client's is about sixty characters.</summary>
    public const int MostNoteLength = 200;
}

/// <summary>What a bet request came to.</summary>
public enum NumberGameBetVerdict
{
    /// <summary>Taken by this call.</summary>
    Taken = 1,

    /// <summary>Taken before under the same request id: a resend, nothing taken now.</summary>
    AlreadyTaken = 2,

    /// <summary>Refused, nothing taken: <see cref="NumberGameBetOutcome.Refusal"/> says why.</summary>
    Refused = 3,
}

/// <summary>Why a bet was refused.</summary>
public enum NumberGameBetRefusal
{
    /// <summary>The segment does not take bets now, on the database's clock: not yet open, closed, or gone.</summary>
    NotOpen = 1,

    /// <summary>The player's main balance, read under its lock, is below the stake.</summary>
    NotEnoughCoins = 2,

    /// <summary>The login that sent it is no longer live, or is not the player's.</summary>
    LoginNotLive = 3,

    /// <summary>The gate is not on the table at that segment, or it is shut there — its rate would not return the stake (§1.5).</summary>
    GateNotOnOffer = 4,

    /// <summary>What the client showed is not the rate the server works out for that gate at that segment: the bet is refused, never paid at either.</summary>
    RateMoved = 5,
}

/// <summary>
/// What a bet came to. <see cref="Bet"/>: the row it was taken as, for a bet that is in the round. <see cref="Balance"/>: the player's
/// main balance once it is in (or as its transaction read it, for a refusal under lock); null when the outcome was read or refused before
/// any lock.
/// </summary>
public sealed record NumberGameBetOutcome(
    NumberGameBetVerdict Verdict,
    NumberGameBetRefusal? Refusal,
    NumberGameBetRecord? Bet,
    long? Balance);

/// <summary>A bet as its row has it.</summary>
/// <param name="SettleSegmentId">The window that pays it: its own, or the third's for Warrior.</param>
/// <param name="RateHundredths">What a win returns, the stake included, in hundredths: the rate the server took it at.</param>
public sealed record NumberGameBetRecord(
    long Id,
    Guid RequestId,
    long RoundId,
    short Segment,
    long SegmentId,
    short SettleSegment,
    long SettleSegmentId,
    long PlayerId,
    NumberGameBet Bet,
    long Amount,
    int RateHundredths,
    string ClientNote,
    DateTimeOffset PlacedAt);

/// <summary>A settlement or void found the escrow, the bets or the positions not adding up: nothing was paid (CLAUDE.md §3.2 rule 16).</summary>
public sealed class NumberGameEscrowMismatchException(long roundId, string detail)
    : Exception($"Number game 609 round {roundId}: {detail}; nothing was paid.")
{
    public long RoundId { get; } = roundId;
}
