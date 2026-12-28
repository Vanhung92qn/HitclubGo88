using System.Globalization;
using Games.Plinko;
using Games.Slots;
using Npgsql;
using Platform.Core.Time;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.Infrastructure.Games.Plinko;

/// <summary>
/// Plinko's virtual jackpot history (<see cref="CrowdPops"/>; the owner, 2026-12-29; docs/cong/go88/HOP-DONG-PLINKO.md §13): its five
/// jackpots, one a bet level, as often as Trên Dưới's five.
/// </summary>
public sealed class PlinkoVirtualPops(NpgsqlDataSource dataSource, TimeProvider time, BusinessCalendar calendar)
    : CrowdPops(
        dataSource,
        time,
        calendar,
        PlinkoGame.GameId,
        PopsPerDay,
        string.Create(CultureInfo.InvariantCulture, $"SELECT p.stake, p.seed FROM game.plinko_pool AS p WHERE p.game_id = {PlinkoGame.GameId} ORDER BY p.stake"))
{
    /// <summary>Pops a day on average, the cheapest bet level first: one every 1.5, 3, 5, 8 and 15 days.</summary>
    public static readonly IReadOnlyList<double> PopsPerDay = [1 / 1.5, 1 / 3.0, 1 / 5.0, 1 / 8.0, 1 / 15.0];

    /// <summary>
    /// What the spin that took <paramref name="pop"/> would have staked, for the board's "Tổng cược": 0 for one in ten — the mini game a won
    /// "Thử Vận May" opened —, its bet level on each of 10, 30 or 60 balls for the rest. The pop's own number decides, so every ask says the same.
    /// </summary>
    public static long TotalBetOf(VirtualWin pop)
    {
        ArgumentNullException.ThrowIfNull(pop);
        return pop.SessionId % 10 == 0 ? 0 : PlinkoGame.TotalBet(pop.Stake, PlinkoGame.BallCounts[(int)(pop.SessionId % PlinkoGame.BallCounts.Count)]);
    }
}
