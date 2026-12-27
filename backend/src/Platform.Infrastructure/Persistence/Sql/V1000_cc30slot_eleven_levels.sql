-- The cc30 slot family's eleventh bet level (docs/cong/go88/KHAO-SAT-KTEK.md section 6.2; the lead's go-ahead, 2026-12-27).
-- V1000: chat 36's own number (V1000-V1004); EF 20261228200000.
--
-- Why: Hắc Thoại Ngộ Không (621, the Ktek bundle ktek_slot_9831) offers ELEVEN bet levels, not ten. Config9831.js:83-95 keys its
-- STEPS "1" to "9", then "a" and "b" (1,000 … 1,000,000 a spin), its rule page names all eleven coin prices
-- (Sprites/9831_Info_5.png: "Giá xu: 20 | 40 | 60 | 100 | 200 | 400 | 600 | 1,000 | 2,000 | 10,000 | 20,000"), and the recorded
-- frames of the real server list a pool of each of them (_frompack/TutorialData9831.json trialJpl, 9831_1_GRAND to
-- 9831_b_GRAND). The client keys a level by the first character of its mb entry (Director.js:325-330), so the eleventh is "b"
-- (Games.Slots.Cc30.BetLadder.KeyOf); the database keeps the level as a number, 1 to 11, and nothing here writes a key.
--
-- What must hold whatever the code does:
--   * a pool, a session, a session's pool level and a carry are of bet level 1 to 11           (four CHECKs, widened)
--
-- Live: four CHECKs dropped and added, each validated over the rows it holds (1 to 10 already: the wider CHECK holds them all);
-- no lock a running session holds past its transaction, which the migrator gives way to. V390 widened the first three from 9 to
-- 10 the same way; V961 added the fourth.

ALTER TABLE game.cc30_slot_pool
    DROP CONSTRAINT ck_cc30_slot_pool_bet_level,
    ADD CONSTRAINT ck_cc30_slot_pool_bet_level CHECK (bet_level BETWEEN 1 AND 11);

ALTER TABLE game.cc30_slot_session
    DROP CONSTRAINT ck_cc30_slot_session_levels,
    ADD CONSTRAINT ck_cc30_slot_session_levels CHECK (bet_level BETWEEN 1 AND 11 AND extra_level BETWEEN 0 AND 9);

ALTER TABLE game.cc30_slot_session
    DROP CONSTRAINT ck_cc30_slot_session_pool_level,
    ADD CONSTRAINT ck_cc30_slot_session_pool_level CHECK (pool_level BETWEEN 1 AND 11);

ALTER TABLE game.cc30_slot_carry
    DROP CONSTRAINT ck_cc30_slot_carry_bet_level,
    ADD CONSTRAINT ck_cc30_slot_carry_bet_level CHECK (bet_level BETWEEN 1 AND 11);
