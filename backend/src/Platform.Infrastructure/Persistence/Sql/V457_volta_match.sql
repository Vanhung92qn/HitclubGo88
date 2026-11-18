-- V457 (stamp 20261119130000): what the Volta pages show of the provider's matches (docs/THIET-KE-VOLTA.md §B.5.5) — beside the round
-- mirror game.live_round, which the money reads and which holds only the match open for betting and the results. No money here.
--   * game.volta_match: every match the feed sees (Volta 313, Volta S 325), one row a match — its teams and logos, its start and finish,
--     its clip (the provider's m3u8, played only in the provider's player page), the provider's hash and the result code it is the MD5
--     of (Volta 313's MD5 panel; the code comes with the result), Volta S's head-to-head. The feed
--     writes a row when it first sees the match and refreshes it as the provider fills it in; the game hosts read the newest rows to tell
--     the pages. Rows older than a week are swept by the feed.
--   * game.volta_feed: one row a game — the provider's player page base (its setting's urlVideoJS, read at each connect), when the feed
--     last had a game frame (a silent feed puts the game in maintenance), and Volta S's jackpot meter and reels as the provider shows them
--     (display only: no money, no pop rules — the owner, 2026-11-18).
-- Written by the worker, read by the game hosts (platform_app); game.volta_match also read by the live monitor (live_monitor_reader).
-- Live-safe: two new tables.

CREATE TABLE game.volta_match (
    game_id       smallint    NOT NULL CHECK (game_id IN (313, 325)),
    event_id      bigint      NOT NULL CHECK (event_id > 0),
    home          text        NOT NULL CHECK (char_length(home) BETWEEN 1 AND 128),
    away          text        NOT NULL CHECK (char_length(away) BETWEEN 1 AND 128),
    home_logo     text        NULL     CHECK (char_length(home_logo) <= 512),
    away_logo     text        NULL     CHECK (char_length(away_logo) <= 512),
    starts_at     timestamptz NOT NULL,
    finishes_at   timestamptz NULL,
    video_link    text        NULL     CHECK (char_length(video_link) <= 1024),
    hash          text        NULL     CHECK (char_length(hash) <= 128),
    result_code   text        NULL     CHECK (char_length(result_code) <= 512),
    head_to_head  jsonb       NULL     CHECK (jsonb_typeof(head_to_head) IN ('object', 'array') AND pg_column_size(head_to_head) <= 16384),
    first_seen_at timestamptz NOT NULL DEFAULT now(),
    updated_at    timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (game_id, event_id)
);

-- The hosts read a game's newest matches; the sweep reads the oldest.
CREATE INDEX ix_volta_match_starts ON game.volta_match (game_id, starts_at DESC);

CREATE TABLE game.volta_feed (
    game_id         smallint    NOT NULL PRIMARY KEY CHECK (game_id IN (313, 325)),
    video_base      text        NULL     CHECK (char_length(video_base) <= 512),
    last_frame_at   timestamptz NOT NULL,
    jackpot_amount  bigint      NULL     CHECK (jackpot_amount >= 0),
    -- The five reels as the page reads them: five of 1..5 (V O L T A), comma-joined.
    jackpot_slots   text        NULL     CHECK (jackpot_slots ~ '^[1-5](,[1-5]){4}$'),
    jackpot_won     boolean     NOT NULL DEFAULT false,
    jackpot_seen_at timestamptz NULL
);

GRANT SELECT, INSERT, UPDATE, DELETE ON game.volta_match TO platform_app;
GRANT SELECT, INSERT, UPDATE ON game.volta_feed TO platform_app;

-- The live monitor reads its Volta tiles from the database as it reads 305/306 (docs/THIET-KE-LIVE.md §4.7 (a); game-live and Lõi Live,
-- 2026-11-18): the match's teams, start and clip. SELECT on this one display table beside game.live_round, nothing else — no money
-- column here, and LiveMonitorReaderTests asserts the role's exact set of tables.
GRANT SELECT ON game.volta_match TO live_monitor_reader;
