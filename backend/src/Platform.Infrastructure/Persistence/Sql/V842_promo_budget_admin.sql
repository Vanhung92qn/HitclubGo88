-- The promotion budget at the admin panel ("Quỹ khuyến mãi", ticket 06 item 3; over V775's lobby.promo_budget_move): the owner sees what
-- the budget holds, what the quests have been paid out of it, and fills it or takes coins back. V842.
--
-- The admin host moves NO coin, as it moves none for a player's adjustment (V475) or for the house fund (V581):
--   * It writes the move only — four columns, status left at 0 (waiting) — and the worker's pass (PromoBudgetService) carries it out,
--     which writes the coin issue and answers the move in ONE ledger transaction under the move's own key. backoffice_app is granted
--     INSERT on those four columns alone, so the page can never say a move is done, what the budget holds after it, or why it was refused.
--   * The page's key is the admin's own request id, one a form: sent twice (a double click, a browser that sent it again), the UNIQUE of
--     request_key makes the second the same move — the coins move once (CLAUDE.md rule 3).
--   * The reads are admin_board_reader's, which already sees ledger.account's balance (V140) and lobby.quest_claim (V841).
--
-- Live: one index, two read functions and grants; nothing is altered and nothing a running round holds is locked. A move waiting when this
-- runs is carried out by the same pass as before (the worker's command wrote it the same way).

-- The worker's pass reads the moves still waiting, oldest first: from this index alone, which holds the few waiting rows only.
CREATE INDEX ix_promo_budget_move_waiting ON lobby.promo_budget_move (id) WHERE status = 0;

-- ---------------------------------------------------------------------------------------------------
-- The admin's write: the move, and nothing else of it
-- ---------------------------------------------------------------------------------------------------

-- backoffice_app already has the schema from V841; said again so this version stands on its own.
GRANT USAGE ON SCHEMA lobby TO backoffice_app;
GRANT INSERT (request_key, amount, requested_by, note) ON lobby.promo_budget_move TO backoffice_app;
-- The same five columns to read: RETURNING id needs SELECT on what it returns, and a key written already is told apart from a key of
-- another content by comparing them. Never status, budget_after, answer or done_at — the page shows those through the functions below.
GRANT SELECT (id, request_key, amount, requested_by, note) ON lobby.promo_budget_move TO backoffice_app;
GRANT SELECT ON lobby.promo_budget_move TO admin_board_reader;

-- ---------------------------------------------------------------------------------------------------
-- The page's reads (admin_board_reader)
-- ---------------------------------------------------------------------------------------------------

-- What the page shows at the top: the budget's balance, what the quests have been paid out of it (all of it, and since p_day_start), and
-- how many moves are still waiting for the worker. The budget's account is made by the first move that fills it (EnsureAccountAsync), so
-- "no such account" means no coin has ever moved into it — nothing, not an unknown (CLAUDE.md rule 20 is about reads that FAIL).
CREATE FUNCTION lobby.admin_promo_budget(p_day_start timestamptz) RETURNS jsonb
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
    SELECT jsonb_build_object(
        'budget', COALESCE((SELECT a.balance FROM ledger.account AS a WHERE a.kind = 50), 0),
        'paid', COALESCE((SELECT sum(c.amount) FROM lobby.quest_claim AS c), 0),
        'paidToday', COALESCE((SELECT sum(c.amount) FROM lobby.quest_claim AS c WHERE c.claimed_at >= p_day_start), 0),
        'claims', (SELECT count(*) FROM lobby.quest_claim AS c),
        'waiting', (SELECT count(*) FROM lobby.promo_budget_move AS m WHERE m.status = 0),
        'filled', COALESCE((SELECT sum(m.amount) FROM lobby.promo_budget_move AS m WHERE m.status = 1 AND m.amount > 0), 0),
        'taken', COALESCE((SELECT -sum(m.amount) FROM lobby.promo_budget_move AS m WHERE m.status = 1 AND m.amount < 0), 0));
$$;

-- The moves, newest first, by pages: the page asks for the ones before the last id it holds. A page of 0 rows is the end.
CREATE FUNCTION lobby.admin_promo_budget_moves(p_before bigint, p_limit integer) RETURNS jsonb
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
    SELECT COALESCE(jsonb_agg(jsonb_build_object(
               'id', m.id,
               'amount', m.amount,
               'requestedBy', m.requested_by,
               'note', m.note,
               'requestedAt', m.requested_at,
               'status', m.status,
               'budgetAfter', m.budget_after,
               'answer', m.answer,
               'doneAt', m.done_at) ORDER BY m.id DESC), '[]'::jsonb)
      FROM (SELECT * FROM lobby.promo_budget_move AS m
             WHERE p_before IS NULL OR m.id < p_before
             ORDER BY m.id DESC
             LIMIT least(greatest(p_limit, 1), 200)) AS m;
$$;

-- One move as the page asks it again until the worker has answered it.
CREATE FUNCTION lobby.admin_promo_budget_move(p_id bigint) RETURNS jsonb
LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
    SELECT jsonb_build_object(
               'id', m.id,
               'amount', m.amount,
               'requestedBy', m.requested_by,
               'note', m.note,
               'requestedAt', m.requested_at,
               'status', m.status,
               'budgetAfter', m.budget_after,
               'answer', m.answer,
               'doneAt', m.done_at)
      FROM lobby.promo_budget_move AS m WHERE m.id = p_id;
$$;

ALTER FUNCTION lobby.admin_promo_budget(timestamptz) OWNER TO admin_board_reader;
ALTER FUNCTION lobby.admin_promo_budget_moves(bigint, integer) OWNER TO admin_board_reader;
ALTER FUNCTION lobby.admin_promo_budget_move(bigint) OWNER TO admin_board_reader;

REVOKE ALL ON FUNCTION lobby.admin_promo_budget(timestamptz) FROM PUBLIC;
REVOKE ALL ON FUNCTION lobby.admin_promo_budget_moves(bigint, integer) FROM PUBLIC;
REVOKE ALL ON FUNCTION lobby.admin_promo_budget_move(bigint) FROM PUBLIC;

GRANT EXECUTE ON FUNCTION lobby.admin_promo_budget(timestamptz) TO backoffice_app;
GRANT EXECUTE ON FUNCTION lobby.admin_promo_budget_moves(bigint, integer) TO backoffice_app;
GRANT EXECUTE ON FUNCTION lobby.admin_promo_budget_move(bigint) TO backoffice_app;
