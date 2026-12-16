using System.Globalization;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// The migrations that take games out of this line (docs/KE-HOACH-DON-SUNWIN.md step 2), on a database that already holds their rows, as
/// production does: a template the fixture clones holds none, so a migration that only passes there proves nothing (CLAUDE.md §4).
/// V730: Sun Rồng (501), Kỳ Lân (508) and Xèng (404) lose their switches, the rows that point at them and their lease rows; every other
/// game keeps its own; the reconciliation is clean after it (GameHasItsSwitch); a live round or a crowd pool of theirs stops it.
/// V731: Chắn (408), Cờ Úp (402) and Blackjack (13) the same, with every lever row of theirs and the steers and riggings that name their
/// orders; a live round, a crowd pool or a house fund of theirs stops it.
/// </summary>
public sealed class RetiredGamesMigrationTests(PostgresFixture fixture)
{
    /// <summary>V721, the newest migration before V730.</summary>
    private const string BeforeV730 = "20261220101000_XiDachAutoDrawTo21";

    /// <summary>V730: the end these tests were written for.</summary>
    private const string V730 = "20261221010000_RemoveSunRongQilinXeng";

    /// <summary>V731: the end the tests of 2B were written for.</summary>
    private const string V731 = "20261221020000_RemoveChanCoUpBlackjack";

    /// <summary>Every game with a switch, then every game with a lease, each list in order.</summary>
    private const string SwitchesAndLeases =
        """
        SELECT (SELECT string_agg(game_id::text, ',' ORDER BY game_id) FROM game.game_switch) || ' / '
               || (SELECT string_agg(game_id::text, ',' ORDER BY game_id) FROM game.lease)
        """;

    /// <summary>The rows V730 deletes or leaves, counted by table and game: "table:game=count", in order.</summary>
    private const string Rows =
        """
        SELECT string_agg(line, ' ' ORDER BY line) FROM (
            SELECT 'window:' || coalesce(game_id::text, 'site') || '=' || count(*) AS line FROM game.maintenance_window GROUP BY game_id
            UNION ALL SELECT 'crowd:' || game_id || '=' || count(*) FROM game.crowd_settings GROUP BY game_id
            UNION ALL SELECT 'sunrong:' || game_id || '=' || count(*) FROM game.sunrong_round GROUP BY game_id
            UNION ALL SELECT 'qilin:' || game_id || '=' || count(*) FROM game.qilin_round GROUP BY game_id
            UNION ALL SELECT 'xeng:' || game_id || '=' || count(*) FROM game.xeng_round GROUP BY game_id) AS lines
        """;

    /// <summary>A round of each of the three, voided an hour ago: its money is done, so V730 may go and leaves the round where it is.</summary>
    private const string EndedRounds =
        """
        INSERT INTO game.sunrong_round (game_id, gn, status, min_stake, max_stake, opens_at, closes_at, settles_at, ends_at, closed_at, voided_at)
        SELECT 501, 1, 4, 1000, 1000, t, t + interval '1 second', t + interval '2 seconds', t + interval '3 seconds',
               t + interval '1 second', t + interval '2 seconds'
          FROM (SELECT now() - interval '1 hour' AS t) AS fixed;
        INSERT INTO game.qilin_round (game_id, gn, status, min_stake, max_stake, opens_at, closes_at, settles_at, ends_at, closed_at, voided_at,
                                      start_position)
        SELECT 508, 1, 4, 1000, 1000, t, t + interval '1 second', t + interval '2 seconds', t + interval '3 seconds',
               t + interval '1 second', t + interval '2 seconds', 1
          FROM (SELECT now() - interval '1 hour' AS t) AS fixed;
        INSERT INTO game.xeng_round (game_id, gn, status, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at, closed_at,
                                     voided_at)
        SELECT 404, 1, 4, 1000, t, t + interval '1 second', t + interval '2 seconds', t + interval '3 seconds', t + interval '4 seconds',
               t + interval '5 seconds', t + interval '2 seconds', t + interval '3 seconds'
          FROM (SELECT now() - interval '1 hour' AS t) AS fixed;
        """;

