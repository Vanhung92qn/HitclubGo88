-- Aviator Classic (2506), the plain plane of the gen-B clients (Go88, Hitclub: no feathers, no jackpot yet; docs/cong/SO-LUAT-NHOM-A.md
-- §23, the lead approved the plan 2026-12-14): the canonical id the lead registered (docs/cong/README.md §5). V573: the lane's number
-- from the lead; its stamp (20261214001000, from the lead) sorts after every stamp main had when it was written (20261212221000, V576's).
--
-- On EVERY database, Sunwin's too: the migrations are one for all portals, and nothing here asks which portal it runs on (CLAUDE.md §9).
-- Every host runs its round driver; while the game is closed the driver only takes and renews its lease (the opening's INSERT asks the
-- switch in the same statement), so no round, bet, entry or jackpot row is ever written. No gateway tells it yet: the Sunwin wire is
-- Sun Phung's (506), and the gen-B wire of Aviator is not built.
--
-- As V200 (506), in its order: the game's lease row, then its switch CLOSED. Nothing else: the round escrow's kind (61) and the
-- round's reference kind (18) are the family's, its rounds' rows carry their game_id (no CHECK, FK or trigger of the round tables names a
-- game), no jackpot pool (its rules have no jackpot: the admin's ask is refused without a pool, V203), no bot settings (no crowd).
-- Live-safe: two new rows, no table altered, nothing a running round reads or holds is locked.

INSERT INTO game.lease (game_id) VALUES (2506);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (2506, false, now(), 'migration V573', 'Aviator Classic, for the gen-B portals, is brought in closed: it opens with game-switch 2506 open');
