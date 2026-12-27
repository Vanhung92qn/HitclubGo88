using Games.LongTu;

namespace Platform.Infrastructure.Games.LongTu;

/// <summary>A Long Tu round's status, as <c>game.longtu_round.status</c> holds it (V940).</summary>
public enum LongTuRoundStatus : short
{
    Open = 1,
    Closed = 2,
    Settled = 3,
    Voided = 4,
    Voiding = 5,
}

/// <summary>The game's lease as a driver holds it: its host, its holder id and the epoch it was taken at.</summary>
public sealed record LongTuLease(string Host, Guid HolderId, long Epoch);

/// <summary>
/// What a round shows once it is SETTLED (docs/cong/go88/HOP-DONG-LONG-TU.md §6.5, §7): who won, where the shown cards came from, the key
/// and the eight cards DEALT at the open — the string <c>rs.t</c> names those, so the published hash always checks out (<see cref="ResultText"/>).
/// 🔴 Never read for a round that is not settled: the store's reads hand it over only from status 3 on
/// (<see cref="LongTuRoundStore.RoundColumns"/>), so nothing told before <c>15006</c> can carry it.
/// </summary>
public sealed record LongTuReveal(RoundOutcome Result, ResultSource Source, string Key, Deal Drawn)
{
    /// <summary>The string <c>15006 rs.t</c> carries: the cards dealt at the open under the key — a steered round shows other cards.</summary>
    public string ResultText(long counter) => Commitment.ResultText(counter, Drawn, Key);
}

/// <summary>
/// A round as the store's reads hand it: its schedule, its published hash and its six quotes (from the open on), the cards TURNED OVER so
/// far, and once it is settled its <see cref="Reveal"/>.
/// <para>
/// 🔴 <see cref="TurnedBlue"/> and <see cref="TurnedRed"/> hold only what the database's clock says has been turned over — one card a side
/// a betting turn — and the fourth card of either side appears in no read before the round is SETTLED (contract §7). The round's own close
/// writes the fourth two seconds before the settlement; it is not handed over there either.
/// </para>
/// </summary>
public sealed record LongTuRoundRecord(
    long Id,
    long Counter,
    LongTuRoundStatus Status,
    DateTimeOffset OpensAt,
    DateTimeOffset ClosesAt,
    DateTimeOffset SettlesAt,
    DateTimeOffset EndsAt,
    DateTimeOffset? ClosedAt,
    DateTimeOffset? SettledAt,
    DateTimeOffset? VoidedAt,
    string Md5,
    IReadOnlyList<TurnOdds> Quotes,
    IReadOnlyList<int> TurnedBlue,
    IReadOnlyList<int> TurnedRed,
    LongTuReveal? Reveal)
{
    public bool IsLive => Status is LongTuRoundStatus.Open or LongTuRoundStatus.Closed or LongTuRoundStatus.Voiding;

    /// <summary>How many cards each side has turned over: one a betting turn gone by, all four once the round is settled.</summary>
    public int Turned => TurnedBlue.Count;
}

/// <summary>The game's newest round (null before the first) and the database's clock, read in one statement: the narrator's view.</summary>
public sealed record LongTuRoundSeen(LongTuRoundRecord? Round, DateTimeOffset Clock);

/// <summary>
/// A settled round as the road shows it (<c>15000 htr</c>): its number, who won, and each side's four cards as SCORES — the client's
/// roadmap reads scores there, not card codes (T595/LongTuStatisticDataProcessor.ts:24-44; contract §1).
/// </summary>
public sealed record LongTuPaidRound(long Id, long Counter, RoundOutcome Result, IReadOnlyList<int> BlueScores, IReadOnlyList<int> RedScores);

/// <summary>The lease row, the game's newest round and the database's clock, read together.</summary>
public sealed record LongTuStanding(
    LongTuLease? Holder,
    DateTimeOffset AcquiredAt,
    DateTimeOffset ExpiresAt,
    bool Offered,
    LongTuRoundRecord? Latest,
    DateTimeOffset Clock)
{
    public bool IsHeldAs(LongTuLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return Holder is { } holder && holder.HolderId == lease.HolderId && holder.Epoch == lease.Epoch;
    }

    /// <summary>The newest round can only be refunded: frozen already, or still open though the lease was taken after its close.</summary>
    public bool OnlyARefundIsLeft =>
        Latest is { Status: LongTuRoundStatus.Voiding } || (Latest is { Status: LongTuRoundStatus.Open } open && AcquiredAt > open.ClosesAt);
}

