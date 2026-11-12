-- Live games (gid 305 Tài Xỉu Live, 306 Xóc Đĩa Live, 323 Bầu Cua Live): the token vault the broker keeps fresh
-- (docs/NHIEM-VU-GAME-LIVESTREAM.md §4.2, Pha A). V351 (renumbered after main V350 slot_virtual_board); it applies after every number already
-- on main by its stamp (20261112160000). Reserved for this lane (see the doc §7.2).
--
-- These tables are an OPERATIONAL CACHE of short-lived, DERIVED tokens so the processes that need them share one source of
-- truth (CLAUDE.md §2, no shared static state): the worker's broker writes them, the game host and the feed read them. They
-- hold NO secret: the long-lived seed (refreshToken, deviceId, the WS auth frame's info and signature, any account
-- credentials) lives only in the VPS .env as Live:* configuration and never touches the database or the repo (CLAUDE.md §1).
-- No money moves here, so unlike a round or a session these rows are rewritten in place as tokens are renewed — the ledger's
-- rules (§3) are about money rows, not this cache.

-- The account session's current access token, refreshed by the broker about every 25 minutes
-- (POST api100.azhkthg1.net/gameapi/public/auth/refresh). One row per upstream system key ('sunwin' now; 'c5' later).
CREATE TABLE game.live_token_vault (
    key           text        PRIMARY KEY,
    -- The hex access token last obtained; the feed sends it, the broker replaces it each cycle.
    access_token  text        NOT NULL,
    -- When this access token was obtained (TimeProvider, UTC). Its upstream lifetime is about 30 minutes.
    obtained_at   timestamptz NOT NULL,
    -- The refresh token in force: seeded from configuration, and updated here only if upstream rotates it on a refresh.
    -- Null while the seed in configuration is used as-is (Sunwin's refresh token has been stable, not rotated per call).
    refresh_token text,
    updated_at    timestamptz NOT NULL DEFAULT clock_timestamp(),
    CONSTRAINT ck_live_token_vault_key CHECK (key IN ('sunwin', 'c5')),
    CONSTRAINT ck_live_token_vault_access CHECK (length(access_token) BETWEEN 1 AND 8192)
);

-- The current video stream ticket for each live game, renewed by the broker gated by its lifetime
-- (POST api100.azhkthg1.net/gameapi/public/livestream/auth-stream). The game host hands {stream_name, token} to the client,
-- which loads the video DIRECTLY from the upstream CDN (zero bandwidth on the VPS). The token is short-lived (~30 min).
CREATE TABLE game.live_video_token (
    game_id     integer     PRIMARY KEY,
    -- 'Nanocosmos' (the active provider) or 'JStream' (the Dolby Millicast fallback), as auth-stream's response says.
    provider    text        NOT NULL,
    stream_name text        NOT NULL,
    -- The JWT the player's video iframe carries (jwtoken). Never a secret of ours: it is the upstream's short-lived ticket.
    token       text        NOT NULL,
    obtained_at timestamptz NOT NULL,
    -- When the broker considers this ticket spent and renews it (obtained_at + the configured lead under the real lifetime).
    renew_at    timestamptz NOT NULL,
    updated_at  timestamptz NOT NULL DEFAULT clock_timestamp(),
    CONSTRAINT ck_live_video_token_game CHECK (game_id IN (305, 306, 323, 316)),
    CONSTRAINT ck_live_video_token_provider CHECK (provider IN ('Nanocosmos', 'JStream')),
    CONSTRAINT ck_live_video_token_token CHECK (length(token) BETWEEN 1 AND 8192)
);

-- ---------------------------------------------------------------------------------------------------
-- Privileges. The worker's broker reads and REWRITES both rows (this is a cache, not a money ledger);
-- the game host and the feed read them; the backoffice reads them for a future operations view.
-- ---------------------------------------------------------------------------------------------------

GRANT SELECT, INSERT, UPDATE ON game.live_token_vault TO platform_app;
GRANT SELECT, INSERT, UPDATE ON game.live_video_token TO platform_app;
GRANT SELECT ON game.live_token_vault, game.live_video_token TO backoffice_app;
