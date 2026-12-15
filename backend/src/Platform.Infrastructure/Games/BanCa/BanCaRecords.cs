using System.Globalization;
using System.Text;
using Games.BanCa;

namespace Platform.Infrastructure.Games.BanCa;

/// <summary>Bắn Cá's numbers on the platform (docs/THIET-KE-BAN-CA.md), for every version: each takes the version's game id.</summary>
public static class BanCaGame
{
    /// <summary>
    /// The owners of a version's room jackpots (JackpotReal) start here: its game id × 1 000 000 000, plus the pot × 1 000 (<see cref="BanCaPot"/>:
    /// 0 for a room's one jackpot), plus the room (3, 4) — as Trên Dưới's owners are 206 000 000 000 plus a stake. Thiềm Thừ's (400) are
    /// 400 000 000 003 and 400 000 000 004; Hải Thần's gods' (2400, room 4) 2 400 000 079 004 and 2 400 000 039 004.
    /// </summary>
    public static long JackpotOwnerBaseOf(short gameId) => gameId * 1_000_000_000L;

    /// <summary>The owner of the jackpot of a version's room: its one jackpot (<see cref="BanCaPot.Room"/>).</summary>
    public static long JackpotOwnerOf(short gameId, RoomKind room) => JackpotOwnerOf(gameId, room, BanCaPot.Room);

    /// <summary>The owner of jackpot <paramref name="pot"/> of a version's room.</summary>
    public static long JackpotOwnerOf(short gameId, RoomKind room, BanCaPot pot) => JackpotOwnerBaseOf(gameId) + (short)pot * 1_000L + (short)room;

    /// <summary>
    /// <see cref="JackpotOwnerOf(short, RoomKind)"/> in SQL, of a game id and a room column of the same row (a desk's, a pop's desk's): widened to
    /// bigint BEFORE the product — a smallint times 1 000 000 000 is an integer, and 400 of them overflow it.
    /// </summary>
    public static string JackpotOwnerSql(string gameId, string room) => $"({gameId}::bigint * 1000000000 + {room})";

    /// <summary>
    /// <see cref="JackpotOwnerOf(short, RoomKind, BanCaPot)"/> in SQL, of a game id, a room and a pot column of the same row (a jackpot's, a
    /// pop's): for pot 0 the value of <see cref="JackpotOwnerSql(string, string)"/>.
    /// </summary>
    public static string JackpotOwnerSql(string gameId, string room, string pot) => $"({gameId}::bigint * 1000000000 + {pot} * 1000 + {room})";

    /// <summary>
    /// Whether the room of game <paramref name="gameId"/> and room <paramref name="room"/> (SQL of the same row) is a room of the gods: it has
    /// more than one jackpot — only Hải Thần's room 4 has, the gods' two (V605's ck_banca_jackpot_pot). It names none of V605's columns: the
    /// store's paths of a room's one jackpot ask it and run on the schema of every migration since V590 (the migration tests' stores do).
    /// </summary>
    public static string GodsRoomSql(string gameId, string room) =>
        $"((SELECT count(*) FROM game.banca_jackpot AS g WHERE g.game_id = {gameId} AND g.room_kind = {room}) > 1)";

    /// <summary>The jackpot a pop of <paramref name="cause"/> pays: a god's its own (79, 39), the dragon's and the frog's their room's one.</summary>
    public static BanCaPot PotOf(BanCaPopCause cause) => cause switch
    {
        BanCaPopCause.GoldenGod => BanCaPot.Golden,
        BanCaPopCause.SilverGod => BanCaPot.Silver,
        _ => BanCaPot.Room,
    };

    /// <summary>
    /// The golden frog's fish ids (room 4): this plus its life at the desk (1 the first, +1 at each re-arm) — far beyond the world's
    /// fish (Games.BanCa.FishSchedule numbers ten thousand a phase), exact in the client.
    /// </summary>
    public const long FrogFishBase = 1L << 40;

    /// <summary>The fish id of the desk's frog of <paramref name="life"/>.</summary>
    public static long FrogFishId(int life) => FrogFishBase + life;

    /// <summary>The life of the frog whose fish id is <paramref name="fishId"/>, or null: no frog's.</summary>
    public static int? FrogLifeOf(long fishId) => fishId > FrogFishBase && fishId - FrogFishBase <= int.MaxValue ? (int)(fishId - FrogFishBase) : null;
}

