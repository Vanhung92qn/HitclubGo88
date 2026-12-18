-- Xóc Đĩa 2009's jackpot, "Hũ Phụng" (docs/cong/go88/HOP-DONG-XOC-DIA.md "Hũ Phụng"; the lead approved the plan 2026-12-18): the Phoenix
-- house room (room 9) shows a slot of four cells beside its bowl, each cell one of the bowl's five figures (its white coins, 0 to 4). Three
-- or four cells alike the bowl's figure pop the jackpot on the bowl's own single gate — 4 Đỏ 0, 3 Đỏ 1, Sấp Đôi 6, 3 Trắng 3, 4 Trắng 4,
-- never Chẵn or Lẻ — shared by stake among everyone on it, the guests the room showed and the players' wallets (docs/THIET-KE-HU.md
-- model A version 2). The round's own result pops it (origin 2, as Tài Xỉu 100: V772, V774); an operator's ask makes the round pop, the
-- slot drawn for it, without choosing a gate: the bowl names it. V803 and its stamp (20261225100300): the lane's block from the lead
-- (V800–V809, 20261225100000–20261225109999).
--
-- 🔴 LAB ONLY (V031): the pool is a number shown beside the game, not money. A real player's share is paid from the house's capital at
-- the round's settlement (JackpotStore.PayWalletSharesAsync, as Tài Xỉu's), never here.
--
--   1. 2009's pool: seed 50,000,000, 50 ten-thousandths of a round's stakes (its wallets' and its guests'), no cap.
--   2. game.xocdia_round: slot1..slot4, the four cells of a Phoenix round, drawn at its close (1 -> 2) after the bowl is final, outside
--      its MD5 commitment. ck_xocdia_round_slot (NOT VALID: V804 validates it) — no cell, or all four 0..4 on a closed round of 2009's
--      room 9.
--   3. The round's trigger (V090's, unchanged but for this): the cells are part of the result — written at the close (1 -> 2) only, never
--      once the round is closed. The runtime role may UPDATE them (the trigger decides when); never INSERT them: a round opens without.
--   4. game.jackpot_pop, for 2009:
--      a. ck_jackpot_pop_rule_game (V774) widened: a pop by the game's rule is Tài Xỉu's (100) or 2009's.
--      b. ck_jackpot_pop_xocdia_seven_gates_gate: an ask of 2009 is written on gate 7, "the bowl's gate" — no eid of the client's seven —
--         and stays there while asked (1) or cancelled (3); popped (2), it is on a gate a figure pops: 0, 1, 3, 4 or 6.
--      c. The runtime role may UPDATE gate, and trg_jackpot_pop_gate keeps it to one change: 2009's ask, 7 -> the bowl's gate, in the
--         UPDATE that pops it (1 -> 2) — JackpotStore.PopOnGateAsync's one statement. No other game's gate ever changes. Assert-only;
--         the table's owner is let be, as V772's trigger lets it be.
--      d. trg_xocdia_seven_gates_assert_pop: a pop of 2009 — asked or by rule — is laid only on a closed round of room 9 with its four
--         cells, three or four of them alike the bowl's figure, on that figure's gate, its results the four cells. Assert-only.
--   5. trg_xocdia_seven_gates_assert_jackpot_close, a constraint trigger deferred to COMMIT, per round closed (1 -> 2) in room 9 of
--      2009: the round has its cells exactly when the pool took it in (game.jackpot_pool.last_round_id), and three or four alike the
--      bowl exactly when it popped. A close with the jackpot off (or a colour before this version) writes no cell and leaves the pool:
--      it passes. Fired early (SET CONSTRAINTS ... IMMEDIATE) before the pool or the pop is written, it fails closed.
--   6. game.admin_ask_xocdia_seven_gates_jackpot: the operator's ask of the Phoenix room's round taking bets for one more second (as
--      V577's): {"id", "gn"}, or {"refused": "room" | "gate" | "no_pool" | "closed" | "standing", "gn"?}. Owned by jackpot_asker (V140),
--      EXECUTE to backoffice_app.
--   7. game.xocdia_admin_table (V092's) replaced: the jackpot of Tứ Linh's room 0 and of 2009's room 9 alone, the locked round's cells,
--      a settled round's cells, and the newest ten asks or pops with what came of them. Its owner (admin_board_reader) and grant stay.
--
-- Live-safe (LiveMigration): the pool is one new row; the four columns are nullable with no default (the catalogue alone); the CHECK on
-- game.xocdia_round is added NOT VALID (no scan under the lock); the two on game.jackpot_pop scan a few rows a day under the ALTER's
-- ACCESS EXCLUSIVE lock — a close that reads or writes the table waits those milliseconds; CREATE TRIGGER takes its lock for a moment;
-- the functions are new or replaced in place (CREATE OR REPLACE keeps triggers, owners and grants). Each lock waits no longer than the
-- migrator's lock timeout before it gives way and tries again. Backward compatible with the colour still serving while this applies:
-- its statements name no new column, it writes no pop of 2009 (it hosts no jackpot there) and its Phoenix closes take no cell and leave
-- 2009's pool alone, which every check here admits.

-- ---------------------------------------------------------------------------------------------------
-- 1. 2009's pool.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.jackpot_pool (game_id, amount, seed, contribution_bps, cap, updated_at)
VALUES (2009, 50000000, 50000000, 50, NULL, now());

-- ---------------------------------------------------------------------------------------------------
-- 2. The four cells of a Phoenix round, and their CHECK.
-- ---------------------------------------------------------------------------------------------------

ALTER TABLE game.xocdia_round
    ADD COLUMN slot1 smallint,
    ADD COLUMN slot2 smallint,
    ADD COLUMN slot3 smallint,
    ADD COLUMN slot4 smallint;

COMMENT ON COLUMN game.xocdia_round.slot1 IS
    'Xoc Dia 2009 room 9 (Phoenix): the jackpot slot''s first cell, a figure of the bowl (white coins 0..4), drawn at the close. V803.';

ALTER TABLE game.xocdia_round
    ADD CONSTRAINT ck_xocdia_round_slot
    CHECK (num_nulls(slot1, slot2, slot3, slot4) = 4
           OR (num_nonnulls(slot1, slot2, slot3, slot4) = 4
               AND game_id = 2009 AND room = 9 AND status IN (2, 3)
               AND slot1 BETWEEN 0 AND 4 AND slot2 BETWEEN 0 AND 4 AND slot3 BETWEEN 0 AND 4 AND slot4 BETWEEN 0 AND 4))
    NOT VALID;

-- ---------------------------------------------------------------------------------------------------
-- 3. The round's trigger: the cells are part of the result.
-- ---------------------------------------------------------------------------------------------------

CREATE OR REPLACE FUNCTION game.xocdia_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status = 3)
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'xocdia round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    -- The game, room, number, min stake and schedule never change, in any transition.
    IF (NEW.game_id, NEW.room, NEW.gn, NEW.min_stake, NEW.opens_at, NEW.betting_at, NEW.closes_at, NEW.reveals_at,
        NEW.settles_at, NEW.ends_at)
       IS DISTINCT FROM
       (OLD.game_id, OLD.room, OLD.gn, OLD.min_stake, OLD.opens_at, OLD.betting_at, OLD.closes_at, OLD.reveals_at,
        OLD.settles_at, OLD.ends_at) THEN
        RAISE EXCEPTION 'xocdia round % keeps the number and schedule it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- The result (four coins, the key + md5 of its commitment, and 2009's Phoenix slot cells) may change ONLY at the close
    -- (status 1 -> 2) — where the cryptographic roll, the admin's intervention and the jackpot's slot are finalised before the client
    -- is shown anything. It is immutable once the round is closed. ck_xocdia_round_commitment still forces md5 = md5(coins|key).
    IF (NEW.coin1, NEW.coin2, NEW.coin3, NEW.coin4, NEW.result_key, NEW.md5, NEW.slot1, NEW.slot2, NEW.slot3, NEW.slot4)
       IS DISTINCT FROM (OLD.coin1, OLD.coin2, OLD.coin3, OLD.coin4, OLD.result_key, OLD.md5, OLD.slot1, OLD.slot2, OLD.slot3, OLD.slot4)
       AND NOT (OLD.status = 1 AND NEW.status = 2) THEN
        RAISE EXCEPTION 'xocdia round % keeps its result once closed', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'xocdia round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

