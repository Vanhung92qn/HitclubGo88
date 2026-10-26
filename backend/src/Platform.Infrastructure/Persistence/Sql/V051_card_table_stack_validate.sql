-- The slow half of V050 (docs/THIET-KE-VI-BAN.md; review rs-vb1, M1 and L10), in a transaction of its own: VALIDATE reads
-- the rows already there under SHARE UPDATE EXCLUSIVE — the game's reads and writes of the round tables go on — and the
-- index builds under SHARE on game.card_seat: a seat taken or ended waits for it (one pass over the table's rows).
--
-- The index serves what the table stack asks of a player's sittings: the LAST one (the cash-out of stacks nobody uses, the
-- slot's sweep) and whether one came after a given one (the cash-out of an ended sitting) — without it, a scan back over
-- every sitting of everybody.

ALTER TABLE game.card_round VALIDATE CONSTRAINT ck_card_round_money_model;
ALTER TABLE game.card_round_seat VALIDATE CONSTRAINT ck_card_round_seat_chips_after;
ALTER TABLE game.card_hold_answer VALIDATE CONSTRAINT ck_card_hold_answer_intent;

CREATE INDEX ix_card_seat_player_sittings ON game.card_seat (player_id, id DESC);
