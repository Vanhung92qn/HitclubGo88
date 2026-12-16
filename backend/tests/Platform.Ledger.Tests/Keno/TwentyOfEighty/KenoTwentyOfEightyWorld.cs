using Games.Keno.TwentyOfEighty;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Keno.TwentyOfEighty;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Keno.TwentyOfEighty;

/// <summary>
/// One database with Keno 2415's store over it, connected as the RUNTIME role like the hosts. Players are real rows (made the way Tài Xỉu's
/// tests make them); the game's switch, closed by V690, is opened. Round times move as the OWNER with the triggers off
/// (<see cref="ShiftAsync"/>) so a test need not wait for a phase: the game's own schedule (40 s, 43 s, 73 s) is kept.
/// </summary>
internal sealed class KenoTwentyOfEightyWorld
{
    public const short GameId = TwentyOfEightyGame.GameId;

    private KenoTwentyOfEightyWorld(TestDatabase db, IConfiguration? configuration)
    {
        Db = db;
        Store = new KenoTwentyOfEightyRoundStore(db.App, db.Ledger, TimeProvider.System, configuration);
        Players = new TaiXiuWorld(db);
    }

    public TestDatabase Db { get; }

    public KenoTwentyOfEightyRoundStore Store { get; }

    /// <summary>For its players and logins only.</summary>
    public TaiXiuWorld Players { get; }

    /// <summary>A store whose close runs the levers: public sign-up closed, as on the lab's production.</summary>
    public static IConfiguration SignUpClosed { get; } = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" })
        .Build();

