using Npgsql;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.RongHo;

/// <summary>
/// What V100 declares must hold for Rồng Hổ's rounds whatever the code does (docs/THIET-KE-RONG-HO.md §4), checked on real
/// PostgreSQL through the RUNTIME role (platform_app), as the family's store writes: the round escrow kind, one live round, the
/// cards and gems changing only at the close, the schedule never, bets only while the round is open, gates 1..7.
/// </summary>
public sealed class RongHoSchemaTests(PostgresFixture fixture)
{
    private const short GameId = 507;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_round_escrow_kind_is_declared_and_never_negative()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.Equal("rong_ho_round_escrow", await db.ScalarAsync<string>("SELECT name FROM ledger.account_kind WHERE code = 25"));
        Assert.False(await db.ScalarAsync<bool>("SELECT allow_negative FROM ledger.account_kind WHERE code = 25"));
    }

    [Fact]
    public async Task Only_one_round_of_the_game_is_live_at_a_time()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await OpenAsync(db, gn: 1);

        var second = await Assert.ThrowsAsync<PostgresException>(() => OpenAsync(db, gn: 2));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, second.SqlState);
        Assert.Equal("uq_rongho_round_live", second.ConstraintName);
    }

    [Fact]
    public async Task The_cards_and_gems_change_only_at_the_close()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var id = await OpenAsync(db, gn: 1);

        // Every UPDATE is a transition: rewriting the cards of an open round without closing it is no transition at all.
        Assert.Equal("GAM01", (await Refused(db, $"UPDATE game.rongho_round SET dragon_card = 5 WHERE id = {id}")).SqlState);
        // Nor may the round be voided with other cards: only the close lays them.
        Assert.Equal("GAM02", (await Refused(db, $"UPDATE game.rongho_round SET status = 5, closed_at = now(), dragon_card = 5 WHERE id = {id}")).SqlState);

        // The close may lay other cards and gems (a forced result, a pop).
        await ExecuteAsync(db, $"UPDATE game.rongho_round SET status = 2, closed_at = now(), dragon_card = 51, tiger_card = 0, gem1 = 4, gem2 = 4, gem3 = 4, gem4 = 4, gem5 = 4 WHERE id = {id}");

        // Once closed, never again — not at the settlement either.
        Assert.Equal("GAM02", (await Refused(db, $"UPDATE game.rongho_round SET status = 3, settled_at = now(), gem5 = 1 WHERE id = {id}")).SqlState);
        Assert.Equal("GAM02", (await Refused(db, $"UPDATE game.rongho_round SET status = 3, settled_at = now(), tiger_card = 1 WHERE id = {id}")).SqlState);
        await ExecuteAsync(db, $"UPDATE game.rongho_round SET status = 3, settled_at = now() WHERE id = {id}");
        Assert.Equal(51L, await db.ScalarAsync<long>($"SELECT dragon_card::bigint FROM game.rongho_round WHERE id = {id}"));
    }

    [Fact]
    public async Task The_number_and_the_schedule_never_change_and_only_the_four_transitions_are_taken()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var id = await OpenAsync(db, gn: 1);

        // platform_app may not even name the schedule in an UPDATE: it holds no grant on it.
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"UPDATE game.rongho_round SET ends_at = ends_at + interval '1 second' WHERE id = {id}")).SqlState);
        Assert.Equal("GAM01", (await Refused(db, $"UPDATE game.rongho_round SET status = 3, settled_at = now(), closed_at = now() WHERE id = {id}")).SqlState);
        await ExecuteAsync(db, $"UPDATE game.rongho_round SET status = 5, closed_at = now() WHERE id = {id}");
        Assert.Equal("GAM01", (await Refused(db, $"UPDATE game.rongho_round SET status = 3, settled_at = now() WHERE id = {id}")).SqlState);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"DELETE FROM game.rongho_round WHERE id = {id}")).SqlState);
    }

    [Fact]
    public async Task Bets_gate_totals_and_positions_are_written_only_while_the_round_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(100_000, Ct);
        var id = await OpenAsync(db, gn: 1);
        await ExecuteAsync(db, $"INSERT INTO game.rongho_round_player (round_id, player_id, stake) VALUES ({id}, {player.Id}, 1000)");
        await ExecuteAsync(db, $"INSERT INTO game.rongho_bet (request_id, round_id, player_id, login_id, idx, gate, amount) VALUES (gen_random_uuid(), {id}, {player.Id}, {player.LoginId}, 1, 7, 1000)");
        await ExecuteAsync(db, $"INSERT INTO game.rongho_round_gate (round_id, gate, stake) VALUES ({id}, 7, 1000)");

        await ExecuteAsync(db, $"UPDATE game.rongho_round SET status = 2, closed_at = now() WHERE id = {id}");

        Assert.Equal("GAM03", (await Refused(db, $"INSERT INTO game.rongho_bet (request_id, round_id, player_id, login_id, idx, gate, amount) VALUES (gen_random_uuid(), {id}, {player.Id}, {player.LoginId}, 2, 1, 1000)")).SqlState);
        Assert.Equal("GAM03", (await Refused(db, $"UPDATE game.rongho_round_gate SET stake = 2000 WHERE round_id = {id} AND gate = 7")).SqlState);
        Assert.Equal("GAM03", (await Refused(db, $"UPDATE game.rongho_round_player SET stake = 2000 WHERE round_id = {id}")).SqlState);
        // The result of a position waits for the settlement.
        Assert.Equal("GAM04", (await Refused(db, $"UPDATE game.rongho_round_player SET returned = 0 WHERE round_id = {id}")).SqlState);
    }

    /// <summary>
    /// The tables' own bound is the widest board's, the Ktek bundle's nineteen (V1075). Which gates a version has is its board's to say
    /// (Games.RongHo.IRongHoBoard), and the bet's admission asks it before a row is written.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(20)]
    public async Task A_gate_outside_the_widest_board_is_refused(int gate)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(100_000, Ct);
        var id = await OpenAsync(db, gn: 1);
        await ExecuteAsync(db, $"INSERT INTO game.rongho_round_player (round_id, player_id, stake) VALUES ({id}, {player.Id}, 1000)");

        Assert.Equal(PostgresErrorCodes.CheckViolation, (await Refused(db, $"INSERT INTO game.rongho_bet (request_id, round_id, player_id, login_id, idx, gate, amount) VALUES (gen_random_uuid(), {id}, {player.Id}, {player.LoginId}, 1, {gate}, 1000)")).SqlState);
        Assert.Equal(PostgresErrorCodes.CheckViolation, (await Refused(db, $"INSERT INTO game.rongho_round_gate (round_id, gate, stake) VALUES ({id}, {gate}, 1000)")).SqlState);
    }

    [Theory]
    [InlineData("dragon_card = 52")]
    [InlineData("tiger_card = -1")]
    [InlineData("gem3 = 0")]
    [InlineData("gem1 = 6")]
    public async Task A_card_or_gem_out_of_range_is_refused(string change)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var id = await OpenAsync(db, gn: 1);

        Assert.Equal(PostgresErrorCodes.CheckViolation, (await Refused(db, $"UPDATE game.rongho_round SET status = 2, closed_at = now(), {change} WHERE id = {id}")).SqlState);
    }

    // The CHECKs of an override's choice (V102).
    private static readonly string[] ChoiceChecks = ["ck_rro_choice", "ck_rro_coup_kind", "ck_rro_cards"];

    /// <summary>A round opened now by the runtime role, its schedule the default's (32 s), the Dragon's king of hearts against
    /// the Tiger's nine of spades.</summary>
    /// <summary>
    /// V102: an override names a coup kind OR two cards, never both, never neither, nothing out of range; one pending per
    /// game; the runtime role may not write one, and the admin role may not read the rounds behind the board.
    /// </summary>
    [Theory]
    [InlineData("0, 1, 2")]
    [InlineData("NULL, NULL, NULL")]
    [InlineData("NULL, 3, NULL")]
    [InlineData("5, NULL, NULL")]
    [InlineData("NULL, 52, 0")]
    public async Task An_override_names_a_coup_kind_or_two_cards_and_nothing_else(string choice)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var roundId = await OpenAsync(db, 1);
        await using var insert = db.Admin.CreateCommand(
            $"INSERT INTO game.rongho_result_override (game_id, round_id, coup_kind, dragon_card, tiger_card, created_by) VALUES (507, {roundId}, {choice}, 'admin:tester')");

        var refused = await Assert.ThrowsAsync<PostgresException>(() => insert.ExecuteNonQueryAsync(Ct));
        Assert.Equal("23514", refused.SqlState);
        Assert.Contains(refused.ConstraintName, ChoiceChecks);
    }

    [Fact]
    public async Task One_override_is_pending_per_game_for_its_round_and_only_the_set_function_writes_one()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var roundId = await OpenAsync(db, 1);
        // V104: a pending override names the round it is for.
        await using (var roundless = db.Admin.CreateCommand("INSERT INTO game.rongho_result_override (game_id, coup_kind, created_by) VALUES (507, 4, 'admin:tester')"))
        {
            Assert.Equal("23514", (await Assert.ThrowsAsync<PostgresException>(() => roundless.ExecuteNonQueryAsync(Ct))).SqlState);
        }

        var insert = $"INSERT INTO game.rongho_result_override (game_id, round_id, coup_kind, created_by) VALUES (507, {roundId}, 4, 'admin:tester')";
        await using (var first = db.Admin.CreateCommand(insert))
        {
            await first.ExecuteNonQueryAsync(Ct);
        }

        await using (var second = db.Admin.CreateCommand(insert))
        {
            Assert.Equal("23505", (await Assert.ThrowsAsync<PostgresException>(() => second.ExecuteNonQueryAsync(Ct))).SqlState);
        }

        Assert.Equal("42501", (await Refused(db, insert)).SqlState);

        // The admin host writes one only through game.admin_set_rongho_result (V104), and reads no round itself.
        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        await using var write = backoffice.CreateCommand(insert);
        Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => write.ExecuteNonQueryAsync(Ct))).SqlState);
        await using var peek = backoffice.CreateCommand("SELECT count(*) FROM game.rongho_round");
        Assert.Equal("42501", (await Assert.ThrowsAsync<PostgresException>(() => peek.ExecuteScalarAsync(Ct))).SqlState);
    }

    /// <summary>
    /// V104: an override only ever leaves pending (1 -> 2, 1 -> 3); the admin role's UPDATE of status cannot bring a cancelled one
    /// back past the set function's checks (the review of 2026-10-29).
    /// </summary>
    [Fact]
    public async Task A_cancelled_override_is_never_pending_again()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var roundId = await OpenAsync(db, 1);
        await using (var insert = db.Admin.CreateCommand($"INSERT INTO game.rongho_result_override (game_id, round_id, coup_kind, created_by) VALUES (507, {roundId}, 4, 'admin:tester')"))
        {
            await insert.ExecuteNonQueryAsync(Ct);
        }

        await using var backoffice = NpgsqlDataSource.Create(PostgresFixture.AsBackofficeRole(db.AppConnectionString));
        await using (var cancel = backoffice.CreateCommand("UPDATE game.rongho_result_override SET status = 3, reason = 'Admin huỷ lệnh.' WHERE status = 1"))
        {
            Assert.Equal(1, await cancel.ExecuteNonQueryAsync(Ct));
        }

        await using var revive = backoffice.CreateCommand("UPDATE game.rongho_result_override SET status = 1, reason = NULL WHERE status = 3");
        Assert.Equal("GAM01", (await Assert.ThrowsAsync<PostgresException>(() => revive.ExecuteNonQueryAsync(Ct))).SqlState);
    }

    private static async Task<long> OpenAsync(TestDatabase db, long gn)
    {
        await using var command = db.App.CreateCommand(
            $"""
            INSERT INTO game.rongho_round (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                           dragon_card, tiger_card, gem1, gem2, gem3, gem4, gem5)
            VALUES ({GameId}, {gn}, 1000, now(), now() + interval '2.5 s', now() + interval '20 s', now() + interval '20.5 s',
                    now() + interval '24.5 s', now() + interval '32 s', 51, 32, 1, 2, 3, 4, 5)
            RETURNING id
            """);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task ExecuteAsync(TestDatabase db, string sql)
    {
        await using var command = db.App.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static Task<PostgresException> Refused(TestDatabase db, string sql) =>
        Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(db, sql));
}
