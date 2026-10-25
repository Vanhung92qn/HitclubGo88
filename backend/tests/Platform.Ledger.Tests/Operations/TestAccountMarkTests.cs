using System.Text.Json;
using Games.TaiXiu;
using Npgsql;
using Platform.Infrastructure.Operations;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// The mark of a test account (V011; review P5.6, C-10): set on a player the end-to-end harness created, by the worker's
/// e2e-mark-test-account command — as the RUNTIME role, like the worker — before the player's first bet; and what the
/// database itself holds of it, whoever writes: only a name of the harness's can carry it.
/// </summary>
public sealed class TestAccountMarkTests(PostgresFixture fixture)
{
    private const string Harness = "e2e000000501";
    private const string Real = "realplayer1";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_harness_player_is_marked_once_and_asked_again_it_is_marked_already()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await PlayersAsync(db);
        var mark = new TestAccountMark(db.App);

        var first = await mark.MarkAsync(Harness, Ct);
        var again = await mark.MarkAsync(Harness, Ct);

        Assert.Equal(new TestAccountMarkResult(TestAccountMarkOutcome.Marked, 501), first);
        Assert.Equal(new TestAccountMarkResult(TestAccountMarkOutcome.AlreadyMarked, 501), again);
        // That player, and no other.
        Assert.Equal([501L], await MarkedAsync(db));
    }

    [Fact]
    public async Task A_harness_name_no_player_has_marks_nobody()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await PlayersAsync(db);

        var nobody = await new TestAccountMark(db.App).MarkAsync("e2e999999999", Ct);

        Assert.Equal(new TestAccountMarkResult(TestAccountMarkOutcome.NoSuchPlayer, null), nobody);
        Assert.Empty(await MarkedAsync(db));
    }

    [Theory]
    [InlineData("realplayer1")]      // a player the harness did not create
    [InlineData("e2e00000050")]      // 8 digits
    [InlineData("e2e0000005010")]    // 10 digits
    [InlineData("E2E000000501")]
    [InlineData("e2e000000501 ")]
    [InlineData("xe2e000000501")]
    [InlineData("")]
    public async Task Any_name_but_a_harness_players_is_refused_before_the_database_is_asked(string username)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await PlayersAsync(db);
        // A data source that reaches nothing: asked, the test would fail on it, not on what it found.
        await using var nowhere = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Username=nobody;Timeout=1");

        await Assert.ThrowsAnyAsync<ArgumentException>(() => new TestAccountMark(nowhere).MarkAsync(username, Ct));

        Assert.Empty(await MarkedAsync(db));
    }

    [Fact]
    public async Task A_player_that_has_already_bet_is_refused_and_one_marked_before_its_bets_stays_marked()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        // Two players of the harness's naming: one bets before anybody marks it — as a real player bearing such a name
        // would have — the other is marked first, as the harness does.
        var played = await world.PlayerAsync(100_000, Ct);
        var marked = await world.PlayerAsync(100_000, Ct);
        await RenameAsync(db, played.Id, "e2e000000001");
        await RenameAsync(db, marked.Id, "e2e000000002");
        var mark = new TestAccountMark(db.App);
        Assert.Equal(TestAccountMarkOutcome.Marked, (await mark.MarkAsync("e2e000000002", Ct)).Outcome);
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(
            TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(played, Side.Tai, 1_000), TaiXiuWorld.Bet(marked, Side.Xiu, 1_000)), Ct);

        // Its round still open — a single position is enough: no ranking has read it, and none will be asked to forget it.
        var refused = await mark.MarkAsync("e2e000000001", Ct);
        var again = await mark.MarkAsync("e2e000000002", Ct);

        Assert.Equal(new TestAccountMarkResult(TestAccountMarkOutcome.HasBet, played.Id), refused);
        Assert.Equal(new TestAccountMarkResult(TestAccountMarkOutcome.AlreadyMarked, marked.Id), again);
        Assert.Equal([marked.Id], await MarkedAsync(db));
    }

    /// <summary>
    /// A player whose rounds a compaction removed (docs/THIET-KE-P7B.md) has no position left — but its statistics say it
    /// bet: it is still refused.
    /// </summary>
    [Fact]
    public async Task A_player_whose_rounds_were_compacted_is_still_one_that_has_bet()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var world = new TaiXiuWorld(db);
        var played = await world.PlayerAsync(100_000, Ct);
        await RenameAsync(db, played.Id, "e2e000000003");
        await using (var stats = db.Admin.CreateCommand(
            $"""
            INSERT INTO report.rollup_day (business_day, day_from, day_until, positions, rolled_by)
            VALUES ('2026-01-01', '2025-12-31 17:00+00', '2026-01-01 17:00+00', 1, 'the tests');
            INSERT INTO report.player_day (player_id, game_id, business_day, rounds, voided_rounds, staked, voided, refunded, won, lost, rake, table_stake)
            VALUES ({played.Id}, 100, '2026-01-01', 1, 0, 1000, 0, 0, 0, 1000, 0, 0);
            """))
        {
            await stats.ExecuteNonQueryAsync(Ct);
        }

        var refused = await new TestAccountMark(db.App).MarkAsync("e2e000000003", Ct);

        Assert.Equal(new TestAccountMarkResult(TestAccountMarkOutcome.HasBet, played.Id), refused);
        Assert.Empty(await MarkedAsync(db));
    }

    [Fact]
    public async Task The_commands_answer_is_one_line_that_says_marked_only_of_a_player_that_is_and_its_exit_code_says_the_rest()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await PlayersAsync(db);
        var world = new TaiXiuWorld(db);
        var lease = await world.LeaseAsync(cancellationToken: Ct);
        var played = await world.PlayerAsync(100_000, Ct);
        await RenameAsync(db, played.Id, "e2e000000001");
        var round = await world.OpenAsync(lease, Ct);
        await world.Store.PostBetBatchAsync(TaiXiuWorld.Batch(round.Id, TaiXiuWorld.Bet(played, Side.Tai, 1_000)), Ct);
        var mark = new TestAccountMark(db.App);

        // What e2e/run.sh reads is the last line, and what taixiu-flow.mjs asks of it is ok === true AND marked === true.
        var (first, firstCode) = await RunAsync(mark, Harness);
        var (again, againCode) = await RunAsync(mark, Harness);
        var (nobody, nobodyCode) = await RunAsync(mark, "e2e999999999");
        var (bettor, bettorCode) = await RunAsync(mark, "e2e000000001");
        var (real, realCode) = await RunAsync(mark, Real);

        Assert.Equal((TestAccountMark.Done, true, true, false, 501L),
            (firstCode, first.GetProperty("ok").GetBoolean(), first.GetProperty("marked").GetBoolean(), first.GetProperty("already").GetBoolean(), first.GetProperty("playerId").GetInt64()));
        Assert.Equal((TestAccountMark.Done, true, true, true, 501L),
            (againCode, again.GetProperty("ok").GetBoolean(), again.GetProperty("marked").GetBoolean(), again.GetProperty("already").GetBoolean(), again.GetProperty("playerId").GetInt64()));
        Assert.Equal((TestAccountMark.Refused, false, false, "no such player"),
            (nobodyCode, nobody.GetProperty("ok").GetBoolean(), nobody.GetProperty("marked").GetBoolean(), nobody.GetProperty("error").GetString()));
        Assert.Equal((TestAccountMark.Refused, false, false), (bettorCode, bettor.GetProperty("ok").GetBoolean(), bettor.GetProperty("marked").GetBoolean()));
        Assert.StartsWith("the player has already bet", bettor.GetProperty("error").GetString(), StringComparison.Ordinal);
        Assert.Equal((TestAccountMark.NotAHarnessPlayer, false, false), (realCode, real.GetProperty("ok").GetBoolean(), real.GetProperty("marked").GetBoolean()));
        Assert.Contains("not a player of the end-to-end harness", real.GetProperty("error").GetString(), StringComparison.Ordinal);
        Assert.Equal([501L], await MarkedAsync(db));
        // Three codes, told apart by whoever runs the command.
        Assert.Equal(3, new[] { TestAccountMark.Done, TestAccountMark.Refused, TestAccountMark.NotAHarnessPlayer }.Distinct().Count());
    }

    [Fact]
    public async Task The_database_lets_only_a_harness_name_carry_the_mark_whoever_writes_it()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await PlayersAsync(db);

        // The runtime role, by a statement of its own — a bug, or somebody at a console: the check refuses a real name.
        var byTheApp = await FailureAsync(db.App, $"UPDATE identity.player SET is_test_account = true WHERE username = '{Real}'");
        // And the owner fares no better.
        var byTheOwner = await FailureAsync(db.Admin, $"UPDATE identity.player SET is_test_account = true WHERE username = '{Real}'");
        var bornMarked = await FailureAsync(db.Admin,
            """
            INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path, is_test_account)
            VALUES (503, 1, 'realplayer2', 'realshow02', repeat('h', 20), 'reaxpyac', '503', true)
            """);

        Assert.Equal((PostgresErrorCodes.CheckViolation, "ck_player_test_account_is_harness"), (byTheApp?.SqlState, byTheApp?.ConstraintName));
        Assert.Equal((PostgresErrorCodes.CheckViolation, "ck_player_test_account_is_harness"), (byTheOwner?.SqlState, byTheOwner?.ConstraintName));
        Assert.Equal((PostgresErrorCodes.CheckViolation, "ck_player_test_account_is_harness"), (bornMarked?.SqlState, bornMarked?.ConstraintName));
        // The harness's naming to the digit — names a sign-up admits, and the harness never gives: one digit fewer, one
        // more, a letter among them, something before or after.
        foreach (var (id, almost) in new[] { (601, "e2e00000060"), (602, "e2e0000006020"), (603, "e2e00000060x"), (604, "xe2e000000604"), (605, "e2e000000605x") })
        {
            await using (var insert = db.Admin.CreateCommand(
                $"""
                INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
                VALUES ({id}, 1, '{almost}', 'almost{id}', repeat('h', 20), 'nearmx{(char)('a' + id - 601)}{(char)('a' + id - 601)}', '{id}')
                """))
            {
                await insert.ExecuteNonQueryAsync(Ct);
            }

            var refused = await FailureAsync(db.App, $"UPDATE identity.player SET is_test_account = true WHERE id = {id}");
            Assert.Equal((almost, PostgresErrorCodes.CheckViolation), (almost, refused?.SqlState));
        }

        // And the one name of that shape is marked by the same statement: the check, not a missing privilege, refused the others.
        Assert.Null(await FailureAsync(db.App, $"UPDATE identity.player SET is_test_account = true WHERE username = '{Harness}'"));
        Assert.Equal([501L], await MarkedAsync(db));
    }

    [Theory]
    // A player is never inserted marked by the runtime role: INSERT is granted column by column (V003), this one not.
    [InlineData("INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path, is_test_account) VALUES (504, 1, 'e2e000000504', 'harnessnew', repeat('h', 20), 'harnessb', '504', true)")]
    // And the grant that lets it set the mark opened no other column of a player.
    [InlineData("UPDATE identity.player SET is_test_account = true, username = 'e2e000000777' WHERE username = 'realplayer1'")]
    [InlineData("UPDATE identity.player SET is_test_account = true, status = 2 WHERE username = 'e2e000000501'")]
    [InlineData("UPDATE identity.player SET display_name = 'renamed001' WHERE username = 'e2e000000501'")]
    public async Task The_runtime_role_can_set_the_mark_on_an_existing_player_and_nothing_more(string sql)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await PlayersAsync(db);

        var refused = await FailureAsync(db.App, sql);

        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, refused?.SqlState);
        Assert.Empty(await MarkedAsync(db));
    }

    [Fact]
    public async Task Every_player_there_was_before_the_mark_existed_is_unmarked_and_a_new_one_is_born_unmarked()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await PlayersAsync(db);

        Assert.Equal(2L, await db.ScalarAsync<long>("SELECT count(*) FROM identity.player WHERE NOT is_test_account"));
        Assert.Equal("NO", await db.ScalarAsync<string>(
            "SELECT is_nullable FROM information_schema.columns WHERE table_schema = 'identity' AND table_name = 'player' AND column_name = 'is_test_account'"));
    }

    /// <summary>The command's run as the worker makes it: its exit code, and its answer — the LAST line it printed.</summary>
    private static async Task<(JsonElement Answer, int ExitCode)> RunAsync(TestAccountMark mark, string username)
    {
        await using var output = new StringWriter();
        var code = await mark.RunAsync(username, output, Ct);
        var lines = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        // One line: nothing but the answer is printed.
        return (JsonDocument.Parse(Assert.Single(lines)).RootElement.Clone(), code);
    }

    private static async Task<List<long>> MarkedAsync(TestDatabase db)
    {
        await using var command = db.Admin.CreateCommand("SELECT id FROM identity.player WHERE is_test_account ORDER BY id");
        var marked = new List<long>();
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            marked.Add(reader.GetInt64(0));
        }

        return marked;
    }

    private static async Task<PostgresException?> FailureAsync(NpgsqlDataSource source, string sql)
    {
        try
        {
            await using var command = source.CreateCommand(sql);
            await command.ExecuteNonQueryAsync(Ct);
            return null;
        }
        catch (PostgresException ex)
        {
            return ex;
        }
    }

    /// <summary>The owner renames a player of the test world (user + id) as the harness names its own: no role of a host can.</summary>
    internal static async Task RenameAsync(TestDatabase db, long playerId, string username)
    {
        await using var rename = db.Admin.CreateCommand("UPDATE identity.player SET username = $2 WHERE id = $1");
        rename.Parameters.Add(new NpgsqlParameter { Value = playerId });
        rename.Parameters.Add(new NpgsqlParameter { Value = username });
        Assert.Equal(1, await rename.ExecuteNonQueryAsync(Ct));
    }

    /// <summary>A harness player (e2e000000501) and another (realplayer1), as sign-up leaves their rows.</summary>
    private static async Task PlayersAsync(TestDatabase db)
    {
        await using var insert = db.Admin.CreateCommand(
            """
            INSERT INTO identity.player (id, kind, username, display_name, password_hash, invite_code, referral_path)
            VALUES (501, 1, 'e2e000000501', 'harnessshow', 'AQAAAAIAAYagAAAAEPlaceholderHashForHarnessTests==', 'harnessa', '501'),
                   (502, 1, 'realplayer1', 'realshow01', 'AQAAAAIAAYagAAAAEPlaceholderHashForHarnessTests==', 'reaxpyab', '502')
            """);
        await insert.ExecuteNonQueryAsync(Ct);
    }
}
