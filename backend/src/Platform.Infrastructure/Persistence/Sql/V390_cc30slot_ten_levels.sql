-- The cc30 slot family's tenth bet level (docs/THIET-KE-SLOT-CC30-RESPIN.md §4 L2, approved 2026-11-18). V390: the respin lane's
-- own number (V390-V399); its stamp sorts after main's newest when written (20261120101000, LiveC5JackpotTwoTier) and is stamped
-- again at the hand-over if main has moved on.
--
-- Bí Ngô (429), Frankenstein (433) and Momotaro (432) offer ten bet levels; so does Lân Sinh (330, the ways lane, which takes this
-- commit as it is). The client keys a level by the first character of its mb entry (Director.ts:404-416): "1" to "9", then "a"
-- (Games.Slots.Cc30.BetLadder.KeyOf). The database keeps the level as a number, 1 to 10; nothing here writes a key.
--
-- What must hold whatever the code does:
--   * a pool, a session and a carry are of bet level 1 to 10                                          (three CHECKs, widened)
--
-- Live: three CHECKs dropped and added, each validated over the rows it holds (1 to 9 already: the wider CHECK holds them all); no
-- lock a running session holds past its transaction, which the migrator gives way to.

ALTER TABLE game.cc30_slot_pool
    DROP CONSTRAINT ck_cc30_slot_pool_bet_level,
    ADD CONSTRAINT ck_cc30_slot_pool_bet_level CHECK (bet_level BETWEEN 1 AND 10);

ALTER TABLE game.cc30_slot_session
    DROP CONSTRAINT ck_cc30_slot_session_levels,
    ADD CONSTRAINT ck_cc30_slot_session_levels CHECK (bet_level BETWEEN 1 AND 10 AND extra_level BETWEEN 0 AND 9);

ALTER TABLE game.cc30_slot_carry
    DROP CONSTRAINT ck_cc30_slot_carry_bet_level,
    ADD CONSTRAINT ck_cc30_slot_carry_bet_level CHECK (bet_level BETWEEN 1 AND 10);