GRANT UPDATE (slot1, slot2, slot3, slot4) ON game.xocdia_round TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- 4a. A pop by the game's rule: Tài Xỉu's or 2009's (V774's CHECK, widened on purpose, as it asks).
-- ---------------------------------------------------------------------------------------------------

ALTER TABLE game.jackpot_pop DROP CONSTRAINT ck_jackpot_pop_rule_game;
ALTER TABLE game.jackpot_pop
    ADD CONSTRAINT ck_jackpot_pop_rule_game CHECK (origin = 1 OR game_id IN (100, 2009));

COMMENT ON CONSTRAINT ck_jackpot_pop_rule_game ON game.jackpot_pop IS
    'A pop by the game''s rule (origin 2) is Tai Xiu''s (100) or Xoc Dia 2009''s Phoenix room''s: no other game''s close passes a rule (V774, V803).';

-- ---------------------------------------------------------------------------------------------------
-- 4b. 2009's gates: asked and cancelled on 7, the bowl's gate; popped on a gate a figure pops.
-- ---------------------------------------------------------------------------------------------------

ALTER TABLE game.jackpot_pop
    ADD CONSTRAINT ck_jackpot_pop_xocdia_seven_gates_gate
    CHECK (game_id <> 2009
           OR (status IN (1, 3) AND gate = 7)
           OR (status = 2 AND gate IN (0, 1, 3, 4, 6)));

