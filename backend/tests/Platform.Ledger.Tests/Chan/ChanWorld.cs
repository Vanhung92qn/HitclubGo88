using Games.Chan;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Chan;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Chan;

/// <summary>
/// One database with Chắn's store over it, connected as the RUNTIME role like the hosts; the game's switch, closed by its migration, is
/// opened. A round's clock moves back as the OWNER with the triggers off (<see cref="ShiftAsync"/>) so a test need not wait; its deck is
/// stacked through a scripted shuffle (<see cref="StackedShuffle"/>).
/// </summary>
internal sealed class ChanWorld
{
    public const short GameId = 408;

    private ChanWorld(TestDatabase db)
    {
        Db = db;
        Store = new ChanRoundStore(db.App, db.Ledger, GameId);
        Players = new TaiXiuWorld(db);
    }

    public TestDatabase Db { get; }

    public ChanRoundStore Store { get; }

    public TaiXiuWorld Players { get; }

    public static async Task<ChanWorld> CreateAsync(TestDatabase db, CancellationToken cancellationToken, bool open = true)
    {
        if (open)
        {
            Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(GameId, open: true, "the tests", "open for the tests", cancellationToken));
        }

        return new ChanWorld(db);
    }

    /// <summary>The group of a hall entry, rule, size and stake (V320's seed).</summary>
    public async Task<ChanGroup> GroupAsync(short hallId, WinRule rule, short capacity, long stake, CancellationToken cancellationToken) =>
        (await Store.ReadGroupsAsync(cancellationToken)).Single(group => group.HallId == hallId && group.Rule == rule && group.Capacity == capacity && group.Stake == stake);

    /// <summary>A player with <paramref name="funds"/> coins, seated in the group.</summary>
    public async Task<(TestPlayer Player, long TableId)> SeatedAsync(long groupId, long funds, CancellationToken cancellationToken)
    {
        var player = await Players.PlayerAsync(funds, cancellationToken);
        var answer = await Store.JoinGroupAsync(groupId, player.Id, funds, cancellationToken);
        Assert.True(answer.Done, $"join: {answer}");
        return (player, answer.TableId!.Value);
    }

    public Task<long> BalanceAsync(TestPlayer player, CancellationToken cancellationToken) => Db.Ledger.GetBalanceAsync(player.Main, cancellationToken);

    public Task<long?> EscrowAsync(long roundId, CancellationToken cancellationToken) =>
        Db.Ledger.FindBalanceAsync(AccountKind.ChanRoundEscrow, roundId, cancellationToken);

    public Task<long?> HouseRakeAsync(CancellationToken cancellationToken) => Db.Ledger.FindBalanceAsync(AccountKind.HouseRake, null, cancellationToken);

    public async Task<ChanMoveResult> MoveAsync(long tableId, TestPlayer player, Move move, string? commandId = null, CancellationToken cancellationToken = default) =>
        await Store.MoveAsync(tableId, player.Id, commandId ?? Guid.NewGuid().ToString(), move, cancellationToken);

    /// <summary>Moves a round's clock back: its start and every move, so its deadlines come <paramref name="back"/> sooner.</summary>
    public async Task ShiftAsync(long roundId, TimeSpan back, CancellationToken cancellationToken)
    {
        await using var connection = await Db.Admin.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach (var text in new[]
                 {
                     """
                     UPDATE game.chan_round
                        SET started_ms = started_ms - $2, started_at = started_at - $2 * interval '1 millisecond',
                            deadline = deadline - $2 * interval '1 millisecond'
                      WHERE id = $1
                     """,
                     "UPDATE game.chan_move SET at_ms = at_ms - $2 WHERE round_id = $1",
                 })
        {
            await using var update = new NpgsqlCommand(text, connection, transaction);
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Bigint, Value = roundId });
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Bigint, Value = (long)back.TotalMilliseconds });
            await update.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>A round's row as stored.</summary>
    public async Task<(short Status, int Moves, long[]? Nets, long[]? Rakes)> RoundRowAsync(long roundId, CancellationToken cancellationToken)
    {
        await using var read = Db.Admin.CreateCommand("SELECT status, moves, nets, rakes FROM game.chan_round WHERE id = $1");
        read.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Bigint, Value = roundId });
        await using var row = await read.ExecuteReaderAsync(cancellationToken);
        Assert.True(await row.ReadAsync(cancellationToken));
        return (row.GetInt16(0), row.GetInt32(1), row.IsDBNull(2) ? null : row.GetFieldValue<long[]>(2), row.IsDBNull(3) ? null : row.GetFieldValue<long[]>(3));
    }
}

/// <summary>
/// A shuffle that deals a chosen deck: Fisher–Yates asks for index j at each step, and the script answers the j that brings the wanted
/// card into place — the store's own shuffle code runs, only its draws are chosen.
/// </summary>
internal sealed class StackedShuffle : IRandomSource
{
    private readonly Queue<int> _draws = new();

    public StackedShuffle(IReadOnlyList<Card> wanted)
    {
        var cards = Card.Deck.ToList();
        for (var i = cards.Count - 1; i > 0; i--)
        {
            var j = cards.IndexOf(wanted[i]);
            Assert.InRange(j, 0, i);
            _draws.Enqueue(j);
            (cards[i], cards[j]) = (cards[j], cards[i]);
        }
    }

    public int NextBelow(int exclusiveMax) => _draws.Dequeue();

    /// <summary>
    /// Two seats: the dealer at place 0 is dealt <paramref name="dealer"/> (20 faces, its first card — turned for the dealer — counting
    /// it from the drawer at place 0: Chi Chi, 5 or 9 for a drawer who is the dealer), the other seat a spread of the rest.
    /// </summary>
    public static IReadOnlyList<Card> TwoSeats(int[] dealer)
    {
        var copies = Enumerable.Range(0, Face.Count).Select(face => new Queue<Card>(Enumerable.Range(0, 4).Select(copy => Card.Of(new Face(face), copy)))).ToArray();
        var dealt = dealer.Select(face => copies[face].Dequeue()).ToList();
        var rest = copies.SelectMany(queue => queue.Select((card, index) => (card, index))).OrderBy(pair => pair.index).ThenBy(pair => pair.card.Id)
            .Select(pair => pair.card).ToList();
        var other = rest.Take(19).ToList();
        var stock = rest.Skip(19).ToList();

        // Group 1 (stock): the dealer's twentieth, then the stock; group 2: the dealer's nineteen; group 3: the other seat; then the rest.
        var group1 = new List<Card> { dealt[19] };
        group1.AddRange(stock.Take(18));
        var spares = stock.Skip(18).Take(5).ToList();
        var tail = stock.Skip(23).ToList();
        var deck = group1.Concat(dealt.Take(19)).Concat(other).Concat(tail).Concat(spares).ToList();
        Assert.Equal(100, deck.Distinct().Count());
        return deck;
    }
}
