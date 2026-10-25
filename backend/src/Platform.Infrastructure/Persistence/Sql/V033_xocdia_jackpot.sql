-- Xóc Đĩa Tứ Linh's jackpot (gid 14, the Hoàng Kim Long room only) on the shared jackpot core (V031, docs/THIET-KE-HU.md model
-- A — LAB ONLY; merged into main under the lead's guards, 2026-10-22): its pool, with the owner's numbers of 2026-10-18 — a
-- seed of 50,000,000, no cap, and half of a round's rake added to it. Xóc Đĩa's rake is its 1% edge (the paytable's), so a
-- round adds 50 ten-thousandths of all the money on the table: its wallets' and its virtual table's — and the database's
-- guard of its pops (below).
--
-- The bowl's coins are drawn at the open and paid as always, and no trigger of game.xocdia_round changes — the jackpot's slot
-- machine is no part of the round's row (the game hosts show four of the popped gate's face). A new row and a trigger on the
-- jackpot's own table: no lock on anything the running game holds.
INSERT INTO game.jackpot_pool (game_id, amount, seed, contribution_bps, cap, updated_at) VALUES
    (14, 50000000, 50000000, 50, NULL, now());

-- The database's own guard of a pop (the lead's guard 2, 2026-10-22): the bowl is never forced — V023's GAM02 refuses any
-- change of a round's coins, key or MD5 — and only the slot machine is, recorded as the pop's results. So a pop of game 14
-- is laid only on Hoàng Kim Long's (room 0) closed round no wallet bet in — no game.xocdia_round_player row — and only as
-- the rule's pattern: four of the popped gate's face (4 Đỏ 2, 3 Đỏ 5, Chẵn 6, 3 Trắng 3, 4 Trắng 4, Lẻ 1). With V023's
-- GAM03 (no bet, gate or position written once a round has left open), "popped ⇒ no wallet ever in that round" is a fact
-- of the database. Assert-only: it decides nothing, it refuses; another game's pops pass by (the trigger's WHEN).
CREATE FUNCTION game.xocdia_jackpot_assert_pop() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT EXISTS (SELECT 1
                     FROM game.xocdia_round AS r
                    WHERE r.id = NEW.round_id AND r.game_id = NEW.game_id AND r.room = 0 AND r.status = 2)
       OR EXISTS (SELECT 1 FROM game.xocdia_round_player AS p WHERE p.round_id = NEW.round_id)
       OR NEW.gate NOT BETWEEN 0 AND 5
       OR NEW.results IS DISTINCT FROM array_fill(('{2,5,6,3,4,1}'::smallint[])[NEW.gate + 1], ARRAY[4]) THEN
        RAISE EXCEPTION 'xocdia jackpot pop % pops only Hoang Kim Long''s closed round no wallet bet in, as four of its gate''s face', NEW.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_xocdia_jackpot_assert_pop
    BEFORE INSERT OR UPDATE OF status ON game.jackpot_pop
    FOR EACH ROW
    WHEN (NEW.game_id = 14 AND NEW.status = 2)
    EXECUTE FUNCTION game.xocdia_jackpot_assert_pop();
