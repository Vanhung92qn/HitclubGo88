-- Tài Xỉu (gid 100) ADMIN board read, V040 — the chỉnh cầu page re-laid-out like the game table at the owner's request
-- (2026-10-22). Two deliberate choices the owner made:
--   * The top TÀI/XỈU totals and head-counts stay the WHOLE round (every player, bots and crowd included), so the board
--     reads like the one players see — these are game.round_side, unchanged from V038.
--   * The bettor LIST shows only real users (kind = 1) and marketing-labelled accounts (effective label 4); bots and the
--     crowd are hidden there, because that is the activity the operator is watching.
-- Each listed bettor carries what a Super Admin needs to recognise who is on the table: username, balance, lifetime P/L and
-- last-login IP, besides side and stake. Still the ONE read-only SECURITY DEFINER window for backoffice_app, which stays
-- pinned off the round and bet tables (BackofficeSchemaTests). It writes nothing, and exposes no token, password or refresh
-- material — only what the admin list shows.
--
-- Cheap on every refresh (the page polls on an interval, never faster than 2 s): the list is bounded by the round's
-- real + marketing bettors (a handful), balance is a keyed sum over ledger.account, and lifetime P/L is
-- report.player_lifetime — report.player_day up to the statistics' horizon plus the raw rounds since (THIET-KE-P7B §6.3),
-- never a scan of ledger.entry over all time. Every lookup is indexed (ix_login_player, ledger.account by owner,
-- report.player_day's primary key).
--
-- Live-safe (LiveMigration): CREATE OR REPLACE of one function and its grant — nothing touches a table or takes a lock the
-- running game needs. Numbered V040 (owner's order 2026-10-22; Phase 4 stays V039). Display only; settlement is unchanged.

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
        -- The list: only real players (kind = 1) and marketing-labelled accounts (COALESCE(label, kind) = 4). For each,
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
             WHERE p.kind = 1 OR coalesce(p.label, p.kind) = 4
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
