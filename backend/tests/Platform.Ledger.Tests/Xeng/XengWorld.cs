using Games.Xeng;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.Xeng;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Xeng;

/// <summary>
/// One database with Xeng's store over it, connected as the RUNTIME role like the hosts. Players are real rows (made the way Tài
/// Xỉu's tests make them); the game's switch, closed by its migration, is opened. Round times move as the OWNER with the triggers
/// off (<see cref="ShiftAsync"/>) so a test need not wait for a phase.
/// </summary>
internal sealed class XengWorld
{
    public const long MinimumStake = 1_000;

    /// <summary>Xeng Tai Xiu, the version V250 adds (its lease and switch rows).</summary>
    public const short GameId = 404;

    /// <summary>The tests' own schedule, not the game's: 1 s start, 20 s betting, 2 s lock, 2 s show (+1 s a pick), 2 s finish (3 s on JACKPOT).</summary>
    public static readonly RoundSchedule Schedule = new(
        start: TimeSpan.FromSeconds(1),
        betting: TimeSpan.FromSeconds(20),
        locked: TimeSpan.FromSeconds(2),
        show: TimeSpan.FromSeconds(2),
        perPick: TimeSpan.FromSeconds(1),
        finish: TimeSpan.FromSeconds(2),
        jackpotFinish: TimeSpan.FromSeconds(3));

    private XengWorld(TestDatabase db, IConfiguration? configuration)
    {
        Db = db;
        Store = new XengRoundStore(db.App, db.Ledger, TimeProvider.System, GameId, configuration);
        Players = new TaiXiuWorld(db);
    }

    public TestDatabase Db { get; }

    public XengRoundStore Store { get; }

    /// <summary>For its players and logins only.</summary>
    public TaiXiuWorld Players { get; }

    /// <summary>A store whose close runs the levers: public sign-up closed, as on the lab's production.</summary>
    public static IConfiguration SignUpClosed { get; } = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" })
        .Build();

