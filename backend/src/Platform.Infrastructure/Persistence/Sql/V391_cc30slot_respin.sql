-- The cc30 slot family's respin (docs/THIET-KE-SLOT-CC30-RESPIN.md §4 L1, approved 2026-11-18). V391: the respin lane's own number;
-- its stamp (20261120111000) follows V390's.
--
-- Bí Ngô (429), Frankenstein (433) and Momotaro (432) send rg (Games.Slots.Cc30.PlayCommand.Respin = 5) as a later step of a play
-- session, as fg is: a session may wait for it, and a step may be one. What a respin does is the version's; its money is a later
-- step's (V280): it may pay into the wallet and pop a pool, and never feeds a pool nor charges the wallet - ck_cc30_slot_step_paid_spin
-- holds that for every step but the paid spin, as it is. The cascade lane (Santa, rg the tumbles) takes this commit as it is.
--
-- What must hold whatever the code does:
--   * an open session waits for a later step: fo, fg, mg or rg (2 to 5), never a paid spin              (CHECK, widened)
--   * a step is the session's paid spin at version 1, a later step (2 to 5) after it                     (CHECK, widened)
--
-- Live: two CHECKs dropped and added, each validated over the rows it holds (2 to 4 and 1 to 4 already: the wider CHECKs hold them
-- all); no lock a running session holds past its transaction, which the migrator gives way to.

ALTER TABLE game.cc30_slot_session
    DROP CONSTRAINT ck_cc30_slot_session_next,
    ADD CONSTRAINT ck_cc30_slot_session_next CHECK ((status = 1) = (next_command IS NOT NULL) AND (next_command IS NULL OR next_command IN (2, 3, 4, 5)));

ALTER TABLE game.cc30_slot_step
    DROP CONSTRAINT ck_cc30_slot_step_command,
    ADD CONSTRAINT ck_cc30_slot_step_command CHECK (command BETWEEN 1 AND 5 AND (version = 1) = (command = 1));
