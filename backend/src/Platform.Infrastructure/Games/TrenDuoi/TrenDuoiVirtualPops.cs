using Games.Slots;
using Npgsql;
using Platform.Core.Time;
using Platform.Infrastructure.Games.Crowd;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.TrenDuoi;

/// <summary>
/// Trên Dưới's virtual jackpot history (the owner, 2026-12-26; docs/THIET-KE-TREN-DUOI.md): each of its five jackpots pops now and then for its
/// seed and what it would have grown, a crowd name taking it — the slots' virtual pops (<see cref="SlotVirtualBoard"/>), without symbols. The
/// same on every host and every ask; worked out once a business day.
/// </summary>
/// <remarks>
/// 🔴 Display only: the invented pops appear in the jackpot history and, by their winners, on the day's ranking, and nowhere else: no row, no
/// money, no jackpot moved. A real session always keeps its own line.
/// </remarks>
public sealed class TrenDuoiVirtualPops(NpgsqlDataSource dataSource, TimeProvider time, BusinessCalendar calendar)
{
    /// <summary>Pops a day on average, the cheapest stake first: one every 1.5, 3, 5, 8 and 15 days.</summary>
    public static readonly IReadOnlyList<double> PopsPerDay = [1 / 1.5, 1 / 3.0, 1 / 5.0, 1 / 8.0, 1 / 15.0];

    private static readonly TimeSpan Statement = TimeSpan.FromSeconds(5);

    private volatile Built? _built;

    /// <summary>Every virtual pop through today told of <paramref name="crowd"/>'s names, in time order, today's to come included; none without names.</summary>
    public async Task<IReadOnlyList<VirtualWin>> PopsAsync(IReadOnlyList<CrowdName> crowd, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(crowd);
        if (crowd.Count == 0)
        {
            return [];
        }

        var day = calendar.BusinessDayOf(time.GetUtcNow());
        if (_built is { } kept && kept.Day == day && ReferenceEquals(kept.Crowd, crowd))
        {
            return kept.Pops;
        }

        VirtualName[] names = [.. crowd.Select(name => new VirtualName(name.PlayerId, name.DisplayName, name.CreatedAt))];
        var pools = await ReadPoolsAsync(cancellationToken).ConfigureAwait(false);
        VirtualWin[] pops = [.. pools
            .SelectMany(pool => SlotVirtualBoard.Pops(TrenDuoiOptions.GameId, PopsPerDay, pool, names, day, calendar.StartOf))
            .OrderBy(pop => pop.At)];
        _built = new Built(day, crowd, pops);
        return pops;
    }

    private async Task<IReadOnlyList<VirtualPool>> ReadPoolsAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand("SELECT j.stake, j.seed FROM game.trenduoi_jackpot AS j ORDER BY j.stake", Statement);
        var pools = new List<VirtualPool>(PopsPerDay.Count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            pools.Add(new VirtualPool(reader.GetInt64(0), reader.GetInt64(1), pools.Count));
        }

        return pools;
    }

    private sealed record Built(DateOnly Day, IReadOnlyList<CrowdName> Crowd, IReadOnlyList<VirtualWin> Pops);
}
