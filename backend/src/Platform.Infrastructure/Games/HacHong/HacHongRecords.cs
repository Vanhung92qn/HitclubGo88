using Games.HacHong;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.HacHong;

/// <summary>A Hắc Hồng round's status, as <c>game.hachong_round.status</c> holds it (V920).</summary>
public enum HacHongRoundStatus : short
{
    Open = 1,
    Closed = 2,
    Settled = 3,
    Voided = 4,
    Voiding = 5,
}

/// <summary>The game's lease as a driver holds it: its host, its holder id and the epoch it was taken at.</summary>
public sealed record HacHongLease(string Host, Guid HolderId, long Epoch);

/// <summary>
/// What a round shows once it is SETTLED (docs/cong/go88/HOP-DONG-HAC-HONG.md §6.4, §7): the three cards, where they came from and the key
/// — the string <c>rs.t</c> is <see cref="ResultText"/>. 🔴 Never read for a round that is not settled: the store's reads hand it over only
/// from status 3 on (<see cref="HacHongRoundStore.RoundColumns"/>), so nothing told before <c>5006</c> can carry it.
/// </summary>
public sealed record HacHongReveal(Outcome Cards, ResultSource Source, string Key)
{
    /// <summary>The string <c>5006 rs.t</c> carries: <c>#&lt;sid&gt;{&lt;c1,c2,c3&gt;}&lt;key&gt;</c> — a steered round's hashes to its md5 only when it shows the cards drawn at the open.</summary>
    public string ResultText(long counter) => Commitment.ResultText(counter, Cards, Key);
}

/// <summary>
/// A round as the store's reads hand it: its schedule, its published hash (<see cref="Md5"/>, from the open on) and, once it is settled,
/// its <see cref="Reveal"/>. The cards drawn at the open are in none of them: only the close reads them (contract §7).
/// </summary>
public sealed record HacHongRoundRecord(
    long Id,
    long Counter,
    HacHongRoundStatus Status,
    DateTimeOffset OpensAt,
    DateTimeOffset ClosesAt,
    DateTimeOffset SettlesAt,
    DateTimeOffset EndsAt,
    DateTimeOffset? ClosedAt,
    DateTimeOffset? SettledAt,
    DateTimeOffset? VoidedAt,
    string Md5,
    HacHongReveal? Reveal)
{
    public bool IsLive => Status is HacHongRoundStatus.Open or HacHongRoundStatus.Closed or HacHongRoundStatus.Voiding;
}

/// <summary>The game's newest round (null before the first) and the database's clock, read in one statement: the narrator's view.</summary>
public sealed record HacHongRoundSeen(HacHongRoundRecord? Round, DateTimeOffset Clock);

/// <summary>A settled round as the road shows it (<c>5000 htr</c>): its number and its three cards.</summary>
public sealed record HacHongPaidRound(long Id, long Counter, Outcome Cards);

/// <summary>A pop of a settled round: when it was decided, what it popped, the round's cards (its straight flush) and its largest shares.</summary>
public sealed record HacHongJackpotLine(
    long PopId, long RoundId, long Counter, DateTimeOffset DecidedAt, long Amount, Outcome Cards, IReadOnlyList<JackpotShare> Winners);

/// <summary>The lease row, the game's newest round and the database's clock, read together.</summary>
public sealed record HacHongStanding(
    HacHongLease? Holder,
    DateTimeOffset AcquiredAt,
    DateTimeOffset ExpiresAt,
    bool Offered,
    HacHongRoundRecord? Latest,
    DateTimeOffset Clock)
{
    public bool IsHeldAs(HacHongLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return Holder is { } holder && holder.HolderId == lease.HolderId && holder.Epoch == lease.Epoch;
    }

    /// <summary>The newest round can only be refunded: frozen already, or still open though the lease was taken after its close.</summary>
    public bool OnlyARefundIsLeft =>
        Latest is { Status: HacHongRoundStatus.Voiding } || (Latest is { Status: HacHongRoundStatus.Open } open && AcquiredAt > open.ClosesAt);
}

/// <summary>
/// A close: whether it applied, and then the cards it wrote, where they came from (the draw, or the lever that laid them), and the round's
/// jackpot ask as the close decided it (popped or cancelled; null without one, or with the jackpot off). The driver keeps it to itself: the
/// cards go out only with <c>5006</c>, after the settlement.
/// </summary>
public sealed record HacHongClose(bool Closed, Outcome? Cards, ResultSource? Source, JackpotPop? Jackpot)
{
    public static readonly HacHongClose NotClosed = new(false, null, null, null);

    /// <summary>The round closed popped: its cards are a straight flush of the ask's suit.</summary>
    public bool Popped => Jackpot is { Status: JackpotPopStatus.Popped };
}

/// <summary>
/// One bet request — <c>5002</c> (one entry) or <c>5010</c> (several, each once) — under the id the host gave it when it arrived: the
/// ledger's key, what a request whose outcome was not known is sent again under.
/// </summary>
public sealed record HacHongBetRequest(Guid RequestId, long RoundId, long LoginId, long PlayerId, IReadOnlyList<BetStake> Stakes)
{
    /// <summary>The coins the request moves.</summary>
    public long Total => Stakes.Sum(stake => stake.Amount);
}

public enum HacHongBetVerdict
{
    Taken = 1,

    /// <summary>The ledger had the request already (a resend of one whose outcome was not known): nothing was applied twice.</summary>
    AlreadyTaken = 2,

    Refused = 3,
}

/// <summary>
/// What became of a request. Taken: its bets, what the player now holds on each of the nine entries (entry 0 first), and the balance after.
/// Refused: why, and the balance read under its lock when the ledger read one. AlreadyTaken: the bets the ledger took.
/// </summary>
public sealed record HacHongBetOutcome(
    HacHongBetVerdict Verdict,
    BetRefusal? Refusal,
    IReadOnlyList<HacHongBetRecord> Bets,
    IReadOnlyList<long>? Holding,
    long? Balance);

/// <summary>A bet as its row has it.</summary>
public sealed record HacHongBetRecord(long Id, Guid RequestId, long RoundId, long PlayerId, BetEntry Entry, long Amount, DateTimeOffset PlacedAt);

/// <summary>
/// What the table holds in a round (<c>5007 tbU, tbM</c>; <c>5006 rs.b[].v, pc</c>; <c>5000 bs</c>): the stakes and the players on each of
/// the nine entries (entry 0 first), and the players who bet at all.
/// </summary>
public sealed record HacHongTable(IReadOnlyList<long> Stakes, IReadOnlyList<int> PlayersOn, int Players)
{
    public static readonly HacHongTable Empty = new(new long[Entries.Count], new int[Entries.Count], 0);

    /// <summary>The whole table's stake.</summary>
    public long Staked => Stakes.Sum();
}

/// <summary>
/// What a player of a settled round got: <see cref="Returned"/> from the round (the stake included — <c>5006 p.wm</c>) and, apart,
/// <see cref="JackpotShare"/>, the share of the round's pop paid to its wallet (<c>p.jpV</c>).
/// </summary>
public sealed record HacHongPlayerReturn(long Returned, long JackpotShare);

/// <summary>The escrow, the positions and the bets of a round do not hold the same stakes: nothing is paid (rule 16).</summary>
public sealed class HacHongEscrowMismatchException(long roundId, string detail)
    : Exception($"Hắc Hồng round {roundId}: {detail}; nothing was paid.")
{
    public long RoundId { get; } = roundId;
}
