using Games.Baccarat;
using Npgsql;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Baccarat;

/// <summary>
/// What V150 declares must hold for Baccarat's rounds whatever the code does (docs/THIET-KE-BACCARAT.md §4.3), checked on
/// real PostgreSQL through the RUNTIME role (platform_app), as the hosts write: the game brought in closed, one live round,
/// the MD5 the client is shown being the coup's until a close steers it, the coup changing only in a steering close, the
/// schedule up to the reveal never, two or three cards a hand, bets only while the round is open, gates 1..5, whole chips.
/// </summary>
public sealed class BaccaratSchemaTests(PostgresFixture fixture)
{
    private const short GameId = 420;

    // Player 4♥ 5♦ (9, a natural) against Banker K♠ 7♣ (7): nobody draws.
    private static readonly Coup Natural = BaccaratWorld.Deal("4h 5d", "Ks 7c");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_game_comes_in_closed_with_its_lease_and_its_escrow_kind()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {GameId}"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.lease WHERE game_id = {GameId}"));
        Assert.Equal("baccarat_round_escrow", await db.ScalarAsync<string>("SELECT name FROM ledger.account_kind WHERE code = 24"));
        Assert.False(await db.ScalarAsync<bool>("SELECT allow_negative FROM ledger.account_kind WHERE code = 24"));
    }

    [Fact]
    public async Task Only_one_round_of_the_game_is_live_at_a_time()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await OpenAsync(db, gn: 1);

        var second = await Assert.ThrowsAsync<PostgresException>(() => OpenAsync(db, gn: 2));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, second.SqlState);
        Assert.Equal("uq_baccarat_round_live", second.ConstraintName);
    }

    /// <summary>The client's own check, in the database: the MD5 opens with keyR written into the key after its keyI-th character.</summary>
    [Fact]
    public async Task A_round_whose_md5_is_not_its_coup_written_into_its_key_is_refused()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var other = Commitment.Md5Of(BaccaratWorld.Deal("4h 5d", "Ks 8c"), BaccaratWorld.Key, BaccaratWorld.KeyIndex);
        var shifted = Commitment.Md5Of(Natural, BaccaratWorld.Key, BaccaratWorld.KeyIndex + 1);

        foreach (var md5 in new[] { other, shifted })
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() => OpenAsync(db, gn: 1, md5: md5));
            Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
            Assert.Equal("ck_baccarat_round_commitment", refused.ConstraintName);
        }

        await OpenAsync(db, gn: 1);
    }

    [Fact]
    public async Task The_coup_changes_only_in_a_close_that_steers_the_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var id = await OpenAsync(db, gn: 1);

        // Every UPDATE is a transition: rewriting the coup of an open round without closing it is no transition at all.
        Assert.Equal("GAM01", (await Refused(db, $"UPDATE game.baccarat_round SET banker_cards = '{{12,7}}' WHERE id = {id}")).SqlState);
        // Nor may the round be voided with another coup; nor closed with one without marking it steered.
        Assert.Equal("GAM02", (await Refused(db, $"UPDATE game.baccarat_round SET status = 5, closed_at = now(), steered = true, banker_cards = '{{12,7}}' WHERE id = {id}")).SqlState);
        Assert.Equal("GAM02", (await Refused(db, $"UPDATE game.baccarat_round SET status = 2, closed_at = now(), banker_cards = '{{12,7}}' WHERE id = {id}")).SqlState);

        // The steering close lays another coup — the Banker's K♥ 8♦... any shape the CHECKs allow — and the times it needs.
        await ExecuteAsync(db, $"UPDATE game.baccarat_round SET status = 2, closed_at = now(), steered = true, banker_cards = '{{12,20}}', settles_at = settles_at + interval '3 s', ends_at = ends_at + interval '3 s' WHERE id = {id}");

        // Once closed, never again — not at the settlement either — and a steered round stays steered.
        Assert.Equal("GAM02", (await Refused(db, $"UPDATE game.baccarat_round SET status = 3, settled_at = now(), player_cards = '{{3,4}}' WHERE id = {id}")).SqlState);
        Assert.Equal("GAM02", (await Refused(db, $"UPDATE game.baccarat_round SET status = 3, settled_at = now(), steered = false WHERE id = {id}")).SqlState);
        Assert.Equal("GAM02", (await Refused(db, $"UPDATE game.baccarat_round SET status = 3, settled_at = now(), ends_at = ends_at + interval '1 s' WHERE id = {id}")).SqlState);
        await ExecuteAsync(db, $"UPDATE game.baccarat_round SET status = 3, settled_at = now() WHERE id = {id}");
        Assert.Equal("{12,20}", await db.ScalarAsync<string>($"SELECT banker_cards::text FROM game.baccarat_round WHERE id = {id}"));
    }

    [Fact]
    public async Task The_number_the_schedule_to_the_reveal_and_the_commitment_never_change_and_only_the_four_transitions_are_taken()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var id = await OpenAsync(db, gn: 1);

        // platform_app may not even name what decides the bets in an UPDATE: it holds no grant on it.
        foreach (var change in new[] { "closes_at = closes_at + interval '1 second'", "md5 = md5", "result_key = result_key", "key_index = 0", "gn = 2" })
        {
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"UPDATE game.baccarat_round SET {change} WHERE id = {id}")).SqlState);
        }

        // Nor may a round be inserted steered: the open has no grant on the mark.
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, Insert(gn: 9, Commitment.Md5Of(Natural, BaccaratWorld.Key, BaccaratWorld.KeyIndex), steered: true))).SqlState);

        Assert.Equal("GAM01", (await Refused(db, $"UPDATE game.baccarat_round SET status = 3, settled_at = now(), closed_at = now() WHERE id = {id}")).SqlState);
        await ExecuteAsync(db, $"UPDATE game.baccarat_round SET status = 5, closed_at = now() WHERE id = {id}");
        Assert.Equal("GAM01", (await Refused(db, $"UPDATE game.baccarat_round SET status = 3, settled_at = now() WHERE id = {id}")).SqlState);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, (await Refused(db, $"DELETE FROM game.baccarat_round WHERE id = {id}")).SqlState);
    }

    [Fact]
    public async Task Bets_gate_totals_and_positions_are_written_only_while_the_round_is_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(100_000, Ct);
        var id = await OpenAsync(db, gn: 1);
        await ExecuteAsync(db, $"INSERT INTO game.baccarat_round_player (round_id, player_id, stake) VALUES ({id}, {player.Id}, 1000)");
        await ExecuteAsync(db, $"INSERT INTO game.baccarat_bet (request_id, round_id, player_id, login_id, idx, gate, amount) VALUES (gen_random_uuid(), {id}, {player.Id}, {player.LoginId}, 1, 5, 1000)");
        await ExecuteAsync(db, $"INSERT INTO game.baccarat_round_gate (round_id, gate, stake) VALUES ({id}, 5, 1000)");

        // The same (round, player, idx, gate) once only: the key a resent request meets.
        var twice = await Refused(db, $"INSERT INTO game.baccarat_bet (request_id, round_id, player_id, login_id, idx, gate, amount) VALUES (gen_random_uuid(), {id}, {player.Id}, {player.LoginId}, 1, 5, 1000)");
        Assert.Equal(PostgresErrorCodes.UniqueViolation, twice.SqlState);
        Assert.Equal("uq_baccarat_bet_request_gate", twice.ConstraintName);

        await ExecuteAsync(db, $"UPDATE game.baccarat_round SET status = 2, closed_at = now() WHERE id = {id}");

        Assert.Equal("GAM03", (await Refused(db, $"INSERT INTO game.baccarat_bet (request_id, round_id, player_id, login_id, idx, gate, amount) VALUES (gen_random_uuid(), {id}, {player.Id}, {player.LoginId}, 2, 1, 1000)")).SqlState);
        Assert.Equal("GAM03", (await Refused(db, $"UPDATE game.baccarat_round_gate SET stake = 2000 WHERE round_id = {id} AND gate = 5")).SqlState);
        Assert.Equal("GAM03", (await Refused(db, $"UPDATE game.baccarat_round_player SET stake = 2000 WHERE round_id = {id}")).SqlState);
        // The result of a position waits for the settlement.
        Assert.Equal("GAM04", (await Refused(db, $"UPDATE game.baccarat_round_player SET returned = 0 WHERE round_id = {id}")).SqlState);
    }

    [Theory]
    [InlineData(0, 1000)]
    [InlineData(6, 1000)]
    [InlineData(1, 1500)]
    [InlineData(1, 999)]
    public async Task A_gate_outside_one_to_five_or_an_amount_that_is_not_whole_chips_is_refused(int gate, long amount)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(100_000, Ct);
        var id = await OpenAsync(db, gn: 1);
        await ExecuteAsync(db, $"INSERT INTO game.baccarat_round_player (round_id, player_id, stake) VALUES ({id}, {player.Id}, 2000)");

        Assert.Equal(PostgresErrorCodes.CheckViolation, (await Refused(db, $"INSERT INTO game.baccarat_bet (request_id, round_id, player_id, login_id, idx, gate, amount) VALUES (gen_random_uuid(), {id}, {player.Id}, {player.LoginId}, 1, {gate}, {amount})")).SqlState);
    }

    [Theory]
    [InlineData("'{12,52}'")]
    [InlineData("'{-1,3}'")]
    [InlineData("'{12}'")]
    [InlineData("'{1,2,3,4}'")]
    [InlineData("'{12,NULL}'")]
    [InlineData("'{{1,2},{3,4}}'")]
    public async Task A_hand_that_is_not_two_or_three_cards_of_0_to_51_is_refused(string hand)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var id = await OpenAsync(db, gn: 1);

        var refused = await Refused(db, $"UPDATE game.baccarat_round SET status = 2, closed_at = now(), steered = true, banker_cards = {hand} WHERE id = {id}");
        Assert.Equal(PostgresErrorCodes.CheckViolation, refused.SqlState);
        Assert.Equal("ck_baccarat_round_cards", refused.ConstraintName);
    }

    [Fact]
    public async Task A_pending_set_result_is_one_per_game()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        await db.ScalarAsync<long>($"INSERT INTO game.baccarat_result_override (game_id, winner, player_pair, banker_pair, created_by) VALUES ({GameId}, 3, false, true, 'admin:tester') RETURNING id");

        var second = await Assert.ThrowsAsync<PostgresException>(
            () => db.ScalarAsync<long>($"INSERT INTO game.baccarat_result_override (game_id, winner, player_pair, banker_pair, created_by) VALUES ({GameId}, 1, false, false, 'admin:tester') RETURNING id"));
        Assert.Equal("uq_baccarat_result_override_pending", second.ConstraintName);
        var winner = await Assert.ThrowsAsync<PostgresException>(
            () => db.ScalarAsync<long>("INSERT INTO game.baccarat_result_override (game_id, winner, player_pair, banker_pair, created_by) VALUES (999, 4, false, false, 'admin:tester') RETURNING id"));
        Assert.Equal("ck_bacro_winner", winner.ConstraintName);
    }

    /// <summary>A round opened now by the runtime role, its schedule 31 s, <see cref="Natural"/> its coup.</summary>
    private static async Task<long> OpenAsync(TestDatabase db, long gn, string? md5 = null)
    {
        await using var command = db.App.CreateCommand(Insert(gn, md5 ?? Commitment.Md5Of(Natural, BaccaratWorld.Key, BaccaratWorld.KeyIndex)) + " RETURNING id");
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static string Insert(long gn, string md5, bool steered = false)
    {
        var player = "{" + string.Join(',', Natural.Player.Select(card => card.Code)) + "}";
        var banker = "{" + string.Join(',', Natural.Banker.Select(card => card.Code)) + "}";
        return $$"""
            INSERT INTO game.baccarat_round (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                             player_cards, banker_cards, result_key, key_index, md5{{(steered ? ", steered" : "")}})
            VALUES ({{GameId}}, {{gn}}, 1000, now(), now() + interval '1 s', now() + interval '21 s', now() + interval '23 s',
                    now() + interval '29 s', now() + interval '31 s', '{{player}}', '{{banker}}', '{{BaccaratWorld.Key}}',
                    {{BaccaratWorld.KeyIndex}}, '{{md5}}'{{(steered ? ", true" : "")}})
            """;
    }

    private static async Task ExecuteAsync(TestDatabase db, string sql)
    {
        await using var command = db.App.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static Task<PostgresException> Refused(TestDatabase db, string sql) =>
        Assert.ThrowsAsync<PostgresException>(() => ExecuteAsync(db, sql));
}
