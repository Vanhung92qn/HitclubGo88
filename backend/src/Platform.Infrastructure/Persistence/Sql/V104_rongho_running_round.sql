-- Rong Ho (gid 507): the admin's two levers are for the round running now, P8, LAB (owner 2026-10-29: "chinh cau, set no
-- deu set trong phien dang chay"; docs/THIET-KE-RONG-HO.md section 8, 2c). A legitimate virtual-coin sandbox control (sign-up
-- closed, the only real player is the owner).
--
-- set result: an override now names the round it is for (round_id) - the round taking bets when the admin set it - and only
--   that round's close applies it; the close of any other round cancels it with a reason. The admin host no longer INSERTs
--   it: game.admin_set_rongho_result (SECURITY DEFINER, owned by the NOLOGIN result_setter) finds the round taking bets -
--   still a second from its close, so the close cannot be under way - and refuses when there is none, or when the round has
--   a jackpot ask that stands (a pop lays its own result). It replaces the game's pending override.
-- jackpot ask: game.admin_ask_rongho_jackpot answers with why it refused (jsonb) and refuses, besides what V103 refused, a
--   round a wallet already bet the asked gate in ("nguoi that dang cuoc cua do", the owner 2026-10-29: only that gate - 1
--   Rong, 2 Ho, 3 Hoa - never a colour gate of the side), or one with a set result waiting. The close cancels an ask whose
--   gate a wallet bet in after it (RongHoRoundStore); wallets on the other gates no longer cancel it.
-- board: game.rongho_admin_table also shows, for the round running, each gate's wallets, the five gems once closed, its
--   set result and its jackpot ask with what came of them, and sixty settled rounds for the road.
-- the database's own guard of a pop, as V033's for Tu Linh: a pop of game 507 is laid only on a side (1, 2, 3) no wallet bet
--   in its round. With V100's guards (no bet, gate or position written once a round has left open), "popped => no wallet on
--   its gate" is a fact of the database. Assert-only: it decides nothing, it refuses.
--
-- A pending override from before names no round: it is cancelled here (the next close would have taken it for whatever
-- round came). Live-safe: two columns without a default, CHECKs on a table of a few rows, a role, functions and grants; no
-- lock a running round holds. Numbered V104 (V100-V103 are the game's), stamped after Baccarat's V152 (20261029150000),
-- which production ran first (20261029160000).

-- ---------------------------------------------------------------------------------------------------
-- result_setter: the NOLOGIN owner of the set function (CLAUDE.md section 3.3), as V140's two, a member of nothing.
-- ---------------------------------------------------------------------------------------------------
DO $$
DECLARE
    offending text;
BEGIN
    IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'result_setter') THEN
        CREATE ROLE result_setter;
    END IF;

    SELECT string_agg(format('%s is a member of %s', m.member::regrole, m.roleid::regrole), '; ')
      INTO offending
      FROM pg_catalog.pg_auth_members AS m
     WHERE m.member = 'result_setter'::regrole OR m.roleid = 'result_setter'::regrole;

    IF offending IS NOT NULL THEN
        RAISE EXCEPTION 'result_setter must not be a member of any role, nor have members: %', offending;
    END IF;
END
$$;

ALTER ROLE result_setter NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT;

-- ---------------------------------------------------------------------------------------------------
-- set result: the round an override is for, and why it was cancelled.
-- ---------------------------------------------------------------------------------------------------
ALTER TABLE game.rongho_result_override ADD COLUMN round_id bigint;
ALTER TABLE game.rongho_result_override ADD COLUMN reason text;

UPDATE game.rongho_result_override
   SET status = 3, reason = 'Lệnh đặt trước khi cầu gắn theo phiên (V104) — bị huỷ, không tác dụng.'
 WHERE status = 1;

-- A pending override names its round; an applied one was applied to it (rows from before V104 name none).
ALTER TABLE game.rongho_result_override ADD CONSTRAINT ck_rro_round CHECK (status <> 1 OR round_id IS NOT NULL);
ALTER TABLE game.rongho_result_override ADD CONSTRAINT ck_rro_applied_round CHECK (status <> 2 OR round_id IS NULL OR applied_round_id = round_id);
ALTER TABLE game.rongho_result_override ADD CONSTRAINT ck_rro_reason CHECK (reason IS NULL OR (status = 3 AND length(reason) <= 500));

CREATE INDEX ix_rongho_result_override_round ON game.rongho_result_override (round_id) WHERE round_id IS NOT NULL;

