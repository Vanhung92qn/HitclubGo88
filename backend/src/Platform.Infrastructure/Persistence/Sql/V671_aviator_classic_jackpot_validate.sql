-- V670's three rate CHECKs, added NOT VALID, validated (as V609 does V585's): a scan under SHARE UPDATE EXCLUSIVE, which lets the running
-- game read and write its rounds, bets and orders. Every row there is was written under the narrower CHECKs (100 to 10000), so none fails.

ALTER TABLE game.aviator_round VALIDATE CONSTRAINT ck_aviator_round_crash;
ALTER TABLE game.aviator_bet VALIDATE CONSTRAINT ck_aviator_bet_won;
ALTER TABLE game.aviator_crash_order VALIDATE CONSTRAINT ck_aviator_crash_order_rate;
