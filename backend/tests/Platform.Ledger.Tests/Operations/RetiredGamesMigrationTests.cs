using System.Globalization;
using Microsoft.Extensions.Options;
using Npgsql;
using Platform.Core.Ledger;
using Platform.Infrastructure.Outbox;
using Platform.Infrastructure.Reconciliation;
using Platform.Ledger.Tests.Infrastructure;
using Platform.Ledger.Tests.Outbox;
using Platform.Ledger.Tests.TaiXiu;

namespace Platform.Ledger.Tests.Operations;

/// <summary>
/// The migrations that take games out of this line (docs/KE-HOACH-DON-SUNWIN.md step 2), on a database that already holds their rows, as
/// production does: a template the fixture clones holds none, so a migration that only passes there proves nothing (CLAUDE.md §4).
/// V730: Sun Rồng (501), Kỳ Lân (508) and Xèng (404) lose their switches, the rows that point at them and their lease rows; every other
/// game keeps its own; the reconciliation is clean after it (GameHasItsSwitch); a live round or a crowd pool of theirs stops it.
/// V731: Chắn (408), Cờ Úp (402) and Blackjack (13) the same, with every lever row of theirs and the steers and riggings that name their
/// orders; a live round, a crowd pool or a house fund of theirs stops it.
/// V733: Keno (415), Xì Dách Hoàng Gia (422) and Poker AOF (426) the same, with every row of every table whose foreign key names a switch,
/// the tables read from pg_constraint; coins in an escrow or a seat stack of theirs, a crowd pool or a house fund of theirs stops it.
/// V734: Roulette 3D (427) and Rồng Hổ on the Dual socket (507) the same; Rồng Hổ's rounds stay for the family's store; coins in a round
/// escrow of theirs, a Rồng Hổ round not ended, a crowd pool or a house fund of theirs stops it.
/// V735: Sunwin's versions of four families — Bầu Cua Lộc Thú (16) and Classic (12), Xóc Đĩa Tứ Linh (14) and Classic (9), Lô Đề Nhanh
/// (303), Aviator Sun Phụng (506) — the same as V733, their rounds and draws left where they are; Bắn Cá Thiềm Thừ (400) keeps its
/// switch (it leaves at step 3); a round or a draw of theirs still live, a crowd pool or a house fund of theirs stops it.
/// </summary>
public sealed class RetiredGamesMigrationTests(PostgresFixture fixture)
{
    /// <summary>V721, the newest migration before V730.</summary>
    private const string BeforeV730 = "20261220101000_XiDachAutoDrawTo21";

    /// <summary>V730: the end these tests were written for.</summary>
    private const string V730 = "20261221010000_RemoveSunRongQilinXeng";

    /// <summary>V731: the end the tests of 2B were written for.</summary>
    private const string V731 = "20261221020000_RemoveChanCoUpBlackjack";

    /// <summary>V732, the newest migration before V733.</summary>
    private const string V732 = "20261221030000_RemoveSlotGames";

    /// <summary>V733: the end the tests of 2D were written for.</summary>
    private const string V733 = "20261221040000_RemoveGames426And415And422";

    /// <summary>V734: the end the tests of 2E were written for, and the newest migration before V735.</summary>
    private const string V734 = "20261221050000_RemoveGames427And507";

    /// <summary>V735: the end the tests of 2F were written for.</summary>
    private const string V735 = "20261221060000_RemoveSunwinVersions";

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

    /// <summary>
    /// Every table whose foreign key names a game's switch, as pg_constraint has them at V732, V733 and V734, each by its one game_id column.
    /// V733, V734 and V735 delete their games' rows from each, or are refused by one (a crowd pool, a house fund): a table added to the list
    /// is one they have not been read against.
    /// </summary>
    private const string Referencing =
        "game.card_game,game.chan_hand_order,game.chan_settings,game.coup_arrangement_order,game.coup_bias,game.coup_bot_settings," +
        "game.coup_void_order,game.crowd_pool,game.crowd_settings,game.house_fund,game.maintenance_window,game.poker_bot_settings," +
        "game.poker_deal_bias,game.poker_hole_order";

    /// <summary>The tables of <see cref="Referencing"/>, in order.</summary>
    private const string ReferencingSql =
        """
        SELECT string_agg(c.conrelid::regclass::text, ',' ORDER BY c.conrelid::regclass::text)
          FROM pg_constraint AS c
          JOIN pg_attribute AS a ON a.attrelid = c.conrelid AND a.attnum = c.conkey[1]
         WHERE c.contype = 'f' AND c.confrelid = 'game.game_switch'::regclass AND cardinality(c.conkey) = 1 AND a.attname = 'game_id'
        """;

    /// <summary>The foreign keys to game.game_switch that are not one game_id column: none.</summary>
    private const string OtherKeysSql =
        """
        SELECT count(*)
          FROM pg_constraint AS c
          JOIN pg_attribute AS a ON a.attrelid = c.conrelid AND a.attnum = c.conkey[1]
         WHERE c.contype = 'f' AND c.confrelid = 'game.game_switch'::regclass AND (cardinality(c.conkey) <> 1 OR a.attname <> 'game_id')
        """;

    /// <summary>
    /// The rows of every table of <see cref="Referencing"/> counted by table and game ("table:game=count", a window of the whole site's
    /// game "site"), then the steers and riggings by table, in order.
    /// </summary>
    private static readonly string ReferencingRows =
        "SELECT string_agg(line, ' ' ORDER BY line) FROM ("
        + string.Join(
            " UNION ALL ",
            Referencing.Split(',').Select(table =>
                $"SELECT '{table["game.".Length..]}:' || coalesce(game_id::text, 'site') || '=' || count(*) AS line FROM {table} GROUP BY game_id"))
        + " UNION ALL SELECT 'chan_steer=' || count(*) FROM game.chan_steer"
        + " UNION ALL SELECT 'coup_rigging=' || count(*) FROM game.coup_rigging) AS lines";