-- An override only ever leaves pending: 1 -> 2 (applied) or 1 -> 3 (cancelled), never back (the review of 2026-10-29: the admin
-- role's UPDATE of status could otherwise revive a cancelled one past the set function's checks). Assert-only, no side effect.
CREATE FUNCTION game.rongho_result_override_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NEW.status IS DISTINCT FROM OLD.status AND NOT (OLD.status = 1 AND NEW.status IN (2, 3)) THEN
        RAISE EXCEPTION 'rongho result override % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;
    RETURN NEW;
END
$$;

CREATE TRIGGER trg_rongho_result_override_assert_transition
    BEFORE UPDATE OF status ON game.rongho_result_override
    FOR EACH ROW
    EXECUTE FUNCTION game.rongho_result_override_assert_transition();

-- The admin host only cancels (clear); a new override is written by the set function alone.
REVOKE INSERT ON game.rongho_result_override FROM backoffice_app;
GRANT UPDATE (status, reason) ON game.rongho_result_override TO backoffice_app;
-- The game host cancels an override of another round at a close, with the reason.
GRANT UPDATE (reason) ON game.rongho_result_override TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- set: the round taking bets (a second from its close at least), unless a jackpot ask stands for it; the game's pending
-- override replaced. {"id", "gn"} written, or {"refused": "closed" | "popping", "gn"?}. EITHER a coup kind OR two cards
-- (V102's CHECK). backoffice_app alone may EXECUTE it.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_set_rongho_result(
    p_game_id smallint, p_coup_kind smallint, p_dragon_card smallint, p_tiger_card smallint, p_by text, p_note text)
    RETURNS jsonb
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_round bigint;
    v_gn    bigint;
    v_id    bigint;
BEGIN
    SELECT r.id, r.gn INTO v_round, v_gn
      FROM game.rongho_round AS r
     WHERE r.game_id = p_game_id AND r.status = 1 AND r.closes_at > clock_timestamp() + interval '1 second'
     ORDER BY r.gn DESC
     LIMIT 1;
    IF v_round IS NULL THEN
        RETURN jsonb_build_object('refused', 'closed');
    END IF;

    IF EXISTS (SELECT 1 FROM game.jackpot_pop AS p WHERE p.game_id = p_game_id AND p.round_id = v_round AND p.status IN (1, 2)) THEN
        RETURN jsonb_build_object('refused', 'popping', 'gn', v_gn);
    END IF;

    UPDATE game.rongho_result_override AS o
       SET status = 3, reason = 'Thay bằng lệnh mới.'
     WHERE o.game_id = p_game_id AND o.status = 1;

    INSERT INTO game.rongho_result_override AS o (game_id, round_id, coup_kind, dragon_card, tiger_card, created_by, note)
    VALUES (p_game_id, v_round, p_coup_kind, p_dragon_card, p_tiger_card, p_by, p_note)
    RETURNING o.id INTO v_id;

    RETURN jsonb_build_object('id', v_id, 'gn', v_gn);
END
$$;

REVOKE ALL ON FUNCTION game.admin_set_rongho_result(smallint, smallint, smallint, smallint, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_rongho_result(smallint, smallint, smallint, smallint, text, text) TO backoffice_app;

GRANT USAGE ON SCHEMA game TO result_setter;
GRANT SELECT (id, gn, game_id, status, closes_at) ON game.rongho_round TO result_setter;
GRANT SELECT (game_id, round_id, status) ON game.jackpot_pop TO result_setter;
GRANT SELECT (id, game_id, status),
      INSERT (game_id, round_id, coup_kind, dragon_card, tiger_card, created_by, note),
      UPDATE (status, reason) ON game.rongho_result_override TO result_setter;
ALTER FUNCTION game.admin_set_rongho_result(smallint, smallint, smallint, smallint, text, text) OWNER TO result_setter;

-- ---------------------------------------------------------------------------------------------------
-- jackpot ask: V103's, answering why it refused. {"id", "gn"} written, or {"refused": "gate" | "no_pool" | "closed" |
-- "wallet" | "forced" | "standing", "gn"?}. The same name and arguments: during a deploy the admin host before this
-- migration reads no id from the jsonb and says "not asked".
-- ---------------------------------------------------------------------------------------------------
DROP FUNCTION game.admin_ask_rongho_jackpot(smallint, smallint, text, text);

