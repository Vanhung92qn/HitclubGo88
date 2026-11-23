-- V485 (stamp 20261123150000): the daily golden board's news (News & Mail lane, Phase 2c; owner 2026-11-23 "bảng vàng mỗi ngày",
-- lead-reviewed, option E). At 00:05 local time the worker publishes one news item listing the biggest winners of the business day
-- before: Tài Xỉu's own ranking of that day (its real players and the big names it already shows, game.crowd_chunk.big) and every
-- other game's real players (kind 1, not test accounts), read person by person from the ledger. Exactly once a day by the marker of
-- V481 (game.lobby_golden_board, keyed by the day), written in the news's transaction; the switch is V481's golden_board_on (off).
--
--   * lobby.news.source gains 3 = the golden board, an automatic item (auto_retract_at NOT NULL): ck_news_source_admin holds as it is.
--
-- No money, no RefKind/AccountKind. Live: one CHECK replaced.

ALTER TABLE lobby.news DROP CONSTRAINT ck_news_source;
ALTER TABLE lobby.news ADD CONSTRAINT ck_news_source CHECK (source IN (0, 1, 2, 3));
