using Games.CoUp;

namespace Platform.Infrastructure.Games.CoUp;

public enum CoUpTableKind : short
{
    /// <summary>A lobby group's table: anybody who picks the group (a stake and a clock) may sit.</summary>
    Public = 1,

    /// <summary>A table behind a four-digit code its host shares.</summary>
    Private = 2,
}

/// <summary>A table's phase, numbered as the client numbers it (<c>GameStatesConfig7993</c>).</summary>
public enum CoUpPhase : short
{
    Waiting = 0,
    Playing = 1,
    Result = 5,
    Finished = 6,
    Preparing = 7,
    Confirming = 9,
}

public enum CoUpRoundStatus : short
{
    Playing = 1,

    /// <summary>The result is written; the money is not yet (the settlement moves it 2 → 3).</summary>
    Ended = 2,
    Settled = 3,
    Voided = 4,
}

/// <summary>Why a seat ended — what its client is told (the host maps each to its error code; docs/HOP-DONG-CO-UP.md §6.11).</summary>
public enum CoUpLeave : short
{
    /// <summary>The player asked to leave.</summary>
    Asked = 0,

    /// <summary>The player did not want another round, or did not answer in time.</summary>
    Declined = 1,

    /// <summary>Waited for an opponent longer than the table keeps a lone player (0045).</summary>
    WaitedTooLong = 2,

    /// <summary>Two players seated and this one not ready in time (0069).</summary>
    NotReady = 3,

    /// <summary>Did not confirm ready in time (0070).</summary>
    NotConfirmed = 4,

    /// <summary>The wallet could not hold ten stakes when the round was to open (0049).</summary>
    NoMoneyToStart = 5,

    /// <summary>The wallet could not hold ten stakes for another round (0067).</summary>
    NoMoneyToReplay = 6,

    /// <summary>No socket of the player watched the waiting table for a while (0064).</summary>
    Absent = 7,

    /// <summary>
    /// The admin banned the player from the game while a round was to open — a rematch, or both confirmed before the ban (part B2 of
    /// docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §4.5): sent away, nothing taken; the other waits again.
    /// </summary>
    Banned = 8,
}

/// <summary>A lobby group: a stake and a clock (docs/THIET-KE-CO-UP.md §8.1, Q3).</summary>
public readonly record struct CoUpGroup(long Stake, short Minutes)
{
    /// <summary>The groups the lobby lists (owner 2026-11-07, Q3): ten stakes, each with both clocks.</summary>
    public static IReadOnlyList<CoUpGroup> All { get; } =
    [
        .. new long[] { 1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000 }
            .SelectMany(stake => new CoUpGroup[] { new(stake, 5), new(stake, 10) }),
    ];

    /// <summary>What it takes to sit, and what a round holds of each player: ten stakes (the rules images HD2, HD3).</summary>
    public long Entry => checked(10 * Stake);

    public static bool IsListed(long stake, short minutes) => All.Contains(new CoUpGroup(stake, minutes));
}

/// <summary>How long each phase lasts and how long a table keeps a player (owner 2026-11-07, Q9).</summary>
public static class CoUpTiming
{
    public static readonly TimeSpan PublicWait = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan PrivateWait = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan ReadyWindow = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan Confirm = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan Prepare = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan Result = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan Finish = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan OfferKept = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan SeatKept = TimeSpan.FromSeconds(60);

    public static TimeSpan WaitOf(CoUpTableKind kind) => kind == CoUpTableKind.Private ? PrivateWait : PublicWait;
}

public sealed record CoUpLease(string Host, Guid HolderId, long Epoch);

public sealed record CoUpTableRow(
    long Id,
    CoUpTableKind Kind,
    string? Code,
    long Stake,
    short Minutes,
    CoUpPhase Phase,
    DateTimeOffset PhaseAt,
    DateTimeOffset? PhaseUntil,
    long? NextRed,
    long Seq)
{
    public ClockRules Clock => ClockRules.ForMinutes(Minutes);

    public long Entry => checked(10 * Stake);
}

public sealed record CoUpSeatRow(
    long Id,
    long PlayerId,
    bool Host,
    bool Ready,
    bool Confirmed,
    short Rematch,
    bool AutoRematch,
    DateTimeOffset JoinedAt,
    DateTimeOffset LastSeenAt);

/// <summary>A move as stored: its true kind (face up now), what it took (true kind) and the clock.</summary>
public sealed record CoUpMoveRow(
    int Ply,
    long PlayerId,
    string CommandId,
    int From,
    int To,
    PieceKind Kind,
    bool Flipped,
    PieceKind? Captured,
    bool CapturedHidden,
    MoveStatus Status,
    DateTimeOffset PlayedAt,
    long SpentMs,
    long BankAfterMs)
{
    public Move Move => new(From, To);
}

