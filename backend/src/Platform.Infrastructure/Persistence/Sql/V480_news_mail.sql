-- V480 (stamp 20261123100000): the lobby's news and mail from the admin panel (P8; docs/HOP-DONG-TAI-KHOAN-SANH.md §3,
-- docs/VAN-HANH.md "Thư và tin tức"; owner 2026-11-23 — admin composes & sends news/mail, plus scheduled/repeating news).
--
-- The boundary (V030, the money khuôn V475/V476): the admin host (backoffice_app) NEVER writes the lobby schema. It writes an
-- ORDER (or a schedule) into game.* through a SECURITY DEFINER function owned by news_mail_writer — a new NOLOGIN role, a member
-- of nothing — and the WORKER (platform_app, which already holds V035's lobby grants) carries the order out by the SAME services
-- LobbyNews/LobbyMailbox (so "P8 gọi cùng service", HOP-DONG §3.3, is honoured — the worker calls them on the admin's behalf).
-- news_mail_writer needs NO lobby grant at all: it only inserts orders/schedules and reads back the columns it compares.
--
-- Exactly once (CLAUDE.md rule 3): request_id is the page's id of one click; the same request with the same content is the same
-- order, with another content it is NWS01, raised loudly. The worker answers an order in ONE transaction by a conditional update
-- of a row still to carry out (rule 18) together with the lobby write and its TransactionalNotify. A "send to all" is one mail per
-- (order, player) guaranteed by a UNIQUE delivery marker inserted in the same transaction as the mail — resumable across restarts.
-- A scheduled publish is one news per (schedule, fire slot) guaranteed by a UNIQUE fire marker in the same transaction as the news.
-- No money, no ledger: no RefKind, no AccountKind.
--
-- Live: a role, four tables, functions and grants; nothing a running round holds is locked.

-- ---------------------------------------------------------------------------------------------------
-- The role that owns the admin's writes (a member of nothing, with no members — checked both ways, as V475's money_adjuster).
-- ---------------------------------------------------------------------------------------------------

DO $$
DECLARE
    offending text;
BEGIN
    IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'news_mail_writer') THEN
        CREATE ROLE news_mail_writer;
    END IF;

    SELECT string_agg(format('%s is a member of %s', m.member::regrole, m.roleid::regrole), '; ')
      INTO offending
      FROM pg_catalog.pg_auth_members AS m
     WHERE m.member = 'news_mail_writer'::regrole OR m.roleid = 'news_mail_writer'::regrole;

    IF offending IS NOT NULL THEN
        RAISE EXCEPTION 'news_mail_writer must not be a member of any role, nor have members: %', offending;
    END IF;
END
$$;

ALTER ROLE news_mail_writer NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT;