-- ---------------------------------------------------------------------------------------------------
-- 4c. A pop's gate changes once: 2009's ask, 7 -> the bowl's gate, as it pops.
-- ---------------------------------------------------------------------------------------------------

CREATE FUNCTION game.jackpot_pop_assert_gate() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    -- The table's owner, or a member of it (a superuser is one): let be, as V772's trigger lets it be.
    IF pg_has_role(current_user, (SELECT c.relowner FROM pg_catalog.pg_class AS c WHERE c.oid = TG_RELID), 'MEMBER') THEN
        RETURN NEW;
    END IF;

    IF NOT (OLD.game_id = 2009 AND NEW.game_id = 2009 AND OLD.gate = 7 AND OLD.status = 1 AND NEW.status = 2) THEN
        RAISE EXCEPTION 'jackpot pop % of game %: its gate stays %; only Xoc Dia 2009''s ask takes the bowl''s gate, as it pops', OLD.id, OLD.game_id, OLD.gate
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_jackpot_pop_gate
    BEFORE UPDATE ON game.jackpot_pop
    FOR EACH ROW
    WHEN (NEW.gate IS DISTINCT FROM OLD.gate)
    EXECUTE FUNCTION game.jackpot_pop_assert_gate();

GRANT UPDATE (gate) ON game.jackpot_pop TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- 4d. A pop of 2009 is its slot's: a closed Phoenix round, three or four cells alike the bowl, on the bowl's gate.
-- ---------------------------------------------------------------------------------------------------

CREATE FUNCTION game.xocdia_seven_gates_assert_pop() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_figure integer;
    v_cells  smallint[];
BEGIN
    SELECT r.coin1 + r.coin2 + r.coin3 + r.coin4, ARRAY[r.slot1, r.slot2, r.slot3, r.slot4]
      INTO v_figure, v_cells
      FROM game.xocdia_round AS r
     WHERE r.id = NEW.round_id AND r.game_id = 2009 AND r.room = 9 AND r.gn = NEW.gn AND r.status = 2
       AND num_nonnulls(r.slot1, r.slot2, r.slot3, r.slot4) = 4;

    IF NOT FOUND
       OR (SELECT count(*) FROM unnest(v_cells) AS c (cell) WHERE c.cell = v_figure) < 3
       OR NEW.gate IS DISTINCT FROM ('{0,1,6,3,4}'::smallint[])[v_figure + 1]
       OR NEW.results IS DISTINCT FROM v_cells THEN
        RAISE EXCEPTION 'xocdia 2009 jackpot pop % pops only a closed Phoenix round whose slot shows the bowl three or four times, on the bowl''s gate', NEW.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_xocdia_seven_gates_assert_pop
    BEFORE INSERT OR UPDATE OF status, gate ON game.jackpot_pop
    FOR EACH ROW
    WHEN (NEW.game_id = 2009 AND NEW.status = 2)
    EXECUTE FUNCTION game.xocdia_seven_gates_assert_pop();

-- ---------------------------------------------------------------------------------------------------
-- 5. At COMMIT, per Phoenix round closed: its cells ⇔ the pool took it in; three or four alike the bowl ⇔ it popped.
-- ---------------------------------------------------------------------------------------------------

