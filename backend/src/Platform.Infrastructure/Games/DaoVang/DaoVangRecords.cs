using Games.DaoVang;

namespace Platform.Infrastructure.Games.DaoVang;

/// <summary>The store's numbers, each with the source it answers to (docs/cong/go88/HOP-DONG-DAO-VANG.md §4, §8).</summary>
public sealed record DaoVangOptions
{
    /// <summary>Our own code for the game: a family of its own, the clients' gid 230 (vgmn_230).</summary>
    public const short GameId = DaoVangGame.GameId;

    /// <summary>
    /// How long a session may stand open before the game takes the money for the player (the client's <c>acoMs</c>): the default
    /// <c>timeCountDown</c> of RMCDaoVangConfig.ts:4, so the clock the player watches is this one.
    /// </summary>
    public TimeSpan Hold { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>How long past its deadline a session waits before a sweep takes it: the client's clock reaches 00:00 first.</summary>
    public TimeSpan SweepMargin { get; init; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// A turn this soon after the last one is the same frame twice: a break names no move number on the wire
    /// (MineSweeperRequestHandle.ts:75-85), so only the clock tells the two apart.
    /// </summary>
    public TimeSpan Quiet { get; init; } = TimeSpan.FromMilliseconds(300);

    /// <summary>How many sessions one pass of the sweep takes.</summary>
    public int SweepBatch { get; init; } = 50;
}

/// <summary>Why a turn was refused, or that it was not.</summary>
public enum DaoVangRefusal
{
    None = 0,

    /// <summary>Below <see cref="BetAdmission.LeastStake"/> or above <see cref="BetAdmission.MostStake"/>.</summary>
    NotAStake,

    /// <summary>A bomb count the client's two buttons cannot reach.</summary>
    NotAMineCount,

    /// <summary>A rock off the board, a rock named twice, one already broken, or more than the board holds gold.</summary>
    NotCells,

    /// <summary>The player already has a session open: it is served, not replaced.</summary>
    AlreadyOpen,

    InsufficientFunds,

    /// <summary>The game's switch is closed.</summary>
    Closed,

    /// <summary>The login is no longer live.</summary>
    SessionEnded,

    /// <summary>The session moved on, ended, or belongs to another socket: nothing was written.</summary>
    Stale,

    /// <summary>Taking the money with no gold broken: there is nothing to take.</summary>
    NothingToTake,

    /// <summary>The frame is not a move of this game at all: a field missing, or one the client never sends.</summary>
    NotAMove,
}

/// <summary>
/// What a session looks like after a turn — what the <c>cmd 1501</c> frame is built from
/// (docs/cong/go88/HOP-DONG-DAO-VANG.md §6.2).
/// </summary>
/// <param name="Bombs">Every bomb of the board, and only once the session has ended (§7). Null while it stands open.</param>
public sealed record DaoVangMove(
    long SessionId,
    long Stake,
    int Mines,
    IReadOnlyList<int> Opened,
    int Gold,
    long Held,
    bool Ended,
    bool Blown,
    long Paid,
    IReadOnlyList<int>? Bombs,
    long RemainingMs,
    bool AutoTaken);

/// <summary>A turn's answer: the move it made, or why it made none. Refused, nothing was written.</summary>
public sealed record DaoVangTurn(DaoVangMove? Move, DaoVangRefusal Refusal);

/// <summary>A session the game took the money of when its clock ran out: whose it was, and the frame its socket is owed.</summary>
public sealed record DaoVangTaken(long PlayerId, DaoVangMove Move);

/// <summary>
/// The player's latest session, as the <c>lss[0]</c> of a subscribe frame shows it (§6.1): the one standing open, or the last
/// one that ended. Null for a player who has never played.
/// </summary>
/// <param name="Ended">The session has ended: the client resets the board and shows the auto-take notice if there is one.</param>
public sealed record DaoVangView(
    long SessionId,
    long Stake,
    int Mines,
    IReadOnlyList<int> Opened,
    int Gold,
    long Held,
    long RemainingMs,
    bool Ended,
    bool AutoTaken,
    long Paid);

/// <summary>One row of the "who else is playing" list (<c>tPI</c>, and the <c>d</c> of cmd 1504; §9).</summary>
/// <param name="Factor">What the session paid, in hundredths of the stake: the client prints it as <c>v.toFixed(2) + "x"</c>.</param>
/// <param name="At">When it ended: what the list is ordered by, so a real session and a guest's turn fall in one order.</param>
public sealed record DaoVangPlay(long PlayerId, string Name, long Stake, long Paid, long Factor, DateTimeOffset At);