-- ---------------------------------------------------------------------------------------------------
-- The admin's posting orders: publish a news (1), retract a news (2), send a mail (3). One row per request id.
--   status: 1 to carry out · 2 done · 3 refused (nothing posted; the note says why).
--   Lengths follow V035's own CHECKs (title 1..200, content 1..4000, url ≤ 500): a bad order can never be inserted, so it never
--   becomes a stuck order (CLAUDE.md rule 3; the admin service also refuses it before the database).
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.lobby_post_order (
    id             bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    request_id     uuid        NOT NULL,
    kind           smallint    NOT NULL,                 -- 1 publish news · 2 retract news · 3 send mail
    title          text,                                 -- publish news, send mail
    content        text,                                 -- publish news, send mail
    url            text,                                 -- publish news (optional)
    target_news_id bigint,                               -- retract news
    audience       smallint,                             -- send mail: 1 a list of usernames · 2 all the people (kind 1)
    usernames      text[],                               -- send mail with audience 1
    status         smallint    NOT NULL DEFAULT 1,
    note           text,                                 -- a refusal's reason, or a report (e.g. names not found)
    news_id        bigint,                               -- publish news: the published item's id
    not_found      text[],                               -- send mail: the usernames no player has (reported, never blocking)
    created_by     text        NOT NULL,
    created_at     timestamptz NOT NULL DEFAULT clock_timestamp(),
    done_at        timestamptz,
    CONSTRAINT uq_lobby_post_order_request UNIQUE (request_id),
    CONSTRAINT ck_lobby_post_order_kind CHECK (kind IN (1, 2, 3)),
    CONSTRAINT ck_lobby_post_order_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_lobby_post_order_ended CHECK ((status IN (2, 3)) = (done_at IS NOT NULL)),
    CONSTRAINT ck_lobby_post_order_by CHECK (char_length(created_by) BETWEEN 1 AND 100),
    -- Publish news: a title and content, an optional url; nothing of the other kinds.
    CONSTRAINT ck_lobby_post_order_publish CHECK (kind <> 1 OR (
        char_length(btrim(title, ' ')) BETWEEN 1 AND 200 AND char_length(btrim(content, ' ')) BETWEEN 1 AND 4000
        AND (url IS NULL OR char_length(url) BETWEEN 1 AND 500)
        AND target_news_id IS NULL AND audience IS NULL AND usernames IS NULL)),
    -- Retract news: just the target; nothing else.
    CONSTRAINT ck_lobby_post_order_retract CHECK (kind <> 2 OR (
        target_news_id IS NOT NULL
        AND title IS NULL AND content IS NULL AND url IS NULL AND audience IS NULL AND usernames IS NULL)),
    -- Send mail: a title and content, an audience; usernames exactly when the audience is a list; no url, no target.
    CONSTRAINT ck_lobby_post_order_mail CHECK (kind <> 3 OR (
        char_length(btrim(title, ' ')) BETWEEN 1 AND 200 AND char_length(btrim(content, ' ')) BETWEEN 1 AND 4000
        AND audience IN (1, 2) AND (audience = 1) = (usernames IS NOT NULL)
        AND url IS NULL AND target_news_id IS NULL)),
    -- A list of usernames is 1..5000 names, none null (each name's length is the admin service's check, and identity.player.username
    -- is 1..20 by its own CHECK anyway — a longer name simply matches no player). A subquery is not allowed in a CHECK.
    CONSTRAINT ck_lobby_post_order_usernames CHECK (usernames IS NULL OR (
        array_length(usernames, 1) BETWEEN 1 AND 5000 AND array_position(usernames, NULL) IS NULL))
);

-- The worker's pick (the orders to carry out, oldest first) and the page's list / one order it polls.
CREATE INDEX ix_lobby_post_order_to_carry_out ON game.lobby_post_order (id) WHERE status = 1;

-- ---------------------------------------------------------------------------------------------------
-- The mail deliveries: one row per (order, player) — the exactly-once guarantee of a fan-out send (CLAUDE.md rule 3). Inserted in
-- the SAME transaction as the mail; a restart re-derives the remaining recipients by their absence here, never re-sending.
--   mail_id is set in that transaction (the row is claimed first, then the mail written and its id recorded); it is NOT NULL once
--   committed.
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.lobby_mail_delivery (
    order_id     bigint      NOT NULL REFERENCES game.lobby_post_order (id),
    player_id    bigint      NOT NULL REFERENCES identity.player (id),
    mail_id      bigint,
    delivered_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    CONSTRAINT pk_lobby_mail_delivery PRIMARY KEY (order_id, player_id)
);

