using System.Globalization;
using System.Text;
using Games.BanCa;

namespace Platform.Infrastructure.Games.BanCa;

/// <summary>Bắn Cá's numbers on the platform (docs/THIET-KE-BAN-CA.md).</summary>
public static class BanCaGame
{
    /// <summary>The host lobby's game id (Define.ts:390, <c>CA</c>).</summary>
    public const short GameId = 400;
}

/// <summary>A desk as its row holds it: its room, and the seed and start of its fish world.</summary>
public sealed record BanCaDeskRow(long Id, RoomKind Room, long Seed, DateTimeOffset WorldStartedAt, DateTimeOffset OpenedAt, DateTimeOffset? ClosedAt);

/// <summary>An open session at a desk as its seat shows it: who, and what its escrow holds by its sums.</summary>
public sealed record BanCaSeatRow(long SessionId, short Seat, long PlayerId, string DisplayName, long Holds);

/// <summary>Why a session did not open: nothing was written, no money moved.</summary>
public enum BanCaOpenRefusal
{
    None,

    /// <summary>The main balance is below the room's smallest bullet (popup 106 in the lobby).</summary>
    InsufficientFunds,

    /// <summary>The player has an open session already: that one is the player's.</summary>
    AlreadyOpen,

    /// <summary>Another open session holds the seat.</summary>
    SeatTaken,

    /// <summary>The game is closed (its switch).</summary>
    Closed,

    /// <summary>The player's login is not live any more.</summary>
    SessionEnded,
}

/// <summary>What opening a session needs: who, at which seat, the room's smallest bullet, the ticket's hash, how long the seat is held.</summary>
public sealed record BanCaOpenRequest(long PlayerId, long LoginId, long DeskId, short Seat, long LeastBet, byte[] TicketHash, TimeSpan HeldFor);

public sealed record BanCaOpened(long SessionId, long BuyIn);

public sealed record BanCaOpen(BanCaOpened? Session, BanCaOpenRefusal Refusal);

/// <summary>A session as its row holds it.</summary>
public sealed record BanCaSessionRow(
    long Id,
    long PlayerId,
    long LoginId,
    long DeskId,
    short Seat,
    bool Open,
    int BatchSeq,
    long BuyIn,
    long TopUps,
    int TopUpCount,
    long Staked,
    long Won,
    long Refunded,
    long? CashedOut,
    DateTimeOffset HeldUntil,
    DateTimeOffset OpenedAt)
{
    /// <summary>What the escrow holds by the session's own sums (the ledger's balance must say the same).</summary>
    public long Holds => BuyIn + TopUps - Staked + Won + Refunded;
}

/// <summary>A fire the seat took: the bullet and the bet the batch charges for it.</summary>
public sealed record BanCaShot(long BulletId, long Bet);

/// <summary>
/// A hit the seat decided (Games.BanCa.CatchOdds, a cryptographic draw, BEFORE the batch is written): the bullet, the fish it
/// hit and its kind, and the multiplier a catch pays — 0 when the draw missed.
/// </summary>
public sealed record BanCaHit(long BulletId, long FishId, int FishKind, int Multiplier)
{
    /// <summary>
    /// The fish its catch takes along, decided with it (docs/THIET-KE-BAN-CA.md §9.1) — a bomb's blast, the king's soldiers, a
    /// leader's followers — each paid at the bullet's bet if nobody killed it first. Empty for a plain catch and for a miss.
    /// </summary>
    public IReadOnlyList<Victim> Along { get; init; } = [];

    /// <summary>The budget of the laser its catch grants — the squid's, its shooter holding none — or 0.</summary>
    public int GrantsLaser { get; init; }
}

/// <summary>
/// A laser fired (2014, <c>sid</c> 1): the laser, and the fish its beam kills, decided before the batch — in the client's order,
/// within its budget, a ranged fish's pay drawn (Games.BanCa.SpecialFish.Spend).
/// </summary>
public sealed record BanCaLaserShot(long LaserId, IReadOnlyList<Victim> Beam);

/// <summary>
/// One batch of a session (docs/THIET-KE-BAN-CA.md §6.3): its number, the fires, the hits and the refunds, in the order they
/// came. Fixed before the first attempt to write it: its key and intent are built from it, outside every retry.
/// </summary>
public sealed record BanCaBatch(long SessionId, long DeskId, int Seq, IReadOnlyList<BanCaShot> Shots, IReadOnlyList<BanCaHit> Hits, IReadOnlyList<long> Refunds)
{
    /// <summary>The lasers the batch fires, in the order the client fired them.</summary>
    public IReadOnlyList<BanCaLaserShot> Lasers { get; init; } = [];

    /// <summary>The batch's key: one per session and number.</summary>
    public string Key => string.Create(CultureInfo.InvariantCulture, $"banca:b:{SessionId}:{Seq}");

    /// <summary>Every value the batch writes, in order: a retry under the same key with other content is a conflict, never a second batch.</summary>
    public string Intent()
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{SessionId}|{DeskId}|{Seq}|s");
        foreach (var shot in Shots)
        {
            text.Append(CultureInfo.InvariantCulture, $";{shot.BulletId}:{shot.Bet}");
        }