/// <summary>
/// A close: whether it applied, and then the cards it laid, who won and where that came from (the deal, or the lever that laid it). The
/// driver keeps it to itself: the cards and the result go out only with <c>15006</c>, after the settlement.
/// </summary>
public sealed record LongTuClose(bool Closed, Deal? Shown, RoundOutcome? Result, ResultSource? Source)
{
    public static readonly LongTuClose NotClosed = new(false, null, null, null);
}

/// <summary>
/// One bet request — <c>15002</c>, always ONE cell (contract §5) — under the id the host gave it when it arrived: the ledger's key, what a
/// request whose outcome was not known is sent again under.
/// </summary>
public sealed record LongTuBetRequest(Guid RequestId, long RoundId, long LoginId, long PlayerId, int Turn, BetSide Side, long Amount);

public enum LongTuBetVerdict
{
    Taken = 1,

    /// <summary>The ledger had the request already (a resend of one whose outcome was not known): nothing was applied twice.</summary>
    AlreadyTaken = 2,

    Refused = 3,
}

/// <summary>
/// What became of a request. Taken: the bet, what the player now holds on each of the six cells (turn 0 blue first, then turn 0 red, and
/// so on) and the balance after. Refused: why, and the balance read under its lock when the ledger read one. AlreadyTaken: the bet the
/// ledger took.
/// </summary>
public sealed record LongTuBetOutcome(
    LongTuBetVerdict Verdict,
    BetRefusal? Refusal,
    LongTuBetRecord? Bet,
    IReadOnlyList<long>? Holding,
    long? Balance);

/// <summary>A bet as its row has it, the quote it was taken at included: that price is what settles it.</summary>
public sealed record LongTuBetRecord(
    long Id,
    Guid RequestId,
    long RoundId,
    long PlayerId,
    int Turn,
    BetSide Side,
    long Amount,
    int OddsHundredths,
    DateTimeOffset PlacedAt)
{
    /// <summary>The cell's id on the wire (<c>eid</c>).</summary>
    public int Eid => Cells.EidOf(Turn, Side);
}

/// <summary>
/// What the table holds in a round (<c>15007 bs[].v</c>, <c>15000 bs</c>, <c>ps</c>): the stakes and the players on each of the six cells
/// — turn 0 blue, turn 0 red, turn 1 blue, … — and the players who bet at all.
/// </summary>
public sealed record LongTuTable(IReadOnlyList<long> Stakes, IReadOnlyList<int> PlayersOn, int Players)
{
    public static readonly LongTuTable Empty = new(new long[Cells.Count], new int[Cells.Count], 0);

    /// <summary>The whole table's stake.</summary>
    public long Staked => Stakes.Sum();

    /// <summary>What is on one cell.</summary>
    public long On(int turn, BetSide side) => Stakes[CellIndex.Of(turn, side)];
}

/// <summary>
/// Where a cell sits in the six-entry lists of <see cref="LongTuTable"/> and of a player's holding: turn 0 blue, turn 0 red, turn 1 blue,
/// and so on — the order the wire's cells come in.
/// </summary>
public static class CellIndex
{
    public static int Of(int turn, BetSide side) => turn is >= 0 and < RoundRules.Turns
        ? (turn * 2) + (side == BetSide.Blue ? 0 : 1)
        : throw new ArgumentOutOfRangeException(nameof(turn), turn, $"A betting turn is 0..{RoundRules.Turns - 1}.");

    public static (int Turn, BetSide Side) At(int index) => index is >= 0 and < Cells.Count
        ? (index / 2, index % 2 == 0 ? BetSide.Blue : BetSide.Red)
        : throw new ArgumentOutOfRangeException(nameof(index), index, $"A cell is 0..{Cells.Count - 1}.");
}

/// <summary>What a player of a settled round got back, the stake included (<c>15006 p.wm</c>).</summary>
public sealed record LongTuPlayerReturn(long Returned);

/// <summary>The escrow, the positions and the bets of a round do not hold the same stakes: nothing is paid (CLAUDE.md rule 16).</summary>
public sealed class LongTuEscrowMismatchException(long roundId, string detail)
    : Exception($"Long Tu round {roundId}: {detail}; nothing was paid.")
{
    public long RoundId { get; } = roundId;
}
