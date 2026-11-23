-- V482 (stamp 20261123120000): virtual jackpot news (News & Mail lane, Phase 2c-A; owner 2026-11-23 "tin tự động ảo lẫn thật",
-- lead-reviewed). Real jackpot pops are near-nonexistent on prod (more than a day apart), so the "ảo lẫn thật" jackpot news would
-- almost never fire with real pops alone (Phase 2b). This adds the VIRTUAL jackpot pops — the very ones each game's own jackpot
-- history popup already shows (SlotVirtualBoards, V350) — under the SAME jackpot_news_on switch, threshold, per-hour rate and
-- lifetime, so a news item always matches a pop the player can find in that game's history. Slots first; Bắn Cá a later batch.
--
--   * lobby.news.source — 0 = admin (kept forever), 1 = automatic real jackpot (Phase 2b), 2 = automatic virtual jackpot. It encodes
--     the SAME truth as auto_retract_at (NULL <=> admin <=> source 0), so the admin preview's badge can never disagree with how
--     getTopNews picks the admin news first (lead, 2026-11-23): a CHECK ties them.
--   * game.lobby_virtual_jackpot_news (game_id, pop_key): one virtual jackpot news per (game, pop) — exactly once by its PK. pop_key
--     is the pop's instant in ticks; a virtual pop is a deterministic function of (game, day), so the key is stable on every host and
--     every pass (the worker is one process, but the marker still guards a restart and a re-scan of the same pass's window).
--
-- The admin host writes nothing new here directly. No money, no RefKind/AccountKind. Live: a column (+ its grant and two CHECKs), a
-- table and its grant, one function replaced.

-- ---------------------------------------------------------------------------------------------------
-- lobby.news.source — admin (0) / automatic real jackpot (1) / automatic virtual jackpot (2), tied to auto_retract_at
-- ---------------------------------------------------------------------------------------------------

ALTER TABLE lobby.news ADD COLUMN source smallint NOT NULL DEFAULT 0;
-- Any automatic news that exists so far is real jackpot news (V481's only automatic source): tag it before the CHECK, so the
-- DEFAULT 0 given to those rows does not violate (source = 0) = (auto_retract_at IS NULL).
UPDATE lobby.news SET source = 1 WHERE auto_retract_at IS NOT NULL;
ALTER TABLE lobby.news ADD CONSTRAINT ck_news_source CHECK (source IN (0, 1, 2));
ALTER TABLE lobby.news ADD CONSTRAINT ck_news_source_admin CHECK ((source = 0) = (auto_retract_at IS NULL));
-- The worker (platform_app) already has INSERT (title, content, url, published_by) from V035 and auto_retract_at from V481.
GRANT INSERT (source) ON lobby.news TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- One virtual jackpot news per (game, pop) — exactly once
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.lobby_virtual_jackpot_news (
    game_id      smallint    NOT NULL,
    pop_key      bigint      NOT NULL,
    news_id      bigint      NOT NULL,
    published_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY (game_id, pop_key)
);
GRANT SELECT, INSERT ON game.lobby_virtual_jackpot_news TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- admin_lobby_news_list gains source, for the admin preview's badge (admin / real / virtual). The admin-first selection and the
-- 20-slot window are unchanged (V481). Owned by admin_board_reader, which has table-level SELECT on lobby.news (V480), so the new
-- column is covered.
-- ---------------------------------------------------------------------------------------------------

CREATE OR REPLACE FUNCTION game.admin_lobby_news_list()
    RETURNS jsonb LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
    SELECT coalesce(jsonb_agg(
               jsonb_build_object('id', n.id, 'title', n.title, 'content', n.content, 'url', coalesce(n.url, ''),
                                  'publishedAt', n.published_at, 'publishedBy', n.published_by, 'auto', n.auto_retract_at IS NOT NULL,
                                  'source', n.source)
               ORDER BY n.published_at DESC, n.id DESC), '[]'::jsonb)
      FROM (SELECT a.id, a.title, a.content, a.url, a.published_at, a.published_by, a.auto_retract_at, a.source,
                   row_number() OVER (ORDER BY (a.auto_retract_at IS NOT NULL), a.published_at DESC, a.id DESC) AS rn
              FROM lobby.news AS a
             WHERE a.retracted_at IS NULL AND (a.auto_retract_at IS NULL OR a.auto_retract_at > clock_timestamp())) AS n
     WHERE n.rn <= 20
$$;
