-- Sicbo (gid 407): the admin's levers at the close, P8, LAB (docs/THIET-KE-SICBO-ADMIN.md section 3.1, approved by the owner
-- 2026-11-06). A legitimate virtual-coin sandbox control (sign-up closed, the only real player is the owner).
--
-- V014 held that nothing of a round's result ever changes after its open. From here, ONE transition may change it: the close
-- (1 -> 2), and only by steering the round - the admin's set result for that round, or auto-lose - before anyone is shown a
-- die (Baccarat Kim Tai's V150 does the same). What the round was drawn with at its open is then kept in drawn_*, so the MD5
-- shown before the bets still opens with the dice it committed to (ck_sicbo_round_commitment); the client is told the steered
-- dice and the key it was opened with (accepted, docs/THIET-KE-ADMIN-CAN-THIEP.md 2.1; docs/HOP-DONG-SICBO-ADMIN.md section 2).
-- The settlement pays the result in the row, as before: no money moves at the close, and none here.
--
-- game.sicbo_result_override: one set result per game, for the round taking bets when it was set (round_id, as Rong Ho's V104),
-- applied by that round's close only; the close of any other round cancels it with a reason. No foreign key to the round: P7b's
-- compaction deletes rounds (V251). Written only by game.admin_set_sicbo_result (SECURITY DEFINER, owned by V104's NOLOGIN
-- result_setter). That its bonus falls on a gate its dice win is the game's rules (Games.Sicbo.ResultOrder), checked by the
-- admin before it writes and by the close again - not written twice in SQL.
--
-- Live-safe: columns with a constant default or none (catalogue only), CHECKs on a table the compaction keeps small, a trigger
-- function replaced, a new table, a function and grants. The ALTERs take game.sicbo_round ACCESS EXCLUSIVE for an instant; the
-- migrator gives way after LiveMigration.LockTimeout and tries again.

-- ---------------------------------------------------------------------------------------------------
-- The round: whether its close steered it, and what it was drawn with when it did.
-- ---------------------------------------------------------------------------------------------------
ALTER TABLE game.sicbo_round
    ADD COLUMN steered                boolean  NOT NULL DEFAULT false,
    ADD COLUMN drawn_die1             smallint,
    ADD COLUMN drawn_die2             smallint,
    ADD COLUMN drawn_die3             smallint,
    ADD COLUMN drawn_bonus_gate       smallint,
    ADD COLUMN drawn_bonus_multiplier smallint;

COMMENT ON COLUMN game.sicbo_round.steered IS
    'The close laid another result than the one drawn at the open (set result, auto-lose); drawn_* hold the drawn one.';

-- The MD5 shown before the bets always opens with the dice drawn at the open: the round's own dice, or - steered - drawn_*.
ALTER TABLE game.sicbo_round DROP CONSTRAINT ck_sicbo_round_commitment;
ALTER TABLE game.sicbo_round ADD CONSTRAINT ck_sicbo_round_commitment CHECK (
    md5 = md5(coalesce(drawn_die1, die1)::text || '-' || coalesce(drawn_die2, die2)::text || '-' || coalesce(drawn_die3, die3)::text
              || '|' || result_key));

-- drawn_* exist exactly when the round is steered, three faces 1..6, and a drawn bonus as V014's ck_sicbo_round_bonus allows.
ALTER TABLE game.sicbo_round ADD CONSTRAINT ck_sicbo_round_drawn CHECK (
    steered = (drawn_die1 IS NOT NULL)
    AND (drawn_die1 IS NULL) = (drawn_die2 IS NULL) AND (drawn_die1 IS NULL) = (drawn_die3 IS NULL)
    AND (drawn_die1 IS NULL OR (drawn_die1 BETWEEN 1 AND 6 AND drawn_die2 BETWEEN 1 AND 6 AND drawn_die3 BETWEEN 1 AND 6))
    AND (drawn_bonus_gate IS NULL) = (drawn_bonus_multiplier IS NULL)
    AND (drawn_bonus_gate IS NULL
         OR (steered
             AND (drawn_bonus_gate BETWEEN 5 AND 10 OR drawn_bonus_gate BETWEEN 18 AND 32 OR drawn_bonus_gate BETWEEN 39 AND 52)
             AND drawn_bonus_multiplier IN (2, 5, 10, 88))));

-- Only a round whose bets were closed can have been steered (a refunded round never had a result to show).
ALTER TABLE game.sicbo_round ADD CONSTRAINT ck_sicbo_round_steered CHECK (NOT steered OR status IN (2, 3));

-- Every UPDATE of a round is one of the four transitions; the number, minimum, schedule up to the reveal, key and MD5 never
-- change; the result, the times that follow it and the steered mark change only at the close (1 -> 2), only by steering the
-- round, with drawn_* set to exactly what the round held - never an invented "drawn" result - and a round is never
-- un-steered. Assert-only: it decides nothing, it refuses (CLAUDE.md section 8).
CREATE OR REPLACE FUNCTION game.sicbo_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status = 3)
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'sicbo round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.gn, NEW.min_stake, NEW.opens_at, NEW.betting_at, NEW.closes_at, NEW.reveals_at, NEW.result_key, NEW.md5)
       IS DISTINCT FROM
       (OLD.game_id, OLD.gn, OLD.min_stake, OLD.opens_at, OLD.betting_at, OLD.closes_at, OLD.reveals_at, OLD.result_key, OLD.md5) THEN
        RAISE EXCEPTION 'sicbo round % keeps the number, schedule and commitment it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.die1, NEW.die2, NEW.die3, NEW.bonus_gate, NEW.bonus_multiplier, NEW.settles_at, NEW.ends_at, NEW.steered,
        NEW.drawn_die1, NEW.drawn_die2, NEW.drawn_die3, NEW.drawn_bonus_gate, NEW.drawn_bonus_multiplier)
       IS DISTINCT FROM
       (OLD.die1, OLD.die2, OLD.die3, OLD.bonus_gate, OLD.bonus_multiplier, OLD.settles_at, OLD.ends_at, OLD.steered,
        OLD.drawn_die1, OLD.drawn_die2, OLD.drawn_die3, OLD.drawn_bonus_gate, OLD.drawn_bonus_multiplier)
       AND NOT (OLD.status = 1 AND NEW.status = 2 AND NOT OLD.steered AND NEW.steered
                AND (NEW.drawn_die1, NEW.drawn_die2, NEW.drawn_die3, NEW.drawn_bonus_gate, NEW.drawn_bonus_multiplier)
                    IS NOT DISTINCT FROM (OLD.die1, OLD.die2, OLD.die3, OLD.bonus_gate, OLD.bonus_multiplier)) THEN
        RAISE EXCEPTION 'sicbo round % keeps its result unless the close steers it', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'sicbo round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

