-- Đào Vàng (mã chuẩn 607; the Hitclub and Go88 clients' vgmn_230, scene DaoVang, gid 230 on the wire): one player's sessions on a
-- board of twenty rocks, the escrow kind of a session, and the switch — inserted CLOSED
-- (docs/cong/go88/HOP-DONG-DAO-VANG.md, the portal lead 2026-12-27).
-- V880: the lane's own number; it applies after every number already on main by its stamp.
--
-- A session has no round, no table and no driver: it IS its row. Everything a host would otherwise hold is here — the bombs, the
-- rocks already broken, the deadline the game takes the money at — so a dropped socket or a restarted host loses nothing, and a
-- move tried again finds the same board. Business decisions live in C# (Games.DaoVang,
-- Platform.Infrastructure.Games.DaoVang). This file declares what must hold whatever the code does:
--   * one open session per player                                                                      (partial unique)
--   * a session moves only 1 → 2 (the money was taken) or 1 → 3 (a bomb), and an ended one never changes  (assert-only trigger)
--   * 🔴 the bombs never change, and what the session was opened with never changes                    (assert-only trigger)
--   * the rocks broken only ever grow, by whole rocks of the board, none of them twice                  (assert-only trigger)
--   * the gold counted is the rocks broken less the one bomb that ended it                              (assert-only trigger)
--   * a blown session holds nothing; an open one has no end stamp                                       (CHECK)
--   * the bombs are as many as the session's bomb count, and all of them on the board                   (CHECK)
-- Money never moves here: a session's stake, its loss and what it pays are ledger transactions that write these rows in the same
-- database transaction. The ledger's non-negative balance keeps a session's escrow honest.

CREATE SEQUENCE game.daovang_session_id_seq AS bigint;

