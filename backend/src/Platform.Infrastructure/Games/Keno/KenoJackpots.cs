using System.Globalization;
using Games.Keno;

namespace Platform.Infrastructure.Games.Keno;

/// <summary>
/// A ticket the virtual table showed bought by a round's close (docs/THIET-KE-KENO.md §4.14): under the name of the guest shown buying it — a crowd
/// name, kind 3, no wallet —, its numbers, its price. Display only: never written, settled or paid; a pop of its tier is shared to the name on the
/// jackpot's history and frames alone.
/// </summary>
/// <param name="Index">Its order among the round's tickets the table showed, from 1: of a name's several, the first is the one the history shows.</param>
public sealed record KenoShownTicket(long PlayerId, string DisplayName, int Index, IReadOnlyList<int> Numbers, long Amount);

/// <summary>
/// What a round's close takes from the game's virtual table for its jackpots (<see cref="KenoRoundStore.CloseAsync(KenoLease, long, KenoJackpotClose?, CancellationToken)"/>):
/// the tickets of six and of eight numbers the table showed bought, each under a name. They add to their tier's pool beside the players' tickets, and
/// a pop is laid on one of them when no player holds a ticket of the tier.
/// </summary>
public sealed record KenoJackpotClose(IReadOnlyList<KenoShownTicket> Tickets)
{
    /// <summary>A round the virtual table showed nothing of (off, or not begun on this host): the players' tickets alone.</summary>
    public static readonly KenoJackpotClose Nothing = new([]);
}

/// <summary>
/// Keno's two jackpots in the shared core (docs/THIET-KE-KENO.md §4.15, the owner's choice I-1; V243): one pool a tier, under the id 10 × the game +
/// the tier — 4156 JP6, 4158 JP8 for gid 415. 🔴 A pool id is not a game id: the game's switch, rounds and admin name the game. One pop a round over
/// both tiers. The reasons an operator is told when a close does not pop an ask, beside the core's (<see cref="Jackpot.JackpotStore.Reasons"/>).
/// </summary>
public static class KenoJackpots
{
    /// <summary>The tiers, JP6 first.</summary>
    public static readonly IReadOnlyList<JackpotTier> Tiers = [JackpotTier.Six, JackpotTier.Eight];

    /// <summary>The pool of <paramref name="tier"/> of game <paramref name="gameId"/> in game.jackpot_pool: 10 × the game + the tier.</summary>
    public static short PoolOf(short gameId, JackpotTier tier)
    {
        var pool = gameId * 10 + (int)tier;
        return pool is > 0 and <= short.MaxValue
            ? (short)pool
            : throw new ArgumentOutOfRangeException(nameof(gameId), gameId, "A Keno game's jackpot pools are numbered 10 × its id + the tier, within a smallint.");
    }

    /// <summary>The pools of game <paramref name="gameId"/>, JP6 first.</summary>
    public static IReadOnlyList<short> PoolsOf(short gameId) => [.. Tiers.Select(tier => PoolOf(gameId, tier))];

    /// <summary>The tier of pool <paramref name="poolId"/> of game <paramref name="gameId"/>; null when it is not one of the game's.</summary>
    public static JackpotTier? TierOf(short gameId, short poolId) =>
        Tiers.Where(tier => PoolOf(gameId, tier) == poolId).Select(tier => (JackpotTier?)tier).FirstOrDefault();

    /// <summary>The tier a ticket of <paramref name="numbers"/> numbers pops when they are all drawn; null for any other size.</summary>
    public static JackpotTier? TierOfSize(int numbers) => TicketPaytable.JackpotOf(numbers, numbers);

    public static class Reasons
    {
        /// <summary>No ticket of the tier in the round, the players' or the virtual table's.</summary>
        public static string NoTicket(long gn, JackpotTier tier) =>
            $"Ván #{Number(gn)} không có vé {Number((int)tier)} số nào — lệnh nổ JP{Number((int)tier)} bị huỷ.";

        /// <summary>Every ticket of the tier held a player's ticket of the other tier inside it: no draw could pop the one and spare the other.</summary>
        public static string CannotLay(long gn, JackpotTier tier) =>
            $"Ván #{Number(gn)}: không có bộ bi nào làm trúng trọn một vé {Number((int)tier)} số mà không trúng trọn vé {Number(14 - (int)tier)} số của người chơi — lệnh nổ JP{Number((int)tier)} bị huỷ.";

        /// <summary>The other tier popped the round: one pop a round.</summary>
        public static string OnePopARound(long gn, JackpotTier tier, JackpotTier popped) =>
            $"Ván #{Number(gn)} đã nổ JP{Number((int)popped)} — mỗi ván nổ một hũ, lệnh nổ JP{Number((int)tier)} bị huỷ.";
    }

    private static string Number(long value) => value.ToString(CultureInfo.InvariantCulture);
}
