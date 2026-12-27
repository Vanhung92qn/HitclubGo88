-- Rong Ho Ktek, canonical id 2507 (2000 + 507, docs/cong/README.md section 5): the generation-B clients' Rong Ho, bundle
-- ktek_rng_3919, scene R3919 on the cc30 socket of Hitclub and Go88 (docs/cong/go88/HOP-DONG-RONG-HO-3919.md; ticket 50 of
-- dot 4, the lead 2026-12-27; range V1075-V1079, EF 20261229100000).
--
-- The family's SECOND house version beside the Dual bundle (507), and it brings no table, no account kind and no ledger
-- reference of its own: the rounds, bets, per-gate totals and per-player results are the family's (V100), every row of them
-- is already keyed by game_id, and the escrow kind rong_ho_round_escrow = 25 is the family's. So the four places that count a
-- game's rounds already read Rong Ho by its game_id and need nothing added: LedgerReconciler.GameSwitches.ClosedSwitchSql,
-- GameSwitches.StatusSql's game.rongho_round arm, RoundReconciliationTests' list of tables and the account kinds of
-- CardTableSchemaTests.
--
-- What the two versions do NOT share, and what this file therefore changes in the family's round table:
--
--   * NINETEEN gates, not seven (GameDefine3919.js:18-38 MAP_GATE_ID), in their own order. The gate CHECKs widen to 1..19.
--     They are an OUTER bound only: a gate id means a different gate in each version, and game.rongho_round_gate and
--     game.rongho_bet carry no game_id to tell which, so WHICH ids a version has is asserted in C# by its
--     Games.RongHo.IRongHoBoard - the one place a version's gate table lives - and covered by Games.RongHo.Tests.
--   * NO jackpot and no slot gems. gem1..gem5 become nullable, all five together or none, and a round of 507 must still
--     have them.
--   * An MD5 commitment the Dual version has no trace of: result_key, key_index, md5 and steered, all nullable because 507
--     has none, and a round of 2507 must have them. 🔴 The splice is the bundle's own: MD53919.js:188 splits the key AT
--     key_index - substr(result_key, 1, key_index) || keyR || substr(result_key, key_index + 1) - where Baccarat Kim Tai
--     (V150) splits one character later and Sicbo (V014, V554) hashes keyR || '|' || key. keyR is the two card numbers of
--     the bundle's OWN wire, suit-major with hearts first (Config3919.js MAP_SKIN_CARD), which is
--     (3 - card % 4) * 13 + card / 4 over the family's card kinds - not the stored number.
--   * NON-BINDING, as Baccarat Kim Tai is and unlike Sicbo: the close may lay another coup (auto-lose, the admin's set
--     result), and then steered is set and the MD5 shown before the bets no longer opens with the cards. Accepted:
--     docs/THIET-KE-ADMIN-CAN-THIEP.md section 2.1. Only a closed or settled round can be steered.
--
-- The commitment, like Baccarat's, is checked by the DATABASE for every round that was not steered: a store that wrote the
-- wrong splice, the wrong card numbers or somebody else's hash is refused, not discovered by a player.
--
-- Live-safe: the Dual version left this line with V734 (cleanup 2E) - its switch and lease rows were deleted, and V734 itself
-- refuses to run while a 507 round is open, closed or voiding - and it never had a host here, so game.rongho_round holds no
-- row in production. Every CHECK here is still added NOT VALID and validated after, so a database that does hold rows takes
-- only a SHARE UPDATE EXCLUSIVE lock for the scan, and every widening CHECK is implied by the one it replaces. The new
-- columns are nullable or have a constant default: metadata only, no rewrite.

-- ---------------------------------------------------------------------------------------------------
-- Nineteen gates: the outer bound of a gate id.
-- ---------------------------------------------------------------------------------------------------

ALTER TABLE game.rongho_round_gate DROP CONSTRAINT ck_rongho_round_gate_gate;
ALTER TABLE game.rongho_round_gate
    ADD CONSTRAINT ck_rongho_round_gate_gate CHECK (gate BETWEEN 1 AND 19) NOT VALID;
ALTER TABLE game.rongho_round_gate VALIDATE CONSTRAINT ck_rongho_round_gate_gate;

ALTER TABLE game.rongho_bet DROP CONSTRAINT ck_rongho_bet_gate;
ALTER TABLE game.rongho_bet
    ADD CONSTRAINT ck_rongho_bet_gate CHECK (gate BETWEEN 1 AND 19) NOT VALID;
