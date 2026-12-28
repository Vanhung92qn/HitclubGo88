using Games.RussianRoulette;
using Platform.Core.Identity;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.RussianRoulette;
using Platform.Protocol.RussianRoulette;

namespace Platform.GameHost.Games.RussianRoulette;

/// <summary>
/// The ONE place the table's crowd is read (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §6.3): every number "of the table" — <c>bs[].v</c> and
/// <c>bs[].bc</c> of 8000 and 8007, <c>tTU</c> — and the players 8016 lists. <see cref="RussianRouletteRealTableFigures"/> reads the real
/// players; with the virtual table on, <see cref="RussianRouletteVirtualTableFigures"/> wraps it and adds the crowd shown beside them — here,
/// and nowhere else, without touching the money. A player's OWN stakes (8002 <c>b</c>, <c>p.b</c>) never come through it: they are read from
/// the database for that player — what is shown of a crowd is never a real player's bet.
/// </summary>
internal interface IRussianRouletteTableFigures
{
    /// <summary>The stakes and the bettors on each of the eight gates of round <paramref name="roundId"/>, and the players who bet in it.</summary>
    Task<RussianRouletteTable> ReadTableAsync(long roundId, CancellationToken cancellationToken);

    /// <summary>
    /// Everyone at the table, the richest first: <paramref name="watching"/> — the players whose zones watch the game here, by id, with their
    /// display names and the avatars they picked — and whoever else the table shows.
    /// </summary>
    Task<IReadOnlyList<RussianRoulettePlayer>> ReadPlayersAsync(
        IReadOnlyDictionary<long, (string Name, short? Avatar)> watching, CancellationToken cancellationToken);

    /// <summary>One zone's own player, as a table's <c>p</c> carries it (<c>uid</c>, <c>dn</c>, <c>a</c>, <c>m</c>; contract §6.1).</summary>
    Task<RussianRoulettePlayer> ReadPlayerAsync(long playerId, string displayName, short? avatarId, CancellationToken cancellationToken);

    /// <summary>How many the table says are at it (<c>tTU</c>), with <paramref name="here"/> zones watching on this host.</summary>
    int Watching(int here);
}

/// <summary>The table as the database and this host's zones have it: real players only (contract §6.3: no crowd shown now).</summary>
internal sealed class RussianRouletteRealTableFigures(IRussianRouletteRoundStore store, BalanceReader balances) : IRussianRouletteTableFigures
{
    public Task<RussianRouletteTable> ReadTableAsync(long roundId, CancellationToken cancellationToken) => store.ReadTableAsync(roundId, cancellationToken);

    public async Task<RussianRoulettePlayer> ReadPlayerAsync(
        long playerId, string displayName, short? avatarId, CancellationToken cancellationToken)
    {
        var gold = await balances.AskAsync(playerId, cancellationToken);
        return new RussianRoulettePlayer(playerId, displayName, gold.Gold, AvatarNames.IdFor(playerId, avatarId));
    }

    public async Task<IReadOnlyList<RussianRoulettePlayer>> ReadPlayersAsync(
        IReadOnlyDictionary<long, (string Name, short? Avatar)> watching, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watching);
        long[] ids = [.. watching.Keys];
        var golds = await Task.WhenAll(ids.Select(playerId => balances.AskAsync(playerId, cancellationToken)));
        return [.. ids
            .Select((playerId, i) => new RussianRoulettePlayer(
                playerId, watching[playerId].Name, golds[i].Gold, AvatarNames.IdFor(playerId, watching[playerId].Avatar)))
            .OrderByDescending(player => player.Gold).ThenBy(player => player.PlayerId)];
    }

    public int Watching(int here) => here;
}

/// <summary>
/// The eight gates as the wire carries them (<c>bs</c>), built in <see cref="Entries.All"/>'s order — the order
/// <see cref="RussianRouletteWire.Eids"/> spells. The one place the host joins what a player holds to what the table holds.
/// </summary>
internal static class RussianRouletteGates
{
    /// <summary>A bet's answer (8002): one player's stakes, the table's and its bettors, all read in one statement.</summary>
    public static IReadOnlyList<RussianRouletteGateStake> Of(RussianRouletteHolding holding)
    {
        ArgumentNullException.ThrowIfNull(holding);
        var gates = new RussianRouletteGateStake[Entries.All.Count];
        for (var at = 0; at < gates.Length; at++)
        {
            gates[at] = new RussianRouletteGateStake(holding.Bettors[at], holding.Own[at], holding.Table[at]);
        }

        return gates;
    }

    /// <summary>A table (8000, 8007): what the table holds, with <paramref name="own"/> the zone's player's stakes — empty for 8007.</summary>
    public static IReadOnlyList<RussianRouletteGateStake> Of(RussianRouletteTable table, IReadOnlyList<long>? own = null)
    {
        ArgumentNullException.ThrowIfNull(table);
        var gates = new RussianRouletteGateStake[Entries.All.Count];
        for (var at = 0; at < gates.Length; at++)
        {
            gates[at] = new RussianRouletteGateStake(table.PlayersOn[at], own is null ? 0 : own[at], table.Stakes[at]);
        }

        return gates;
    }
}
