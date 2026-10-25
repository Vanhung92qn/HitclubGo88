-- Bầu Cua admin set-result (chỉnh cầu) + admin jackpot pop (nổ hũ), P8. docs/THIET-KE-ADMIN-CAN-THIEP.md §3.1, §6.
-- A legitimate virtual-coin sandbox control (sign-up closed, the only real player is the owner).
--
-- set-result: a pending override (three animals, eid 0..5) the game host consumes at the CLOSE (BauCuaRoundStore.CloseAsync),
--   with precedence over auto-lose; the trigger (V046) already allows the result to change in the 1 -> 2 close. Mirrors
--   game.taixiu_result_override (V037). backoffice_app writes it; platform_app reads it and stamps it applied.
-- nổ hũ: a SECURITY DEFINER function the admin host may EXECUTE (it never touches the round or jackpot tables itself) that
--   finds the game's open round and writes an operator's jackpot ASK (game.jackpot_pop, status 1) — exactly what the worker's
--   jackpot-pop command asks. The game's next empty-round close decides it (JackpotStore.CloseRoundWithinAsync). Model A, LAB.
--
-- Live-safe: a new table, a new function, grants. Numbered V047 (V046 baucua trigger relax).

-- ---------------------------------------------------------------------------------------------------
-- set-result: the pending / applied overrides (at most one pending per game).
-- ---------------------------------------------------------------------------------------------------
CREATE TABLE game.baucua_result_override (
    id               bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id          smallint    NOT NULL,
    die1             smallint    NOT NULL,
    die2             smallint    NOT NULL,
    die3             smallint    NOT NULL,
    -- 1 pending (waits for the next close) · 2 applied · 3 cancelled.
    status           smallint    NOT NULL DEFAULT 1,
    created_by       text        NOT NULL,
    note             text,
    created_at       timestamptz NOT NULL DEFAULT now(),
    applied_round_id bigint,
    applied_at       timestamptz,
    CONSTRAINT ck_bcro_faces CHECK (die1 BETWEEN 0 AND 5 AND die2 BETWEEN 0 AND 5 AND die3 BETWEEN 0 AND 5),
    CONSTRAINT ck_bcro_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_bcro_created_by CHECK (created_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_bcro_applied CHECK ((status = 2) = (applied_round_id IS NOT NULL AND applied_at IS NOT NULL))
);

CREATE UNIQUE INDEX uq_baucua_result_override_pending ON game.baucua_result_override (game_id) WHERE status = 1;
CREATE INDEX ix_baucua_result_override_game ON game.baucua_result_override (game_id, status);

-- The admin host writes (and reads) the override; no INSERT of status/applied_* (a new row is always pending, the host stamps applied).
GRANT SELECT ON game.baucua_result_override TO backoffice_app;
GRANT INSERT (game_id, die1, die2, die3, created_by, note) ON game.baucua_result_override TO backoffice_app;
GRANT UPDATE (status) ON game.baucua_result_override TO backoffice_app;
-- The game host reads the pending override at the close and marks it applied.
GRANT SELECT ON game.baucua_result_override TO platform_app;
GRANT UPDATE (status, applied_round_id, applied_at) ON game.baucua_result_override TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- nổ hũ: the admin asks a pop of the game's open round. SECURITY DEFINER (runs as the owner, which owns game), locked
-- search_path; the admin host may only EXECUTE it, never read game.baucua_round or game.jackpot_pop itself. Returns the new
-- ask's id, or NULL when there is no open round or a pop was already asked/popped for it (ON CONFLICT DO NOTHING).
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_ask_baucua_jackpot(p_game_id smallint, p_gate smallint, p_by text, p_note text)
    RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_round bigint;
    v_gn    bigint;
    v_id    bigint;
BEGIN
    SELECT r.id, r.gn INTO v_round, v_gn
      FROM game.baucua_round AS r
     WHERE r.game_id = p_game_id AND r.status = 1
     ORDER BY r.gn DESC
     LIMIT 1;
    IF v_round IS NULL THEN
        RETURN NULL;
    END IF;

    INSERT INTO game.jackpot_pop AS p (game_id, round_id, gn, gate, asked_at, asked_by, note, status)
    VALUES (p_game_id, v_round, v_gn, p_gate, clock_timestamp(), p_by, p_note, 1)
    ON CONFLICT (game_id, round_id) WHERE status IN (1, 2) DO NOTHING
    RETURNING p.id INTO v_id;

    RETURN v_id;
END
$$;

REVOKE ALL ON FUNCTION game.admin_ask_baucua_jackpot(smallint, smallint, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_ask_baucua_jackpot(smallint, smallint, text, text) TO backoffice_app;
