-- Plinko (608) for the admin panel, P8 (docs/cong/go88/HOP-DONG-PLINKO.md §14). V891: the lane's own number, EF stamp
-- 20261228090100.
--
-- Two things, both the operator's:
--   * an ordered POP. A spin's jackpot lives in the mini game, which only the lucky wheel's BONUS slice opens, which only a
--     full Spin Bonus bar earns. So an order to pop is an order of the balls as well: every ball in the middle bin, which is
--     what fills the bar. The CHECK here and PlinkoRules.Spin say the same thing from both ends - an order to pop whose balls
--     are elsewhere is refused by the database, and a lever that claims one is refused by the rules (CLAUDE.md rule 16).
--   * the bet level an order is for. There is one jackpot per level, so a pop must name the level whose pool pays; a plain
--     order of the bins may name one or fit any.
--   * the grants the admin host needs. V890 gave backoffice_app nothing: the panel reads the pools, the spins, the meters and
--     the tries, writes an order, cancels one, and turns the auto-lose dial. It never touches game.plinko_spin: a spin is the
--     runtime's, written in the one transaction that moves its money.
-- Money never moves here.

ALTER TABLE game.plinko_force ADD COLUMN pop boolean NOT NULL DEFAULT false;

-- The bet level the order is for; null fits any. A pop MUST name one: there is one jackpot per bet level
-- (game.plinko_pool), so an order to pop is an order of which pool pays.
ALTER TABLE game.plinko_force ADD COLUMN stake bigint;

-- Every ball of an ordered pop lands in the middle bin (step 0): the bar fills as the client watches it fill. "<@" asks that
-- every element of steps be 0, and is immutable, which a CHECK must be.
ALTER TABLE game.plinko_force
    ADD CONSTRAINT ck_plinko_force_pop CHECK (NOT pop OR steps <@ ARRAY[0::smallint]);
ALTER TABLE game.plinko_force
    ADD CONSTRAINT ck_plinko_force_stake CHECK (stake IS NULL OR stake > 0);
ALTER TABLE game.plinko_force
    ADD CONSTRAINT ck_plinko_force_pop_names_its_pool CHECK (NOT pop OR stake IS NOT NULL);

-- ---------------------------------------------------------------------------------------------------
-- The admin host (backoffice_app): reads of the game's state, and the two levers it may pull.
-- ---------------------------------------------------------------------------------------------------

GRANT SELECT ON game.plinko_pool, game.plinko_spin, game.plinko_meter, game.plinko_try, game.plinko_lever, game.plinko_force
    TO backoffice_app;
GRANT INSERT (game_id, player_id, steps, pop, stake, created_by) ON game.plinko_force TO backoffice_app;
-- Cancelling an order it wrote; applying one is the runtime's, in the spin's own transaction.
GRANT UPDATE (status) ON game.plinko_force TO backoffice_app;
GRANT INSERT (game_id, auto_lose_bp, changed_by) ON game.plinko_lever TO backoffice_app;
GRANT UPDATE (auto_lose_bp, changed_at, changed_by) ON game.plinko_lever TO backoffice_app;