/// <summary>
/// Which of a room's jackpots (game.banca_jackpot.pot_kind, V605): a room's one jackpot (0: rooms 3 and 4 of Thiềm Thừ, room 3 of Hải Thần),
/// or one of the two of Hải Thần's room 4, "Đón Lộc Thần Tiền" — its gods' kinds (docs/THIET-KE-BAN-CA.md §2.9).
/// </summary>
public enum BanCaPot : short
{
    Room = 0,

    /// <summary>Hũ Bạc, the silver god's (39).</summary>
    Silver = 39,

    /// <summary>Hũ Vàng, the golden god's (79).</summary>
    Golden = 79,
}

/// <summary>
/// A room's jackpot as game.banca_jackpot holds it: which, its seed, and where it is full — a ceiling for the gods' (the portal lead's Q5 of
/// 2026-12-15: a batch puts in at most what fills it, the rest stays the house's), none for a room's one jackpot.
/// </summary>
public sealed record BanCaPotRow(BanCaPot Pot, long Seed, long? FullAt);

/// <summary>A desk as its row holds it: its version (game id) and room, and the seed and start of its fish world.</summary>
public sealed record BanCaDeskRow(long Id, short GameId, RoomKind Room, long Seed, DateTimeOffset WorldStartedAt, DateTimeOffset OpenedAt, DateTimeOffset? ClosedAt);

/// <summary>An open session at a desk as its seat shows it: who, and what its escrow holds by its sums.</summary>
public sealed record BanCaSeatRow(long SessionId, short Seat, long PlayerId, string DisplayName, long Holds)
{
    /// <summary>The avatar the player chose (<c>identity.player.avatar_id</c>), or null: the one its id gives.</summary>
    public short? AvatarId { get; init; }
}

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

/// <summary>A session as its row holds it; <see cref="GameId"/> is its desk's version.</summary>
public sealed record BanCaSessionRow(
    long Id,
    long PlayerId,
    long LoginId,
    long DeskId,
    short GameId,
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

    /// <summary>
    /// What the hit won from a boss (docs/THIET-KE-BAN-CA.md §10.1) — a dragon ball, a yin-yang coin, a frog's stage — or null.
    /// The boss is not caught: <see cref="Multiplier"/> is 0. A frog's first stage, the roar, pays through <see cref="Along"/>.
    /// </summary>
    public BanCaAward? Award { get; init; }

    /// <summary>The jackpot the hit pops — the dragon's seventh ball, the frog's last stage or a critical shot — or null.</summary>
    public BanCaPopAsk? Pop { get; init; }

    /// <summary>
    /// A free bullet of the frog gun (2005 / 2007 <c>sid</c> 64, docs/THIET-KE-BAN-CA.md §10.1): its catch pays the gun's bet ×
    /// <see cref="Multiplier"/> × <see cref="Boost"/>. It catches a plain fish only — nothing along, no laser, no boss.
    /// </summary>
    public bool Cannon { get; init; }

    /// <summary>The gun's multiplier drawn for a free bullet's catch (Games.BanCa.FrogCannon); 1 for a miss and for a bought bullet.</summary>
    public int Boost { get; init; } = 1;

    /// <summary>
    /// The times of the lucky fish a bought bullet caught (Games.BanCa.LuckyFish, docs/THIET-KE-BAN-CA.md §2.8), already in
    /// <see cref="Multiplier"/>: 1 for every other hit — a miss, a fish that is not lucky, a catch with something along.
    /// </summary>
    public int Lucky { get; init; } = LuckyFish.None;
}

/// <summary>
/// What a bullet won from a boss: a dragon ball (1), a yin-yang coin (2), a frog's stage (3), a piece of Trấn Hải Thần (4: its ordinal
/// the client's ItemID, Games.BanCa.MiniBossItem — a fin, or a piece of armour broken), an item of the golden god (5: its ordinal the
/// client's ItemID 1–7, Games.BanCa.GoldenGod.Items; the house pays it, the jackpot does not move) — game.banca_award.
/// </summary>
public enum BanCaAwardKind : short
{
    Ball = 1,
    Coin = 2,
    FrogStage = 3,
    BossItem = 4,
    GodItem = 5,
}

/// <summary>
/// An award as decided: its kind, its number (a ball's 1–6 in its visit; the stage reached; a piece's ItemID), a ball's chance and
/// the return it is paid at, a coin's, a stage's or a piece's multiplier; a frog's stage and a piece of armour name the stage they
/// were decided at, for the conditional update.
/// </summary>
public sealed record BanCaAward(BanCaAwardKind Kind, int Ordinal, int? ChanceBasisPoints, int? RtpBasisPoints, int? Multiplier)
{
    /// <summary>The frog's stage, or the pieces of Trấn Hải Thần broken, the award was decided at (a stage's, a piece of armour's), or null.</summary>
    public int? FromStage { get; init; }

