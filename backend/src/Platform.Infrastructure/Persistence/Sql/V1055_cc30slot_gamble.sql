-- The cc30 slot family's gamble (docs/cong/go88/THIET-KE-SLOT-BI-MAT-CLEOPATRA.md §5, approved by the lead 2026-12-27).
-- V1055: chat 46's own number; it applies by its stamp (20261229060000).
--
-- Bí Mật Cleopatra (630) sends gg (Games.Slots.Cc30.PlayCommand.GambleSpin = 6) as a session of its OWN: one step, version 1,
-- opened and finished in the same transaction, staking exactly what the player's last session paid and paying twice it or
-- nothing. Nothing is ever left waiting, so the wallet always holds what the player holds. That makes a version-1 step either
-- the paid spin or a gamble round, and the gamble round is the one version-1 step that feeds no pool.
--
-- What must hold whatever the code does:
--   * a step is its session's paid spin or its gamble round at version 1, a later step (2 to 5) after it  (CHECK, widened)
--   * only the PAID SPIN feeds the pools: a gamble round never does                                      (CHECK, tightened)
--   * a gamble round never pops a pool, and the house never tops one up on it                            (CHECK, new)
--   * an open session still waits only for fo, fg, mg or rg: a gamble round never waits, so
--     ck_cc30_slot_session_next is left as it is                                                         (unchanged)
--
-- Live: three CHECKs, each validated over the rows it holds — every command so far is 1 to 5, and every version-1 step so far
-- IS the paid spin, so the widened one and the tightened one both hold them all. No lock a running session holds past its own
-- transaction, which the migrator gives way to.

ALTER TABLE game.cc30_slot_step
    DROP CONSTRAINT ck_cc30_slot_step_command,
    ADD CONSTRAINT ck_cc30_slot_step_command CHECK (command BETWEEN 1 AND 6 AND (version = 1) = (command IN (1, 6))),
    DROP CONSTRAINT ck_cc30_slot_step_paid_spin,
    ADD CONSTRAINT ck_cc30_slot_step_paid_spin CHECK (command = 1 OR contribution = 0),
    ADD CONSTRAINT ck_cc30_slot_step_gamble CHECK (command <> 6 OR (jackpot_tier IS NULL AND boost = 0 AND top_up = 0));
