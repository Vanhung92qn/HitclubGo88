-- Tài Xỉu MD5 (2100) step M4: the admin's house fund levers (the lane's plan M4, approved by the portals' lead: its Q5 and its
-- condition 2). V582: the lane's number from the lead; its stamp (20261215090000) is the lane's block (20261215090000–090959).
--
-- On EVERY database, Sunwin's too: the migrations are one for all portals (CLAUDE.md §9). Which portal's admin may page a fund is the
-- portal layer's (PortalGames, docs/cong/README.md §6), never this file's.
--
-- What it brings:
--   * game.house_fund_move.request_id: the admin's own key of a move (a Guid the page draws each time its form opens), so that a
--     request sent twice writes one move, and the same key with another move is refused (CLAUDE.md rule 3: the admin answers 409). NOT
--     NULL and UNIQUE, with NO default: a default would let a writer that forgot its key write a fresh move each time it is sent. The
--     rows already there (a test's, an e2e run's; production is not expected to hold one: 2100 is closed and no admin wrote one)
--     take a key drawn here, then the default goes in the same migration (the lead's Q5).
--   * backoffice_app writes a WAITING move and reads the moves: INSERT on the five columns a request names, never status, fund_after,
--     answer, done_at, requested_at or id; no UPDATE, no DELETE. The coins move only when the worker carries the move out
--     (HouseFundStore.MoveAsync, under the locks of both accounts; the move says done if and only if the coins moved).
--   * game.house_fund_admin(game): the admin page's one window onto a fund — its balance, the live round's sid, md5 and reserve, the
--     last twenty moves — SECURITY DEFINER, owned by V140's admin_board_reader like every admin board (never the role that migrates),
--     EXECUTE to backoffice_app alone, search_path pinned. NULL for a game with no fund. The live round's DRAWN dice and its key are
--     never in it, nor readable by its owner (the lead's Q2: the admin sees the dice when the round closes, as for Tài Xỉu 100).
--     backoffice_app reads no table of the rounds; its SELECT on ledger.account is V034's, unchanged.
--
-- The reserve the page shows is held in the round's escrow, not in the fund: each bet batch moves what the reserve grew by from the
-- fund to the escrow in its own transaction (TaiXiuMd5RoundStore.PostBetBatchAsync). The fund's balance is what a move out may take.
--
-- Live-safe: game.house_fund_move is a small table no round writes; adding a column with a drawn default rewrites it under its lock,
-- which the worker's pass (once a second) waits for, briefly; the unique index is built under the same lock. The lock is asked under the
-- migrator's lock timeout (LiveMigration): held by a pass, the migration gives way and is tried again. Grants and a new function touch
-- no table.

-- ---------------------------------------------------------------------------------------------------------------------
-- The admin's key of a move
-- ---------------------------------------------------------------------------------------------------------------------

ALTER TABLE game.house_fund_move ADD COLUMN request_id uuid NOT NULL DEFAULT gen_random_uuid();
ALTER TABLE game.house_fund_move ALTER COLUMN request_id DROP DEFAULT;
ALTER TABLE game.house_fund_move ADD CONSTRAINT uq_house_fund_move_request UNIQUE (request_id);

-- ---------------------------------------------------------------------------------------------------------------------
-- The admin writes a waiting move
-- ---------------------------------------------------------------------------------------------------------------------

GRANT SELECT ON game.house_fund_move TO backoffice_app;
GRANT INSERT (game_id, amount, requested_by, note, request_id) ON game.house_fund_move TO backoffice_app;

-- ---------------------------------------------------------------------------------------------------------------------
-- The admin page's window onto a fund
-- ---------------------------------------------------------------------------------------------------------------------

CREATE FUNCTION game.house_fund_admin(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object(
        'gameId', f.game_id,
        'fund', a.balance,
        -- The round on the table now: open, closed (paying) or frozen; never a settled or voided one. Its md5 is what the players are
        -- shown before the bets; its reserve what its escrow holds above the stakes.
        'round', (
            SELECT jsonb_build_object(
                       'sid', r.sid,
                       'status', r.status,
                       'opensAt', r.opens_at,
                       'closesAt', r.closes_at,
                       'md5', c.md5,
                       'reserve', c.reserve)
              FROM game.round AS r
              JOIN game.taixiu_md5_round AS c ON c.round_id = r.id AND c.game_id = r.game_id
             WHERE r.game_id = f.game_id AND r.status IN (1, 2, 5)
             ORDER BY r.sid DESC
             LIMIT 1),
        'moves', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', m.id,
                       'requestId', m.request_id,
                       'amount', m.amount,
                       'requestedBy', m.requested_by,
                       'note', m.note,
                       'requestedAt', m.requested_at,
                       'status', m.status,
                       'fundAfter', m.fund_after,
                       'answer', m.answer,
                       'doneAt', m.done_at)
                   ORDER BY m.id DESC)
              FROM (
                SELECT m.id, m.request_id, m.amount, m.requested_by, m.note, m.requested_at, m.status, m.fund_after, m.answer, m.done_at
                  FROM game.house_fund_move AS m
                 WHERE m.game_id = f.game_id
                 ORDER BY m.id DESC
                 LIMIT 20) AS m
        ), '[]'::jsonb))
      FROM game.house_fund AS f
      JOIN ledger.account AS a ON a.id = f.account_id
     WHERE f.game_id = p_game_id
$$;

REVOKE ALL ON FUNCTION game.house_fund_admin(smallint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.house_fund_admin(smallint) TO backoffice_app;

-- What it reads (the account's columns as V540 grants them to the same role; repeated here so this file stands alone). Of a round's
-- commitment: its round, game, session, md5 and reserve — never its dice or its key.
GRANT SELECT (game_id, account_id) ON game.house_fund TO admin_board_reader;
GRANT SELECT (id, game_id, amount, requested_by, note, requested_at, status, fund_after, answer, done_at, request_id)
    ON game.house_fund_move TO admin_board_reader;
GRANT SELECT (round_id, game_id, sid, md5, reserve) ON game.taixiu_md5_round TO admin_board_reader;
GRANT SELECT (id, balance) ON ledger.account TO admin_board_reader;
ALTER FUNCTION game.house_fund_admin(smallint) OWNER TO admin_board_reader;
