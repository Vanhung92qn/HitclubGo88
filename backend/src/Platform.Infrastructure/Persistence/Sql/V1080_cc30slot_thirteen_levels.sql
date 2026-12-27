-- The cc30 slot family's twelfth and thirteenth bet levels (docs/cong/go88/HOP-DONG-SU-TU-HO-VE.md section 4).
-- V1080: chat 51's own number (V1080-V1084); EF 20261229130000.
--
-- Why: Su Tu Ho Ve (634, the Ktek bundle ktek_slotv3_9775) offers THIRTEEN bet levels, not eleven. The recorded frames of the
-- real Ktek server list a pool of each of them -- 9775_1_GRAND to 9775_d_GRAND, 1,000,000 to 1,000,000,000
-- (_frompack/TutorialData9775_VND.json, tJ of every step) -- and its USD ladder names twelve (1 .. 9, a, b, c). The client
-- keys a level by the FIRST CHARACTER of its mb entry (Director.ts:404-416), so the twelfth is "c" and the thirteenth "d"
-- (Games.Slots.Cc30.BetLadder.KeyOf); the database keeps the level as a number, 1 to 13, and nothing here writes a key.
--
-- What must hold whatever the code does:
--   * a pool, a session, a session's pool level and a carry are of bet level 1 to 13           (four CHECKs, widened)
--
-- Live: four CHECKs dropped and added, each validated over the rows it holds (1 to 11 already: the wider CHECK holds them
-- all); no lock a running session holds past its transaction, which the migrator gives way to. V390 widened the first three
-- from 9 to 10 this way, V961 added the fourth and V1000 took all four to 11.

ALTER TABLE game.cc30_slot_pool
    DROP CONSTRAINT ck_cc30_slot_pool_bet_level,
    ADD CONSTRAINT ck_cc30_slot_pool_bet_level CHECK (bet_level BETWEEN 1 AND 13);

ALTER TABLE game.cc30_slot_session
    DROP CONSTRAINT ck_cc30_slot_session_levels,
    ADD CONSTRAINT ck_cc30_slot_session_levels CHECK (bet_level BETWEEN 1 AND 13 AND extra_level BETWEEN 0 AND 9);

ALTER TABLE game.cc30_slot_session
    DROP CONSTRAINT ck_cc30_slot_session_pool_level,
    ADD CONSTRAINT ck_cc30_slot_session_pool_level CHECK (pool_level BETWEEN 1 AND 13);

ALTER TABLE game.cc30_slot_carry
    DROP CONSTRAINT ck_cc30_slot_carry_bet_level,
    ADD CONSTRAINT ck_cc30_slot_carry_bet_level CHECK (bet_level BETWEEN 1 AND 13);
