-- Xóc Đĩa admin set-cầu (chỉnh cầu) + admin jackpot pop (nổ hũ), P8, LAB. docs/THIET-KE-ADMIN-CAN-THIEP.md §3.1, §6.
-- Mirrors Bầu Cua V047, adapted for Xóc Đĩa: keyed by (game_id, ROOM) — one lease drives all rooms, and each room runs
-- its own rounds. A legitimate virtual-coin sandbox control (sign-up closed, the only real player is the owner).
--
-- set-cầu: a pending override (four coins, each 0 red / 1 white) the game host consumes at the CLOSE
--   (XocDiaRoundStore close), with precedence over auto-lose; V090 already lets the result change in the 1 -> 2 close.
--   backoffice_app writes it; platform_app reads it at the close and stamps it applied.
-- nổ hũ: a SECURITY DEFINER function the admin host may EXECUTE (it never touches the round or jackpot tables itself)
--   that finds the open round of a (game, room) and writes an operator's jackpot ASK (game.jackpot_pop, status 1) — the
--   same row the worker's jackpot-pop command writes. Only a game with a jackpot pool (Tứ Linh, gid 14) can pop; other
--   games/rooms return NULL. The game's next empty-round close decides it (JackpotStore). Model A, LAB.
--
-- Live-safe: a new table, a new function, grants. Numbered V091 (above the game branches' V050-V089).

-- ---------------------------------------------------------------------------------------------------
-- set-cầu: the pending / applied overrides (at most one pending per game + room).
-- ---------------------------------------------------------------------------------------------------
CREATE TABLE game.xocdia_result_override (
    id               bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id          smallint    NOT NULL,
    room             smallint    NOT NULL,
    coin1            smallint    NOT NULL,
    coin2            smallint    NOT NULL,
    coin3            smallint    NOT NULL,
    coin4            smallint    NOT NULL,
    -- 1 pending (waits for the next close) · 2 applied · 3 cancelled.
    status           smallint    NOT NULL DEFAULT 1,
    created_by       text        NOT NULL,
    note             text,
    created_at       timestamptz NOT NULL DEFAULT now(),
    applied_round_id bigint,
    applied_at       timestamptz,
    CONSTRAINT ck_xro_room CHECK (room BETWEEN 0 AND 5),
    CONSTRAINT ck_xro_coins CHECK (coin1 IN (0, 1) AND coin2 IN (0, 1) AND coin3 IN (0, 1) AND coin4 IN (0, 1)),
    CONSTRAINT ck_xro_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_xro_created_by CHECK (created_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_xro_applied CHECK ((status = 2) = (applied_round_id IS NOT NULL AND applied_at IS NOT NULL))
);

CREATE UNIQUE INDEX uq_xocdia_result_override_pending ON game.xocdia_result_override (game_id, room) WHERE status = 1;
CREATE INDEX ix_xocdia_result_override_game ON game.xocdia_result_override (game_id, room, status);

-- The admin host writes (and reads) the override; no INSERT of status/applied_* (a new row is always pending; the host stamps applied).
GRANT SELECT ON game.xocdia_result_override TO backoffice_app;
GRANT INSERT (game_id, room, coin1, coin2, coin3, coin4, created_by, note) ON game.xocdia_result_override TO backoffice_app;
GRANT UPDATE (status) ON game.xocdia_result_override TO backoffice_app;
-- The game host reads the pending override at the close and marks it applied.
GRANT SELECT ON game.xocdia_result_override TO platform_app;
GRANT UPDATE (status, applied_round_id, applied_at) ON game.xocdia_result_override TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- nổ hũ: the admin asks a pop of a (game, room)'s open round. SECURITY DEFINER (runs as the owner, which owns game),
-- locked search_path; the admin host may only EXECUTE it, never read game.xocdia_round or game.jackpot_pop itself.
-- Returns the new ask's id, or NULL when the game has no jackpot pool, there is no open round, or a pop was already
-- asked/popped for it (ON CONFLICT DO NOTHING).
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.admin_ask_xocdia_jackpot(p_game_id smallint, p_room smallint, p_gate smallint, p_by text, p_note text)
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
    -- Only a game that keeps a jackpot pool can pop (Xóc Đĩa: Tứ Linh, gid 14, its Hoàng Kim Long room).
    IF NOT EXISTS (SELECT 1 FROM game.jackpot_pool AS j WHERE j.game_id = p_game_id) THEN
        RETURN NULL;
    END IF;

    SELECT r.id, r.gn INTO v_round, v_gn
      FROM game.xocdia_round AS r
     WHERE r.game_id = p_game_id AND r.room = p_room AND r.status = 1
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

REVOKE ALL ON FUNCTION game.admin_ask_xocdia_jackpot(smallint, smallint, smallint, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_ask_xocdia_jackpot(smallint, smallint, smallint, text, text) TO backoffice_app;
