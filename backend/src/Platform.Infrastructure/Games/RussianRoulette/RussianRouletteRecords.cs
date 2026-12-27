using Games.RussianRoulette;
using Platform.Infrastructure.Games.Jackpot;

namespace Platform.Infrastructure.Games.RussianRoulette;

/// <summary>A Russian Roulette round's status, as <c>game.russianroulette_round.status</c> holds it (V930).</summary>
public enum RussianRouletteRoundStatus : short
{
    Open = 1,
    Closed = 2,
    Settled = 3,
    Voided = 4,
    Voiding = 5,
}

/// <summary>The game's lease as a driver holds it: its host, its holder id and the epoch it was taken at.</summary>
public sealed record RussianRouletteLease(string Host, Guid HolderId, long Epoch);

/// <summary>
/// What a round shows once it is SETTLED (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §6.6, §7): the outcome, where it came from, the jackpot's
/// reels and the key — its string, <c>rs.t</c>, is <see cref="ResultText"/>. 🔴 Never read for a round that is not settled: the store's
/// reads hand it over only from status 3 on (<see cref="RussianRouletteRoundStore.RoundColumns"/>), so nothing told before <c>8006</c> can
/// carry it.
/// </summary>
public sealed record RussianRouletteReveal(Outcome Outcome, ResultSource Source, JackpotReels Reels, string Key)
{
    /// <summary>
    /// The string <c>8006 rs.t</c> carries — a steered round's hashes to its md5 only when it shows the outcome drawn at the open.
    /// </summary>
    public string ResultText(long counter) => Commitment.ResultText(counter, Outcome, Key);
}

/// <summary>
/// A round as the store's reads hand it: its schedule, its published hash (<see cref="Md5"/>, from the open on) and, once it is settled,
/// its <see cref="Reveal"/>. The outcome drawn at the open is in none of them: only the close reads it (contract §7).
/// <para>
/// <see cref="EndsAt"/> is null while the round is open: the show's length is the live chamber's, so the close writes it (V930).
/// </para>
/// </summary>
public sealed record RussianRouletteRoundRecord(
    long Id,
    long Counter,
    RussianRouletteRoundStatus Status,
    DateTimeOffset OpensAt,
    DateTimeOffset ClosesAt,
    DateTimeOffset SettlesAt,
    DateTimeOffset? EndsAt,
    DateTimeOffset? ClosedAt,
    DateTimeOffset? SettledAt,
    DateTimeOffset? VoidedAt,
    string Md5,
    RussianRouletteReveal? Reveal)
{
    public bool IsLive => Status is RussianRouletteRoundStatus.Open or RussianRouletteRoundStatus.Closed or RussianRouletteRoundStatus.Voiding;
}

/// <summary>The game's newest round (null before the first) and the database's clock, read in one statement: the narrator's view.</summary>
public sealed record RussianRouletteRoundSeen(RussianRouletteRoundRecord? Round, DateTimeOffset Clock);

/// <summary>A settled round as the road shows it (<c>8000 htr</c>): its number and its outcome.</summary>
public sealed record RussianRoulettePaidRound(long Id, long Counter, Outcome Outcome);

/// <summary>A pop of a settled round: when it was decided, what it popped, the round's reels (its pattern) and its largest shares.</summary>
public sealed record RussianRouletteJackpotLine(
    long PopId,
    long RoundId,
    long Counter,
    DateTimeOffset DecidedAt,
    long Amount,
    Outcome Outcome,
    JackpotReels Reels,
    IReadOnlyList<JackpotShare> Winners);

/// <summary>The lease row, the game's newest round and the database's clock, read together.</summary>
public sealed record RussianRouletteStanding(
    RussianRouletteLease? Holder,
    DateTimeOffset AcquiredAt,
    DateTimeOffset ExpiresAt,
    bool Offered,
    RussianRouletteRoundRecord? Latest,
    DateTimeOffset Clock)
{
    public bool IsHeldAs(RussianRouletteLease lease)
    {
        ArgumentNullException.ThrowIfNull(lease);
        return Holder is { } holder && holder.HolderId == lease.HolderId && holder.Epoch == lease.Epoch;
    }

    /// <summary>The newest round can only be refunded: frozen already, or still open though the lease was taken after its close.</summary>
    public bool OnlyARefundIsLeft =>
        Latest is { Status: RussianRouletteRoundStatus.Voiding }
        || (Latest is { Status: RussianRouletteRoundStatus.Open } open && AcquiredAt > open.ClosesAt);
}

