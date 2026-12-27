-- Đào Vàng 607's ADMIN lever and its board, V882 (docs/cong/go88/HOP-DONG-DAO-VANG.md §11; the lead, 2026-12-27, package 3) — the
-- chỉnh cầu page. Three things:
--
--   1. game.daovang_force: an order waiting for one player's next session — "give them k rocks of gold, then the bomb", or "let them
--      clear the whole board". It waits until a session fits it (its bomb count and its stake, when the order names them), as
--      game.slot_force and game.plinko_force wait, and is taken by exactly one session.
--   2. The session carries the order it took (rig_id), what the order makes of it (rig_gold) and where its result came from
--      (source: 1 nobody set it, 2 an admin's order, 3 the auto-lose dial).
--   3. Two SECURITY DEFINER windows for the page, each owned by V140's NOLOGIN admin_board_reader (never the role that migrates):
--      the day's board and one session's detail. Neither writes anything.
--
-- 🔴 THE BOARD AND THE RIG (the lead, 2026-12-27, conditions 1 and 3). A session nobody set keeps the platform's promise: its layout is
-- drawn once, with a cryptographic generator, and NEVER changes — the trigger below still refuses any other outcome. A session that
-- carries a rig (rig_gold IS NOT NULL) may have its UNBROKEN rocks dealt again at each break, because manual play gives the server no way
-- to know the next rock when the board is drawn. Two things still hold, and the trigger asserts both: every rock ALREADY broken keeps
-- what it was (gold stays gold, a bomb stays a bomb), and the board keeps its bomb count (ck_daovang_session_layout). No rock that is not
-- broken ever reaches the wire (CLAUDE.md rule 17), so the player sees exactly what a drawn board looks like. The rocks are swapped in
-- C# (Games.DaoVang.Rigging), inside the same conditional UPDATE as the break — which also demands the layout it decided on.
--
-- Live-safe (LiveMigration): one new table, three columns with a constant default (PostgreSQL 11+ writes no new row version), four CHECKs
-- over a table a closed switch has left small, the guard function replaced, two functions with their grants and owners.

-- ---------------------------------------------------------------------------------------------------------------------
-- 1. The order
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.daovang_force (
    id         bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id    smallint    NOT NULL,
    player_id  bigint      NOT NULL REFERENCES identity.player (id),
    -- The session must have this many bombs for the order to fit; NULL: whatever the player picks.
    mines      smallint,
    -- …and exactly this stake; NULL: whatever they stake.
    stake      bigint,
    -- How many rocks of gold the session gives before the bomb — 0: the very first rock blows up. NULL: the whole board, no bomb at all.
    gold       smallint,
    -- 1 waiting for a session that fits · 2 taken by one · 3 cancelled by the admin.
    status     smallint    NOT NULL DEFAULT 1,
    created_by text        NOT NULL,
    note       text,
    created_at timestamptz NOT NULL DEFAULT now(),
    applied_session_id bigint REFERENCES game.daovang_session (id),
    applied_at timestamptz,
    CONSTRAINT ck_daovang_force_game CHECK (game_id = 607),
    CONSTRAINT ck_daovang_force_mines CHECK (mines IS NULL OR mines BETWEEN 1 AND 15),
    CONSTRAINT ck_daovang_force_stake CHECK (stake IS NULL OR stake BETWEEN 1000 AND 100000000),
    -- "Let them clear the board" is gold IS NULL. A number is at most the gold such a board holds, so an order can never ask for more
    -- rocks of gold than there are (the lead, condition 3): with no bomb count named, the loosest board (one bomb) is the bound, and
    -- the fit at open checks it again against the session's own bomb count.
    CONSTRAINT ck_daovang_force_gold CHECK (gold IS NULL OR (gold >= 0 AND gold <= 20 - coalesce(mines, 1))),
    CONSTRAINT ck_daovang_force_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_daovang_force_created_by CHECK (created_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_daovang_force_note CHECK (note IS NULL OR length(note) <= 500),
    CONSTRAINT ck_daovang_force_applied CHECK ((status = 2) = (applied_session_id IS NOT NULL AND applied_at IS NOT NULL))
);

-- One order waits per player: a second one replaces it only once the first is cancelled.
CREATE UNIQUE INDEX uq_daovang_force_pending ON game.daovang_force (player_id) WHERE status = 1;
CREATE INDEX ix_daovang_force_player ON game.daovang_force (player_id, id DESC);

-- ---------------------------------------------------------------------------------------------------------------------
-- 2. What the session carries
-- ---------------------------------------------------------------------------------------------------------------------

ALTER TABLE game.daovang_session
    ADD COLUMN rig_gold smallint,
    ADD COLUMN rig_id   bigint REFERENCES game.daovang_force (id),
    ADD COLUMN source   smallint NOT NULL DEFAULT 1;

ALTER TABLE game.daovang_session
    ADD CONSTRAINT ck_daovang_session_source CHECK (source IN (1, 2, 3)),
    -- A rigged session is exactly a session whose result somebody set: the two never disagree.
    ADD CONSTRAINT ck_daovang_session_rig CHECK ((rig_gold IS NULL) = (source = 1)),
    -- Only an admin's order has a row to point at; the auto-lose dial has none.
    ADD CONSTRAINT ck_daovang_session_rig_order CHECK ((rig_id IS NOT NULL) = (source = 2)),
    ADD CONSTRAINT ck_daovang_session_rig_gold CHECK (rig_gold IS NULL OR rig_gold BETWEEN 0 AND 20 - mines),
    -- 🔴 Auto-lose is the FIRST rock (the lead, condition 4): playing by hand, one rock of gold and NHẬN is already a profit.
    ADD CONSTRAINT ck_daovang_session_auto_lose CHECK (source <> 3 OR rig_gold = 0);

CREATE INDEX ix_daovang_session_rig ON game.daovang_session (business_day) WHERE source <> 1;

-- ---------------------------------------------------------------------------------------------------------------------
-- 3. The guard, replaced: everything V880 asserted, and the board's one new freedom
-- ---------------------------------------------------------------------------------------------------------------------

CREATE OR REPLACE FUNCTION game.daovang_session_guard() RETURNS trigger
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

    -- 🔴 What the session was opened with never changes — the rig it took and where its result comes from included: an order is read,
    -- taken and written once, with the stake (V882; the lead, condition 1).
    IF (NEW.id, NEW.game_id, NEW.player_id, NEW.login_id, NEW.stake, NEW.mines, NEW.auto, NEW.business_day, NEW.started_at,
        NEW.rig_gold, NEW.rig_id, NEW.source)
       IS DISTINCT FROM (OLD.id, OLD.game_id, OLD.player_id, OLD.login_id, OLD.stake, OLD.mines, OLD.auto, OLD.business_day, OLD.started_at,
        OLD.rig_gold, OLD.rig_id, OLD.source) THEN
        RAISE EXCEPTION 'daovang session %: its rig and what it was opened with never change', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_daovang_session_guard';
    END IF;

    -- 🔴 The board. A session nobody set keeps the one it was drawn: it never changes. A rigged one deals its UNBROKEN rocks again at
    -- each break, and every rock already broken keeps what it was — gold stays gold, a bomb stays a bomb. The bomb count is
    -- ck_daovang_session_layout's, on every row.
    IF NEW.layout IS DISTINCT FROM OLD.layout THEN
        IF OLD.rig_gold IS NULL THEN
            RAISE EXCEPTION 'daovang session %: its board is drawn once and never changes', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_daovang_session_guard';
        END IF;

        IF EXISTS (SELECT 1 FROM unnest(OLD.opened) AS o WHERE ((NEW.layout >> o) & 1) <> ((OLD.layout >> o) & 1)) THEN
            RAISE EXCEPTION 'daovang session %: a rock already broken changed between gold and bomb', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_daovang_session_guard';
        END IF;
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

-- ---------------------------------------------------------------------------------------------------------------------
-- 4. Privileges
-- ---------------------------------------------------------------------------------------------------------------------

-- The game host reads the order waiting for a player, takes it with the stake, and writes what it made the session.
GRANT SELECT ON game.daovang_force TO platform_app;
GRANT UPDATE (status, applied_session_id, applied_at) ON game.daovang_force TO platform_app;
GRANT INSERT (rig_gold, rig_id, source) ON game.daovang_session TO platform_app;
-- 🔴 Only a rigged session may use it: the guard above refuses every other UPDATE of the layout.
GRANT UPDATE (layout) ON game.daovang_session TO platform_app;

-- The admin host writes the order and cancels it; a new row always waits, and the game host stamps it taken.
GRANT SELECT ON game.daovang_force TO backoffice_app;
GRANT INSERT (game_id, player_id, mines, stake, gold, created_by, note) ON game.daovang_force TO backoffice_app;
GRANT UPDATE (status) ON game.daovang_force TO backoffice_app;

-- ---------------------------------------------------------------------------------------------------------------------
-- 5. The page's board: one business day
-- ---------------------------------------------------------------------------------------------------------------------
--
-- game.daovang_admin_board(day) — admin_board_reader. The day the picker asks for, in the business calendar
-- (Asia/Ho_Chi_Minh; the caller works it out, CLAUDE.md rule 14):
--   * day: the day's sessions of real players — how many, how many players, staked, paid, what the house kept, how they ended,
--     and how many of them somebody set (an order, the auto-lose dial) — counted apart, never left out (the lead, condition 5).
--   * mines: the same, per bomb count, so the page can see which boards the money is on.
--   * open: every session standing open right now, whoever's day it began on, with the rocks it has already broken — the page
--     draws its board from them. Not its bombs: only one session, opened by itself, hands those over.
--   * sessions: the day's last 200 sessions that ended, newest first. The factor each paid is the game's own paytable's, worked
--     out in C# (DaoVangAdmin), never by a second copy of it here.
--   * orders: the newest 50 orders of the game, the waiting ones first.
--   * players: the real players, for the order form: name, balance, and what they did on the day.
--   * switchOpen, autoLosePercent: the two levers the page shows but does not own (Games.tsx and AutoLose.tsx own them).
--
-- Cheap on every refresh: the day's rows by ix_daovang_session_day, the open ones by uq_daovang_session_open, the orders by their
-- own index, and a handful of players. No query reads a bet table.

CREATE FUNCTION game.daovang_admin_board(p_day date)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH ended AS (
        SELECT s.id, s.player_id, s.stake, s.mines, s.gold, s.status, s.held, s.auto, s.auto_taken, s.source, s.rig_gold, s.rig_id,
               s.started_at, s.ended_at
          FROM game.daovang_session AS s
          JOIN identity.player AS p ON p.id = s.player_id
         WHERE s.business_day = p_day AND s.status <> 1 AND p.kind = 1
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'day', p_day,
        'switchOpen', coalesce((SELECT w.open FROM game.game_switch AS w WHERE w.game_id = 607), false),
        'autoLosePercent', coalesce((SELECT c.auto_lose_percent FROM game.result_control AS c WHERE c.game_id = 607), 0),
        'totals', (
            SELECT to_jsonb(t) FROM (
                SELECT count(*)                                           AS sessions,
                       count(DISTINCT e.player_id)                        AS players,
                       coalesce(sum(e.stake), 0)::bigint                  AS staked,
                       coalesce(sum(e.held), 0)::bigint                   AS paid,
                       coalesce(sum(e.stake - e.held), 0)::bigint         AS "houseNet",
                       count(*) FILTER (WHERE e.status = 3)               AS blown,
                       count(*) FILTER (WHERE e.status = 2)               AS taken,
                       count(*) FILTER (WHERE e.auto)                     AS auto,
                       count(*) FILTER (WHERE e.auto_taken)               AS "autoTaken",
                       count(*) FILTER (WHERE e.source = 2)               AS ordered,
                       count(*) FILTER (WHERE e.source = 3)               AS "autoLost",
                       coalesce(sum(e.stake - e.held) FILTER (WHERE e.source <> 1), 0)::bigint AS "riggedNet"
                  FROM ended AS e
            ) AS t
        ),
        'mines', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'mines', m.mines, 'sessions', m.sessions, 'staked', m.staked, 'paid', m.paid, 'blown', m.blown)
                   ORDER BY m.mines)
              FROM (SELECT e.mines, count(*) AS sessions, sum(e.stake)::bigint AS staked, sum(e.held)::bigint AS paid,
                           count(*) FILTER (WHERE e.status = 3) AS blown
                      FROM ended AS e
                     GROUP BY e.mines) AS m
        ), '[]'::jsonb),
        'open', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', o.id, 'playerId', o.player_id, 'name', o.name, 'username', o.username, 'stake', o.stake,
                       'mines', o.mines, 'gold', o.gold, 'held', o.held, 'auto', o.auto, 'source', o.source,
                       'rigGold', o.rig_gold, 'opened', to_jsonb(o.opened), 'startedAt', o.started_at, 'deadlineAt', o.deadline_at)
                   ORDER BY o.started_at)
              FROM (SELECT s.id, s.player_id, p.display_name AS name, p.username, s.stake, s.mines, s.gold, s.held, s.auto,
                           s.source, s.rig_gold, s.opened, s.started_at, s.deadline_at
                      FROM game.daovang_session AS s
                      JOIN identity.player AS p ON p.id = s.player_id
                     WHERE s.status = 1 AND p.kind = 1) AS o
        ), '[]'::jsonb),
        'sessions', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', h.id, 'playerId', h.player_id, 'name', h.name, 'username', h.username, 'stake', h.stake,
                       'mines', h.mines, 'gold', h.gold, 'status', h.status, 'paid', h.held, 'auto', h.auto,
                       'autoTaken', h.auto_taken, 'source', h.source, 'rigGold', h.rig_gold, 'rigId', h.rig_id,
                       'startedAt', h.started_at, 'endedAt', h.ended_at)
                   ORDER BY h.ended_at DESC, h.id DESC)
              FROM (SELECT e.*, p.display_name AS name, p.username
                      FROM ended AS e
                      JOIN identity.player AS p ON p.id = e.player_id
                     ORDER BY e.ended_at DESC, e.id DESC
                     LIMIT 200) AS h
        ), '[]'::jsonb),
        'orders', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', f.id, 'playerId', f.player_id, 'name', f.name, 'username', f.username, 'mines', f.mines,
                       'stake', f.stake, 'gold', f.gold, 'status', f.status, 'createdBy', f.created_by, 'createdAt', f.created_at,
                       'note', f.note, 'appliedSessionId', f.applied_session_id, 'appliedAt', f.applied_at)
                   ORDER BY (f.status = 1) DESC, f.id DESC)
              FROM (SELECT o.*, p.display_name AS name, p.username
                      FROM game.daovang_force AS o
                      JOIN identity.player AS p ON p.id = o.player_id
                     WHERE o.game_id = 607
                     ORDER BY (o.status = 1) DESC, o.id DESC
                     LIMIT 50) AS f
        ), '[]'::jsonb),
        'players', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', q.id, 'name', q.display_name, 'username', q.username,
                       'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a
                                             WHERE a.owner_id = q.id AND a.kind IN (1, 2)), 0)::bigint,
                       'sessions', (SELECT count(*) FROM ended AS e WHERE e.player_id = q.id),
                       'staked', coalesce((SELECT sum(e.stake) FROM ended AS e WHERE e.player_id = q.id), 0)::bigint,
                       'paid', coalesce((SELECT sum(e.held) FROM ended AS e WHERE e.player_id = q.id), 0)::bigint,
                       'waiting', EXISTS (SELECT 1 FROM game.daovang_force AS o WHERE o.player_id = q.id AND o.status = 1))
                   ORDER BY q.id)
              FROM (SELECT p.id, p.display_name, p.username FROM identity.player AS p WHERE p.kind = 1 ORDER BY p.id LIMIT 200) AS q
        ), '[]'::jsonb)
    );
