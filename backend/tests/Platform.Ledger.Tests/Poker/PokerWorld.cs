using Games.Poker;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Poker;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Poker;

/// <summary>
/// One database with the Poker family's cc30 store over it, connected as the RUNTIME role like the hosts; Poker AOF's switch, closed by
/// V310, opened. Players are real rows (made the way Tài Xỉu's tests make them). A hand's times move as the OWNER with the triggers
/// off (<see cref="ShiftAsync"/>) so a test need not wait for a phase; its cards come from a <see cref="StackedDeck"/>.
/// </summary>
internal sealed class PokerWorld
{
    /// <summary>Poker AOF, the version V310 adds (its levels, its lease, its switch).</summary>
    public const short GameId = 426;

    private PokerWorld(TestDatabase db)
    {
        Db = db;
        Store = new PokerTableStore(db.App, db.Ledger, GameId);
        Players = new TaiXiuWorld(db);
    }

    public TestDatabase Db { get; }

    public PokerTableStore Store { get; }

    public TaiXiuWorld Players { get; }

    public static async Task<PokerWorld> CreateAsync(TestDatabase db, CancellationToken cancellationToken)
    {
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(GameId, open: true, "the tests", "open for the tests", cancellationToken));
        return new PokerWorld(db);
    }

    public async Task<PokerLease> LeaseAsync(CancellationToken cancellationToken = default) =>
        await Store.TryAcquireLeaseAsync("host-a", Guid.NewGuid(), TimeSpan.FromMinutes(5), cancellationToken)
        ?? throw new InvalidOperationException("The lease is held elsewhere.");

    /// <summary>A table of the group: level 1 (250/500, 4,000 to sit) at four seats unless said.</summary>
    public async Task<long> TableAsync(short level = 1, short capacity = 4, CancellationToken cancellationToken = default) =>
        await Store.TableForAsync(level, capacity, cancellationToken) ?? throw new InvalidOperationException("No such group.");

    /// <summary>A player with <paramref name="funds"/> coins, seated and bought in at the place.</summary>
    public async Task<TestPlayer> SeatedAsync(long tableId, long funds, short seatNo, CancellationToken cancellationToken = default)
    {
        var player = await Players.PlayerAsync(funds, cancellationToken);
        var sitting = await Store.SitAsync(tableId, player.Id, seatNo, machine: false, cancellationToken);
        Assert.True(sitting.Answer.IsDone, $"sit: {sitting.Answer}");
        return player;
    }

    /// <summary>A hand dealt: the button drawn as <paramref name="buttonIndex"/> (the table's first hand), the holes as given, by place.</summary>
    public Task<long> DealAsync(PokerLease lease, long tableId, int buttonIndex, params string[] holes) =>
        DealAsync(lease, tableId, buttonIndex, shift: true, holes);

    /// <summary>
    /// The same; <paramref name="shift"/> false keeps the hand's times as the database stamped them (the books compare them with the
    /// ledger's) and waits, in real time, for its acting phase.
    /// </summary>
    public async Task<long> DealAsync(PokerLease lease, long tableId, int buttonIndex, bool shift, params string[] holes)
    {
        var codes = holes.SelectMany(h => h.Split(' ')).Select(Code).ToArray();
        var hand = await Store.DealAsync(lease, tableId, new StackedDeck(codes, [], buttonIndex), new SeededSource(1), TestContext.Current.CancellationToken)
            ?? throw new InvalidOperationException("No hand was dealt.");
        if (shift)
        {
            await ShiftAsync(hand, TimeSpan.FromSeconds(4));
        }
        else
        {
            await Task.Delay(Games.Poker.Aof.AofClock.Blinds + Games.Poker.Aof.AofClock.Dealing + TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken);
        }

        return hand;
    }

    /// <summary>The hand closed, its board as given (at a showdown), and settled.</summary>
    public async Task CloseAndSettleAsync(PokerLease lease, long handId, string board = "")
    {
        var hand = await Store.ReadHandAsync(handId, TestContext.Current.CancellationToken) ?? throw new InvalidOperationException($"No hand {handId}.");
        var deck = new StackedDeck([.. board.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Code)], [.. hand.Seats.SelectMany(s => s.Hole.Cards).Select(c => c.Code)], null);
        Assert.True(await Store.CloseAsync(lease, handId, deck, new SeededSource(2), TestContext.Current.CancellationToken), "close");
        Assert.True(await Store.SettleAsync(lease, handId, TestContext.Current.CancellationToken), "settle");
    }

    public Task<PokerAnswer> ActAsync(long tableId, TestPlayer player, string commandId, Games.Poker.Aof.AofMove move) =>
        Store.ActAsync(tableId, player.Id, commandId, move, TestContext.Current.CancellationToken);

    public Task<long> MainAsync(TestPlayer player) => Db.Ledger.GetBalanceAsync(player.Main, TestContext.Current.CancellationToken);

    public Task<long> StackAsync(TestPlayer player) =>
        Db.ScalarAsync<long>($"SELECT coalesce((SELECT balance FROM ledger.account WHERE kind = {(short)AccountKind.PokerSeatStack} AND owner_id = {player.Id}), 0)");

    public Task<long> HouseRakeAsync() =>
        Db.ScalarAsync<long>($"SELECT coalesce((SELECT balance FROM ledger.account WHERE kind = {(short)AccountKind.HouseRake} AND owner_id IS NULL), 0)");

    public Task<long> TransactionsAsync(short referenceKind, long referenceId, TransactionKind kind) =>
        Db.ScalarAsync<long>($"SELECT count(*) FROM ledger.transaction WHERE reference_kind = {referenceKind} AND reference_id = {referenceId} AND kind = {(short)kind}");

    /// <summary>
    /// Moves every instant of a hand <paramref name="back"/> in time, as the OWNER with the triggers off: whatever was due later is due
    /// that much sooner.
    /// </summary>
    public async Task ShiftAsync(long handId, TimeSpan back)
    {
        await using var connection = await Db.Admin.OpenConnectionAsync(TestContext.Current.CancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        await using (var update = new NpgsqlCommand(
            """
            UPDATE game.poker_hand
               SET opened_at = opened_at - $2 * interval '1 millisecond', dealt_at = dealt_at - $2 * interval '1 millisecond',
                   acting_from = acting_from - $2 * interval '1 millisecond', turn_ends_at = turn_ends_at - $2 * interval '1 millisecond',
                   closed_at = closed_at - $2 * interval '1 millisecond', result_at = result_at - $2 * interval '1 millisecond',
                   finish_at = finish_at - $2 * interval '1 millisecond', confirm_at = confirm_at - $2 * interval '1 millisecond',
                   ends_at = ends_at - $2 * interval '1 millisecond'
             WHERE id = $1
            """,
            connection,
            transaction))
        {
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = handId });
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalMilliseconds });
            Assert.Equal(1, await update.ExecuteNonQueryAsync(TestContext.Current.CancellationToken));
        }

        await transaction.CommitAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>Runs a statement as the OWNER with the triggers off: a test's way to break what the code keeps.</summary>
    public async Task AsOwnerAsync(string statement)
    {
        await using var connection = await Db.Admin.OpenConnectionAsync(TestContext.Current.CancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(TestContext.Current.CancellationToken);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        await using (var command = new NpgsqlCommand(statement, connection, transaction))
        {
            Assert.True(await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken) > 0);
        }

        await transaction.CommitAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>A command id as the client makes one: a fresh UUID (game-network.ts:301).</summary>
    public static string Command() => Guid.NewGuid().ToString();

    /// <summary>"A♠", "10♥", "K♦": the family's card code ((face − 1) × 4 + suit; ♠ 0, ♣ 1, ♦ 2, ♥ 3).</summary>
    public static int Code(string card)
    {
        var face = card[..^1] switch { "A" => 1, "J" => 11, "Q" => 12, "K" => 13, var number => int.Parse(number, System.Globalization.CultureInfo.InvariantCulture) };
        var suit = card[^1] switch { '♠' => 0, '♣' => 1, '♦' => 2, '♥' => 3, var other => throw new ArgumentException($"No suit {other}.", nameof(card)) };
        return ((face - 1) * Card.SuitCount) + suit;
    }
}