    /// <summary>
    /// A row of the three in each table of <see cref="Referencing"/> that holds no money, beside the rows of Poker AOF's bot settings and
    /// deal bias its migrations wrote: applied orders of Chắn and Cờ Úp, with the steer and the rigging that name them beside one of each
    /// that names none; a window of 422 to come beside one of Tài Xỉu (100) and one of the whole site, which stay; Keno's crowd settings,
    /// a copy of Tài Xỉu's. The levers are written with the triggers off: the rounds they name are not made.
    /// </summary>
    private const string WorldOfV733 =
        """
        BEGIN;
        SET LOCAL session_replication_role = replica;
        INSERT INTO game.card_game (game_id) VALUES (426);
        INSERT INTO game.chan_settings (game_id, updated_by) VALUES (415, 'admin:hung');
        WITH ordered AS (
            INSERT INTO game.chan_hand_order (game_id, player_id, kind, status, created_by, round_id, applied_at)
            VALUES (415, 1, 1, 2, 'admin:hung', 1, now() - interval '1 hour')
            RETURNING id, round_id)
        INSERT INTO game.chan_steer (round_id, lever, order_id, target_player, deck, fed, starved)
        SELECT round_id, 2, id, 1, ARRAY(SELECT generate_series(0, 99))::smallint[], '{0}', '{1}' FROM ordered;
        INSERT INTO game.chan_steer (round_id, lever, deck, fed, starved) VALUES (2, 1, ARRAY(SELECT generate_series(0, 99))::smallint[], '{}', '{}');
        INSERT INTO game.coup_bot_settings (game_id) VALUES (422);
        INSERT INTO game.coup_bias (game_id, updated_by) VALUES (422, 'admin:hung');
        WITH ordered AS (
            INSERT INTO game.coup_arrangement_order (game_id, kind, player_id, status, created_by, round_id, applied_at)
            VALUES (426, 1, 1, 2, 'admin:hung', 1, now() - interval '1 hour')
            RETURNING id, round_id)
        INSERT INTO game.coup_rigging (round_id, lever, order_id, player_id, edge) SELECT round_id, 2, id, 1, 1 FROM ordered;
        INSERT INTO game.coup_rigging (round_id, lever, player_id) VALUES (2, 5, 2);
        INSERT INTO game.coup_void_order (game_id, round_id, status, created_by, done_at) VALUES (426, 1, 2, 'admin:hung', now() - interval '1 hour');
        INSERT INTO game.poker_hole_order (game_id, player_id, wish, created_by) VALUES (426, 1, 1, 'admin:hung');
        COMMIT;
        INSERT INTO game.maintenance_window (request_id, game_id, starts_at, ends_at, created_by, created_by_name)
        VALUES (gen_random_uuid(), 422, now() + interval '1 hour', now() + interval '2 hours', 1, 'admin'),
               (gen_random_uuid(), 100, now() + interval '1 hour', now() + interval '2 hours', 1, 'admin'),
               (gen_random_uuid(), NULL, now() + interval '3 hours', now() + interval '4 hours', 1, 'admin');
        INSERT INTO game.crowd_settings
               (game_id, enabled, peak_bettors, peak_stake, hourly_percent, jitter_percent, chunk_ms, share_max, counter_cap, counter_step_max,
                counter_percent, counter_quiet_ms, changed_at, changed_by)
        SELECT 415, enabled, peak_bettors, peak_stake, hourly_percent, jitter_percent, chunk_ms, share_max, counter_cap, counter_step_max,
               counter_percent, counter_quiet_ms, changed_at, changed_by
          FROM game.crowd_settings WHERE game_id = 100;
        """;

    /// <summary>
    /// What the reconciliation finds after V733, at the end of the stream: what the money its test seeds makes it find, the same as it found at
    /// V732 before V733 ran (measured on main 209e30230: one list at both). The seeded transfers name round 1 of their kind and no round
    /// row stands behind them: the Keno escrow kind and reference with no check set left (64, 21), and the 2422 round's 1,000 coins with no bet.
    /// </summary>
    private const string V733Violations =
        "AccountKindHasItsChecks 64\nNoRoundTransactionOutlivesItsRound 1\nNoRoundTransactionOutlivesItsRound 1\nNoRoundTransactionOutlivesItsRound 1\n"
        + "ReferenceKindHasItsChecks 21\nXiDachLiveRoundEscrowHoldsItsStakes 1\nXiDachRoundPaidEachPlayerItsNet 1";

    /// <summary>
    /// What the reconciliation finds after V734, at the end of the stream: what the money its test seeds makes it find (measured on main
    /// 69f68988b with 2E's code). The Roulette escrow kind and reference have no check set left (60, 17); the two Roulette transfers and the
    /// escrow account name round 1, and no Roulette round stands behind them. The Rồng Hổ money names the settled round <see cref="WorldOfV734"/>
    /// writes, and its kinds are still claimed: it finds nothing there.
    /// </summary>
    private const string V734Violations =
        "AccountKindHasItsChecks 60\nNoRoundTransactionOutlivesItsRound 1\nNoRoundTransactionOutlivesItsRound 1\nNoRoundTransactionOutlivesItsRound 1\n"
        + "ReferenceKindHasItsChecks 17";

