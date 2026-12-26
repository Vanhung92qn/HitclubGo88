using Games.BatMon;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.BatMon;
using Platform.Infrastructure.Games.Jackpot;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.BatMon;

/// <summary>
/// One database with Bát Môn's store over it, connected as the RUNTIME role like the hosts. Players are real rows (made the way Tài Xỉu's
/// tests make them); the game's switch, closed by V750, is opened. Round times move as the OWNER with the triggers off
/// (<see cref="ShiftAsync"/>) so a test need not wait for a phase: the game's own schedule (22 s, 25 s, 43 s) is kept.
/// </summary>
internal sealed class BatMonWorld
{
    public const short GameId = BatMonGame.GameId;

    private BatMonWorld(TestDatabase db, IConfiguration? configuration)
    {
        Db = db;
        Store = new BatMonRoundStore(db.App, db.Ledger, TimeProvider.System, configuration);
        Players = new TaiXiuWorld(db);
    }

    public TestDatabase Db { get; }

    public BatMonRoundStore Store { get; }

    /// <summary>For its players and logins only.</summary>
    public TaiXiuWorld Players { get; }

    /// <summary>A store whose close runs the levers: public sign-up closed, as on the lab's production. The jackpot stays off.</summary>
    public static IConfiguration SignUpClosed { get; } = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" })
        .Build();

