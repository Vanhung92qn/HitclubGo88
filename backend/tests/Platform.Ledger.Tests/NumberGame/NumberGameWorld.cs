using System.Globalization;
using Games.NumberGame;
using Microsoft.Extensions.Configuration;
using Npgsql;
using NpgsqlTypes;
using Platform.Core.Ledger;
using Platform.Infrastructure.Games;
using Platform.Infrastructure.Games.NumberGame;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.NumberGame;

/// <summary>
/// One database with Number Game 609's store over it, connected as the RUNTIME role like the hosts. Players are real rows (made the way
/// Tài Xỉu's tests make them); the game's switch, closed by V900, is opened. A window's times move as the OWNER with the triggers off
/// (<see cref="ShiftAsync"/>) so a test need not wait out a window: each table's own rhythm is kept.
/// </summary>
internal sealed class NumberGameWorld
{
    public const short GameId = NumberGameGame.GameId;

    /// <summary>Turbo Number Game: the 75-ball board, 20 s a window.</summary>
    public const short Turbo = 1;

    /// <summary>Mini Number Game 1: the 35-ball board, 20 s a window.</summary>
    public const short Mini = 5;

    private NumberGameWorld(TestDatabase db, IConfiguration? configuration)
    {
        Db = db;
        Store = new NumberGameRoundStore(db.App, db.Ledger, TimeProvider.System, configuration);
        Players = new TaiXiuWorld(db);
    }

    public TestDatabase Db { get; }

    public NumberGameRoundStore Store { get; }

    /// <summary>For its players and logins only.</summary>
    public TaiXiuWorld Players { get; }

    /// <summary>A store whose close runs the levers: public sign-up closed, as on the lab's production.</summary>
    public static IConfiguration SignUpClosed { get; } = new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Identity:RegistrationOpen"] = "false" })
        .Build();

    public static async Task<NumberGameWorld> CreateAsync(TestDatabase db, CancellationToken cancellationToken, IConfiguration? configuration = null)
    {
        Assert.NotNull(await new GameSwitchStore(db.App).SetAsync(GameId, open: true, "the tests", "open for the tests", cancellationToken));
        return new NumberGameWorld(db, configuration);
    }

    public async Task<NumberGameLease> LeaseAsync(string host = "host-a", CancellationToken cancellationToken = default) =>
        await Store.TryAcquireLeaseAsync(host, Guid.NewGuid(), TimeSpan.FromMinutes(5), cancellationToken)
        ?? throw new InvalidOperationException("The lease is held elsewhere.");

    public async Task<NumberGameRoundState> OpenAsync(NumberGameLease lease, short tableId = Turbo, CancellationToken cancellationToken = default) =>
        await Store.OpenAsync(lease, tableId, cancellationToken) ?? throw new InvalidOperationException("The round did not open.");

    public async Task<NumberGameRoundState> ReadAsync(long roundId, CancellationToken cancellationToken = default) =>
        await Store.ReadRoundAsync(roundId, cancellationToken) ?? throw new InvalidOperationException($"Round {roundId} is gone.");

    /// <summary>Closes the round's open window: its close time moved into the past first.</summary>
    public async Task<NumberGameClose> CloseAsync(NumberGameLease lease, long roundId, CancellationToken cancellationToken = default)
    {
        var state = await ReadAsync(roundId, cancellationToken);
        var open = state.Open ?? throw new InvalidOperationException($"Round {roundId} has no open window.");
        await ShiftAsync(roundId, TimeSpan.FromSeconds(state.Round.SegmentSeconds + 1), cancellationToken);
        var close = await Store.CloseSegmentAsync(lease, open.Id, cancellationToken);
        Assert.True(close.Closed);
        return close;
    }

    /// <summary>Settles the round's closed window.</summary>
    public async Task SettleAsync(NumberGameLease lease, long roundId, CancellationToken cancellationToken = default)
    {
        var state = await ReadAsync(roundId, cancellationToken);
        var closed = state.Closed ?? throw new InvalidOperationException($"Round {roundId} has no closed window.");
        Assert.True(await Store.SettleSegmentAsync(lease, closed.Id, cancellationToken));
    }