ALTER TABLE game.rongho_bet VALIDATE CONSTRAINT ck_rongho_bet_gate;

-- ---------------------------------------------------------------------------------------------------
-- A version without a jackpot: the five gems are the Dual version's.
-- ---------------------------------------------------------------------------------------------------

ALTER TABLE game.rongho_round
    ALTER COLUMN gem1 DROP NOT NULL,
    ALTER COLUMN gem2 DROP NOT NULL,
    ALTER COLUMN gem3 DROP NOT NULL,
    ALTER COLUMN gem4 DROP NOT NULL,
    ALTER COLUMN gem5 DROP NOT NULL;

ALTER TABLE game.rongho_round DROP CONSTRAINT ck_rongho_round_gems;
ALTER TABLE game.rongho_round
    ADD CONSTRAINT ck_rongho_round_gems CHECK (
        (gem1 IS NULL AND gem2 IS NULL AND gem3 IS NULL AND gem4 IS NULL AND gem5 IS NULL)
        OR (gem1 BETWEEN 1 AND 5 AND gem2 BETWEEN 1 AND 5 AND gem3 BETWEEN 1 AND 5
            AND gem4 BETWEEN 1 AND 5 AND gem5 BETWEEN 1 AND 5)) NOT VALID;
ALTER TABLE game.rongho_round VALIDATE CONSTRAINT ck_rongho_round_gems;

-- The Dual version's slot shows five gems with every result: a round of 507 without them is a bug, not a version.
ALTER TABLE game.rongho_round
    ADD CONSTRAINT ck_rongho_round_gems_dual CHECK (game_id <> 507 OR gem1 IS NOT NULL) NOT VALID;
ALTER TABLE game.rongho_round VALIDATE CONSTRAINT ck_rongho_round_gems_dual;

-- ---------------------------------------------------------------------------------------------------
-- The Ktek bundle's commitment.
-- ---------------------------------------------------------------------------------------------------

