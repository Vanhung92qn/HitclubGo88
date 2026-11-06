using System.Collections.Immutable;
using Games.Chan;

namespace Platform.Infrastructure.Games.Chan;

/// <summary>The lease of a Chắn game: one host drives every table's clock while it holds it.</summary>
public sealed record ChanLease(string Host, Guid HolderId, long Epoch);

/// <summary>A hall entry of the lobby (the client's <c>rl</c>): its type, its đền làng, the rules it offers at each size and its stakes.</summary>
public sealed record ChanHall(short Id, short HallType, short DenLang, bool Enabled, IReadOnlyList<ChanHallRule> Rules, IReadOnlyList<long> Stakes);

public sealed record ChanHallRule(WinRule Rule, short Capacity, short MostPoints, short LeastPoints, short EntryLeast, short EntryMost);

/// <summary>A table group: a lobby tile (<c>grn</c>), and how many play at its open tables.</summary>
public sealed record ChanGroup(long Id, short HallId, short HallType, short DenLang, WinRule Rule, short Capacity, long Stake, short EntryLeast, short EntryMost, bool Enabled, int Seated, int Tables);

/// <summary>A table as it is made: what it is never changes.</summary>
public sealed record ChanTableRow(
    long Id,
    short Kind,
    long? GroupId,
    string? Code,
    short HallId,
    short HallType,
    WinRule Rule,
    short DenLang,
    long Stake,
    short Capacity,
    short MostPoints,
    short LeastPoints,
    short EntryLeast,
    short EntryMost,
    long Seq,
    DateTimeOffset? ClosedAt)
{
    public const short Public = 1;

    public const short Private = 2;

    public bool CoversTable => DenLang == 1;

    /// <summary>The least wallet to sit and be dealt (tiền vào bàn, low end).</summary>
    public long Entry => checked(EntryLeast * Stake);

    public TableTerms Terms(int rakeBasisPoints) => new(Stake, MostPoints, CoversTable, Rule, rakeBasisPoints);
}

/// <summary>An open table: its group (a public one), how many sit there, whether a round plays.</summary>
public sealed record ChanOpenTable(long Id, long? GroupId, short Kind, int Seated, bool Playing);

/// <summary>A player seated at a table.</summary>
public sealed record ChanSeatRow(
    long SeatId, long PlayerId, short SeatNo, DateTimeOffset JoinedAt, DateTimeOffset LastSeenAt, bool Ready, DateTimeOffset? ReadyAt, short WatchedRounds, string Name);

/// <summary>One move of a round's record.</summary>
public sealed record ChanMoveRow(int Seq, short Kind, short? Place, long? PlayerId, string? CommandId, string? Move, long AtMs)
{
    public const short ByPlayer = 1;

    public const short ByClock = 2;
}

/// <summary>
/// A round read back: its setup and terms, its seats, its moves and the round they replay to. Holds every card — the deck and the hands
/// — so it never leaves the host: the narrators build each socket's view from it (docs/THIET-KE-CHAN.md §9).
/// </summary>
public sealed record ChanRoundRead(
    long Id,
    long TableId,
    long Gn,
    short Status,
    TableTerms Terms,
    long Cap,
    ImmutableArray<long> PlayerIds,
    ImmutableArray<short> SeatNos,
    ImmutableArray<long> Holds,
    DateTimeOffset StartedAt,
    long StartedMs,
    DateTimeOffset? EndedAt,
    ImmutableArray<long> Nets,
    ImmutableArray<long> Rakes,
    IReadOnlyList<ChanMoveRow> Moves,
    Round Round)
{
    public const short Playing = 1;

    public const short Settled = 2;

    public const short Voided = 3;

    /// <summary>The round as it started, before any move.</summary>
    public required Round Opening { get; init; }

    /// <summary>The lever that played at the round's flip, if one did: the round replays from its deck and stock policy.</summary>
    public ChanSteer? Steer { get; init; }

    /// <summary>What each move did, in the order of <see cref="Moves"/>: the narrators tell it moment by moment.</summary>
    public required IReadOnlyList<RoundChange> Changes { get; init; }

    /// <summary>The place (playing order) of a player in the round, or −1.</summary>
    public int PlaceOf(long playerId) => PlayerIds.IndexOf(playerId);

    /// <summary>When play ended, on the round's clock (its last move); null while it plays.</summary>
    public long? EndedMs => Round.Stage == Stage.Ended ? (Moves.Count > 0 ? Moves[^1].AtMs : StartedMs) : null;

    /// <summary>The result phases are over (or the round was voided): the table waits again, a next round may start.</summary>
    public bool ResultsOverAt(long nowMs) => Status == Voided || (Status == Settled && EndedMs + ChanClock.Results <= nowMs);
}