    /// <summary>
    /// A row of the two in each table of <see cref="Referencing"/> that holds no money: applied orders of Chắn and Cờ Úp, with the steer and
    /// the rigging that name them beside one of each that names none; a window of 507 to come beside one of Tài Xỉu (100) and one of the
    /// whole site, which stay; Roulette's crowd settings, a copy of Tài Xỉu's; a Rồng Hổ round settled an hour ago, which stays. The levers
    /// and the round are written with the triggers off: the rounds the levers name are not made.
    /// </summary>
    private const string WorldOfV734 =
        """
        BEGIN;
        SET LOCAL session_replication_role = replica;
        INSERT INTO game.card_game (game_id) VALUES (427);
        INSERT INTO game.chan_settings (game_id, updated_by) VALUES (507, 'admin:hung');
        WITH ordered AS (
            INSERT INTO game.chan_hand_order (game_id, player_id, kind, status, created_by, round_id, applied_at)
            VALUES (507, 1, 1, 2, 'admin:hung', 1, now() - interval '1 hour')
            RETURNING id, round_id)
        INSERT INTO game.chan_steer (round_id, lever, order_id, target_player, deck, fed, starved)
        SELECT round_id, 2, id, 1, ARRAY(SELECT generate_series(0, 99))::smallint[], '{0}', '{1}' FROM ordered;
        INSERT INTO game.chan_steer (round_id, lever, deck, fed, starved) VALUES (2, 1, ARRAY(SELECT generate_series(0, 99))::smallint[], '{}', '{}');
        INSERT INTO game.coup_bot_settings (game_id) VALUES (427);
        INSERT INTO game.coup_bias (game_id, updated_by) VALUES (427, 'admin:hung');
        WITH ordered AS (
            INSERT INTO game.coup_arrangement_order (game_id, kind, player_id, status, created_by, round_id, applied_at)
            VALUES (507, 1, 1, 2, 'admin:hung', 1, now() - interval '1 hour')
            RETURNING id, round_id)
        INSERT INTO game.coup_rigging (round_id, lever, order_id, player_id, edge) SELECT round_id, 2, id, 1, 1 FROM ordered;
        INSERT INTO game.coup_rigging (round_id, lever, player_id) VALUES (2, 5, 2);
        INSERT INTO game.coup_void_order (game_id, round_id, status, created_by, done_at) VALUES (427, 1, 2, 'admin:hung', now() - interval '1 hour');
        INSERT INTO game.poker_bot_settings (game_id, changed_by) VALUES (507, 'admin:hung');
        INSERT INTO game.poker_deal_bias (game_id, updated_by) VALUES (427, 'admin:hung');
        INSERT INTO game.poker_hole_order (game_id, player_id, wish, created_by) VALUES (507, 1, 1, 'admin:hung');
        INSERT INTO game.rongho_round (game_id, gn, status, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at, closed_at,
                                       settled_at, dragon_card, tiger_card, gem1, gem2, gem3, gem4, gem5)
        SELECT 507, 1, 3, 1000, t, t + interval '1 second', t + interval '2 seconds', t + interval '3 seconds', t + interval '4 seconds',
               t + interval '5 seconds', t + interval '2 seconds', t + interval '4 seconds', 0, 1, 1, 2, 3, 4, 5
          FROM (SELECT now() - interval '1 hour' AS t) AS fixed;
        COMMIT;
        INSERT INTO game.maintenance_window (request_id, game_id, starts_at, ends_at, created_by, created_by_name)
        VALUES (gen_random_uuid(), 507, now() + interval '1 hour', now() + interval '2 hours', 1, 'admin'),
               (gen_random_uuid(), 100, now() + interval '1 hour', now() + interval '2 hours', 1, 'admin'),
               (gen_random_uuid(), NULL, now() + interval '3 hours', now() + interval '4 hours', 1, 'admin');
        INSERT INTO game.crowd_settings
               (game_id, enabled, peak_bettors, peak_stake, hourly_percent, jitter_percent, chunk_ms, share_max, counter_cap, counter_step_max,
                counter_percent, counter_quiet_ms, changed_at, changed_by)
        SELECT 427, enabled, peak_bettors, peak_stake, hourly_percent, jitter_percent, chunk_ms, share_max, counter_cap, counter_step_max,
               counter_percent, counter_quiet_ms, changed_at, changed_by
          FROM game.crowd_settings WHERE game_id = 100;
        """;

    /// <summary>The six games V735 takes, in order.</summary>
    private static readonly short[] SunwinVersions = [9, 12, 14, 16, 303, 506];

    /// <summary>The rounds and draws of the four families, counted by table and game ("table:game=count"), in order: V735 leaves every one.</summary>
    private const string RoundsOfV735 =
        """
        SELECT string_agg(line, ' ' ORDER BY line) FROM (
            SELECT 'baucua_round:' || game_id || '=' || count(*) AS line FROM game.baucua_round GROUP BY game_id
            UNION ALL SELECT 'xocdia_round:' || game_id || '=' || count(*) FROM game.xocdia_round GROUP BY game_id
            UNION ALL SELECT 'aviator_round:' || game_id || '=' || count(*) FROM game.aviator_round GROUP BY game_id
            UNION ALL SELECT 'lode_draw:' || game_id || '=' || count(*) FROM game.lode_draw GROUP BY game_id) AS lines
        """;

