-- Plinko (608): an order names bins the board HAS (docs/cong/go88/HOP-DONG-PLINKO.md §14). V892, EF stamp 20261228090200.
--
-- game.plinko_force.steps is a distance from the middle bin, 0 to 7 (V890, Games.Plinko.Board.Steps). V890 bounded how MANY
-- steps an order may hold, not what each may be; PlinkoRules.Lay throws on anything else, which would throw inside the
-- player's own spin - its money transaction - rather than when the order was written. The admin endpoint refuses such an
-- order, and so does this: the two ends say the same thing, as ck_plinko_force_pop does for a pop (CLAUDE.md rule 16).
-- Money never moves here.

ALTER TABLE game.plinko_force
    ADD CONSTRAINT ck_plinko_force_bins CHECK (steps <@ ARRAY[0, 1, 2, 3, 4, 5, 6, 7]::smallint[]);