    /// <summary>
    /// The rows that point at a switch: a window of 501 that ran and ended, one of 508 still to come, one of Tài Xỉu (100) and one of the
    /// whole site, which stay; Xèng's crowd settings, a copy of Tài Xỉu's, which stay.
    /// </summary>
    private const string RowsPointingAtSwitches =
        """
        INSERT INTO game.maintenance_window (request_id, game_id, starts_at, ends_at, created_by, created_by_name, began_at, closed_switch, ended_at)
        VALUES (gen_random_uuid(), 501, now() - interval '2 hours', now() - interval '1 hour', 1, 'admin', now() - interval '2 hours', true,
                now() - interval '1 hour');
        INSERT INTO game.maintenance_window (request_id, game_id, starts_at, ends_at, created_by, created_by_name)
        VALUES (gen_random_uuid(), 508, now() + interval '1 hour', now() + interval '2 hours', 1, 'admin'),
               (gen_random_uuid(), 100, now() + interval '1 hour', now() + interval '2 hours', 1, 'admin'),
               (gen_random_uuid(), NULL, now() + interval '3 hours', now() + interval '4 hours', 1, 'admin');
        INSERT INTO game.crowd_settings
               (game_id, enabled, peak_bettors, peak_stake, hourly_percent, jitter_percent, chunk_ms, share_max, counter_cap, counter_step_max,
                counter_percent, counter_quiet_ms, changed_at, changed_by)
        SELECT 404, enabled, peak_bettors, peak_stake, hourly_percent, jitter_percent, chunk_ms, share_max, counter_cap, counter_step_max,
               counter_percent, counter_quiet_ms, changed_at, changed_by
          FROM game.crowd_settings WHERE game_id = 100;
        """;

    /// <summary>The rows V731 deletes or leaves, counted by table and game ("table:game=count"; the steers and riggings by table), in order.</summary>
    private const string RowsOfV731 =
        """
        SELECT string_agg(line, ' ' ORDER BY line) FROM (
            SELECT 'window:' || coalesce(game_id::text, 'site') || '=' || count(*) AS line FROM game.maintenance_window GROUP BY game_id
            UNION ALL SELECT 'crowd:' || game_id || '=' || count(*) FROM game.crowd_settings WHERE game_id IN (13, 100, 402, 408) GROUP BY game_id
            UNION ALL SELECT 'card:' || game_id || '=' || count(*) FROM game.card_game WHERE game_id IN (1, 13, 402, 408) GROUP BY game_id
            UNION ALL SELECT 'pokerbots:' || game_id || '=' || count(*) FROM game.poker_bot_settings GROUP BY game_id
            UNION ALL SELECT 'pokerbias:' || game_id || '=' || count(*) FROM game.poker_deal_bias GROUP BY game_id
            UNION ALL SELECT 'pokerorder:' || game_id || '=' || count(*) FROM game.poker_hole_order GROUP BY game_id
            UNION ALL SELECT 'chansettings:' || game_id || '=' || count(*) FROM game.chan_settings GROUP BY game_id
            UNION ALL SELECT 'chanorder:' || game_id || '=' || count(*) FROM game.chan_hand_order GROUP BY game_id
            UNION ALL SELECT 'chansteer=' || count(*) FROM game.chan_steer
            UNION ALL SELECT 'coupbots:' || game_id || '=' || count(*) FROM game.coup_bot_settings GROUP BY game_id
            UNION ALL SELECT 'coupbias:' || game_id || '=' || count(*) FROM game.coup_bias GROUP BY game_id
            UNION ALL SELECT 'couporder:' || game_id || '=' || count(*) FROM game.coup_arrangement_order GROUP BY game_id
            UNION ALL SELECT 'coupvoid:' || game_id || '=' || count(*) FROM game.coup_void_order GROUP BY game_id
            UNION ALL SELECT 'couprigging=' || count(*) FROM game.coup_rigging
            UNION ALL SELECT 'chan:' || game_id || '=' || count(*) FROM game.chan_round GROUP BY game_id
            UNION ALL SELECT 'coup:' || game_id || '=' || count(*) FROM game.coup_round GROUP BY game_id
            UNION ALL SELECT 'blackjack:' || game_id || '=' || count(*) FROM game.blackjack_round GROUP BY game_id) AS lines
        """;

