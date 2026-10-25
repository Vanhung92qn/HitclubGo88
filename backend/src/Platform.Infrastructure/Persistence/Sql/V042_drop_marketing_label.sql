-- Remove the 'marketing' player label (code 4), V042. The owner retired the NAME (not a feature): an account that gets
-- privileged treatment — best card deals, and exemption from the set-result block — is a TEST account (label 6), never
-- "marketing", so the label cannot be read as "the house cheats real players". The deal bias is recorded as
-- TEST > BOT > USER (docs/TINH-NANG-CHO-PHEP.md); the set-result gate already keys on label 6 (V041), not 4.
--
-- No account carries label 4 on this database (the lab DB was rebuilt 2026-10-25); the guard refuses the delete if any
-- does (relabel them first). The admin board read (V040) is replaced to drop its marketing branch, so effective label 4
-- appears nowhere live.
--
-- Live-safe (LiveMigration): one guarded DELETE from the tiny player_label lookup, and a CREATE OR REPLACE of one
-- read-only SECURITY DEFINER function — nothing a running round holds a lock on. Numbered V042 (V039 stays reserved for
-- phase 4). The label list keeps a gap at 4; codes are never reused.

DO $$
BEGIN
    IF EXISTS (SELECT 1 FROM identity.player WHERE label = 4) THEN
        RAISE EXCEPTION 'cannot drop the marketing label: % account(s) still carry label 4 — relabel them first',
            (SELECT count(*) FROM identity.player WHERE label = 4);
    END IF;
END $$;

DELETE FROM identity.player_label WHERE code = 4;

-- ---------------------------------------------------------------------------------------------------------------------
-- The admin board read (game.taixiu_admin_table), re-stated from V040 with the marketing branch removed: the bettor list
-- is only real players (kind = 1). Everything else is identical to V040. Grants restated so this migration stands alone.
-- ---------------------------------------------------------------------------------------------------------------------

CREATE OR REPLACE FUNCTION game.taixiu_admin_table(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH live AS (
        -- The round on the table now: open, closed (dice drawn, paying) or frozen — never a settled one, which is history.
        SELECT r.id, r.sid, r.status, r.opens_at, r.closes_at, r.die1, r.die2, r.die3
          FROM game.round AS r
         WHERE r.game_id = p_game_id AND r.status IN (1, 2, 5)
         ORDER BY r.sid DESC
         LIMIT 1
    )
    SELECT jsonb_build_object(
        -- The whole round, as players see it: both sides' stake and head-count come from game.round_side (every player).
        'round', (
            SELECT to_jsonb(x) FROM (
                SELECT l.sid,
                       l.status,
                       l.opens_at  AS "opensAt",
                       l.closes_at AS "closesAt",
                       l.die1, l.die2, l.die3,
                       coalesce((SELECT s.stake   FROM game.round_side AS s WHERE s.round_id = l.id AND s.side = 1), 0) AS "taiStake",
                       coalesce((SELECT s.players FROM game.round_side AS s WHERE s.round_id = l.id AND s.side = 1), 0) AS "taiPlayers",
                       coalesce((SELECT s.stake   FROM game.round_side AS s WHERE s.round_id = l.id AND s.side = 2), 0) AS "xiuStake",
                       coalesce((SELECT s.players FROM game.round_side AS s WHERE s.round_id = l.id AND s.side = 2), 0) AS "xiuPlayers"
                  FROM live AS l
            ) AS x
        ),
        -- The list: only real players (kind = 1); bots and the crowd are hidden. For each,
        -- what the operator needs to place them — username, balance (ledger.account kinds 1 + 2), lifetime net P/L
        -- (won − lost over their whole history, cheap through report.player_lifetime) and the latest login's IP.
        'bettors', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', rp.player_id,
                       'name', p.display_name,
                       'username', p.username,
                       'kind', p.kind,
                       'effLabel', coalesce(p.label, p.kind),
                       'side', rp.side,
                       'stake', rp.stake,
                       'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a
                                             WHERE a.owner_id = rp.player_id AND a.kind IN (1, 2)), 0)::bigint,
                       'pnl', coalesce((SELECT sum(pl.won - pl.lost) FROM report.player_lifetime(rp.player_id) AS pl), 0)::bigint,
                       'ip', (SELECT host(lg.ip) FROM identity.login AS lg
                               WHERE lg.player_id = rp.player_id AND lg.ip IS NOT NULL
                               ORDER BY lg.last_used_at DESC
                               LIMIT 1))
                   ORDER BY rp.stake DESC)
              FROM game.round_player AS rp
              JOIN identity.player   AS p ON p.id = rp.player_id
              JOIN live              AS l ON l.id = rp.round_id
             WHERE p.kind = 1
        ), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object('sid', h.sid, 'die1', h.die1, 'die2', h.die2, 'die3', h.die3)
                   ORDER BY h.sid DESC)
              FROM (
                SELECT r.sid, r.die1, r.die2, r.die3
                  FROM game.round AS r
                 WHERE r.game_id = p_game_id AND r.status = 3
                 ORDER BY r.sid DESC
                 LIMIT 20
              ) AS h
        ), '[]'::jsonb),
        'pending', (
            SELECT to_jsonb(y) FROM (
                SELECT o.die1, o.die2, o.die3, o.created_by AS "createdBy", o.created_at AS "createdAt", o.note
                  FROM game.taixiu_result_override AS o
                 WHERE o.game_id = p_game_id AND o.status = 1
            ) AS y
        )
    );
$$;

-- A SECURITY DEFINER function is EXECUTE-to-PUBLIC by default; CREATE OR REPLACE keeps the prior grants, but restate them
-- here so this migration stands on its own: close PUBLIC and grant only the admin role.
REVOKE ALL ON FUNCTION game.taixiu_admin_table(smallint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.taixiu_admin_table(smallint) TO backoffice_app;
