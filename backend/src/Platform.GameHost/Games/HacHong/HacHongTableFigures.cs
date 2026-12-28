using Platform.Core.Identity;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.HacHong;
using Platform.Protocol.HacHong;

namespace Platform.GameHost.Games.HacHong;

/// <summary>
/// The ONE place Hắc Hồng's table crowd is read (docs/cong/go88/HOP-DONG-HAC-HONG.md §6.3): every number "of the table" — the entries'
/// <c>bs[].v</c> of 5000 and 5007, the seats <c>tPs</c> and their chips <c>ps</c>, how many are at the table (<c>tTU</c>) — and the players
/// 5016 lists. <see cref="HacHongRealTableFigures"/> reads the real players; with the virtual table on,
/// <see cref="HacHongVirtualTableFigures"/> wraps it and adds the crowd shown beside them — here, and nowhere else, without touching the
/// money. A player's OWN stakes (the <c>b</c> of 5000 and 5002) never come through it: they are read
/// from the database for that player — what is shown of a crowd is never a real player's bet.
/// </summary>
internal interface IHacHongTableFigures
{
    /// <summary>The stakes and the players on each entry of round <paramref name="roundId"/>, and the players who bet in it.</summary>
    Task<HacHongTable> ReadTableAsync(long roundId, CancellationToken cancellationToken);

    /// <summary>
    /// Everyone at the table, the richest first: <paramref name="watching"/> — the players whose zones watch the game here, by id, with
    /// their display names and the avatars they picked — and whoever else the table shows (5016, §6.6).
    /// </summary>
    Task<IReadOnlyList<HacHongPlayer>> ReadPlayersAsync(IReadOnlyDictionary<long, (string Name, short? Avatar)> watching, CancellationToken cancellationToken);

    /// <summary>
    /// The seats of the felt (<c>tPs</c>, <c>ps</c>): at most <see cref="HacHongSeats.Chairs"/> of those at the table, the richest, with
    /// what each holds in round <paramref name="roundId"/> (0 everywhere between rounds, where <paramref name="roundId"/> is null).
    /// </summary>
    Task<IReadOnlyList<HacHongSeat>> ReadSeatsAsync(
        long? roundId, IReadOnlyDictionary<long, (string Name, short? Avatar)> watching, CancellationToken cancellationToken);

    /// <summary>How many the table says are at it (<c>tTU</c>), with <paramref name="here"/> zones watching on this host.</summary>
    int Watching(int here);
}

/// <summary>The chairs the client's felt has: six (HacHong.fire, GJR:20 lsChairPos; contract §6.3).</summary>
internal static class HacHongSeats
{
    public const int Chairs = 6;
}

/// <summary>The table as the database and this host's zones have it: real players only (contract §6.3: no crowd shown now).</summary>
internal sealed class HacHongRealTableFigures(IHacHongRoundStore store, BalanceReader balances) : IHacHongTableFigures
{
    public Task<HacHongTable> ReadTableAsync(long roundId, CancellationToken cancellationToken) => store.ReadTableAsync(roundId, cancellationToken);

    public async Task<IReadOnlyList<HacHongPlayer>> ReadPlayersAsync(
        IReadOnlyDictionary<long, (string Name, short? Avatar)> watching, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watching);
        var golds = await GoldOfAsync(watching, cancellationToken);
        return [.. golds.OrderByDescending(entry => entry.Gold).ThenBy(entry => entry.PlayerId)
            .Select(entry => new HacHongPlayer(
                watching[entry.PlayerId].Name, entry.Gold, AvatarNames.IdFor(entry.PlayerId, watching[entry.PlayerId].Avatar)))];
    }

    public async Task<IReadOnlyList<HacHongSeat>> ReadSeatsAsync(
        long? roundId, IReadOnlyDictionary<long, (string Name, short? Avatar)> watching, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watching);
        if (watching.Count == 0)
        {
            return [];
        }

        var golds = await GoldOfAsync(watching, cancellationToken);

        // The client sorts the seats by gold and keeps the last six (GJR:47-65): the six richest go out, and nothing more.
        var seated = golds.OrderByDescending(entry => entry.Gold).ThenBy(entry => entry.PlayerId).Take(HacHongSeats.Chairs).ToArray();
        var holdings = roundId is { } round
            ? await store.ReadHoldingsAsync(round, [.. seated.Select(entry => entry.PlayerId)], cancellationToken)
            : new Dictionary<long, IReadOnlyList<long>>();
        return [.. seated.Select(entry => new HacHongSeat(
            entry.PlayerId,
            watching[entry.PlayerId].Name,
            entry.Gold,
            AvatarNames.IdFor(entry.PlayerId, watching[entry.PlayerId].Avatar),
            holdings.TryGetValue(entry.PlayerId, out var own) ? own : NoStakes))];
    }

    public int Watching(int here) => here;

    private static readonly long[] NoStakes = new long[HacHongWire.Entries];

    private async Task<(long PlayerId, long Gold)[]> GoldOfAsync(
        IReadOnlyDictionary<long, (string Name, short? Avatar)> watching, CancellationToken cancellationToken)
    {
        long[] ids = [.. watching.Keys];
        var golds = await Task.WhenAll(ids.Select(playerId => balances.AskAsync(playerId, cancellationToken)));
        return [.. ids.Select((playerId, i) => (playerId, golds[i].Gold))];
    }
}