-- ---------------------------------------------------------------------------------------------------
-- The admin's news schedules: publish an item once at an instant, or every day / every week at a local (Asia/Ho_Chi_Minh) time.
--   A repeating schedule keeps only ONE shown copy: the worker retracts last_news_id in the same transaction as the next publish,
--   so a daily item cannot fill the 20-slot window over time.
--   grace_minutes: if the worker was down at a fire's instant, only the most recent missed fire is published, and only within this
--   grace; older ones are recorded "skipped", never backfilled.
--   minute_of_day is 0..1439 local; day_of_week is 0..6 (0 = Sunday, .NET DayOfWeek).
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.lobby_news_schedule (
    id             bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    request_id     uuid        NOT NULL,
    title          text        NOT NULL,
    content        text        NOT NULL,
    url            text,
    cadence        smallint    NOT NULL,                 -- 1 once · 2 daily · 3 weekly
    run_at         timestamptz,                          -- once
    minute_of_day  smallint,                             -- daily, weekly (local)
    day_of_week    smallint,                             -- weekly (0 Sunday .. 6 Saturday)
    grace_minutes  integer     NOT NULL DEFAULT 30,
    active         boolean     NOT NULL DEFAULT true,
    last_news_id   bigint,
    created_by     text        NOT NULL,
    created_at     timestamptz NOT NULL DEFAULT clock_timestamp(),
    cancelled_at   timestamptz,
    cancelled_by   text,
    CONSTRAINT uq_lobby_news_schedule_request UNIQUE (request_id),
    CONSTRAINT ck_lobby_news_schedule_title CHECK (char_length(btrim(title, ' ')) BETWEEN 1 AND 200),
    CONSTRAINT ck_lobby_news_schedule_content CHECK (char_length(btrim(content, ' ')) BETWEEN 1 AND 4000),
    CONSTRAINT ck_lobby_news_schedule_url CHECK (url IS NULL OR char_length(url) BETWEEN 1 AND 500),
    CONSTRAINT ck_lobby_news_schedule_by CHECK (char_length(created_by) BETWEEN 1 AND 100),
    CONSTRAINT ck_lobby_news_schedule_grace CHECK (grace_minutes BETWEEN 1 AND 1440),
    CONSTRAINT ck_lobby_news_schedule_cadence CHECK (cadence IN (1, 2, 3)),
    CONSTRAINT ck_lobby_news_schedule_once CHECK (cadence <> 1 OR (run_at IS NOT NULL AND minute_of_day IS NULL AND day_of_week IS NULL)),
    CONSTRAINT ck_lobby_news_schedule_daily CHECK (cadence <> 2 OR (run_at IS NULL AND minute_of_day BETWEEN 0 AND 1439 AND day_of_week IS NULL)),
    CONSTRAINT ck_lobby_news_schedule_weekly CHECK (cadence <> 3 OR (run_at IS NULL AND minute_of_day BETWEEN 0 AND 1439 AND day_of_week BETWEEN 0 AND 6)),
    CONSTRAINT ck_lobby_news_schedule_cancelled CHECK ((cancelled_at IS NULL) = (cancelled_by IS NULL))
);

-- The worker's pick: the active schedules.
CREATE INDEX ix_lobby_news_schedule_active ON game.lobby_news_schedule (id) WHERE active;

-- ---------------------------------------------------------------------------------------------------
-- The schedule fires: one row per (schedule, fire slot) — the exactly-once guarantee of a scheduled publish. outcome 1 published
-- (news_id set), 2 skipped (missed past the grace; reason set). The row is written in the SAME transaction as the news.
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.lobby_news_schedule_fire (
    schedule_id bigint      NOT NULL REFERENCES game.lobby_news_schedule (id),
    fire_slot   timestamptz NOT NULL,
    outcome     smallint    NOT NULL,                    -- 1 published · 2 skipped
    news_id     bigint,
    reason      text,
    fired_at    timestamptz NOT NULL DEFAULT clock_timestamp(),
    CONSTRAINT pk_lobby_news_schedule_fire PRIMARY KEY (schedule_id, fire_slot),
    CONSTRAINT ck_lobby_news_schedule_fire_outcome CHECK (outcome IN (1, 2)),
    CONSTRAINT ck_lobby_news_schedule_fire_published CHECK (outcome <> 1 OR news_id IS NOT NULL),
    CONSTRAINT ck_lobby_news_schedule_fire_skipped CHECK (outcome <> 2 OR reason IS NOT NULL)
);

-- ===================================================================================================
-- The admin's writes: one order / schedule per request id (SECURITY DEFINER, owned by news_mail_writer).
-- ===================================================================================================

CREATE FUNCTION game.admin_order_publish_news(p_request uuid, p_title text, p_content text, p_url text, p_by text)
    RETURNS bigint LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE made bigint;
