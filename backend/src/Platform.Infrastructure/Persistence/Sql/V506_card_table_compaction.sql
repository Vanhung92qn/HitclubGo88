-- Data lifecycle, step 12 part (b) (docs/THIET-KE-P7B-BAN-BAI.md; the owner, 2026-11-25): P7b compacts the card tables by
-- CLOSED TABLE. A table closed more than 30 days ago goes whole — its rounds, its sittings, their buy-ins, the table, and
-- every ledger transaction that names those rounds (reference kind 9: a table-stack round's settlement) or those sittings
-- (reference kind 10: a buy-in, a cash-out) — in one database transaction, what left each account recorded first
-- (ledger.compaction_account), as ledger.compact_rounds does for a round. A table of the HOLD model goes once P7b has
-- compacted its rounds (they are kind 3, compact_rounds' own): its sittings and the table, no money of theirs left.
--
-- What must hold whatever the code does:
--   * a table goes only if it is a candidate NOW (ledger.compactable_card_tables, read again in the batch's own transaction,
--     after the caller named the tables):
--       1 closed before the run's limit, and 30 days back whatever the limit says (the hard floor, here in SQL);
--       2 every round of it ended (settled or voided) before that; a table of the hold model has no round left;
--       3 every sitting of it ended before that;
--       4 no sitting of it is its player's LAST — the cash-out of an ended sitting (EndedSittingSql), the sweep of stacks nobody
--         uses (StrandedSql), R1 and R4 all read the last sitting: it never goes — and a sitting of the same player came after
--         each one and began ledger.runtime_transaction_bound() ago or more. The cash-out of an ended sitting latches no table:
--         it applies only while its sitting is the last, as its own statement read it. A sitting that came after ends that;
--         one that began that long ago was committed before any cash-out still in flight could have read it (see the bound);
--         No ledger transaction of a sitting of it is younger than the limit either (a cash-out run long after its sitting
--         ended keeps its 30 days of detail);
--       5 no report (game.card_report: evidence, with its foreign key to the table) — a reported table stays whole;
--       7 every round of it is in the statistics: its end falls in a rolled-up day that has its table-stack supplement (V505);
--       and it is not the table of its game's newest round (P7b keeps every game's newest round: ClosedSwitchSql reads it);
--   * the batch's money is what its rows say, read in its transaction before anything goes (LDG08 otherwise, naming the table,
--     nothing compacted): the transactions that name its rounds and sittings are settlements (9) and buy-ins or cash-outs
--     (10) only, none under kind 3; each buy-in or cash-out moves its sitting's player's main account and own table stack, two
--     entries (M1); each settlement posts each seat's net on its player's stack and the round's rake on the pending rake
--     accounts, nothing else, and a round has one exactly when it is settled and moved a chip or took a rake (R2); every seat
--     of its rounds was dealt within a sitting of its player at the table; each sitting paid back what it bought and won, to
--     the coin — R3 without its grace: a sitting with no cash-out had nothing to pay back; on each player's table stack its
--     entries net to zero (CompactedTableStacksNetToZero), and on each player's main account to what its rounds' statistics
--     say, won − lost (N3);
--   * the batch records before it deletes, its record sums to zero, and every delete removes exactly what it counted: a row a
--     writer added after the count fails the batch, closed;
--   * nobody but ledger_compactor deletes: the runtime role EXECUTEs.
-- No row is locked but the run's: a closed table never opens again (V013), every writer that latches a table FOR SHARE (a
-- seat, a deal, a buy-in) wants it open, a round that ended stays ended, and the one writer that latches nothing — the
-- cash-out of an ended sitting — is held off by rule 4's bound. No ledger account is locked: no money that moves now waits
-- for a compaction.
--
-- Kept: every account (a table stack is a player's for good), the hold answers of the rounds (game.card_hold_answer, the
-- tombstone that refuses a deal sent again: THIET-KE-P7B §3), the rake collections, game.card_deal_rigging and the admin's
-- orders and watches (no foreign key, as for P7b's rounds).
--
-- A batch of tables is ledger.compaction_batch kind 10, with columns of its own: tables, first_table_id, last_table_id and
-- closed_from / closed_until name the tables and when they closed; rounds, first_round_id, last_round_id and ended_from /
-- ended_until keep their meaning — the batch's ROUNDS, none (0, NULLs) for tables of the hold model —, so that the newest
-- ended_until of every batch is still the newest round any batch removed (the reconciliation's N2 reads it so).
--
-- Live: columns added (no default: no rewrite) and checks replaced on a table of a few rows, grants, functions created.

ALTER TABLE ledger.compaction_batch
    ADD COLUMN tables         integer,
    ADD COLUMN first_table_id bigint,
    ADD COLUMN last_table_id  bigint,
    ADD COLUMN closed_from    timestamptz,
    ADD COLUMN closed_until   timestamptz,
    ALTER COLUMN first_round_id DROP NOT NULL,
    ALTER COLUMN last_round_id DROP NOT NULL,
    ALTER COLUMN ended_from DROP NOT NULL,
    ALTER COLUMN ended_until DROP NOT NULL,
    DROP CONSTRAINT ck_compaction_batch_kind,
    ADD CONSTRAINT ck_compaction_batch_kind CHECK (reference_kind IN (2, 3, 5, 6, 7, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 25, 26, 28, 29, 30, 32)),
    DROP CONSTRAINT ck_compaction_batch_counts,
    -- A batch of rounds: at least one, named, and no table. A batch of closed card tables (kind 10): at least one table,
    -- named, with when they closed; its rounds none (and nothing named) or named.
    ADD CONSTRAINT ck_compaction_batch_counts CHECK (
        transactions >= 0 AND escrow_entries BETWEEN 0 AND entries AND escrows >= 0
        AND CASE WHEN reference_kind = 10
                 THEN num_nonnulls(tables, first_table_id, last_table_id, closed_from, closed_until) = 5
                      AND tables >= 1 AND first_table_id <= last_table_id AND closed_from <= closed_until
                      AND escrows = 0 AND escrow_entries = 0 AND rounds >= 0
                      AND CASE WHEN rounds = 0
                               THEN num_nulls(first_round_id, last_round_id, ended_from, ended_until) = 4
                               ELSE num_nonnulls(first_round_id, last_round_id, ended_from, ended_until) = 4
                                    AND first_round_id <= last_round_id AND ended_from <= ended_until END
                 ELSE num_nonnulls(first_round_id, last_round_id, ended_from, ended_until) = 4
                      AND rounds >= 1 AND first_round_id <= last_round_id AND ended_from <= ended_until
                      AND num_nulls(tables, first_table_id, last_table_id, closed_from, closed_until) = 5
            END);

-- Exactly the columns the functions read; the rounds' and their seats' are V016's.
GRANT SELECT (id, game_id, status, closed_at), DELETE ON game.card_table TO ledger_compactor;
GRANT SELECT (id, table_id, player_id, seated_at, left_at), DELETE ON game.card_seat TO ledger_compactor;
GRANT SELECT (seat_row_id), DELETE ON game.card_buy_in TO ledger_compactor;
GRANT SELECT (table_id) ON game.card_report TO ledger_compactor;
GRANT SELECT (game_id, money_model) ON game.card_game TO ledger_compactor;

-- The longest a transaction of the runtime roles can still be running, with a wide margin: platform_app (V002) and
-- backoffice_app (V030) have statement_timeout = 30 s and idle_in_transaction_session_timeout = 30 s, and every money
-- transaction is a few statements — it ends within seconds of its first. The same bound as report.roll_up_day's grace after a
-- day's end (V016 writes it as a literal; LedgerCompactor.RollUpGrace in C#): what committed that long ago, no money
-- transaction still in flight began before. A test holds the four together.
CREATE FUNCTION ledger.runtime_transaction_bound()
    RETURNS interval
    LANGUAGE sql
    IMMUTABLE
    PARALLEL SAFE
AS $$
    SELECT interval '15 minutes'
$$;

-- The closed card tables a run whose limit is p_limit may compact (1 to 7 above), with when each closed. Its limit is never
-- past the statistics' horizon nor younger than 30 days, whatever p_limit says. SECURITY INVOKER, every name qualified, no SET
-- clause: the planner inlines it, and a batch's table ids reach the scan of the tables.
-- The tables first — closed before the limit, unreported: in steady state those held (last sittings, reports) and a day's —
-- then their rounds and sittings through game.card_round (table_id) and game.card_seat (table_id) (V507), each sitting's
-- probes through its player's sittings (ix_card_seat_player_sittings) and its transactions (ix_transaction_reference):
--   * rule 4: a sitting of the same player came after it, begun ledger.runtime_transaction_bound() ago or more;
--   * no ledger transaction of a sitting (reference 10) is younger than the limit — a cash-out posted long after its sitting
--     ended (a stranded stack an operator had to set right) keeps 30 days of detail like every other;
--   * rule 7: the rolled-up days follow one another from the first (V016, CompactionHorizonSql) — a round that ended between the
--     first day's start and the limit ended on a rolled-up day, supplemented unless among unsupplemented;
--   * the table of each table-stack game's newest round stays, as P7b keeps every game's newest round (V016): the notice of a
--     game closed by its switch for long (ClosedSwitchSql) looks for a round of the game.
-- lim is MATERIALIZED, worked out once: the compactor passes p_limit as ledger.compaction_limit(...), which the planner does not
-- inline (a sub-select in its body), and lim pulled up would call it again for every table, round and sitting it compares — at
-- 172,000 tables, 1.8 million buffer hits of 2.6 s (measured on pg-test).
CREATE FUNCTION ledger.compactable_card_tables(p_limit timestamptz)
    RETURNS TABLE (table_id bigint, game_id smallint, money_model smallint, closed_at timestamptz)
    LANGUAGE sql
    STABLE
AS $$
    WITH lim AS MATERIALIZED (
        SELECT least(p_limit, now() - interval '30 days',
                     coalesce((SELECT max(d.day_until) FROM report.rollup_day AS d), '-infinity'::timestamptz)) AS until,
               coalesce((SELECT min(d.day_from) FROM report.rollup_day AS d), 'infinity'::timestamptz) AS first_day
    ), unsupplemented AS MATERIALIZED (
        SELECT d.day_from, d.day_until
          FROM report.rollup_day AS d
         WHERE NOT EXISTS (SELECT 1 FROM report.rollup_supplement AS u WHERE u.business_day = d.business_day)
    ), newest AS MATERIALIZED (
        SELECT (SELECT r.table_id FROM game.card_round AS r WHERE r.game_id = g.game_id ORDER BY r.id DESC LIMIT 1) AS table_id
          FROM game.card_game AS g
         WHERE g.money_model = 2
    )
    SELECT t.id, t.game_id, g.money_model, t.closed_at
      FROM lim, game.card_table AS t
      JOIN game.card_game AS g ON g.game_id = t.game_id
     WHERE t.status = 2 AND t.closed_at < lim.until
       AND NOT EXISTS (SELECT 1 FROM game.card_report AS p WHERE p.table_id = t.id)
       AND NOT EXISTS (SELECT 1 FROM newest AS n WHERE n.table_id = t.id)
       AND NOT EXISTS (SELECT 1
                         FROM game.card_round AS r
                        WHERE r.table_id = t.id
                          AND (g.money_model = 1
                               OR r.status NOT IN (2, 3)
                               OR r.ended_at >= lim.until
                               OR r.ended_at < lim.first_day
                               OR EXISTS (SELECT 1 FROM unsupplemented AS x WHERE x.day_from <= r.ended_at AND x.day_until > r.ended_at)))
       AND NOT EXISTS (SELECT 1
                         FROM game.card_seat AS s
                        WHERE s.table_id = t.id
                          AND (s.left_at IS NULL
                               OR s.left_at >= lim.until
                               OR NOT EXISTS (SELECT 1
                                                FROM game.card_seat AS later
                                               WHERE later.player_id = s.player_id AND later.id > s.id
                                                 AND later.seated_at <= now() - ledger.runtime_transaction_bound())
                               OR EXISTS (SELECT 1
                                            FROM ledger.transaction AS x
                                           WHERE x.reference_kind = 10 AND x.reference_id = s.id AND x.created_at >= lim.until)))
$$;

-- Compacts the closed card tables p_table_ids for run p_run: checks them, records what leaves each account, then deletes
-- their ledger transactions with their entries, their rounds with their seats, their sittings with their buy-ins, and the
-- tables — all or nothing. Returns the batch id. LDG07: what was asked is not allowed; LDG08: a table of the batch may not be
-- compacted, or its money is not what its rows say (the table is named) — nothing is compacted.
-- Its statements are planned for the arrays they get (force_custom_plan): a generic plan, after five calls on one connection,
-- would take every array for ten elements — and two of the statements join two of them.
CREATE FUNCTION ledger.compact_card_tables(p_run bigint, p_table_ids bigint[])
    RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
    SET plan_cache_mode = force_custom_plan
AS $$
DECLARE
    run            ledger.compaction_run;
    asked          integer := coalesce(cardinality(p_table_ids), 0);
    lim            timestamptz;
    allowed        bigint[];
    seat_ids       bigint[];
    round_ids      bigint[];
    bad            record;
    n_transactions integer;
    n_entries      integer;
    n_round_seats  integer;
    n_buy_ins      integer;
    first_round    bigint;
    last_round     bigint;
    ended_from     timestamptz;
    ended_until    timestamptz;
    closed_from    timestamptz;
    closed_until   timestamptz;
    game_rows      jsonb;
    batch          bigint;
    imbalance      numeric;
    recorded       bigint;
    deleted        integer;
BEGIN
    SELECT * INTO run FROM ledger.compaction_run AS r WHERE r.id = p_run FOR UPDATE;
    IF NOT FOUND OR run.finished_at IS NOT NULL THEN
        RAISE EXCEPTION 'compaction run % is not open', p_run USING ERRCODE = 'LDG07';
    END IF;

    IF asked NOT BETWEEN 1 AND 5000 OR (SELECT count(DISTINCT x) FROM unnest(p_table_ids) AS x) <> asked THEN
        RAISE EXCEPTION 'a batch of card tables is 1 to 5000 distinct tables (asked: %)', asked USING ERRCODE = 'LDG07';
    END IF;

    -- Every table asked is compactable now, as this transaction reads it — or nothing is done.
    lim := ledger.compaction_limit(run.cutoff);
    allowed := ARRAY(SELECT c.table_id FROM ledger.compactable_card_tables(lim) AS c WHERE c.table_id = ANY (p_table_ids));
    IF cardinality(allowed) <> asked THEN
        RAISE EXCEPTION 'batch of run %: % of the % card tables asked may not be compacted — table(s) %: not closed before the limit % and 30 days back, or with a round not ended or not counted in a supplemented day, a sitting open, ended since or the last of its player (or followed by a sitting begun less than % ago), a transaction of a sitting younger than the limit, a report, or the newest round of its game',
                        p_run, asked - cardinality(allowed), asked,
                        array_to_string(ARRAY(SELECT x FROM unnest(p_table_ids) AS x WHERE x <> ALL (allowed) ORDER BY x LIMIT 10), ', '),
                        lim, ledger.runtime_transaction_bound()
            USING ERRCODE = 'LDG08';
    END IF;

    seat_ids := ARRAY(SELECT s.id FROM game.card_seat AS s WHERE s.table_id = ANY (p_table_ids) ORDER BY s.id);
    round_ids := ARRAY(SELECT r.id FROM game.card_round AS r WHERE r.table_id = ANY (p_table_ids) ORDER BY r.id);

    -- The transactions that name them are a sitting's buy-ins and cash-out (10) and a round's settlement (9): nothing else is
    -- the tables' to take with them — a transaction of another kind, or one naming a round of theirs as the hold model's (3).
    SELECT t.id, t.kind, t.reference_kind, t.reference_id, coalesce(s.table_id, r.table_id) AS table_id INTO bad
      FROM ledger.transaction AS t
      LEFT JOIN game.card_seat AS s ON t.reference_kind = 10 AND s.id = t.reference_id
      LEFT JOIN game.card_round AS r ON t.reference_kind IN (3, 9) AND r.id = t.reference_id
     WHERE ((t.reference_kind = 10 AND t.reference_id = ANY (seat_ids))
            OR (t.reference_kind IN (3, 9) AND t.reference_id = ANY (round_ids)))
       AND NOT ((t.reference_kind = 10 AND t.kind IN (24, 25)) OR (t.reference_kind = 9 AND t.kind = 21))
     ORDER BY t.id
     LIMIT 1;
    IF FOUND THEN
        RAISE EXCEPTION 'batch of run %: table %: ledger transaction % (kind %, reference %) names its % %, which only a sitting''s buy-in or cash-out (reference 10) or a settlement between the stacks (reference 9) does; nothing is compacted',
                        p_run, bad.table_id, bad.id, bad.kind, bad.reference_kind, CASE bad.reference_kind WHEN 10 THEN 'sitting' ELSE 'round' END, bad.reference_id
            USING ERRCODE = 'LDG08';
    END IF;

    -- M1: a buy-in moves its sitting's player's main account to that player's own table stack, a cash-out the stack back —
    -- two entries, nothing else.
    SELECT t.id, t.kind, t.reference_id, s.player_id, s.table_id INTO bad
      FROM ledger.transaction AS t
      JOIN game.card_seat AS s ON s.id = t.reference_id
     WHERE t.reference_kind = 10 AND t.reference_id = ANY (seat_ids)
       AND NOT ((SELECT count(*) FROM ledger.entry AS x WHERE x.transaction_id = t.id) = 2
                AND EXISTS (SELECT 1
                              FROM ledger.entry AS m
                              JOIN ledger.account AS ma ON ma.id = m.account_id
                             WHERE m.transaction_id = t.id AND ma.kind = 1 AND ma.owner_id = s.player_id
                               AND sign(m.amount) = CASE t.kind WHEN 24 THEN -1 ELSE 1 END)
                AND EXISTS (SELECT 1
                              FROM ledger.entry AS v
                              JOIN ledger.account AS va ON va.id = v.account_id
                             WHERE v.transaction_id = t.id AND va.kind = 3 AND va.owner_id = s.player_id
                               AND sign(v.amount) = CASE t.kind WHEN 24 THEN 1 ELSE -1 END))
     ORDER BY t.id
     LIMIT 1;
    IF FOUND THEN
        RAISE EXCEPTION 'batch of run %: table %: ledger transaction % (kind %) of sitting %, of player %, is not two entries moving that player''s own main account and table stack; nothing is compacted',
                        p_run, bad.table_id, bad.id, bad.kind, bad.reference_id, bad.player_id
            USING ERRCODE = 'LDG08';
    END IF;

    -- R2: a round has one settlement exactly when it is settled and moved a chip or took a rake...
    SELECT r.id, r.table_id, r.status, x.settlements INTO bad
      FROM game.card_round AS r
     CROSS JOIN LATERAL (SELECT count(*) AS settlements
                           FROM ledger.transaction AS t
                          WHERE t.reference_kind = 9 AND t.reference_id = r.id) AS x
     WHERE r.id = ANY (round_ids)
       AND x.settlements <> (r.status = 2
                             AND (coalesce(r.rake, 0) <> 0
                                  OR EXISTS (SELECT 1 FROM game.card_round_seat AS s WHERE s.round_id = r.id AND s.net <> 0)))::integer
     ORDER BY r.id
     LIMIT 1;
    IF FOUND THEN
        RAISE EXCEPTION 'batch of run %: table %: round % (status %) has % settlements between the stacks, not the one it has when it is settled and moved a chip or took a rake (none otherwise); nothing is compacted',
                        p_run, bad.table_id, bad.id, bad.status, bad.settlements
            USING ERRCODE = 'LDG08';
    END IF;

    -- ... and it posted each seat's net on that seat's player's own stack, the round's rake on the pending rake accounts, and
    -- nothing else.
    SELECT r.id, r.table_id, t.id AS transaction_id INTO bad
      FROM game.card_round AS r
      JOIN ledger.transaction AS t ON t.reference_kind = 9 AND t.reference_id = r.id
     WHERE r.id = ANY (round_ids)
       AND (EXISTS (SELECT 1
                      FROM ledger.entry AS e
                      JOIN ledger.account AS a ON a.id = e.account_id
                     WHERE e.transaction_id = t.id
                       AND NOT (a.kind = 32
                                OR (a.kind = 3 AND a.asset = 1
                                    AND EXISTS (SELECT 1 FROM game.card_round_seat AS s
                                                 WHERE s.round_id = r.id AND s.player_id = a.owner_id AND s.net = e.amount))))
            OR EXISTS (SELECT 1
                         FROM game.card_round_seat AS s
                        WHERE s.round_id = r.id AND s.net <> 0
                          AND NOT EXISTS (SELECT 1
                                            FROM ledger.entry AS e
                                            JOIN ledger.account AS a ON a.id = e.account_id
                                           WHERE e.transaction_id = t.id AND a.kind = 3 AND a.asset = 1
                                             AND a.owner_id = s.player_id AND e.amount = s.net))
            OR coalesce((SELECT sum(e.amount)
                           FROM ledger.entry AS e
                           JOIN ledger.account AS a ON a.id = e.account_id AND a.kind = 32
                          WHERE e.transaction_id = t.id), 0) <> coalesce(r.rake, 0))
     ORDER BY r.id
     LIMIT 1;
    IF FOUND THEN
        RAISE EXCEPTION 'batch of run %: table %: the settlement % of round % does not post its seats'' nets on their stacks and its rake on the pending rake accounts, and nothing else; nothing is compacted',
                        p_run, bad.table_id, bad.transaction_id, bad.id
            USING ERRCODE = 'LDG08';
    END IF;

    -- Every seat of their rounds was dealt within a sitting of its player at the round's table: R3 below counts it there.
    SELECT r.id, r.table_id, x.player_id INTO bad
      FROM game.card_round AS r
      JOIN game.card_round_seat AS x ON x.round_id = r.id
     WHERE r.id = ANY (round_ids)
       AND NOT EXISTS (SELECT 1
                         FROM game.card_seat AS s
                        WHERE s.id = ANY (seat_ids) AND s.table_id = r.table_id AND s.player_id = x.player_id
                          AND r.held_at >= s.seated_at AND r.held_at <= s.left_at)
     ORDER BY r.id, x.player_id
     LIMIT 1;
    IF FOUND THEN
        RAISE EXCEPTION 'batch of run %: table %: round % dealt player % outside any sitting of that player at the table; nothing is compacted',
                        p_run, bad.table_id, bad.id, bad.player_id
            USING ERRCODE = 'LDG08';
    END IF;

    -- R3, without its grace: each sitting paid back what it bought and what its settled rounds gave it, to the coin. A sitting
    -- with no cash-out had nothing to pay back: a cash-out still to come is not this batch's to forget.
    SELECT m.id, m.table_id, m.player_id, m.bought, m.won, m.paid INTO bad
      FROM (SELECT st.id, st.table_id, st.player_id,
                   coalesce(tr.bought, 0) AS bought, coalesce(w.won, 0) AS won, coalesce(tr.paid, 0) AS paid
              FROM game.card_seat AS st
              LEFT JOIN (SELECT t.reference_id AS id, a.owner_id AS player_id,
                                coalesce(sum(e.amount) FILTER (WHERE t.kind = 24), 0) AS bought,
                                coalesce(-sum(e.amount) FILTER (WHERE t.kind = 25), 0) AS paid
                           FROM ledger.transaction AS t
                           JOIN ledger.entry AS e ON e.transaction_id = t.id
                           JOIN ledger.account AS a ON a.id = e.account_id AND a.kind = 3
                          WHERE t.reference_kind = 10 AND t.reference_id = ANY (seat_ids)
                          GROUP BY t.reference_id, a.owner_id) AS tr
                     ON tr.id = st.id AND tr.player_id = st.player_id
              LEFT JOIN (SELECT s.id, sum(seat.net) AS won
                           FROM game.card_seat AS s
                           JOIN game.card_round AS r ON r.table_id = s.table_id AND r.held_at >= s.seated_at AND r.held_at <= s.left_at
                           JOIN game.card_round_seat AS seat ON seat.round_id = r.id AND seat.player_id = s.player_id
                          WHERE s.id = ANY (seat_ids) AND r.id = ANY (round_ids) AND r.status = 2
                          GROUP BY s.id) AS w
                     ON w.id = st.id
             WHERE st.id = ANY (seat_ids)) AS m
     WHERE m.bought + m.won <> m.paid
     ORDER BY m.id
     LIMIT 1;
    IF FOUND THEN
        RAISE EXCEPTION 'batch of run %: table %: sitting % of player % bought % and won % in its rounds, and its cash-out paid back %: % is not accounted for; nothing is compacted',
                        p_run, bad.table_id, bad.id, bad.player_id, bad.bought, bad.won, bad.paid, bad.bought + bad.won - bad.paid
            USING ERRCODE = 'LDG08';
    END IF;

    -- What goes nets to zero on each player's table stack, game by game — and on its main account to what its rounds'
    -- statistics say (won − lost): the two identities the reconciliation holds the compacted part to, checked while the rows
    -- are here.
    SELECT x.* INTO bad
      FROM (
        WITH unit_tx AS (
            SELECT t.id, tb.game_id
              FROM ledger.transaction AS t
              JOIN game.card_seat AS s ON s.id = t.reference_id
              JOIN game.card_table AS tb ON tb.id = s.table_id
             WHERE t.reference_kind = 10 AND t.reference_id = ANY (seat_ids)
            UNION ALL
            SELECT t.id, r.game_id
              FROM ledger.transaction AS t
              JOIN game.card_round AS r ON r.id = t.reference_id
             WHERE t.reference_kind = 9 AND t.reference_id = ANY (round_ids)
        ), moved AS (
            SELECT a.owner_id AS player_id, u.game_id,
                   coalesce(sum(e.amount) FILTER (WHERE a.kind = 3), 0) AS stack,
                   coalesce(sum(e.amount) FILTER (WHERE a.kind = 1), 0) AS main
              FROM unit_tx AS u
              JOIN ledger.entry AS e ON e.transaction_id = u.id
              JOIN ledger.account AS a ON a.id = e.account_id AND a.kind IN (1, 3)
             GROUP BY a.owner_id, u.game_id
        ), said AS (
            SELECT p.player_id, p.game_id, sum(p.won - p.lost) AS net
              FROM report.stack_round_positions('-infinity'::timestamptz, 'infinity'::timestamptz) AS p
             WHERE p.round_id = ANY (round_ids)
             GROUP BY p.player_id, p.game_id
        )
        SELECT coalesce(o.player_id, s.player_id) AS player_id, coalesce(o.game_id, s.game_id) AS game_id,
               coalesce(o.stack, 0) AS stack, coalesce(o.main, 0) AS main, coalesce(s.net, 0) AS net
          FROM moved AS o
          FULL JOIN said AS s ON s.player_id = o.player_id AND s.game_id = o.game_id
         WHERE coalesce(o.stack, 0) <> 0 OR coalesce(o.main, 0) <> coalesce(s.net, 0)
         ORDER BY 1, 2
         LIMIT 1) AS x;
    IF FOUND THEN
        RAISE EXCEPTION 'batch of run %: table(s) %: player %, game %: what goes moved its table stack by % and its main account by %, its rounds'' statistics net %; nothing is compacted',
                        p_run,
                        array_to_string(ARRAY(SELECT DISTINCT s.table_id FROM game.card_seat AS s
                                               WHERE s.id = ANY (seat_ids) AND s.player_id = bad.player_id
                                               ORDER BY 1 LIMIT 10), ', '),
                        bad.player_id, bad.game_id, bad.stack, bad.main, bad.net
            USING ERRCODE = 'LDG08';
    END IF;

    -- What will go, counted before anything goes.
    SELECT count(*) INTO n_transactions
      FROM ledger.transaction AS t
     WHERE (t.reference_kind = 10 AND t.reference_id = ANY (seat_ids)) OR (t.reference_kind = 9 AND t.reference_id = ANY (round_ids));

    SELECT count(*) INTO n_entries
      FROM ledger.transaction AS t
      JOIN ledger.entry AS e ON e.transaction_id = t.id
     WHERE (t.reference_kind = 10 AND t.reference_id = ANY (seat_ids)) OR (t.reference_kind = 9 AND t.reference_id = ANY (round_ids));

    SELECT count(*) INTO n_round_seats FROM game.card_round_seat AS x WHERE x.round_id = ANY (round_ids);
    SELECT count(*) INTO n_buy_ins FROM game.card_buy_in AS x WHERE x.seat_row_id = ANY (seat_ids);

    SELECT min(r.id), max(r.id), min(r.ended_at), max(r.ended_at)
      INTO first_round, last_round, ended_from, ended_until
      FROM game.card_round AS r
     WHERE r.id = ANY (round_ids);

    SELECT min(t.closed_at), max(t.closed_at) INTO closed_from, closed_until
      FROM game.card_table AS t
     WHERE t.id = ANY (p_table_ids);

    game_rows := jsonb_build_object(
        'game.card_round_seat', n_round_seats,
        'game.card_round',      cardinality(round_ids),
        'game.card_buy_in',     n_buy_ins,
        'game.card_seat',       cardinality(seat_ids),
        'game.card_table',      asked);

    INSERT INTO ledger.compaction_batch (run_id, reference_kind, rounds, first_round_id, last_round_id, ended_from, ended_until,
                                         transactions, entries, escrow_entries, escrows, rows_deleted,
                                         tables, first_table_id, last_table_id, closed_from, closed_until)
    VALUES (p_run, 10, cardinality(round_ids), first_round, last_round, ended_from, ended_until,
            n_transactions, n_entries, 0, 0, game_rows,
            asked, (SELECT min(x) FROM unnest(p_table_ids) AS x), (SELECT max(x) FROM unnest(p_table_ids) AS x), closed_from, closed_until)
    RETURNING id INTO batch;

    -- What leaves each account, per game: the record that keeps balance = compacted + remaining entries.
    INSERT INTO ledger.compaction_account (batch_id, account_id, game_id, debited, credited, entries, first_seq, last_seq)
    SELECT batch, e.account_id, u.game_id,
           coalesce(sum(-e.amount) FILTER (WHERE e.amount < 0), 0),
           coalesce(sum(e.amount) FILTER (WHERE e.amount > 0), 0),
           count(*), min(e.account_seq), max(e.account_seq)
      FROM (SELECT t.id, tb.game_id
              FROM ledger.transaction AS t
              JOIN game.card_seat AS s ON s.id = t.reference_id
              JOIN game.card_table AS tb ON tb.id = s.table_id
             WHERE t.reference_kind = 10 AND t.reference_id = ANY (seat_ids)
            UNION ALL
            SELECT t.id, r.game_id
              FROM ledger.transaction AS t
              JOIN game.card_round AS r ON r.id = t.reference_id
             WHERE t.reference_kind = 9 AND t.reference_id = ANY (round_ids)) AS u
      JOIN ledger.entry AS e ON e.transaction_id = u.id
     GROUP BY e.account_id, u.game_id;

    -- Whole transactions sum to zero: what is recorded sums to zero too, and records every entry that goes.
    SELECT coalesce(sum(c.credited - c.debited), 0), coalesce(sum(c.entries), 0)
      INTO imbalance, recorded
      FROM ledger.compaction_account AS c
     WHERE c.batch_id = batch;
    IF imbalance <> 0 OR recorded <> n_entries THEN
        RAISE EXCEPTION 'batch % of run %: what it records sums to % (entries recorded % of %)', batch, p_run, imbalance, recorded, n_entries
            USING ERRCODE = 'LDG08';
    END IF;

    -- Then it goes, each delete exactly what was counted: the ledger's, the rounds (seats first), the sittings (buy-ins
    -- first), the tables. The rounds' hold answers stay.
    DELETE FROM ledger.entry AS e
     USING ledger.transaction AS t
     WHERE e.transaction_id = t.id
       AND ((t.reference_kind = 10 AND t.reference_id = ANY (seat_ids)) OR (t.reference_kind = 9 AND t.reference_id = ANY (round_ids)));
    GET DIAGNOSTICS deleted = ROW_COUNT;
    IF deleted <> n_entries THEN
        RAISE EXCEPTION 'batch % of run %: % entries deleted, % counted', batch, p_run, deleted, n_entries USING ERRCODE = 'LDG08';
    END IF;

    DELETE FROM ledger.transaction AS t
     WHERE (t.reference_kind = 10 AND t.reference_id = ANY (seat_ids)) OR (t.reference_kind = 9 AND t.reference_id = ANY (round_ids));
    GET DIAGNOSTICS deleted = ROW_COUNT;
    IF deleted <> n_transactions THEN
        RAISE EXCEPTION 'batch % of run %: % transactions deleted, % counted', batch, p_run, deleted, n_transactions USING ERRCODE = 'LDG08';
    END IF;

    DELETE FROM game.card_round_seat AS x WHERE x.round_id = ANY (round_ids);
    GET DIAGNOSTICS deleted = ROW_COUNT;
    IF deleted <> n_round_seats THEN
        RAISE EXCEPTION 'batch % of run %: % rows of game.card_round_seat deleted, % counted', batch, p_run, deleted, n_round_seats USING ERRCODE = 'LDG08';
    END IF;

    DELETE FROM game.card_round AS r WHERE r.id = ANY (round_ids);
    GET DIAGNOSTICS deleted = ROW_COUNT;
    IF deleted <> cardinality(round_ids) THEN
        RAISE EXCEPTION 'batch % of run %: % rows of game.card_round deleted, % counted', batch, p_run, deleted, cardinality(round_ids) USING ERRCODE = 'LDG08';
    END IF;

    DELETE FROM game.card_buy_in AS x WHERE x.seat_row_id = ANY (seat_ids);
    GET DIAGNOSTICS deleted = ROW_COUNT;
    IF deleted <> n_buy_ins THEN
        RAISE EXCEPTION 'batch % of run %: % rows of game.card_buy_in deleted, % counted', batch, p_run, deleted, n_buy_ins USING ERRCODE = 'LDG08';
    END IF;

    DELETE FROM game.card_seat AS s WHERE s.id = ANY (seat_ids);
    GET DIAGNOSTICS deleted = ROW_COUNT;
    IF deleted <> cardinality(seat_ids) THEN
        RAISE EXCEPTION 'batch % of run %: % rows of game.card_seat deleted, % counted', batch, p_run, deleted, cardinality(seat_ids) USING ERRCODE = 'LDG08';
    END IF;

    DELETE FROM game.card_table AS t WHERE t.id = ANY (p_table_ids);
    GET DIAGNOSTICS deleted = ROW_COUNT;
    IF deleted <> asked THEN
        RAISE EXCEPTION 'batch % of run %: % card tables deleted, % asked', batch, p_run, deleted, asked USING ERRCODE = 'LDG08';
    END IF;

    RETURN batch;
END
$$;

ALTER FUNCTION ledger.compact_card_tables(bigint, bigint[]) OWNER TO ledger_compactor;
REVOKE ALL ON FUNCTION ledger.compact_card_tables(bigint, bigint[]) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION ledger.compact_card_tables(bigint, bigint[]) TO platform_app;