/// <summary>
/// A close: whether it applied, and then the outcome it wrote, where that outcome came from (the draw, or the lever that laid it), the
/// jackpot's reels, when the client's show will end, and the round's jackpot ask as the close decided it (popped or cancelled; null without
/// one, or with the jackpot off). The driver keeps it to itself: the outcome goes out only with <c>8006</c>, after the settlement.
/// </summary>
public sealed record RussianRouletteClose(
    bool Closed, Outcome? Outcome, ResultSource? Source, JackpotReels? Reels, DateTimeOffset? EndsAt, JackpotPop? Jackpot)
{
    public static readonly RussianRouletteClose NotClosed = new(false, null, null, null, null, null);

    /// <summary>The round closed popped: its live chamber is the ask's gate, its three reels the round's own picture.</summary>
    public bool Popped => Jackpot is { Status: JackpotPopStatus.Popped };
}

/// <summary>
/// One bet request — <c>8002</c> (one gate) or <c>8010</c> (the last round's board, each gate once) — under the id the host gave it when it
/// arrived: the ledger's key, what a request whose outcome was not known is sent again under.
/// </summary>
public sealed record RussianRouletteBetRequest(Guid RequestId, long RoundId, long LoginId, long PlayerId, IReadOnlyList<BetStake> Stakes)
{
    /// <summary>The coins the request moves.</summary>
    public long Total => Stakes.Sum(stake => stake.Amount);
}

public enum RussianRouletteBetVerdict
{
    Taken = 1,

    /// <summary>The ledger had the request already (a resend of one whose outcome was not known): nothing was applied twice.</summary>
    AlreadyTaken = 2,

    Refused = 3,
}

/// <summary>
/// What became of a request. Taken: its bets, what the player now holds on each of the eight gates of the round
/// (<see cref="Entries.All"/>'s order), and the balance after. Refused: why, and the balance read under its lock when the ledger read one.
/// AlreadyTaken: the bets the ledger took.
/// </summary>
public sealed record RussianRouletteBetOutcome(
    RussianRouletteBetVerdict Verdict,
    BetRefusal? Refusal,
    IReadOnlyList<RussianRouletteBetRecord> Bets,
    RussianRouletteHolding? Holding,
    long? Balance);

/// <summary>
/// The eight gates of a round as a bet's answer shows them (<c>8002 bs</c>, contract §6.2), in <see cref="Entries.All"/>'s order: what one
/// player holds on each (<c>b</c>), what the whole table holds (<c>v</c>) and how many bet it (<c>bc</c>). Read in one statement, so the
/// three always tell the same instant.
/// </summary>
public sealed record RussianRouletteHolding(IReadOnlyList<long> Own, IReadOnlyList<long> Table, IReadOnlyList<int> Bettors)
{
    public static readonly RussianRouletteHolding Nothing =
        new(new long[Entries.All.Count], new long[Entries.All.Count], new int[Entries.All.Count]);
}

/// <summary>A bet as its row has it.</summary>
public sealed record RussianRouletteBetRecord(
    long Id, Guid RequestId, long RoundId, long PlayerId, int Entry, long Amount, DateTimeOffset PlacedAt);

/// <summary>
/// What the table holds in a round (<c>8007 bs</c>; <c>8006 rs.b[].v</c>; <c>8000 bs</c>): the stakes and the players on each of the eight
/// gates (<see cref="Entries.All"/>'s order), and the players who bet at all.
/// </summary>
public sealed record RussianRouletteTable(IReadOnlyList<long> Stakes, IReadOnlyList<int> PlayersOn, int Players)
{
    public static readonly RussianRouletteTable Empty = new(new long[Entries.All.Count], new int[Entries.All.Count], 0);

    /// <summary>The whole table's stake.</summary>
    public long Staked => Stakes.Sum();
}

/// <summary>
/// What a player of a settled round got: <see cref="Returned"/> from the round (the stake included — <c>8006 p.wm</c>) and, apart,
/// <see cref="JackpotShare"/>, the share of the round's pop paid to its wallet (<c>p.jpV</c>).
/// </summary>
public sealed record RussianRoulettePlayerReturn(long Returned, long JackpotShare);

/// <summary>The escrow, the positions and the bets of a round do not hold the same stakes: nothing is paid (rule 16).</summary>
public sealed class RussianRouletteEscrowMismatchException(long roundId, string detail)
    : Exception($"Russian Roulette round {roundId}: {detail}; nothing was paid.")
{
    public long RoundId { get; } = roundId;
}
