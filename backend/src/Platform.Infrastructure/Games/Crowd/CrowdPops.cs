using Games.Slots;
using Npgsql;
using Platform.Core.Time;
using Platform.Infrastructure.Persistence;

namespace Platform.Infrastructure.Games.Crowd;

/// <summary>
/// The virtual jackpot history of a game that is no slot (the owner, 2026-12-26: every game's history has its people): each of its pools —
/// one a stake — pops now and then for its seed and what it would have grown, a crowd name taking it: the slots' virtual pops
/// (<see cref="SlotVirtualBoard"/>), without symbols. The same on every host and every ask; worked out once a business day.
/// </summary>
/// <remarks>
/// 🔴 Display only: the invented pops appear in the game's jackpot history and, by their winners, on the day's ranking, and nowhere else: no
/// row, no money, no jackpot moved. A real pop always keeps its own line.
/// </remarks>
/// <param name="popsPerDay">Pops a day on average, the cheapest stake first.</param>
/// <param name="poolsSql">The game's pools: a stake and its seed a row, the cheapest first.</param>
public abstract class CrowdPops(
    NpgsqlDataSource dataSource, TimeProvider time, BusinessCalendar calendar, short gameId, IReadOnlyList<double> popsPerDay, string poolsSql)
{
    private static readonly TimeSpan Statement = TimeSpan.FromSeconds(5);

    private volatile Built? _built;

    /// <summary>The game: whose top being shown is what shows its virtual pops.</summary>
    public short GameId { get; } = gameId;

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
            .SelectMany(pool => SlotVirtualBoard.Pops(GameId, popsPerDay, pool, names, day, calendar.StartOf))
            .OrderBy(pop => pop.At)];
        _built = new Built(day, crowd, pops);
        return pops;
    }

    /// <summary>The virtual pops of business day <paramref name="day"/>, the ones still to come with them: its ranking races their names from the day's start.</summary>
    public async Task<IReadOnlyList<VirtualWin>> DayPopsAsync(IReadOnlyList<CrowdName> crowd, DateOnly day, CancellationToken cancellationToken)
    {
        var (from, until) = (calendar.StartOf(day), calendar.StartOf(day.AddDays(1)));
        return [.. (await PopsAsync(crowd, cancellationToken).ConfigureAwait(false)).Where(pop => pop.At >= from && pop.At < until)];
    }

    private async Task<IReadOnlyList<VirtualPool>> ReadPoolsAsync(CancellationToken cancellationToken)
    {
        await using var command = dataSource.CreateCommand(poolsSql, Statement);
        var pools = new List<VirtualPool>(popsPerDay.Count);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            pools.Add(new VirtualPool(reader.GetInt64(0), reader.GetInt64(1), pools.Count));
        }

        return pools;
    }

    private sealed record Built(DateOnly Day, IReadOnlyList<CrowdName> Crowd, IReadOnlyList<VirtualWin> Pops);
}
