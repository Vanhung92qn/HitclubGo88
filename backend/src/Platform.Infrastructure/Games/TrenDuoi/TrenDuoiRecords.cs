using Games.TrenDuoi;

namespace Platform.Infrastructure.Games.TrenDuoi;

/// <summary>A session's status: the numbers of game.trenduoi_session.status (V180).</summary>
public enum TrenDuoiStatus : short
{
    Open = 1,
    Stopped = 2,
    Lost = 3,
}

/// <summary>The store's numbers, each with the source it answers to (docs/THIET-KE-TREN-DUOI.md §2, §7).</summary>
public sealed record TrenDuoiOptions
{
    /// <summary>The game's id: the client's <c>GameID.CAOTHAP</c> (Define.ts:396).</summary>
    public const short GameId = 206;

    /// <summary>A jackpot's account owner: the game's numbers apart from any other game's, whatever its stakes.</summary>
    public const long JackpotOwnerBase = GameId * 1_000_000_000L;

    /// <summary>What a guess may pay before the arrows lock (<c>ng</c>; CLAUDE.md rule 13).</summary>
    public long MaxCredit { get; init; } = 100_000_000_000;

    /// <summary>A step's time to guess: the client counts 120 s down (TrenDuoiGameView.ts:142), the rules image says two minutes.</summary>
    public TimeSpan Turn { get; init; } = TimeSpan.FromSeconds(120);

    /// <summary>
    /// How long after its deadline the game guesses: the client's clock starts half a second after the frame
    /// (TrenDuoiGameView.ts:422), so it reaches 00:00 before the game moves.
    /// </summary>
    public TimeSpan SweepMargin { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// A guess this soon after the last step is that step's guess sent twice: a guess names no step on the wire
    /// (TrenDuoiMessageHandler.ts:103-108), and the client keeps its arrows locked for 500 ms after every answer
    /// (TrenDuoiGameView.ts:422), so no person's guess comes this fast.
    /// </summary>
    public TimeSpan Quiet { get; init; } = TimeSpan.FromMilliseconds(300);

    /// <summary>A stop this soon after the session stopped is the same stop sent twice: answered with nothing, not with a reset board.</summary>
    public TimeSpan StopRepeated { get; init; } = TimeSpan.FromSeconds(5);
}

/// <summary>
/// An open session as the wire may show it. 🔴 It has no next card, and nor has anything else this store returns: what goes
/// to a client is built from these (CLAUDE.md rule 17).
/// </summary>
/// <param name="Cards">Every card shown so far, oldest first: the client replays them to draw the board and the ace lamps.</param>
/// <param name="RemainingMilliseconds">
/// Of the step's time, on the database's clock, in WHOLE seconds rounded up: the client counts it down by one until exactly 0
/// (TrenDuoiGameView.ts:364), and from 119.234 it would pass 0 and go on below.
/// </param>
public sealed record TrenDuoiView(
    long SessionId,
    long Stake,
    long Credit,
    IReadOnlyList<int> Cards,
    long Up,
    long Down,
    long RemainingMilliseconds,
    bool AtCeiling,
    int Step);

/// <summary>How a request for a session ended, when it moved nothing.</summary>
public enum TrenDuoiUnserved
{
    /// <summary>The request was served.</summary>
    None = 0,

    /// <summary>
    /// The session is not what the socket last saw: another step came, it ended, or another socket holds it. Answered with
    /// the game as it stands.
    /// </summary>
    Stale,

    /// <summary>The same frame sent again, its first still being told: answered with nothing.</summary>
    Repeated,

    /// <summary>A guess the card does not allow (up on an ace, down on a two), or a stop before any guess. Moved nothing.</summary>
    NotAllowed,

    /// <summary>The credit is at the ceiling: only a stop is left.</summary>
    AtCeiling,
}

/// <summary>Why a session did not open.</summary>
public enum TrenDuoiOpenRefusal
{
    None = 0,
    NotAStake,
    Closed,
    InsufficientFunds,
    SessionEnded,

    /// <summary>The player has an open session: answered with it.</summary>
    AlreadyOpen,

    /// <summary>The same frame sent again: answered with nothing.</summary>
    Repeated,

    /// <summary>A pop order's session for a player who is no bot, or while the levers do not act: nothing written.</summary>
    NotAllowed,

    /// <summary>The pop order is no longer pending (taken, cancelled) or is of another stake: nothing written.</summary>
    PopOrderGone,
}

/// <summary>A session opened: what 1501 tells.</summary>
public sealed record TrenDuoiOpened(long SessionId, long Stake, int Card, long Up, long Down);

/// <summary>What asking for a session answered: <see cref="Session"/> when it opened, otherwise why not.</summary>
public sealed record TrenDuoiOpen(TrenDuoiOpened? Session, TrenDuoiOpenRefusal Refusal);

/// <summary>A step taken: what 1502 tells.</summary>
/// <param name="Lost">The session is over (<c>iF</c>).</param>
/// <param name="Jackpot">What this step's third ace paid (<c>J</c>, <c>iJ</c>); null otherwise.</param>
/// <param name="AtCeiling"><c>ng</c>.</param>
public sealed record TrenDuoiStep(long SessionId, long Stake, int Card, long Credit, long Up, long Down, bool Lost, long? Jackpot, bool AtCeiling, int Number);

/// <summary>What a guess answered: <see cref="Step"/> when it was made.</summary>
public sealed record TrenDuoiGuess(TrenDuoiStep? Step, TrenDuoiUnserved Unserved);

/// <summary>What a stop answered: <see cref="Paid"/> when it stopped the session.</summary>
public sealed record TrenDuoiStop(long? Paid, TrenDuoiUnserved Unserved);

/// <summary>A jackpot as 1500 and 1504 tell it: its stake, what it holds.</summary>
public readonly record struct TrenDuoiPool(long Stake, long Amount);

/// <summary>Where a session stands, as a host watching it reads it (<see cref="TrenDuoiSessionStore.ReadPositionsAsync"/>).</summary>
public sealed record TrenDuoiPosition(long PlayerId, Guid Watch, long SessionId, TrenDuoiStatus Status, int Step, TrenDuoiStep? LastStep, long Credit);
