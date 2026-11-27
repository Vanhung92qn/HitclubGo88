-- V522 (stamp 20261127102000): the admin's list of a campaign's codes says who took each code and when (docs/THIET-KE-GIFTCODE.md §9; the
-- owner, 2026-11-27: "tạo 10 mã, tôi tự trao tay, 1 mã 1 user" — codes handed out by hand, so the page must tell which were used, by whom).
--
--   game.admin_giftcode_codes(campaign, search, before, limit): each code with takenBy / takenAt — the newest use of the code (the one use
--     of a one-use code; `used` counts them all); the search finds a code by its text, its named account, or a taker's username.
--
-- Same signature, owner (admin_board_reader) and grants — CREATE OR REPLACE: an admin host still on the old code reads every key it read.
-- admin_board_reader reads game.giftcode_redemption (V520) and identity.player (id, username) (V140) already.
-- Live: one function replaced, no table touched.

CREATE OR REPLACE FUNCTION game.admin_giftcode_codes(p_campaign bigint, p_search text, p_before bigint, p_limit integer)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT coalesce(jsonb_agg(o.line ORDER BY o.id DESC), '[]'::jsonb)
      FROM (SELECT x.id, jsonb_build_object(
                   'id', x.id, 'code', x.code, 'playerId', x.player_id, 'username', p.username, 'mostUses', x.most_uses, 'used', x.used,
                   'createdAt', x.created_at, 'revokedAt', x.revoked_at, 'revokedBy', x.revoked_by,
                   'takenBy', taken.username, 'takenAt', taken.redeemed_at) AS line
              FROM game.giftcode_code AS x
              LEFT JOIN identity.player AS p ON p.id = x.player_id
              -- The newest use of the code: by its unique (code_id, player_id) index.
              LEFT JOIN LATERAL (SELECT t.username, r.redeemed_at
                                   FROM game.giftcode_redemption AS r
                                   JOIN identity.player AS t ON t.id = r.player_id
                                  WHERE r.code_id = x.id
                                  ORDER BY r.id DESC
                                  LIMIT 1) AS taken ON true
             WHERE x.campaign_id = p_campaign
               AND (p_before IS NULL OR x.id < p_before)
               AND (nullif(btrim(p_search), '') IS NULL
                    OR strpos(x.code, upper(btrim(p_search))) > 0
                    OR strpos(p.username, lower(btrim(p_search))) > 0
                    OR EXISTS (SELECT FROM game.giftcode_redemption AS r
                                 JOIN identity.player AS t ON t.id = r.player_id
                                WHERE r.code_id = x.id AND strpos(t.username, lower(btrim(p_search))) > 0))
             ORDER BY x.id DESC
             LIMIT greatest(1, least(coalesce(p_limit, 100), 5000))) AS o
$$;
