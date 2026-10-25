-- The lobby's account features (docs/HOP-DONG-TAI-KHOAN-SANH.md §2-§3): what a player set for its game history, its mail,
-- and the news. No money here: the safe moves through the ledger (LedgerReferenceKind.SafeTransfer), and the game history is
-- read from the ledger itself; this schema only says what a player is SHOWN.
--
-- Live-safe (LiveMigration): a new schema with new tables, indexes and grants — no row of a running table is touched, and
-- no lock is taken on one (the foreign keys to identity.player lock it in SHARE ROW EXCLUSIVE for a moment, as every
-- migration that brought a table referencing players did).
--
-- Who writes what (least privilege, column by column):
--   * player_setting — the api, as the player sets its history's keep time, clears its history, or reads the news.
--   * mail — the worker's command writes a mail (later the admin panel, through its own role and migration); the api marks
--     one read or deleted for its player. Nothing is ever deleted: a deleted mail is hidden from its player.
--   * news — the worker's command publishes or retracts (later the admin panel); the api reads.
CREATE SCHEMA lobby;
GRANT USAGE ON SCHEMA lobby TO platform_app;

-- One row per player who set something; a player without one has the defaults.
CREATE TABLE lobby.player_setting (
    player_id              bigint      PRIMARY KEY REFERENCES identity.player (id),
    -- How long the game history keeps a line in view, in minutes: the client's privacy setting (PrivacySettings.ts:97-108,
    -- 141-153) offers 0 (cleared at once), 2, 15 (the default, base-popup/data/sprites/privacy_popup/baomat_3.png) and 60.
    history_keep_minutes   smallint    NOT NULL DEFAULT 15,
    -- "Xoá lịch sử" (GameHistoryPopup.ts:100-117): what moved before this instant is no longer shown — the ledger keeps it.
    history_hidden_before  timestamptz,
    -- When the player last read the news list: news published after it is new to the player (cmd 104 na).
    news_seen_at           timestamptz,
    CONSTRAINT ck_player_setting_keep CHECK (history_keep_minutes IN (0, 2, 15, 60))
);

GRANT SELECT ON lobby.player_setting TO platform_app;
GRANT INSERT (player_id, history_keep_minutes, history_hidden_before, news_seen_at) ON lobby.player_setting TO platform_app;
GRANT UPDATE (history_keep_minutes, history_hidden_before, news_seen_at) ON lobby.player_setting TO platform_app;

-- A player's mail (fetchInbox, readMessage, deleteMessage — MessagePopup.ts:147-180, MessageItemView.ts:56-86).
CREATE TABLE lobby.mail (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    player_id   bigint      NOT NULL REFERENCES identity.player (id),
    -- "Từ:" in the mail's detail (MessagePopup.ts:204).
    sender      text        NOT NULL,
    title       text        NOT NULL,
    content     text        NOT NULL,
    -- The database's clock, never the writer's: the runtime role cannot set it.
    sent_at     timestamptz NOT NULL DEFAULT clock_timestamp(),
    -- Who wrote it: a person's name as the command was given it.
    sent_by     text        NOT NULL,
    read_at     timestamptz,
    deleted_at  timestamptz,
    CONSTRAINT ck_mail_sender CHECK (length(btrim(sender)) BETWEEN 1 AND 50),
    CONSTRAINT ck_mail_title CHECK (length(btrim(title)) BETWEEN 1 AND 200),
    CONSTRAINT ck_mail_content CHECK (length(btrim(content)) BETWEEN 1 AND 4000),
    CONSTRAINT ck_mail_sent_by CHECK (length(btrim(sent_by)) BETWEEN 1 AND 100)
);

-- A player's mail in view, newest first; its unread count reads the same index.
CREATE INDEX ix_mail_player ON lobby.mail (player_id, id DESC) WHERE deleted_at IS NULL;

GRANT SELECT ON lobby.mail TO platform_app;
-- Not id, not sent_at: the identity and the database's clock write them.
GRANT INSERT (player_id, sender, title, content, sent_by) ON lobby.mail TO platform_app;
GRANT UPDATE (read_at, deleted_at) ON lobby.mail TO platform_app;

-- The news (getTopNews — MessagePopup.ts:112-145): at most 20 in view (base-popup/data/prefabs/popup/mailsPopup.prefab has
-- twenty item views; a twenty-first leaves the popup closed).
CREATE TABLE lobby.news (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    title         text        NOT NULL,
    content       text        NOT NULL,
    url           text,
    published_at  timestamptz NOT NULL DEFAULT clock_timestamp(),
    published_by  text        NOT NULL,
    retracted_at  timestamptz,
    retracted_by  text,
    CONSTRAINT ck_news_title CHECK (length(btrim(title)) BETWEEN 1 AND 200),
    CONSTRAINT ck_news_content CHECK (length(btrim(content)) BETWEEN 1 AND 4000),
    CONSTRAINT ck_news_url CHECK (url IS NULL OR length(url) BETWEEN 1 AND 500),
    CONSTRAINT ck_news_published_by CHECK (length(btrim(published_by)) BETWEEN 1 AND 100),
    CONSTRAINT ck_news_retracted CHECK ((retracted_at IS NULL) = (retracted_by IS NULL)
                                        AND (retracted_by IS NULL OR length(btrim(retracted_by)) BETWEEN 1 AND 100))
);

CREATE INDEX ix_news_published ON lobby.news (published_at DESC) WHERE retracted_at IS NULL;

GRANT SELECT ON lobby.news TO platform_app;
GRANT INSERT (title, content, url, published_by) ON lobby.news TO platform_app;
GRANT UPDATE (retracted_at, retracted_by) ON lobby.news TO platform_app;
