-- Live core lane, the relay's step 2 (docs/THIET-KE-NGUON-LIVE-CHUNG.md §2.1, §6, §8, §9): every row of the four tables a relay hands to the
-- receiving servers says which transaction wrote it last — game.live_round, game.live_video_token, game.volta_match, game.volta_feed.
-- V550 (stamp 20261128100000). No money here: the round mirror, the video tickets and the Volta display rows; the money layer reads
-- them unchanged.
--
-- The relay's source reads "what changed since" by TRANSACTION, never by time or by a sequence (§2.1): a transaction that took a
-- smaller number (or an earlier now()) may commit later, and a high-water mark would skip it for good. So each write stamps the row
-- with its own transaction id (pg_current_xact_id(), xid8: never wraps), and the source hands out the rows whose writer was not yet
-- visible in the snapshot the receiver last read with (LiveRelaySource): one snapshot a read, the rows and the next cursor both.
--
-- The stamp is the BEFORE trigger's: it computes NEW.written_xid and does nothing else (CLAUDE.md §3.3: a BEFORE trigger computes or
-- checks NEW, with no side effect). Not each writer's own SET, asserted (§9): the migrator runs ALONE while the running worker goes on
-- (deploy/scripts/rollout.sh:5-8) — the worker of the code before, whose statements set no stamp — for as long as the migrations take,
-- V551's concurrent build waiting on the reconciliation's snapshot included; an assertion would refuse every update that worker makes,
-- results and locks included, until the new one is up. Stamped by the table, every writer is covered — today's feed, the code before
-- it, a future writer, a migration, an operator's psql. Deletes are not relayed (each server sweeps its own: V504, VoltaFeedCourse).
--
-- Live-safe: the columns are added WITHOUT a default (no table rewrite; the rows written before stay null — the relay's first read
-- of a receiver is a full one, which takes them by recency, not by writer), each statement under the migrator's lock timeout.
-- game.live_round's index is V551's, built CONCURRENTLY (the round mirror is written every second); game.volta_match is a few
-- thousand rows (a week of matches) and takes a plain one here.

ALTER TABLE game.live_round ADD COLUMN written_xid xid8;
ALTER TABLE game.live_video_token ADD COLUMN written_xid xid8;
ALTER TABLE game.volta_match ADD COLUMN written_xid xid8;
ALTER TABLE game.volta_feed ADD COLUMN written_xid xid8;

CREATE FUNCTION game.live_relay_stamp_written_xid() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    NEW.written_xid := pg_current_xact_id();
    RETURN NEW;
END
$$;

CREATE TRIGGER trg_live_round_written_xid
    BEFORE INSERT OR UPDATE ON game.live_round
    FOR EACH ROW EXECUTE FUNCTION game.live_relay_stamp_written_xid();

CREATE TRIGGER trg_live_video_token_written_xid
    BEFORE INSERT OR UPDATE ON game.live_video_token
    FOR EACH ROW EXECUTE FUNCTION game.live_relay_stamp_written_xid();

CREATE TRIGGER trg_volta_match_written_xid
    BEFORE INSERT OR UPDATE ON game.volta_match
    FOR EACH ROW EXECUTE FUNCTION game.live_relay_stamp_written_xid();

CREATE TRIGGER trg_volta_feed_written_xid
    BEFORE INSERT OR UPDATE ON game.volta_feed
    FOR EACH ROW EXECUTE FUNCTION game.live_relay_stamp_written_xid();

-- The relay's read of a game's matches by writer (LiveRelaySource): a week of matches, built plainly.
CREATE INDEX ix_volta_match_written_xid ON game.volta_match (written_xid) WHERE written_xid IS NOT NULL;

-- Privileges: unchanged (the tables' own grants cover their new column; the function runs as the writer, and reads nothing).
