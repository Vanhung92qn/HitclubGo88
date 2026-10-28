-- The admin pages' SECURITY DEFINER functions get owners of their own (lead, 2026-10-29). The six were created by V037–V092
-- and so belonged to the role that ran the migrations — a SUPERUSER on production (pg_proc) — against CLAUDE.md §3.3 ("a
-- SECURITY DEFINER function belongs to a NOLOGIN role of its own with exactly the rights it needs") and
-- LedgerBypassTests.No_security_definer_function_is_owned_by_a_superuser, red with six offenders. Two NOLOGIN roles now own
-- them, as V015's outbox_pruner, V016's ledger_compactor and V017's bot_renamer own theirs — never the role that migrates:
--   admin_board_reader  game.taixiu_admin_table, game.baucua_admin_table, game.xocdia_admin_table,
--                       game.live_round_has_real_bettor                                         reads, nothing written
--   jackpot_asker       game.admin_ask_baucua_jackpot, game.admin_ask_xocdia_jackpot          reads the round open, writes
--                                                                                            one ask (game.jackpot_pop)
-- Each role is given what its functions read and write and nothing else; the functions, their bodies and who may EXECUTE
-- them (backoffice_app alone) do not change. jackpot_pop's trigger (V033) fires on a POP (status 2) only, never on an ask.
--
-- taixiu_admin_table reads each bettor's lifetime net through report.player_lifetime, an INVOKER function over every
-- game's rounds (report.round_positions, last V101): what those read, admin_board_reader reads too. A game whose rounds
-- join report.round_positions later grants admin_board_reader SELECT on them in the same migration — AdminDefinerTests
-- runs the function over a live bettor, and it fails "permission denied" otherwise.
--
-- Live: two roles, grants and owners; no table is rewritten, nothing a running round holds is locked for long (LiveMigration
-- gives way to a lock it cannot have and tries again).

DO $$
DECLARE
    owner_role text;
    offending  text;
BEGIN
    FOREACH owner_role IN ARRAY ARRAY['admin_board_reader', 'jackpot_asker'] LOOP
        IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = owner_role) THEN
            EXECUTE format('CREATE ROLE %I', owner_role);
        END IF;

        -- A member of the role would borrow every read it has; the role a member of anything could do more than this file
        -- says. Refused loudly, never revoked silently (as V002 and V017 do for theirs).
        SELECT string_agg(format('%s is a member of %s', m.member::regrole, m.roleid::regrole), '; ')
          INTO offending
          FROM pg_catalog.pg_auth_members AS m
         WHERE m.member = owner_role::regrole OR m.roleid = owner_role::regrole;

        IF offending IS NOT NULL THEN
            RAISE EXCEPTION '% must not be a member of any role, nor have members: %', owner_role, offending;
        END IF;
    END LOOP;
END
$$;

ALTER ROLE admin_board_reader NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT;
ALTER ROLE jackpot_asker      NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT;

-- ---------------------------------------------------------------------------------------------------
-- admin_board_reader: the live round of each game's admin table, its gates or sides, its last twenty results, the result
-- waiting to be laid, the jackpot; Tài Xỉu's bettors with their names, label, wallets, lifetime net and last IP; the gate of
-- set-result (V037, V043).
-- ---------------------------------------------------------------------------------------------------
GRANT USAGE ON SCHEMA game, identity, ledger, report TO admin_board_reader;

GRANT SELECT ON game.round, game.round_side, game.round_player, game.taixiu_result_override,
                game.baucua_round, game.baucua_round_gate, game.baucua_result_override,
                game.xocdia_round, game.xocdia_round_gate, game.xocdia_result_override,
                game.jackpot_pool
    TO admin_board_reader;
GRANT SELECT (id, username, display_name, kind, label) ON identity.player TO admin_board_reader;
GRANT SELECT (player_id, ip, last_used_at) ON identity.login TO admin_board_reader;
GRANT SELECT (owner_id, kind, balance) ON ledger.account TO admin_board_reader;
GRANT EXECUTE ON FUNCTION game.round_has_blocking_stake(bigint) TO admin_board_reader;

-- report.player_lifetime (V016): the statistics up to the horizon, the raw rounds of every game from it on.
GRANT SELECT ON report.player_day, report.rollup_day, ledger.compaction_run TO admin_board_reader;
GRANT SELECT ON game.sicbo_round, game.sicbo_round_player, game.baucua_round_player, game.xocdia_round_player,
                game.card_round, game.card_round_seat, game.rongho_round, game.rongho_round_player
    TO admin_board_reader;

ALTER FUNCTION game.taixiu_admin_table(smallint)             OWNER TO admin_board_reader;
ALTER FUNCTION game.baucua_admin_table(smallint)             OWNER TO admin_board_reader;
ALTER FUNCTION game.xocdia_admin_table(smallint, smallint)   OWNER TO admin_board_reader;
ALTER FUNCTION game.live_round_has_real_bettor(smallint)     OWNER TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- jackpot_asker: the round of the game (and room) taking bets, whether the game has a pool, and the ask itself — its id
-- back, and the one live ask per round its ON CONFLICT arbiter reads (ux_jackpot_pop_round, V031).
-- ---------------------------------------------------------------------------------------------------
GRANT USAGE ON SCHEMA game TO jackpot_asker;

GRANT SELECT (id, gn, game_id, status) ON game.baucua_round TO jackpot_asker;
GRANT SELECT (id, gn, game_id, room, status) ON game.xocdia_round TO jackpot_asker;
GRANT SELECT (game_id) ON game.jackpot_pool TO jackpot_asker;
GRANT SELECT (id, game_id, round_id, status),
      INSERT (game_id, round_id, gn, gate, asked_at, asked_by, note, status) ON game.jackpot_pop TO jackpot_asker;

ALTER FUNCTION game.admin_ask_baucua_jackpot(smallint, smallint, text, text)           OWNER TO jackpot_asker;
ALTER FUNCTION game.admin_ask_xocdia_jackpot(smallint, smallint, smallint, text, text) OWNER TO jackpot_asker;
