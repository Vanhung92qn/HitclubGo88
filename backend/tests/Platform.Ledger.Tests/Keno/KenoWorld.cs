using Games.Keno;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Keno;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Keno;

/// <summary>
/// One database with Keno's store over it, connected as the RUNTIME role like the hosts. Players are real rows (made the way Tài Xỉu's
/// tests make them); the game's switch, closed by its migration, is opened. Round times move as the OWNER with the triggers off
/// (<see cref="ShiftAsync"/>) so a test need not wait for a phase.
/// </summary>
internal sealed class KenoWorld
{
    public const long MinimumStake = 1_000;

    /// <summary>The version V240 adds (its lease and switch rows).</summary>
    public const short GameId = 415;

    public const int Tai = 1;
    public const int Xiu = 2;
    public const int Exact205 = 3;
    public const int Dragon = 4;
    public const int Tiger = 5;
    public const int Middle = 9;
    public const int Even = 10;
    public const int Odd = 11;
    public const int Water = 14;

    /// <summary>The tests' own schedule, not the game's: 1 s start, 20 s betting, 2 s lock, 2 s of balls, 2 s finish.</summary>
    public static readonly RoundSchedule Schedule = new(
        start: TimeSpan.FromSeconds(1),
        betting: TimeSpan.FromSeconds(20),
        locked: TimeSpan.FromSeconds(2),
        showing: TimeSpan.FromSeconds(2),
        finish: TimeSpan.FromSeconds(2));

    private KenoWorld(TestDatabase db, IConfiguration? configuration)
    {
        Db = db;
        Store = new KenoRoundStore(db.App, db.Ledger, TimeProvider.System, GameId, configuration);
        Players = new TaiXiuWorld(db);
    }

    public TestDatabase Db { get; }

    public KenoRoundStore Store { get; }

    /// <summary>For its players and logins only.</summary>
    public TaiXiuWorld Players { get; }

    /// <summary>A store whose close runs the levers: public sign-up closed, as on the lab's production.</summary>
    public static IConfiguration SignUpClosed { get; } = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" })
        .Build();

