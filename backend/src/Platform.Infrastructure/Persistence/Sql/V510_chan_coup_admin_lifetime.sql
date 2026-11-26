-- Step 11 of the data lifecycle (docs/THIET-KE-VONG-DOI-DU-LIEU.md §5.5, §12 step 11; the lead's choice A, 2026-11-26): the "lifetime"
-- columns of the Chắn and Cờ Úp admin pages read the rounds' raw rows, which P7b deletes after 30 days — a lifetime that shrank to 30
-- days in silence. They read report.player_lifetime by the game now: the rolled-up days, then the raw rows after the horizon, the very
-- positions report.round_positions derives (V357, the Chắn and Cờ Úp parts), so a compaction changes nothing of them.
--
--   game.chan_admin_players(gid, ids): chanNet and chanRounds — the game's won − lost and its settled rounds. A seat's net is written at
--     its settlement alone (ChanRoundStore.Play), so the seats with a net that the page counted are the settled rounds the statistics
--     count, and their nets the positions' won − lost.
--   game.coup_admin_players(gid, ids): coupNet and coupRounds — likewise. A win is no column of the statistics: the win rate reads the
--     raw rows still there, what P7b keeps (the last 30 business days), coupWins over coupRounds30, both of the same rounds.
--
-- One read of a player's lifetime gives the page's pnl (every game) and the game's own. Same signatures, owner (admin_board_reader) and
-- grants — CREATE OR REPLACE: a host still on the old code reads every key it read (coupWins among them).
-- Live: two functions replaced, no table touched.

CREATE OR REPLACE FUNCTION game.chan_admin_players(p_game_id smallint, p_ids bigint[])
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT coalesce(jsonb_agg(jsonb_build_object(
               'id', p.id,
               'name', p.display_name,
               'username', p.username,
               'kind', p.kind,
               'label', coalesce(p.label, p.kind),
               'wallet', coalesce((SELECT sum(a.balance) FROM ledger.account AS a WHERE a.owner_id = p.id AND a.kind = 1), 0)::bigint,
               'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a WHERE a.owner_id = p.id AND a.kind IN (1, 2)), 0)::bigint,
               'pnl', life.pnl,
               'chanNet', life.game_net,
               'chanRounds', life.game_rounds,
               'ip', (SELECT host(lg.ip) FROM identity.login AS lg
                       WHERE lg.player_id = p.id AND lg.ip IS NOT NULL
                       ORDER BY lg.last_used_at DESC
                       LIMIT 1))
           ORDER BY x.n), '[]'::jsonb)
      FROM unnest(p_ids) WITH ORDINALITY AS x(id, n)
      JOIN identity.player AS p ON p.id = x.id
     CROSS JOIN LATERAL (
         -- The player's lifetime, read once: every game's won − lost (the page's pnl), and this game's alone.
         SELECT coalesce(sum(pl.won - pl.lost), 0)::bigint AS pnl,
                coalesce(sum(pl.won - pl.lost) FILTER (WHERE pl.game_id = p_game_id), 0)::bigint AS game_net,
                coalesce(sum(pl.rounds) FILTER (WHERE pl.game_id = p_game_id), 0)::bigint AS game_rounds
           FROM report.player_lifetime(p.id) AS pl) AS life
$$;

CREATE OR REPLACE FUNCTION game.coup_admin_players(p_game_id smallint, p_ids bigint[])
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT coalesce(jsonb_agg(jsonb_build_object(
               'id', p.id,
               'name', coalesce(p.display_name, p.username),
               'username', p.username,
               'kind', p.kind,
               'label', coalesce(p.label, p.kind),
               'wallet', coalesce((SELECT sum(a.balance) FROM ledger.account AS a WHERE a.owner_id = p.id AND a.kind = 1), 0)::bigint,
               'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a WHERE a.owner_id = p.id AND a.kind IN (1, 2)), 0)::bigint,
               'pnl', life.pnl,
               'coupRounds', life.game_rounds,
               'coupNet', life.game_net,
               'coupRounds30', c.rounds,
               'coupWins', c.wins,
               'ip', (SELECT host(lg.ip) FROM identity.login AS lg
                       WHERE lg.player_id = p.id AND lg.ip IS NOT NULL
                       ORDER BY lg.last_used_at DESC
                       LIMIT 1))
           ORDER BY x.n), '[]'::jsonb)
      FROM unnest(p_ids) WITH ORDINALITY AS x(id, n)
      JOIN identity.player AS p ON p.id = x.id
     CROSS JOIN LATERAL (
         -- The player's lifetime, read once: every game's won − lost (the page's pnl), and this game's alone.
         SELECT coalesce(sum(pl.won - pl.lost), 0)::bigint AS pnl,
                coalesce(sum(pl.won - pl.lost) FILTER (WHERE pl.game_id = p_game_id), 0)::bigint AS game_net,
                coalesce(sum(pl.rounds) FILTER (WHERE pl.game_id = p_game_id), 0)::bigint AS game_rounds
           FROM report.player_lifetime(p.id) AS pl) AS life
     CROSS JOIN LATERAL (
         -- The win rate's rounds: every settled round still in the raw rows (what P7b keeps), on either side, and those it won.
         SELECT count(*) AS rounds,
                count(*) FILTER (WHERE m.winner = m.side) AS wins
           FROM (SELECT r.winner, 1::smallint AS side
                   FROM game.coup_round AS r WHERE r.red_player = p.id AND r.game_id = p_game_id AND r.status = 3
                 UNION ALL
                 SELECT r.winner, 2::smallint
                   FROM game.coup_round AS r WHERE r.black_player = p.id AND r.game_id = p_game_id AND r.status = 3) AS m) AS c
$$;