    public static async Task<XengWorld> CreateAsync(TestDatabase db, CancellationToken cancellationToken, IConfiguration? configuration = null)
    {
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(GameId, open: true, "the tests", "open for the tests", cancellationToken));
        return new XengWorld(db, configuration);
    }

    public async Task<XengLease> LeaseAsync(string host = "host-a", CancellationToken cancellationToken = default) =>
        await Store.TryAcquireLeaseAsync(host, Guid.NewGuid(), TimeSpan.FromMinutes(5), cancellationToken)
        ?? throw new InvalidOperationException("The lease is held elsewhere.");

    public async Task<XengRoundRecord> OpenAsync(XengLease lease, CancellationToken cancellationToken = default) =>
        await Store.OpenAsync(lease, Schedule, MinimumStake, cancellationToken)
        ?? throw new InvalidOperationException("The round did not open.");

    /// <summary>An open round, its betting started (<see cref="Schedule"/>'s phase 0 is one second).</summary>
    public async Task<XengRoundRecord> BettingAsync(XengLease lease, CancellationToken cancellationToken = default)
    {
        var round = await OpenAsync(lease, cancellationToken);
        await ShiftAsync(round.Id, TimeSpan.FromSeconds(2), cancellationToken);
        return round;
    }

    /// <summary>Closes a round taking bets: its close time moved into the past first.</summary>
    public async Task<XengClose> CloseAsync(XengLease lease, long roundId, CancellationToken cancellationToken = default)
    {
        await ShiftAsync(roundId, TimeSpan.FromSeconds(20), cancellationToken);
        var close = await Store.CloseAsync(lease, roundId, Schedule, cancellationToken);
        Assert.True(close.Closed);
        return close;
    }

    /// <summary>Closes a round, lays <paramref name="result"/> as the OWNER, and settles it: what a test of the money needs.</summary>
    public async Task CloseAndSettleOnAsync(XengLease lease, long roundId, RoundResult result, CancellationToken cancellationToken = default)
    {
        await CloseAsync(lease, roundId, cancellationToken);
        await LayResultAsync(roundId, result, cancellationToken);
        await SettleAsync(lease, roundId, cancellationToken);
    }

    /// <summary>Settles a closed round: its settlement time moved into the past first.</summary>
    public async Task SettleAsync(XengLease lease, long roundId, CancellationToken cancellationToken = default)
    {
        await ShiftAsync(roundId, TimeSpan.FromSeconds(30), cancellationToken);
        Assert.True(await Store.SettleAsync(lease, roundId, cancellationToken));
    }

    /// <summary>Writes a closed round's result as the OWNER, the triggers off.</summary>
    public async Task LayResultAsync(long roundId, RoundResult result, CancellationToken cancellationToken = default)
    {
        await using var connection = await Db.Admin.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var replica = new NpgsqlCommand("SET LOCAL session_replication_role = replica", connection, transaction))
        {
            await replica.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var update = new NpgsqlCommand("UPDATE game.xeng_round SET score = $2, cells = $3 WHERE id = $1", connection, transaction))
        {
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = roundId });
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)result.Score });
            update.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Smallint, Value = result.Cells.Select(cell => (short)cell).ToArray() });
            Assert.Equal(1, await update.ExecuteNonQueryAsync(cancellationToken));
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>
    /// Moves every instant of a round <paramref name="back"/> in time, and the lease's stamp with it: whoever holds the lease was
    /// there all along.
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
            UPDATE game.xeng_round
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

    /// <summary>A request naming the player's TOTAL on each gate, under the client's command id.</summary>
    public static BetRequest Request(TestPlayer player, string commandId, params (Gate Gate, long Amount)[] totals) =>
        new(Guid.NewGuid(), player.LoginId, player.Id, commandId, [.. totals.Select(s => new BetStake((int)s.Gate, s.Amount))]);

    public static XengBetBatch Batch(long roundId, params BetRequest[] requests) => new(roundId, $"test-{Guid.NewGuid():N}", requests);

    public Task<XengBetBatchOutcome> BetAsync(long roundId, CancellationToken cancellationToken, params BetRequest[] requests) =>
        Store.PostBetBatchAsync(Batch(roundId, requests), GateLimits.Approved, cancellationToken);

    public Task<long> BalanceAsync(AccountId account, CancellationToken cancellationToken = default) =>
        Db.Ledger.GetBalanceAsync(account, cancellationToken);

    /// <summary>The round's escrow: null when it never had one.</summary>
    public Task<long?> EscrowAsync(long roundId, CancellationToken cancellationToken = default) =>
        Db.Ledger.FindBalanceAsync(AccountKind.XengRoundEscrow, roundId, cancellationToken);

    /// <summary>The house capital: 0 when the account was never opened.</summary>
    public Task<long> HouseCapitalAsync() => Db.ScalarAsync<long>("SELECT coalesce((SELECT balance FROM ledger.account WHERE kind = 31), 0)");

    /// <summary>Arms auto-lose for the game at <paramref name="percent"/>%, written as the OWNER.</summary>
    public async Task ArmAutoLoseAsync(int percent, CancellationToken cancellationToken = default)
    {
        await using var insert = Db.Admin.CreateCommand(
            $"INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by, updated_at) VALUES ({GameId}, {(percent > 0 ? "true" : "false")}, {percent}, 'admin:tester', now()) ON CONFLICT (game_id) DO UPDATE SET auto_lose = EXCLUDED.auto_lose, auto_lose_percent = EXCLUDED.auto_lose_percent");
        await insert.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Sets the admin's pending order for the next close, written as the OWNER; its id.</summary>
    public Task<long> SetResultAsync(int? score, SymbolKind? stop, params SymbolKind[] picks) =>
        Db.ScalarAsync<long>(
            $"INSERT INTO game.xeng_result_override (game_id, score, stop_symbol, lucky_symbols, created_by) VALUES ({GameId}, {score?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "NULL"}, {(stop is { } kind ? ((int)kind).ToString(System.Globalization.CultureInfo.InvariantCulture) : "NULL")}, '{{{string.Join(',', picks.Select(pick => (int)pick))}}}', 'admin:tester') RETURNING id");

    /// <summary>The first cell of a picture.</summary>
    public static int CellOf(SymbolKind kind) => Ring.CellsOf(kind)[0];
}