CREATE FUNCTION game.admin_ask_rongho_jackpot(p_game_id smallint, p_gate smallint, p_by text, p_note text)
    RETURNS jsonb
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_round bigint;
    v_gn    bigint;
    v_id    bigint;
BEGIN
    IF p_gate NOT IN (1, 2, 3) THEN
        RETURN jsonb_build_object('refused', 'gate');
    END IF;

    IF NOT EXISTS (SELECT 1 FROM game.jackpot_pool AS j WHERE j.game_id = p_game_id) THEN
        RETURN jsonb_build_object('refused', 'no_pool');
    END IF;

    SELECT r.id, r.gn INTO v_round, v_gn
      FROM game.rongho_round AS r
     WHERE r.game_id = p_game_id AND r.status = 1 AND r.closes_at > clock_timestamp() + interval '1 second'
     ORDER BY r.gn DESC
     LIMIT 1;
    IF v_round IS NULL THEN
        RETURN jsonb_build_object('refused', 'closed');
    END IF;

    IF EXISTS (SELECT 1 FROM game.rongho_round_gate AS g WHERE g.round_id = v_round AND g.gate = p_gate AND g.stake > 0) THEN
        RETURN jsonb_build_object('refused', 'wallet', 'gn', v_gn);
    END IF;

    IF EXISTS (SELECT 1 FROM game.rongho_result_override AS o WHERE o.game_id = p_game_id AND o.round_id = v_round AND o.status = 1) THEN
        RETURN jsonb_build_object('refused', 'forced', 'gn', v_gn);
    END IF;

    INSERT INTO game.jackpot_pop AS p (game_id, round_id, gn, gate, asked_at, asked_by, note, status)
    VALUES (p_game_id, v_round, v_gn, p_gate, clock_timestamp(), p_by, p_note, 1)
    ON CONFLICT (game_id, round_id) WHERE status IN (1, 2) DO NOTHING
    RETURNING p.id INTO v_id;
    IF v_id IS NULL THEN
        RETURN jsonb_build_object('refused', 'standing', 'gn', v_gn);
    END IF;

    RETURN jsonb_build_object('id', v_id, 'gn', v_gn);
END
$$;

