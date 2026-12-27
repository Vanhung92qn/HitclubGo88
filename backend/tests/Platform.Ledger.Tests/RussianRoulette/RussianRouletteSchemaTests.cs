using Games.RussianRoulette;
using Npgsql;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.RussianRoulette;

/// <summary>
/// What V930 declares must hold for Russian Roulette's rounds whatever the code does (docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md §7, §8),
/// checked on real PostgreSQL through the RUNTIME role (platform_app), as the hosts write: the game brought in closed with its own escrow
/// kind and its pool, one live round, a commitment written at the open that hashes the drawn outcome and never changes, 🔴 the cylinder's
/// invariant on both outcomes, the shown outcome with its source, the jackpot's reels and the show's end written by the close alone, a round
/// of the draw showing the draw (a steered one carries its mark), three agreeing reels only on a round whose ask popped, bets and positions
/// only while the round is open, a bet of one gate taken once under its request. Rounds are opened by SQL here, so the tests stand apart
/// from the store's code; the hash comes from Games.RussianRoulette.Commitment, whose own tests pin it to vectors computed apart.
/// </summary>
public sealed class RussianRouletteSchemaTests(PostgresFixture fixture)
{
    private const short GameId = 611;

    private const string Key = "aZ09bY18cX27dW36eV45fU54gT63hS72";

    /// <summary>Three reels that never agree: a round the jackpot passed by.</summary>
    private const string Reels = "ARRAY[1,2,4]::smallint[]";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_game_comes_in_closed_with_its_lease_its_own_escrow_kind_and_its_pool()
    {
        await using var db = await fixture.CreateDatabaseAsync();

        Assert.False(await db.ScalarAsync<bool>($"SELECT open FROM game.game_switch WHERE game_id = {GameId}"));
        Assert.Equal(1L, await db.ScalarAsync<long>($"SELECT count(*) FROM game.lease WHERE game_id = {GameId}"));
        Assert.Equal("russian_roulette_round_escrow", await db.ScalarAsync<string>("SELECT name FROM ledger.account_kind WHERE code = 83"));
        Assert.False(await db.ScalarAsync<bool>("SELECT allow_negative OR singleton FROM ledger.account_kind WHERE code = 83"));
        Assert.Equal(
            "50000000/50000000/100/",
            await db.ScalarAsync<string>($"SELECT amount || '/' || seed || '/' || contribution_bps || '/' || coalesce(cap::text, '') FROM game.jackpot_pool WHERE game_id = {GameId}"));
    }

    [Fact]
    public async Task One_round_is_live_at_a_time_and_a_number_once_used_is_never_used_again()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var round = await OpenAsync(db, counter: 1);

        await AssertRefusedAsync(db, PostgresErrorCodes.UniqueViolation, OpenSql(counter: 2));
        await ExecuteAsync(db, $"UPDATE game.russianroulette_round SET status = 5, closed_at = now() WHERE id = {round}");
        await ExecuteAsync(db, $"UPDATE game.russianroulette_round SET status = 4, voided_at = now() WHERE id = {round}");

