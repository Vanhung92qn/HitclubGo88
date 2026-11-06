-- Xi Dach (the family; gid 422 "Hoang Gia"): the admin's levers on the dealer's cards, P8, LAB (docs/THIET-KE-XI-HOANG-GIA.md section 18,
-- the owner's Q22 approved 2026-11-06). A legitimate virtual-coin sandbox control (sign-up closed, the only real player is the owner).
--
-- Levers decide nothing here: the dealer's cards are chosen in C# (Games.XiDach.DealerLevers, AutoLose) inside the deal's and the plan's
-- own transactions, after the table's row is locked; a steered round is then dealt, laid, settled, reconciled and replayed like any
-- other - no money moves at a lever. This file declares what must hold whatever the code does:
--   * game.xidach_round.steered - which V260 let the deal (1 -> 2) and the plan (2 -> 3) write either way - only ever goes false -> true,
--     there (the round trigger, replaced below with that one clause changed and everything else as V260 wrote it)
--   * a set result is one table's, for the table's next deal with a main stake: at most one pending per table; it only leaves pending,
--     1 -> 2 (applied: the round whose deal took it, and when) or 1 -> 3 (cancelled, with why); what was set and by whom never changes;
--     whether the dealer ended as set is written once, while applied; once final, it stays (assert-only trigger, CHECKs)
--   * what it may ask is what the rules allow (Games.XiDach.DealerTarget): a plain hand of 15 to 21, a bust, a Ngu Linh, a Xi Dach
--     (never a pair) or a Xi Bang (always one), with or without the dealer's pair                                        (CHECK)
--   * it is written only by game.admin_set_xidach_result (SECURITY DEFINER, owned by V104's NOLOGIN result_setter), run by
--     backoffice_app alone; backoffice_app may cancel a pending one; the game host stamps it applied and reached.
-- No foreign key to the round: P7b's compaction deletes rounds (V261), and none is needed to it - the table is the order's key, and
-- tables are never deleted.
--
-- Live-safe: a trigger function replaced, a new table with its trigger and indexes, a function and grants - nothing a running round
-- holds a lock on beyond a brief one on game.xidach_round for the trigger function's replacement.

-- ---------------------------------------------------------------------------------------------------------------------
-- The round: a steered round stays steered.
-- ---------------------------------------------------------------------------------------------------------------------

CREATE OR REPLACE FUNCTION game.xidach_round_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT (NEW.status = OLD.status
            OR (OLD.status = 1 AND NEW.status IN (2, 5, 6))
            OR (OLD.status = 2 AND NEW.status = 3)
            OR (OLD.status = 3 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'xidach round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.table_id, NEW.gn, NEW.rules_version, NEW.solo, NEW.stake, NEW.main_most, NEW.side_least, NEW.side_most,
        NEW.opens_at, NEW.betting_at)
       IS DISTINCT FROM
       (OLD.game_id, OLD.table_id, OLD.gn, OLD.rules_version, OLD.solo, OLD.stake, OLD.main_most, OLD.side_least, OLD.side_most,
        OLD.opens_at, OLD.betting_at) THEN
        RAISE EXCEPTION 'xidach round % keeps its number, table, limits and opening', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- Betting ends only earlier: a solo player's "Bat dau" (confirm-bet), while it still takes bets.
    IF NEW.closes_at IS DISTINCT FROM OLD.closes_at AND NOT (OLD.status = 1 AND NEW.closes_at < OLD.closes_at) THEN
        RAISE EXCEPTION 'xidach round % may only end its betting earlier, while betting', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- The deal writes the draw phase and the dealer's two cards; then the draw phase may only end earlier, and a solo turn move.
    IF (NEW.dealt_at, NEW.draw_at, NEW.auto_draw_at) IS DISTINCT FROM (OLD.dealt_at, OLD.draw_at, OLD.auto_draw_at)
       AND NOT (OLD.status = 1 AND NEW.status = 2) THEN
        RAISE EXCEPTION 'xidach round % is dealt once', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- The draw phase ends earlier once every hand is done; a plan laid late starts the dealer's phase when it is laid, never earlier.
    IF NEW.host_at IS DISTINCT FROM OLD.host_at
       AND NOT ((OLD.status = 1 AND NEW.status = 2)
                OR (OLD.status = 2 AND NEW.status = 2 AND NEW.host_at < OLD.host_at)
                OR (OLD.status = 2 AND NEW.status = 3 AND NEW.host_at > OLD.host_at)) THEN
        RAISE EXCEPTION 'xidach round %: the draw phase only ends earlier while drawing, and the dealer''s phase only starts later', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.turn_hand, NEW.turn_ends_at) IS DISTINCT FROM (OLD.turn_hand, OLD.turn_ends_at) AND NOT (NEW.status = 2 OR (OLD.status = 2 AND NEW.status = 3)) THEN
        RAISE EXCEPTION 'xidach round %: a solo turn moves only while drawing', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- The plan writes the dealer's whole hand - its two first cards kept - and the rest of the round, once.
    IF (NEW.result_at, NEW.finish_at, NEW.end_at, NEW.ends_at) IS DISTINCT FROM (OLD.result_at, OLD.finish_at, OLD.end_at, OLD.ends_at)
       AND NOT ((OLD.status = 2 AND NEW.status = 3) OR (OLD.status = 1 AND NEW.status = 5)) THEN
        RAISE EXCEPTION 'xidach round % is planned once', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF NEW.dealer_cards IS DISTINCT FROM OLD.dealer_cards
       AND NOT ((OLD.status = 1 AND NEW.status = 2)
                OR (OLD.status = 2 AND NEW.status = 3 AND NEW.dealer_cards[1:2] = OLD.dealer_cards)) THEN
        RAISE EXCEPTION 'xidach round %: the dealer is dealt two cards, and draws the rest once, by its plan', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- A lever chose the dealer's cards (V262): only the deal or the plan marks it so, and a steered round stays steered.
    IF NEW.steered IS DISTINCT FROM OLD.steered
       AND NOT (NEW.steered AND ((OLD.status = 1 AND NEW.status = 2) OR (OLD.status = 2 AND NEW.status = 3))) THEN
        RAISE EXCEPTION 'xidach round %: only the deal or the plan steers it, and a steered round stays steered', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

-- ---------------------------------------------------------------------------------------------------------------------
-- The admin's set result: the dealer's hand at the end of its turn, and its pair, for one table's next deal.
-- ---------------------------------------------------------------------------------------------------------------------
CREATE TABLE game.xidach_result_override (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The table whose next deal with a main stake takes it (public or solo); its game is the table's.
    table_id    bigint      NOT NULL REFERENCES game.xidach_table (id),
    -- The dealer's hand at the end of its turn (Games.XiDach.HandKind): 0 a plain hand of `points`, 1 a bust, 3 a Ngu Linh,
    -- 4 a Xi Dach, 5 a Xi Bang.
    kind        smallint    NOT NULL,
    points      smallint,
    -- The dealer's first two cards one rank ("Cai Doi").
    pair        boolean     NOT NULL,
    -- 1 pending (waits for the table's next deal) - 2 applied - 3 cancelled.
    status      smallint    NOT NULL DEFAULT 1,
    created_by  text        NOT NULL,
    note        text,
    created_at  timestamptz NOT NULL DEFAULT now(),
    -- The round whose deal took it, and when. No foreign key: P7b deletes rounds.
    round_id    bigint,
    applied_at  timestamptz,
    -- Whether the dealer ended as set: written once - by the deal for a natural (or when the deck lacked its two cards), by the
    -- plan otherwise.
    reached     boolean,
    -- Why it was cancelled, or why it was not reached.
    reason      text,
    CONSTRAINT ck_xro_target CHECK (
        (kind = 0 AND points BETWEEN 15 AND 21)
        OR (kind IN (1, 3) AND points IS NULL)
        OR (kind = 4 AND points IS NULL AND NOT pair)
        OR (kind = 5 AND points IS NULL AND pair)),
    CONSTRAINT ck_xro_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_xro_created_by CHECK (created_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_xro_note CHECK (note IS NULL OR length(note) <= 500),
    CONSTRAINT ck_xro_applied CHECK ((status = 2) = (round_id IS NOT NULL) AND (round_id IS NULL) = (applied_at IS NULL)),
    CONSTRAINT ck_xro_reached CHECK (reached IS NULL OR status = 2),
    CONSTRAINT ck_xro_reason CHECK (
        reason IS NULL OR ((status = 3 OR (status = 2 AND reached IS FALSE)) AND length(reason) <= 500))
);

CREATE UNIQUE INDEX uq_xidach_result_override_pending ON game.xidach_result_override (table_id) WHERE status = 1;
-- A round's deal applies at most one set result: what the plan plays and the board shows (the review of 2026-11-06, F4).
CREATE UNIQUE INDEX uq_xidach_result_override_round ON game.xidach_result_override (round_id) WHERE round_id IS NOT NULL;
CREATE INDEX ix_xidach_result_override_table ON game.xidach_result_override (table_id, id DESC);

-- A set result only leaves pending, once; what was set and by whom never changes; it is applied to one round, once; whether it was
-- reached is written once, while applied; a reason comes with a cancel, or with "not reached" - and stays. Assert-only, no side effect.
CREATE FUNCTION game.xidach_result_override_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NEW.status IS DISTINCT FROM OLD.status AND NOT (OLD.status = 1 AND NEW.status IN (2, 3)) THEN
        RAISE EXCEPTION 'xidach result override % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.id, NEW.table_id, NEW.kind, NEW.points, NEW.pair, NEW.created_by, NEW.note, NEW.created_at)
       IS DISTINCT FROM
       (OLD.id, OLD.table_id, OLD.kind, OLD.points, OLD.pair, OLD.created_by, OLD.note, OLD.created_at) THEN
        RAISE EXCEPTION 'xidach result override % keeps what was set and by whom', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.round_id, NEW.applied_at) IS DISTINCT FROM (OLD.round_id, OLD.applied_at) AND NOT (OLD.status = 1 AND NEW.status = 2) THEN
        RAISE EXCEPTION 'xidach result override % is applied once, to one round', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF NEW.reached IS DISTINCT FROM OLD.reached AND NOT (OLD.reached IS NULL AND NEW.status = 2) THEN
        RAISE EXCEPTION 'xidach result override %: whether it was reached is written once, while applied', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF NEW.reason IS DISTINCT FROM OLD.reason
       AND NOT (OLD.reason IS NULL AND ((OLD.status = 1 AND NEW.status = 3) OR (OLD.reached IS NULL AND NEW.reached IS FALSE))) THEN
        RAISE EXCEPTION 'xidach result override %: a reason comes with a cancel or a miss, once', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_xidach_result_override_assert_update
    BEFORE UPDATE ON game.xidach_result_override
    FOR EACH ROW EXECUTE FUNCTION game.xidach_result_override_assert_update();

-- The admin host reads and cancels a set result; the set function alone writes one. The game host stamps it applied and reached.
GRANT SELECT ON game.xidach_result_override TO backoffice_app;
GRANT UPDATE (status, reason) ON game.xidach_result_override TO backoffice_app;
GRANT SELECT ON game.xidach_result_override TO platform_app;
GRANT UPDATE (status, round_id, applied_at, reached, reason) ON game.xidach_result_override TO platform_app;

-- ---------------------------------------------------------------------------------------------------------------------
-- set: one table's set result, replacing its pending one. {"id"} written, or {"refused": "table"} - no such table of the game.
-- backoffice_app alone may EXECUTE it. The deal reads the table's set result under the table's lock: one written before a deal
-- takes its lock is that deal's, one written after is the next deal's - never lost between them. Two sets of one table at once: the
-- second waits on the first's pending row (uq_xidach_result_override_pending), then replaces it in turn - the last one set wins, as one
-- after the other would (the review of 2026-11-06, F1: it answered a unique violation).
-- ---------------------------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_set_xidach_result(
    p_game_id smallint, p_table_id bigint, p_kind smallint, p_points smallint, p_pair boolean, p_by text, p_note text)
    RETURNS jsonb
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_id bigint;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM game.xidach_table AS t WHERE t.id = p_table_id AND t.game_id = p_game_id) THEN
        RETURN jsonb_build_object('refused', 'table');
    END IF;

    FOR attempt IN 1..3 LOOP
        UPDATE game.xidach_result_override AS o
           SET status = 3, reason = 'Thay bằng lệnh mới.'
         WHERE o.table_id = p_table_id AND o.status = 1;

        BEGIN
            INSERT INTO game.xidach_result_override AS o (table_id, kind, points, pair, created_by, note)
            VALUES (p_table_id, p_kind, p_points, p_pair, p_by, p_note)
            RETURNING o.id INTO v_id;
            RETURN jsonb_build_object('id', v_id);
        EXCEPTION WHEN unique_violation THEN
            -- Another set of this table committed after this one's replace looked: replace that one too.
            NULL;
        END;
    END LOOP;

    RAISE EXCEPTION 'xidach table %: other set results kept arriving at once, this one is not written', p_table_id;
END
$$;

REVOKE ALL ON FUNCTION game.admin_set_xidach_result(smallint, bigint, smallint, smallint, boolean, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_xidach_result(smallint, bigint, smallint, smallint, boolean, text, text) TO backoffice_app;

GRANT SELECT (id, game_id) ON game.xidach_table TO result_setter;
GRANT SELECT (id, table_id, status),
      INSERT (table_id, kind, points, pair, created_by, note),
      UPDATE (status, reason) ON game.xidach_result_override TO result_setter;
ALTER FUNCTION game.admin_set_xidach_result(smallint, bigint, smallint, smallint, boolean, text, text) OWNER TO result_setter;
