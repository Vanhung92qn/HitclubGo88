using Platform.Core.Identity;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.TamHoa;
using Platform.Protocol.TamHoa;

namespace Platform.GameHost.Games.TamHoa;

/// <summary>
/// The ONE place the table's crowd is read (docs/cong/go88/HOP-DONG-TAM-HOA.md §6.3; the lead, question 9): every number "of the table" —
/// <c>tbU</c>/<c>tbM</c> of 11007, <c>rs.b[].v</c>/<c>pc</c> of 11006, <c>rs.pc</c>/<c>bm</c> of an 11000 in its result phase — and the
/// players 11016 lists. The real players' are <see cref="TamHoaRealTableFigures"/>'s; the crowd shown beside them comes here
/// (<see cref="TamHoaVirtualTableFigures"/>, §8.5), and nowhere else, without touching the money. A player's OWN stakes (11002, <c>p.b</c>)
/// never come through it: they are read from the database for that player — what is shown of a crowd is never a real player's bet.
/// </summary>
internal interface ITamHoaTableFigures
{
    /// <summary>The stakes and the players on each gate of round <paramref name="roundId"/>, and the players who bet in it.</summary>
    Task<TamHoaTable> ReadTableAsync(long roundId, CancellationToken cancellationToken);

    /// <summary>
    /// Everyone at the table, the richest first: <paramref name="watching"/> — the players whose zones watch the game here, by id, with their
    /// display names and the avatars they picked — and whoever else the table shows.
    /// </summary>
    Task<IReadOnlyList<TamHoaPlayer>> ReadPlayersAsync(
        IReadOnlyDictionary<long, (string Name, short? Avatar)> watching, CancellationToken cancellationToken);
}

/// <summary>The table as the database and this host's zones have it: real players only (contract §6.3).</summary>
internal sealed class TamHoaRealTableFigures(ITamHoaRoundStore store, BalanceReader balances) : ITamHoaTableFigures
{
    public Task<TamHoaTable> ReadTableAsync(long roundId, CancellationToken cancellationToken) => store.ReadTableAsync(roundId, cancellationToken);

    public async Task<IReadOnlyList<TamHoaPlayer>> ReadPlayersAsync(
        IReadOnlyDictionary<long, (string Name, short? Avatar)> watching, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watching);
        long[] ids = [.. watching.Keys];
        var golds = await Task.WhenAll(ids.Select(playerId => balances.AskAsync(playerId, cancellationToken)));
        return [.. ids.Select((playerId, i) => (Player: new TamHoaPlayer(watching[playerId].Name, golds[i].Gold, AvatarNames.IdFor(playerId, watching[playerId].Avatar)), playerId))
            .OrderByDescending(entry => entry.Player.Gold).ThenBy(entry => entry.playerId).Select(entry => entry.Player)];
    }
}