ALTER TABLE game.rongho_round
    -- The secret half: on the wire only with the result.
    ADD COLUMN result_key text,
    -- The client's keyI: the result goes INTO the key before its character at this index (0-based).
    ADD COLUMN key_index  smallint,
    -- What the client is shown before the bets.
    ADD COLUMN md5        text,
    -- The close laid another coup than the one drawn at the open (auto-lose, the admin's set result): the MD5 shown before
    -- the bets is the drawn coup's and no longer opens with this one.
    ADD COLUMN steered    boolean NOT NULL DEFAULT false;

COMMENT ON COLUMN game.rongho_round.result_key IS
    'Ktek bundle (2507) only: the secret half of the commitment, 37 characters of the cc30 key alphabet. NULL for the Dual bundle (507), which has no MD5.';
COMMENT ON COLUMN game.rongho_round.key_index IS
    'Ktek bundle (2507) only: the client''s keyI. The result is spliced in BEFORE the key''s character at this index - MD53919.js:188 splits at keyI itself, one character earlier than Baccarat Kim Tai.';
COMMENT ON COLUMN game.rongho_round.md5 IS
    'Ktek bundle (2507) only: the hash shown before the bets, md5 of the key with the two card numbers spliced in. A steered round keeps the hash it published and no longer matches its cards.';

ALTER TABLE game.rongho_round
    ADD CONSTRAINT ck_rongho_round_commitment_parts CHECK (
        (md5 IS NULL) = (result_key IS NULL) AND (md5 IS NULL) = (key_index IS NULL)) NOT VALID,
    -- 37 characters of the 85 the live cc30 keys are made of (Games.RongHo.Ktek.RongHoKtekCommitment.KeyAlphabet).
    ADD CONSTRAINT ck_rongho_round_key CHECK (
        result_key IS NULL OR result_key ~ '^[]![#$%&()*+,0-9;<=>@A-Z^_a-z{}~-]{37}$') NOT VALID,
    ADD CONSTRAINT ck_rongho_round_key_index CHECK (key_index IS NULL OR key_index BETWEEN 0 AND 36) NOT VALID,
    ADD CONSTRAINT ck_rongho_round_md5 CHECK (md5 IS NULL OR md5 ~ '^[0-9a-f]{32}$') NOT VALID,
    -- The client's own check (MD53919.js:186-191): keyR - the Dragon's card number, a hyphen, the Tiger's, in the bundle's
    -- suit-major numbering - written into the key BEFORE its character at key_index, hashed. Only a steered round is exempt.
    ADD CONSTRAINT ck_rongho_round_commitment CHECK (
        md5 IS NULL
        OR steered
        -- An index outside the key is ck_rongho_round_key_index's to refuse: substr() with a negative length RAISES rather
        -- than returning false, and a raise is not a constraint violation the caller can tell apart.
        OR key_index NOT BETWEEN 0 AND 36
        OR md5 = md5(substr(result_key, 1, key_index)
                     || (((3 - (dragon_card % 4)) * 13) + (dragon_card / 4))::text || '-'
                     || (((3 - (tiger_card % 4)) * 13) + (tiger_card / 4))::text
                     || substr(result_key, key_index + 1))) NOT VALID,
    -- Steering happens at the close and nowhere else, and only a round that published a hash can break it.
    ADD CONSTRAINT ck_rongho_round_steered CHECK (
        NOT steered OR (md5 IS NOT NULL AND status IN (2, 3))) NOT VALID,
    -- The bundle shows an MD5 on every round: a round of 2507 without one is a bug, not a version.
    ADD CONSTRAINT ck_rongho_round_commitment_ktek CHECK (game_id <> 2507 OR md5 IS NOT NULL) NOT VALID;

ALTER TABLE game.rongho_round
    VALIDATE CONSTRAINT ck_rongho_round_commitment_parts;
ALTER TABLE game.rongho_round VALIDATE CONSTRAINT ck_rongho_round_key;
ALTER TABLE game.rongho_round VALIDATE CONSTRAINT ck_rongho_round_key_index;
ALTER TABLE game.rongho_round VALIDATE CONSTRAINT ck_rongho_round_md5;
ALTER TABLE game.rongho_round VALIDATE CONSTRAINT ck_rongho_round_commitment;
ALTER TABLE game.rongho_round VALIDATE CONSTRAINT ck_rongho_round_steered;
ALTER TABLE game.rongho_round VALIDATE CONSTRAINT ck_rongho_round_commitment_ktek;

-- ---------------------------------------------------------------------------------------------------
-- The transition trigger: the commitment is fixed at the open; steering happens only at the close.
-- ---------------------------------------------------------------------------------------------------

-- V100's function with the commitment added. Assert-only: it decides nothing, it refuses (CLAUDE.md section 8).
CREATE OR REPLACE FUNCTION game.rongho_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status = 3)
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'rongho round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    -- The number, the schedule and the COMMITMENT are what the round was opened with. The hash is published before the
    -- first bet: a round that rewrote it could show one hash and open with another.
    IF (NEW.game_id, NEW.gn, NEW.min_stake, NEW.opens_at, NEW.betting_at, NEW.closes_at, NEW.reveals_at, NEW.settles_at,
        NEW.ends_at, NEW.result_key, NEW.key_index, NEW.md5)
       IS DISTINCT FROM
       (OLD.game_id, OLD.gn, OLD.min_stake, OLD.opens_at, OLD.betting_at, OLD.closes_at, OLD.reveals_at, OLD.settles_at,
        OLD.ends_at, OLD.result_key, OLD.key_index, OLD.md5) THEN
        RAISE EXCEPTION 'rongho round % keeps the number, the schedule and the commitment it was opened with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    -- The cards, the gems and the steered mark may change ONLY at the close (1 -> 2): where a forced result or a pop is
    -- laid, before the client is shown anything. Immutable once the round is closed - a settled or voided result is never
    -- rewritten.
    IF (NEW.dragon_card, NEW.tiger_card, NEW.gem1, NEW.gem2, NEW.gem3, NEW.gem4, NEW.gem5, NEW.steered)
       IS DISTINCT FROM (OLD.dragon_card, OLD.tiger_card, OLD.gem1, OLD.gem2, OLD.gem3, OLD.gem4, OLD.gem5, OLD.steered)
       AND NOT (OLD.status = 1 AND NEW.status = 2) THEN
        RAISE EXCEPTION 'rongho round % keeps its cards once closed', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status <> 1 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'rongho round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

-- ---------------------------------------------------------------------------------------------------
-- Privileges of the runtime role on the new columns.
-- ---------------------------------------------------------------------------------------------------

-- The commitment goes in with the round and never moves; the close marks a steered round.
GRANT INSERT (result_key, key_index, md5) ON game.rongho_round TO platform_app;
GRANT UPDATE (steered) ON game.rongho_round TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- The game's lease row and its switch, CLOSED.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (2507);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (2507, false, now(), 'migration V1075', 'Rong Ho Ktek (gen-B 3919) is brought in closed: it opens with game-switch 2507 open');
