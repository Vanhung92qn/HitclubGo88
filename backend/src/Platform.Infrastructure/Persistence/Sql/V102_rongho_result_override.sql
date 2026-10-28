-- Rong Ho (gid 507) admin set result (chinh cau, one round) and the admin board, P8, LAB. docs/THIET-KE-RONG-HO.md section 8,
-- docs/THIET-KE-ADMIN-CAN-THIEP.md section 3.1. Mirrors Bau Cua V046-V048 and Xoc Dia V090-V092 for a game with one table.
-- A legitimate virtual-coin sandbox control (sign-up closed, the only real player is the owner).
--
-- set result: a pending override the game host consumes at the CLOSE of the next round (RongHoRoundStore close), with
--   precedence over auto-lose. It names EITHER a coup kind (Games.RongHo.CoupKind 0..4: Dragon black / red, Tiger black /
--   red, Tie) - the close deals one pair of that kind from the cryptographic shoe, so it looks like any deal of its kind -
--   OR the two cards themselves (card kinds 0..51: 4 x (rank - 1) + suit; the shoe holds 8 of each, so both may be the
--   same). V100 already lets the cards change in the 1 -> 2 close and grants platform_app the UPDATE of them.
--   backoffice_app writes it; platform_app reads it at the close and stamps it applied.
-- board: the read-only SECURITY DEFINER window the admin page polls (round, countdown, gate totals, recent results, the
--   pending override, a jackpot pool once the game has one); display only.
--
-- The board belongs to admin_board_reader (V140: an admin page's SECURITY DEFINER function belongs to a NOLOGIN role of its own,
-- never to the role that migrates - CLAUDE.md section 3.3), given here the two Rong Ho tables V140 did not grant it; the round
-- and its players it reads already (V140).
--
-- Live-safe: a new table, a new function, grants; no lock a running round holds. Numbered V102 (V100-V101 are the game's),
-- stamped after V140 and Lo De's V130 / V131 (20261029110000), which production ran first, so a new database runs them in
-- production's order.

-- ---------------------------------------------------------------------------------------------------
-- set result: the pending / applied overrides (at most one pending per game).
-- ---------------------------------------------------------------------------------------------------
CREATE TABLE game.rongho_result_override (
    id               bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id          smallint    NOT NULL,
    -- Either a coup kind (Games.RongHo.CoupKind) ...
    coup_kind        smallint,
    -- ... or the two cards (card kinds), never both.
    dragon_card      smallint,
    tiger_card       smallint,
    -- 1 pending (waits for the next close) - 2 applied - 3 cancelled.
    status           smallint    NOT NULL DEFAULT 1,
    created_by       text        NOT NULL,
    note             text,
    created_at       timestamptz NOT NULL DEFAULT now(),
    applied_round_id bigint,
    applied_at       timestamptz,
    CONSTRAINT ck_rro_choice CHECK (
        (coup_kind IS NOT NULL AND dragon_card IS NULL AND tiger_card IS NULL)
        OR (coup_kind IS NULL AND dragon_card IS NOT NULL AND tiger_card IS NOT NULL)),
    CONSTRAINT ck_rro_coup_kind CHECK (coup_kind BETWEEN 0 AND 4),
    CONSTRAINT ck_rro_cards CHECK (dragon_card BETWEEN 0 AND 51 AND tiger_card BETWEEN 0 AND 51),
    CONSTRAINT ck_rro_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_rro_created_by CHECK (created_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_rro_applied CHECK ((status = 2) = (applied_round_id IS NOT NULL AND applied_at IS NOT NULL))
);

CREATE UNIQUE INDEX uq_rongho_result_override_pending ON game.rongho_result_override (game_id) WHERE status = 1;
CREATE INDEX ix_rongho_result_override_game ON game.rongho_result_override (game_id, status);

-- The admin host writes (and reads) the override; no INSERT of status/applied_* (a new row is always pending; the game host
-- stamps it applied).
GRANT SELECT ON game.rongho_result_override TO backoffice_app;
GRANT INSERT (game_id, coup_kind, dragon_card, tiger_card, created_by, note) ON game.rongho_result_override TO backoffice_app;
GRANT UPDATE (status) ON game.rongho_result_override TO backoffice_app;
-- The game host reads the pending override at the close and marks it applied.
GRANT SELECT ON game.rongho_result_override TO platform_app;
GRANT UPDATE (status, applied_round_id, applied_at) ON game.rongho_result_override TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- board: the live table the admin page shows. The cards are shown only once the round is CLOSED (status 2): an open
-- round's cards are the shoe's deal that the close may still replace, so they are not revealed early. 'now' is the
-- database clock, for the page's countdown. The page polls it no faster than every 2 s.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.rongho_admin_table(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH live AS (
        SELECT r.id, r.gn, r.status, r.opens_at, r.betting_at, r.closes_at, r.reveals_at, r.settles_at, r.dragon_card, r.tiger_card
          FROM game.rongho_round AS r
         WHERE r.game_id = p_game_id AND r.status IN (1, 2, 5)
         ORDER BY r.gn DESC
         LIMIT 1
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'round', (
            SELECT to_jsonb(x) FROM (
                SELECT l.gn,
                       l.status,
                       l.opens_at   AS "opensAt",
                       l.betting_at AS "bettingAt",
                       l.closes_at  AS "closesAt",
                       l.reveals_at AS "revealsAt",
                       l.settles_at AS "settlesAt",
                       CASE WHEN l.status = 2 THEN l.dragon_card END AS "dragonCard",
                       CASE WHEN l.status = 2 THEN l.tiger_card END AS "tigerCard",
                       (SELECT count(*) FROM game.rongho_round_player AS p WHERE p.round_id = l.id) AS players
                  FROM live AS l
            ) AS x
        ),
        'gates', coalesce((
            SELECT jsonb_agg(jsonb_build_object('gate', g.gate, 'stake', g.stake) ORDER BY g.gate)
              FROM game.rongho_round_gate AS g JOIN live AS l ON l.id = g.round_id
        ), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object('gn', h.gn, 'dragonCard', h.dragon_card, 'tigerCard', h.tiger_card) ORDER BY h.gn DESC)
              FROM (
                SELECT r.gn, r.dragon_card, r.tiger_card
                  FROM game.rongho_round AS r
                 WHERE r.game_id = p_game_id AND r.status = 3
                 ORDER BY r.gn DESC
                 LIMIT 20
              ) AS h
        ), '[]'::jsonb),
        'pending', (
            SELECT to_jsonb(y) FROM (
                SELECT o.coup_kind AS "coupKind", o.dragon_card AS "dragonCard", o.tiger_card AS "tigerCard",
                       o.created_by AS "createdBy", o.created_at AS "createdAt", o.note
                  FROM game.rongho_result_override AS o
                 WHERE o.game_id = p_game_id AND o.status = 1
            ) AS y
        ),
        'jackpot', (
            SELECT to_jsonb(z) FROM (
                SELECT pl.amount AS pot, pl.seed, pl.cap
                  FROM game.jackpot_pool AS pl
                 WHERE pl.game_id = p_game_id
            ) AS z
        )
    );
$$;

REVOKE ALL ON FUNCTION game.rongho_admin_table(smallint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.rongho_admin_table(smallint) TO backoffice_app;

GRANT SELECT ON game.rongho_round_gate, game.rongho_result_override TO admin_board_reader;
ALTER FUNCTION game.rongho_admin_table(smallint) OWNER TO admin_board_reader;