$$;

REVOKE ALL ON FUNCTION game.daovang_admin_board(date) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.daovang_admin_board(date) TO backoffice_app;

-- ---------------------------------------------------------------------------------------------------------------------
-- 6. The page's round detail: one session
-- ---------------------------------------------------------------------------------------------------------------------
--
-- game.daovang_admin_session(id) — admin_board_reader. One session whole: its stake and bomb count, the rocks broken in the order
-- they were broken, the board's bombs, what it paid, where its result came from, and the order that set it when one did. The
-- factor of each step is the paytable's, worked out in C#. The board of a session still OPEN is shown too: the admin panel is the
-- owner's own (CLAUDE.md, sandbox) — it never leaves the admin host, and the game host still sends the player nothing but broken
-- rocks (rule 17).

CREATE FUNCTION game.daovang_admin_session(p_id bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object(
        'id', s.id,
        'playerId', s.player_id,
        'name', p.display_name,
        'username', p.username,
        'kind', p.kind,
        'stake', s.stake,
        'mines', s.mines,
        'opened', to_jsonb(s.opened),
        'bombs', (SELECT coalesce(jsonb_agg(c ORDER BY c), '[]'::jsonb) FROM generate_series(0, 19) AS c WHERE (s.layout >> c) & 1 = 1),
        'gold', s.gold,
        'status', s.status,
        'paid', s.held,
        'auto', s.auto,
        'autoTaken', s.auto_taken,
        'source', s.source,
        'rigGold', s.rig_gold,
        'businessDay', s.business_day,
        'startedAt', s.started_at,
        'lastBreakAt', s.last_break_at,
        'deadlineAt', s.deadline_at,
        'endedAt', s.ended_at,
        'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a
                              WHERE a.owner_id = s.player_id AND a.kind IN (1, 2)), 0)::bigint,
        'order', (
            SELECT to_jsonb(y) FROM (
                SELECT f.id, f.mines, f.stake, f.gold, f.created_by AS "createdBy", f.created_at AS "createdAt", f.note,
                       f.applied_at AS "appliedAt"
                  FROM game.daovang_force AS f
                 WHERE f.id = s.rig_id
            ) AS y
        ))
      FROM game.daovang_session AS s
      JOIN identity.player AS p ON p.id = s.player_id
     WHERE s.id = p_id;
$$;

REVOKE ALL ON FUNCTION game.daovang_admin_session(bigint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.daovang_admin_session(bigint) TO backoffice_app;

-- What the two windows read of Đào Vàng: its sessions and its orders. The players, accounts and the game's switch and
-- result_control are admin_board_reader's since V140/V182/V192.
GRANT SELECT ON game.daovang_session, game.daovang_force TO admin_board_reader;
ALTER FUNCTION game.daovang_admin_board(date) OWNER TO admin_board_reader;
ALTER FUNCTION game.daovang_admin_session(bigint) OWNER TO admin_board_reader;
