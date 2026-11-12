-- Live core lane, C3a.2 (docs/THIET-KE-LIVE.md §6.3): the video ticket of each of the nine live games is played on the
-- OPERATOR's own player page, on the operator's current web domain (V-B): its tickets are bound to that domain (Sunwin closes
-- 4903 elsewhere; the C5 mint answers 400 for any other site). So the worker's broker stores, beside each ticket, the absolute
-- page it plays on, and the ticket's real expiry, read from the JWT's own exp claim: the upstream may hand back a ticket it
-- already gave (V0, 13/11: one 433 s old), so "obtained now + a lifetime" overstates it.
--
-- The rows are an operational cache of short-lived tickets (V351): none survives a broker pass for long, and no row was ever
-- written on production (Live:Video:Enabled has been off). They are dropped here so the new columns can be NOT NULL; the
-- broker writes them again on its first pass.

DELETE FROM game.live_video_token;

ALTER TABLE game.live_video_token
    -- The operator's player page with sound, absolute, without its query: the client adds ?stream-name=…&jwtoken=… (and its own
    -- flags) exactly as it does on its own pages (GameConfigManager.ts:494-524, C5BCLConfig.ts:61-62).
    ADD COLUMN player_page text NOT NULL,
    -- The page without sound (Tài Xỉu and Xóc Đĩa only: their dual mode plays the second table muted); null for a C5 table.
    ADD COLUMN player_page_nosound text,
    -- When the ticket stops opening a NEW connection (the JWT's exp claim). An open connection outlives it (V0 P3).
    ADD COLUMN expires_at timestamptz NOT NULL,
    -- https only (our CSP frames https: and nothing else), no query, no fragment, no credentials: the page alone.
    ADD CONSTRAINT ck_live_video_token_page
        CHECK (player_page ~ '^https://[A-Za-z0-9.-]+(:[0-9]+)?/[A-Za-z0-9._/-]*$' AND length(player_page) <= 512),
    ADD CONSTRAINT ck_live_video_token_page_nosound
        CHECK (player_page_nosound IS NULL
               OR (player_page_nosound ~ '^https://[A-Za-z0-9.-]+(:[0-9]+)?/[A-Za-z0-9._/-]*$' AND length(player_page_nosound) <= 512)),
    ADD CONSTRAINT ck_live_video_token_stream CHECK (length(stream_name) BETWEEN 1 AND 200),
    ADD CONSTRAINT ck_live_video_token_times CHECK (obtained_at <= renew_at AND renew_at <= expires_at AND obtained_at < expires_at);

-- Privileges: unchanged (V351 granted the table, and so its new columns, to platform_app and backoffice_app).
