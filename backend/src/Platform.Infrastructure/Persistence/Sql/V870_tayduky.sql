-- Tay Du Ky (606): the slot the Hitclub and Go88 clients call 218 (bundle subgames/slottayduky, scene SlotTayDuKy; the wire contract is
-- docs/cong/go88/HOP-DONG-SLOT-LON.md section 4). It is NOT Sunwin's Avenger, whose gid is also 218: same frame, but its Free symbol pays a
-- line, its free spins are 5/6/7 and its line 1 is the middle row. So it runs under a canonical id of its own, 606, which the lead gave with
-- the number and the stamp on 2026-12-27: V870, 20261228070000, from the range 20261228070000-20261228079999.
--
-- On EVERY database, Sunwin's too: the migrations are one for all portals, and nothing here asks which portal it runs on (CLAUDE.md
-- section 9). Where no wire serves it, the game stays closed and is never shown to a player.
--
-- The family's tables carry it as they are (V170, V220): its spins in game.slot_spin (fifteen symbols, twenty lines, within the CHECKs
-- there), its free spins in game.slot_free_spin, its levers in game.slot_lever and game.slot_force. It has no X2 (its scene holds no such
-- component), so nothing goes into game.slot_gamble. No CHECK of the slot or jackpot tables lists games, so nothing needs opening there.
-- Here: its jackpots, and its switch CLOSED.
--
-- Money never moves here. A pool's ledger account is made by the first spin of its game, in that spin's transaction (SlotSpinStore), so a
-- database that never opens 606 holds no account for it. No row in game.slot_bots or game.slot_virtual_board either (no row: off): the slot
-- shows no other players, and a portal that opens the game turns the jackpot bots on when it opens it.
--
-- Live-safe: new rows only, no table altered, nothing a running spin reads or holds is locked.

-- ---------------------------------------------------------------------------------------------------
-- Its jackpots, at the client's three stakes (betTexts, AVGController.ts:92). A seed of 10,000 line stakes and 1% of what is bet, no
-- ceiling: the seeds are the three numbers the lobby tile itself prints for the game (jackPotDefault 1,000,000 / 10,000,000 / 100,000,000
-- at the line stake 100). One pool per stake, as every slot of the family. The approved return (94.567%, TayDuKyRtpTests) is reckoned on
-- this mould, the pool's share counted in.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.slot_pool (game_id, stake, seed, contribution_bp)
SELECT 606, stake.value, 10000 * stake.value, 100
  FROM (VALUES (100::bigint), (1000::bigint), (10000::bigint)) AS stake(value);

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED: a portal that serves it opens it (game-switch 606 open). No lease: nothing drives a spin.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (606, false, now(), 'migration V870',
        'Tay Du Ky, for the gen-B portals, is brought in closed: it opens with game-switch 606 open');
