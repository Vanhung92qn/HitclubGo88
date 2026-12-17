-- Tài Xỉu MD5 (2100) pays out of the house's capital (the owner, 2026-12-17: MD5 has no fund; the house pays from HouseCapital, kind 31,
-- which may go negative, with no cap; the lane's plan M1, approved by the portals' lead). V770: the lane's number from the lead (block
-- V770–V779); its stamp (20261222200000) is the first of the lane's block (20261222200000–20261222290000).
--
-- On EVERY database: the migrations are one for all portals (CLAUDE.md §9). Which portal's admin may page the game is the portal
-- layer's (PortalGames), never this file's.
--
-- From this version the game's code moves each bet batch's reserve from the house's capital to the round's escrow, and each settlement
-- or void gives what the escrow holds above its payouts back to the capital (TaiXiuMd5RoundStore): the round's escrow, book, reserve and
-- brake are unchanged; only the account on the house's side is. The game's fund (game.house_fund, account kind 75, its moves, reference
-- kind 37, game.house_fund_admin) is left as it is, for step 4 to drop: game.house_fund is still what marks a game house-banked for the
-- reconciliation (LedgerReconciler.HouseBanked), so step 4 replaces that marker before it drops the table.
--
-- What it brings:
--   * No move can be written any more, nor slip in while the precondition reads (the lead's independent money review of M1, 2026-12-17):
--     the moves' table is locked against writes first, so a move an admin host of the colour before writes (blue/green) is either
--     committed before the lock — and then read by the precondition below — or waits on it, and finds its INSERT revoked once this
--     version commits. Without it, such a move, carried out by the worker into the fund and drawn on by a game host of the colour before,
--     would leave the fund short of a reserve the capital got back. backoffice_app's INSERT (V582, granted per column) is revoked at the
--     table, which revokes it on every column too. Nothing writes a move from this version: the admin's page has no fund, and the worker no
--     longer carries moves out (HouseFundMoveService is left unregistered, for step 4 to drop).
--   * A precondition: no house fund has ever moved — balance 0, no ledger entry (nor one compacted away), no move waiting. Then no round
--     before this version holds a reserve (a reserve came out of the fund) or moved a fund at its settlement, and the reconciliation
--     can hold every round of a house-banked game to its capital leg and every fund entry to a move, from the first, with no date to
--     start from. Production on both portals read so on 2026-12-17 (the lead: fund 2100 balance 0, no entry, no move). If it does not
--     hold, the migration stops, and nothing of it is applied: a fund that moved is the owner's to settle first, not this file's.
--   * game.taixiu_md5_admin(game, day, week): the admin page's one window onto the game now that it has no fund — the live round's
--     sid, md5 and book (what Tài and Xỉu would return, its reserve and its stakes: what the house stands to win or lose on each side),
--     and what the house won (the stakes less the payouts) over the settled rounds since p_day and since p_week. 🔴 p_day and p_week
--     are the start of the business day and of the seven business days to today, which the admin process computes with the business
--     calendar (CLAUDE.md rule 14), never SQL. SECURITY DEFINER, owned by V140's admin_board_reader like every admin board (never the
--     role that migrates), EXECUTE to backoffice_app alone, search_path pinned. The live round's DRAWN dice and its key are never in it,
--     nor readable by its owner: the admin sees the dice when the round closes, as for Tài Xỉu 100 (V582's rule, unchanged).
--
-- Live-safe: one read of a handful of rows, a function and grants; no table altered. The one lock is on game.house_fund_move, and it
-- stops only writes to it, while the migration runs: no round reads or holds that table (its readers, SELECT, are not stopped).

-- ---------------------------------------------------------------------------------------------------------------------
-- No move written from here on, nor while the precondition reads
-- ---------------------------------------------------------------------------------------------------------------------

LOCK TABLE game.house_fund_move IN EXCLUSIVE MODE;
REVOKE INSERT ON game.house_fund_move FROM backoffice_app;

-- ---------------------------------------------------------------------------------------------------------------------
-- The precondition: no fund has ever moved
-- ---------------------------------------------------------------------------------------------------------------------

DO $$
DECLARE
    v_fund record;
BEGIN
    FOR v_fund IN
        SELECT f.game_id, f.account_id, a.balance
          FROM game.house_fund AS f
          JOIN ledger.account AS a ON a.id = f.account_id
         ORDER BY f.game_id
    LOOP
        IF v_fund.balance <> 0 THEN
            RAISE EXCEPTION 'V770: the house fund of game % (account %) holds %: the house pays out of its capital from this version, and a fund that holds coins is the owner''s to move back first',
                v_fund.game_id, v_fund.account_id, v_fund.balance;
        END IF;
        IF EXISTS (SELECT 1 FROM ledger.entry AS e WHERE e.account_id = v_fund.account_id)
           OR EXISTS (SELECT 1 FROM ledger.compaction_account AS c WHERE c.account_id = v_fund.account_id) THEN
            RAISE EXCEPTION 'V770: the house fund of game % (account %) has moved: its rounds or moves wrote to it, and this version holds every round to the house''s capital from the first',
                v_fund.game_id, v_fund.account_id;
        END IF;
        IF EXISTS (SELECT 1 FROM game.house_fund_move AS m WHERE m.game_id = v_fund.game_id AND m.status = 0) THEN
            RAISE EXCEPTION 'V770: the house fund of game % has a move waiting: a worker of the colour before would carry it out, and none after this version answers it',
                v_fund.game_id;
        END IF;
    END LOOP;
END
$$;

-- ---------------------------------------------------------------------------------------------------------------------
-- The admin page's window onto the game
-- ---------------------------------------------------------------------------------------------------------------------

CREATE FUNCTION game.taixiu_md5_admin(p_game_id smallint, p_day timestamptz, p_week timestamptz)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object(
        'gameId', p_game_id,
        -- The round on the table now: open, closed (paying) or frozen; never a settled or voided one (uq_round_live: one a game). Its
        -- md5 is what the players are shown before the bets; its book what each side's winners would take, and its reserve what its
        -- escrow holds above the stakes — moved there from the house's capital.
        'round', (
            SELECT jsonb_build_object(
                       'sid', r.sid,
                       'status', r.status,
                       'opensAt', r.opens_at,
                       'closesAt', r.closes_at,
                       'md5', c.md5,
                       'returnTai', c.return_tai,
                       'returnXiu', c.return_xiu,
                       'reserve', c.reserve,
                       'staked', (SELECT coalesce(sum(p.stake), 0) FROM game.round_player AS p WHERE p.round_id = r.id))
              FROM game.round AS r
              JOIN game.taixiu_md5_round AS c ON c.round_id = r.id AND c.game_id = r.game_id
             WHERE r.game_id = p_game_id AND r.status IN (1, 2, 5)
             ORDER BY r.sid DESC
             LIMIT 1),
        -- What the house won over the settled rounds (ix_round_settled) since each start: the stakes less the payouts. A voided round
        -- moved nothing (its bets went back) and is not counted.
        'day', (SELECT to_jsonb(d) FROM (
                    SELECT count(DISTINCT r.id) AS rounds,
                           coalesce(sum(p.stake), 0) AS staked,
                           coalesce(sum(p.payout), 0) AS paid,
                           coalesce(sum(p.stake - p.payout), 0) AS net
                      FROM game.round AS r
                      JOIN game.taixiu_md5_round AS c ON c.round_id = r.id
                      LEFT JOIN game.round_player AS p ON p.round_id = r.id
                     WHERE r.game_id = p_game_id AND r.status = 3 AND r.settled_at >= p_day) AS d),
        'week', (SELECT to_jsonb(w) FROM (
                    SELECT count(DISTINCT r.id) AS rounds,
                           coalesce(sum(p.stake), 0) AS staked,
                           coalesce(sum(p.payout), 0) AS paid,
                           coalesce(sum(p.stake - p.payout), 0) AS net
                      FROM game.round AS r
                      JOIN game.taixiu_md5_round AS c ON c.round_id = r.id
                      LEFT JOIN game.round_player AS p ON p.round_id = r.id
                     WHERE r.game_id = p_game_id AND r.status = 3 AND r.settled_at >= p_week) AS w))
$$;

REVOKE ALL ON FUNCTION game.taixiu_md5_admin(smallint, timestamptz, timestamptz) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.taixiu_md5_admin(smallint, timestamptz, timestamptz) TO backoffice_app;

-- What it reads (V140's grants on the rounds, V582's on the commitment; repeated here so this file stands alone). Of a round's
-- commitment: its round, game, session, md5 and book — never its dice or its key.
GRANT SELECT ON game.round, game.round_player TO admin_board_reader;
GRANT SELECT (round_id, game_id, sid, md5, return_tai, return_xiu, reserve) ON game.taixiu_md5_round TO admin_board_reader;
ALTER FUNCTION game.taixiu_md5_admin(smallint, timestamptz, timestamptz) OWNER TO admin_board_reader;