    public static async Task<KenoTwentyOfEightyWorld> CreateAsync(TestDatabase db, CancellationToken cancellationToken, IConfiguration? configuration = null)
    {
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(GameId, open: true, "the tests", "open for the tests", cancellationToken));
        return new KenoTwentyOfEightyWorld(db, configuration);
    }

    public async Task<KenoTwentyOfEightyLease> LeaseAsync(string host = "host-a", CancellationToken cancellationToken = default) =>
        await Store.TryAcquireLeaseAsync(host, Guid.NewGuid(), TimeSpan.FromMinutes(5), cancellationToken)
        ?? throw new InvalidOperationException("The lease is held elsewhere.");

    public async Task<KenoTwentyOfEightyRoundRecord> OpenAsync(KenoTwentyOfEightyLease lease, CancellationToken cancellationToken = default) =>
        await Store.OpenAsync(lease, cancellationToken) ?? throw new InvalidOperationException("The round did not open.");

    /// <summary>Closes a round taking bets: its close time moved into the past first.</summary>
    public async Task<KenoTwentyOfEightyClose> CloseAsync(KenoTwentyOfEightyLease lease, long roundId, CancellationToken cancellationToken = default)
    {
        await ShiftAsync(roundId, TimeSpan.FromSeconds(41), cancellationToken);
        var close = await Store.CloseAsync(lease, roundId, cancellationToken);
        Assert.True(close.Closed);
        return close;
    }

    /// <summary>Settles a closed round: its settlement time moved into the past first.</summary>
    public async Task SettleAsync(KenoTwentyOfEightyLease lease, long roundId, CancellationToken cancellationToken = default)
    {
        await ShiftAsync(roundId, TimeSpan.FromSeconds(5), cancellationToken);
        Assert.True(await Store.SettleAsync(lease, roundId, cancellationToken));
    }

    /// <summary>Closes a round, lays <paramref name="balls"/> as the OWNER, and settles it: what a test of the money needs.</summary>
    public async Task CloseAndSettleOnAsync(KenoTwentyOfEightyLease lease, long roundId, int[] balls, CancellationToken cancellationToken = default)
    {
        await CloseAsync(lease, roundId, cancellationToken);
        await LayBallsAsync(roundId, balls, cancellationToken);
        await SettleAsync(lease, roundId, cancellationToken);
    }

    /// <summary>Writes a closed round's balls as the OWNER, the triggers off.</summary>
    public Task LayBallsAsync(long roundId, int[] balls, CancellationToken cancellationToken = default) =>
        AsOwnerAsync(
            "UPDATE game.keno_twenty_of_eighty_round SET balls = $2 WHERE id = $1",
            [Bigint(roundId), new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = balls.Select(b => (short)b).ToArray() }],
            expected: 1,
            cancellationToken);

    /// <summary>
    /// Moves every instant of a round <paramref name="back"/> in time, its bets and positions with it, and the lease's stamp: whoever holds the
    /// lease was there all along.
    /// </summary>
    public async Task ShiftAsync(long roundId, TimeSpan back, CancellationToken cancellationToken = default)
    {
        var by = new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalMilliseconds };
        await AsOwnerAsync(
            """
            UPDATE game.keno_twenty_of_eighty_round
               SET opens_at = opens_at - $2 * interval '1 millisecond', closes_at = closes_at - $2 * interval '1 millisecond',
                   settles_at = settles_at - $2 * interval '1 millisecond', ends_at = ends_at - $2 * interval '1 millisecond',
                   closed_at = closed_at - $2 * interval '1 millisecond'
             WHERE id = $1;
            UPDATE game.keno_twenty_of_eighty_bet SET placed_at = placed_at - $2 * interval '1 millisecond' WHERE round_id = $1;
            UPDATE game.keno_twenty_of_eighty_round_player SET first_bet_at = first_bet_at - $2 * interval '1 millisecond' WHERE round_id = $1;
            """,
            [Bigint(roundId), by],
            expected: null,
            cancellationToken);
        await AsOwnerAsync(
            "UPDATE game.lease SET acquired_at = acquired_at - $1 * interval '1 millisecond' WHERE game_id = $2",
            [new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalMilliseconds }, new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = GameId }],
            expected: 1,
            cancellationToken);
    }

    /// <summary>Writes when a bet was placed, as the OWNER with the triggers off: a test of the days it is counted in.</summary>
    public Task PlaceAtAsync(long betId, DateTimeOffset at, CancellationToken cancellationToken = default) =>
        AsOwnerAsync(
            "UPDATE game.keno_twenty_of_eighty_bet SET placed_at = $2 WHERE id = $1",
            [Bigint(betId), new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.TimestampTz, Value = at }],
            expected: 1,
            cancellationToken);

    /// <summary>Lets the lease run out now, as the OWNER: the next host takes it.</summary>
    public Task ExpireLeaseAsync(CancellationToken cancellationToken = default) =>
        AsOwnerAsync(
            "UPDATE game.lease SET expires_at = now() - interval '1 second' WHERE game_id = $1",
            [new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = GameId }],
            expected: 1,
            cancellationToken);

    /// <summary>One bet of the player, under a new request id.</summary>
    public static KenoTwentyOfEightyBetRequest Bet(long roundId, TestPlayer player, TwentyOfEightyBetType type, long amount) =>
        new(Guid.NewGuid(), roundId, player.LoginId, player.Id, type, amount);

    public async Task<KenoTwentyOfEightyBetOutcome> TakeAsync(long roundId, TestPlayer player, TwentyOfEightyBetType type, long amount, CancellationToken cancellationToken)
    {
        var outcome = await Store.PlaceBetAsync(Bet(roundId, player, type, amount), cancellationToken);
        Assert.Equal(KenoTwentyOfEightyBetVerdict.Taken, outcome.Verdict);
        return outcome;
    }

    public Task<long> BalanceAsync(AccountId account, CancellationToken cancellationToken = default) =>
        Db.Ledger.GetBalanceAsync(account, cancellationToken);

    /// <summary>The round's escrow: null when it never had one.</summary>
    public Task<long?> EscrowAsync(long roundId, CancellationToken cancellationToken = default) =>
        Db.Ledger.FindBalanceAsync(AccountKind.KenoTwentyOfEightyRoundEscrow, roundId, cancellationToken);

    /// <summary>The house capital: 0 when the account was never opened.</summary>
    public Task<long> HouseCapitalAsync() => Db.ScalarAsync<long>("SELECT coalesce((SELECT balance FROM ledger.account WHERE kind = 31), 0)");

    /// <summary>What the round's position of the player says they staked.</summary>
    public Task<long> PositionAsync(long roundId, TestPlayer player) =>
        Db.ScalarAsync<long>($"SELECT coalesce((SELECT stake FROM game.keno_twenty_of_eighty_round_player WHERE round_id = {roundId} AND player_id = {player.Id}), 0)");

    /// <summary>Arms auto-lose for the game at <paramref name="percent"/>%, written as the OWNER.</summary>
    public async Task ArmAutoLoseAsync(int percent, CancellationToken cancellationToken = default)
    {
        await using var insert = Db.Admin.CreateCommand(
            $"INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by, updated_at) VALUES ({GameId}, {(percent > 0 ? "true" : "false")}, {percent}, 'admin:tester', now()) ON CONFLICT (game_id) DO UPDATE SET auto_lose = EXCLUDED.auto_lose, auto_lose_percent = EXCLUDED.auto_lose_percent");
        await insert.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Sets the admin's pending twenty balls for the table's next close, written as the OWNER; its id.</summary>
    public Task<long> SetResultAsync(params int[] balls) =>
        Db.ScalarAsync<long>(
            $"INSERT INTO game.keno_twenty_of_eighty_result_override (game_id, table_id, balls, created_by) VALUES ({GameId}, {TwentyOfEightyGame.TableId}, ARRAY[{string.Join(',', balls)}]::smallint[], 'admin:tester') RETURNING id");

    /// <summary>Runs <paramref name="sql"/> as the OWNER with the triggers off; <paramref name="expected"/>: the rows it must touch.</summary>
    private async Task AsOwnerAsync(string sql, NpgsqlParameter[] parameters, int? expected, CancellationToken cancellationToken)
    {
        await using var connection = await Db.Admin.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach (var statement in sql.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            await using var command = new NpgsqlCommand(statement, connection, transaction);
            foreach (var parameter in parameters)
            {
                command.Parameters.Add(parameter.Clone());
            }

            var touched = await command.ExecuteNonQueryAsync(cancellationToken);
            if (expected is { } rows)
            {
                Assert.Equal(rows, touched);
            }
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private static NpgsqlParameter Bigint(long value) => new() { NpgsqlDbType = NpgsqlDbType.Bigint, Value = value };
}
