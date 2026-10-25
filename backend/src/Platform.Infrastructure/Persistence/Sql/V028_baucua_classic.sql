-- Bau Cua Classic (gid 12): its lease row and its switch - inserted CLOSED (docs/THIET-KE-BAU-CUA.md section 12, owner
-- approved 2026-10-16). The number is set when it lands on main (the lead's): V027 is Xoc Dia Classic's.
--
-- A second version of the same family as Loc Thu (CLAUDE.md, a game's family and its versions): its rounds are rows of
-- game.baucua_round with game_id 12 - V021 made game numbers unique per game (game_id, gn) and allows one live round per
-- game -, its bets, totals and results are the family's tables, its escrow kind (23) and reference kind (7) are the
-- family's. One room, one round at a time (owner, 2026-10-16: one shared table): no table changes. The compaction and the
-- statistics (V024) already keep each game's newest round.

INSERT INTO game.lease (game_id) VALUES (12);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (12, false, now(), 'migration V028', 'Bau Cua Classic is brought in closed: it opens with game-switch 12 open');