    /// <summary>
    /// A row of the six in each table of <see cref="Referencing"/> that holds no money: applied orders of Chắn and Cờ Úp, with the steer and
    /// the rigging that name them beside one of each that names none; a window of 14 to come beside one of Tài Xỉu (100) and one of the
    /// whole site, which stay; 506's crowd settings, a copy of Tài Xỉu's. A round or a draw of each family's removed versions, voided, and
    /// a round taking bets of Bầu Cua Bonus (3012) and of Aviator Classic (2506): rounds stay, and a live round of a version that stays
    /// stops nothing. Written with the triggers off: the rounds the levers name, the rooms and the players are not made.
    /// </summary>
    private const string WorldOfV735 =
        """
        BEGIN;
        SET LOCAL session_replication_role = replica;
        INSERT INTO game.card_game (game_id) VALUES (9);
        INSERT INTO game.chan_settings (game_id, updated_by) VALUES (14, 'admin:hung');
        WITH ordered AS (
            INSERT INTO game.chan_hand_order (game_id, player_id, kind, status, created_by, round_id, applied_at)
            VALUES (12, 1, 1, 2, 'admin:hung', 1, now() - interval '1 hour')
            RETURNING id, round_id)
        INSERT INTO game.chan_steer (round_id, lever, order_id, target_player, deck, fed, starved)
        SELECT round_id, 2, id, 1, ARRAY(SELECT generate_series(0, 99))::smallint[], '{0}', '{1}' FROM ordered;
        INSERT INTO game.chan_steer (round_id, lever, deck, fed, starved) VALUES (2, 1, ARRAY(SELECT generate_series(0, 99))::smallint[], '{}', '{}');
        INSERT INTO game.coup_bot_settings (game_id) VALUES (16);
        INSERT INTO game.coup_bias (game_id, updated_by) VALUES (16, 'admin:hung');
        WITH ordered AS (
            INSERT INTO game.coup_arrangement_order (game_id, kind, player_id, status, created_by, round_id, applied_at)
            VALUES (303, 1, 1, 2, 'admin:hung', 1, now() - interval '1 hour')
            RETURNING id, round_id)
        INSERT INTO game.coup_rigging (round_id, lever, order_id, player_id, edge) SELECT round_id, 2, id, 1, 1 FROM ordered;
        INSERT INTO game.coup_rigging (round_id, lever, player_id) VALUES (2, 5, 2);
        INSERT INTO game.coup_void_order (game_id, round_id, status, created_by, done_at) VALUES (303, 1, 2, 'admin:hung', now() - interval '1 hour');
        INSERT INTO game.poker_bot_settings (game_id, changed_by) VALUES (506, 'admin:hung');
        INSERT INTO game.poker_deal_bias (game_id, updated_by) VALUES (506, 'admin:hung');
        INSERT INTO game.poker_hole_order (game_id, player_id, wish, created_by) VALUES (506, 1, 1, 'admin:hung');
        INSERT INTO game.baucua_round (game_id, gn, status, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at, closed_at,
                                       voided_at, die1, die2, die3)
        SELECT game, 1, 4, 1000, t, t + interval '1 second', t + interval '2 seconds', t + interval '3 seconds', t + interval '4 seconds',
               t + interval '5 seconds', t + interval '2 seconds', t + interval '3 seconds', 0, 1, 2
          FROM (SELECT now() - interval '1 hour' AS t) AS fixed, (VALUES (12), (16)) AS games (game);
        INSERT INTO game.baucua_round (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at, die1, die2, die3)
        VALUES (3012, 1, 1000, now() - interval '2 seconds', now() - interval '1 second', now() + interval '20 seconds',
                now() + interval '22 seconds', now() + interval '30 seconds', now() + interval '32 seconds', 0, 1, 2);
        INSERT INTO game.xocdia_round (game_id, room, gn, status, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                       closed_at, voided_at, coin1, coin2, coin3, coin4, result_key, md5)
        SELECT game, 0, 1, 4, 1000, t, t + interval '1 second', t + interval '2 seconds', t + interval '3 seconds', t + interval '4 seconds',
               t + interval '5 seconds', t + interval '2 seconds', t + interval '3 seconds', 1, 0, 1, 0, k, md5('1-0-1-0|' || k)
          FROM (SELECT now() - interval '1 hour' AS t, repeat('a', 32) AS k) AS fixed, (VALUES (9), (14)) AS games (game);
        INSERT INTO game.aviator_round (game_id, gn, status, opens_at, closes_at, flies_at, ends_at, crash_to_end_ms, rest_ms, script_seed,
                                        closed_at, voided_at)
        SELECT 506, 1, 4, t, t + interval '8 seconds', t + interval '11 seconds', t + interval '60 seconds', 2000, 3000, 42,
               t + interval '8 seconds', t + interval '9 seconds'
          FROM (SELECT now() - interval '1 hour' AS t) AS fixed;
        INSERT INTO game.aviator_round (game_id, gn, opens_at, closes_at, flies_at, ends_at, crash_to_end_ms, rest_ms, script_seed)
        VALUES (2506, 1, now() - interval '2 seconds', now() + interval '8 seconds', now() + interval '11 seconds', now() + interval '60 seconds',
                2000, 3000, 42);
        INSERT INTO game.lode_draw (game_id, stream, draw_key, business_day, region, opens_at, closes_at, settles_at, status, closed_at, voided_at)
        SELECT 303, '60', '20260101-0001', date '2026-01-01', 1, t, t + interval '1 minute', t + interval '78 seconds', 4,
               t + interval '1 minute', t + interval '78 seconds'
          FROM (SELECT timestamptz '2026-01-01 00:00+07' AS t) AS fixed;
        COMMIT;
        INSERT INTO game.maintenance_window (request_id, game_id, starts_at, ends_at, created_by, created_by_name)
        VALUES (gen_random_uuid(), 14, now() + interval '1 hour', now() + interval '2 hours', 1, 'admin'),
               (gen_random_uuid(), 100, now() + interval '1 hour', now() + interval '2 hours', 1, 'admin'),
               (gen_random_uuid(), NULL, now() + interval '3 hours', now() + interval '4 hours', 1, 'admin');
        INSERT INTO game.crowd_settings
               (game_id, enabled, peak_bettors, peak_stake, hourly_percent, jitter_percent, chunk_ms, share_max, counter_cap, counter_step_max,
                counter_percent, counter_quiet_ms, changed_at, changed_by)
        SELECT 506, enabled, peak_bettors, peak_stake, hourly_percent, jitter_percent, chunk_ms, share_max, counter_cap, counter_step_max,
               counter_percent, counter_quiet_ms, changed_at, changed_by
          FROM game.crowd_settings WHERE game_id = 100;
        """;

    /// <summary>Rồng Hổ's rounds, counted by game.</summary>
    private const string RongHoRounds =
        "SELECT coalesce(string_agg(game_id || '=' || n, ',' ORDER BY game_id), '') FROM (SELECT game_id, count(*) AS n FROM game.rongho_round GROUP BY game_id) AS g";