/// <summary>
/// Makes a draw of <c>AofDeck</c> come out as <paramref name="wanted"/>: it plays the same partial Fisher–Yates over the same deck (the
/// 52 codes but <paramref name="dead"/>) and answers each pick with where the wanted card lies. A first answer for a button drawn before.
/// </summary>
internal sealed class StackedDeck(int[] wanted, int[] dead, int? buttonIndex) : IShuffleSource
{
    private readonly int[] _deck = [.. Enumerable.Range(0, Card.DeckSize).Where(code => !dead.Contains(code))];
    private int? _button = buttonIndex;
    private int _drawn;

    public int NextBelow(int exclusiveUpperBound)
    {
        if (_button is { } first)
        {
            _button = null;
            return first;
        }

        var at = Array.IndexOf(_deck, wanted[_drawn], _drawn);
        Assert.True(at >= _drawn, $"card {wanted[_drawn]} is not left to draw");
        (_deck[_drawn], _deck[at]) = (_deck[at], _deck[_drawn]);
        return at - _drawn++;
    }
}

/// <summary>A seeded source: the chances shown come out the same at every run.</summary>
internal sealed class SeededSource(int seed) : IShuffleSource
{
    private readonly Random _random = new(seed);

    public int NextBelow(int exclusiveUpperBound) => _random.Next(exclusiveUpperBound);
}