REVOKE ALL ON FUNCTION game.admin_ask_rongho_jackpot(smallint, smallint, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_ask_rongho_jackpot(smallint, smallint, text, text) TO backoffice_app;

GRANT SELECT (round_id, gate, stake) ON game.rongho_round_gate TO jackpot_asker;
GRANT SELECT (game_id, round_id, status) ON game.rongho_result_override TO jackpot_asker;
ALTER FUNCTION game.admin_ask_rongho_jackpot(smallint, smallint, text, text) OWNER TO jackpot_asker;

-- ---------------------------------------------------------------------------------------------------
-- board: V102's, and for the round running (a "lever" each: the round's newest set result and jackpot ask, with what came
-- of them) each gate's wallets, its five gems once closed; sixty settled rounds with their gems and whether they popped. The
-- cards and gems of an open round stay hidden: the close may still replace them.
-- ---------------------------------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION game.rongho_admin_table(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH live AS (
        SELECT r.id, r.gn, r.status, r.opens_at, r.betting_at, r.closes_at, r.reveals_at, r.settles_at, r.dragon_card, r.tiger_card,
               r.gem1, r.gem2, r.gem3, r.gem4, r.gem5
          FROM game.rongho_round AS r
         WHERE r.game_id = p_game_id AND r.status IN (1, 2, 5)
         ORDER BY r.gn DESC
         LIMIT 1
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'round', (
            SELECT to_jsonb(x) FROM (
                SELECT l.gn,
                       l.status,
                       l.opens_at   AS "opensAt",
                       l.betting_at AS "bettingAt",
                       l.closes_at  AS "closesAt",
                       l.reveals_at AS "revealsAt",
                       l.settles_at AS "settlesAt",
                       CASE WHEN l.status = 2 THEN l.dragon_card END AS "dragonCard",
                       CASE WHEN l.status = 2 THEN l.tiger_card END AS "tigerCard",
                       CASE WHEN l.status = 2 THEN jsonb_build_array(l.gem1, l.gem2, l.gem3, l.gem4, l.gem5) END AS gems,
                       (SELECT count(*) FROM game.rongho_round_player AS p WHERE p.round_id = l.id) AS players
                  FROM live AS l
            ) AS x
        ),
        'gates', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'gate', g.gate,
                       'stake', g.stake,
                       'players', (SELECT count(DISTINCT b.player_id) FROM game.rongho_bet AS b WHERE b.round_id = g.round_id AND b.gate = g.gate))
                   ORDER BY g.gate)
              FROM game.rongho_round_gate AS g JOIN live AS l ON l.id = g.round_id
        ), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'gn', h.gn, 'dragonCard', h.dragon_card, 'tigerCard', h.tiger_card,
                       'gems', jsonb_build_array(h.gem1, h.gem2, h.gem3, h.gem4, h.gem5), 'popped', h.popped)
                   ORDER BY h.gn DESC)
              FROM (
                SELECT r.gn, r.dragon_card, r.tiger_card, r.gem1, r.gem2, r.gem3, r.gem4, r.gem5,
                       EXISTS (SELECT 1 FROM game.jackpot_pop AS j WHERE j.game_id = p_game_id AND j.round_id = r.id AND j.status = 2) AS popped
                  FROM game.rongho_round AS r
                 WHERE r.game_id = p_game_id AND r.status = 3
                 ORDER BY r.gn DESC
                 LIMIT 60
              ) AS h
        ), '[]'::jsonb),
        'pending', (
            SELECT to_jsonb(y) FROM (
                SELECT o.coup_kind AS "coupKind", o.dragon_card AS "dragonCard", o.tiger_card AS "tigerCard",
                       o.created_by AS "createdBy", o.created_at AS "createdAt", o.note,
                       (SELECT r.gn FROM game.rongho_round AS r WHERE r.id = o.round_id) AS gn
                  FROM game.rongho_result_override AS o
                 WHERE o.game_id = p_game_id AND o.status = 1
            ) AS y
        ),
        'lever', (
            SELECT jsonb_build_object(
                'result', (
                    SELECT to_jsonb(y) FROM (
                        SELECT o.status, o.coup_kind AS "coupKind", o.dragon_card AS "dragonCard", o.tiger_card AS "tigerCard",
                               o.created_by AS "createdBy", o.created_at AS "createdAt", o.reason
                          FROM game.rongho_result_override AS o
                         WHERE o.game_id = p_game_id AND o.round_id = l.id
                         ORDER BY o.id DESC
                         LIMIT 1
                    ) AS y
                ),
                'pop', (
                    SELECT to_jsonb(z) FROM (
                        SELECT j.status, j.gate, j.asked_by AS "askedBy", j.asked_at AS "askedAt", j.reason, j.amount,
                               (SELECT count(*) FROM game.jackpot_share AS s WHERE s.pop_id = j.id) AS shares
                          FROM game.jackpot_pop AS j
                         WHERE j.game_id = p_game_id AND j.round_id = l.id
                         ORDER BY j.id DESC
                         LIMIT 1
                    ) AS z
                ))
              FROM live AS l
        ),
        'jackpot', (
            SELECT to_jsonb(z) FROM (
                SELECT pl.amount AS pot, pl.seed, pl.cap
                  FROM game.jackpot_pool AS pl
                 WHERE pl.game_id = p_game_id
            ) AS z
        )
    );
$$;

-- ---------------------------------------------------------------------------------------------------
-- the guard of a pop (GAM02, as V033's): only a side no wallet bet. It reads as the role that pops (platform_app reads the
-- gates already, V100); a BEFORE trigger with no side effect (CLAUDE.md section 3.3).
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.rongho_jackpot_assert_pop() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NEW.gate NOT IN (1, 2, 3)
       OR EXISTS (SELECT 1 FROM game.rongho_round_gate AS g WHERE g.round_id = NEW.round_id AND g.gate = NEW.gate AND g.stake > 0) THEN
        RAISE EXCEPTION 'rongho jackpot pop % pops only a side no wallet bet in its round', NEW.id
            USING ERRCODE = 'GAM02';
    END IF;
    RETURN NEW;
END
$$;

CREATE TRIGGER trg_rongho_jackpot_assert_pop
    BEFORE INSERT OR UPDATE OF status ON game.jackpot_pop
    FOR EACH ROW
    WHEN (NEW.game_id = 507 AND NEW.status = 2)
    EXECUTE FUNCTION game.rongho_jackpot_assert_pop();

GRANT SELECT (round_id, gate, player_id) ON game.rongho_bet TO admin_board_reader;
GRANT SELECT (id, game_id, round_id, gate, asked_by, asked_at, status, reason, amount) ON game.jackpot_pop TO admin_board_reader;
GRANT SELECT (pop_id) ON game.jackpot_share TO admin_board_reader;
