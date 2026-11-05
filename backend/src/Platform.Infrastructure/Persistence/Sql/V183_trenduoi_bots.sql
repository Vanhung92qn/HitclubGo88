-- V183: Trên Dưới's bots (docs/THIET-KE-TREN-DUOI.md §16; owner 2026-11-05: "duyệt theo đề xuất, bot không tự nổ cũng được, chỉ
-- nổ khi admin set"):
--   * game.trenduoi_bots: the game's switch for its bots, which come from the card games' reserve and play sessions as players
--     do, so that each jackpot grows by the share every session already gives it. No row enabled: no bot plays.
--   * game.trenduoi_pop_order: the admin's order that a bot pop a stake's jackpot. A bot never pops on its own: only a session
--     opened FOR a pending order, by a bot (identity.player.kind = 2) while public sign-up is closed — checked in the session's
--     transaction, which takes the order — has its guesses shown an ace, until its third.
--   * game.trenduoi_session.pop_order: the order a session was opened for. Set when the session is inserted, never after:
--     platform_app may insert it and not update it, and the session guard refuses any change of it besides. The database ties
--     the two (CLAUDE.md rules 1 and 5, not the C# alone): a session's (pop_order, id) is a foreign key to the order's
--     (id, session_id), so an order names the one session that took it and that session only; an order moves once, pending to
--     taken or to cancelled, never back (its own guard); and a session with an order is a bot's (a guard at insert).
--   * game.admin_set_trenduoi_bots / admin_order_trenduoi_pop / admin_cancel_trenduoi_pop: the admin's setters, result_setter's.
-- Live: a new column with no default (no rewrite) and a foreign key to a new, empty table, validated over a column that is all
-- null; new tables, triggers, functions and grants; the session guard replaced. The session table is locked for the ALTERs only:
-- a scan of a table P7b keeps to some thirty days.

CREATE TABLE game.trenduoi_bots (
    game_id    smallint    PRIMARY KEY,
    enabled    boolean     NOT NULL,
    changed_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    changed_by text        NOT NULL,
    CONSTRAINT ck_trenduoi_bots_game CHECK (game_id = 206),
    CONSTRAINT ck_trenduoi_bots_by CHECK (length(changed_by) BETWEEN 1 AND 100)
);

-- Off until the owner turns it on from the admin page.
INSERT INTO game.trenduoi_bots (game_id, enabled, changed_by) VALUES (206, false, 'migration');

CREATE TABLE game.trenduoi_pop_order (
    id         bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    stake      bigint      NOT NULL REFERENCES game.trenduoi_jackpot (stake),
    -- 1 pending · 2 taken by a bot's session (session_id says which) · 3 cancelled by the admin.
    status     smallint    NOT NULL DEFAULT 1,
    session_id bigint,
    created_by text        NOT NULL,
    created_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    done_at    timestamptz,
    CONSTRAINT ck_trenduoi_pop_order_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_trenduoi_pop_order_taken CHECK ((status = 2) = (session_id IS NOT NULL)),
    CONSTRAINT ck_trenduoi_pop_order_done CHECK ((status = 1) = (done_at IS NULL)),
    CONSTRAINT ck_trenduoi_pop_order_by CHECK (length(created_by) BETWEEN 1 AND 100),
    -- What a session's foreign key points at: the order AND the session it names.
    CONSTRAINT uq_trenduoi_pop_order_session UNIQUE (id, session_id)
);

-- One pending order a stake: a second click is the first one.
CREATE UNIQUE INDEX uq_trenduoi_pop_order_pending ON game.trenduoi_pop_order (stake) WHERE status = 1;

ALTER TABLE game.trenduoi_session ADD COLUMN pop_order bigint;
ALTER TABLE game.trenduoi_session
    ADD CONSTRAINT fk_trenduoi_session_pop_order FOREIGN KEY (pop_order, id) REFERENCES game.trenduoi_pop_order (id, session_id);

-- An order moves once: pending to taken (with its session) or pending to cancelled; what it was made with never changes. An
-- update that changes nothing passes (the admin's second click, V183's admin_order_trenduoi_pop). Only checks NEW: no side effect.
CREATE FUNCTION game.trenduoi_pop_order_guard() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.id, NEW.stake, NEW.created_by, NEW.created_at) IS DISTINCT FROM (OLD.id, OLD.stake, OLD.created_by, OLD.created_at) THEN
        RAISE EXCEPTION 'pop order %: what it was made with never changes', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_trenduoi_pop_order_guard';
    END IF;

    IF (NEW.status, NEW.session_id, NEW.done_at) IS NOT DISTINCT FROM (OLD.status, OLD.session_id, OLD.done_at) THEN
        RETURN NEW;
    END IF;

    IF OLD.status <> 1 OR NEW.status NOT IN (2, 3) THEN
        RAISE EXCEPTION 'pop order %: only a pending order is taken or cancelled, and once', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_trenduoi_pop_order_guard';
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_trenduoi_pop_order_guard
    BEFORE UPDATE ON game.trenduoi_pop_order
    FOR EACH ROW EXECUTE FUNCTION game.trenduoi_pop_order_guard();

