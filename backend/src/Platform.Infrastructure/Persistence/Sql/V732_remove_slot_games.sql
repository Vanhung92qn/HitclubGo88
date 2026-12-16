-- Sixteen slot games leave this line (docs/KE-HOACH-DON-SUNWIN.md step 2, package 2C; the lead's V732, EF 20261221030000): no client
-- of Hitclub or Go88 plays them and no host serves them.
--   * the cc30 slots: Na Tra (421), Ông Đồ (418), Tây Du (412), Tứ Thần Thú (411), Lân Sinh (330), Frankenstein (433), Santa (431),
--     Momotaro (432), Bí Ngô (429), Lộc Mã Như Ý (333);
--   * Sunwin's Simms slots: Kim Cương Classic (202), Thần Tài Classic (204), Thủy Cung (205), Hải Tặc (217), Avenger (218),
--     Dragon Ball (219).
-- Kim Cương AnyTwo (2202), Thần Tài WildPops (2204) and Mini Poker (199) stay, with their switches.
--
-- What a game needs to be played goes with it:
--   * its switch, and the rows that point at the switch: a maintenance window scheduled for it, its crowd settings. Every other table
--     whose key points at game.game_switch (card_game, crowd_pool, the levers and bots of Poker AOF, Chắn and Cờ Úp, Tài Xỉu MD5's) is
--     keyed by games of its own: a row of one of these sixteen there stops the migration on its foreign key, nothing changed;
--   * its lease row: a lease with no switch is a GameHasItsSwitch violation, and a host of the code before this one that loses the
--     row gives the lease up.
-- A spin of these games is refused from here on by the spins' own trigger (V170, V280: the game's switch must be open).
-- What stays until step 4 drops it: the games' tables of spins, sessions, gambles and admin rows, their pools and settings, their
-- ledger accounts and reference kinds. An unfinished cc30 session or a free spin left holds no coin of the ledger: they stay as rows.
--
-- Refused, nothing changed, while an X2 gamble of Thần Tài Classic (204) or Hải Tặc (217) still plays: its credit is in its escrow.
-- The X2 sweep of every host pays it into the wallet after two minutes without a pick (SlotGambleSweeper); then this goes.

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM game.slot_gamble
                WHERE status = 2
                  AND game_id IN (202, 204, 205, 217, 218, 219, 330, 333, 411, 412, 418, 421, 429, 431, 432, 433)) THEN
        RAISE EXCEPTION 'an X2 gamble of a slot game V732 takes away still plays: its credit is in its escrow until the sweep pays it';
    END IF;
END
$$;

DELETE FROM game.maintenance_window WHERE game_id IN (202, 204, 205, 217, 218, 219, 330, 333, 411, 412, 418, 421, 429, 431, 432, 433);

DELETE FROM game.crowd_settings WHERE game_id IN (202, 204, 205, 217, 218, 219, 330, 333, 411, 412, 418, 421, 429, 431, 432, 433);

DELETE FROM game.lease WHERE game_id IN (202, 204, 205, 217, 218, 219, 330, 333, 411, 412, 418, 421, 429, 431, 432, 433);

DELETE FROM game.game_switch WHERE game_id IN (202, 204, 205, 217, 218, 219, 330, 333, 411, 412, 418, 421, 429, 431, 432, 433);
