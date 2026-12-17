using Games.TamHoa;
using Npgsql;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.TamHoa;

/// <summary>
/// What V790 declares must hold for Tam Hoa's rounds whatever the code does (docs/cong/go88/HOP-DONG-TAM-HOA.md §7, §8), checked on real
/// PostgreSQL through the RUNTIME role (platform_app), as the hosts write: the game brought in closed with its own escrow kind and its pool,
/// one live round, a commitment written at the open that hashes the drawn result and never changes, a shown result with its source and the
/// jackpot's reels written by the close alone, a round of the draw showing the draw (a steered one carries its mark), the reels' four coins
/// only on a round whose ask popped, bets and positions only while the round is open, a bet of one gate taken once under its request.
/// Rounds are opened by SQL here, so the tests stand apart from the store's code; the hash comes from Games.TamHoa.Commitment, whose own
/// tests pin it to vectors computed apart.
/// </summary>
public sealed class TamHoaSchemaTests(PostgresFixture fixture)
{
    private const short GameId = 602;

    private const string Key = "aZ09bY18cX27dW36eV45fU54gT63hS72";

    private const string Reels = "ARRAY[1,2,4,1]::smallint[]";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_game_comes_in_closed_with_its_lease_its_own_escrow_kind_and_its_pool()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {GameId}"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.lease WHERE game_id = {GameId}"));
        Assert.Equal("tam_hoa_round_escrow", await db.ScalarAsync<string>("SELECT name FROM ledger.account_kind WHERE code = 78"));
        Assert.False(await db.ScalarAsync<bool>("SELECT allow_negative OR singleton FROM ledger.account_kind WHERE code = 78"));
        Assert.Equal(
            "5000000/5000000/100/",
            await db.ScalarAsync<string>($"SELECT amount || '/' || seed || '/' || contribution_bps || '/' || coalesce(cap::text, '') FROM game.jackpot_pool WHERE game_id = {GameId}"));
    }

    [Fact]
    public async Task One_round_is_live_at_a_time_and_a_number_once_used_is_never_used_again()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var round = await OpenAsync(db, counter: 1);

        await AssertRefusedAsync(db, PostgresErrorCodes.UniqueViolation, OpenSql(counter: 2));
        await ExecuteAsync(db, $"UPDATE game.tamhoa_round SET status = 5, closed_at = now() WHERE id = {round}");
        await ExecuteAsync(db, $"UPDATE game.tamhoa_round SET status = 4, voided_at = now() WHERE id = {round}");

        await AssertRefusedAsync(db, PostgresErrorCodes.UniqueViolation, OpenSql(counter: 1));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, OpenSql(counter: 0, md5: "'" + new string('0', 64) + "'"));
        await OpenAsync(db, counter: 2);
    }

    /// <summary>🔴 The published hash is SHA-256 of the string that names the DRAWN result: no round opens with any other.</summary>
    [Fact]
    public async Task A_round_opens_only_with_the_hash_of_its_drawn_result_and_its_key()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        // The hash of another result, of another number, of another key, in upper case: each refused.
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, OpenSql(counter: 1, drawn: 2, md5: Quoted(Commitment.Of(1, 3, Key))));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, OpenSql(counter: 1, drawn: 2, md5: Quoted(Commitment.Of(2, 2, Key))));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, OpenSql(counter: 1, drawn: 2, md5: Quoted(Commitment.Of(1, 2, "0" + Key[1..]))));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, OpenSql(counter: 1, drawn: 2, md5: Quoted(Commitment.Of(1, 2, Key).ToUpperInvariant())));
        // A key that is not 32 of [0-9A-Za-z], a draw out of 1..3 — even with their own hash.
        foreach (var key in new[] { Key[1..], Key + "x", Key[1..] + "_", Key[1..] + "}" })
        {
            await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, OpenSql(counter: 1, drawn: 2, key: key, md5: Quoted(Sha256($"#1{{2}}{key}"))));
        }

        foreach (var drawn in new[] { 0, 4 })
        {
            await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, OpenSql(counter: 1, drawn: drawn, md5: Quoted(Sha256($"#1{{{drawn}}}{Key}"))));
        }

        var round = await OpenAsync(db, counter: 1, drawn: 2);
        Assert.Equal(
            $"2/{Key}/{Commitment.Of(1, 2, Key)}",
            await db.ScalarAsync<string>($"SELECT drawn || '/' || result_key || '/' || md5 FROM game.tamhoa_round WHERE id = {round}"));
    }

    /// <summary>🔴 The commitment never changes: the runtime role cannot write it after the open, and the trigger refuses even the owner.</summary>
    [Fact]
    public async Task The_commitment_never_changes_after_the_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var round = await OpenAsync(db, counter: 1, drawn: 2);

        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"UPDATE game.tamhoa_round SET drawn = 3 WHERE id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"UPDATE game.tamhoa_round SET result_key = '{Key.ToUpperInvariant()}' WHERE id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"UPDATE game.tamhoa_round SET md5 = '{Commitment.Of(1, 3, Key)}' WHERE id = {round}");
        // The owner, with a matching hash and inside a close: still refused.
        await AssertAdminRefusedAsync(
            db, "GAM02",
            $"UPDATE game.tamhoa_round SET status = 2, closed_at = now(), result = 3, result_source = 1, reels = {Reels}, drawn = 3, md5 = '{Commitment.Of(1, 3, Key)}' WHERE id = {round}");
    }

    [Fact]
    public async Task An_open_round_has_no_result_and_the_close_writes_the_result_its_source_and_four_reels()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var round = await OpenAsync(db, counter: 1, drawn: 2);
        string Close(string result, string source, string reels) =>
            $"UPDATE game.tamhoa_round SET status = 2, closed_at = now(), result = {result}, result_source = {source}, reels = {reels} WHERE id = {round}";

        // Not a transition: an open round gets no result by itself; a close without all three is none.
        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.tamhoa_round SET reels = {Reels} WHERE id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Close("2", "1", "NULL"));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Close("2", "NULL", Reels));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Close("NULL", "1", Reels));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Close("0", "2", Reels));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Close("4", "2", Reels));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Close("2", "0", Reels));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Close("2", "5", Reels));
        foreach (var wrong in new[]
                 {
                     "ARRAY[1,2,4]::smallint[]", "ARRAY[1,2,4,1,2]::smallint[]", "ARRAY[1,2,4,NULL]::smallint[]", "ARRAY[0,2,4,1]::smallint[]",
                     "ARRAY[1,2,5,1]::smallint[]", "'[0:3]={1,2,4,1}'::smallint[]", "ARRAY[[1,2],[4,1]]::smallint[]",
                 })
        {
            await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Close("2", "1", wrong));
        }

        // Frozen to be refunded, it never had a result: only the close writes one (the trigger answers before the CHECK would).
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.tamhoa_round SET status = 5, closed_at = now(), result = 2, result_source = 1, reels = {Reels} WHERE id = {round}");

        await ExecuteAsync(db, Close("2", "1", Reels));
        Assert.Equal("2/1/{1,2,4,1}", await db.ScalarAsync<string>($"SELECT result || '/' || result_source || '/' || reels::text FROM game.tamhoa_round WHERE id = {round}"));
    }

    /// <summary>
    /// 🔴 The lead's condition (2026-12-17): a steered round is MARKED, never inferred. A round marked as the draw shows the draw; a result
    /// any lever laid carries that lever's mark — even when it lands on the draw.
    /// </summary>
    [Theory]
    [InlineData(1, 2, true)]
    [InlineData(1, 1, false)]
    [InlineData(1, 3, false)]
    [InlineData(2, 1, true)]
    [InlineData(2, 2, true)]
    [InlineData(3, 3, true)]
    [InlineData(3, 2, true)]
    public async Task A_round_of_the_draw_shows_the_draw_and_any_other_result_carries_its_levers_mark(short source, short result, bool taken)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var round = await OpenAsync(db, counter: 1, drawn: 2);
        var close = $"UPDATE game.tamhoa_round SET status = 2, closed_at = now(), result = {result}, result_source = {source}, reels = {Reels} WHERE id = {round}";

        if (taken)
        {
            await ExecuteAsync(db, close);
            Assert.Equal(source, await db.ScalarAsync<short>($"SELECT result_source FROM game.tamhoa_round WHERE id = {round}"));
        }
        else
        {
            await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, close);
        }
    }

    [Fact]
    public async Task The_result_its_source_the_reels_the_number_and_the_schedule_never_change_once_closed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var round = await OpenAsync(db, counter: 1, drawn: 2);
        await ExecuteAsync(db, $"UPDATE game.tamhoa_round SET status = 2, closed_at = now(), result = 1, result_source = 2, reels = {Reels} WHERE id = {round}");

        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.tamhoa_round SET reels = ARRAY[2,2,2,1]::smallint[] WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.tamhoa_round SET status = 3, settled_at = now(), result = 2 WHERE id = {round}");
        // 🔴 Unmarking a steered round after the close: refused.
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.tamhoa_round SET status = 3, settled_at = now(), result = 2, result_source = 1 WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.tamhoa_round SET status = 3, settled_at = now(), result_source = 3 WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.tamhoa_round SET status = 3, settled_at = now(), reels = ARRAY[2,2,2,1]::smallint[] WHERE id = {round}");
        // The schedule and the number are not even the runtime role's to write.
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"UPDATE game.tamhoa_round SET ends_at = ends_at + interval '5 s' WHERE id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"UPDATE game.tamhoa_round SET counter = 2 WHERE id = {round}");
        await AssertAdminRefusedAsync(db, "GAM02", $"UPDATE game.tamhoa_round SET status = 3, settled_at = now(), ends_at = ends_at + interval '5 s' WHERE id = {round}");
        // Settled once, it moves no more.
        await ExecuteAsync(db, $"UPDATE game.tamhoa_round SET status = 3, settled_at = now() WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.tamhoa_round SET status = 3, settled_at = now() WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.tamhoa_round SET status = 4, settled_at = NULL, voided_at = now() WHERE id = {round}");
    }

    /// <summary>
    /// 🔴 The reels' four coins are the jackpot's: the runtime role marks a round popped only when its ask popped in the close's own
    /// transaction, and a popped ask's round closes on nothing else; a fair round's reels never agree.
    /// </summary>
    [Fact]
    public async Task A_round_closes_popped_exactly_when_its_ask_popped_on_its_gate()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var round = await OpenAsync(db, counter: 1, drawn: 2);
        string Close(int result, int source, string reels) =>
            $"UPDATE game.tamhoa_round SET status = 2, closed_at = now(), result = {result}, result_source = {source}, reels = {reels} WHERE id = {round}";
        const string coins = "ARRAY[3,3,3,3]::smallint[]";

        // No ask: four agreeing reels are refused on any round not marked popped, and no round is marked popped.
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Close(3, 2, coins));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Close(2, 1, "ARRAY[2,2,2,2]::smallint[]"));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Close(2, 1, "ARRAY[4,4,4,4]::smallint[]"));
        await AssertRefusedAsync(db, "GAM02", Close(3, 4, coins));
        // An ask still waiting is no pop.
        var ask = await AskAsync(db, round);
        await AssertRefusedAsync(db, "GAM02", Close(3, 4, coins));

        await AdminAsync(db, $"UPDATE game.jackpot_pop SET status = 2, decided_at = now(), amount = 5000000, results = {coins} WHERE id = {ask}");
        // Popped: the round cannot close unmarked, nor marked with reels that do not agree or agree on another gate.
        await AssertRefusedAsync(db, "GAM02", Close(2, 1, Reels));
        await AssertRefusedAsync(db, "GAM02", Close(3, 2, Reels));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Close(3, 4, Reels));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, Close(2, 4, coins));
        await ExecuteAsync(db, Close(3, 4, coins));
        Assert.Equal("3/4/{3,3,3,3}", await db.ScalarAsync<string>($"SELECT result || '/' || result_source || '/' || reels::text FROM game.tamhoa_round WHERE id = {round}"));
    }

    /// <summary>The second guard behind the store's own check: once the round is closed, the database takes no bet or position for it.</summary>
    [Fact]
    public async Task Bets_and_positions_are_written_only_while_the_round_is_open_and_a_return_once_a_whole_2940_at_most_2_94_stakes()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(100_000, Ct);
        var late = await new TaiXiuWorld(db).PlayerAsync(100_000, Ct);
        var round = await OpenAsync(db, counter: 1);
        await ExecuteAsync(db, $"INSERT INTO game.tamhoa_round_player (round_id, player_id, stake) VALUES ({round}, {player.Id}, 1000)");
        await ExecuteAsync(db, BetSql(round, player));
        await ExecuteAsync(db, $"UPDATE game.tamhoa_round_player SET stake = stake + 1000 WHERE round_id = {round} AND player_id = {player.Id}");
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.tamhoa_round_player SET stake = stake WHERE round_id = {round} AND player_id = {player.Id}");
        await ExecuteAsync(db, $"UPDATE game.tamhoa_round SET status = 2, closed_at = now(), result = 2, result_source = 1, reels = {Reels} WHERE id = {round}");

        await AssertRefusedAsync(db, "GAM03", BetSql(round, player));
        await AssertRefusedAsync(db, "GAM03", $"INSERT INTO game.tamhoa_round_player (round_id, player_id, stake) VALUES ({round}, {late.Id}, 1000)");
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.tamhoa_round_player SET stake = stake + 1000 WHERE round_id = {round} AND player_id = {player.Id}");
        // The return only once the round is settled, with the stake as it was, at most 2.94 times it and a whole 2,940; then never again.
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.tamhoa_round_player SET returned = 0 WHERE round_id = {round} AND player_id = {player.Id}");
        await ExecuteAsync(db, $"UPDATE game.tamhoa_round SET status = 3, settled_at = now() WHERE id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, $"UPDATE game.tamhoa_round_player SET returned = 8820 WHERE round_id = {round} AND player_id = {player.Id}");
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, $"UPDATE game.tamhoa_round_player SET returned = 3000 WHERE round_id = {round} AND player_id = {player.Id}");
        await ExecuteAsync(db, $"UPDATE game.tamhoa_round_player SET returned = 5880 WHERE round_id = {round} AND player_id = {player.Id}");
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.tamhoa_round_player SET returned = 0 WHERE round_id = {round} AND player_id = {player.Id}");
    }

    [Fact]
    public async Task A_bet_is_one_gate_of_1_to_3_and_whole_thousands_up_to_100000000_each_gate_once_a_request_and_never_changed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(100_000, Ct);
        var round = await OpenAsync(db, counter: 1);
        await ExecuteAsync(db, $"INSERT INTO game.tamhoa_round_player (round_id, player_id, stake) VALUES ({round}, {player.Id}, 1000)");

        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, BetSql(round, player, gate: 0));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, BetSql(round, player, gate: 4));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, BetSql(round, player, amount: 999));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, BetSql(round, player, amount: 1_500));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, BetSql(round, player, amount: 100_001_000));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, $"UPDATE game.tamhoa_round_player SET stake = 300001000 WHERE round_id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, $"UPDATE game.tamhoa_round_player SET stake = 2500 WHERE round_id = {round}");

        const string request = "'00000000-0000-0000-0000-000000000602'";
        await ExecuteAsync(db, BetSql(round, player, gate: 1, request: request));
        await ExecuteAsync(db, BetSql(round, player, gate: 3, amount: 100_000_000, request: request));
        await AssertRefusedAsync(db, PostgresErrorCodes.UniqueViolation, BetSql(round, player, gate: 3, request: request));
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"UPDATE game.tamhoa_bet SET amount = 2000 WHERE round_id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"DELETE FROM game.tamhoa_bet WHERE round_id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"DELETE FROM game.tamhoa_round WHERE id = {round}");
        // A bet without its player's position in the round is none.
        var stranger = await new TaiXiuWorld(db).PlayerAsync(100_000, Ct);
        await AssertRefusedAsync(db, PostgresErrorCodes.ForeignKeyViolation, BetSql(round, stranger));
    }

    [Fact]
    public async Task One_set_result_waits_per_game_and_it_is_a_gate_of_1_to_3()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        static string Set(int result) =>
            $"INSERT INTO game.tamhoa_result_override (game_id, result, created_by) VALUES ({GameId}, {result}, 'admin:owner')";

        foreach (var wrong in new[] { 0, 4 })
        {
            await using var command = db.Admin.CreateCommand(Set(wrong));
            Assert.Equal(PostgresErrorCodes.CheckViolation, (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct))).SqlState);
        }

        await AdminAsync(db, Set(3));
        await using var again = db.Admin.CreateCommand(Set(1));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, (await Assert.ThrowsAsync<PostgresException>(() => again.ExecuteNonQueryAsync(Ct))).SqlState);
    }

    private static string Quoted(string text) => $"'{text}'";

    private static string Sha256(string text) => Commitment.HashOf(text);

    private static string OpenSql(long counter, int drawn = 2, string key = Key, string? md5 = null) =>
        $"""
        INSERT INTO game.tamhoa_round (game_id, counter, opens_at, closes_at, settles_at, ends_at, drawn, result_key, md5)
        VALUES ({GameId}, {counter}, now(), now() + interval '10 s', now() + interval '15 s', now() + interval '43 s',
                {drawn}, '{key}', {md5 ?? Quoted(Commitment.Of(counter, drawn, key))})
        RETURNING id
        """;

    private static string BetSql(long round, TestPlayer player, int gate = 1, long amount = 1_000, string request = "gen_random_uuid()") =>
        $"""
        INSERT INTO game.tamhoa_bet (request_id, round_id, player_id, login_id, gate, amount)
        VALUES ({request}, {round}, {player.Id}, {player.LoginId}, {gate}, {amount})
        """;

    private static async Task<long> OpenAsync(TestDatabase db, long counter, int drawn = 2)
    {
        await using var command = db.App.CreateCommand(OpenSql(counter, drawn));
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task<long> AskAsync(TestDatabase db, long round)
    {
        await using var command = db.Admin.CreateCommand(
            $"INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, status) VALUES ({GameId}, {round}, 1, 3, now(), 'admin:owner', 1) RETURNING id");
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task ExecuteAsync(TestDatabase db, string statement)
    {
        await using var command = db.App.CreateCommand(statement);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task AdminAsync(TestDatabase db, string statement)
    {
        await using var command = db.Admin.CreateCommand(statement);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task AssertRefusedAsync(TestDatabase db, string sqlState, string statement)
    {
        await using var command = db.App.CreateCommand(statement);
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        Assert.Equal(sqlState, error.SqlState);
    }

    private static async Task AssertAdminRefusedAsync(TestDatabase db, string sqlState, string statement)
    {
        await using var command = db.Admin.CreateCommand(statement);
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct));
        Assert.Equal(sqlState, error.SqlState);
    }
}