BEGIN
    INSERT INTO game.lobby_post_order (request_id, kind, title, content, url, created_by)
    VALUES (p_request, 1, p_title, p_content, p_url, p_by)
    ON CONFLICT (request_id) DO NOTHING RETURNING id INTO made;
    IF made IS NOT NULL THEN RETURN made; END IF;

    SELECT a.id INTO made FROM game.lobby_post_order AS a
     WHERE a.request_id = p_request AND a.kind = 1
       AND a.title = p_title AND a.content = p_content AND a.url IS NOT DISTINCT FROM p_url AND a.created_by = p_by;
    IF made IS NULL THEN
        RAISE EXCEPTION 'request % is already an order with another content', p_request USING ERRCODE = 'NWS01';
    END IF;
    RETURN made;
END;
$$;

CREATE FUNCTION game.admin_order_retract_news(p_request uuid, p_news bigint, p_by text)
    RETURNS bigint LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE made bigint;
BEGIN
    INSERT INTO game.lobby_post_order (request_id, kind, target_news_id, created_by)
    VALUES (p_request, 2, p_news, p_by)
    ON CONFLICT (request_id) DO NOTHING RETURNING id INTO made;
    IF made IS NOT NULL THEN RETURN made; END IF;

    SELECT a.id INTO made FROM game.lobby_post_order AS a
     WHERE a.request_id = p_request AND a.kind = 2 AND a.target_news_id = p_news AND a.created_by = p_by;
    IF made IS NULL THEN
        RAISE EXCEPTION 'request % is already an order with another content', p_request USING ERRCODE = 'NWS01';
    END IF;
    RETURN made;
END;
$$;

CREATE FUNCTION game.admin_order_send_mail(p_request uuid, p_title text, p_content text, p_audience smallint, p_usernames text[], p_by text)
    RETURNS bigint LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE made bigint;
BEGIN
    INSERT INTO game.lobby_post_order (request_id, kind, title, content, audience, usernames, created_by)
    VALUES (p_request, 3, p_title, p_content, p_audience, p_usernames, p_by)
    ON CONFLICT (request_id) DO NOTHING RETURNING id INTO made;
    IF made IS NOT NULL THEN RETURN made; END IF;

    SELECT a.id INTO made FROM game.lobby_post_order AS a
     WHERE a.request_id = p_request AND a.kind = 3
       AND a.title = p_title AND a.content = p_content AND a.audience = p_audience
       AND a.usernames IS NOT DISTINCT FROM p_usernames AND a.created_by = p_by;
    IF made IS NULL THEN
        RAISE EXCEPTION 'request % is already an order with another content', p_request USING ERRCODE = 'NWS01';
    END IF;
    RETURN made;
END;
$$;

CREATE FUNCTION game.admin_order_news_schedule(
    p_request uuid, p_title text, p_content text, p_url text, p_cadence smallint,
    p_run_at timestamptz, p_minute smallint, p_dow smallint, p_grace integer, p_by text)
    RETURNS bigint LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE made bigint;
BEGIN
    INSERT INTO game.lobby_news_schedule (request_id, title, content, url, cadence, run_at, minute_of_day, day_of_week, grace_minutes, created_by)
    VALUES (p_request, p_title, p_content, p_url, p_cadence, p_run_at, p_minute, p_dow, p_grace, p_by)
    ON CONFLICT (request_id) DO NOTHING RETURNING id INTO made;
    IF made IS NOT NULL THEN RETURN made; END IF;

    SELECT s.id INTO made FROM game.lobby_news_schedule AS s
     WHERE s.request_id = p_request AND s.title = p_title AND s.content = p_content AND s.url IS NOT DISTINCT FROM p_url
       AND s.cadence = p_cadence AND s.run_at IS NOT DISTINCT FROM p_run_at AND s.minute_of_day IS NOT DISTINCT FROM p_minute
       AND s.day_of_week IS NOT DISTINCT FROM p_dow AND s.grace_minutes = p_grace AND s.created_by = p_by;
    IF made IS NULL THEN
        RAISE EXCEPTION 'request % is already a schedule with another content', p_request USING ERRCODE = 'NWS01';
    END IF;
    RETURN made;
END;
$$;

-- Cancels a schedule (stops future fires); false when there is no active schedule by that id.
CREATE FUNCTION game.admin_cancel_news_schedule(p_id bigint, p_by text)
    RETURNS boolean LANGUAGE sql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
    UPDATE game.lobby_news_schedule SET active = false, cancelled_at = clock_timestamp(), cancelled_by = p_by
     WHERE id = p_id AND active
    RETURNING true;
