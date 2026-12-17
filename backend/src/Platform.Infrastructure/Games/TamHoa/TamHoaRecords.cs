using Games.TamHoa;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.TamHoa;

/// <summary>A Tam Hoa round's status, as <c>game.tamhoa_round.status</c> holds it (V790).</summary>
public enum TamHoaRoundStatus : short
{
    Open = 1,
    Closed = 2,
    Settled = 3,
    Voided = 4,
    Voiding = 5,
}

/// <summary>The game's lease as a driver holds it: its host, its holder id and the epoch it was taken at.</summary>
public sealed record TamHoaLease(string Host, Guid HolderId, long Epoch);

/// <summary>
/// What a round shows once it is SETTLED (docs/cong/go88/HOP-DONG-TAM-HOA.md §6.4, §7): the result, where it came from, the jackpot's reels
/// and the key — its string, <c>rs.t</c>, is <see cref="ResultText"/>. 🔴 Never read for a round that is not settled: the store's reads hand
/// it over only from status 3 on (<see cref="TamHoaRoundStore.RoundColumns"/>), so nothing told before <c>11006</c> can carry it.
/// </summary>
public sealed record TamHoaReveal(int Result, ResultSource Source, JackpotReels Reels, string Key)
{
    /// <summary>The string <c>11006 rs.t</c> carries: <c>#&lt;sid&gt;{&lt;shown result&gt;}&lt;key&gt;</c> — a steered round's hashes to its md5 only when it shows the result drawn at the open.</summary>
    public string ResultText(long counter) => Commitment.ResultText(counter, Result, Key);
}

/// <summary>
/// A round as the store's reads hand it: its schedule, its published hash (<see cref="Md5"/>, from the open on) and, once it is settled,
/// its <see cref="Reveal"/>. The result drawn at the open is in none of them: only the close reads it (contract §7).
/// </summary>
public sealed record TamHoaRoundRecord(
    long Id,
    long Counter,
    TamHoaRoundStatus Status,
    DateTimeOffset OpensAt,
    DateTimeOffset ClosesAt,
    DateTimeOffset SettlesAt,
    DateTimeOffset EndsAt,
    DateTimeOffset? ClosedAt,
    DateTimeOffset? SettledAt,
    DateTimeOffset? VoidedAt,
    string Md5,
    TamHoaReveal? Reveal)
{
    public bool IsLive => Status is TamHoaRoundStatus.Open or TamHoaRoundStatus.Closed or TamHoaRoundStatus.Voiding;
}

/// <summary>The game's newest round (null before the first) and the database's clock, read in one statement: the narrator's view.</summary>
public sealed record TamHoaRoundSeen(TamHoaRoundRecord? Round, DateTimeOffset Clock);

/// <summary>A settled round as the road shows it (<c>11000 htr</c>): its number and its result.</summary>
public sealed record TamHoaPaidRound(long Id, long Counter, int Result);

/// <summary>A pop of a settled round: when it was decided, what it popped, the round's reels (its pattern) and its largest shares.</summary>
public sealed record TamHoaJackpotLine(
    long PopId, long RoundId, long Counter, DateTimeOffset DecidedAt, long Amount, JackpotReels Reels, IReadOnlyList<JackpotShare> Winners);

/// <summary>The lease row, the game's newest round and the database's clock, read together.</summary>
public sealed record TamHoaStanding(
    TamHoaLease? Holder,
    DateTimeOffset AcquiredAt,
    DateTimeOffset ExpiresAt,
    bool Offered,
    TamHoaRoundRecord? Latest,
    DateTimeOffset Clock)
{
    public bool IsHeldAs(TamHoaLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return Holder is { } holder && holder.HolderId == lease.HolderId && holder.Epoch == lease.Epoch;
    }

    /// <summary>The newest round can only be refunded: frozen already, or still open though the lease was taken after its close.</summary>
    public bool OnlyARefundIsLeft =>
        Latest is { Status: TamHoaRoundStatus.Voiding } || (Latest is { Status: TamHoaRoundStatus.Open } open && AcquiredAt > open.ClosesAt);
}

/// <summary>
/// A close: whether it applied, and then the result it wrote, where that result came from (the draw, or the lever that laid it), the
/// jackpot's reels, and the round's jackpot ask as the close decided it (popped or cancelled; null without one, or with the jackpot off).
/// The driver keeps it to itself: the result goes out only with <c>11006</c>, after the settlement.
/// </summary>
public sealed record TamHoaClose(bool Closed, int? Result, ResultSource? Source, JackpotReels? Reels, JackpotPop? Jackpot)
{
    public static readonly TamHoaClose NotClosed = new(false, null, null, null, null);

    /// <summary>The round closed popped: its result is the ask's gate, its reels that gate's four coins.</summary>
    public bool Popped => Jackpot is { Status: JackpotPopStatus.Popped };
}

/// <summary>
/// One bet request — <c>11002</c> (one gate) or <c>11010</c> (several, each once) — under the id the host gave it when it arrived: the
/// ledger's key, what a request whose outcome was not known is sent again under.
/// </summary>
public sealed record TamHoaBetRequest(Guid RequestId, long RoundId, long LoginId, long PlayerId, IReadOnlyList<BetStake> Stakes)
{
    /// <summary>The coins the request moves.</summary>
    public long Total => Stakes.Sum(stake => stake.Amount);
}

public enum TamHoaBetVerdict
{
    Taken = 1,

    /// <summary>The ledger had the request already (a resend of one whose outcome was not known): nothing was applied twice.</summary>
    AlreadyTaken = 2,

    Refused = 3,
}

/// <summary>
/// What became of a request. Taken: its bets, what the player now holds on each of the three gates of the round (gate 1 first), and the
/// balance after. Refused: why, and the balance read under its lock when the ledger read one. AlreadyTaken: the bets the ledger took.
/// </summary>
public sealed record TamHoaBetOutcome(
    TamHoaBetVerdict Verdict,
    BetRefusal? Refusal,
    IReadOnlyList<TamHoaBetRecord> Bets,
    IReadOnlyList<long>? Holding,
    long? Balance);

/// <summary>A bet as its row has it.</summary>
public sealed record TamHoaBetRecord(long Id, Guid RequestId, long RoundId, long PlayerId, int Gate, long Amount, DateTimeOffset PlacedAt);

/// <summary>
/// What the table holds in a round (<c>11007 tbU, tbM</c>; <c>11006 rs.b[].v, pc</c>; <c>11000 rs.pc, bm</c>): the stakes and the players
/// on each of the three gates (gate 1 first), and the players who bet at all.
/// </summary>
public sealed record TamHoaTable(IReadOnlyList<long> Stakes, IReadOnlyList<int> PlayersOn, int Players)
{
    public static readonly TamHoaTable Empty = new([0, 0, 0], [0, 0, 0], 0);

    /// <summary>The whole table's stake.</summary>
    public long Staked => Stakes.Sum();
}

/// <summary>
/// What a player of a settled round got: <see cref="Returned"/> from the round (the stake included — <c>11006 p.wm</c>) and, apart,
/// <see cref="JackpotShare"/>, the share of the round's pop paid to its wallet (<c>p.jpV</c>; the lead, 2026-12-17, question 7).
/// </summary>
public sealed record TamHoaPlayerReturn(long Returned, long JackpotShare);

/// <summary>The escrow, the positions and the bets of a round do not hold the same stakes: nothing is paid (rule 16).</summary>
public sealed class TamHoaEscrowMismatchException(long roundId, string detail)
    : Exception($"Tam Hoa round {roundId}: {detail}; nothing was paid.")
{
    public long RoundId { get; } = roundId;
}
