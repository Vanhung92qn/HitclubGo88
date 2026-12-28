using Npgsql;
using Platform.Core.Time;
using Platform.Infrastructure.Games.Crowd;

namespace Platform.Infrastructure.Games.TrenDuoi;

/// <summary>Trên Dưới's virtual jackpot history (<see cref="CrowdPops"/>; the owner, 2026-12-26; docs/THIET-KE-TREN-DUOI.md): its five jackpots, one a stake.</summary>
public sealed class TrenDuoiVirtualPops(NpgsqlDataSource dataSource, TimeProvider time, BusinessCalendar calendar)
    : CrowdPops(
        dataSource, time, calendar, TrenDuoiOptions.GameId, PopsPerDay, "SELECT j.stake, j.seed FROM game.trenduoi_jackpot AS j ORDER BY j.stake")
{
    /// <summary>Pops a day on average, the cheapest stake first: one every 1.5, 3, 5, 8 and 15 days.</summary>
    public static readonly IReadOnlyList<double> PopsPerDay = [1 / 1.5, 1 / 3.0, 1 / 5.0, 1 / 8.0, 1 / 15.0];
}