$$;

-- ===================================================================================================
-- The admin's reads (SECURITY DEFINER, owned by admin_board_reader; backoffice_app EXECUTEs — never reads lobby directly).
-- ===================================================================================================

-- The newest posting orders — one order p_id (the page polls it after a click), or all; p_before pages back by id. Each order
-- shows its delivered count (mail) from the delivery table.
CREATE FUNCTION game.admin_lobby_post_list(p_id bigint, p_before bigint, p_limit integer)
    RETURNS jsonb LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
    SELECT coalesce(jsonb_agg(o.line ORDER BY o.id DESC), '[]'::jsonb)
      FROM (SELECT a.id, jsonb_build_object(
                   'id', a.id, 'kind', a.kind, 'title', a.title, 'content', a.content, 'url', a.url,
                   'targetNewsId', a.target_news_id, 'audience', a.audience, 'usernames', a.usernames,
                   'status', a.status, 'note', a.note, 'newsId', a.news_id, 'notFound', a.not_found,
                   'createdBy', a.created_by, 'createdAt', a.created_at, 'doneAt', a.done_at,
                   'sentCount', (SELECT count(*) FROM game.lobby_mail_delivery AS d WHERE d.order_id = a.id)) AS line
              FROM game.lobby_post_order AS a
             WHERE (p_id IS NULL OR a.id = p_id)
               AND (p_before IS NULL OR a.id < p_before)
             ORDER BY a.id DESC
             LIMIT greatest(1, least(coalesce(p_limit, 50), 200))) AS o
$$;

-- The newest schedules (active and cancelled), newest first; p_before pages back by id.
CREATE FUNCTION game.admin_news_schedule_list(p_before bigint, p_limit integer)
    RETURNS jsonb LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
    SELECT coalesce(jsonb_agg(o.line ORDER BY o.id DESC), '[]'::jsonb)
      FROM (SELECT a.id, jsonb_build_object(
                   'id', a.id, 'title', a.title, 'content', a.content, 'url', a.url, 'cadence', a.cadence,
                   'runAt', a.run_at, 'minuteOfDay', a.minute_of_day, 'dayOfWeek', a.day_of_week, 'graceMinutes', a.grace_minutes,
                   'active', a.active, 'lastNewsId', a.last_news_id, 'createdBy', a.created_by, 'createdAt', a.created_at,
                   'cancelledAt', a.cancelled_at,
                   'lastFire', (SELECT to_jsonb(f) FROM (
                        SELECT ff.fire_slot, ff.outcome, ff.news_id, ff.reason, ff.fired_at
                          FROM game.lobby_news_schedule_fire AS ff WHERE ff.schedule_id = a.id
                         ORDER BY ff.fire_slot DESC LIMIT 1) AS f)) AS line
              FROM game.lobby_news_schedule AS a
             WHERE (p_before IS NULL OR a.id < p_before)
             ORDER BY a.id DESC
             LIMIT greatest(1, least(coalesce(p_limit, 50), 200))) AS o
$$;

-- The news a player's list shows now: the ≤ 20 in view, newest first (for the admin's preview and to pick a retract target).
CREATE FUNCTION game.admin_lobby_news_list()
    RETURNS jsonb LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
    SELECT coalesce(jsonb_agg(n.line ORDER BY n.published_at DESC, n.id DESC), '[]'::jsonb)
      FROM (SELECT a.id, a.published_at, jsonb_build_object(
                   'id', a.id, 'title', a.title, 'content', a.content, 'url', coalesce(a.url, ''),
                   'publishedAt', a.published_at, 'publishedBy', a.published_by) AS line
              FROM lobby.news AS a
             WHERE a.retracted_at IS NULL
             ORDER BY a.published_at DESC, a.id DESC
             LIMIT 20) AS n
$$;

-- ===================================================================================================
-- Who may do what
-- ===================================================================================================