-- A session with an order is a bot's. Only checks NEW: no side effect.
CREATE FUNCTION game.trenduoi_session_pop_guard() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM identity.player AS p WHERE p.id = NEW.player_id AND p.kind = 2) THEN
        RAISE EXCEPTION 'trenduoi session %: a pop order is a bot''s only', NEW.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_trenduoi_session_pop_guard';
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_trenduoi_session_pop_guard
    BEFORE INSERT ON game.trenduoi_session
    FOR EACH ROW WHEN (NEW.pop_order IS NOT NULL) EXECUTE FUNCTION game.trenduoi_session_pop_guard();

-- V180's guard, with the order a session was opened for among what never changes.
CREATE OR REPLACE FUNCTION game.trenduoi_session_guard() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF OLD.status <> 1 THEN
        RAISE EXCEPTION 'trenduoi session %: an ended session never changes', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_trenduoi_session_guard';
    END IF;

    IF (NEW.id, NEW.game_id, NEW.player_id, NEW.login_id, NEW.stake, NEW.business_day, NEW.started_at, NEW.pop_order)
       IS DISTINCT FROM (OLD.id, OLD.game_id, OLD.player_id, OLD.login_id, OLD.stake, OLD.business_day, OLD.started_at, OLD.pop_order) THEN
        RAISE EXCEPTION 'trenduoi session %: what it was opened with never changes', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_trenduoi_session_guard';
    END IF;

    IF NEW.step NOT IN (OLD.step, OLD.step + 1) THEN
        RAISE EXCEPTION 'trenduoi session %: a step moves by one', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_trenduoi_session_guard';
    END IF;

    IF NEW.step = OLD.step THEN
        -- No step: at most the socket that holds it, or a stop. Above all the next card stays: a guess tried again finds it.
        IF (NEW.next_card, NEW.auto_dir, NEW.current_card, NEW.credit, NEW.aces, NEW.jackpot_won, NEW.deadline_at, NEW.last_step_at)
           IS DISTINCT FROM (OLD.next_card, OLD.auto_dir, OLD.current_card, OLD.credit, OLD.aces, OLD.jackpot_won, OLD.deadline_at, OLD.last_step_at) THEN
            RAISE EXCEPTION 'trenduoi session %: its cards, credit and deadline change only with a step', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_trenduoi_session_guard';
        END IF;

        IF NEW.status NOT IN (1, 2) THEN
            RAISE EXCEPTION 'trenduoi session %: a session is lost only by a step', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_trenduoi_session_guard';
        END IF;
    ELSE
        -- A step: the next card becomes the card showing (a lever's card, when steered: the step's row says so).
        IF NEW.status NOT IN (1, 3) THEN
            RAISE EXCEPTION 'trenduoi session %: a step leaves a session open or lost', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_trenduoi_session_guard';
        END IF;

        IF OLD.jackpot_won IS NOT NULL AND NEW.jackpot_won IS DISTINCT FROM OLD.jackpot_won THEN
            RAISE EXCEPTION 'trenduoi session %: the jackpot pays once a session', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_trenduoi_session_guard';
        END IF;
    END IF;

    RETURN NEW;
