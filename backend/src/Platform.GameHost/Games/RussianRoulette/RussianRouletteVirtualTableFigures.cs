using Games.RussianRoulette;
using Platform.Infrastructure.Games.RussianRoulette;
using Platform.Protocol.RussianRoulette;

namespace Platform.GameHost.Games.RussianRoulette;

/// <summary>
/// The table's figures with its virtual table's guests shown beside the real players (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §8.5): the ONE
/// place a crowd enters Russian Roulette's numbers, as <see cref="IRussianRouletteTableFigures"/> promises. It wraps the real figures and adds
/// what <see cref="RussianRouletteVirtualTable"/> shows — the gates' totals and their bettors (<c>bs[].v</c>, <c>bs[].bc</c>), how many are at
/// the table (<c>tTU</c>) and the players 8016 lists. No money moves: a guest has no wallet, no bet and no ledger entry, and a player's OWN
/// stakes (<c>b</c>) never come through here.
/// <para>It takes the round and the database's clock from <see cref="RussianRouletteRoundView"/>, the same reading the narrator follows, rather
/// than through the interface: the figures of a round the view has moved past are the real ones alone (<see cref="DrawnFor"/>).</para>
/// </summary>
internal sealed class RussianRouletteVirtualTableFigures(
    RussianRouletteRealTableFigures real, RussianRouletteVirtualTable table, RussianRouletteRoundView view)
    : IRussianRouletteTableFigures
{
    public async Task<RussianRouletteTable> ReadTableAsync(long roundId, CancellationToken cancellationToken)
    {
        var played = await real.ReadTableAsync(roundId, cancellationToken).ConfigureAwait(false);
        if (DrawnFor(roundId) is not ({ } round, { } now))
        {
            return played;
        }

        var shown = table.ShownAt(round, now);
        var (onGate, betting) = table.BettorsAt(round, now);
        return new RussianRouletteTable(
            [.. played.Stakes.Zip(shown, (bet, guest) => checked(bet + guest))],
            [.. played.PlayersOn.Select((players, at) => players + onGate[at])],
            played.Players + betting);
    }

    /// <summary>A zone's own player is always a real one: the guests never pass through here.</summary>
    public Task<RussianRoulettePlayer> ReadPlayerAsync(
        long playerId, string displayName, short? avatarId, CancellationToken cancellationToken) =>
        real.ReadPlayerAsync(playerId, displayName, avatarId, cancellationToken);

    public async Task<IReadOnlyList<RussianRoulettePlayer>> ReadPlayersAsync(
        IReadOnlyDictionary<long, (string Name, short? Avatar)> watching, CancellationToken cancellationToken)
    {
        var players = await real.ReadPlayersAsync(watching, cancellationToken).ConfigureAwait(false);
        var guests = GuestPlayers();
        return guests.Count == 0
            ? players
            : [.. players.Concat(guests).OrderByDescending(player => player.Gold).ThenBy(player => player.PlayerId)];
    }

    public int Watching(int here) => here + GuestCount();

    /// <summary>The guests at the table now, as the players' list shows them; none while the table is off or the view has read nothing.</summary>
    private IReadOnlyList<RussianRoulettePlayer> GuestPlayers() =>
        view.DatabaseNow is { } now ? table.PlayersAt(view.Current, now) : [];

    private int GuestCount() => view.DatabaseNow is { } now ? table.GuestsAt(view.Current, now).Count : 0;

    /// <summary>
    /// The round the view has now and the clock it reckons, when they are the round asked about; (null, null) otherwise — a figure of a round the
    /// view has moved past carries no guests rather than another round's.
    /// </summary>
    private (RussianRouletteRoundRecord? Round, DateTimeOffset? Now) DrawnFor(long? roundId) =>
        roundId is { } id && view.Current is { } round && round.Id == id && view.DatabaseNow is { } now ? (round, now) : (null, null);
}
