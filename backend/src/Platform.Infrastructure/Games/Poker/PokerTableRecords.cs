using System.Collections.Immutable;
using Games.Poker;
using Games.Poker.Aof;

namespace Platform.Infrastructure.Games.Poker;

/// <summary>The driver's lease of one game's tables: who holds it, and the epoch every write checks (as Xì Dách's).</summary>
public sealed record PokerLease(string Host, Guid HolderId, long Epoch);

/// <summary>A level at one size of table: the lobby's group (<c>tg</c>) — blinds, what it takes to sit, rake.</summary>
public sealed record PokerLevelRow(short GameId, short Level, short Capacity, long SmallBlind, long BigBlind, long MinAmount, short RakeBasisPoints);

/// <summary>A table with its level, as the store locks and reads it.</summary>
public sealed record PokerTableRow(long Id, PokerLevelRow Level, bool Open, long Seq, long Dealt, short? Button)
{
    public short GameId => Level.GameId;

    public short Capacity => Level.Capacity;
}

/// <summary>Why a sitting ended (<c>game.poker_seat.left_why</c>).</summary>
public enum PokerLeft : short
{
    StoodUp = 1,
    LeftTable = 2,
    SatOutTooLong = 3,
    ShortForTopUp = 4,
    Unwatched = 5,
    BuyInRefused = 6,
    TableClosed = 7,
}

/// <summary>A sitting as stored, with the player's table stack read with it.</summary>
public sealed record PokerSeatRow(
    long Id,
    long TableId,
    short SeatNo,
    long PlayerId,
    bool Machine,
    DateTimeOffset SatAt,
    bool BoughtIn,
    DateTimeOffset LastSeenAt,
    DateTimeOffset? SittingOutSince,
    bool LeaveAfterHand,
    long? AutoCashOut,
    DateTimeOffset? LeftAt,
    PokerLeft? LeftWhy,
    long Stack)
{
    public bool IsOpen => LeftAt is null;

    public bool SittingOut => SittingOutSince is not null;
}

/// <summary>Where a hand stands (<c>game.poker_hand.status</c>).</summary>
public enum PokerHandStatus : short
{
    /// <summary>Dealt; seats to act.</summary>
    Acting = 1,

    /// <summary>Nobody acts any more; its board, at a showdown, drawn; its settlement next.</summary>
    Closed = 2,

    Settled = 3,
}

/// <summary>A seat of a hand as stored. The chances are thousandths.</summary>
public sealed record PokerHandSeatRow(
    short SeatNo,
    long SeatId,
    long PlayerId,
    bool Machine,
    long Chips,
    Hole Hole,
    long Committed,
    AofAction Action,
    short? MoveNo,
    DateTimeOffset? ActedAt,
    short OddsDeal,
    short? OddsShow,
    short? OddsFlop,
    short? OddsTurn,
    short? OddsRiver,
    long? Won,
    long? Rake,
    long? Net,
    long? ChipsAfter);

/// <summary>A hand as stored: every card of it — never handed to a socket whole (docs/THIET-KE-POKER-AOF.md §8).</summary>
public sealed record PokerHandRow(
    long Id,
    short GameId,
    long TableId,
    long Gn,
    PokerHandStatus Status,
    long SmallBlind,
    long BigBlind,
    short RakeBasisPoints,
    short Button,
    short SmallBlindSeat,
    short BigBlindSeat,
    DateTimeOffset OpenedAt,
    DateTimeOffset DealtAt,
    DateTimeOffset ActingFrom,
    short? TurnSeat,
    DateTimeOffset? TurnEndsAt,
    DateTimeOffset? ClosedAt,
    bool? Showdown,
    ImmutableArray<Card> Board,
    DateTimeOffset? ResultAt,
    DateTimeOffset? FinishAt,
    DateTimeOffset? ConfirmAt,
    DateTimeOffset? EndsAt,
    DateTimeOffset? SettledAt,
    long? Collected,
    long? Rake,
    ImmutableArray<PokerHandSeatRow> Seats)
{
    /// <summary>The setup the hand was dealt from.</summary>
    public AofSetup Setup() => new(Seats.ToDictionary(s => (int)s.SeatNo, s => s.Chips), SmallBlind, Button);

    /// <summary>The hand as its stored moves made it (<see cref="AofHand.Replay"/>).</summary>
    public AofHand Replay() =>
        AofHand.Replay(Setup(), Seats.Where(s => s.MoveNo is not null).OrderBy(s => s.MoveNo).Select(s => ((int)s.SeatNo, s.Action)));

    public PokerHandSeatRow SeatOf(short seatNo) => Seats.First(s => s.SeatNo == seatNo);

    public PokerHandSeatRow? SeatOfPlayer(long playerId) => Seats.FirstOrDefault(s => s.PlayerId == playerId);
}

/// <summary>What a command of a player came to.</summary>
public enum PokerRefusal
{
    /// <summary>The game is closed (the client's <c>0097</c>).</summary>
    SwitchClosed = 1,

    /// <summary>The wallet holds less than the level's buy-in (<c>0001</c>).</summary>
    NotEnoughMoney = 2,

    /// <summary>No free place at the table.</summary>
    Full = 3,

    /// <summary>The player sits at another table of the family: it must leave it first.</summary>
    Elsewhere = 4,

    /// <summary>Not the seat to act, or acted already, or too late (<c>0047</c>).</summary>
    NotYourTurn = 5,

    /// <summary>The seat is in a live hand: it may not leave or cash out now (<c>0017</c> / <c>3002</c>).</summary>
    InHand = 6,

    /// <summary>A cash-out above what may be taken: the stack less 8 big blinds (<c>3001</c>).</summary>
    TooMuch = 7,

    /// <summary>Not seated there, no such table, a malformed request.</summary>
    BadRequest = 8,
}

/// <summary>A command's answer: done (already, too, when the same command came again), or refused — nothing written.</summary>
public readonly record struct PokerAnswer(PokerRefusal? Refusal)
{
    public static PokerAnswer Done => new(null);

    public bool IsDone => Refusal is null;

    public static PokerAnswer Refused(PokerRefusal refusal) => new(refusal);

    public override string ToString() => Refusal is { } refusal ? $"refused: {refusal}" : "done";
}

/// <summary>What a sit-down came to: the sitting, or the table the player sits at already elsewhere.</summary>
public sealed record PokerSitting(PokerAnswer Answer, long? SeatId, long? ElsewhereTableId);

/// <summary>
/// The stacks of a hand's seats are not what they were dealt with: something moved them between the deal and the settlement. Nothing is
/// paid — the brake (CLAUDE.md rule 16); the hand waits for somebody to look.
/// </summary>
public sealed class PokerStackMismatchException(long handId, string detail)
    : InvalidOperationException($"Poker hand {handId}: {detail}. The settlement is refused.")
{
    public long HandId { get; } = handId;
}