/// <summary>The result of an ended round and its money, as written once when it ended.</summary>
public sealed record CoUpResult(
    DateTimeOffset EndedAt,
    Side? Winner,
    EndReason Reason,
    Side? Gainer,
    long Amount,
    long Rake,
    long TableMoney,
    long CaptureMoney,
    long CheckMoney,
    long RedCaptureNet,
    bool Protected,
    string? CheckDetail)
{
    /// <summary>What a side's balance changes by when the round settles.</summary>
    public long Net(Side side) => Gainer is null ? 0 : side == Gainer ? Amount - Rake : -Amount;
}

/// <summary>
/// A round as anyone may see it: no arrangement — the moves carry the kinds the pieces turned over into and the kinds taken, which the
/// narrator filters for each viewer (docs/THIET-KE-CO-UP.md §9).
/// </summary>
public sealed record CoUpRoundRow(
    long Id,
    long TableId,
    long Gn,
    long RedPlayer,
    long BlackPlayer,
    long Stake,
    ClockRules Clock,
    CoUpRoundStatus Status,
    DateTimeOffset StartedAt,
    DateTimeOffset TurnAt,
    int Ply,
    long RedBankMs,
    long BlackBankMs,
    long? OfferBy,
    DateTimeOffset? OfferAt,
    bool RedOffered,
    bool BlackOffered,
    short? OfferAnswer,
    DateTimeOffset? OfferAnswerAt,
    CoUpResult? Result,
    IReadOnlyList<CoUpMoveRow> Moves)
{
    public Side ToMove => Ply % 2 == 0 ? Side.Red : Side.Black;

    public Side? SideOf(long player) => player == RedPlayer ? Side.Red : player == BlackPlayer ? Side.Black : null;

    public long PlayerOf(Side side) => side == Side.Red ? RedPlayer : BlackPlayer;

    public long BankOf(Side side) => side == Side.Red ? RedBankMs : BlackBankMs;

    public bool Offered(Side side) => side == Side.Red ? RedOffered : BlackOffered;

    /// <summary>The public board after the stored moves (each move carries the kind it turned over into).</summary>
    public Board Board()
    {
        var board = global::Games.CoUp.Board.Opening();
        foreach (var move in Moves)
        {
            board = board.Moved(move.From, move.To, move.Kind);
        }

        return board;
    }

    /// <summary>How many pieces a side has lost.</summary>
    public int Lost(Side side) => Moves.Count(m => m.Captured is not null && SideOf(m.PlayerId) != side);
}

/// <summary>A player as the table shows it: the name, the main balance, and what a live round holds of it.</summary>
public sealed record CoUpPlayerRow(long Id, string Name, long Main, long Held);

/// <summary>Everything a narrator needs to tell a table, read in one transaction. The newest round, whatever its status.</summary>
public sealed record CoUpTableRead(
    DateTimeOffset Clock,
    CoUpTableRow Table,
    IReadOnlyList<CoUpSeatRow> Seats,
    CoUpRoundRow? Round,
    IReadOnlyDictionary<long, CoUpPlayerRow> Players);

/// <summary>A lobby group as the lobby lists it: how many tables wait for one opponent, how many players sit in it.</summary>
public sealed record CoUpGroupCount(CoUpGroup Group, int Waiting, int Players);

/// <summary>A private table found by its code (for the lookup popup).</summary>
public sealed record CoUpPrivateTable(long TableId, long HostId, string HostName, long Stake, short Minutes);

/// <summary>A player's seat as a socket sees it: the table it sits at now, or the last seat it left and why.</summary>
public sealed record CoUpSeatOf(long? TableId, long? LeftTableId, CoUpLeave? LeftReason, DateTimeOffset? LeftAt);

public enum CoUpRefusal
{
    SwitchClosed = 1,
    NoMoney = 2,
    NotFound = 3,
    Full = 4,
    NotSeated = 5,
    WrongPhase = 6,
    NotAllowed = 7,
    NotYourTurn = 8,
    Illegal = 9,
    PerpetualCheck = 10,
    PerpetualChase = 11,
    TimedOut = 12,
    BadRequest = 13,
}

/// <summary>The answer to a command: done (with the table it concerns, or the move played), or refused and why — nothing written then.</summary>
public sealed record CoUpAnswer(CoUpRefusal? Refusal, long? TableId = null, CoUpMoveRow? Move = null)
{
    public bool Done => Refusal is null;

    public static CoUpAnswer At(long tableId) => new(null, tableId);

    public static CoUpAnswer Refused(CoUpRefusal refusal) => new(refusal);
}

/// <summary>A round's escrow is not what its rules say: nothing is paid until an operator looks (the brake, CLAUDE.md rule 16).</summary>
public sealed class CoUpEscrowMismatchException(long roundId, string detail)
    : InvalidOperationException($"Co Up round {roundId}: {detail}.")
{
    public long RoundId { get; } = roundId;
}
