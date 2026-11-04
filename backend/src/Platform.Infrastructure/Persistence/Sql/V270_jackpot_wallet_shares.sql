-- The shared jackpot, version 2 (docs/THIET-KE-HU.md, the owner 2026-11-05): a pop is shared by everyone on its gate, the
-- virtual table's names and the real players alike, and a real player's share is real coins — the house pays it into the
-- player's main account through the ledger (reference JackpotPop = 24, key jackpot:pop:<id>) before the round's settlement.
-- No wallet stops a pop any more. V270:
--   * game.jackpot_share.wallet: true for a real player's share (paid), false for a name of the virtual table (shown only).
--     Existing rows are the virtual table's: version 1 shared to nobody else.
--   * Rồng Hổ (507), the first game on version 2: the admin's ask no longer refuses a round a wallet bet the asked gate in
--     (V104's 'wallet'), and the database's guard of a pop (V104, GAM02) keeps only its sides — 1 Rồng, 2 Hổ, 3 Hòa — not "no
--     wallet on the gate". CREATE OR REPLACE keeps both functions' owners and grants (jackpot_asker; the trigger's).
-- A column with a constant default (no rewrite of the table) and two functions replaced: no lock a running round holds.

ALTER TABLE game.jackpot_share ADD COLUMN wallet boolean NOT NULL DEFAULT false;

-- ---------------------------------------------------------------------------------------------------
-- jackpot ask: V104's, without its 'wallet' refusal. {"id", "gn"} written, or {"refused": "gate" | "no_pool" | "closed" |
-- "forced" | "standing", "gn"?}.
-- ---------------------------------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION game.admin_ask_rongho_jackpot(p_game_id smallint, p_gate smallint, p_by text, p_note text)
    RETURNS jsonb
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_round bigint;
    v_gn    bigint;
    v_id    bigint;
BEGIN
    IF p_gate NOT IN (1, 2, 3) THEN
        RETURN jsonb_build_object('refused', 'gate');
    END IF;

    IF NOT EXISTS (SELECT 1 FROM game.jackpot_pool AS j WHERE j.game_id = p_game_id) THEN
        RETURN jsonb_build_object('refused', 'no_pool');
    END IF;

    SELECT r.id, r.gn INTO v_round, v_gn
      FROM game.rongho_round AS r
     WHERE r.game_id = p_game_id AND r.status = 1 AND r.closes_at > clock_timestamp() + interval '1 second'
     ORDER BY r.gn DESC
     LIMIT 1;
    IF v_round IS NULL THEN
        RETURN jsonb_build_object('refused', 'closed');
    END IF;

    IF EXISTS (SELECT 1 FROM game.rongho_result_override AS o WHERE o.game_id = p_game_id AND o.round_id = v_round AND o.status = 1) THEN
        RETURN jsonb_build_object('refused', 'forced', 'gn', v_gn);
    END IF;

    INSERT INTO game.jackpot_pop AS p (game_id, round_id, gn, gate, asked_at, asked_by, note, status)
    VALUES (p_game_id, v_round, v_gn, p_gate, clock_timestamp(), p_by, p_note, 1)
    ON CONFLICT (game_id, round_id) WHERE status IN (1, 2) DO NOTHING
    RETURNING p.id INTO v_id;
    IF v_id IS NULL THEN
        RETURN jsonb_build_object('refused', 'standing', 'gn', v_gn);
    END IF;

    RETURN jsonb_build_object('id', v_id, 'gn', v_gn);
END
$$;

-- ---------------------------------------------------------------------------------------------------
-- the guard of a pop (GAM02): only a side of the game pops. A BEFORE trigger with no side effect (CLAUDE.md section 3.3).
-- ---------------------------------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION game.rongho_jackpot_assert_pop() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NEW.gate NOT IN (1, 2, 3) THEN
        RAISE EXCEPTION 'rongho jackpot pop % pops only a side: 1 Rong, 2 Ho or 3 Hoa', NEW.id
            USING ERRCODE = 'GAM02';
    END IF;
    RETURN NEW;
END
$$;
