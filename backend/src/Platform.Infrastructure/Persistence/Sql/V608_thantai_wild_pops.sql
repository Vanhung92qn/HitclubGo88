-- Than Tai WildPops (2204): Than Tai as the Hitclub and Go88 clients play it (docs/cong/SO-LUAT-NHOM-A.md section 22). The Wild stands for the
-- Jackpot too, and five Wilds pay 8,000 line stakes or take the jackpot when it pays more. The lead approved the plan on 2026-12-15 and gave
-- the number and the stamp: V608, 20261215109000, from the range 20261215109000-109959. 2204 is the canonical id the lead registered
-- (docs/cong/README.md section 5). The gen-B clients send 204 for it once a wire maps it; until then no wire serves it. The Sunwin wire has
-- no 2204 and never tells it: the lobby is told only the jackpots of games its wire serves.
--
-- On EVERY database, Sunwin's too: the migrations are one for all portals, and nothing here asks which portal it runs on (CLAUDE.md
-- section 9). Where no wire serves it, the game stays closed and is never shown to a player.
--
-- The family's tables carry it as they are (V170, V220): its spins in game.slot_spin (fifteen symbols, up to 25 lines, within the CHECKs
-- there), its free spins in game.slot_free_spin, its X2 in game.slot_gamble, its levers in game.slot_lever and game.slot_force. No CHECK
-- of the slot or jackpot tables lists games, so nothing needs opening there. Here: its jackpots, and its switch CLOSED.
--
-- Money never moves here. A pool's ledger account is made by the first spin of its game, in that spin's transaction (SlotSpinStore), so a
-- database that never opens 2204 holds no account for it. No row in game.slot_bots or game.slot_virtual_board either (no row: off): a
-- portal that opens the game turns them on when it opens it.
--
-- Live-safe: new rows only, no table altered, nothing a running spin reads or holds is locked.

-- ---------------------------------------------------------------------------------------------------
-- Its jackpots: Sunwin's Than Tai mould (V220) at the client's three stakes (thantai_bangthuong_1.png). A seed of 5,000 line stakes and 1%
-- of what is bet, no ceiling. One pool per stake, as every slot of the family. Section 22's return (93.582%) is reckoned on this mould.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.slot_pool (game_id, stake, seed, contribution_bp)
SELECT 2204, stake.value, 5000 * stake.value, 100
  FROM (VALUES (100::bigint), (1000::bigint), (10000::bigint)) AS stake(value);

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED: a portal that serves it opens it (game-switch 2204 open). No lease: nothing drives a spin.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (2204, false, now(), 'migration V608',
        'Than Tai WildPops, for the gen-B portals, is brought in closed: it opens with game-switch 2204 open');