-- The admin's write role: insert orders and schedules, read back the columns it compares, cancel a schedule.
GRANT USAGE ON SCHEMA game TO news_mail_writer;
GRANT INSERT (request_id, kind, title, content, url, target_news_id, audience, usernames, created_by) ON game.lobby_post_order TO news_mail_writer;
GRANT SELECT (id, request_id, kind, title, content, url, target_news_id, audience, usernames, created_by) ON game.lobby_post_order TO news_mail_writer;
GRANT INSERT (request_id, title, content, url, cadence, run_at, minute_of_day, day_of_week, grace_minutes, created_by) ON game.lobby_news_schedule TO news_mail_writer;
GRANT SELECT (id, request_id, title, content, url, cadence, run_at, minute_of_day, day_of_week, grace_minutes, created_by, active) ON game.lobby_news_schedule TO news_mail_writer;
GRANT UPDATE (active, cancelled_at, cancelled_by) ON game.lobby_news_schedule TO news_mail_writer;
ALTER FUNCTION game.admin_order_publish_news(uuid, text, text, text, text) OWNER TO news_mail_writer;
ALTER FUNCTION game.admin_order_retract_news(uuid, bigint, text) OWNER TO news_mail_writer;
ALTER FUNCTION game.admin_order_send_mail(uuid, text, text, smallint, text[], text) OWNER TO news_mail_writer;
ALTER FUNCTION game.admin_order_news_schedule(uuid, text, text, text, smallint, timestamptz, smallint, smallint, integer, text) OWNER TO news_mail_writer;
ALTER FUNCTION game.admin_cancel_news_schedule(bigint, text) OWNER TO news_mail_writer;

-- The admin's read role (V140): read the new tables, the lobby's news for the preview, and own the read functions.
GRANT SELECT ON game.lobby_post_order, game.lobby_mail_delivery, game.lobby_news_schedule, game.lobby_news_schedule_fire TO admin_board_reader;
GRANT USAGE ON SCHEMA lobby TO admin_board_reader;
GRANT SELECT ON lobby.news TO admin_board_reader;
ALTER FUNCTION game.admin_lobby_post_list(bigint, bigint, integer) OWNER TO admin_board_reader;
ALTER FUNCTION game.admin_news_schedule_list(bigint, integer) OWNER TO admin_board_reader;
ALTER FUNCTION game.admin_lobby_news_list() OWNER TO admin_board_reader;

-- backoffice_app EXECUTEs the write and read functions, and nothing else of these tables.
REVOKE ALL ON FUNCTION game.admin_order_publish_news(uuid, text, text, text, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_order_retract_news(uuid, bigint, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_order_send_mail(uuid, text, text, smallint, text[], text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_order_news_schedule(uuid, text, text, text, smallint, timestamptz, smallint, smallint, integer, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_cancel_news_schedule(bigint, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_lobby_post_list(bigint, bigint, integer) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_news_schedule_list(bigint, integer) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_lobby_news_list() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_order_publish_news(uuid, text, text, text, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_order_retract_news(uuid, bigint, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_order_send_mail(uuid, text, text, smallint, text[], text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_order_news_schedule(uuid, text, text, text, smallint, timestamptz, smallint, smallint, integer, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_cancel_news_schedule(bigint, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_lobby_post_list(bigint, bigint, integer) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_news_schedule_list(bigint, integer) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_lobby_news_list() TO backoffice_app;

-- The worker (platform_app): the orders and schedules are its to read and to carry out; it writes the delivery and fire markers,
-- the orders' outcome columns, and the schedules' last_news_id. It already writes lobby.news / lobby.mail (V035).
GRANT SELECT ON game.lobby_post_order TO platform_app;
GRANT UPDATE (status, note, news_id, not_found, done_at) ON game.lobby_post_order TO platform_app;
GRANT SELECT, INSERT, UPDATE ON game.lobby_mail_delivery TO platform_app;
GRANT SELECT ON game.lobby_news_schedule TO platform_app;
-- last_news_id tracks the one shown copy; active is cleared when a 'once' schedule fires or is skipped.
GRANT UPDATE (last_news_id, active) ON game.lobby_news_schedule TO platform_app;
GRANT SELECT, INSERT ON game.lobby_news_schedule_fire TO platform_app;
