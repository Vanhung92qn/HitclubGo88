-- V852: Lô Đề (gid 302)'s draws not settled yet, number by number — the money the admin page maps before the state draws
-- (docs/THIET-KE-LO-DE.md §20, owner 2026-12-27 through the lead: "vé và tiền theo từng con số của kỳ đang bán"). What it
-- gives is what Games.LoDe.Exposure needs, and nothing else; the mapping itself is the rules', in C#, as 2303's page does it.
--
-- V134's game.lode_admin_exposure() cannot serve this: it reads game 303 alone, and a row a ticket. This one reads 302 and a
-- row a GROUP of tickets alike — same catalog row, kind, numbers and price — so a draw with ten thousand tickets comes over
-- the wire as the handful of groups it really is. Each row carries its draw's whole size (draw_groups, draw_tickets) next to
-- the rows kept, so a reader that was cut short KNOWS it was cut and can say so instead of showing a part as the whole.
--
-- Real players only: the crowd of 302 (LoDeClassicBotChatter) buys nothing — its tickets are a line on the chat and no row
-- anywhere —, so every row here is a player's money. A test account's ticket is money on the draw too, and is counted.
--
-- Live-safe: one new function and its grants. No table, no column, no trigger; STABLE and read-only, so no lock a running
-- draw holds is waited for.

-- ---------------------------------------------------------------------------------------------------
-- p_rows: the most groups of ONE draw to return, the dearest first. draw_groups tells how many it has.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.lode_admin_exposure_classic(p_rows int)
    RETURNS TABLE (stream text, draw_key text, region smallint, status smallint, bet_kind smallint, numbers text[],
                   unit_stake bigint, pay_count smallint, rate_bp bigint, tickets bigint, cost bigint,
                   draw_groups bigint, draw_tickets bigint)
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH grouped AS (
        SELECT d.id AS draw_id, d.stream, d.draw_key, d.region, d.status, t.bet_kind, t.numbers,
               t.unit_stake, t.pay_count, t.rate_bp, count(*) AS tickets, sum(t.cost) AS cost
          FROM game.lode_draw AS d
          JOIN game.lode_ticket AS t ON t.draw_id = d.id
         WHERE d.game_id = 302 AND d.status IN (1, 2)
         GROUP BY d.id, d.stream, d.draw_key, d.region, d.status, t.bet_kind, t.numbers, t.unit_stake, t.pay_count, t.rate_bp
    ), ranked AS (
        SELECT g.*,
               row_number() OVER (PARTITION BY g.draw_id ORDER BY g.cost DESC, g.bet_kind, g.numbers) AS rn,
               count(*) OVER (PARTITION BY g.draw_id) AS draw_groups,
               sum(g.tickets) OVER (PARTITION BY g.draw_id) AS draw_tickets
          FROM grouped AS g
    )
    SELECT r.stream, r.draw_key, r.region, r.status, r.bet_kind, r.numbers, r.unit_stake, r.pay_count, r.rate_bp,
           r.tickets, r.cost, r.draw_groups, r.draw_tickets
      FROM ranked AS r
     WHERE r.rn <= greatest(p_rows, 1)
     ORDER BY r.draw_id, r.rn
$$;

REVOKE ALL ON FUNCTION game.lode_admin_exposure_classic(int) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.lode_admin_exposure_classic(int) TO backoffice_app;
-- game.lode_draw and game.lode_ticket are admin_board_reader's to read since V131.
ALTER FUNCTION game.lode_admin_exposure_classic(int) OWNER TO admin_board_reader;
