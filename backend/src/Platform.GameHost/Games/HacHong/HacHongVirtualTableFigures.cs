using Games.HacHong;
using Platform.Infrastructure.Games.HacHong;
using Platform.Protocol.HacHong;

namespace Platform.GameHost.Games.HacHong;

/// <summary>
/// The table's figures with its virtual table's guests shown beside the real players (docs/cong/go88/HOP-DONG-HAC-HONG.md §8.5): the ONE place
/// a crowd enters Hắc Hồng's numbers, as <see cref="IHacHongTableFigures"/> promises. It wraps the real figures and adds what
/// <see cref="HacHongVirtualTable"/> shows — the entries' totals (<c>bs[].v</c>), the felt's seats (<c>tPs</c>, <c>ps</c>), how many are at the
/// table (<c>tTU</c>) and the players 5016 lists. No money moves: a guest has no wallet, no bet and no ledger entry, and a player's OWN stakes
/// (<c>b</c>) never come through here.
/// <para>It takes the round and the database's clock from <see cref="HacHongRoundView"/>, the same reading the narrator follows, rather than
/// through the interface: the figures of a round the view has moved past are the real ones alone (<see cref="DrawnFor"/>).</para>
/// </summary>
internal sealed class HacHongVirtualTableFigures(HacHongRealTableFigures real, HacHongVirtualTable table, HacHongRoundView view)
    : IHacHongTableFigures
{
    public async Task<HacHongTable> ReadTableAsync(long roundId, CancellationToken cancellationToken)
    {
        var played = await real.ReadTableAsync(roundId, cancellationToken).ConfigureAwait(false);
        if (DrawnFor(roundId) is not ({ } round, { } now))
        {
            return played;
        }

        var shown = table.ShownAt(round, now);
        var (onEntry, betting) = table.BettorsAt(round, now);
        return new HacHongTable(
            [.. played.Stakes.Zip(shown, (bet, guest) => checked(bet + guest))],
            [.. played.PlayersOn.Select((players, entry) => players + onEntry[entry])],
            played.Players + betting);
    }

    public async Task<IReadOnlyList<HacHongPlayer>> ReadPlayersAsync(
        IReadOnlyDictionary<long, (string Name, short? Avatar)> watching, CancellationToken cancellationToken)
    {
        var players = await real.ReadPlayersAsync(watching, cancellationToken).ConfigureAwait(false);
        var guests = GuestPlayers();
        return guests.Count == 0 ? players : [.. players.Concat(guests.Select(guest => guest.Player)).OrderByDescending(player => player.Gold)];
    }

    /// <summary>
    /// The six richest of the table — the players watching here and the guests together, as the client would sort them (GJR:47-65) —, each with
    /// what it holds in the round: the real seats' stakes from the database, a guest's from the plan that drew it.
    /// </summary>
    public async Task<IReadOnlyList<HacHongSeat>> ReadSeatsAsync(
        long? roundId, IReadOnlyDictionary<long, (string Name, short? Avatar)> watching, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watching);
        var seats = await real.ReadSeatsAsync(roundId, watching, cancellationToken).ConfigureAwait(false);
        var guests = GuestPlayers();
        if (guests.Count == 0)
        {
            return seats;
        }

        var (round, now) = DrawnFor(roundId);
        var all = seats.Concat(guests.Select(guest => new HacHongSeat(
            guest.PlayerId,
            guest.Player.DisplayName,
            guest.Player.Gold,
            guest.Player.AvatarId,
            round is null || now is null ? NoStakes : table.HoldingOf(guest.PlayerId, round, now.Value))));

        // The real figures already kept the richest of the watchers; the guests join them and the six richest of both go out.
        return [.. all.OrderByDescending(seat => seat.Gold).ThenBy(seat => seat.PlayerId).Take(HacHongSeats.Chairs)];
    }

    public int Watching(int here) => here + GuestCount();

    private static readonly long[] NoStakes = new long[HacHongWire.Entries];

    /// <summary>The guests at the table now, as the players' list shows them; none while the table is off or the view has read nothing.</summary>
    private IReadOnlyList<(long PlayerId, HacHongPlayer Player)> GuestPlayers() =>
        view.DatabaseNow is { } now ? table.PlayersAt(view.Current, now) : [];

    private int GuestCount() => view.DatabaseNow is { } now ? table.GuestsAt(view.Current, now).Count : 0;

    /// <summary>
    /// The round the view has now and the clock it reckons, when they are the round asked about; (null, null) otherwise — a figure of a round the
    /// view has moved past carries no guests rather than another round's.
    /// </summary>
    private (HacHongRoundRecord? Round, DateTimeOffset? Now) DrawnFor(long? roundId) =>
        roundId is { } id && view.Current is { } round && round.Id == id && view.DatabaseNow is { } now ? (round, now) : (null, null);
}