    /// <summary>What it pays a bullet of <paramref name="bet"/>: a ball the return over its chance; a coin, a stage its multiplier; the roar nothing (its fish pay).</summary>
    public long PayFor(long bet) => Kind switch
    {
        BanCaAwardKind.Ball => checked((long)RtpBasisPoints!.Value * bet) / ChanceBasisPoints!.Value,
        BanCaAwardKind.FrogStage when Ordinal == 1 => 0,
        _ => checked(bet * Multiplier!.Value),
    };
}

/// <summary>
/// Why a jackpot popped: the dragon's seventh ball (1), the frog's last stage (2), a critical shot on the frog (3), a hit on the golden god
/// (4: Hũ Vàng) or on the silver god (5: Hũ Bạc) — <see cref="BanCaGame.PotOf"/>.
/// </summary>
public enum BanCaPopCause : short
{
    DragonBall = 1,
    FrogStage = 2,
    FrogCritical = 3,
    GoldenGod = 4,
    SilverGod = 5,
}

/// <summary>A pop a hit asks for: its room's jackpot, why, and the frog's stage it was decided at (none for the dragon).</summary>
public sealed record BanCaPopAsk(short Room, BanCaPopCause Cause, int? FromStage)
{
    /// <summary>The admin's order the pop carries out (docs/THIET-KE-BAN-CA.md §11), or null: a pop of the draw.</summary>
    public long? OrderId { get; init; }
}

/// <summary>
/// What a desk's hits are decided by as the database says now (docs §11): its room's rules — the return the admin set — the auto-lose
/// dial (game 400), and the room's pending pop order (the player it is for).
/// </summary>
public sealed record BanCaLevers(RoomRules Rules, int AutoLosePercent, (long OrderId, long PlayerId)? PopOrder)
{
    /// <summary>
    /// The pending pop orders of the gods' jackpots (Hải Thần's room 4, V605: one a pot at most), by pot; <see cref="PopOrder"/> is the
    /// order of the room's one jackpot, which that room has not.
    /// </summary>
    public IReadOnlyDictionary<BanCaPot, (long OrderId, long PlayerId)> GodOrders { get; init; } = new Dictionary<BanCaPot, (long OrderId, long PlayerId)>();
}

/// <summary>An award a batch paid, to the bullet that won it.</summary>
public sealed record BanCaAwarded(long BulletId, long BossFishId, BanCaAward Award, long Bet, long Won);

/// <summary>A dragon's visit at a desk as the database holds it, any host's rows: each session's balls (number, pay) and the pop.</summary>
public sealed record BanCaDragonRows(IReadOnlyList<(long SessionId, int Ordinal, long Won)> Balls, (long SessionId, long Amount)? Pop);

/// <summary>
/// A god's visit at a desk as the database holds it, any host's rows (Hải Thần's room 4): the golden god's items — the session and the
/// bullet that won each, its ItemID, what it paid — and the pop of its jackpot.
/// </summary>
public sealed record BanCaGodRows(IReadOnlyList<(long SessionId, long BulletId, int ItemId, long Won)> Items, (long SessionId, long Amount)? Pop);

/// <summary>A desk's golden frog as its row holds it: its life, its stage (0–3; 4 popped until <paramref name="RearmsAt"/>).</summary>
public sealed record BanCaFrogRow(int Life, int Stage, DateTimeOffset? RearmsAt);

/// <summary>An award a hit on the frog won — a coin, a stage — with the fish its roar killed (the first stage's), any host's.</summary>
public sealed record BanCaFrogAward(long SessionId, long BulletId, BanCaAwardKind Kind, int Ordinal, long Bet, long Won, IReadOnlyList<(long FishId, long Won)> Roared);

/// <summary>The frog's pop: who, what the jackpot paid, and the gun the winner holds for it (the one it granted, or the one it held).</summary>
public sealed record BanCaFrogPop(long SessionId, long Amount, BanCaCannon? Gun);

/// <summary>A desk's frog as the database holds it: its row (none before its first hit), the awards and the pop of one of its lives.</summary>
public sealed record BanCaFrogRows(BanCaFrogRow? Frog, IReadOnlyList<BanCaFrogAward> Awards, BanCaFrogPop? Pop);

