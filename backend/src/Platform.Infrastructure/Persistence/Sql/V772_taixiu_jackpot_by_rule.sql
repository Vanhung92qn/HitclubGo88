-- Tai Xiu (100): the virtual jackpot pops by the round's own result too, V772 (docs/THIET-KE-HU.md section 13.8; the clients' rules image
-- resources/Help/luatCHoiTaiXiu.png; the lead 2026-12-17): 1-1-1 when the bets the round's session detail lists on Xiu are an even number,
-- 6-6-6 when those on Tai are. Such a pop is one row of game.jackpot_pop born popped, never asked nor cancelled (JackpotStore.PopByRuleAsync,
-- in the close's transaction); the admin's ask stays as it was, and decides first: one round, one pop (ux_jackpot_pop_round, V031). V772 and
-- its stamp (20261222220000): the block the lead gave the lane (V770-V779, 20261222200000-20261222290000).
--
-- What it brings:
--   * game.jackpot_pop.origin - who popped it, declared, never guessed from asked_by (CLAUDE.md rule 5): 1 an operator's ask (every row
--     there is now, and every row an ask writes: the column's default), 2 the game's rule. ck_jackpot_pop_origin keeps the two numbers;
--     ck_jackpot_pop_rule_popped keeps a rule's row popped (status 2) for good.
--   * platform_app may INSERT amount, results and origin: a rule's pop is written whole, popped, by the close. Until now the role could
--     write an ask alone (V031: no amount, no result), so a row born popped was the database's to refuse; trg_jackpot_pop_born_popped keeps
--     that for the asks: a row INSERTED popped is a rule's (origin 2), an operator's pop is only ever an ask a close decided. Assert-only,
--     BEFORE INSERT, no side effect (CLAUDE.md section 3.3). It holds every role the table is granted to; the table's owner (the
--     migrator, a test's fixture writing a pop whole) is let be - it may drop the trigger as well, so the trigger never held it. No role
--     may UPDATE origin: what a row is, it stays.
--   * game.taixiu_admin_jackpot (V577) shows each of its newest ten with its origin; admin_board_reader may read the column. Replaced in
--     place: CREATE OR REPLACE keeps its owner (admin_board_reader) and its grants.
--
-- Live-safe (LiveMigration): ADD COLUMN with a constant default changes the catalogue alone (no row rewritten); its two CHECKs scan the
-- table once (a few rows a day), under the ALTER's ACCESS EXCLUSIVE lock on game.jackpot_pop - a close that reads or writes the table
-- waits those milliseconds. A colour before this version never pops by the rule, names every column it reads or writes and leaves origin
-- to its default: it runs beside this one. The trigger refuses nothing such a colour writes (it writes asks: status 1, or 3 at once).

ALTER TABLE game.jackpot_pop
    ADD COLUMN origin smallint NOT NULL DEFAULT 1,
    ADD CONSTRAINT ck_jackpot_pop_origin CHECK (origin IN (1, 2)),
    ADD CONSTRAINT ck_jackpot_pop_rule_popped CHECK (origin = 1 OR status = 2);

COMMENT ON COLUMN game.jackpot_pop.origin IS
    'Who popped it: 1 an operator''s ask (decided by its round''s close), 2 the game''s rule (born popped; Tai Xiu 100, THIET-KE-HU 13.8). V772.';

CREATE FUNCTION game.jackpot_pop_assert_born() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    -- The table's owner, or a member of it (a superuser is one): let be, as above.
    IF pg_has_role(current_user, (SELECT c.relowner FROM pg_catalog.pg_class AS c WHERE c.oid = TG_RELID), 'MEMBER') THEN
        RETURN NEW;
    END IF;

    RAISE EXCEPTION 'jackpot pop of game % round %: a row written popped is the game''s rule''s (origin 2); an operator''s ask is written asked, and only a close pops it', NEW.game_id, NEW.round_id
        USING ERRCODE = 'GAM02';
END
$$;

CREATE TRIGGER trg_jackpot_pop_born_popped
    BEFORE INSERT ON game.jackpot_pop
    FOR EACH ROW
    WHEN (NEW.status = 2 AND NEW.origin <> 2)
    EXECUTE FUNCTION game.jackpot_pop_assert_born();

GRANT INSERT (amount, results, origin) ON game.jackpot_pop TO platform_app;
GRANT SELECT (origin) ON game.jackpot_pop TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- the board's pool (V577's), each ask or pop with its origin.
-- ---------------------------------------------------------------------------------------------------
CREATE OR REPLACE FUNCTION game.taixiu_admin_jackpot(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object(
               'amount', j.amount, 'seed', j.seed, 'contributionBps', j.contribution_bps, 'cap', j.cap,
               'asks', coalesce((
                   SELECT jsonb_agg(jsonb_build_object(
                              'id', a.id, 'gn', a.gn, 'gate', a.gate, 'status', a.status, 'origin', a.origin, 'askedBy', a.asked_by,
                              'askedAt', a.asked_at, 'decidedAt', a.decided_at, 'reason', a.reason, 'amount', a.amount,
                              'note', a.note, 'shares', a.shares, 'realShares', a.real_shares, 'realPaid', a.real_paid)
                          ORDER BY a.id DESC)
                     FROM (
                       SELECT k.id, k.gn, k.gate, k.status, k.origin, k.asked_by, k.asked_at, k.decided_at, k.reason, k.amount, k.note,
                              (SELECT count(*) FROM game.jackpot_share AS s WHERE s.pop_id = k.id) AS shares,
                              (SELECT count(*) FROM game.jackpot_share AS s WHERE s.pop_id = k.id AND s.wallet) AS real_shares,
                              (SELECT coalesce(sum(s.won), 0) FROM game.jackpot_share AS s WHERE s.pop_id = k.id AND s.wallet)::bigint AS real_paid
                         FROM game.jackpot_pop AS k
                        WHERE k.game_id = p_game_id
                        ORDER BY k.id DESC
                        LIMIT 10
                     ) AS a
               ), '[]'::jsonb))
      FROM game.jackpot_pool AS j
     WHERE j.game_id = p_game_id;
$$;
