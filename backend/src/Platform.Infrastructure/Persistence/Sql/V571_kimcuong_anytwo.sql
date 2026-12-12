-- Kim Cuong AnyTwo (2202), the Hitclub and Go88 version of Kim Cuong (docs/cong/go88/THIET-KE-SOCKET-MINI.md §4, step 1; the owner
-- approved the plan 2026-12-13): the canonical id the lead registered (docs/cong/README.md §5). The gen-B clients send 202 for it, and
-- their wire maps 202 to 2202 both ways; the Sunwin wire has no 2202 and never tells it (SlotBoardState: the lobby is told only the
-- jackpots of games its wire serves). V571: the lane's own number; its stamp (20261212201000, the lane's range 20261212200000-215900
-- from the lead) sorts after every stamp production had applied when it was written (20261212200000, V570's).
--
-- On EVERY database, Sunwin's too: the migrations are one for all portals, and nothing here asks which portal it runs on
-- (CLAUDE.md §9). Where no gen-B wire serves it, the game stays closed and is never shown to a player.
--
-- The family's tables carry it as they are (V170): its spins in game.slot_spin (nine symbols, up to twenty lines: within the
-- CHECKs there), its levers in game.slot_lever and game.slot_force. No CHECK of the slot or jackpot tables lists games: nothing to
-- open. Here: its jackpots and its switch CLOSED. Money never moves here: a pool's ledger account is made by the first spin of its
-- game, in that spin's transaction (SlotSpinStore), so a database that never opens 2202 holds no account for it. No row in
-- game.slot_bots or game.slot_virtual_board either (no row: off): a portal that opens the game turns them on when it opens it.
-- Live-safe: new rows only, no table altered, nothing a running spin reads or holds is locked.

-- ---------------------------------------------------------------------------------------------------
-- Its jackpots: Sunwin's Kim Cuong mould (V170, Q2 approved 2026-11-01) at the client's three stakes (KimCuongController.ts:53) -
-- a seed of 5,000 stakes and 1% of what is bet, no ceiling. One pool per stake, as every slot of the family.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.slot_pool (game_id, stake, seed, contribution_bp)
SELECT 2202, stake.value, 5000 * stake.value, 100
  FROM (VALUES (100::bigint), (1000::bigint), (10000::bigint)) AS stake(value);

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED: a portal that serves it opens it (game-switch 2202 open). No lease: nothing drives a spin.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (2202, false, now(), 'migration V571',
        'Kim Cuong AnyTwo, for the gen-B portals, is brought in closed: it opens with game-switch 2202 open');
