using Platform.Infrastructure.Games.Crowd;

namespace Platform.Infrastructure.Games.Aviator;

/// <summary>What the driver drew for a take-off: the crash point, and a fair draw in [0, 100) for the auto-lose dial. Neither is kept when the take-off is refused.</summary>
public readonly record struct AviatorFlightDraw(int CrashRate, int AutoLoseRoll);

/// <summary>A round's status (V200). <see cref="Closed"/> is the take-off until the round's flying_at is set, the flight after.</summary>
public enum AviatorRoundStatus : short
{
    Open = 1,
    Closed = 2,
    Settled = 3,
    Voided = 4,
    Voiding = 5,
}

/// <summary>A bet's status (V200).</summary>
public enum AviatorBetStatus : short
{
    Open = 1,
    CashedOut = 2,
    Lost = 3,
    Refunded = 4,
}

/// <summary>The lease of Aviator's game as one process holds it: transitions are fenced by it.</summary>
public sealed record AviatorLease(string Host, Guid HolderId, long Epoch);

/// <summary>
/// A round as its driver reads it: with its crash point. 🔴 Only the driver reads this type: what tells players reads
/// <see cref="AviatorRoundView"/>, which has no crash point of a live round.
/// </summary>
public sealed record AviatorRoundRecord(
    long Id,
    long Gn,
    AviatorRoundStatus Status,
    DateTimeOffset OpensAt,
    DateTimeOffset ClosesAt,
    DateTimeOffset FliesAt,
    DateTimeOffset EndsAt,
    int CrashToEndMs,
    int RestMs,
    long ScriptSeed,
    DateTimeOffset? ClosedAt,
    DateTimeOffset? FlyingAt,
    int? CrashMs,
    int? CrashRate,
    DateTimeOffset? CrashAt,
    DateTimeOffset? SettledAt,
    DateTimeOffset? VoidedAt,
    bool Jackpot = false)
{
    /// <summary>In the air: closed, flying_at set.</summary>
    public bool IsFlying => Status == AviatorRoundStatus.Closed && FlyingAt is not null;

    /// <summary>When the next round may open after this one ended, settled or refunded: the narrator needs the time to tell its end (§9).</summary>
    public DateTimeOffset? NextAt => (SettledAt ?? VoidedAt)?.AddMilliseconds(CrashToEndMs + RestMs);
}

/// <summary>
/// A round as what tells players reads it, with the database's clock. 🔴 <see cref="CrashRate"/> and <see cref="CrashMs"/> are
/// null until the round has crashed in the database: the statement that reads this leaves them out before that
/// (docs/THIET-KE-AVIATOR.md §8.3), so no narrator can tell what it was never given. <see cref="Jackpot"/>, from the take-off on:
/// the round pops the jackpot, which the narrator tells as its version shows a pop in flight (Sun Phung: five feathers in its sky), and
/// nothing about the crash. <see cref="Down"/>: in the air, and the database's clock has passed its crash, which is not settled yet — the
/// bird is dead, where is still not said: nothing more is told of the flight (Classic's 100009, docs/cong/go88/HOP-DONG-AVIATOR.md §7).
/// It says nothing a cash-out could use: one at that clock is too late.
/// </summary>
public sealed record AviatorRoundView(
    long Id,
    long Gn,
    AviatorRoundStatus Status,
    DateTimeOffset OpensAt,
    DateTimeOffset ClosesAt,
    DateTimeOffset FliesAt,
    int CrashToEndMs,
    int RestMs,
    long ScriptSeed,
    DateTimeOffset? FlyingAt,
    int? CrashMs,
    int? CrashRate,
    DateTimeOffset? SettledAt,
    DateTimeOffset? VoidedAt,
    DateTimeOffset Clock,
    bool Jackpot = false,
    bool Down = false)
{
    /// <summary>In the air: closed, flying_at set.</summary>
    public bool IsFlying => Status == AviatorRoundStatus.Closed && FlyingAt is not null;
}

/// <summary>
/// One bet of a round as the narrator reads it. <paramref name="Jackpot"/>: won at the crash because the round popped the jackpot
/// (docs/THIET-KE-AVIATOR.md §17, J6) — the client draws it itself at the round's end, nothing tells it as a cash-out.
/// </summary>
public sealed record AviatorBetRow(
    long Id,
    long PlayerId,
    string DisplayName,
    int Panel,
    long Stake,
    AviatorBetStatus Status,
    int? CashRate,
    long? Won,
    bool Auto,
    bool Jackpot = false);

/// <summary>
/// One of a player's own bets of a round, with its automatic rate: what a Classic snapshot gives its reader back (<c>pP</c>,
/// docs/cong/go88/HOP-DONG-AVIATOR.md §5.1). Nobody else's automatic rate is ever read with it.
/// </summary>
public sealed record AviatorOwnBet(int Panel, long Stake, AviatorBetStatus Status, int? CashRate, long? Won, int? AutoRate);

/// <summary>A bet as a player asks it.</summary>
public sealed record AviatorBetRequest(long PlayerId, long LoginId, int Panel, long Stake, int? AutoRate);

/// <summary>Why a bet was not taken.</summary>
public enum AviatorBetRefusal
{
    /// <summary>No round is taking bets now.</summary>
    Closed,

    /// <summary>Less in the main account than the stake.</summary>
    NoFunds,

