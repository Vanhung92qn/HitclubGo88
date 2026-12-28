using Platform.Infrastructure.Games.TamHoa;
using Platform.Protocol.TamHoa;

namespace Platform.GameHost.Games.TamHoa;

/// <summary>
/// The table's figures with its virtual table's guests shown beside the real players (docs/cong/go88/HOP-DONG-TAM-HOA.md §8.5): the ONE place a
/// crowd enters Tam Hoa's numbers, as <see cref="ITamHoaTableFigures"/> promises. It wraps the real figures and adds what
/// <see cref="TamHoaVirtualTable"/> shows — the gates' stakes and players (11006 <c>rs.b[]</c>), the table's (11007 <c>tbU</c>/<c>tbM</c>, 11000
/// <c>rs.pc</c>/<c>bm</c>) — and the players 11016 lists. No money moves: a guest has no wallet, no bet and no ledger entry, and a player's OWN
/// stakes never come through here. Hắc Hồng's, copied.
/// <para>It takes the round and the database's clock from <see cref="TamHoaRoundView"/>, the same reading the narrator follows, rather than
/// through the interface: the figures of a round the view has moved past are the real ones alone.</para>
/// </summary>
internal sealed class TamHoaVirtualTableFigures(TamHoaRealTableFigures real, TamHoaVirtualTable table, TamHoaRoundView view) : ITamHoaTableFigures
{
    public async Task<TamHoaTable> ReadTableAsync(long roundId, CancellationToken cancellationToken)
    {
        var played = await real.ReadTableAsync(roundId, cancellationToken).ConfigureAwait(false);
        if (view.Current is not { } round || round.Id != roundId || view.DatabaseNow is not { } now)
        {
            return played;
        }

        var shown = table.ShownAt(round, now);
        var (onGate, betting) = table.BettorsAt(round, now);
        return new TamHoaTable(
            [.. played.Stakes.Zip(shown, (bet, guest) => checked(bet + guest))],
            [.. played.PlayersOn.Zip(onGate, (players, guests) => players + guests)],
            played.Players + betting);
    }

    public async Task<IReadOnlyList<TamHoaPlayer>> ReadPlayersAsync(
        IReadOnlyDictionary<long, (string Name, short? Avatar)> watching, CancellationToken cancellationToken)
    {
        var players = await real.ReadPlayersAsync(watching, cancellationToken).ConfigureAwait(false);
        var guests = view.DatabaseNow is { } now ? table.PlayersAt(view.Current, now) : [];
        return guests.Count == 0 ? players : [.. players.Concat(guests).OrderByDescending(player => player.Gold)];
    }
}