    public static async Task<KenoWorld> CreateAsync(TestDatabase db, CancellationToken cancellationToken, IConfiguration? configuration = null)
    {
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(GameId, open: true, "the tests", "open for the tests", cancellationToken));
        return new KenoWorld(db, configuration);
    }

    public async Task<KenoLease> LeaseAsync(string host = "host-a", CancellationToken cancellationToken = default) =>
        await Store.TryAcquireLeaseAsync(host, Guid.NewGuid(), TimeSpan.FromMinutes(5), cancellationToken)
        ?? throw new InvalidOperationException("The lease is held elsewhere.");

    public async Task<KenoRoundRecord> OpenAsync(KenoLease lease, CancellationToken cancellationToken = default) =>
        await Store.OpenAsync(lease, Schedule, MinimumStake, cancellationToken)
        ?? throw new InvalidOperationException("The round did not open.");

    /// <summary>An open round, its betting started (<see cref="Schedule"/>'s phase 0 is one second).</summary>
    public async Task<KenoRoundRecord> BettingAsync(KenoLease lease, CancellationToken cancellationToken = default)
    {
        var round = await OpenAsync(lease, cancellationToken);
        await ShiftAsync(round.Id, TimeSpan.FromSeconds(2), cancellationToken);
        return round;
    }

    /// <summary>Closes a round taking bets: its close time moved into the past first.</summary>
    public async Task<KenoClose> CloseAsync(KenoLease lease, long roundId, CancellationToken cancellationToken = default)
    {
        await ShiftAsync(roundId, TimeSpan.FromSeconds(20), cancellationToken);
        var close = await Store.CloseAsync(lease, roundId, cancellationToken);
        Assert.True(close.Closed);
        return close;
    }

    /// <summary>Closes a round, lays <paramref name="balls"/> as the OWNER, and settles it: what a test of the money needs.</summary>
    public async Task CloseAndSettleOnAsync(KenoLease lease, long roundId, int[] balls, CancellationToken cancellationToken = default)
    {
        await CloseAsync(lease, roundId, cancellationToken);
        await LayBallsAsync(roundId, balls, cancellationToken);
        await SettleAsync(lease, roundId, cancellationToken);
    }

    /// <summary>Settles a closed round: its settlement time moved into the past first.</summary>
    public async Task SettleAsync(KenoLease lease, long roundId, CancellationToken cancellationToken = default)
    {
        await ShiftAsync(roundId, TimeSpan.FromSeconds(20), cancellationToken);
        Assert.True(await Store.SettleAsync(lease, roundId, cancellationToken));
    }

    /// <summary>Writes a closed round's balls as the OWNER, the triggers off.</summary>
    public async Task LayBallsAsync(long roundId, int[] balls, CancellationToken cancellationToken = default)
    {
        await using var connection = await Db.Admin.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var update = new NpgsqlCommand("UPDATE game.keno_round SET balls = $2 WHERE id = $1", connection, transaction))
        {
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = balls.Select(b => (short)b).ToArray() });
            Assert.Equal(1, await update.ExecuteNonQueryAsync(cancellationToken));
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Moves every instant of a round <paramref name="back"/> in time, and the lease's stamp with it: whoever holds the lease was there
    /// all along.
    /// </summary>
    public async Task ShiftAsync(long roundId, TimeSpan back, CancellationToken cancellationToken = default)
    {
        await using var connection = await Db.Admin.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var update = new NpgsqlCommand(
            """
            UPDATE game.keno_round
               SET opens_at = opens_at - $2 * interval '1 millisecond', betting_at = betting_at - $2 * interval '1 millisecond',
                   closes_at = closes_at - $2 * interval '1 millisecond', reveals_at = reveals_at - $2 * interval '1 millisecond',
                   settles_at = settles_at - $2 * interval '1 millisecond', ends_at = ends_at - $2 * interval '1 millisecond',
                   closed_at = closed_at - $2 * interval '1 millisecond'
             WHERE id = $1
            """,
            connection,
            transaction))
        {
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalMilliseconds });
            Assert.Equal(1, await update.ExecuteNonQueryAsync(cancellationToken));
        }

        // The round's rows move with it: a ticket stays bought before its round's close (the reconciler checks it).
        foreach (var (table, column) in new[] { ("game.keno_ticket", "bought_at"), ("game.keno_bet", "placed_at"), ("game.keno_round_player", "first_bet_at") })
        {
            await using var rows = new NpgsqlCommand(
                $"UPDATE {table} SET {column} = {column} - $2 * interval '1 millisecond' WHERE round_id = $1", connection, transaction);
            rows.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
            rows.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalMilliseconds });
            await rows.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var lease = new NpgsqlCommand(
            "UPDATE game.lease SET acquired_at = acquired_at - $1 * interval '1 millisecond' WHERE game_id = $2",
            connection,
            transaction))
        {
            lease.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalMilliseconds });
            lease.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = GameId });
            await lease.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>A side bet request naming the player's TOTAL on each gate.</summary>
    public static BetRequest Request(TestPlayer player, long index, params (int Gate, long Amount)[] totals) =>
        new(Guid.NewGuid(), player.LoginId, player.Id, index, [.. totals.Select(s => new BetStake(s.Gate, s.Amount))]);

    public static KenoBetBatch Batch(long roundId, params BetRequest[] requests) => new(roundId, $"test-{Guid.NewGuid():N}", requests);

    public Task<KenoBetBatchOutcome> BetAsync(long roundId, CancellationToken cancellationToken, params BetRequest[] requests) =>
        Store.PostBetBatchAsync(Batch(roundId, requests), GateLimits.Approved, cancellationToken);

    /// <summary>One ticket of an order: its index, its numbers, its price, whether to save them.</summary>
    public static TicketLine Line(int index, long amount, params int[] numbers) => new(index, numbers, amount, Save: false);

    /// <summary>A ticket order of the player, under a new request id and command.</summary>
    public static KenoTicketRequest Order(long roundId, TestPlayer player, params TicketLine[] lines) =>
        new(Guid.NewGuid(), roundId, player.LoginId, player.Id, Guid.NewGuid().ToString("N"), lines);

    public Task<KenoTicketOutcome> BuyAsync(KenoTicketRequest order, CancellationToken cancellationToken) =>
        Store.BuyTicketsAsync(order, GateLimits.Approved, cancellationToken);

    public Task<KenoTicketOutcome> BuyAsync(long roundId, TestPlayer player, CancellationToken cancellationToken, params TicketLine[] lines) =>
        BuyAsync(Order(roundId, player, lines), cancellationToken);

    public Task<long> BalanceAsync(AccountId account, CancellationToken cancellationToken = default) =>
        Db.Ledger.GetBalanceAsync(account, cancellationToken);

    /// <summary>The round's escrow: null when it never had one.</summary>
    public Task<long?> EscrowAsync(long roundId, CancellationToken cancellationToken = default) =>
        Db.Ledger.FindBalanceAsync(AccountKind.KenoRoundEscrow, roundId, cancellationToken);

    /// <summary>The house capital: 0 when the account was never opened.</summary>
    public Task<long> HouseCapitalAsync() => Db.ScalarAsync<long>("SELECT coalesce((SELECT balance FROM ledger.account WHERE kind = 31), 0)");

    /// <summary>What the round's position of the player says they staked.</summary>
    public Task<long> PositionAsync(long roundId, TestPlayer player) =>
        Db.ScalarAsync<long>($"SELECT coalesce((SELECT stake FROM game.keno_round_player WHERE round_id = {roundId} AND player_id = {player.Id}), 0)");

    /// <summary>Arms auto-lose for the game at <paramref name="percent"/>%, written as the OWNER.</summary>
    public async Task ArmAutoLoseAsync(int percent, CancellationToken cancellationToken = default)
    {
        await using var insert = Db.Admin.CreateCommand(
            $"INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by, updated_at) VALUES ({GameId}, {(percent > 0 ? "true" : "false")}, {percent}, 'admin:tester', now()) ON CONFLICT (game_id) DO UPDATE SET auto_lose = EXCLUDED.auto_lose, auto_lose_percent = EXCLUDED.auto_lose_percent");
        await insert.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Sets the admin's pending ten balls for the next close, written as the OWNER; its id.</summary>
    public Task<long> SetResultAsync(params int[] balls) =>
        Db.ScalarAsync<long>($"INSERT INTO game.keno_result_override (game_id, balls, created_by) VALUES ({GameId}, ARRAY[{string.Join(',', balls)}]::smallint[], 'admin:tester') RETURNING id");
}