/// <summary>The lever that played on a round, at its flip (<c>game.chan_steer.lever</c>, V322; docs/THIET-KE-CHAN.md §15.3).</summary>
public enum ChanLever : short
{
    Bias = 1,
    HeavenWin = 2,
    WinEarly = 3,
    NeverWin = 4,
    AutoLose = 5,
}

/// <summary>What a player's order asks of its next round (<c>game.chan_hand_order.kind</c>, V322).</summary>
public enum ChanOrderKind : short
{
    /// <summary>Thiên Ù: it deals, its twenty cards win as dealt.</summary>
    HeavenWin = 1,

    /// <summary>The strongest hand; the stock feeds it and starves every other seat.</summary>
    WinEarly = 2,

    /// <summary>The weakest hand; the stock starves it.</summary>
    NeverWin = 3,
}

/// <summary>What a lever chose at a round's flip (<c>game.chan_steer</c>): the deck dealt and the stock policy; for an order, which and whose.</summary>
public sealed record ChanSteer(ChanLever Lever, long? OrderId, long? TargetPlayer, ImmutableArray<Card> Deck, StockPolicy Policy);

/// <summary>A table read back: what it is, who sits, its live round (or its last one, for the result phases), and the database clock.</summary>
public sealed record ChanTableRead(ChanTableRow Table, IReadOnlyList<ChanSeatRow> Seats, ChanRoundRead? Round, DateTimeOffset Clock)
{
    /// <summary>The table's owner (chủ bàn): the player seated longest (docs/THIET-KE-CHAN.md §8).</summary>
    public ChanSeatRow? Owner => Seats.OrderBy(seat => seat.JoinedAt).ThenBy(seat => seat.SeatId).FirstOrDefault();

    public bool Playing => Round is { Status: ChanRoundRead.Playing };
}

public enum ChanRefusal
{
    /// <summary>The game's switch is closed.</summary>
    GameClosed = 1,

    /// <summary>No such table or group, or it is closed (<c>0021</c>, <c>0012</c>).</summary>
    NoTable = 2,

    /// <summary>The table has no free seat (<c>0020</c>).</summary>
    TableFull = 3,

    /// <summary>The wallet is under the table's entry (<c>0032</c>, <c>0057</c>).</summary>
    NotEnoughMoney = 4,

    /// <summary>The player sits at another table.</summary>
    SeatedElsewhere = 5,

    /// <summary>The player sits nowhere, or not at this table.</summary>
    NotSeated = 6,

    /// <summary>The round under way keeps the player (<c>ac</c> without 8).</summary>
    InRound = 7,

    /// <summary>Only the table's owner starts, with two players or more, every other one ready (<c>0048</c>).</summary>
    CannotStart = 8,

    /// <summary>The request names something the game does not have.</summary>
    BadRequest = 9,
}

/// <summary>What a command came to.</summary>
public sealed record ChanAnswer(bool Done, ChanRefusal? Refusal, long? TableId = null)
{
    public static ChanAnswer Refused(ChanRefusal refusal) => new(false, refusal);

    public static ChanAnswer At(long tableId) => new(true, null, tableId);
}

public enum ChanMoveOutcome
{
    /// <summary>Applied now.</summary>
    Applied = 1,

    /// <summary>The same command was applied before: nothing done again.</summary>
    AlreadyApplied = 2,

    /// <summary>The round refused it (<see cref="ChanMoveResult.Refusal"/>); nothing written.</summary>
    Refused = 3,

    /// <summary>No round in play at the table, or the player is not one of its seats.</summary>
    NotPlaying = 4,
}

/// <param name="Ended">The move ended the round's play: its settlement is due.</param>
public sealed record ChanMoveResult(ChanMoveOutcome Outcome, Refusal? Refusal, long? RoundId, bool Ended);

/// <summary>The escrow of a round does not hold what its seats' holds say: nothing is paid from it until somebody looks.</summary>
public sealed class ChanEscrowMismatchException(long roundId, string detail)
    : InvalidOperationException($"Chan round {roundId}: {detail}")
{
    public long RoundId { get; } = roundId;
}
