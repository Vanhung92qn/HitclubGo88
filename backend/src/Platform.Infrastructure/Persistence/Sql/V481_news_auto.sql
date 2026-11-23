-- V481 (stamp 20261123110000): automatic lobby news — jackpot news and the daily golden board — and the "admin news always kept"
-- policy (News & Mail lane, Phase 2b/2c/2d; owner 2026-11-23, lead-reviewed). The admin host writes nothing new here directly: it
-- only tunes the settings through a SECURITY DEFINER function (news_mail_writer, V480); the worker publishes the automatic news.
--
--   * 2e: game.lobby_post_order gains an attempt counter. A deterministic programming error must not retry every second forever at
--     the head of the queue (ReadToCarryOutAsync takes the oldest 20) — past a limit the worker refuses the order (status 3) with a note.
--   * 2d: lobby.news gains auto_retract_at. NULL means an admin's news, kept forever; NOT NULL means automatic, self-retracting. The
--     20-slot window the client shows (getTopNews, 20 item views) is shared by both, so "admin news is always kept" is guaranteed AT
--     READ, not only by a cap: the shown list picks the admin news first (newest, up to 20), then fills the rest with the newest
--     automatic news — so an admin item in the newest 20 admin items is never pushed out by automatic news.
--   * 2b: one jackpot news per pop (game.lobby_jackpot_news, keyed by the pop) — exactly once. Rate-limited and thresholded by the
--     settings. A pop's game_id is the pool's jackpot CODE (the Keno lane's lesson), mapped to a name in C#.
--   * 2c: one golden board per business day (game.lobby_golden_board, keyed by the day) — exactly once.
--   * game.lobby_auto_news_settings (one row): the admin tunes whether jackpot news / the golden board are on, the jackpot threshold
--     and per-hour rate, and how many hours automatic news lives. OFF by default — the admin turns them on.
--
-- No money, no RefKind/AccountKind. Live: a column, two columns' grants, three tables, two functions and grants.

-- ---------------------------------------------------------------------------------------------------
-- 2e — the posting order's attempt counter
-- ---------------------------------------------------------------------------------------------------

ALTER TABLE game.lobby_post_order ADD COLUMN attempts integer NOT NULL DEFAULT 0;
GRANT UPDATE (attempts) ON game.lobby_post_order TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- 2d — automatic, self-retracting news on lobby.news
-- ---------------------------------------------------------------------------------------------------

ALTER TABLE lobby.news ADD COLUMN auto_retract_at timestamptz;
-- The sweep's pick: automatic news still in view whose time has come.
CREATE INDEX ix_news_auto_retract ON lobby.news (auto_retract_at) WHERE retracted_at IS NULL AND auto_retract_at IS NOT NULL;
-- The worker already has INSERT (title, content, url, published_by) and UPDATE (retracted_at, retracted_by) from V035.
GRANT INSERT (auto_retract_at) ON lobby.news TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- 2b — one jackpot news per pop
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.lobby_jackpot_news (
    pop_id       bigint      PRIMARY KEY REFERENCES game.jackpot_pop (id),
    news_id      bigint      NOT NULL,
    published_at timestamptz NOT NULL DEFAULT clock_timestamp()
);
GRANT SELECT, INSERT ON game.lobby_jackpot_news TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- 2c — one golden board per business day
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.lobby_golden_board (
    business_day date        PRIMARY KEY,
    news_id      bigint      NOT NULL,
    published_at timestamptz NOT NULL DEFAULT clock_timestamp()
);
GRANT SELECT, INSERT ON game.lobby_golden_board TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- The automatic-news settings (one row; OFF by default)
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.lobby_auto_news_settings (
    only_row           boolean     PRIMARY KEY DEFAULT true,
    jackpot_news_on    boolean     NOT NULL DEFAULT false,
    jackpot_threshold  bigint      NOT NULL DEFAULT 50000000,
    jackpot_per_hour   integer     NOT NULL DEFAULT 6,
    golden_board_on    boolean     NOT NULL DEFAULT false,
    auto_retract_hours integer     NOT NULL DEFAULT 12,
    updated_by         text,
    updated_at         timestamptz,
    CONSTRAINT ck_lobby_auto_news_one_row CHECK (only_row),
    CONSTRAINT ck_lobby_auto_news_threshold CHECK (jackpot_threshold BETWEEN 1 AND 1000000000000),
    CONSTRAINT ck_lobby_auto_news_per_hour CHECK (jackpot_per_hour BETWEEN 0 AND 60),
    CONSTRAINT ck_lobby_auto_news_retract CHECK (auto_retract_hours BETWEEN 1 AND 168),
    CONSTRAINT ck_lobby_auto_news_updated CHECK ((updated_at IS NULL) = (updated_by IS NULL))
);
INSERT INTO game.lobby_auto_news_settings (only_row) VALUES (true);
GRANT SELECT ON game.lobby_auto_news_settings TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- The admin's tuning of the settings (SECURITY DEFINER, news_mail_writer) and the page's read (admin_board_reader)
-- ---------------------------------------------------------------------------------------------------

CREATE FUNCTION game.admin_set_auto_news_settings(
    p_jackpot_on boolean, p_threshold bigint, p_per_hour integer, p_golden_on boolean, p_retract_hours integer, p_by text)
    RETURNS void LANGUAGE sql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
    UPDATE game.lobby_auto_news_settings
       SET jackpot_news_on = p_jackpot_on, jackpot_threshold = p_threshold, jackpot_per_hour = p_per_hour,
           golden_board_on = p_golden_on, auto_retract_hours = p_retract_hours, updated_by = p_by, updated_at = clock_timestamp()
     WHERE only_row;
$$;

CREATE FUNCTION game.admin_auto_news_settings()
    RETURNS jsonb LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
    SELECT jsonb_build_object(
               'jackpotNewsOn', s.jackpot_news_on, 'jackpotThreshold', s.jackpot_threshold, 'jackpotPerHour', s.jackpot_per_hour,
               'goldenBoardOn', s.golden_board_on, 'autoRetractHours', s.auto_retract_hours, 'updatedBy', s.updated_by, 'updatedAt', s.updated_at)
      FROM game.lobby_auto_news_settings AS s WHERE s.only_row;
$$;

GRANT UPDATE (jackpot_news_on, jackpot_threshold, jackpot_per_hour, golden_board_on, auto_retract_hours, updated_by, updated_at)
    ON game.lobby_auto_news_settings TO news_mail_writer;
ALTER FUNCTION game.admin_set_auto_news_settings(boolean, bigint, integer, boolean, integer, text) OWNER TO news_mail_writer;

GRANT SELECT ON game.lobby_auto_news_settings TO admin_board_reader;
ALTER FUNCTION game.admin_auto_news_settings() OWNER TO admin_board_reader;

REVOKE ALL ON FUNCTION game.admin_set_auto_news_settings(boolean, bigint, integer, boolean, integer, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_auto_news_settings() FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_set_auto_news_settings(boolean, bigint, integer, boolean, integer, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_auto_news_settings() TO backoffice_app;

-- ---------------------------------------------------------------------------------------------------
-- The shown-news selection, admin-first (used by the client read in C# and the admin preview below): the newest 20, with the admin
-- news chosen before the automatic ones, then displayed newest first. Expired automatic news is excluded (the sweep also retracts it).
-- admin_lobby_news_list (V480) is replaced to match what the client now shows.
-- ---------------------------------------------------------------------------------------------------

CREATE OR REPLACE FUNCTION game.admin_lobby_news_list()
    RETURNS jsonb LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
    SELECT coalesce(jsonb_agg(
               jsonb_build_object('id', n.id, 'title', n.title, 'content', n.content, 'url', coalesce(n.url, ''),
                                  'publishedAt', n.published_at, 'publishedBy', n.published_by, 'auto', n.auto_retract_at IS NOT NULL)
               ORDER BY n.published_at DESC, n.id DESC), '[]'::jsonb)
      FROM (SELECT a.id, a.title, a.content, a.url, a.published_at, a.published_by, a.auto_retract_at,
                   row_number() OVER (ORDER BY (a.auto_retract_at IS NOT NULL), a.published_at DESC, a.id DESC) AS rn
              FROM lobby.news AS a
             WHERE a.retracted_at IS NULL AND (a.auto_retract_at IS NULL OR a.auto_retract_at > clock_timestamp())) AS n
     WHERE n.rn <= 20
$$;