/// <summary>A pop as the jackpot history shows it: when, the winner's name, the bullet that popped it, what the jackpot paid.</summary>
public sealed record BanCaPopLine(DateTimeOffset At, string DisplayName, long Bet, long Amount)
{
    /// <summary>Why it popped — which jackpot, in Hải Thần's history by its pops' causes — or null: a virtual pop, or a page of one room.</summary>
    public BanCaPopCause? Cause { get; init; }
}

/// <summary>A page of a room's pops, and how many there are in all (the popup's pages).</summary>
public sealed record BanCaPopPage(long Total, IReadOnlyList<BanCaPopLine> Lines);

/// <summary>A jackpot room as its virtual pops read it (V347, docs/THIET-KE-BAN-CA.md §12.3): whether they show, its seed, its bullet levels.</summary>
public sealed record BanCaVirtualRoom(bool On, long Seed, IReadOnlyList<long> Bets)
{
    /// <summary>The jackpot's ceiling (V605: a god's, <c>full_at</c>), which its virtual pops never pass; null: none (a room's one jackpot).</summary>
    public long? FullAt { get; init; }
}

/// <summary>The guests' switch the admin sets (V349, docs/THIET-KE-BAN-CA.md §12.2): whether they come, and how many a desk at most.</summary>
public sealed record BanCaBotSettings(bool Enabled, int MostPerDesk);

/// <summary>
/// A pop as the notices tell it (1008, 2036): its number, the room, what it paid, the winner's name; why it popped (which jackpot), at
/// which desk and when — a golden god's pop vanishes the golden god of every other desk of its room that came before it (2057).
/// </summary>
public sealed record BanCaPopNotice(long Id, short Room, long Amount, string DisplayName, BanCaPopCause Cause, long DeskId, DateTimeOffset At);

/// <summary>A jackpot a batch popped: what the jackpot held and paid into the winner's escrow, and the seed that refilled it.</summary>
public sealed record BanCaPopped(long BulletId, long BossFishId, short Room, BanCaPopCause Cause, long Bet, long Amount, long Reseed)
{
    /// <summary>The frog gun the frog's pop granted, as granted — or null: the dragon's pop, or the session held a live gun.</summary>
    public BanCaCannon? Cannon { get; init; }

    /// <summary>The jackpot it popped: a god's own, or its room's one.</summary>
    public BanCaPot Pot => BanCaGame.PotOf(Cause);
}

/// <summary>
/// A session's frog gun (docs/THIET-KE-BAN-CA.md §10.1): its free bullets at its bet until its expiry. Ended: all fired, past its
/// time, or its session closed.
/// </summary>
public sealed record BanCaCannon(long Id, long Bet, int Bullets, int Fired, bool Live, DateTimeOffset ExpiresAt)
{
    /// <summary>The free bullets it has left to fire (none once ended).</summary>
    public int Left => Live ? Bullets - Fired : 0;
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

    /// <summary>The frog gun's free bullets the batch fires, in the order the client fired them: charged nothing.</summary>
    public IReadOnlyList<long> CannonShots { get; init; } = [];

    /// <summary>
    /// The batch's desk is in a room of the gods (Hải Thần's room 4, Games.BanCa.WorldPlan.Boss: the portal lead's D1 of 2026-12-15): its two
    /// jackpots are locked with the escrow and the house for every batch that moves money, as each of its bullets feeds both. The desk's,
    /// not the batch's: not in <see cref="Intent"/>; the store refuses a batch that says otherwise than its desk's room.
    /// </summary>
    public bool Gods { get; init; }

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
            if (hit.Lucky != LuckyFish.None)
            {
                // Only a lucky fish's times: every intent written before them stays byte for byte what it was.
                text.Append(CultureInfo.InvariantCulture, $"x{hit.Lucky}");
            }

            foreach (var victim in hit.Along)
            {
                text.Append(CultureInfo.InvariantCulture, $"+{victim.FishId}/{victim.Kind}/{victim.Multiplier}");
            }

            if (hit.GrantsLaser > 0)
            {
                text.Append(CultureInfo.InvariantCulture, $"L{hit.GrantsLaser}");
            }

            if (hit.Award is { } award)
            {
                text.Append(CultureInfo.InvariantCulture, $"A{(short)award.Kind}/{award.Ordinal}/{award.ChanceBasisPoints}/{award.RtpBasisPoints}/{award.Multiplier}/{award.FromStage}");
            }

