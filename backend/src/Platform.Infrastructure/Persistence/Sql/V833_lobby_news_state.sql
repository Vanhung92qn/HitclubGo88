-- ===================================================================================================
-- V833 — What one player did with one news item (ticket 01 of batch 4, item 5).
--
-- The generation-B clients (Hitclub, Go88) have no news list of their own: the lobby's "Tin tức" button
-- answers "Tính năng sắp ra mắt !" whatever the profile says ([H] T639/HeaderUi.ts:258-266, [G] T638:310-318).
-- What they do have is a mailbox that asks TWO calls and shows ONE list sorted by id (T621/PopupMail.ts:64-109,
-- both clients): the player's own mails, and the "system" ones. So the admin's news is served there.
--
-- A mail is a row per player, and lobby.mail already carries read_at and deleted_at. News is ONE row for
-- everybody (lobby.news), so what each player did with it has to be kept beside it — this table. Nothing is
-- ever deleted: a news item a player hid is hidden from that player alone, and the item itself stays in view
-- for the rest.
--
-- Only the admin's own news (source = 0) is served to a mailbox; the automatic items (a jackpot pop, the
-- golden board — source 1 and 2, V481/V482) keep to the Sunwin news list, where they belong: a mailbox entry
-- per pop would bury the mail a person wrote.
--
-- Live-safe (LiveMigration): a new table, its index and its grants. No row of a running table is touched; the
-- foreign keys lock lobby.news and identity.player in SHARE ROW EXCLUSIVE for a moment, as every migration
-- that brought a table referencing them did.
-- ===================================================================================================

CREATE TABLE lobby.news_state (
    news_id    bigint      NOT NULL REFERENCES lobby.news (id),
    player_id  bigint      NOT NULL REFERENCES identity.player (id),
    -- The database's clock, never the writer's, as lobby.mail's two are.
    read_at    timestamptz,
    hidden_at  timestamptz,
    PRIMARY KEY (news_id, player_id),
    -- A row says something: one is written by a read or by a hide, and neither is ever taken back.
    CONSTRAINT ck_news_state_said CHECK (read_at IS NOT NULL OR hidden_at IS NOT NULL)
);

-- The player's marks for the news in view: read with it, by the id the list is ordered on. The primary key
-- serves the other way round (one item, every player), which the admin's counts read.
CREATE INDEX ix_news_state_player ON lobby.news_state (player_id, news_id);

GRANT SELECT ON lobby.news_state TO platform_app;
GRANT INSERT (news_id, player_id, read_at, hidden_at) ON lobby.news_state TO platform_app;
GRANT UPDATE (read_at, hidden_at) ON lobby.news_state TO platform_app;