CREATE FUNCTION game.xocdia_seven_gates_assert_jackpot_close() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_cells  boolean := num_nonnulls(NEW.slot1, NEW.slot2, NEW.slot3, NEW.slot4) = 4;
    v_figure integer := NEW.coin1 + NEW.coin2 + NEW.coin3 + NEW.coin4;
    v_pops   boolean;
    v_taken  boolean;
    v_popped boolean;
BEGIN
    v_pops := v_cells
              AND ((NEW.slot1 = v_figure)::integer + (NEW.slot2 = v_figure)::integer
                   + (NEW.slot3 = v_figure)::integer + (NEW.slot4 = v_figure)::integer) >= 3;
    v_taken := EXISTS (SELECT 1 FROM game.jackpot_pool AS j WHERE j.game_id = NEW.game_id AND j.last_round_id = NEW.id);
    v_popped := EXISTS (SELECT 1 FROM game.jackpot_pop AS p WHERE p.game_id = NEW.game_id AND p.round_id = NEW.id AND p.status = 2);

    IF v_cells <> v_taken OR v_pops <> v_popped THEN
        RAISE EXCEPTION 'xocdia 2009 Phoenix round % closed with cells %, the pool taking it %, a pop by its cells % and a pop %', NEW.id, v_cells, v_taken, v_pops, v_popped
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NULL;
END
$$;

CREATE CONSTRAINT TRIGGER trg_xocdia_seven_gates_assert_jackpot_close
    AFTER UPDATE OF status ON game.xocdia_round
    DEFERRABLE INITIALLY DEFERRED
    FOR EACH ROW
    WHEN (NEW.game_id = 2009 AND NEW.room = 9 AND OLD.status = 1 AND NEW.status = 2)
    EXECUTE FUNCTION game.xocdia_seven_gates_assert_jackpot_close();

-- ---------------------------------------------------------------------------------------------------
-- 6. The operator's ask: the Phoenix room's round taking bets for one more second, on the bowl's gate (7).
-- ---------------------------------------------------------------------------------------------------

CREATE FUNCTION game.admin_ask_xocdia_seven_gates_jackpot(p_game_id smallint, p_room smallint, p_gate smallint, p_by text, p_note text)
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
    IF p_game_id IS DISTINCT FROM 2009 OR p_room IS DISTINCT FROM 9 THEN
        RETURN jsonb_build_object('refused', 'room');
    END IF;

    IF p_gate IS DISTINCT FROM 7 THEN
        RETURN jsonb_build_object('refused', 'gate');
    END IF;

    IF NOT EXISTS (SELECT 1 FROM game.jackpot_pool AS j WHERE j.game_id = p_game_id) THEN
        RETURN jsonb_build_object('refused', 'no_pool');
    END IF;

    SELECT r.id, r.gn INTO v_round, v_gn
      FROM game.xocdia_round AS r
     WHERE r.game_id = p_game_id AND r.room = p_room AND r.status = 1 AND r.closes_at > clock_timestamp() + interval '1 second'
     ORDER BY r.gn DESC
     LIMIT 1;
    IF v_round IS NULL THEN
        RETURN jsonb_build_object('refused', 'closed');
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