    /// <summary>Every ledger account: id, kind, balance and the count of its entries, in order.</summary>
    private const string Accounts =
        "SELECT string_agg(id || ':' || kind || ':' || balance || ':' || entry_seq, ',' ORDER BY id) FROM ledger.account";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task V730_takes_the_three_games_switches_leases_and_the_rows_pointing_at_them_and_leaves_the_rest()
    {
        string? switchesBefore = null;
        ReconciliationReport? report = null;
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
            },
            V730,
            atLatest: async db => report = await ReconcileAsync(db));

        AssertReconciledClean(report);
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
        ReconciliationReport? report = null;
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
            },
            V731,
            atLatest: async db => report = await ReconcileAsync(db));

        AssertReconciledClean(report);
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

    [Fact]
    public async Task V733_takes_the_three_games_switches_leases_and_every_row_pointing_at_them_and_leaves_the_rest()
    {
        string? switchesBefore = null;
        string? rowsBefore = null;
        string? accounts = null;
        ReconciliationReport? report = null;
        await fixture.MigrateThroughWithStoresAsync(
            V732,
            async db =>
            {
                Assert.Equal(Referencing, await ScalarAsync<string>(db.Admin, ReferencingSql));
                Assert.Equal(0L, await ScalarAsync<long>(db.Admin, OtherKeysSql));
                await ExecuteAsync(db.Admin, WorldOfV733);
                rowsBefore = await ScalarAsync<string>(db.Admin, ReferencingRows);
                Assert.Equal(
                    "card_game:426=1 chan_hand_order:415=1 chan_settings:415=1 coup_arrangement_order:426=1 coup_bias:422=1 coup_bot_settings:422=1 "
                    + "coup_void_order:426=1 crowd_settings:415=1 maintenance_window:422=1 poker_bot_settings:426=1 poker_deal_bias:426=1 "
                    + "poker_hole_order:426=1",
                    string.Join(' ', rowsBefore.Split(' ').Where(OfTheThree)));
                Assert.Contains("chan_steer=2", rowsBefore, StringComparison.Ordinal);
                Assert.Contains("coup_rigging=2", rowsBefore, StringComparison.Ordinal);
                Assert.Contains("maintenance_window:100=1", rowsBefore, StringComparison.Ordinal);
                Assert.Contains("maintenance_window:site=1", rowsBefore, StringComparison.Ordinal);
                switchesBefore = await ScalarAsync<string>(db.Admin, SwitchesAndLeases);
                Assert.Equal(
                    "415,422,426 / 415,422,426",
                    string.Join(" / ", switchesBefore.Split(" / ").Select(list => string.Join(',', list.Split(',').Where(id => id is "415" or "422" or "426")))));

                // Money that stops nothing: a Keno escrow paid back to nothing, and coins in the escrow (66) of a round of 2422, the Xì
                // Dách that stays, beside 422 in the same kind.
                var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
                var kenoEscrow = await db.Ledger.EnsureAccountAsync(AccountKind.KenoRoundEscrow, 1, Ct);
                await TransferAsync(db, "v733:keno:in", player.Main, kenoEscrow, 500, LedgerReferenceKind.KenoRound);
                await TransferAsync(db, "v733:keno:out", kenoEscrow, player.Main, 500, LedgerReferenceKind.KenoRound);
                var round = await XiDachRoundAsync(db, 2422);
                var xiDachEscrow = await db.Ledger.EnsureAccountAsync(AccountKind.XiDachRoundEscrow, round, Ct);
                await TransferAsync(db, "v733:xidach:in", player.Main, xiDachEscrow, 1_000, LedgerReferenceKind.XiDachRound);
                accounts = await ScalarAsync<string>(db.Admin, Accounts);
            },
            async db =>
            {
                Assert.Equal(Referencing, await ScalarAsync<string>(db.Admin, ReferencingSql));
                Assert.Equal(Without(switchesBefore!, 415, 422, 426), await ScalarAsync<string>(db.Admin, SwitchesAndLeases));
                Assert.Equal(
                    string.Join(' ', rowsBefore!.Split(' ').Where(line => !OfTheThree(line)))
                        .Replace("chan_steer=2", "chan_steer=1", StringComparison.Ordinal)
                        .Replace("coup_rigging=2", "coup_rigging=1", StringComparison.Ordinal),
                    await ScalarAsync<string>(db.Admin, ReferencingRows));
                Assert.Equal(accounts, await ScalarAsync<string>(db.Admin, Accounts));
            },
            V733,
            atLatest: async db => report = await ReconcileAsync(db));

        // The reconciliation finds only what the money seeded above makes it find, and no lease without its switch.
        Assert.NotNull(report);
        Assert.True(report.AccountsExamined > 0, "the reconciliation saw no ledger account");
        var violations = Violations(report);
        Assert.Equal(V733Violations, violations);
        Assert.DoesNotContain(nameof(ReconciliationCheck.GameHasItsSwitch), violations, StringComparison.Ordinal);
    }

    /// <summary>
    /// Refused, with what stops it named: coins in a Keno round's escrow, a Poker AOF seat's stack or the escrow of a 422 round, a crowd pool
    /// of theirs (a crowd player whose coins are the game's) or a house fund of theirs (a ledger account of the game's). The migration is one
    /// transaction: nothing of it stays.
    /// </summary>
    [Theory]
    [InlineData("keno-escrow", "holds coins")]
    [InlineData("poker-stack", "holds coins")]
    [InlineData("xidach-escrow", "holds coins")]
    [InlineData("crowd-pool", "a crowd pool")]
    [InlineData("house-fund", "a house fund")]
    public async Task V733_stops_on_coins_a_crowd_pool_or_a_house_fund_of_theirs(string what, string said)
    {
        var refused = await Record.ExceptionAsync(() => fixture.MigrateThroughWithStoresAsync(
            V732,
            db => SeedOfV733Async(db, what),
            _ => throw new InvalidOperationException("V733 went through"),
            V733));

        var postgres = Assert.IsType<PostgresException>(refused);
        Assert.Equal("P0001", postgres.SqlState);
        Assert.Contains(said, postgres.MessageText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task V734_takes_the_two_games_switches_leases_and_every_row_pointing_at_them_and_leaves_rong_ho_s_rounds()
    {
        string? switchesBefore = null;
        string? rowsBefore = null;
        string? accounts = null;
        ReconciliationReport? report = null;
        await fixture.MigrateThroughWithStoresAsync(
            V733,
            async db =>
            {
                Assert.Equal(Referencing, await ScalarAsync<string>(db.Admin, ReferencingSql));
                Assert.Equal(0L, await ScalarAsync<long>(db.Admin, OtherKeysSql));
                await ExecuteAsync(db.Admin, WorldOfV734);
                rowsBefore = await ScalarAsync<string>(db.Admin, ReferencingRows);
                Assert.Equal(
                    "card_game:427=1 chan_hand_order:507=1 chan_settings:507=1 coup_arrangement_order:507=1 coup_bias:427=1 coup_bot_settings:427=1 "
                    + "coup_void_order:427=1 crowd_settings:427=1 maintenance_window:507=1 poker_bot_settings:507=1 poker_deal_bias:427=1 "
                    + "poker_hole_order:507=1",
                    string.Join(' ', rowsBefore.Split(' ').Where(OfTheTwo)));
                Assert.Contains("chan_steer=2", rowsBefore, StringComparison.Ordinal);
                Assert.Contains("coup_rigging=2", rowsBefore, StringComparison.Ordinal);
                Assert.Contains("maintenance_window:100=1", rowsBefore, StringComparison.Ordinal);
                Assert.Contains("maintenance_window:site=1", rowsBefore, StringComparison.Ordinal);
                Assert.Equal("507=1", await ScalarAsync<string>(db.Admin, RongHoRounds));
                switchesBefore = await ScalarAsync<string>(db.Admin, SwitchesAndLeases);
                Assert.Equal(
                    "427,507 / 427,507",
                    string.Join(" / ", switchesBefore.Split(" / ").Select(list => string.Join(',', list.Split(',').Where(id => id is "427" or "507")))));

                // Money that stops nothing: the escrows of a Roulette round and of the settled Rồng Hổ round, each paid back to nothing.
                var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
                var rouletteEscrow = await db.Ledger.EnsureAccountAsync(AccountKind.RouletteRoundEscrow, 1, Ct);
                await TransferAsync(db, "v734:roulette:in", player.Main, rouletteEscrow, 500, LedgerReferenceKind.RouletteRound);
                await TransferAsync(db, "v734:roulette:out", rouletteEscrow, player.Main, 500, LedgerReferenceKind.RouletteRound);
                var rongHoEscrow = await db.Ledger.EnsureAccountAsync(AccountKind.RongHoRoundEscrow, 1, Ct);
                await TransferAsync(db, "v734:rongho:in", player.Main, rongHoEscrow, 700, LedgerReferenceKind.RongHoRound);
                await TransferAsync(db, "v734:rongho:out", rongHoEscrow, player.Main, 700, LedgerReferenceKind.RongHoRound);
                accounts = await ScalarAsync<string>(db.Admin, Accounts);
            },
            async db =>
            {
                Assert.Equal(Referencing, await ScalarAsync<string>(db.Admin, ReferencingSql));
                Assert.Equal(Without(switchesBefore!, 427, 507), await ScalarAsync<string>(db.Admin, SwitchesAndLeases));
                Assert.Equal(
                    string.Join(' ', rowsBefore!.Split(' ').Where(line => !OfTheTwo(line)))
                        .Replace("chan_steer=2", "chan_steer=1", StringComparison.Ordinal)
                        .Replace("coup_rigging=2", "coup_rigging=1", StringComparison.Ordinal),
                    await ScalarAsync<string>(db.Admin, ReferencingRows));
                Assert.Equal("507=1", await ScalarAsync<string>(db.Admin, RongHoRounds));
                Assert.Equal(accounts, await ScalarAsync<string>(db.Admin, Accounts));
            },
            V734,
            atLatest: async db => report = await ReconcileAsync(db));

        // The reconciliation finds only what the money seeded above makes it find, and no lease without its switch.
        Assert.NotNull(report);
        Assert.True(report.AccountsExamined > 0, "the reconciliation saw no ledger account");
        var violations = Violations(report);
        Assert.Equal(V734Violations, violations);
        Assert.DoesNotContain(nameof(ReconciliationCheck.GameHasItsSwitch), violations, StringComparison.Ordinal);
    }

    /// <summary>
    /// Refused, with what stops it named: coins in the escrow of a Roulette or a Rồng Hổ round, a Rồng Hổ round open, closed or frozen to
    /// void (its store stays and no host would end it), a crowd pool of theirs or a house fund of theirs. The migration is one transaction:
    /// nothing of it stays.
    /// </summary>
    [Theory]
    [InlineData("roulette-escrow", "holds coins")]
    [InlineData("rongho-escrow", "holds coins")]
    [InlineData("rongho-open", "is not ended")]
    [InlineData("rongho-closed", "is not ended")]
    [InlineData("rongho-voiding", "is not ended")]
    [InlineData("crowd-pool", "a crowd pool")]
    [InlineData("house-fund", "a house fund")]
    public async Task V734_stops_on_coins_a_round_not_ended_a_crowd_pool_or_a_house_fund_of_theirs(string what, string said)
    {
        var refused = await Record.ExceptionAsync(() => fixture.MigrateThroughWithStoresAsync(
            V733,
            db => SeedOfV734Async(db, what),
            _ => throw new InvalidOperationException("V734 went through"),
            V734));

        var postgres = Assert.IsType<PostgresException>(refused);
        Assert.Equal("P0001", postgres.SqlState);
        Assert.Contains(said, postgres.MessageText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task V735_takes_the_six_versions_switches_leases_and_every_row_pointing_at_them_and_leaves_their_rounds_and_400s()
    {
        string? switchesBefore = null;
        string? rowsBefore = null;
        string? roundsBefore = null;
        string? accounts = null;
        ReconciliationReport? report = null;
        await fixture.MigrateThroughWithStoresAsync(
            V734,
            async db =>
            {
                Assert.Equal(Referencing, await ScalarAsync<string>(db.Admin, ReferencingSql));
                Assert.Equal(0L, await ScalarAsync<long>(db.Admin, OtherKeysSql));
                await ExecuteAsync(db.Admin, WorldOfV735);
                rowsBefore = await ScalarAsync<string>(db.Admin, ReferencingRows);
                roundsBefore = await ScalarAsync<string>(db.Admin, RoundsOfV735);

                // The world saw a row of the six in every table that points at a switch and holds no money, and rows of games that stay.
                Assert.Equal(
                    "card_game:9=1 chan_hand_order:12=1 chan_settings:14=1 coup_arrangement_order:303=1 coup_bias:16=1 coup_bot_settings:16=1 "
                    + "coup_void_order:303=1 crowd_settings:506=1 maintenance_window:14=1 poker_bot_settings:506=1 poker_deal_bias:506=1 "
                    + "poker_hole_order:506=1",
                    string.Join(' ', rowsBefore.Split(' ').Where(OfTheSix)));
                Assert.Contains("chan_steer=2", rowsBefore, StringComparison.Ordinal);
                Assert.Contains("coup_rigging=2", rowsBefore, StringComparison.Ordinal);
                Assert.Contains("maintenance_window:100=1", rowsBefore, StringComparison.Ordinal);
                Assert.Contains("maintenance_window:site=1", rowsBefore, StringComparison.Ordinal);
                Assert.Equal(
                    "aviator_round:2506=1 aviator_round:506=1 baucua_round:12=1 baucua_round:16=1 baucua_round:3012=1 lode_draw:303=1 "
                    + "xocdia_round:14=1 xocdia_round:9=1",
                    roundsBefore);
                switchesBefore = await ScalarAsync<string>(db.Admin, SwitchesAndLeases);
                Assert.Equal("9,12,14,16,303,400,506 / 9,12,14,16,303,506", Only(switchesBefore, [.. SunwinVersions, 400]));
                accounts = await ScalarAsync<string>(db.Admin, Accounts);
            },
            async db =>
            {
                Assert.Equal(Referencing, await ScalarAsync<string>(db.Admin, ReferencingSql));
                var switches = await ScalarAsync<string>(db.Admin, SwitchesAndLeases);
                Assert.Equal(Without(switchesBefore!, SunwinVersions), switches);

                // 🔴 Bắn Cá Thiềm Thừ (400) keeps its switch: it leaves with the Sunwin wire (step 3), not here. It holds no lease, before
                // V735 or after (V340: each player's session serves it).
                Assert.Equal("400 / ", Only(switches, [.. SunwinVersions, 400]));
                Assert.Equal(
                    string.Join(' ', rowsBefore!.Split(' ').Where(line => !OfTheSix(line)))
                        .Replace("chan_steer=2", "chan_steer=1", StringComparison.Ordinal)
                        .Replace("coup_rigging=2", "coup_rigging=1", StringComparison.Ordinal),
                    await ScalarAsync<string>(db.Admin, ReferencingRows));
                Assert.Equal(roundsBefore, await ScalarAsync<string>(db.Admin, RoundsOfV735));
                Assert.Equal(accounts, await ScalarAsync<string>(db.Admin, Accounts));
            },
            V735,
            atLatest: async db => report = await ReconcileAsync(db));

        // No lease without its switch, and nothing else: the world holds no money.
        AssertReconciledClean(report);
    }

    /// <summary>
    /// Refused, with what stops it named: a round of the six not yet settled or voided — taking bets, closed, or frozen to be refunded —, a
    /// draw of 303 taking tickets, a crowd pool of theirs or a house fund of theirs. The migration is one transaction: nothing of
    /// it stays.
    /// </summary>
    [Theory]
    [InlineData("baucua-16-open", "still live")]
    [InlineData("baucua-12-frozen", "still live")]
    [InlineData("xocdia-14-closed", "still live")]
    [InlineData("xocdia-9-open", "still live")]
    [InlineData("aviator-506-closed", "still live")]
    [InlineData("lode-303-open", "still live")]
    [InlineData("crowd-pool", "a crowd pool")]
    [InlineData("house-fund", "a house fund")]
    public async Task V735_stops_on_a_live_round_or_draw_a_crowd_pool_or_a_house_fund_of_theirs(string what, string said)
    {
        var refused = await Record.ExceptionAsync(() => fixture.MigrateThroughWithStoresAsync(
            V734,
            db => ExecuteAsync(db.Admin, SeedOfV735(what)),
            _ => throw new InvalidOperationException("V735 went through"),
            V735));

        var postgres = Assert.IsType<PostgresException>(refused);
        Assert.Equal("P0001", postgres.SqlState);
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

    /// <summary>Coins through the ledger, as a round or a seat takes them; the crowd pool and the house fund as <see cref="SeedOfV731"/> writes them.</summary>
    private static async Task SeedOfV733Async(TestDatabase db, string what)
    {
        if (what is "crowd-pool" or "house-fund")
        {
            await ExecuteAsync(
                db.Admin,
                "BEGIN; SET LOCAL session_replication_role = replica;\n" + what switch
                {
                    "crowd-pool" => "INSERT INTO game.crowd_pool (game_id, side, player_id) VALUES (415, 1, -1);",
                    _ =>
                        """
                        WITH fund AS (INSERT INTO ledger.account (kind, allow_negative, singleton, owner_id) VALUES (75, false, false, 426) RETURNING id)
                        INSERT INTO game.house_fund (game_id, account_id) SELECT 426, id FROM fund;
                        """,
                } + "\nCOMMIT;");
            return;
        }

        var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
        var (kind, owner, reference) = what switch
        {
            "keno-escrow" => (AccountKind.KenoRoundEscrow, 1L, LedgerReferenceKind.KenoRound),
            "poker-stack" => (AccountKind.PokerSeatStack, 1L, LedgerReferenceKind.PokerSeat),
            "xidach-escrow" => (AccountKind.XiDachRoundEscrow, await XiDachRoundAsync(db, 422), LedgerReferenceKind.XiDachRound),
            _ => throw new ArgumentOutOfRangeException(nameof(what), what, null),
        };
        var escrow = await db.Ledger.EnsureAccountAsync(kind, owner, Ct);
        await TransferAsync(db, $"v733:{what}", player.Main, escrow, 1, reference);
    }

    /// <summary>A line of <see cref="ReferencingRows"/> of one of the three.</summary>
    private static bool OfTheThree(string line) =>
        line.Contains(":415=", StringComparison.Ordinal) || line.Contains(":422=", StringComparison.Ordinal) || line.Contains(":426=", StringComparison.Ordinal);

    /// <summary>
    /// Coins through the ledger, as a round takes them; a Rồng Hổ round with the triggers off, in the status named and with no bet; the crowd
    /// pool and the house fund as <see cref="SeedOfV731"/> writes them.
    /// </summary>
    private static async Task SeedOfV734Async(TestDatabase db, string what)
    {
        if (what is "roulette-escrow" or "rongho-escrow")
        {
            var player = await new TaiXiuWorld(db).PlayerAsync(10_000, Ct);
            var (kind, reference) = what == "roulette-escrow"
                ? (AccountKind.RouletteRoundEscrow, LedgerReferenceKind.RouletteRound)
                : (AccountKind.RongHoRoundEscrow, LedgerReferenceKind.RongHoRound);
            var escrow = await db.Ledger.EnsureAccountAsync(kind, 1, Ct);
            await TransferAsync(db, $"v734:{what}", player.Main, escrow, 1, reference);
            return;
        }

        await ExecuteAsync(
            db.Admin,
            "BEGIN; SET LOCAL session_replication_role = replica;\n" + what switch
            {
                "rongho-open" => RongHoRoundOf(1, closed: false),
                "rongho-closed" => RongHoRoundOf(2, closed: true),
                "rongho-voiding" => RongHoRoundOf(5, closed: true),
                "crowd-pool" => "INSERT INTO game.crowd_pool (game_id, side, player_id) VALUES (427, 1, -1);",
                "house-fund" =>
                    """
                    WITH fund AS (INSERT INTO ledger.account (kind, allow_negative, singleton, owner_id) VALUES (75, false, false, 507) RETURNING id)
                    INSERT INTO game.house_fund (game_id, account_id) SELECT 507, id FROM fund;
                    """,
                _ => throw new ArgumentOutOfRangeException(nameof(what), what, null),
            } + "\nCOMMIT;");
    }

    /// <summary>A round of Rồng Hổ 507 in <paramref name="status"/>, opened a second ago and still in its schedule.</summary>
    private static string RongHoRoundOf(short status, bool closed) =>
        $"""
        INSERT INTO game.rongho_round (game_id, gn, status, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at, closed_at,
                                       dragon_card, tiger_card, gem1, gem2, gem3, gem4, gem5)
        SELECT 507, 1, {status}, 1000, t, t + interval '1 minute', t + interval '2 minutes', t + interval '3 minutes', t + interval '4 minutes',
               t + interval '5 minutes', {(closed ? "t + interval '1 second'" : "NULL")}, 0, 1, 1, 2, 3, 4, 5
          FROM (SELECT now() - interval '1 second' AS t) AS fixed;
        """;

    /// <summary>A line of <see cref="ReferencingRows"/> of one of the two.</summary>
    private static bool OfTheTwo(string line) =>
        line.Contains(":427=", StringComparison.Ordinal) || line.Contains(":507=", StringComparison.Ordinal);
    /// <summary>Each row with the triggers off, so that it needs no room, player or crowd player of its own.</summary>
    private static string SeedOfV735(string what) =>
        "BEGIN; SET LOCAL session_replication_role = replica;\n" + what switch
        {
            "baucua-16-open" =>
                """
                INSERT INTO game.baucua_round (game_id, gn, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at, die1, die2, die3)
                VALUES (16, 1, 1000, now() - interval '2 seconds', now() - interval '1 second', now() + interval '20 seconds',
                        now() + interval '22 seconds', now() + interval '30 seconds', now() + interval '32 seconds', 0, 1, 2);
                """,
            "baucua-12-frozen" =>
                """
                INSERT INTO game.baucua_round (game_id, gn, status, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at, closed_at,
                                               die1, die2, die3)
                VALUES (12, 1, 5, 1000, now() - interval '20 seconds', now() - interval '19 seconds', now() - interval '2 seconds',
                        now() + interval '2 seconds', now() + interval '10 seconds', now() + interval '12 seconds', now() - interval '2 seconds', 0, 1, 2);
                """,
            "xocdia-14-closed" or "xocdia-9-open" =>
                $"""
                INSERT INTO game.xocdia_round (game_id, room, gn, status, min_stake, opens_at, betting_at, closes_at, reveals_at, settles_at, ends_at,
                                               closed_at, coin1, coin2, coin3, coin4, result_key, md5)
                SELECT {(what == "xocdia-9-open" ? "9, 0, 1, 1" : "14, 0, 1, 2")}, 1000, now() - interval '20 seconds', now() - interval '19 seconds',
                       now() - interval '2 seconds', now() + interval '2 seconds', now() + interval '10 seconds', now() + interval '12 seconds',
                       {(what == "xocdia-9-open" ? "NULL" : "now() - interval '2 seconds'")}, 1, 0, 1, 0, k, md5('1-0-1-0|' || k)
                  FROM (SELECT repeat('a', 32) AS k) AS v;
                """,
            "aviator-506-closed" =>
                """
                INSERT INTO game.aviator_round (game_id, gn, status, opens_at, closes_at, flies_at, ends_at, crash_to_end_ms, rest_ms, script_seed, closed_at)
                VALUES (506, 1, 2, now() - interval '10 seconds', now() - interval '2 seconds', now() + interval '1 second', now() + interval '60 seconds',
                        2000, 3000, 42, now() - interval '2 seconds');
                """,
            "lode-303-open" =>
                """
                INSERT INTO game.lode_draw (game_id, stream, draw_key, business_day, region, opens_at, closes_at, settles_at)
                VALUES (303, '60', '20260101-0001', date '2026-01-01', 1, now() - interval '10 seconds', now() + interval '50 seconds',
                        now() + interval '68 seconds');
                """,
            "crowd-pool" => "INSERT INTO game.crowd_pool (game_id, side, player_id) VALUES (14, 1, -1);",
            "house-fund" =>
                """
                WITH fund AS (INSERT INTO ledger.account (kind, allow_negative, singleton, owner_id) VALUES (75, false, false, 303) RETURNING id)
                INSERT INTO game.house_fund (game_id, account_id) SELECT 303, id FROM fund;
                """,
            _ => throw new ArgumentOutOfRangeException(nameof(what), what, null),
        } + "\nCOMMIT;";

    /// <summary>A line of <see cref="ReferencingRows"/> of one of the six.</summary>
    private static bool OfTheSix(string line) =>
        SunwinVersions.Any(game => line.Contains($":{game}=", StringComparison.Ordinal));

    /// <summary>"switches / leases" with only <paramref name="games"/>, in each list.</summary>
    private static string Only(string switchesAndLeases, short[] games) =>
        string.Join(
            " / ",
            switchesAndLeases.Split(" / ").Select(list => string.Join(',', list.Split(',').Where(id => games.Contains(short.Parse(id, CultureInfo.InvariantCulture))))));

    /// <summary>What the reconciliation finds, one "check subject" a line, in order.</summary>
    private static string Violations(ReconciliationReport report) =>
        string.Join('\n', report.Violations.Select(v => $"{v.Check} {v.Subject}").Order(StringComparer.Ordinal));

    /// <summary>A reconciliation of the whole database, as the worker runs it. Run at the end of the stream (the fixture's atLatest).</summary>
    private static Task<ReconciliationReport> ReconcileAsync(TestDatabase db) =>
        new LedgerReconciler(
                db.App,
                new OutboxMonitor(db.App),
                Options.Create(new ReconciliationOptions { OutboxLagThreshold = TimeSpan.FromHours(1) }),
                new RecordingLogger<LedgerReconciler>())
            .RunAsync(Ct);

    /// <summary>The reconciliation ran at the end of the stream, over a ledger it saw, and found nothing.</summary>
    private static void AssertReconciledClean(ReconciliationReport? report)
    {
        Assert.NotNull(report);
        Assert.True(report.AccountsExamined > 0, "the reconciliation saw no ledger account");
        Assert.True(report.IsClean, string.Join("; ", report.Violations.Select(v => $"{v.Check} {v.Subject}: {v.Detail}")));
    }

    /// <summary>A round of a Xì Dách version, opened at its first table, betting for an hour, with nothing bet.</summary>
    private static Task<long> XiDachRoundAsync(TestDatabase db, short gameId) =>
        ScalarAsync<long>(
            db.Admin,
            $"""
            INSERT INTO game.xidach_round (game_id, table_id, gn, rules_version, solo, stake, main_most, side_least, side_most, opens_at, betting_at, closes_at)
            SELECT t.game_id, t.id, 1, 1, false, t.stake, t.main_most, t.side_least, t.side_most, now() - interval '1 second', now(), now() + interval '1 hour'
              FROM game.xidach_table AS t
             WHERE t.game_id = {gameId}
             ORDER BY t.id
             LIMIT 1
            RETURNING id
            """);

    private static async Task TransferAsync(TestDatabase db, string key, AccountId from, AccountId to, long amount, short referenceKind) =>
        await db.Ledger.PostAsync(
            LedgerCommand.Create(IdempotencyKey.From(key), TransactionKind.Transfer, [new Posting(from, -amount), new Posting(to, amount)], new LedgerReference(referenceKind, 1)),
            Ct);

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
