-- Live core lane, C3 (the owner's approval of 2026-11-12, after chan-void): an operator's void of a live round nothing else will end
-- (live-void, LiveBetStore.VoidByOperatorAsync). Its freeze names its own reason, 4 (LiveVoidReason.Operator); the transitions are the
-- five V356 asserts (1|2 → 5 → 4, the reason written by the freeze alone), unchanged.
--
-- Live: a CHECK replaced on a table the closed games keep empty.

ALTER TABLE game.live_bet_round
    DROP CONSTRAINT ck_live_bet_round_void_reason,
    ADD CONSTRAINT ck_live_bet_round_void_reason CHECK (
        (void_reason IS NOT NULL) = (status IN (4, 5)) AND (void_reason IS NULL OR void_reason IN (1, 2, 3, 4)));