REVOKE ALL ON FUNCTION game.admin_ask_xocdia_seven_gates_jackpot(smallint, smallint, smallint, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_ask_xocdia_seven_gates_jackpot(smallint, smallint, smallint, text, text) TO backoffice_app;

GRANT SELECT (closes_at) ON game.xocdia_round TO jackpot_asker;
ALTER FUNCTION game.admin_ask_xocdia_seven_gates_jackpot(smallint, smallint, smallint, text, text) OWNER TO jackpot_asker;

-- ---------------------------------------------------------------------------------------------------
-- 7. The admin board of a room: V092's, with the Phoenix room's jackpot, its cells and its newest asks.
-- ---------------------------------------------------------------------------------------------------

CREATE OR REPLACE FUNCTION game.xocdia_admin_table(p_game_id smallint, p_room smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH live AS (
        SELECT r.id, r.gn, r.status, r.opens_at, r.betting_at, r.closes_at, r.reveals_at, r.settles_at,
               r.coin1, r.coin2, r.coin3, r.coin4, r.slot1, r.slot2, r.slot3, r.slot4
          FROM game.xocdia_round AS r
         WHERE r.game_id = p_game_id AND r.room = p_room AND r.status IN (1, 2, 5)
         ORDER BY r.gn DESC
         LIMIT 1
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'room', p_room,
        'round', (
            SELECT to_jsonb(x) FROM (
                SELECT l.gn,
                       l.status,
                       l.opens_at   AS "opensAt",
                       l.betting_at AS "bettingAt",
                       l.closes_at  AS "closesAt",
                       l.reveals_at AS "revealsAt",
                       l.settles_at AS "settlesAt",
                       CASE WHEN l.status = 2 THEN l.coin1 END AS coin1,
                       CASE WHEN l.status = 2 THEN l.coin2 END AS coin2,
                       CASE WHEN l.status = 2 THEN l.coin3 END AS coin3,
                       CASE WHEN l.status = 2 THEN l.coin4 END AS coin4,
                       CASE WHEN l.status = 2 THEN l.coin1 + l.coin2 + l.coin3 + l.coin4 END AS rt,
                       CASE WHEN l.status = 2 AND l.slot1 IS NOT NULL THEN ARRAY[l.slot1, l.slot2, l.slot3, l.slot4] END AS slots
                  FROM live AS l
            ) AS x
        ),
        'gates', coalesce((
            SELECT jsonb_agg(jsonb_build_object('gate', g.gate, 'stake', g.stake) ORDER BY g.gate)
              FROM game.xocdia_round_gate AS g JOIN live AS l ON l.id = g.round_id
        ), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object('gn', h.gn, 'rt', h.coin1 + h.coin2 + h.coin3 + h.coin4, 'slots', h.slots) ORDER BY h.gn DESC)
              FROM (
                SELECT r.gn, r.coin1, r.coin2, r.coin3, r.coin4,
                       CASE WHEN r.slot1 IS NOT NULL THEN ARRAY[r.slot1, r.slot2, r.slot3, r.slot4] END AS slots
                  FROM game.xocdia_round AS r
                 WHERE r.game_id = p_game_id AND r.room = p_room AND r.status = 3
                 ORDER BY r.gn DESC
                 LIMIT 20
              ) AS h
        ), '[]'::jsonb),
        'pending', (
            SELECT to_jsonb(y) FROM (
                SELECT o.coin1, o.coin2, o.coin3, o.coin4, o.created_by AS "createdBy", o.created_at AS "createdAt", o.note
                  FROM game.xocdia_result_override AS o
                 WHERE o.game_id = p_game_id AND o.room = p_room AND o.status = 1
            ) AS y
        ),
        'jackpot', (
            -- Only the jackpot's room keeps a pool: Tứ Linh's room 0 (XocDiaJackpotRoom), 2009's Phoenix room 9; other rooms show none.
            SELECT to_jsonb(z) FROM (
                SELECT pl.amount AS pot, pl.seed, pl.cap,
                       coalesce((
                           SELECT jsonb_agg(jsonb_build_object(
                                      'id', a.id, 'gn', a.gn, 'gate', a.gate, 'status', a.status, 'origin', a.origin, 'askedBy', a.asked_by,
                                      'askedAt', a.asked_at, 'decidedAt', a.decided_at, 'reason', a.reason, 'amount', a.amount,
                                      'note', a.note, 'shares', a.shares, 'realShares', a.real_shares, 'realPaid', a.real_paid)
                                  ORDER BY a.id DESC)
                             FROM (
                               SELECT k.id, k.gn, k.gate, k.status, k.origin, k.asked_by, k.asked_at, k.decided_at, k.reason, k.amount, k.note,
                                      (SELECT count(*) FROM game.jackpot_share AS s WHERE s.pop_id = k.id) AS shares,
                                      (SELECT count(*) FROM game.jackpot_share AS s WHERE s.pop_id = k.id AND s.wallet) AS real_shares,
                                      (SELECT coalesce(sum(s.won), 0) FROM game.jackpot_share AS s WHERE s.pop_id = k.id AND s.wallet)::bigint AS real_paid
                                 FROM game.jackpot_pop AS k
                                WHERE k.game_id = p_game_id
                                ORDER BY k.id DESC
                                LIMIT 10
                             ) AS a
                       ), '[]'::jsonb) AS asks
                  FROM game.jackpot_pool AS pl
                 WHERE pl.game_id = p_game_id AND p_room = CASE WHEN p_game_id = 2009 THEN 9 ELSE 0 END
            ) AS z
        )
    );
$$;