    /// <summary>
    /// What the three left behind, as production may hold it: two Chắn rounds, a Cờ Úp round and a Blackjack round, ended an hour ago; an
    /// applied hand order of Chắn and the steer of its round that names it, beside the steer of the other round, which names none; an applied
    /// arrangement order of Cờ Úp and the rigging that names it, beside one that names none; a void order done; a row of the card tables' and
    /// of Poker AOF's levers naming one of the three; windows of 408 (ran and ended), 402 and 13 (to come), of Tài Xỉu (100) and of the
    /// whole site, the last two of which stay; Blackjack's crowd settings, a copy of Tài Xỉu's, which stay. Chắn's settings, Cờ Úp's bot
    /// settings and bias are their migrations' own rows. The round rows are written with the triggers off: their tables, seats and players
    /// are not made — the rows are what V731 must leave where they are.
    /// </summary>
    private const string WorldOfV731 =
        """
        BEGIN;
        SET LOCAL session_replication_role = replica;
        INSERT INTO game.chan_round (game_id, table_id, gn, status, rule, den_lang, stake, most_points, rake_bp, cap, player_ids, holds, drawer, streaks,
                                     deck, started_at, started_ms, ended_at, voided_at)
        SELECT 408, 1, gn, 3, 1, 1, 1000, 10, 0, 1000, '{1,2}', '{1000,1000}', 0, '{false,false}', ARRAY(SELECT generate_series(0, 99))::smallint[],
               t, 0, t + interval '1 minute', t + interval '1 minute'
          FROM (SELECT now() - interval '1 hour' AS t) AS fixed, generate_series(1, 2) AS gn;
        WITH ordered AS (
            INSERT INTO game.chan_hand_order (game_id, player_id, kind, status, created_by, round_id, applied_at)
            SELECT 408, 1, 1, 2, 'admin:hung', id, started_at FROM game.chan_round WHERE game_id = 408 AND gn = 1
            RETURNING id, round_id)
        INSERT INTO game.chan_steer (round_id, lever, order_id, target_player, deck, fed, starved)
        SELECT round_id, 2, id, 1, ARRAY(SELECT generate_series(0, 99))::smallint[], '{0}', '{1}' FROM ordered;
        INSERT INTO game.chan_steer (round_id, lever, deck, fed, starved)
        SELECT id, 1, ARRAY(SELECT generate_series(0, 99))::smallint[], '{}', '{}' FROM game.chan_round WHERE game_id = 408 AND gn = 2;
        INSERT INTO game.coup_round (id, game_id, table_id, gn, red_player, black_player, stake, bank_ms, turn_ms, speed_rate, arrangement, status,
                                     started_at, turn_at, red_bank_ms, black_bank_ms, voided_at)
        SELECT 1, 402, 1, 1, 1, 2, 1000, 600000, 60000, 1, '123456123456123456123456123456', 4, t, t, 600000, 600000, t + interval '1 minute'
          FROM (SELECT now() - interval '1 hour' AS t) AS fixed;
        WITH ordered AS (
            INSERT INTO game.coup_arrangement_order (game_id, kind, player_id, status, created_by, round_id, applied_at)
            VALUES (402, 1, 1, 2, 'admin:hung', 1, now() - interval '1 hour')
            RETURNING id, round_id)
        INSERT INTO game.coup_rigging (round_id, lever, order_id, player_id, edge) SELECT round_id, 2, id, 1, 1 FROM ordered;
        INSERT INTO game.coup_rigging (round_id, lever, player_id) VALUES (1, 5, 2);
        INSERT INTO game.coup_void_order (game_id, round_id, status, created_by, done_at) VALUES (402, 1, 2, 'admin:hung', now() - interval '1 hour');
        INSERT INTO game.blackjack_round (game_id, room, gn, status, stake, opens_at, closes_at, closed_at, phase_ends_at, ends_at, voided_at)
        SELECT 13, (SELECT min(room) FROM game.blackjack_room WHERE game_id = 13), 1, 8, 1000, t, t + interval '10 seconds', t + interval '10 seconds',
               t + interval '20 seconds', t + interval '20 seconds', t + interval '20 seconds'
          FROM (SELECT now() - interval '1 hour' AS t) AS fixed;
        INSERT INTO game.card_game (game_id) VALUES (13);
        INSERT INTO game.poker_bot_settings (game_id, changed_by) VALUES (13, 'admin:hung');
        INSERT INTO game.poker_deal_bias (game_id, updated_by) VALUES (408, 'admin:hung');
        INSERT INTO game.poker_hole_order (game_id, player_id, wish, created_by) VALUES (402, 1, 1, 'admin:hung');
        COMMIT;
        INSERT INTO game.maintenance_window (request_id, game_id, starts_at, ends_at, created_by, created_by_name, began_at, closed_switch, ended_at)
        VALUES (gen_random_uuid(), 408, now() - interval '2 hours', now() - interval '1 hour', 1, 'admin', now() - interval '2 hours', true,
                now() - interval '1 hour');
        INSERT INTO game.maintenance_window (request_id, game_id, starts_at, ends_at, created_by, created_by_name)
        VALUES (gen_random_uuid(), 402, now() + interval '1 hour', now() + interval '2 hours', 1, 'admin'),
               (gen_random_uuid(), 13, now() + interval '1 hour', now() + interval '2 hours', 1, 'admin'),
               (gen_random_uuid(), 100, now() + interval '1 hour', now() + interval '2 hours', 1, 'admin'),
               (gen_random_uuid(), NULL, now() + interval '3 hours', now() + interval '4 hours', 1, 'admin');
        INSERT INTO game.crowd_settings
               (game_id, enabled, peak_bettors, peak_stake, hourly_percent, jitter_percent, chunk_ms, share_max, counter_cap, counter_step_max,
                counter_percent, counter_quiet_ms, changed_at, changed_by)
        SELECT 13, enabled, peak_bettors, peak_stake, hourly_percent, jitter_percent, chunk_ms, share_max, counter_cap, counter_step_max,
               counter_percent, counter_quiet_ms, changed_at, changed_by
          FROM game.crowd_settings WHERE game_id = 100;
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task V730_takes_the_three_games_switches_leases_and_the_rows_pointing_at_them_and_leaves_the_rest()
    {
        string? switchesBefore = null;
        await fixture.MigrateThroughWithStoresAsync(
            BeforeV730,
            async db =>
            {
                await ExecuteAsync(db.Admin, EndedRounds);
                await ExecuteAsync(db.Admin, RowsPointingAtSwitches);
                Assert.Equal(
                    "crowd:100=1 crowd:404=1 qilin:508=1 sunrong:501=1 window:100=1 window:501=1 window:508=1 window:site=1 xeng:404=1",
                    await ScalarAsync<string>(db.Admin, Rows));
                switchesBefore = await ScalarAsync<string>(db.Admin, SwitchesAndLeases);
                Assert.Contains(",404,", switchesBefore, StringComparison.Ordinal);
                Assert.Contains(",501,", switchesBefore, StringComparison.Ordinal);
                Assert.Contains(",508,", switchesBefore, StringComparison.Ordinal);
            },
            async db =>
            {
                Assert.Equal(
                    switchesBefore!.Replace(",404,", ",", StringComparison.Ordinal)
                        .Replace(",501,", ",", StringComparison.Ordinal)
                        .Replace(",508,", ",", StringComparison.Ordinal),
                    await ScalarAsync<string>(db.Admin, SwitchesAndLeases));
                Assert.Equal(
                    "crowd:100=1 qilin:508=1 sunrong:501=1 window:100=1 window:site=1 xeng:404=1",
                    await ScalarAsync<string>(db.Admin, Rows));

                var report = await new LedgerReconciler(
                        db.App,
                        new OutboxMonitor(db.App),
                        Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
                        new RecordingLogger<LedgerReconciler>())
                    .RunAsync(Ct);
                Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
            },
            V730);
    }

    /// <summary>
    /// Refused, with what stops it named: a round of one of the three not yet settled or voided (open, closed or frozen to void: its stakes
    /// in its escrow), or a crowd pool of theirs (a crowd player whose coins are the game's). The migration is one transaction: nothing of it
    /// stays.
    /// </summary>
    [Theory]
    [InlineData("sunrong-open", "still live")]
    [InlineData("qilin-open", "still live")]
    [InlineData("xeng-frozen", "still live")]
    [InlineData("crowd-pool", "a crowd pool")]
    public async Task V730_stops_on_a_live_round_or_a_crowd_pool_of_theirs(string what, string said)
    {
        var refused = await Record.ExceptionAsync(() => fixture.MigrateThroughAsync(
            BeforeV730,
            owner => ExecuteAsync(owner, Seed(what)),
            _ => throw new InvalidOperationException("V730 went through"),
            V730));

        var postgres = Assert.IsType<PostgresException>(refused);
        Assert.Contains(said, postgres.MessageText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task V731_takes_the_three_games_switches_leases_and_every_row_pointing_at_them_and_leaves_the_rest()
    {
        string? before = null;
        await fixture.MigrateThroughWithStoresAsync(
            V730,
            async db =>
            {
                await ExecuteAsync(db.Admin, WorldOfV731);
                Assert.Equal(
                    "blackjack:13=1 card:1=1 card:13=1 chan:408=2 chanorder:408=1 chansettings:408=1 chansteer=2 coup:402=1 coupbias:402=1 "
                    + "coupbots:402=1 couporder:402=1 couprigging=2 coupvoid:402=1 crowd:100=1 crowd:13=1 pokerbias:408=1 pokerbias:426=1 "
                    + "pokerbots:13=1 pokerbots:426=1 pokerorder:402=1 window:100=1 window:13=1 window:402=1 window:408=1 window:site=1",
                    await ScalarAsync<string>(db.Admin, RowsOfV731));
                before = await ScalarAsync<string>(db.Admin, SwitchesAndLeases);
                Assert.Equal(
                    "13,402,408 / 13,402,408",
                    await ScalarAsync<string>(
                        db.Admin,
                        """
                        SELECT (SELECT string_agg(game_id::text, ',' ORDER BY game_id) FROM game.game_switch WHERE game_id IN (13, 402, 408)) || ' / '
                               || (SELECT string_agg(game_id::text, ',' ORDER BY game_id) FROM game.lease WHERE game_id IN (13, 402, 408))
                        """));
            },
            async db =>
            {
                Assert.Equal(Without(before!, 13, 402, 408), await ScalarAsync<string>(db.Admin, SwitchesAndLeases));
                Assert.Equal(
                    "blackjack:13=1 card:1=1 chan:408=2 chansteer=1 coup:402=1 couprigging=1 crowd:100=1 pokerbias:426=1 pokerbots:426=1 "
                    + "window:100=1 window:site=1",
                    await ScalarAsync<string>(db.Admin, RowsOfV731));

                var report = await new LedgerReconciler(
                        db.App,
                        new OutboxMonitor(db.App),
                        Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
                        new RecordingLogger<LedgerReconciler>())
                    .RunAsync(Ct);
                Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
            },
            V731);
    }

    /// <summary>
    /// Refused, with what stops it named: a round of one of the three not yet settled or voided (a Chắn round playing; a Cờ Úp round played or
    /// ended and not settled; a Blackjack round betting or frozen to void: its stakes in its escrow), a crowd pool of theirs (a crowd player
    /// whose coins are the game's), or a house fund of theirs (a ledger account of the game's). The migration is one transaction: nothing of
    /// it stays.
    /// </summary>
    [Theory]
    [InlineData("chan-playing", "still live")]
    [InlineData("coup-played", "still live")]
    [InlineData("coup-ended", "still live")]
    [InlineData("blackjack-betting", "still live")]
    [InlineData("blackjack-frozen", "still live")]
    [InlineData("crowd-pool", "a crowd pool")]
    [InlineData("house-fund", "a house fund")]
    public async Task V731_stops_on_a_live_round_a_crowd_pool_or_a_house_fund_of_theirs(string what, string said)
    {
        var refused = await Record.ExceptionAsync(() => fixture.MigrateThroughAsync(
            V730,
            owner => ExecuteAsync(owner, SeedOfV731(what)),
            _ => throw new InvalidOperationException("V731 went through"),
            V731));

        var postgres = Assert.IsType<PostgresException>(refused);
        Assert.Contains(said, postgres.MessageText, StringComparison.Ordinal);
    }

    /// <summary>Each row with the triggers off, so that it needs no table, seat, player or crowd player of its own.</summary>
    private static string SeedOfV731(string what) =>
        "BEGIN; SET LOCAL session_replication_role = replica;\n" + what switch
        {
            "chan-playing" =>
                """
                INSERT INTO game.chan_round (game_id, table_id, gn, rule, den_lang, stake, most_points, rake_bp, cap, player_ids, holds, drawer, streaks,
                                             deck, started_at, started_ms)
                VALUES (408, 1, 1, 1, 1, 1000, 10, 0, 1000, '{1,2}', '{1000,1000}', 0, '{false,false}', ARRAY(SELECT generate_series(0, 99))::smallint[],
                        now(), 0);
                """,
            "coup-played" =>
                """
                INSERT INTO game.coup_round (id, game_id, table_id, gn, red_player, black_player, stake, bank_ms, turn_ms, speed_rate, arrangement,
                                             started_at, turn_at, red_bank_ms, black_bank_ms)
                VALUES (1, 402, 1, 1, 1, 2, 1000, 600000, 60000, 1, '123456123456123456123456123456', now(), now(), 600000, 600000);
                """,
            "coup-ended" =>
                """
                INSERT INTO game.coup_round (id, game_id, table_id, gn, red_player, black_player, stake, bank_ms, turn_ms, speed_rate, arrangement, status,
                                             started_at, turn_at, red_bank_ms, black_bank_ms, ended_at, reason, amount, rake)
                VALUES (1, 402, 1, 1, 1, 2, 1000, 600000, 60000, 1, '123456123456123456123456123456', 2, now(), now(), 600000, 600000, now(), 1, 0, 0);
                """,
            "blackjack-betting" =>
                """
                INSERT INTO game.blackjack_round (game_id, room, gn, stake, closes_at, phase_ends_at)
                SELECT 13, min(room), 1, 1000, now() + interval '10 seconds', now() + interval '10 seconds' FROM game.blackjack_room WHERE game_id = 13;
                """,
            "blackjack-frozen" =>
                """
                INSERT INTO game.blackjack_round (game_id, room, gn, status, stake, closes_at, closed_at, phase_ends_at)
                SELECT 13, min(room), 1, 7, 1000, now(), now(), now() + interval '10 seconds' FROM game.blackjack_room WHERE game_id = 13;
                """,
            "crowd-pool" => "INSERT INTO game.crowd_pool (game_id, side, player_id) VALUES (402, 1, -1);",
            "house-fund" =>
                """
                WITH fund AS (INSERT INTO ledger.account (kind, allow_negative, singleton, owner_id) VALUES (75, false, false, 408) RETURNING id)
                INSERT INTO game.house_fund (game_id, account_id) SELECT 408, id FROM fund;
                """,
            _ => throw new ArgumentOutOfRangeException(nameof(what), what, null),
        } + "\nCOMMIT;";

    /// <summary>"switches / leases" without <paramref name="games"/>, in each list.</summary>
    private static string Without(string switchesAndLeases, params short[] games) =>
        string.Join(
            " / ",
            switchesAndLeases.Split(" / ").Select(list => string.Join(',', list.Split(',').Where(id => !games.Contains(short.Parse(id, CultureInfo.InvariantCulture))))));

    private static string Seed(string what) => what switch
    {
        "sunrong-open" =>
            """
            INSERT INTO game.sunrong_round (game_id, gn, status, min_stake, max_stake, opens_at, closes_at, settles_at, ends_at)
            VALUES (501, 1, 1, 1000, 1000, now(), now() + interval '1 second', now() + interval '2 seconds', now() + interval '3 seconds')
            """,
        "qilin-open" =>
            """
            INSERT INTO game.qilin_round (game_id, gn, status, min_stake, max_stake, opens_at, closes_at, settles_at, ends_at, start_position)
            VALUES (508, 1, 1, 1000, 1000, now(), now() + interval '1 second', now() + interval '2 seconds', now() + interval '3 seconds', 1)
            """,
        "xeng-frozen" =>
            """
            INSERT INTO game.xeng_round (game_id, gn, status, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at, closed_at)
            VALUES (404, 1, 5, 1000, now(), now() + interval '1 second', now() + interval '2 seconds', now() + interval '3 seconds',
                    now() + interval '4 seconds', now() + interval '5 seconds', now() + interval '1 second')
            """,
        // A crowd pool is a crowd player's (trg_crowd_pool_is_crowd): with the triggers off, so that the row needs no player of its own.
        "crowd-pool" =>
            """
            BEGIN;
            SET LOCAL session_replication_role = replica;
            INSERT INTO game.crowd_pool (game_id, side, player_id) VALUES (508, 1, -1);
            COMMIT;
            """,
        _ => throw new ArgumentOutOfRangeException(nameof(what), what, null),
    };

    private static async Task ExecuteAsync(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlDataSource owner, string sql)
    {
        await using var command = owner.CreateCommand(sql);
        return (T)(await command.ExecuteScalarAsync(Ct))!;
    }
}
