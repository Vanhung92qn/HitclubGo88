-- P7d (2026-10-16): Tài Xỉu all virtual — the big names' entries (docs/THIET-KE-BOT-CHUNG.md §3.2; owner, 2026-10-16: wallet
-- bots only for the card games, "mình cho bot ảo lên bảng xếp hạng thôi").
--
-- A big entry is ONE pool chunk shown under ONE big name (a fixed one per cent of the crowd's names): a pool's real bet of 50 to
-- 500 million, written before its bet and before the dice like every chunk (V019), and bounded by the round's loss ceiling
-- (counter_cap) like every chunk. The day's top reads these entries and nothing else of the crowd.
--
--   1. game.crowd_settings gains the entries' knobs, OFF by default (0 entries a round):
--        big_entries_peak — big entries a round at the peak hour, both sides together (the hour's share of it, drawn);
--        big_stake_mean   — an entry's mean amount;
--        big_stake_max    — an entry's most: 500 million at most (the lead's bound), never under the mean.
--      UPDATE is granted column by column, as V019's.
--   2. game.crowd_chunk.big marks a big entry: one share only. Indexed for the day's top, which reads a round's entries only.
--
-- Live: the new columns carry constant defaults (no table rewrite); the CHECKs read every existing row once (none is big).

ALTER TABLE game.crowd_settings
    ADD COLUMN big_entries_peak smallint NOT NULL DEFAULT 0,
    ADD COLUMN big_stake_mean   bigint   NOT NULL DEFAULT 100000000,
    ADD COLUMN big_stake_max    bigint   NOT NULL DEFAULT 500000000,
    ADD CONSTRAINT ck_crowd_settings_big_entries_peak CHECK (big_entries_peak BETWEEN 0 AND 20),
    ADD CONSTRAINT ck_crowd_settings_big_stake_mean CHECK (big_stake_mean BETWEEN 50000000 AND 500000000),
    ADD CONSTRAINT ck_crowd_settings_big_stake_max CHECK (big_stake_max BETWEEN big_stake_mean AND 500000000);

GRANT UPDATE (big_entries_peak, big_stake_mean, big_stake_max) ON game.crowd_settings TO platform_app;

ALTER TABLE game.crowd_chunk
    ADD COLUMN big boolean NOT NULL DEFAULT false,
    ADD CONSTRAINT ck_crowd_chunk_big CHECK (NOT big OR cardinality(amounts) = 1);

CREATE INDEX ix_crowd_chunk_big ON game.crowd_chunk (round_id) WHERE big;