CREATE TABLE game.daovang_session (
    -- The client's sid. Taken from the sequence BEFORE the stake's transaction: the transaction's key and reference name it.
    id            bigint      PRIMARY KEY,
    game_id       smallint    NOT NULL,
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    login_id      bigint      NOT NULL,
    stake         bigint      NOT NULL,
    -- nBp: how many of the twenty rocks hide a bomb.
    mines         smallint    NOT NULL,
    -- 🔴 The bombs, a bit set over rocks 0…19 (bit c set: rock c is a bomb). Drawn when the session opens with
    -- RandomNumberGenerator and never on the wire before the session ends (CLAUDE.md rule 17).
    layout        integer     NOT NULL,
    -- sPos: the rocks broken, oldest first. A bomb, when there is one, is the last of them.
    opened        smallint[]  NOT NULL DEFAULT '{}',
    -- How many of those were gold: every broken rock but the bomb that ended the session.
    gold          smallint    NOT NULL DEFAULT 0,
    -- 1 open · 2 the money was taken (by the player, by the clock, or because the board was cleared) · 3 a bomb.
    status        smallint    NOT NULL DEFAULT 1,
    -- cVa while open: what taking the money now pays. Once taken: what it paid. 0 on a bomb.
    held          bigint      NOT NULL DEFAULT 0,
    -- The whole session was one turn of the client's automatic mode.
    auto          boolean     NOT NULL DEFAULT false,
    -- The game took the money because the deadline passed, not the player (the client's aco).
    auto_taken    boolean     NOT NULL DEFAULT false,
    -- The socket that was last shown this session: only it may break a rock or take the money.
    watch_token   uuid        NOT NULL,
    last_break_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    deadline_at   timestamptz NOT NULL,
    -- The business day the session began on (Asia/Ho_Chi_Minh: Platform.Core.Time.BusinessCalendar).
    business_day  date        NOT NULL,
    started_at    timestamptz NOT NULL DEFAULT clock_timestamp(),
    ended_at      timestamptz,
    CONSTRAINT ck_daovang_session_game CHECK (game_id = 607),
    CONSTRAINT ck_daovang_session_stake CHECK (stake BETWEEN 1000 AND 100000000),
    CONSTRAINT ck_daovang_session_mines CHECK (mines BETWEEN 1 AND 15),
    -- Twenty bits, as many of them set as the session has bombs.
    CONSTRAINT ck_daovang_session_layout CHECK (layout > 0 AND layout < 1048576 AND bit_count(layout::bit(32)) = mines),
    CONSTRAINT ck_daovang_session_opened CHECK (
        array_ndims(opened) IS NULL
        OR (array_ndims(opened) = 1 AND array_lower(opened, 1) = 1 AND cardinality(opened) <= 20
            AND 0 <= ALL (opened) AND 19 >= ALL (opened))),
    CONSTRAINT ck_daovang_session_gold CHECK (gold >= 0 AND gold <= 19),
    CONSTRAINT ck_daovang_session_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_daovang_session_held CHECK (held BETWEEN 0 AND 9007199254740991),
    CONSTRAINT ck_daovang_session_blown CHECK (status <> 3 OR held = 0),
    CONSTRAINT ck_daovang_session_auto_taken CHECK (NOT auto_taken OR status = 2),
    CONSTRAINT ck_daovang_session_ended CHECK ((ended_at IS NULL) = (status = 1))
);

CREATE UNIQUE INDEX uq_daovang_session_open ON game.daovang_session (player_id) WHERE status = 1;
CREATE INDEX ix_daovang_session_due ON game.daovang_session (deadline_at) WHERE status = 1;
CREATE INDEX ix_daovang_session_player ON game.daovang_session (player_id, id DESC);
-- The "who is playing" feed and the day's ranking read the sessions that paid, newest first.
CREATE INDEX ix_daovang_session_paid ON game.daovang_session (ended_at DESC, id DESC) WHERE status = 2 AND held > 0;
CREATE INDEX ix_daovang_session_day ON game.daovang_session (business_day, player_id) WHERE status <> 1;

CREATE FUNCTION game.daovang_session_guard() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    distinct_opened integer;
    bombs_opened    integer;
BEGIN
    -- The shape, on the way in and on every move: the rocks broken are rocks of the board, none of them twice, and the gold
    -- counted is all of them but the one bomb that ended the session.
    SELECT count(DISTINCT o), count(*) FILTER (WHERE (NEW.layout >> o) & 1 = 1)
      INTO distinct_opened, bombs_opened
      FROM unnest(NEW.opened) AS o;
    distinct_opened := coalesce(distinct_opened, 0);
    bombs_opened := coalesce(bombs_opened, 0);

    IF distinct_opened <> coalesce(cardinality(NEW.opened), 0) THEN
        RAISE EXCEPTION 'daovang session %: a rock is broken twice', NEW.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_daovang_session_guard';
    END IF;

    IF bombs_opened > 1 OR (bombs_opened = 1 AND NEW.status <> 3) THEN
        RAISE EXCEPTION 'daovang session %: % bombs broken at status %', NEW.id, bombs_opened, NEW.status USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_daovang_session_guard';
    END IF;

    IF bombs_opened = 1 AND (NEW.layout >> NEW.opened[cardinality(NEW.opened)]) & 1 = 0 THEN
        RAISE EXCEPTION 'daovang session %: the bomb is not the last rock broken', NEW.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_daovang_session_guard';
    END IF;

    IF NEW.gold <> coalesce(cardinality(NEW.opened), 0) - bombs_opened THEN
        RAISE EXCEPTION 'daovang session %: % rocks broken, % of them bombs, gold says %', NEW.id, coalesce(cardinality(NEW.opened), 0), bombs_opened, NEW.gold
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_daovang_session_guard';
    END IF;

    IF NEW.gold > 20 - NEW.mines THEN
        RAISE EXCEPTION 'daovang session %: a board of % bombs holds % rocks of gold, not %', NEW.id, NEW.mines, 20 - NEW.mines, NEW.gold
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_daovang_session_guard';
    END IF;

    IF TG_OP = 'INSERT' THEN
        RETURN NEW;
    END IF;

    IF OLD.status <> 1 THEN
        RAISE EXCEPTION 'daovang session %: an ended session never changes', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_daovang_session_guard';
    END IF;

    -- 🔴 The board is drawn once. What the session was opened with, its bombs included, never changes.
    IF (NEW.id, NEW.game_id, NEW.player_id, NEW.login_id, NEW.stake, NEW.mines, NEW.layout, NEW.auto, NEW.business_day, NEW.started_at)
       IS DISTINCT FROM (OLD.id, OLD.game_id, OLD.player_id, OLD.login_id, OLD.stake, OLD.mines, OLD.layout, OLD.auto, OLD.business_day, OLD.started_at) THEN
        RAISE EXCEPTION 'daovang session %: its board and what it was opened with never change', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_daovang_session_guard';
    END IF;

    -- The rocks broken only ever grow, and what was broken stays where it was broken.
    IF coalesce(cardinality(NEW.opened), 0) < coalesce(cardinality(OLD.opened), 0)
       OR NEW.opened[1:coalesce(cardinality(OLD.opened), 0)] IS DISTINCT FROM OLD.opened THEN
        RAISE EXCEPTION 'daovang session %: the rocks already broken never change', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_daovang_session_guard';
    END IF;

    -- Taking the money breaks no rock; a bomb breaks exactly the one that ended the session.
    IF NEW.status = 2 AND coalesce(cardinality(NEW.opened), 0) <> coalesce(cardinality(OLD.opened), 0) THEN
        RAISE EXCEPTION 'daovang session %: taking the money breaks no rock', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_daovang_session_guard';
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_daovang_session_guard
    BEFORE INSERT OR UPDATE ON game.daovang_session
    FOR EACH ROW EXECUTE FUNCTION game.daovang_session_guard();

-- ---------------------------------------------------------------------------------------------------
-- The ledger: a session's escrow. Owned by its game.daovang_session.id. It holds exactly the stake while
-- the session is open, and nothing once it has ended.
-- ---------------------------------------------------------------------------------------------------

-- The name is the snake_case of AccountKind.DaoVangSessionEscrow (LedgerSmokeTests compares the two); 79 the lead's (2026-12-27).
INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (79, 'dao_vang_session_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------
-- The switch, CLOSED: the lead opens it after the deploy (game-switch 607 open). No lease: nothing drives
-- a session. The game probe reads game.session_game to know it is served by each player's own session.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (607, false, now(), 'migration V880', 'Dao Vang (Hitclub, Go88) is brought in closed: it opens with game-switch 607 open');

INSERT INTO game.session_game (game_id) VALUES (607);

-- ---------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------

GRANT USAGE ON SEQUENCE game.daovang_session_id_seq TO platform_app;
GRANT SELECT ON game.daovang_session TO platform_app;

GRANT INSERT (id, game_id, player_id, login_id, stake, mines, layout, opened, gold, status, held, auto, auto_taken, watch_token,
              deadline_at, business_day, ended_at) ON game.daovang_session TO platform_app;
GRANT UPDATE (opened, gold, status, held, auto_taken, watch_token, last_break_at, deadline_at, ended_at) ON game.daovang_session TO platform_app;

-- The admin host reads the sessions (its page, its statistics); it never writes one.
GRANT SELECT ON game.daovang_session TO backoffice_app;
