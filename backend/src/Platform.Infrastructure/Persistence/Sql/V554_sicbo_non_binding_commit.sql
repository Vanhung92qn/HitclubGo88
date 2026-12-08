-- Sicbo (gid 407): the MD5 commitment goes NON-BINDING (owner 2026-12-08, docs/HOP-DONG-SICBO.md section 8, LAB). A legitimate
-- virtual-coin sandbox control (sign-up closed, the only real player is the owner, docs/TINH-NANG-CHO-PHEP.md).
--
-- Until now the MD5 shown before the bets was md5(<dice> || '|' || result_key): it BOUND the round to the dice drawn at the
-- open, so steering the result at the close (V300) left the published MD5 opening only because drawn_* kept the drawn dice.
-- From here the MD5 is md5(key_r || '|' || result_key) of TWO random strings that do not encode the dice at all
-- (Games.Sicbo.Commitment): key_r is the "result code" the player is shown with the result, result_key the secret half.
-- Steering the dice now leaves the MD5 untouched by construction - the lab's own goal. A round opened since this migration
-- draws a 12-character key_r and a 52-character key; a round opened before it keeps its dice-string key_r (backfilled below)
-- and 37-character key, so every published MD5 - old and new - still opens with the value the player copied.
--
-- Live-safe: a nullable column added and backfilled on a table the compaction keeps small, then set NOT NULL; three CHECKs
-- dropped and re-added; the transition trigger replaced; one grant. The ALTERs take game.sicbo_round ACCESS EXCLUSIVE for an
-- instant; the migrator gives way after LiveMigration.LockTimeout and tries again.

-- ---------------------------------------------------------------------------------------------------
-- key_r: the visible half of the commitment. Nullable first so the backfill can run, then NOT NULL.
-- ---------------------------------------------------------------------------------------------------
ALTER TABLE game.sicbo_round ADD COLUMN key_r text;

COMMENT ON COLUMN game.sicbo_round.key_r IS
    'The visible half of the commitment, md5(key_r || ''|'' || result_key): a random result code for a round opened since V554, the dice as "d1-d2-d3" for a round opened before it.';

-- Legacy rounds committed to md5(<the dice drawn at the open> || '|' || result_key): key_r is exactly that dice string, so
-- their MD5 still opens under the new CHECK. A steered legacy round committed to drawn_* (what it was opened with), as V300's
-- ck_sicbo_round_commitment read it.
--
-- The backfill touches every existing row, closed ones included. trg_sicbo_round_assert_transition (V014) is a BEFORE UPDATE
-- FOR EACH ROW assert with no WHEN clause, so it fires on this no-op status update and refuses it (a round never stays at its
-- own status: 1->1, 2->2, 3->3 are none of its allowed transitions). Turn that one trigger off for the backfill alone. Safe:
-- the ADD COLUMN above holds game.sicbo_round ACCESS EXCLUSIVE to COMMIT, so no other writer runs while it is off; it is turned
-- back on before any further statement; and on a rollback the whole migration - this included - reverts.
ALTER TABLE game.sicbo_round DISABLE TRIGGER trg_sicbo_round_assert_transition;

UPDATE game.sicbo_round
   SET key_r = coalesce(drawn_die1, die1)::text || '-' || coalesce(drawn_die2, die2)::text || '-' || coalesce(drawn_die3, die3)::text
 WHERE key_r IS NULL;

ALTER TABLE game.sicbo_round ENABLE TRIGGER trg_sicbo_round_assert_transition;

ALTER TABLE game.sicbo_round ALTER COLUMN key_r SET NOT NULL;

-- ---------------------------------------------------------------------------------------------------
-- The commitment is now of the two random strings - never of the dice.
-- ---------------------------------------------------------------------------------------------------
ALTER TABLE game.sicbo_round DROP CONSTRAINT ck_sicbo_round_commitment;
ALTER TABLE game.sicbo_round ADD CONSTRAINT ck_sicbo_round_commitment CHECK (md5 = md5(key_r || '|' || result_key));

-- result_key is exactly 37 characters for a round opened before V554, exactly 52 for one opened since; key_r is the
-- 5-character dice string of a legacy round, or 12 random characters. Both are made of the 85 the live game's keys use
-- (Games.Sicbo.Commitment.KeyAlphabet) - the separator "|" is not one of them. The character class is V014's, verbatim:
-- "]" first after "[", "-" last (POSIX, no early close); char_length pins the length (owner 2026-12-08).
ALTER TABLE game.sicbo_round DROP CONSTRAINT ck_sicbo_round_key;
ALTER TABLE game.sicbo_round ADD CONSTRAINT ck_sicbo_round_key CHECK (
    char_length(result_key) IN (37, 52)
    AND result_key ~ '^[]![#$%&()*+,0-9;<=>@A-Z^_a-z{}~-]+$');
ALTER TABLE game.sicbo_round ADD CONSTRAINT ck_sicbo_round_key_r CHECK (
    char_length(key_r) IN (5, 12)
    AND key_r ~ '^[]![#$%&()*+,0-9;<=>@A-Z^_a-z{}~-]+$');

-- ---------------------------------------------------------------------------------------------------
-- The transition trigger, V300's, with key_r added to the commitment it keeps: nothing a round was opened with - its
-- number, schedule, and now BOTH halves of the commitment - changes; the result and drawn_* change only at the close, only
-- by steering, exactly as V300 holds. key_r never changes, so steering can never reopen the committed MD5. Assert-only.
-- ---------------------------------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION game.sicbo_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status = 3)
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'sicbo round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF (NEW.game_id, NEW.gn, NEW.min_stake, NEW.opens_at, NEW.betting_at, NEW.closes_at, NEW.reveals_at, NEW.result_key, NEW.key_r, NEW.md5)
       IS DISTINCT FROM
       (OLD.game_id, OLD.gn, OLD.min_stake, OLD.opens_at, OLD.betting_at, OLD.closes_at, OLD.reveals_at, OLD.result_key, OLD.key_r, OLD.md5) THEN
        RAISE EXCEPTION 'sicbo round % keeps the number, schedule and commitment it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF (NEW.die1, NEW.die2, NEW.die3, NEW.bonus_gate, NEW.bonus_multiplier, NEW.settles_at, NEW.ends_at, NEW.steered,
        NEW.drawn_die1, NEW.drawn_die2, NEW.drawn_die3, NEW.drawn_bonus_gate, NEW.drawn_bonus_multiplier)
       IS DISTINCT FROM
       (OLD.die1, OLD.die2, OLD.die3, OLD.bonus_gate, OLD.bonus_multiplier, OLD.settles_at, OLD.ends_at, OLD.steered,
        OLD.drawn_die1, OLD.drawn_die2, OLD.drawn_die3, OLD.drawn_bonus_gate, OLD.drawn_bonus_multiplier)
       AND NOT (OLD.status = 1 AND NEW.status = 2 AND NOT OLD.steered AND NEW.steered
                AND (NEW.drawn_die1, NEW.drawn_die2, NEW.drawn_die3, NEW.drawn_bonus_gate, NEW.drawn_bonus_multiplier)
                    IS NOT DISTINCT FROM (OLD.die1, OLD.die2, OLD.die3, OLD.bonus_gate, OLD.bonus_multiplier)) THEN
        RAISE EXCEPTION 'sicbo round % keeps its result unless the close steers it', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'sicbo round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

-- A round is inserted open with its key_r, as with its result_key and md5; only a transition moves it, and the trigger keeps
-- key_r from ever changing.
GRANT INSERT (key_r) ON game.sicbo_round TO platform_app;
