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
    /// <summary>What is on the table in round <paramref name="roundId"/>: every player's stakes on the six cells, read together.</summary>
    Task<LongTuBetting> ReadBettingAsync(long roundId, CancellationToken cancellationToken);

    /// <summary>
    /// Everyone at the table, the richest first: <paramref name="watching"/> — the players whose zones watch the game here, by id, with
    /// their display names — and whoever else the table shows.
    /// </summary>
    Task<IReadOnlyList<LongTuSeat>> ReadSeatsAsync(IReadOnlyDictionary<long, string> watching, CancellationToken cancellationToken);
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

/// <summary>The table as the database and this host's zones have it: real players only (contract §6.3: no crowd shown now).</summary>
internal sealed class LongTuRealTableFigures(ILongTuRoundStore store, BalanceReader balances) : ILongTuTableFigures
{
    public async Task<LongTuBetting> ReadBettingAsync(long roundId, CancellationToken cancellationToken) =>
        new(await store.ReadHoldingsAsync(roundId, cancellationToken));

    public async Task<IReadOnlyList<LongTuSeat>> ReadSeatsAsync(
        IReadOnlyDictionary<long, string> watching, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(watching);
        long[] ids = [.. watching.Keys];
        var golds = await Task.WhenAll(ids.Select(playerId => balances.AskAsync(playerId, cancellationToken)));
        return [.. ids
            .Select((playerId, i) => new LongTuSeat(playerId, watching[playerId], golds[i].Gold, AvatarUrls.IdFor(playerId)))
            .OrderByDescending(seat => seat.Gold).ThenBy(seat => seat.PlayerId)];
    }
}
