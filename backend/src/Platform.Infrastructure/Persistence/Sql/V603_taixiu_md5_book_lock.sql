-- Tài Xỉu MD5 (2100), step M5 (the portal lead's plan approval, 2026-12-15: Q1 (A), Q2 yes): a round's commitment row is written
-- by its bet batches while the round is open, and by nothing after; what it commits to never changes. On EVERY database, Sunwin's
-- too (CLAUDE.md §9).
--
-- V581 gave the runtime role UPDATE (return_tai, return_xiu, reserve) on game.taixiu_md5_round and no other column: its book was
-- writable at every status of its round, and the owner — whom column grants do not bind — could rewrite the dice, the key and the
-- md5. The only statement that writes the row is the bet batch's (TaiXiuMd5RoundStore.PostBetBatchAsync, "UPDATE
-- game.taixiu_md5_round SET return_tai = $2, return_xiu = $3, reserve = $4 …"), in the transaction that has read its round FOR
-- SHARE and found it open; the close, the settlement, the freeze and the void read the book and never write it. This file makes
-- that structure, for every role, the owner included:
--   * the row is updated only while its round is open (status 1): closed (2), settled (3), voided (4) and voiding (5) are
--     refused, GAM03                                                                              (statement trigger)
--   * the round, game, session, dice, key, md5 and caps of a row never change, GAM04                      (row trigger)
--
-- Assert-only (CLAUDE.md §8): the triggers decide nothing and write nothing. The statement trigger is V009's own function,
-- game.assert_written_while_round_open(): it finds each round through the transition table's round_id, reads it FOR SHARE — the
-- lock a bet batch already holds on it — and names this table in its error (TG_TABLE_NAME). So an update that slips in beside a
-- close waits for it and is then refused, and a close waits for an update in flight: the book cannot be written after the round
-- stopped taking bets. One lookup per statement. The row trigger looks nothing up: BEFORE, without any effect of its own (CLAUDE.md
-- §3.3), it only compares the old row with the new one.
-- Not covered: INSERT (the row is written with its round, in the transaction that opens it) and DELETE (P7b's compaction, the
-- only role that has it). Tests rewrite the book on purpose as the owner with SET LOCAL session_replication_role = replica, which
-- only a superuser can set: what a bug upstream would leave, for the settlement's brake.
--
-- Locks: CREATE TRIGGER takes game.taixiu_md5_round's SHARE ROW EXCLUSIVE until this migration commits (a bet batch's write of
-- the book waits for its short rest; 2100's switch is closed on every portal when this is deployed), asked under the migrator's
-- lock timeout. No row is read or written. Safe to run twice (LiveMigration repeats a migration that gave way; this one, in a
-- transaction, is rolled back whole first): CREATE OR REPLACE for the function and both triggers.

CREATE OR REPLACE FUNCTION game.taixiu_md5_round_assert_change() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.round_id, NEW.game_id, NEW.sid, NEW.die1, NEW.die2, NEW.die3, NEW.key, NEW.md5, NEW.bet_cap, NEW.round_cap)
       IS DISTINCT FROM (OLD.round_id, OLD.game_id, OLD.sid, OLD.die1, OLD.die2, OLD.die3, OLD.key, OLD.md5, OLD.bet_cap, OLD.round_cap) THEN
        RAISE EXCEPTION 'commitment of round % keeps its round, game, session, dice, key, md5 and caps: only its book changes',
                        OLD.round_id
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE OR REPLACE TRIGGER trg_taixiu_md5_round_assert_change
    BEFORE UPDATE ON game.taixiu_md5_round
    FOR EACH ROW EXECUTE FUNCTION game.taixiu_md5_round_assert_change();

CREATE OR REPLACE TRIGGER trg_taixiu_md5_round_assert_update_open
    AFTER UPDATE ON game.taixiu_md5_round
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.assert_written_while_round_open();
