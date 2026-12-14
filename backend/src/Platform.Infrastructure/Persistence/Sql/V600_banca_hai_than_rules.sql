-- Hải Thần's (2400) own numbers (step B3 of the lane's plan, approved by the portal lead 14/12; docs/THIET-KE-BAN-CA.md §2.7): its seven
-- bullet levels and its dragon jackpot's seed, which V590 copied from Thiềm Thừ's (400) rows. V600's stamp (20261215080000) is the
-- lane's block from the portal lead; it deploys after V590 and V591. On EVERY database, Sunwin's too (CLAUDE.md §9); 2400's switch stays
-- CLOSED.
--
-- What it does:
--   * Refuses to run if a 2400 desk exists (none can: the switch is closed since V590): a desk's room is read once, at its opening.
--   * Rooms 1 and 3 of 2400 take seven levels, written here as values, never derived from 400's rows (the client has seven gun images,
--     gun1..gun7; docs/cong/go88/HOP-DONG-BAN-CA.md §3.1): room 1 {100 … 10 000}, room 3 {1 000 … 100 000} — Sunwin's first seven.
--   * ck_banca_room_levels: at most 7 levels for 2400 and 10 for any other version, by the database (V340's ck_banca_room_bets keeps
--     1..10 for every row). The same count in every room of a version is a rule between rows, which a CHECK cannot hold: the code's
--     Rooms.Validate and a test on the migrated database hold it; no runtime command writes bets (the admin sets the return only).
--   * Room 3's jackpot seed 5 000 000 (the lead's B-7: its top bullet is 100 000, a tenth of 400's), its share 1% as before — only if its
--     jackpot account (kind 40, owner 2 400 000 000 003) holds no entry: a seed is posted once under the key banca:seed:2400:3 with the
--     seed's amount, and the same key with another amount is refused, loudly. An entry there ⇒ this RAISEs and nothing changes.
--
-- Live-safe: two rows of game.banca_room and one of game.banca_jackpot updated, one CHECK added on a table of five rows; each lock asked
-- under the migrator's lock timeout (LiveMigration), held by a host the migration gives way (55P03) and is tried again whole.

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM game.banca_desk WHERE game_id = 2400) THEN
        RAISE EXCEPTION 'V600: a desk of Ban Ca 2400 exists; its seven levels and its seed come before any desk of it'
            USING ERRCODE = 'P0001';
    END IF;

    IF EXISTS (SELECT 1 FROM ledger.account WHERE kind = 40 AND owner_id = 2400000000003 AND entry_seq > 0) THEN
        RAISE EXCEPTION 'V600: the dragon jackpot of Ban Ca 2400 (owner 2400000000003) holds entries; its seed may not change under them'
            USING ERRCODE = 'P0001';
    END IF;
END
$$;

UPDATE game.banca_room SET bets = '{100,200,500,1000,2000,5000,10000}', updated_at = now() WHERE game_id = 2400 AND room_kind = 1;
UPDATE game.banca_room SET bets = '{1000,2000,5000,10000,20000,50000,100000}', updated_at = now() WHERE game_id = 2400 AND room_kind = 3;
UPDATE game.banca_jackpot SET seed = 5000000 WHERE game_id = 2400 AND room_kind = 3;

DO $$
BEGIN
    IF (SELECT count(*) FROM game.banca_room WHERE game_id = 2400 AND cardinality(bets) = 7) <> 2
       OR (SELECT count(*) FROM game.banca_jackpot WHERE game_id = 2400 AND room_kind = 3 AND seed = 5000000) <> 1 THEN
        RAISE EXCEPTION 'V600: Ban Ca 2400 lacks its rooms 1 and 3 or its room 3 jackpot (V590)' USING ERRCODE = 'P0001';
    END IF;
END
$$;

ALTER TABLE game.banca_room ADD CONSTRAINT ck_banca_room_levels
    CHECK (cardinality(bets) <= CASE game_id WHEN 2400 THEN 7 ELSE 10 END);
