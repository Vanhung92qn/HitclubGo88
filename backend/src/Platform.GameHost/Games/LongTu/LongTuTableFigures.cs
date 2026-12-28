using System.Collections.Immutable;
using Games.LongTu;
using Platform.Core.Identity;
using Platform.GameHost.Realtime;
using Platform.Infrastructure.Games.LongTu;
using Platform.Protocol.LongTu;

namespace Platform.GameHost.Games.LongTu;

/// <summary>
/// The ONE place the table's crowd is read (docs/cong/go88/HOP-DONG-LONG-TU.md §6.3): every number "of the table" — <c>bs[].v</c> and
/// <c>ps</c> of 15007 and of a 15000, <c>tPs</c> and <c>tTU</c> — and the players 15016 lists. Today it reads the real players alone
/// (<see cref="LongTuRealTableFigures"/>); a crowd shown beside them comes here, and nowhere else, without touching the money.
/// <para>
/// 🔴 A player's OWN stakes (<c>bs[].b</c>, <c>p.b</c>) are the player's row in <see cref="LongTuBetting.Of"/>, which for a real player is
/// its bets as the database has them — what is shown of a crowd is never a real player's bet, and a crowd's row is never anyone's own.
/// </para>
/// </summary>
internal interface ILongTuTableFigures
{
    /// <summary>
    /// What is on the table in <paramref name="round"/> at <paramref name="now"/>, the database's clock: every player's stakes on the six
    /// cells, read together — and, with the virtual table on, what its guests are shown holding by then.
    /// </summary>
    Task<LongTuBetting> ReadBettingAsync(LongTuRoundRecord round, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Everyone at the table, the richest first: <paramref name="watching"/> — the players whose zones watch the game here, by id, with
    /// their display names and the avatars they picked — and whoever else the table shows in <paramref name="round"/> at
    /// <paramref name="now"/>.
    /// </summary>
    Task<IReadOnlyList<LongTuSeat>> ReadSeatsAsync(
        IReadOnlyDictionary<long, (string Name, short? Avatar)> watching, LongTuRoundRecord? round, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>How many the table shows beside the players watching here (<c>tTU</c>): none but with a crowd.</summary>
    int GuestsAt(LongTuRoundRecord? round, DateTimeOffset now);
}

/// <summary>
/// What a round's players hold on the six cells (turn 0 blue first, <see cref="CellIndex"/>), and the sums the table shows — derived from
/// the same read, so a cell's total and the stakes under it can never disagree.
/// </summary>
internal sealed class LongTuBetting
{
    public static readonly LongTuBetting Empty = new(ImmutableDictionary<long, IReadOnlyList<long>>.Empty);

    private static readonly long[] Nothing = new long[Cells.Count];

    private readonly IReadOnlyDictionary<long, IReadOnlyList<long>> _byPlayer;
    private IReadOnlyList<LongTuSeatBets>? _seatBets;

    public LongTuBetting(IReadOnlyDictionary<long, IReadOnlyList<long>> byPlayer)
    {
        ArgumentNullException.ThrowIfNull(byPlayer);
        _byPlayer = byPlayer;
        var stakes = new long[Cells.Count];
        var playersOn = new int[Cells.Count];
        foreach (var held in byPlayer.Values)
        {
            for (var cell = 0; cell < Cells.Count; cell++)
            {
                if (held[cell] > 0)
                {
                    stakes[cell] = checked(stakes[cell] + held[cell]);
                    playersOn[cell]++;
                }
            }
        }

        Table = new LongTuTable(stakes, playersOn, byPlayer.Count);
    }

    /// <summary>The stakes and the players on each cell, and how many bet at all.</summary>
    public LongTuTable Table { get; }

    /// <summary>What <paramref name="playerId"/> holds on each cell; six zeroes for a player who has not bet.</summary>
    public IReadOnlyList<long> Of(long playerId) => _byPlayer.TryGetValue(playerId, out var held) ? held : Nothing;

    /// <summary>Whoever holds anything in the round, in no order.</summary>
    public IEnumerable<long> Players => _byPlayer.Keys;

    /// <summary><c>ps</c>: each player's stakes by the cell's <c>eid</c>, its empty cells left out.</summary>
    public IReadOnlyList<LongTuSeatBets> SeatBets => _seatBets ??= BuildSeatBets();

    private List<LongTuSeatBets> BuildSeatBets()
    {
        var seats = new List<LongTuSeatBets>(_byPlayer.Count);
        foreach (var (playerId, held) in _byPlayer)
        {
            var bets = new List<LongTuCellStake>(Cells.Count);
            for (var cell = 0; cell < Cells.Count; cell++)
            {
                if (held[cell] > 0)
                {
                    var (turn, side) = CellIndex.At(cell);
                    bets.Add(new LongTuCellStake(Cells.EidOf(turn, side), held[cell]));
                }
            }

            if (bets.Count > 0)
            {
                seats.Add(new LongTuSeatBets(playerId, bets));
            }
        }

        return seats;
    }
}

/// <summary>The table as the database and this host's zones have it: the real players, whatever else is shown beside them.</summary>
internal sealed class LongTuRealTableFigures(ILongTuRoundStore store, BalanceReader balances) : ILongTuTableFigures
{
    public async Task<LongTuBetting> ReadBettingAsync(LongTuRoundRecord round, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(round);
        return new(await store.ReadHoldingsAsync(round.Id, cancellationToken));
    }

    public async Task<IReadOnlyList<LongTuSeat>> ReadSeatsAsync(
        IReadOnlyDictionary<long, (string Name, short? Avatar)> watching, LongTuRoundRecord? round, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watching);
        long[] ids = [.. watching.Keys];
        var golds = await Task.WhenAll(ids.Select(playerId => balances.AskAsync(playerId, cancellationToken)));
        return [.. ids
            .Select((playerId, i) => new LongTuSeat(
                playerId, watching[playerId].Name, golds[i].Gold, AvatarNames.IdFor(playerId, watching[playerId].Avatar)))
            .OrderByDescending(seat => seat.Gold).ThenBy(seat => seat.PlayerId)];
    }

    public int GuestsAt(LongTuRoundRecord? round, DateTimeOffset now) => 0;
}

/// <summary>
/// The table with its virtual table's guests beside the real players (<see cref="LongTuVirtualTable"/>, contract §8.4): their money on the
/// cells added to the round's own, their rows shown under their own ids, and themselves counted and listed at the table. Display only — it
/// reads the real figures from <paramref name="real"/> and adds to them; no guest is ever in a read of the money.
/// <para>
/// 🔴 A guest's row is never a real player's: the crowd's names are rows of <c>identity.player</c> of kind 3, which no watcher can be, so
/// <see cref="LongTuBetting.Of"/> hands a player its own bets as the database has them, whatever the table shows around it.
/// </para>
/// </summary>
internal sealed class LongTuCrowdTableFigures(LongTuRealTableFigures real, LongTuVirtualTable table) : ILongTuTableFigures
{
    public async Task<LongTuBetting> ReadBettingAsync(LongTuRoundRecord round, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var bets = await real.ReadBettingAsync(round, now, cancellationToken).ConfigureAwait(false);
        var guests = table.HoldingsAt(round, now);
        if (guests.Count == 0)
        {
            return bets;
        }

        var held = new Dictionary<long, IReadOnlyList<long>>(guests);
        foreach (var playerId in bets.Players)
        {
            held[playerId] = bets.Of(playerId);
        }

        return new LongTuBetting(held);
    }

    public async Task<IReadOnlyList<LongTuSeat>> ReadSeatsAsync(
        IReadOnlyDictionary<long, (string Name, short? Avatar)> watching, LongTuRoundRecord? round, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var seats = await real.ReadSeatsAsync(watching, round, now, cancellationToken).ConfigureAwait(false);
        var guests = table.SeatsAt(round, now);
        if (guests.Count == 0)
        {
            return seats;
        }

        // 🔴 Every player watching here is in the list, whatever it holds: the client says "nobody is here" when the list it is sent holds
        // one or none, and the asker must find itself in it (contract §6.7). The guests fill what is left of the room.
        var room = Math.Max(0, LongTuVirtualTable.SeatsShown - seats.Count);
        return [.. seats
            .Concat(guests.OrderByDescending(seat => seat.Gold).ThenBy(seat => seat.PlayerId).Take(room))
            .OrderByDescending(seat => seat.Gold).ThenBy(seat => seat.PlayerId)];
    }

    public int GuestsAt(LongTuRoundRecord? round, DateTimeOffset now) => table.GuestsAt(round, now).Count;
}