        text.Append("|h");
        foreach (var hit in Hits)
        {
            text.Append(CultureInfo.InvariantCulture, $";{hit.BulletId}:{hit.FishId}:{hit.FishKind}:{hit.Multiplier}");
            foreach (var victim in hit.Along)
            {
                text.Append(CultureInfo.InvariantCulture, $"+{victim.FishId}/{victim.Kind}/{victim.Multiplier}");
            }

            if (hit.GrantsLaser > 0)
            {
                text.Append(CultureInfo.InvariantCulture, $"L{hit.GrantsLaser}");
            }
        }

        if (Lasers.Count > 0)
        {
            text.Append("|l");
            foreach (var laser in Lasers)
            {
                text.Append(CultureInfo.InvariantCulture, $";{laser.LaserId}");
                foreach (var victim in laser.Beam)
                {
                    text.Append(CultureInfo.InvariantCulture, $"+{victim.FishId}/{victim.Kind}/{victim.Multiplier}");
                }
            }
        }

        text.Append("|r");
        foreach (var refund in Refunds)
        {
            text.Append(CultureInfo.InvariantCulture, $";{refund}");
        }

        return text.ToString();
    }

    /// <summary>Whether writing it may move money: a fire, a catch, a refund or a laser's beam. Only misses: nothing to move.</summary>
    public bool MayMoveMoney => Shots.Count > 0 || Refunds.Count > 0 || Hits.Any(hit => hit.Multiplier > 0) || Lasers.Any(laser => laser.Beam.Count > 0);
}

/// <summary>A catch a batch paid.</summary>
public sealed record BanCaCatch(long BulletId, long FishId, int FishKind, long Bet, int Multiplier, long Won);

/// <summary>A fish a catch took along (<paramref name="CauseFishId"/>: that catch's fish) or a laser's beam killed (null), and paid.</summary>
public sealed record BanCaAlong(long? CauseFishId, long FishId, int FishKind, long Bet, int Multiplier, long Won);

/// <summary>A laser a squid's catch granted: held by the player until it fires or expires.</summary>
public sealed record BanCaLaser(long LaserId, long SquidFishId, long Bet, int Budget, DateTimeOffset ExpiresAt);

/// <summary>A laser the batch fired: what its beam killed and paid. Not fired: it was not the player's to fire (fired before, expired).</summary>
public sealed record BanCaLaserFired(long LaserId, bool Fired, long Bet, IReadOnlyList<BanCaAlong> Killed);

/// <summary>A refunded bullet.</summary>
public sealed record BanCaRefund(long BulletId, long Bet);

/// <summary>
/// What a written batch did — the truth the seat updates its book and tells the desk from, after the COMMIT.
/// </summary>
/// <param name="Charged">Bullets whose bets the batch charged.</param>
/// <param name="Refused">Fires it could not charge (not enough in the escrow, or a bullet id the session had used).</param>
/// <param name="Caught">Hits that caught their fish and were paid.</param>
/// <param name="Missed">Hits that caught nothing: the draw missed, or another player's catch of the same fish came first.</param>
/// <param name="Void">Hits of a bullet that could not hit: unknown to the session, refused, or already resolved.</param>
/// <param name="Escrow">The escrow's balance right after the batch.</param>
public sealed record BanCaWritten(
    int Seq,
    IReadOnlyList<long> Charged,
    IReadOnlyList<long> Refused,
    IReadOnlyList<BanCaCatch> Caught,
    IReadOnlyList<long> Missed,
    IReadOnlyList<long> Void,
    IReadOnlyList<BanCaRefund> Refunded,
    long Staked,
    long Won,
    long RefundedAmount,
    long Escrow)
{
    /// <summary>What the batch moved into the escrow: its payments and refunds, less its stakes.</summary>
    public long Net => Won + RefundedAmount - Staked;

    /// <summary>The fish its catches took along, paid (<see cref="Won"/> counts them).</summary>
    public IReadOnlyList<BanCaAlong> Along { get; init; } = [];

    /// <summary>The lasers its catches granted.</summary>
    public IReadOnlyList<BanCaLaser> Granted { get; init; } = [];

    /// <summary>The lasers it fired, in the batch's order (<see cref="Won"/> counts their beams).</summary>
    public IReadOnlyList<BanCaLaserFired> Lasers { get; init; } = [];
}

/// <summary>Why a batch was not written: nothing was, and the seat reads the session again.</summary>
public enum BanCaWriteFailure
{
    None,

    /// <summary>The session is not at the batch before this one any more: another writer moved it.</summary>
    Stale,

    /// <summary>The session is closed.</summary>
    Closed,
}

public sealed record BanCaWrite(BanCaWritten? Written, BanCaWriteFailure Failure);

/// <summary>A top-up: what came from the main account (0: nothing to bring), and the escrow after it.</summary>
public sealed record BanCaTopUp(long Amount, long Escrow);

/// <summary>A close: the bullets it refunded and what went back to the main account.</summary>
public sealed record BanCaClosed(long SessionId, long CashedOut, IReadOnlyList<BanCaRefund> Refunded, bool ClosedBefore);