-- The close may steer the round (the trigger keeps that to 1 -> 2).
GRANT UPDATE (die1, die2, die3, bonus_gate, bonus_multiplier, settles_at, ends_at, steered,
              drawn_die1, drawn_die2, drawn_die3, drawn_bonus_gate, drawn_bonus_multiplier) ON game.sicbo_round TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- The admin's set result: three dice in order, a bonus or none, for one round.
-- ---------------------------------------------------------------------------------------------------
CREATE TABLE game.sicbo_result_override (
    id                bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id           smallint    NOT NULL,
    -- The round taking bets when it was set: only that round's close applies it. No foreign key (P7b deletes rounds).
    round_id          bigint      NOT NULL,
    die1              smallint    NOT NULL,
    die2              smallint    NOT NULL,
    die3              smallint    NOT NULL,
    bonus_gate        smallint,
    bonus_multiplier  smallint,
    -- 1 pending (waits for its round's close) - 2 applied - 3 cancelled.
    status            smallint    NOT NULL DEFAULT 1,
    created_by        text        NOT NULL,
    note              text,
    created_at        timestamptz NOT NULL DEFAULT now(),
    applied_round_id  bigint,
    applied_at        timestamptz,
    -- Why it was cancelled: replaced by a newer one, cleared by the admin, or its round closed without it.
    reason            text,
    CONSTRAINT ck_sro_faces CHECK (die1 BETWEEN 1 AND 6 AND die2 BETWEEN 1 AND 6 AND die3 BETWEEN 1 AND 6),
    CONSTRAINT ck_sro_bonus CHECK (
        (bonus_gate IS NULL) = (bonus_multiplier IS NULL)
        AND (bonus_gate IS NULL
             OR ((bonus_gate BETWEEN 5 AND 10 OR bonus_gate BETWEEN 18 AND 32 OR bonus_gate BETWEEN 39 AND 52)
                 AND bonus_multiplier IN (2, 5, 10, 88)))),
    CONSTRAINT ck_sro_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_sro_created_by CHECK (created_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_sro_note CHECK (note IS NULL OR length(note) <= 500),
    CONSTRAINT ck_sro_applied CHECK (
        (status = 2) = (applied_round_id IS NOT NULL AND applied_at IS NOT NULL)
        AND (applied_round_id IS NULL OR applied_round_id = round_id)),
    CONSTRAINT ck_sro_reason CHECK (reason IS NULL OR (status = 3 AND length(reason) <= 500))
);

CREATE UNIQUE INDEX uq_sicbo_result_override_pending ON game.sicbo_result_override (game_id) WHERE status = 1;
CREATE INDEX ix_sicbo_result_override_round ON game.sicbo_result_override (round_id);
CREATE INDEX ix_sicbo_result_override_game ON game.sicbo_result_override (game_id, id DESC);

-- A set result only ever leaves pending: 1 -> 2 (applied) or 1 -> 3 (cancelled), never back (Rong Ho's review of 2026-10-29);
-- what was set and by whom never changes; once it left pending nothing of it changes - its audit stands (review of 2026-11-06).
-- Assert-only, no side effect.
CREATE FUNCTION game.sicbo_result_override_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NEW.status IS DISTINCT FROM OLD.status AND NOT (OLD.status = 1 AND NEW.status IN (2, 3)) THEN
        RAISE EXCEPTION 'sicbo result override % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.id, NEW.game_id, NEW.round_id, NEW.die1, NEW.die2, NEW.die3, NEW.bonus_gate, NEW.bonus_multiplier, NEW.created_by,
        NEW.note, NEW.created_at)
       IS DISTINCT FROM
       (OLD.id, OLD.game_id, OLD.round_id, OLD.die1, OLD.die2, OLD.die3, OLD.bonus_gate, OLD.bonus_multiplier, OLD.created_by,
        OLD.note, OLD.created_at) THEN
        RAISE EXCEPTION 'sicbo result override % keeps what was set and by whom', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND (NEW.applied_round_id, NEW.applied_at, NEW.reason) IS DISTINCT FROM (OLD.applied_round_id, OLD.applied_at, OLD.reason) THEN
        RAISE EXCEPTION 'sicbo result override % is final once it left pending', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_sicbo_result_override_assert_transition
    BEFORE UPDATE ON game.sicbo_result_override
    FOR EACH ROW
    EXECUTE FUNCTION game.sicbo_result_override_assert_transition();

-- The admin host reads and clears (cancels) a set result; the set function alone writes one. The game host stamps it applied,
-- or cancels it with the reason at the close of another round.
GRANT SELECT ON game.sicbo_result_override TO backoffice_app;
GRANT UPDATE (status, reason) ON game.sicbo_result_override TO backoffice_app;
GRANT SELECT ON game.sicbo_result_override TO platform_app;
GRANT UPDATE (status, applied_round_id, applied_at, reason) ON game.sicbo_result_override TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- set: for the round taking bets - a second from its close at least, so its close cannot be under way -, the game's pending
-- set result replaced. {"id", "gn"} written, or {"refused": "closed"}. backoffice_app alone may EXECUTE it.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_set_sicbo_result(
    p_game_id smallint, p_die1 smallint, p_die2 smallint, p_die3 smallint, p_bonus_gate smallint, p_bonus_multiplier smallint,
    p_by text, p_note text)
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
      FROM game.sicbo_round AS r
     WHERE r.game_id = p_game_id AND r.status = 1 AND r.closes_at > clock_timestamp() + interval '1 second'
     ORDER BY r.gn DESC
     LIMIT 1;
    IF v_round IS NULL THEN
        RETURN jsonb_build_object('refused', 'closed');
    END IF;

    UPDATE game.sicbo_result_override AS o
       SET status = 3, reason = 'Thay bằng lệnh mới.'
     WHERE o.game_id = p_game_id AND o.status = 1;

    INSERT INTO game.sicbo_result_override AS o (game_id, round_id, die1, die2, die3, bonus_gate, bonus_multiplier, created_by, note)
    VALUES (p_game_id, v_round, p_die1, p_die2, p_die3, p_bonus_gate, p_bonus_multiplier, p_by, p_note)
    RETURNING o.id INTO v_id;

    RETURN jsonb_build_object('id', v_id, 'gn', v_gn);
END
$$;

REVOKE ALL ON FUNCTION game.admin_set_sicbo_result(smallint, smallint, smallint, smallint, smallint, smallint, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_sicbo_result(smallint, smallint, smallint, smallint, smallint, smallint, text, text) TO backoffice_app;

GRANT SELECT (id, gn, game_id, status, closes_at) ON game.sicbo_round TO result_setter;
GRANT SELECT (id, game_id, status),
      INSERT (game_id, round_id, die1, die2, die3, bonus_gate, bonus_multiplier, created_by, note),
      UPDATE (status, reason) ON game.sicbo_result_override TO result_setter;
ALTER FUNCTION game.admin_set_sicbo_result(smallint, smallint, smallint, smallint, smallint, smallint, text, text) OWNER TO result_setter;