    /// <summary>The levers, and the game's jackpot on (docs/THIET-KE-HU.md §11: its key AND sign-up closed).</summary>
    public static IConfiguration JackpotOn { get; } = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Identity:RegistrationOpen"] = "false",
            [JackpotSwitch.EnabledKey(GameId)] = "true",
        })
        .Build();

    public static async Task<BatMonWorld> CreateAsync(TestDatabase db, CancellationToken cancellationToken, IConfiguration? configuration = null)
    {
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(GameId, open: true, "the tests", "open for the tests", cancellationToken));
        return new BatMonWorld(db, configuration);
    }

    public async Task<BatMonLease> LeaseAsync(string host = "host-a", CancellationToken cancellationToken = default) =>
        await Store.TryAcquireLeaseAsync(host, Guid.NewGuid(), TimeSpan.FromMinutes(5), cancellationToken)
        ?? throw new InvalidOperationException("The lease is held elsewhere.");

    public async Task<BatMonRoundRecord> OpenAsync(BatMonLease lease, CancellationToken cancellationToken = default) =>
        await Store.OpenAsync(lease, cancellationToken) ?? throw new InvalidOperationException("The round did not open.");

    /// <summary>Closes a round taking bets: its close time moved into the past first.</summary>
    public Task<BatMonClose> CloseAsync(BatMonLease lease, long roundId, CancellationToken cancellationToken = default) =>
        CloseAsync(lease, roundId, JackpotClose.Nothing, cancellationToken);

    /// <summary>As the other, with what the virtual table showed by the close.</summary>
    public async Task<BatMonClose> CloseAsync(BatMonLease lease, long roundId, JackpotClose? shown, CancellationToken cancellationToken = default)
    {
        await ShiftAsync(roundId, TimeSpan.FromSeconds(23), cancellationToken);
        var close = await Store.CloseAsync(lease, roundId, shown, cancellationToken);
        Assert.True(close.Closed);
        return close;
    }

    /// <summary>Settles a closed round: its settlement time moved into the past first.</summary>
    public async Task SettleAsync(BatMonLease lease, long roundId, CancellationToken cancellationToken = default)
    {
        await ShiftAsync(roundId, TimeSpan.FromSeconds(3), cancellationToken);
        Assert.True(await Store.SettleAsync(lease, roundId, cancellationToken));
    }

    /// <summary>Closes a round, lays <paramref name="gates"/> and <paramref name="bonusGates"/> as the OWNER, and settles it.</summary>
    public async Task CloseAndSettleOnAsync(BatMonLease lease, long roundId, int[] gates, int[] bonusGates, CancellationToken cancellationToken = default)
    {
        await CloseAsync(lease, roundId, cancellationToken);
        await LayAsync(roundId, gates, bonusGates, cancellationToken);
        await SettleAsync(lease, roundId, cancellationToken);
    }

    /// <summary>Writes a closed round's outcome and X2 cells, each a gate per wheel, as the OWNER, the triggers off.</summary>
    public Task LayAsync(long roundId, int[] gates, int[] bonusGates, CancellationToken cancellationToken = default) =>
        AsOwnerAsync(
            "UPDATE game.batmon_round SET result = $2, bonus = $3 WHERE id = $1",
            [Bigint(roundId), Smallints(Wheels.CellsOfGates(gates)), Smallints(Wheels.CellsOfGates(bonusGates))],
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
            UPDATE game.batmon_round
               SET opens_at = opens_at - $2 * interval '1 millisecond', closes_at = closes_at - $2 * interval '1 millisecond',
                   settles_at = settles_at - $2 * interval '1 millisecond', ends_at = ends_at - $2 * interval '1 millisecond',
                   closed_at = closed_at - $2 * interval '1 millisecond'
             WHERE id = $1;
            UPDATE game.batmon_bet SET placed_at = placed_at - $2 * interval '1 millisecond' WHERE round_id = $1;
            UPDATE game.batmon_round_player SET first_bet_at = first_bet_at - $2 * interval '1 millisecond' WHERE round_id = $1;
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

    /// <summary>Lets the lease run out now, as the OWNER: the next host takes it.</summary>
    public Task ExpireLeaseAsync(CancellationToken cancellationToken = default) =>
        AsOwnerAsync(
            "UPDATE game.lease SET expires_at = now() - interval '1 second' WHERE game_id = $1",
            [new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = GameId }],
            expected: 1,
            cancellationToken);

    /// <summary>One request of the player, under a new request id: (gate, amount) pairs.</summary>
    public static BatMonBetRequest Request(long roundId, TestPlayer player, params (int Gate, long Amount)[] stakes) =>
        new(Guid.NewGuid(), roundId, player.LoginId, player.Id, [.. stakes.Select(stake => new BetStake(stake.Gate, stake.Amount))]);

    public async Task<BatMonBetOutcome> TakeAsync(long roundId, TestPlayer player, CancellationToken cancellationToken, params (int Gate, long Amount)[] stakes)
    {
        var outcome = await Store.PlaceBetAsync(Request(roundId, player, stakes), cancellationToken);
        Assert.Equal(BatMonBetVerdict.Taken, outcome.Verdict);
        return outcome;
    }

    public Task<long> BalanceAsync(AccountId account, CancellationToken cancellationToken = default) =>
        Db.Ledger.GetBalanceAsync(account, cancellationToken);

    /// <summary>The round's escrow: null when it never had one.</summary>
    public Task<long?> EscrowAsync(long roundId, CancellationToken cancellationToken = default) =>
        Db.Ledger.FindBalanceAsync(AccountKind.BatMonRoundEscrow, roundId, cancellationToken);

    /// <summary>The house capital: 0 when the account was never opened.</summary>
    public Task<long> HouseCapitalAsync() => Db.ScalarAsync<long>("SELECT coalesce((SELECT balance FROM ledger.account WHERE kind = 31), 0)");

    /// <summary>What the round's position of the player says they staked.</summary>
    public Task<long> PositionAsync(long roundId, TestPlayer player) =>
        Db.ScalarAsync<long>($"SELECT coalesce((SELECT stake FROM game.batmon_round_player WHERE round_id = {roundId} AND player_id = {player.Id}), 0)");

    /// <summary>What the round's position of the player says it returned; −1 before the settlement.</summary>
    public Task<long> ReturnedAsync(long roundId, TestPlayer player) =>
        Db.ScalarAsync<long>($"SELECT coalesce(returned, -1) FROM game.batmon_round_player WHERE round_id = {roundId} AND player_id = {player.Id}");

    /// <summary>The game's jackpot pool now.</summary>
    public Task<long> PoolAsync() => Db.ScalarAsync<long>($"SELECT amount FROM game.jackpot_pool WHERE game_id = {GameId}");

    /// <summary>Arms auto-lose for the game at <paramref name="percent"/>%, written as the OWNER.</summary>
    public async Task ArmAutoLoseAsync(int percent, CancellationToken cancellationToken = default)
    {
        await using var insert = Db.Admin.CreateCommand(
            $"INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by, updated_at) VALUES ({GameId}, {(percent > 0 ? "true" : "false")}, {percent}, 'admin:tester', now()) ON CONFLICT (game_id) DO UPDATE SET auto_lose = EXCLUDED.auto_lose, auto_lose_percent = EXCLUDED.auto_lose_percent");
        await insert.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Sets the admin's pending result for the game's next close — a gate per wheel —, written as the OWNER; its id.</summary>
    public Task<long> SetResultAsync(params int[] gates) =>
        Db.ScalarAsync<long>(
            $"INSERT INTO game.batmon_result_override (game_id, result, created_by) VALUES ({GameId}, ARRAY[{string.Join(',', Wheels.CellsOfGates(gates))}]::smallint[], 'admin:tester') RETURNING id");

    /// <summary>An operator's ask that the round open now pop on <paramref name="gate"/>, as the worker and the admin page ask.</summary>
    public Task<JackpotAsked> AskAsync(int gate, CancellationToken cancellationToken = default) =>
        new BatMonJackpotAsker(Db.App).AskAsync(GameId, gate, "admin:tester", null, cancellationToken);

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

    private static NpgsqlParameter Smallints(IEnumerable<int> values) =>
        new() { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = values.Select(value => (short)value).ToArray() };
}