            if (hit.Pop is { } pop)
            {
                text.Append(CultureInfo.InvariantCulture, $"P{pop.Room}/{(short)pop.Cause}/{pop.FromStage}/{pop.OrderId}");
            }

            if (hit.Cannon)
            {
                text.Append(CultureInfo.InvariantCulture, $"C{hit.Boost}");
            }
        }

        if (CannonShots.Count > 0)
        {
            text.Append("|c");
            foreach (var shot in CannonShots)
            {
                text.Append(CultureInfo.InvariantCulture, $";{shot}");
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
                    if (victim.Lucky != LuckyFish.None)
                    {
                        text.Append(CultureInfo.InvariantCulture, $"x{victim.Lucky}");
                    }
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

    /// <summary>
    /// Whether writing it may move money: a fire, a catch, a refund, an award, a pop or a laser's beam. Only misses: nothing to
    /// move — but a miss in room 3 or 4 puts its bullet's share into the room's jackpot, which the store finds out.
    /// </summary>
    public bool MayMoveMoney => Shots.Count > 0 || Refunds.Count > 0 || Hits.Any(hit => hit.Multiplier > 0 || hit.Award is not null || hit.Pop is not null)
        || Lasers.Any(laser => laser.Beam.Count > 0);

    /// <summary>Whether the batch pops a jackpot: it is written with the jackpot locked, to pay what it holds.</summary>
    public bool Pops => Hits.Any(hit => hit.Pop is not null);
}

/// <summary>A catch a batch paid.</summary>
public sealed record BanCaCatch(long BulletId, long FishId, int FishKind, long Bet, int Multiplier, long Won)
{
    /// <summary>A free bullet of the frog gun caught it: <see cref="Won"/> is the gun's bet × multiplier × <see cref="Boost"/>.</summary>
    public bool Cannon { get; init; }

    /// <summary>The gun's multiplier on a free bullet's catch; 1 otherwise.</summary>
    public int Boost { get; init; } = 1;
}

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

    /// <summary>The awards its hits on the bosses won (<see cref="Won"/> counts them).</summary>
    public IReadOnlyList<BanCaAwarded> Awards { get; init; } = [];

    /// <summary>The jackpots it popped (<see cref="Won"/> counts what they paid).</summary>
    public IReadOnlyList<BanCaPopped> Pops { get; init; } = [];

    /// <summary>
    /// What its resolved bullets put into the room's jackpot (rooms 3 and 4: 1% of each, rounded down) — in a room of the gods what they owe
    /// each of its two jackpots, of which each takes as much as it has room for below where it is full (<see cref="BanCaPotRow.FullAt"/>).
    /// </summary>
    public long Contribution { get; init; }

    /// <summary>The room of its session's desk: whose jackpot its contribution and its pops are.</summary>
    public short Room { get; init; }

    /// <summary>The game id of its session's desk (its version): the room's jackpot is that version's.</summary>
    public short GameId { get; init; }

    /// <summary>The frog gun's free bullets it fired (charged nothing). Their catches are in <see cref="Caught"/>, their misses in <see cref="Missed"/>.</summary>
    public IReadOnlyList<long> CannonFired { get; init; } = [];

    /// <summary>Free bullets it could not fire: no live gun, none left, or a bullet id the session had used.</summary>
    public IReadOnlyList<long> CannonRefused { get; init; } = [];

    /// <summary>The session's frog gun after the batch — when the batch fired it, hit with it or was granted it — or null.</summary>
    public BanCaCannon? Cannon { get; init; }
}

/// <summary>Why a batch was not written: nothing was, and the seat reads the session again.</summary>
public enum BanCaWriteFailure
{
    None,

    /// <summary>The session is not at the batch before this one any more: another writer moved it.</summary>
    Stale,

    /// <summary>The session is closed.</summary>
    Closed,

    /// <summary>
    /// The session's login is not live any more (a lock, a forced logout, a sign-in elsewhere; V541 — docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §3.5):
    /// nothing of the batch written, and the session's close pays its escrow back as any close does.
    /// </summary>
    LoginEnded,
}

public sealed record BanCaWrite(BanCaWritten? Written, BanCaWriteFailure Failure);

/// <summary>A top-up: what came from the main account (0: nothing to bring), and the escrow after it.</summary>
public sealed record BanCaTopUp(long Amount, long Escrow);

/// <summary>A close: the bullets it refunded and what went back to the main account.</summary>
public sealed record BanCaClosed(long SessionId, long CashedOut, IReadOnlyList<BanCaRefund> Refunded, bool ClosedBefore);
