-- The slow half of V761 (docs/cong/go88/HOP-DONG-CAO-RUA.md §18.4, item 6), in a transaction of its own, the pattern of V059:
-- VALIDATE reads the rounds already there under SHARE UPDATE EXCLUSIVE — the game's reads and writes of game.card_round go on.
-- Every one of them took house_paid 0 from V761's default, so the check holds of each; a row that did not would stop the
-- migration here, before any service is recreated.

ALTER TABLE game.card_round VALIDATE CONSTRAINT ck_card_round_house_paid;
