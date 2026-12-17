using System.Text.Json.Nodes;
using Games.TaiXiu;
using Npgsql;
using NpgsqlTypes;
using Platform.Infrastructure.Games.HouseFund;
using Platform.Ledger.Tests.Infrastructure;

namespace Platform.Ledger.Tests.TaiXiu;

/// <summary>
/// V582 (Tài Xỉu MD5 step M4, the lane's plan approved by the portals' lead): the admin's key of a house fund move, the admin writing a
/// WAITING move and nothing else of one, and the page's window onto a fund (game.house_fund_admin) — one game's fund, its live round
/// without its drawn dice, its last twenty moves — on real PostgreSQL, as the roles that use them.
/// </summary>
public sealed class HouseFundAdminSchemaTests(PostgresFixture fixture)
{
    /// <summary>V581, the house funds without the admin's key.</summary>
    private const string V581 = "20261214053000_TaiXiuMd5";

    /// <summary>V582, the admin's key: where the test of what it does to the moves already written ends (V770 stops on a move waiting).</summary>
    private const string V582 = "20261215090000_HouseFundAdmin";

    private const short Md5Game = TaiXiuMd5World.GameId;

    /// <summary>A game made house-banked here only, beside 2100, to show the window keeps to its game.</summary>
    private const short OtherGame = 100;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// On V582's schema, where it held: from V770 the admin host writes no move at all — its INSERT revoked (the lead's money review of M1,
    /// 2026-12-17; TaiXiuMd5HouseCapitalMigrationTests) — so what V582 gave it is tested on a database migrated through V582 only.
    /// </summary>
    [Fact]
    public async Task The_backoffice_writes_a_waiting_move_once_under_its_key_and_nothing_else_of_a_move()
    {
        await fixture.MigrateThroughWithStoresAsync(V582, async db =>
        {
            await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
            var key = Guid.NewGuid();

            var id = await ScalarAsync<long>(
                backoffice,
                "INSERT INTO game.house_fund_move (game_id, amount, requested_by, note, request_id) VALUES (2100, 5000, 'admin:owner01', 'nạp quỹ', $1) RETURNING id",
                key);
            Assert.Equal(
                $"2100|5000|admin:owner01|0|{key}|t",
                await db.ScalarAsync<string>(
                    $"SELECT concat_ws('|', game_id, amount, requested_by, status, request_id, requested_at IS NOT NULL) FROM game.house_fund_move WHERE id = {id}"));

            // The same key twice is one move: the second is refused by the key's constraint, whatever it carries.
            var again = await Assert.ThrowsAsync<PostgresException>(() => ScalarAsync<long>(
                backoffice,
                "INSERT INTO game.house_fund_move (game_id, amount, requested_by, note, request_id) VALUES (2100, 7000, 'admin:owner01', 'khác', $1) RETURNING id",
                key));
            Assert.Equal((PostgresErrorCodes.UniqueViolation, "uq_house_fund_move_request"), (again.SqlState, again.ConstraintName));

            // A move with no key is refused: no default draws one.
            var keyless = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
                backoffice, "INSERT INTO game.house_fund_move (game_id, amount, requested_by, note) VALUES (2100, 1, 'admin:owner01', 'x')"));
            Assert.Equal((PostgresErrorCodes.NotNullViolation, "request_id"), (keyless.SqlState, keyless.ColumnName));

            // A game with no fund takes no move.
            var fundless = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
                backoffice,
                $"INSERT INTO game.house_fund_move (game_id, amount, requested_by, note, request_id) VALUES ({OtherGame}, 1, 'admin:owner01', 'x', gen_random_uuid())"));
            Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, fundless.SqlState);

            // Only a waiting move, and only through the five columns a request names: never its answer, never a change or a removal, never
            // a table of the funds or the rounds.
            foreach (var write in new[]
                     {
                         "INSERT INTO game.house_fund_move (game_id, amount, requested_by, note, request_id, status, fund_after, done_at) VALUES (2100, 1, 'admin:owner01', 'x', gen_random_uuid(), 1, 1, now())",
                         "INSERT INTO game.house_fund_move (game_id, amount, requested_by, note, request_id, status) VALUES (2100, 1, 'admin:owner01', 'x', gen_random_uuid(), 2)",
                         "INSERT INTO game.house_fund_move (game_id, amount, requested_by, note, request_id, answer) VALUES (2100, 1, 'admin:owner01', 'x', gen_random_uuid(), 'x')",
                         "INSERT INTO game.house_fund_move (game_id, amount, requested_by, note, request_id, requested_at) VALUES (2100, 1, 'admin:owner01', 'x', gen_random_uuid(), now() - interval '1 day')",
                         "INSERT INTO game.house_fund_move (id, game_id, amount, requested_by, note, request_id) OVERRIDING SYSTEM VALUE VALUES (999999, 2100, 1, 'admin:owner01', 'x', gen_random_uuid())",
                         $"UPDATE game.house_fund_move SET status = 1, fund_after = 5000, done_at = now() WHERE id = {id}",
                         $"UPDATE game.house_fund_move SET amount = 1 WHERE id = {id}",
                         $"DELETE FROM game.house_fund_move WHERE id = {id}",
                         "SELECT count(*) FROM game.house_fund",
                         "SELECT count(*) FROM game.taixiu_md5_round",
                     })
            {
                var refused = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(backoffice, write));
                Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
            }

            Assert.Equal(1L, await db.ScalarAsync<long>("SELECT count(*) FROM game.house_fund_move"));
            Assert.Equal(0, await db.ScalarAsync<int>($"SELECT status::int FROM game.house_fund_move WHERE id = {id}"));

            // The window is the backoffice's alone: the runtime may not open it.
            var runtime = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(db.App, "SELECT game.house_fund_admin(2100::smallint)"));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, runtime.SqlState);
        },
        _ => Task.CompletedTask,
        V582);
    }

    [Fact]
    public async Task The_fund_board_shows_one_games_fund_its_live_round_without_the_dice_and_its_last_twenty_moves()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        var world = new TaiXiuMd5World(db);
        var lease = await world.StartAsync(Ct);
        Assert.IsType<HouseFundMoveOutcome.Done>(await world.MoveAsync(10_000_000, Ct));
        var player = await world.Family.PlayerAsync(100_000, Ct);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuMd5World.Batch(round.Id, TaiXiuMd5World.Bet(player, Side.Tai, 10_000)), Ct);
        var (_, _, reserve) = await world.BookAsync(round.Id, Ct);
        Assert.Equal(9_800L, reserve);
        var (_, _, md5) = await world.CommitmentAsync(round.Id, Ct);

        // Another house-banked game with a fund and a move of its own: none of it is 2100's.
        await world.AdminAsync(
            $"""
            WITH fund AS (
                INSERT INTO ledger.account (kind, allow_negative, singleton, owner_id) VALUES (75, false, false, {OtherGame}) RETURNING id)
            INSERT INTO game.house_fund (game_id, account_id) SELECT {OtherGame}, fund.id FROM fund
            """,
            Ct);
        var otherMove = await WriteMoveAsync(db, OtherGame, 5_000);
        Assert.IsType<HouseFundMoveOutcome.Done>(await world.Funds.MoveAsync(new HouseFundMove(otherMove, OtherGame, 5_000), Ct));

        // Twenty-two moves of 2100 waiting, beside the one that filled its fund: the board shows the twenty newest, newest first.
        var waiting = new List<long>();
        for (var i = 0; i < 22; i++)
        {
            waiting.Add(await world.WriteMoveAsync(-1, Ct));
        }

        var board = await BoardAsync(backoffice, Md5Game);
        Assert.Equal((2100, await world.FundAsync(Ct)), ((int)board["gameId"]!, (long)board["fund"]!));
        // The reserve is the house's capital's since V770: the fund holds what its move brought, untouched by the round.
        Assert.Equal(10_000_000L, (long)board["fund"]!);
        var live = board["round"]!.AsObject();
        Assert.Equal((round.Sid, md5, 9_800L, 1), ((long)live["sid"]!, (string)live["md5"]!, (long)live["reserve"]!, (int)live["status"]!));
        Assert.Equal("closesAt,md5,opensAt,reserve,sid,status", string.Join(',', live.Select(field => field.Key).Order(StringComparer.Ordinal)));
        var moves = board["moves"]!.AsArray();
        Assert.Equal(
            string.Join(',', waiting.AsEnumerable().Reverse().Take(20)),
            string.Join(',', moves.Select(move => (long)move!["id"]!)));
        Assert.All(moves, move => Assert.Equal((0, -1L, "admin:tester"), ((int)move!["status"]!, (long)move["amount"]!, (string)move["requestedBy"]!)));

        var other = await BoardAsync(backoffice, OtherGame);
        Assert.Equal((100, 5_000L), ((int)other["gameId"]!, (long)other["fund"]!));
        Assert.Null(other["round"]);
        var otherMoves = other["moves"]!.AsArray();
        Assert.Equal(otherMove, (long)Assert.Single(otherMoves)!["id"]!);
        Assert.Equal((1, 5_000L), ((int)otherMoves[0]!["status"]!, (long)otherMoves[0]!["fundAfter"]!));

        // A game with no fund: no board.
        Assert.Null(await ScalarAsync<string>(backoffice, "SELECT game.house_fund_admin($1)::text", (short)9));

        // Its owner reads the commitment's session, md5 and reserve, never the drawn dice or the key.
        foreach (var column in new[] { "die1", "die2", "die3", "key" })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => AsBoardReaderAsync(db, $"SELECT {column} FROM game.taixiu_md5_round"));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused.SqlState);
        }

        await AsBoardReaderAsync(db, "SELECT round_id, game_id, sid, md5, reserve FROM game.taixiu_md5_round");
    }

    /// <summary>
    /// V582 on a database that already holds moves in every status (a template the fixture clones holds none, CLAUDE.md §4): each keeps
    /// its row and takes a key of its own, and the default that drew them is gone.
    /// </summary>
    [Fact]
    public async Task The_moves_written_before_it_keep_their_rows_and_each_takes_a_key_of_its_own_and_no_default_is_left()
    {
        const string Rows =
            "SELECT string_agg(concat_ws('|', id, game_id, amount, requested_by, note, status, fund_after, answer, done_at IS NULL), E'\\n' ORDER BY id) FROM game.house_fund_move";
        string? before = null;
        await fixture.MigrateThroughAsync(
            V581,
            async owner =>
            {
                await ExecuteAsync(
                    owner,
                    """
                    INSERT INTO game.house_fund_move (game_id, amount, requested_by, note) VALUES (2100, 9000, 'admin:owner01', 'chờ');
                    INSERT INTO game.house_fund_move (game_id, amount, requested_by, note, status, fund_after, done_at) VALUES (2100, 8000, 'admin:owner01', 'xong', 1, 8000, now());
                    INSERT INTO game.house_fund_move (game_id, amount, requested_by, note, status, answer, done_at) VALUES (2100, -7000, 'admin:owner01', 'từ chối', 2, 'quỹ không đủ', now());
                    INSERT INTO game.house_fund_move (game_id, amount, requested_by, note, status, answer, done_at) VALUES (2100, 6000, 'worker:tester', 'kẹt', 3, 'khoá đã dùng', now());
                    """);
                before = await ScalarAsync<string>(owner, Rows);
            },
            async owner =>
            {
                Assert.Equal(4, before!.Split('\n').Length);
                Assert.Equal(before, await ScalarAsync<string>(owner, Rows));
                Assert.Equal(4L, await ScalarAsync<long>(owner, "SELECT count(DISTINCT request_id) FROM game.house_fund_move WHERE request_id IS NOT NULL"));
                Assert.Equal(
                    "NO|",
                    await ScalarAsync<string>(
                        owner,
                        "SELECT is_nullable || '|' || coalesce(column_default, '') FROM information_schema.columns WHERE table_schema = 'game' AND table_name = 'house_fund_move' AND column_name = 'request_id'"));
                var keyless = await Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(
                    owner, "INSERT INTO game.house_fund_move (game_id, amount, requested_by, note) VALUES (2100, 1, 'admin:owner01', 'x')"));
                Assert.Equal(PostgresErrorCodes.NotNullViolation, keyless.SqlState);
            },
            V582);
    }

    private static async Task<long> WriteMoveAsync(TestDatabase db, short gameId, long amount)
    {
        await using var insert = db.Admin.CreateCommand(
            "INSERT INTO game.house_fund_move (game_id, amount, requested_by, note, request_id) VALUES ($1, $2, 'admin:tester', 'other game', gen_random_uuid()) RETURNING id");
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Smallint, Value = gameId });
        insert.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlDbType.Bigint, Value = amount });
        return (long)(await insert.ExecuteScalarAsync(Ct))!;
    }

    private static async Task<JsonNode> BoardAsync(NpgsqlDataSource backoffice, short gameId) =>
        JsonNode.Parse(await ScalarAsync<string>(backoffice, "SELECT game.house_fund_admin($1)::text", gameId)
            ?? throw new InvalidOperationException($"No board for game {gameId}."))!;

    /// <summary><paramref name="sql"/> as admin_board_reader, the window's owner, in a transaction of the database's owner.</summary>
    private static async Task AsBoardReaderAsync(TestDatabase db, string sql)
    {
        await using var connection = await db.Admin.OpenConnectionAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var role = new NpgsqlCommand("SET LOCAL ROLE admin_board_reader", connection, transaction))
        {
            await role.ExecuteNonQueryAsync(Ct);
        }

        await using var read = new NpgsqlCommand(sql, connection, transaction);
        await read.ExecuteNonQueryAsync(Ct);
    }

    private static async Task ExecuteAsync(NpgsqlDataSource source, string sql)
    {
        await using var command = source.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<T?> ScalarAsync<T>(NpgsqlDataSource source, string sql, params object[] values)
    {
        await using var command = source.CreateCommand(sql);
        foreach (var value in values)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = value });
        }

        return await command.ExecuteScalarAsync(Ct) is T result ? result : default;
    }
}