END;
$$;

-- ---------------------------------------------------------------------------------------------------
-- The admin's setters (result_setter's, as V182's are). The admin host audits each call in the same transaction.
-- ---------------------------------------------------------------------------------------------------

-- The bots on or off. Always true: the game's row is there from this migration on.
CREATE FUNCTION game.admin_set_trenduoi_bots(p_enabled boolean, p_by text) RETURNS boolean
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    UPDATE game.trenduoi_bots SET enabled = p_enabled, changed_at = clock_timestamp(), changed_by = p_by WHERE game_id = 206
    RETURNING true;
$$;

-- An order that a bot pop the stake's jackpot: the pending one's id, a new one's if none was pending — two clicks at once included:
-- the second waits for the first and updates its row to what it is (the guard lets a change of nothing pass), returning its id.
-- Null for no stake of the game.
CREATE FUNCTION game.admin_order_trenduoi_pop(p_stake bigint, p_by text) RETURNS bigint
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    INSERT INTO game.trenduoi_pop_order (stake, created_by)
    SELECT p_stake, p_by
     WHERE EXISTS (SELECT 1 FROM game.trenduoi_jackpot AS j WHERE j.stake = p_stake)
    ON CONFLICT (stake) WHERE status = 1 DO UPDATE SET status = EXCLUDED.status
    RETURNING id;
$$;

-- The stake's pending order cancelled: true. Null when none was pending (a bot's session took it already, or there was none):
-- the admin is told so, not that it was cancelled.
CREATE FUNCTION game.admin_cancel_trenduoi_pop(p_stake bigint) RETURNS boolean
    LANGUAGE sql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    UPDATE game.trenduoi_pop_order SET status = 3, done_at = clock_timestamp() WHERE stake = p_stake AND status = 1
    RETURNING true;
$$;

-- ---------------------------------------------------------------------------------------------------
-- Grants
-- ---------------------------------------------------------------------------------------------------

GRANT SELECT, UPDATE (enabled, changed_at, changed_by) ON game.trenduoi_bots TO result_setter;
GRANT SELECT (id, stake, status), INSERT (stake, created_by), UPDATE (status, done_at) ON game.trenduoi_pop_order TO result_setter;
GRANT SELECT (stake) ON game.trenduoi_jackpot TO result_setter;

ALTER FUNCTION game.admin_set_trenduoi_bots(boolean, text) OWNER TO result_setter;
ALTER FUNCTION game.admin_order_trenduoi_pop(bigint, text) OWNER TO result_setter;
ALTER FUNCTION game.admin_cancel_trenduoi_pop(bigint) OWNER TO result_setter;
REVOKE ALL ON FUNCTION game.admin_set_trenduoi_bots(boolean, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_order_trenduoi_pop(bigint, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_cancel_trenduoi_pop(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_trenduoi_bots(boolean, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_order_trenduoi_pop(bigint, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_cancel_trenduoi_pop(bigint) TO backoffice_app;

-- The game host: reads the switch and the orders, takes an order with the session it opens for it, sets a session's order once.
GRANT SELECT ON game.trenduoi_bots TO platform_app;
GRANT SELECT, UPDATE (status, session_id, done_at) ON game.trenduoi_pop_order TO platform_app;
GRANT INSERT (pop_order) ON game.trenduoi_session TO platform_app;

-- The admin board (V184).
GRANT SELECT ON game.trenduoi_bots, game.trenduoi_pop_order TO admin_board_reader;
GRANT SELECT (pop_order) ON game.trenduoi_session TO admin_board_reader;