        await AssertRefusedAsync(db, PostgresErrorCodes.UniqueViolation, OpenSql(counter: 1));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, OpenSql(counter: 0, md5: "'" + new string('0', 64) + "'"));
        await OpenAsync(db, counter: 2);
    }

    /// <summary>🔴 The published hash is SHA-256 of the string that names the DRAWN outcome: no round opens with any other.</summary>
    [Fact]
    public async Task A_round_opens_only_with_the_hash_of_its_drawn_outcome_and_its_key()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var drawn = Outcome.Of(Entries.Red, 3);

        // The hash of another outcome, of another number, of another key, in upper case: each refused.
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, OpenSql(1, md5: Quoted(Commitment.Of(1, Outcome.Of(Entries.Red, 5), Key))));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, OpenSql(1, md5: Quoted(Commitment.Of(1, Outcome.Of(Entries.Green, 3), Key))));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, OpenSql(1, md5: Quoted(Commitment.Of(2, drawn, Key))));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, OpenSql(1, md5: Quoted(Commitment.Of(1, drawn, "0" + Key[1..]))));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, OpenSql(1, md5: Quoted(Commitment.Of(1, drawn, Key).ToUpperInvariant())));

        // A key that is not 32 of [0-9A-Za-z] — even with its own hash.
        foreach (var key in new[] { Key[1..], Key + "x", Key[1..] + "_", Key[1..] + "}" })
        {
            await AssertRefusedAsync(
                db, PostgresErrorCodes.CheckViolation, OpenSql(1, key: key, md5: Quoted(Commitment.HashOf($"#1:___[RED - Viên đạn 3]___[{key}]"))));
        }

        // A gunman that is neither 10 nor 11, a chamber out of 1..6 — even with their own hash.
        foreach (var (starter, chamber) in new[] { (9, 3), (12, 3), (10, 0), (10, 7) })
        {
            await AssertRefusedAsync(
                db,
                PostgresErrorCodes.CheckViolation,
                OpenSql(1, starter: starter, chamber: chamber, md5: Quoted(Commitment.HashOf($"#1:___[RED - Viên đạn {chamber}]___[{Key}]"))));
        }

        var round = await OpenAsync(db, counter: 1);
        Assert.Equal(
            $"11/3/{Key}/{Commitment.Of(1, drawn, Key)}",
            await db.ScalarAsync<string>(
                $"SELECT drawn_starter || '/' || drawn_chamber || '/' || result_key || '/' || md5 FROM game.russianroulette_round WHERE id = {round}"));
    }

    /// <summary>🔴 The commitment never changes: the runtime role cannot write it after the open, and the trigger refuses even the owner.</summary>
    [Fact]
    public async Task The_commitment_never_changes_after_the_open()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var round = await OpenAsync(db, counter: 1);
        var other = Outcome.Of(Entries.Red, 5);

        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"UPDATE game.russianroulette_round SET drawn_chamber = 5 WHERE id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"UPDATE game.russianroulette_round SET drawn_starter = 10 WHERE id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"UPDATE game.russianroulette_round SET result_key = '{Key.ToUpperInvariant()}' WHERE id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"UPDATE game.russianroulette_round SET md5 = '{Commitment.Of(1, other, Key)}' WHERE id = {round}");
        // The owner, with a matching hash and inside a close: still refused.
        await AssertAdminRefusedAsync(
            db,
            "GAM02",
            $"UPDATE game.russianroulette_round SET status = 2, closed_at = now(), ends_at = settles_at + interval '28 s', starter = 11, winner = 10, chamber = 5, "
            + $"result_source = 1, reels = {Reels}, drawn_chamber = 5, md5 = '{Commitment.Of(1, other, Key)}' WHERE id = {round}");
    }

    /// <summary>
    /// 🔴 The cylinder's invariant: firing alternates, so the starter is left standing on an even chamber and the other on an odd one. Of the
    /// 2 × 2 × 6 triples the columns could hold, only 12 are a round (contract §1) — on the outcome SHOWN and on the one DRAWN alike.
    /// </summary>
    [Fact]
    public async Task Only_the_twelve_triples_of_the_cylinder_are_a_round()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var round = await OpenAsync(db, counter: 1);

        foreach (var starter in new[] { Entries.Green, Entries.Red })
        {
            for (var chamber = 1; chamber <= 6; chamber++)
            {
                var right = Outcome.Of(starter, chamber).Winner;
                var wrong = Entries.OtherColour(right);
                await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, CloseSql(round, starter, chamber, winner: wrong));
            }
        }

        // The draw too: its columns go in at the open, and the open's own CHECK names the same function.
        await AssertRefusedAsync(
            db,
            PostgresErrorCodes.CheckViolation,
            $"""
            INSERT INTO game.russianroulette_round (game_id, counter, opens_at, closes_at, settles_at, drawn_starter, drawn_chamber, result_key, md5)
            VALUES ({GameId}, 2, now(), now() + interval '17 s', now() + interval '20 s', 11, 9, '{Key}', '{new string('0', 64)}')
            """);

        await ExecuteAsync(db, CloseSql(round, Entries.Red, 3));
        Assert.Equal("11/10/3", await db.ScalarAsync<string>($"SELECT starter || '/' || winner || '/' || chamber FROM game.russianroulette_round WHERE id = {round}"));
    }

    [Fact]
    public async Task An_open_round_has_no_outcome_no_end_and_the_close_writes_the_triple_its_source_three_reels_and_the_end()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var round = await OpenAsync(db, counter: 1);
        Assert.True(await db.ScalarAsync<bool>($"SELECT ends_at IS NULL AND starter IS NULL AND reels IS NULL FROM game.russianroulette_round WHERE id = {round}"));

        // Not a transition: an open round gets no outcome by itself; a close without all of them is none.
        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.russianroulette_round SET reels = {Reels} WHERE id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, CloseSql(round, 11, 3, reels: "NULL"));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, CloseSql(round, 11, 3, source: "NULL"));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, CloseSql(round, 11, 3, ends: "NULL"));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, CloseSql(round, 11, 3, ends: "settles_at - interval '1 s'"));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, CloseSql(round, 11, 3, source: "0"));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, CloseSql(round, 11, 3, source: "5"));
        foreach (var wrong in new[]
                 {
                     "ARRAY[1,2]::smallint[]", "ARRAY[1,2,4,1]::smallint[]", "ARRAY[1,2,NULL]::smallint[]", "ARRAY[0,2,4]::smallint[]",
                     "ARRAY[1,2,13]::smallint[]", "'[0:2]={1,2,4}'::smallint[]", "ARRAY[[1,2],[4,1]]::smallint[]",
                 })
        {
            await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, CloseSql(round, 11, 3, reels: wrong));
        }

        // Frozen to be refunded, it never had an outcome: only the close writes one (the trigger answers before the CHECK would).
        await AssertRefusedAsync(
            db,
            "GAM02",
            $"UPDATE game.russianroulette_round SET status = 5, closed_at = now(), ends_at = settles_at + interval '36 s', starter = 11, winner = 10, "
            + $"chamber = 3, result_source = 1, reels = {Reels} WHERE id = {round}");

        await ExecuteAsync(db, CloseSql(round, 11, 3));
        Assert.Equal(
            "11/10/3/1/{1,2,4}",
            await db.ScalarAsync<string>(
                $"SELECT starter || '/' || winner || '/' || chamber || '/' || result_source || '/' || reels::text FROM game.russianroulette_round WHERE id = {round}"));
    }

    /// <summary>
    /// 🔴 The lead's condition (2026-12-17): a steered round is MARKED, never inferred. A round marked as the draw shows the draw; an outcome
    /// any lever laid carries that lever's mark — even when it lands on the draw.
    /// </summary>
    [Theory]
    [InlineData(1, 11, 3, true)]
    [InlineData(1, 10, 3, false)]
    [InlineData(1, 11, 4, false)]
    [InlineData(2, 10, 1, true)]
    [InlineData(2, 11, 3, true)]
    [InlineData(3, 10, 6, true)]
    [InlineData(3, 11, 3, true)]
    public async Task A_round_of_the_draw_shows_the_draw_and_any_other_outcome_carries_its_levers_mark(
        short source, int starter, int chamber, bool taken)
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var round = await OpenAsync(db, counter: 1);
        var close = CloseSql(round, starter, chamber, source: source.ToString(System.Globalization.CultureInfo.InvariantCulture));

        if (taken)
        {
            await ExecuteAsync(db, close);
            Assert.Equal(source, await db.ScalarAsync<short>($"SELECT result_source FROM game.russianroulette_round WHERE id = {round}"));
        }
        else
        {
            await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, close);
        }
    }

    [Fact]
    public async Task The_outcome_its_source_the_reels_the_end_the_number_and_the_schedule_never_change_once_closed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var round = await OpenAsync(db, counter: 1);
        await ExecuteAsync(db, CloseSql(round, 10, 2, source: "2"));

        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.russianroulette_round SET reels = ARRAY[2,2,1]::smallint[] WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.russianroulette_round SET status = 3, settled_at = now(), chamber = 4, winner = 10 WHERE id = {round}");
        // 🔴 Unmarking a steered round after the close: refused.
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.russianroulette_round SET status = 3, settled_at = now(), starter = 11, winner = 10, chamber = 3, result_source = 1 WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.russianroulette_round SET status = 3, settled_at = now(), result_source = 3 WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.russianroulette_round SET status = 3, settled_at = now(), reels = ARRAY[2,2,1]::smallint[] WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM02", $"UPDATE game.russianroulette_round SET status = 3, settled_at = now(), ends_at = ends_at + interval '5 s' WHERE id = {round}");
        // The schedule and the number are not even the runtime role's to write.
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"UPDATE game.russianroulette_round SET settles_at = settles_at + interval '5 s' WHERE id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"UPDATE game.russianroulette_round SET counter = 2 WHERE id = {round}");
        // Settled once, it moves no more.
        await ExecuteAsync(db, $"UPDATE game.russianroulette_round SET status = 3, settled_at = now() WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.russianroulette_round SET status = 3, settled_at = now() WHERE id = {round}");
        await AssertRefusedAsync(db, "GAM01", $"UPDATE game.russianroulette_round SET status = 4, settled_at = NULL, voided_at = now() WHERE id = {round}");
    }

    /// <summary>
    /// 🔴 Three agreeing reels are the jackpot's: the runtime role marks a round popped only when its ask popped in the close's own
    /// transaction, a popped ask's round closes on nothing else, and the pattern is the round's own picture — jp_&lt;winner&gt;_&lt;chamber&gt;,
    /// 1..6 green then 7..12 red. An ordinary round's reels never agree.
    /// </summary>
    [Fact]
    public async Task A_round_closes_popped_exactly_when_its_ask_popped_and_shows_its_own_picture()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var round = await OpenAsync(db, counter: 1);
        // Chamber 3 with red firing first leaves GREEN standing (an odd chamber is the other hand's): picture 0 + 3 = 3.
        const string picture = "ARRAY[3,3,3]::smallint[]";

        // No ask: three agreeing reels are refused on any round not marked popped, and no round is marked popped.
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, CloseSql(round, 11, 3, source: "2", reels: picture));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, CloseSql(round, 11, 3, reels: "ARRAY[2,2,2]::smallint[]"));
        await AssertRefusedAsync(db, "GAM02", CloseSql(round, 11, 3, source: "4", reels: picture));
        // An ask still waiting is no pop.
        var ask = await AskAsync(db, round, chamber: 3);
        await AssertRefusedAsync(db, "GAM02", CloseSql(round, 11, 3, source: "4", reels: picture));

        await AdminAsync(db, $"UPDATE game.jackpot_pop SET status = 2, decided_at = now(), amount = 50000000, results = {picture} WHERE id = {ask}");
        // Popped: the round cannot close unmarked, nor marked with reels that do not agree or show another picture.
        await AssertRefusedAsync(db, "GAM02", CloseSql(round, 11, 3, reels: Reels));
        await AssertRefusedAsync(db, "GAM02", CloseSql(round, 11, 3, source: "2", reels: Reels));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, CloseSql(round, 11, 3, source: "4", reels: Reels));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, CloseSql(round, 11, 3, source: "4", reels: "ARRAY[9,9,9]::smallint[]"));
        await ExecuteAsync(db, CloseSql(round, 11, 3, source: "4", reels: picture));
        Assert.Equal(
            "10/3/4/{3,3,3}",
            await db.ScalarAsync<string>(
                $"SELECT winner || '/' || chamber || '/' || result_source || '/' || reels::text FROM game.russianroulette_round WHERE id = {round}"));
    }

    /// <summary>The second guard behind the store's own check: once the round is closed, the database takes no bet or position for it.</summary>
    [Fact]
    public async Task Bets_and_positions_are_written_only_while_the_round_is_open_and_a_return_once_at_most_six_stakes()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(100_000, Ct);
        var late = await new TaiXiuWorld(db).PlayerAsync(100_000, Ct);
        var round = await OpenAsync(db, counter: 1);
        await ExecuteAsync(db, $"INSERT INTO game.russianroulette_round_player (round_id, player_id, stake) VALUES ({round}, {player.Id}, 1000)");
        await ExecuteAsync(db, BetSql(round, player));
        await ExecuteAsync(db, $"UPDATE game.russianroulette_round_player SET stake = stake + 1000 WHERE round_id = {round} AND player_id = {player.Id}");
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.russianroulette_round_player SET stake = stake WHERE round_id = {round} AND player_id = {player.Id}");
        await ExecuteAsync(db, CloseSql(round, 11, 3));

        await AssertRefusedAsync(db, "GAM03", BetSql(round, player));
        await AssertRefusedAsync(db, "GAM03", $"INSERT INTO game.russianroulette_round_player (round_id, player_id, stake) VALUES ({round}, {late.Id}, 1000)");
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.russianroulette_round_player SET stake = stake + 1000 WHERE round_id = {round} AND player_id = {player.Id}");
        // The return only once the round is settled, with the stake as it was, at most six times it and a whole thousand; then never again.
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.russianroulette_round_player SET returned = 0 WHERE round_id = {round} AND player_id = {player.Id}");
        await ExecuteAsync(db, $"UPDATE game.russianroulette_round SET status = 3, settled_at = now() WHERE id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, $"UPDATE game.russianroulette_round_player SET returned = 12001000 WHERE round_id = {round} AND player_id = {player.Id}");
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, $"UPDATE game.russianroulette_round_player SET returned = 2500 WHERE round_id = {round} AND player_id = {player.Id}");
        await ExecuteAsync(db, $"UPDATE game.russianroulette_round_player SET returned = 12000 WHERE round_id = {round} AND player_id = {player.Id}");
        await AssertRefusedAsync(db, "GAM04", $"UPDATE game.russianroulette_round_player SET returned = 0 WHERE round_id = {round} AND player_id = {player.Id}");
    }

    [Fact]
    public async Task A_bet_is_one_of_the_eight_gates_and_whole_500s_up_to_100000000_each_gate_once_a_request_and_never_changed()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        var player = await new TaiXiuWorld(db).PlayerAsync(100_000, Ct);
        var round = await OpenAsync(db, counter: 1);
        await ExecuteAsync(db, $"INSERT INTO game.russianroulette_round_player (round_id, player_id, stake) VALUES ({round}, {player.Id}, 1000)");

        foreach (var gate in new[] { 0, 7, 9, 12 })
        {
            await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, BetSql(round, player, gate: gate));
        }

        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, BetSql(round, player, amount: 499));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, BetSql(round, player, amount: 1_250));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, BetSql(round, player, amount: 100_000_500));
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, $"UPDATE game.russianroulette_round_player SET stake = 800000500 WHERE round_id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.CheckViolation, $"UPDATE game.russianroulette_round_player SET stake = 2250 WHERE round_id = {round}");

        const string request = "'00000000-0000-0000-0000-000000000611'";
        await ExecuteAsync(db, BetSql(round, player, gate: 10, request: request));
        await ExecuteAsync(db, BetSql(round, player, gate: 6, amount: 100_000_000, request: request));
        await AssertRefusedAsync(db, PostgresErrorCodes.UniqueViolation, BetSql(round, player, gate: 6, request: request));
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"UPDATE game.russianroulette_bet SET amount = 2000 WHERE round_id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"DELETE FROM game.russianroulette_bet WHERE round_id = {round}");
        await AssertRefusedAsync(db, PostgresErrorCodes.InsufficientPrivilege, $"DELETE FROM game.russianroulette_round WHERE id = {round}");
        // A bet without its player's position in the round is none.
        var stranger = await new TaiXiuWorld(db).PlayerAsync(100_000, Ct);
        await AssertRefusedAsync(db, PostgresErrorCodes.ForeignKeyViolation, BetSql(round, stranger));
    }

    [Fact]
    public async Task One_set_result_waits_per_game_and_it_is_a_gunman_and_a_chamber()
    {
        await using var db = await fixture.CreateDatabaseAsync();
        static string Set(int starter, int chamber) =>
            $"INSERT INTO game.russianroulette_result_override (game_id, starter, chamber, created_by) VALUES ({GameId}, {starter}, {chamber}, 'admin:owner')";

        foreach (var (starter, chamber) in new[] { (9, 3), (12, 3), (10, 0), (10, 7) })
        {
            await using var command = db.Admin.CreateCommand(Set(starter, chamber));
            Assert.Equal(PostgresErrorCodes.CheckViolation, (await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync(Ct))).SqlState);
        }

        await AdminAsync(db, Set(10, 6));
        await using var again = db.Admin.CreateCommand(Set(11, 1));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, (await Assert.ThrowsAsync<PostgresException>(() => again.ExecuteNonQueryAsync(Ct))).SqlState);
    }

    private static string Quoted(string text) => $"'{text}'";

    private static string OpenSql(long counter, int starter = Entries.Red, int chamber = 3, string key = Key, string? md5 = null) =>
        $"""
        INSERT INTO game.russianroulette_round (game_id, counter, opens_at, closes_at, settles_at, drawn_starter, drawn_chamber, result_key, md5)
        VALUES ({GameId}, {counter}, now(), now() + interval '17 s', now() + interval '20 s',
                {starter}, {chamber}, '{key}', {md5 ?? Quoted(Commitment.Of(counter, Outcome.Of(starter, chamber), key))})
        RETURNING id
        """;

    /// <summary>
    /// A close of the round, the gunman left standing derived from the cylinder — <paramref name="winner"/> only where a test writes a
    /// triple the cylinder refuses.
    /// </summary>
    private static string CloseSql(
        long round,
        int starter,
        int chamber,
        string source = "1",
        string? reels = null,
        string ends = "settles_at + interval '36 s'",
        int? winner = null) =>
        $"""
        UPDATE game.russianroulette_round
           SET status = 2, closed_at = now(), ends_at = {ends}, starter = {starter}, winner = {winner ?? Outcome.Of(starter, chamber).Winner},
               chamber = {chamber}, result_source = {source}, reels = {reels ?? Reels}
         WHERE id = {round}
        """;

    private static string BetSql(long round, TestPlayer player, int gate = 10, long amount = 1_000, string request = "gen_random_uuid()") =>
        $"""
        INSERT INTO game.russianroulette_bet (request_id, round_id, player_id, login_id, entry, amount)
        VALUES ({request}, {round}, {player.Id}, {player.LoginId}, {gate}, {amount})
        """;

    private static async Task<long> OpenAsync(TestDatabase db, long counter, int starter = Entries.Red, int chamber = 3)
    {
        await using var command = db.App.CreateCommand(OpenSql(counter, starter, chamber));
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task<long> AskAsync(TestDatabase db, long round, int chamber)
    {
        await using var command = db.Admin.CreateCommand(
            $"INSERT INTO game.jackpot_pop (game_id, round_id, gn, gate, asked_at, asked_by, status) VALUES ({GameId}, {round}, 1, {chamber}, now(), 'admin:owner', 1) RETURNING id");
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