    /// <summary>Closes the open window, lays <paramref name="ball"/> on it as the OWNER, and settles it: what a test of the money needs.</summary>
    public async Task CloseAndSettleOnAsync(NumberGameLease lease, long roundId, int ball, CancellationToken cancellationToken = default)
    {
        await CloseAsync(lease, roundId, cancellationToken);
        var state = await ReadAsync(roundId, cancellationToken);
        await LayBallAsync((state.Closed ?? throw new InvalidOperationException("No closed window.")).Id, ball, cancellationToken);
        await SettleAsync(lease, roundId, cancellationToken);
    }

    /// <summary>Plays the whole round out on <paramref name="balls"/>, closing and settling each window in turn.</summary>
    public async Task PlayOnAsync(NumberGameLease lease, long roundId, int[] balls, CancellationToken cancellationToken = default)
    {
        foreach (var ball in balls)
        {
            await CloseAndSettleOnAsync(lease, roundId, ball, cancellationToken);
        }
    }

    /// <summary>Writes a closed window's ball as the OWNER, the triggers off.</summary>
    public Task LayBallAsync(long segmentId, int ball, CancellationToken cancellationToken = default) =>
        AsOwnerAsync(
            "UPDATE game.number_game_segment SET ball = $2 WHERE id = $1",
            [Bigint(segmentId), new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = (short)ball }],
            expected: 1,
            cancellationToken);

    /// <summary>
    /// Moves every instant of a round <paramref name="back"/> in time, its windows, bets and positions with it, and the lease's stamp:
    /// whoever holds the lease was there all along.
    /// </summary>
    public async Task ShiftAsync(long roundId, TimeSpan back, CancellationToken cancellationToken = default)
    {
        var by = new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = (long)back.TotalMilliseconds };
        await AsOwnerAsync(
            """
            UPDATE game.number_game_round
               SET opens_at = opens_at - $2 * interval '1 millisecond', ends_at = ends_at - $2 * interval '1 millisecond',
                   settled_at = settled_at - $2 * interval '1 millisecond', voided_at = voided_at - $2 * interval '1 millisecond'
             WHERE id = $1;
            UPDATE game.number_game_segment
               SET opens_at = opens_at - $2 * interval '1 millisecond', closes_at = closes_at - $2 * interval '1 millisecond',
                   closed_at = closed_at - $2 * interval '1 millisecond', settled_at = settled_at - $2 * interval '1 millisecond'
             WHERE round_id = $1;
            UPDATE game.number_game_bet SET placed_at = placed_at - $2 * interval '1 millisecond' WHERE round_id = $1;
            UPDATE game.number_game_round_player AS p
               SET first_bet_at = p.first_bet_at - $2 * interval '1 millisecond'
              FROM game.number_game_segment AS s WHERE s.id = p.segment_id AND s.round_id = $1;
            """,
            [Bigint(roundId), by],
            expected: null,
            cancellationToken);
        await AsOwnerAsync(
            "UPDATE game.lease SET acquired_at = acquired_at - $1 * interval '1 millisecond' WHERE game_id = $2",
            [by, new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = GameId }],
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

    /// <summary>The rate the server has for a gate on the round's open window: what a bet must quote.</summary>
    public async Task<int> RateAsync(long roundId, NumberGameBet bet, CancellationToken cancellationToken = default)
    {
        var state = await ReadAsync(roundId, cancellationToken);
        return NumberGameOdds.Row(state.Pool).GetValueOrDefault(NumberGameBetTypes.OddsKey(bet));
    }

    /// <summary>One bet of the player on the round's open window, at the server's own rate, under a new request id.</summary>
    public async Task<NumberGameBetRequest> BetAsync(
        long roundId, TestPlayer player, NumberGameBet bet, long amount, CancellationToken cancellationToken = default)
    {
        var state = await ReadAsync(roundId, cancellationToken);
        var open = state.Open ?? throw new InvalidOperationException($"Round {roundId} has no open window.");
        var rate = await RateAsync(roundId, bet, cancellationToken);
        var note = string.Create(
            CultureInfo.InvariantCulture,
            $"[0] @ {rate / 100m:0.00};{NumberGameBetTypes.WireName(bet)};Number Wheel;{state.Round.Table.Name}");
        return new NumberGameBetRequest(Guid.NewGuid(), open.Id, player.LoginId, player.Id, bet, amount, rate, note);
    }

    /// <summary>Takes one bet on the round's open window and asserts it went in; its outcome.</summary>
    public async Task<NumberGameBetOutcome> TakeAsync(
        long roundId, TestPlayer player, NumberGameBet bet, long amount, CancellationToken cancellationToken = default)
    {
        var outcome = await Store.PlaceBetAsync(await BetAsync(roundId, player, bet, amount, cancellationToken), cancellationToken);
        Assert.Equal(NumberGameBetVerdict.Taken, outcome.Verdict);
        return outcome;
    }

    public Task<long> BalanceAsync(AccountId account, CancellationToken cancellationToken = default) =>
        Db.Ledger.GetBalanceAsync(account, cancellationToken);

    /// <summary>The round's escrow: null when it never had one.</summary>
    public Task<long?> EscrowAsync(long roundId, CancellationToken cancellationToken = default) =>
        Db.Ledger.FindBalanceAsync(AccountKind.NumberGameRoundEscrow, roundId, cancellationToken);

    /// <summary>The house capital: 0 when the account was never opened.</summary>
    public Task<long> HouseCapitalAsync() => Db.ScalarAsync<long>("SELECT coalesce((SELECT balance FROM ledger.account WHERE kind = 31), 0)");

    /// <summary>What the window's position of the player says they staked, and what came back to them.</summary>
    public Task<long> PositionAsync(long segmentId, TestPlayer player) =>
        Db.ScalarAsync<long>(
            $"SELECT coalesce((SELECT stake FROM game.number_game_round_player WHERE segment_id = {segmentId} AND player_id = {player.Id}), 0)");

    /// <summary>What came back to the player on that window; -1 when the settlement has not written it yet.</summary>
    public Task<long> ReturnedAsync(long segmentId, TestPlayer player) =>
        Db.ScalarAsync<long>(
            $"SELECT coalesce((SELECT returned FROM game.number_game_round_player WHERE segment_id = {segmentId} AND player_id = {player.Id}), -1)");

    /// <summary>Adds to a position's stake as the OWNER with the triggers off: what the settlement's brake must catch.</summary>
    public Task TamperStakeAsync(long segmentId, long by, CancellationToken cancellationToken = default) =>
        AsOwnerAsync(
            "UPDATE game.number_game_round_player SET stake = stake + $2 WHERE segment_id = $1",
            [Bigint(segmentId), Bigint(by)],
            expected: 1,
            cancellationToken);

    /// <summary>Arms auto-lose for the game at <paramref name="percent"/>%, written as the OWNER.</summary>
    public async Task ArmAutoLoseAsync(int percent, CancellationToken cancellationToken = default)
    {
        await using var insert = Db.Admin.CreateCommand(
            $"INSERT INTO game.result_control (game_id, auto_lose, auto_lose_percent, updated_by, updated_at) VALUES ({GameId}, {(percent > 0 ? "true" : "false")}, {percent}, 'admin:tester', now()) ON CONFLICT (game_id) DO UPDATE SET auto_lose = EXCLUDED.auto_lose, auto_lose_percent = EXCLUDED.auto_lose_percent");
        await insert.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>Sets the admin's pending balls for the table's next round, written as the OWNER; its id.</summary>
    public Task<long> SetResultAsync(short tableId, params int[] balls) =>
        Db.ScalarAsync<long>(
            $"INSERT INTO game.number_game_result_override (game_id, table_id, balls, created_by) VALUES ({GameId}, {tableId}, ARRAY[{string.Join(',', balls)}]::smallint[], 'admin:tester') RETURNING id");

    /// <summary>Runs <paramref name="sql"/> as the OWNER with the triggers off; <paramref name="expected"/>: the rows each must touch.</summary>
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