    /// <summary>The panel holds another bet in this round.</summary>
    PanelTaken,

    /// <summary>The login is no longer live.</summary>
    LoginEnded,
}

/// <summary>What a bet came to: <see cref="Refusal"/> null when it stands, with the player's balance after it.</summary>
/// <param name="Refusal">Why not; null when the bet stands.</param>
/// <param name="AlreadyTaken">It stood before this request: a request sent again.</param>
/// <param name="Stake">What the panel holds.</param>
/// <param name="Balance">The player's main account after it, when read.</param>
public sealed record AviatorBetOutcome(AviatorBetRefusal? Refusal, bool AlreadyTaken, long Stake, long? Balance);

/// <summary>What a cash-out came to.</summary>
public enum AviatorCashOutFate
{
    /// <summary>Paid now.</summary>
    CashedOut,

    /// <summary>Paid before: what it stored is returned.</summary>
    AlreadyCashedOut,

    /// <summary>The bird has not left the ground.</summary>
    TooEarly,

    /// <summary>The bird is dead: the clock passed the crash, or the round has ended.</summary>
    TooLate,

    /// <summary>The panel has no bet.</summary>
    NoBet,
}

/// <summary>
/// A cash-out's answer. <see cref="Rate"/>, <see cref="Won"/> and the bet's <see cref="Stake"/> are known when paid; <see cref="Balance"/> when
/// paid now, read under the lock.
/// </summary>
public sealed record AviatorCashOutOutcome(AviatorCashOutFate Fate, int? Rate = null, long? Won = null, long? Balance = null, long? Stake = null);

/// <summary>What setting or clearing an automatic rate came to.</summary>
public enum AviatorAutoFate
{
    /// <summary>Written.</summary>
    Applied,

    /// <summary>The bird is already past that rate: cash out now, at the rate of now (the client sends both, AviatorGamePlayBetDefault.ts:605).</summary>
    CashOutNow,

    /// <summary>The panel has no open bet.</summary>
    NoBet,

    /// <summary>The bird is dead.</summary>
    TooLate,
}

/// <summary>Who an automatic cash-out paid, for the driver's count.</summary>
public sealed record AviatorAutoPaid(long BetId, long PlayerId, int Panel, int Rate, long Won);

/// <summary>A round's escrow does not hold what its open bets staked: nothing is paid, loudly (CLAUDE.md rule 20).</summary>
public sealed class AviatorEscrowMismatchException(long roundId, string detail) : Exception($"Aviator round {roundId}: {detail}.");

/// <summary>
/// A pop of the jackpot as the history shows it (frame 1963): when it was decided, the round, what was shared, the round's crash, and
/// its largest shares. Only of a round that has ended (<see cref="AviatorHistoryStore.ReadJackpotPopsAsync"/>).
/// </summary>
public sealed record AviatorJackpotPopLine(DateTimeOffset At, long Gn, long Amount, int CrashRate, IReadOnlyList<AviatorJackpotWinnerLine> Winners);

/// <summary>A share of a pop as the history's detail shows it: the name, what it staked in the round, what it got.</summary>
public sealed record AviatorJackpotWinnerLine(string DisplayName, long Stake, long Won);

/// <summary>One line of a player's history.</summary>
public sealed record AviatorPlayerBet(long Gn, int? CrashRate, AviatorBetStatus Status, long Stake, int? CashRate, long? Won);

/// <summary>A page of a player's history, and how many bets the whole history holds.</summary>
public sealed record AviatorPlayerHistoryPage(long Total, IReadOnlyList<AviatorPlayerBet> Bets);

/// <summary>A bet's panel and stake: one of a player's bets in a round, for the split of the player's share of its pop.</summary>
public readonly record struct AviatorPanelStake(int Eid, long Stake);

/// <summary>
/// One of a player's bets of a round that ended — settled or refunded —, as the generation-B bet history shows it (C7a,
/// docs/cong/go88/HOP-DONG-AVIATOR.md §10): its round's gn, when it was placed, its panel, stake and fate; <paramref name="Share"/> the
/// player's share of the round's pop (0 for none: no pop, or none to this player), and <paramref name="RoundStakes"/> every bet of the
/// player in that round, its own among them, by panel: the share is the player's, and is split between them by stake.
/// </summary>
public sealed record AviatorBetLine(
    long Gn,
    DateTimeOffset PlacedAt,
    int Eid,
    long Stake,
    AviatorBetStatus Status,
    int? CashRate,
    long? Won,
    long Share,
    IReadOnlyList<AviatorPanelStake> RoundStakes);

/// <summary>A page of a player's bets of ended rounds, newest first, and how many there are.</summary>
public sealed record AviatorBetLinePage(long Total, IReadOnlyList<AviatorBetLine> Bets);

/// <summary>A guest as the virtual table and the virtual top know it: its id and its name, never its money.</summary>
public sealed record AviatorBot(long PlayerId, string DisplayName);

/// <summary>A crowd name (kind 3) as read: its id, its name, and when it was made, what CrowdNames places it by.</summary>
public readonly record struct AviatorCrowdName(long Id, string DisplayName, DateTimeOffset CreatedAt)
{
    public CrowdIdentity Identity => new(Id, CreatedAt);
}

/// <summary>A player of the day's top winners: its net winnings over the window, always above 0.</summary>
public sealed record AviatorWinner(long PlayerId, string DisplayName, long Net);
