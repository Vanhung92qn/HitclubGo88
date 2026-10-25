-- Ledger compaction (docs/THIET-KE-P7B.md, approved 2026-10-13): whole ENDED rounds older than 30 days leave the database
-- with every ledger transaction that references them; what left each account is recorded; per player x game x day
-- statistics are rolled up first, under a horizon a reader can ask for.
--
-- What must hold whatever the code does (CLAUDE.md section 3):
--   * a compaction moves no balance: ledger.account is never written; per account, balance = what was compacted
--     (ledger.compaction_account: credited - debited) + the entries that remain                 (reconciliation)
--   * a batch is whole rounds and every transaction that references them, in ONE database transaction, and it records
--     before it deletes: each delete must remove exactly the rows it counted, every batch sums to zero, an escrow
--     account goes only empty and with all its entries                                   (ledger.compact_rounds)
--   * a batch takes only rounds whose money moved as their rows say — the reconciliation before a run checks an ENDED
--     round of Tài Xỉu or Sicbo through its settlement and void alone, and what is compacted can never be checked
--     again: no entry on coin_issuance, no transaction of a kind such a round never posts, and each player's main
--     account debited and credited exactly what the batch's positions say (the identity N3 checks afterwards)
--                                                                                          (ledger.compact_rounds)
--   * only rounds that ENDED (settled or voided), before the run's cut-off, before the statistics' horizon, and never
--     the newest round of a game; a cut-off younger than 30 days is refused        (ledger.compact_rounds, start)
--   * a day's statistics and the horizon that covers them commit together, contiguous, once     (report.roll_up_day)
--   * nobody but ledger_compactor can delete any of it: the runtime role only EXECUTEs the functions below, which
--     belong to that NOLOGIN role (the rule of V002's ledger_definer)                            (privileges)
-- Non-round transactions (coin issues, transfers, card rake collections) are never compacted: their idempotency keys stay.

-- ---------------------------------------------------------------------------------------------------
-- The role that owns compaction. Cluster-wide like V002's: attributes set unconditionally, memberships refused loudly.
-- ---------------------------------------------------------------------------------------------------

DO $$
DECLARE
    offending text;
BEGIN
    IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'ledger_compactor') THEN
        CREATE ROLE ledger_compactor;
    END IF;

    -- Both directions: a member of ledger_compactor would inherit DELETE on the ledger.
    SELECT string_agg(format('%s is a member of %s', m.member::regrole, m.roleid::regrole), '; ')
      INTO offending
      FROM pg_catalog.pg_auth_members AS m
     WHERE m.member = 'ledger_compactor'::regrole
        OR m.roleid = 'ledger_compactor'::regrole;

    IF offending IS NOT NULL THEN
        RAISE EXCEPTION 'ledger_compactor must not be a member of any role, nor have members: %', offending;
    END IF;
END
$$;

ALTER ROLE ledger_compactor NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT;

CREATE SCHEMA report;

GRANT USAGE ON SCHEMA report TO platform_app, ledger_compactor;
GRANT USAGE ON SCHEMA ledger, game TO ledger_compactor;

-- ---------------------------------------------------------------------------------------------------
-- Statistics: per player x game x business day (THIET-KE-P7B §6.2; columns approved by the VIP session 2026-10-13).
-- ---------------------------------------------------------------------------------------------------

-- One row a rolled-up business day, written once, in the transaction that writes the day's statistics. Its newest
-- day_until IS the horizon (report.horizon): every round that ended before it is in report.player_day, every round
-- that ended from it on is in the raw rows only.
CREATE TABLE report.rollup_day (
    business_day  date        PRIMARY KEY,
    -- The day's bounds as instants, given by BusinessCalendar (C#): SQL never converts a time zone (CLAUDE.md rule 14).
    day_from      timestamptz NOT NULL,
    day_until     timestamptz NOT NULL,
    -- Rows of report.player_day written for the day.
    positions     integer     NOT NULL,
    rolled_at     timestamptz NOT NULL DEFAULT clock_timestamp(),
    rolled_by     text        NOT NULL,
    CONSTRAINT uq_rollup_day_from UNIQUE (day_from),
    CONSTRAINT uq_rollup_day_until UNIQUE (day_until),
    CONSTRAINT ck_rollup_day_bounds CHECK (day_from < day_until AND day_until - day_from <= interval '25 hours'),
    CONSTRAINT ck_rollup_day_positions CHECK (positions >= 0),
    CONSTRAINT ck_rollup_day_by CHECK (length(btrim(rolled_by)) BETWEEN 1 AND 100)
);

-- What a player's ended rounds of one game came to on one business day — the day the ROUND ENDED (settled or voided),
-- as the daily ranking counts it. Each column is a sum over that player's rounds of that game ending that day:
--   rounds         rounds SETTLED with the player in them
--   voided_rounds  rounds VOIDED with the player in them (refunded in full)
--   staked         what left the player's main account into the round, voided rounds included: Tài Xỉu and Sicbo the
--                  bets; card games THE HOLD (the most a seat may lose), not a wager — the wager is table_stake
--   voided         the part of staked that voided rounds gave back
--   refunded       Tài Xỉu: what balancing gave back unmatched; 0 for every other game
--   won, lost      per ROUND, net = what came back to the main account - staked, then won = max(net, 0) and
--                  lost = max(-net, 0), summed separately — never collapsed into one net (the VIP side derives its
--                  net loss from both). Net is after rake. A voided round nets 0.
--   rake           the rake the PLAYER bore (Tài Xỉu: its position's rake; card games: its seat's rake). 0 for Sicbo,
--                  house-banked (its edge is in the odds): this is not "the house's take"
--   table_stake    card games: the table's stake of each settled round the player sat in (the wager); 0 for every
--                  other game
-- Bots and test accounts have their rows: readers filter by identity.player.kind / is_test_account.
-- Ledger identity, per player x game, checked by the reconciliation (N3) for the compacted part: the main account was
-- debited exactly staked and credited exactly staked + won - lost.
CREATE TABLE report.player_day (
    player_id      bigint   NOT NULL REFERENCES identity.player (id),
    game_id        smallint NOT NULL,
    business_day   date     NOT NULL,
    rounds         integer  NOT NULL,
    voided_rounds  integer  NOT NULL,
    staked         bigint   NOT NULL,
    voided         bigint   NOT NULL,
    refunded       bigint   NOT NULL,
    won            bigint   NOT NULL,
    lost           bigint   NOT NULL,
    rake           bigint   NOT NULL,
    table_stake    bigint   NOT NULL,
    PRIMARY KEY (player_id, game_id, business_day),
    -- Written before its day's row, in the same transaction (report.roll_up_day): checked at COMMIT.
    CONSTRAINT fk_player_day_day FOREIGN KEY (business_day) REFERENCES report.rollup_day (business_day)
        DEFERRABLE INITIALLY DEFERRED,
    CONSTRAINT ck_player_day_counts CHECK (rounds >= 0 AND voided_rounds >= 0 AND rounds + voided_rounds >= 1),
    CONSTRAINT ck_player_day_money CHECK (staked >= 0 AND voided BETWEEN 0 AND staked AND refunded BETWEEN 0 AND staked
                                          AND won >= 0 AND lost >= 0 AND rake >= 0 AND table_stake >= 0)
);

-- A day's rows: the roll-up's own check (N2) and a day's leaderboard.
CREATE INDEX ix_player_day_day ON report.player_day (business_day);

-- ---------------------------------------------------------------------------------------------------
-- The record of compaction: append-only (a run's finish is written once).
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE ledger.compaction_run (
    id               bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    started_at       timestamptz NOT NULL DEFAULT clock_timestamp(),
    started_by       text        NOT NULL,
    -- The start of the business day 30 days back (C#): no round that ended at or after it is compacted by this run.
    cutoff           timestamptz NOT NULL,
    finished_at      timestamptz,
    -- At the finish: every round that ended before it is compacted, but the newest round of each game.
    compacted_until  timestamptz,
    CONSTRAINT ck_compaction_run_by CHECK (length(btrim(started_by)) BETWEEN 1 AND 100),
    CONSTRAINT ck_compaction_run_finished CHECK ((finished_at IS NULL) = (compacted_until IS NULL) AND compacted_until <= cutoff)
);

CREATE TABLE ledger.compaction_batch (
    id              bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    run_id          bigint      NOT NULL REFERENCES ledger.compaction_run (id),
    -- The rounds' kind, as their transactions reference them: 2 Tài Xỉu (game.round), 3 card (game.card_round),
    -- 5 Sicbo (game.sicbo_round).
    reference_kind  smallint    NOT NULL,
    rounds          integer     NOT NULL,
    first_round_id  bigint      NOT NULL,
    last_round_id   bigint      NOT NULL,
    ended_from      timestamptz NOT NULL,
    ended_until     timestamptz NOT NULL,
    transactions    integer     NOT NULL,
    -- Every entry deleted; of them, those of the rounds' own escrow accounts (deleted with them, not in
    -- ledger.compaction_account: their entries sum to zero).
    entries         integer     NOT NULL,
    escrow_entries  integer     NOT NULL,
    escrows         integer     NOT NULL,
    -- Rows deleted per game table, counted before they were deleted.
    rows_deleted    jsonb       NOT NULL,
    compacted_at    timestamptz NOT NULL DEFAULT clock_timestamp(),
    CONSTRAINT ck_compaction_batch_kind CHECK (reference_kind IN (2, 3, 5)),
    CONSTRAINT ck_compaction_batch_counts CHECK (rounds >= 1 AND first_round_id <= last_round_id AND ended_from <= ended_until
                                                 AND transactions >= 0 AND escrow_entries BETWEEN 0 AND entries AND escrows >= 0)
);

-- Per batch, account and game: the entries the batch deleted from the account — what left it (debited, the sum of the
-- negative amounts as a positive number) and what reached it (credited). Never an escrow of the batch's own rounds.
CREATE TABLE ledger.compaction_account (
    batch_id    bigint   NOT NULL REFERENCES ledger.compaction_batch (id),
    account_id  bigint   NOT NULL REFERENCES ledger.account (id),
    game_id     smallint NOT NULL,
    debited     bigint   NOT NULL,
    credited    bigint   NOT NULL,
    entries     integer  NOT NULL,
    -- The lowest and highest positions (account_seq) of the deleted entries: what a restore drill reads the gaps by.
    first_seq   bigint   NOT NULL,
    last_seq    bigint   NOT NULL,
    PRIMARY KEY (batch_id, account_id, game_id),
    CONSTRAINT ck_compaction_account_amounts CHECK (debited >= 0 AND credited >= 0 AND entries >= 1
                                                    AND first_seq BETWEEN 1 AND last_seq)
);

-- An account's compacted part: what the reconciliation adds to its remaining entries.
CREATE INDEX ix_compaction_account_account ON ledger.compaction_account (account_id);

-- ---------------------------------------------------------------------------------------------------
-- Rounds by the time they ended: the roll-up reads a day of them, compaction the oldest.
-- ---------------------------------------------------------------------------------------------------

CREATE INDEX ix_round_ended ON game.round ((coalesce(settled_at, voided_at))) WHERE status IN (3, 4);
CREATE INDEX ix_sicbo_round_ended ON game.sicbo_round ((coalesce(settled_at, voided_at))) WHERE status IN (3, 4);
CREATE INDEX ix_card_round_ended ON game.card_round (ended_at) WHERE status IN (2, 3);

-- ---------------------------------------------------------------------------------------------------
-- Readers (SECURITY INVOKER: the caller's own rights; all of them read only).
-- ---------------------------------------------------------------------------------------------------

-- One row per player and ENDED round (settled or voided) of every game, whose end is in [p_from, p_until), and only
-- the players in p_players when it is given: what that round counts in report.player_day. The ONE place a game's rows
-- become statistics — the roll-up, the reconciliation and every reader go through it. Its columns are those of
-- report.player_day; a new game is one more branch here.
CREATE FUNCTION report.round_positions(p_from timestamptz, p_until timestamptz, p_players bigint[] DEFAULT NULL)
    RETURNS TABLE (player_id bigint, game_id smallint, reference_kind smallint, round_id bigint, ended_at timestamptz,
                   rounds integer, voided_rounds integer, staked bigint, voided bigint, refunded bigint,
                   won bigint, lost bigint, rake bigint, table_stake bigint)
    LANGUAGE sql
    STABLE
AS $$
    -- Tài Xỉu: settled 3 (refund + payout came back), voided 4 (the stake came back).
    SELECT p.player_id, r.game_id, 2::smallint, r.id, e.ended_at,
           (r.status = 3)::integer, (r.status = 4)::integer,
           p.stake,
           CASE WHEN r.status = 4 THEN p.stake ELSE 0 END,
           CASE WHEN r.status = 3 THEN p.refund ELSE 0 END,
           greatest(n.net, 0), greatest(-n.net, 0),
           CASE WHEN r.status = 3 THEN p.rake ELSE 0 END,
           0::bigint
      FROM game.round AS r
     CROSS JOIN LATERAL (SELECT coalesce(r.settled_at, r.voided_at) AS ended_at) AS e
      JOIN game.round_player AS p ON p.round_id = r.id
     CROSS JOIN LATERAL (SELECT CASE WHEN r.status = 3 THEN p.refund + p.payout - p.stake ELSE 0 END AS net) AS n
     WHERE r.status IN (3, 4)
       AND coalesce(r.settled_at, r.voided_at) >= p_from AND coalesce(r.settled_at, r.voided_at) < p_until
       AND (p_players IS NULL OR p.player_id = ANY (p_players))
    UNION ALL
    -- Sicbo: settled 3 (returned came back), voided 4 (the stake came back); no rake.
    SELECT p.player_id, r.game_id, 5::smallint, r.id, e.ended_at,
           (r.status = 3)::integer, (r.status = 4)::integer,
           p.stake,
           CASE WHEN r.status = 4 THEN p.stake ELSE 0 END,
           0::bigint,
           greatest(n.net, 0), greatest(-n.net, 0),
           0::bigint,
           0::bigint
      FROM game.sicbo_round AS r
     CROSS JOIN LATERAL (SELECT coalesce(r.settled_at, r.voided_at) AS ended_at) AS e
      JOIN game.sicbo_round_player AS p ON p.round_id = r.id
     CROSS JOIN LATERAL (SELECT CASE WHEN r.status = 3 THEN p.returned - p.stake ELSE 0 END AS net) AS n
     WHERE r.status IN (3, 4)
       AND coalesce(r.settled_at, r.voided_at) >= p_from AND coalesce(r.settled_at, r.voided_at) < p_until
       AND (p_players IS NULL OR p.player_id = ANY (p_players))
    UNION ALL
    -- Card games: settled 2 (hold + net came back, the net after the seat's rake), voided 3 (the hold came back).
    SELECT s.player_id, r.game_id, 3::smallint, r.id, r.ended_at,
           (r.status = 2)::integer, (r.status = 3)::integer,
           s.hold,
           CASE WHEN r.status = 3 THEN s.hold ELSE 0 END,
           0::bigint,
           greatest(n.net, 0), greatest(-n.net, 0),
           CASE WHEN r.status = 2 THEN s.rake ELSE 0 END,
           CASE WHEN r.status = 2 THEN r.stake ELSE 0 END
      FROM game.card_round AS r
      JOIN game.card_round_seat AS s ON s.round_id = r.id
     CROSS JOIN LATERAL (SELECT CASE WHEN r.status = 2 THEN s.net ELSE 0 END AS net) AS n
     WHERE r.status IN (2, 3)
       AND r.ended_at >= p_from AND r.ended_at < p_until
       AND (p_players IS NULL OR s.player_id = ANY (p_players))
$$;

-- Every player x game's sums over the rounds that ended in [p_from, p_until) — across ALL players: a leaderboard is
-- report.player_day up to the horizon plus this from the horizon on, grouped by player.
CREATE FUNCTION report.round_contributions(p_from timestamptz, p_until timestamptz)
    RETURNS TABLE (player_id bigint, game_id smallint, rounds bigint, voided_rounds bigint, staked bigint, voided bigint,
                   refunded bigint, won bigint, lost bigint, rake bigint, table_stake bigint)
    LANGUAGE sql
    STABLE
AS $$
    SELECT x.player_id, x.game_id,
           sum(x.rounds)::bigint, sum(x.voided_rounds)::bigint, sum(x.staked)::bigint, sum(x.voided)::bigint,
           sum(x.refunded)::bigint, sum(x.won)::bigint, sum(x.lost)::bigint, sum(x.rake)::bigint, sum(x.table_stake)::bigint
      FROM report.round_positions(p_from, p_until) AS x
     GROUP BY x.player_id, x.game_id
$$;

-- The horizon, as one row (NULLs before the first roll-up / compaction):
--   rolled_up_day    the newest business day in report.player_day
--   rolled_up_until  where it ends: rounds that ended before it are counted in report.player_day, from it on in the raw
--                    rows only — read raw rows by "ended at or after rolled_up_until", never by "still there"
--   compacted_until  the newest finished compaction's limit: every round that ended before it is gone, but the newest
--                    round of each game
CREATE FUNCTION report.horizon()
    RETURNS TABLE (rolled_up_day date, rolled_up_until timestamptz, compacted_until timestamptz)
    LANGUAGE sql
    STABLE
AS $$
    SELECT (SELECT max(d.business_day) FROM report.rollup_day AS d),
           (SELECT max(d.day_until) FROM report.rollup_day AS d),
           (SELECT max(r.compacted_until) FROM ledger.compaction_run AS r)
$$;

-- A player's whole history per game: report.player_day up to the horizon + the raw rows from it on, in ONE statement
-- (one snapshot: exact while a roll-up or a compaction runs).
CREATE FUNCTION report.player_lifetime(p_player bigint)
    RETURNS TABLE (game_id smallint, rounds bigint, voided_rounds bigint, staked bigint, voided bigint, refunded bigint,
                   won bigint, lost bigint, rake bigint, table_stake bigint)
    LANGUAGE sql
    STABLE
AS $$
    WITH h AS (SELECT coalesce(x.rolled_up_until, '-infinity'::timestamptz) AS until FROM report.horizon() AS x),
    parts AS (
        SELECT d.game_id, d.rounds, d.voided_rounds, d.staked, d.voided, d.refunded, d.won, d.lost, d.rake, d.table_stake
          FROM report.player_day AS d
         WHERE d.player_id = p_player
        UNION ALL
        SELECT p.game_id, p.rounds, p.voided_rounds, p.staked, p.voided, p.refunded, p.won, p.lost, p.rake, p.table_stake
          FROM h CROSS JOIN LATERAL report.round_positions(h.until, 'infinity'::timestamptz, ARRAY[p_player]) AS p
    )
    SELECT parts.game_id,
           sum(parts.rounds)::bigint, sum(parts.voided_rounds)::bigint, sum(parts.staked)::bigint, sum(parts.voided)::bigint,
           sum(parts.refunded)::bigint, sum(parts.won)::bigint, sum(parts.lost)::bigint, sum(parts.rake)::bigint,
           sum(parts.table_stake)::bigint
      FROM parts
     GROUP BY parts.game_id
     ORDER BY parts.game_id
$$;

-- ---------------------------------------------------------------------------------------------------
-- Writers (SECURITY DEFINER, owned by ledger_compactor). Each refuses with SQLSTATE LDG07 (what was asked is not
-- allowed) or LDG08 (a round of the batch may not be compacted) and changes nothing then.
-- ---------------------------------------------------------------------------------------------------

-- Rolls up business day p_day, bounded by the instants [p_from, p_until), in one transaction: its statistics and its
-- row in report.rollup_day — which moves the horizon. Once a day, contiguous; asked again with the same bounds it
-- returns NULL and writes nothing. Returns the rows written.
CREATE FUNCTION report.roll_up_day(p_day date, p_from timestamptz, p_until timestamptz, p_by text)
    RETURNS integer
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    done    report.rollup_day;
    newest  report.rollup_day;
    written integer;
BEGIN
    IF p_day IS NULL OR p_from IS NULL OR p_until IS NULL OR p_by IS NULL OR length(btrim(p_by)) NOT BETWEEN 1 AND 100 THEN
        RAISE EXCEPTION 'roll-up of day %: a day, its bounds and who asks are required', p_day USING ERRCODE = 'LDG07';
    END IF;

    -- A money transaction lives seconds (the runtime role's 30 s timeouts): a quarter of an hour after its end, a day
    -- takes no more rounds.
    IF p_until > clock_timestamp() - interval '15 minutes' THEN
        RAISE EXCEPTION 'roll-up of day %: it ends at %, which is not a quarter of an hour ago', p_day, p_until
            USING ERRCODE = 'LDG07';
    END IF;

    SELECT * INTO done FROM report.rollup_day AS d WHERE d.business_day = p_day;
    IF FOUND THEN
        IF (done.day_from, done.day_until) = (p_from, p_until) THEN
            RETURN NULL;
        END IF;

        RAISE EXCEPTION 'roll-up of day %: rolled up already as [%, %), not [%, %)', p_day, done.day_from, done.day_until, p_from, p_until
            USING ERRCODE = 'LDG07';
    END IF;

    SELECT * INTO newest FROM report.rollup_day AS d ORDER BY d.business_day DESC LIMIT 1;
    IF FOUND THEN
        IF p_day <> newest.business_day + 1 OR p_from <> newest.day_until THEN
            RAISE EXCEPTION 'roll-up of day %: the next day to roll up is the one after % (from %)', p_day, newest.business_day, newest.day_until
                USING ERRCODE = 'LDG07';
        END IF;
    ELSIF EXISTS (SELECT 1 FROM report.round_positions('-infinity'::timestamptz, p_from) AS x) THEN
        -- The first day: a round that ended before it would never be counted.
        RAISE EXCEPTION 'roll-up of day %: rounds ended before it, so it cannot be the first day rolled up', p_day
            USING ERRCODE = 'LDG07';
    END IF;

    INSERT INTO report.player_day (player_id, game_id, business_day, rounds, voided_rounds, staked, voided, refunded, won, lost,
                                   rake, table_stake)
    SELECT c.player_id, c.game_id, p_day, c.rounds, c.voided_rounds, c.staked, c.voided, c.refunded, c.won, c.lost, c.rake,
           c.table_stake
      FROM report.round_contributions(p_from, p_until) AS c;
    GET DIAGNOSTICS written = ROW_COUNT;

    INSERT INTO report.rollup_day (business_day, day_from, day_until, positions, rolled_by)
    VALUES (p_day, p_from, p_until, written, btrim(p_by));

    RETURN written;
END
$$;

-- Opens a compaction run. The cut-off is the start of the business day 30 days back (C#); one younger than 30 days is
-- refused: no caller, however broken, compacts a round that ended less than 30 x 24 hours ago.
CREATE FUNCTION ledger.start_compaction(p_by text, p_cutoff timestamptz)
    RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    run bigint;
BEGIN
    IF p_by IS NULL OR length(btrim(p_by)) NOT BETWEEN 1 AND 100 OR p_cutoff IS NULL THEN
        RAISE EXCEPTION 'a compaction run needs who asks and a cut-off' USING ERRCODE = 'LDG07';
    END IF;

    IF p_cutoff > clock_timestamp() - interval '30 days' THEN
        RAISE EXCEPTION 'a compaction keeps 30 days of detail: the cut-off % is younger than that', p_cutoff
            USING ERRCODE = 'LDG07';
    END IF;

    INSERT INTO ledger.compaction_run (started_by, cutoff) VALUES (btrim(p_by), p_cutoff) RETURNING id INTO run;
    RETURN run;
END
$$;

-- How far a run compacts: its cut-off, and never past the statistics' horizon (rounds are counted before they go).
-- This and the next are SECURITY INVOKER with every name qualified and no SET clause, so the planner can inline them
-- (a SET clause forbids it) and push a batch's round ids down to the indexes.
CREATE FUNCTION ledger.compaction_limit(p_cutoff timestamptz)
    RETURNS timestamptz
    LANGUAGE sql
    STABLE
AS $$
    SELECT least(p_cutoff, coalesce((SELECT h.rolled_up_until FROM report.horizon() AS h), '-infinity'::timestamptz))
$$;

-- The rounds that ended (settled or voided) before p_limit, but the newest round of each game: what a run whose limit
-- it is may compact (a run's limit: ledger.compaction_limit of its cut-off). reference_kind 2 Tài Xỉu, 5 Sicbo, 3 card
-- games.
CREATE FUNCTION ledger.compactable_rounds(p_limit timestamptz)
    RETURNS TABLE (reference_kind smallint, round_id bigint, ended_at timestamptz)
    LANGUAGE sql
    STABLE
AS $$
    WITH lim AS (SELECT p_limit AS until),
    newest_round AS (SELECT n.game_id, max(n.sid) AS sid FROM game.round AS n GROUP BY n.game_id),
    newest_sicbo AS (SELECT n.game_id, max(n.gn) AS gn FROM game.sicbo_round AS n GROUP BY n.game_id),
    newest_card AS (SELECT n.game_id, max(n.id) AS id FROM game.card_round AS n GROUP BY n.game_id)
    SELECT 2::smallint, r.id, coalesce(r.settled_at, r.voided_at)
      FROM lim, game.round AS r
      JOIN newest_round AS m ON m.game_id = r.game_id
     WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < lim.until AND r.sid < m.sid
    UNION ALL
    SELECT 5::smallint, r.id, coalesce(r.settled_at, r.voided_at)
      FROM lim, game.sicbo_round AS r
      JOIN newest_sicbo AS m ON m.game_id = r.game_id
     WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < lim.until AND r.gn < m.gn
    UNION ALL
    SELECT 3::smallint, r.id, r.ended_at
      FROM lim, game.card_round AS r
      JOIN newest_card AS m ON m.game_id = r.game_id
     WHERE r.status IN (2, 3) AND r.ended_at < lim.until AND r.id < m.id
$$;

-- The rounds a compaction to p_limit must have removed: ended before p_limit, with a NEWER round of the same game that
-- ended before p_limit too. Not "every round but the newest": the newest round of a game is kept, and when a game idle
-- for longer than the detail kept opens a round again, its kept round is no longer the newest — yet no run could have
-- removed it. A round that ends before a cut-off cannot appear after it (a round ends on the database's clock, now), so
-- what this returns for a finished run's limit is exactly what that run was due to remove.
CREATE FUNCTION ledger.overdue_rounds(p_limit timestamptz)
    RETURNS TABLE (reference_kind smallint, round_id bigint, ended_at timestamptz)
    LANGUAGE sql
    STABLE
AS $$
    WITH ended AS (
        SELECT 2::smallint AS kind, r.game_id, r.sid AS rank, r.id, coalesce(r.settled_at, r.voided_at) AS ended_at
          FROM game.round AS r
         WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < p_limit
        UNION ALL
        SELECT 5::smallint, r.game_id, r.gn, r.id, coalesce(r.settled_at, r.voided_at)
          FROM game.sicbo_round AS r
         WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < p_limit
        UNION ALL
        SELECT 3::smallint, r.game_id, r.id, r.id, r.ended_at
          FROM game.card_round AS r
         WHERE r.status IN (2, 3) AND r.ended_at < p_limit
    ), last AS (
        SELECT e.kind, e.game_id, max(e.rank) AS rank FROM ended AS e GROUP BY e.kind, e.game_id
    )
    SELECT e.kind, e.id, e.ended_at
      FROM ended AS e
      JOIN last AS l ON l.kind = e.kind AND l.game_id = e.game_id
     WHERE e.rank < l.rank
$$;

-- Compacts the rounds p_round_ids of one kind for run p_run: records what leaves each account, then deletes the rounds'
-- game rows, every ledger transaction that references them with its entries, and their escrow accounts — all or
-- nothing. Returns the batch id.
CREATE FUNCTION ledger.compact_rounds(p_run bigint, p_reference_kind smallint, p_round_ids bigint[])
    RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    run            ledger.compaction_run;
    asked          integer := coalesce(cardinality(p_round_ids), 0);
    allowed        integer;
    escrow_kind    smallint := CASE p_reference_kind WHEN 2 THEN 20 WHEN 5 THEN 21 END;
    bad_escrow     bigint;
    bad            record;
    n_transactions integer;
    n_entries      integer;
    n_escrow_entries integer;
    n_escrows      integer;
    first_round    bigint;
    last_round     bigint;
    ended_from     timestamptz;
    ended_until    timestamptz;
    game_rows      jsonb;
    batch          bigint;
    imbalance      numeric;
    recorded       bigint;
    deleted        integer;
    counted        integer;
    game_table     text;
BEGIN
    SELECT * INTO run FROM ledger.compaction_run AS r WHERE r.id = p_run FOR UPDATE;
    IF NOT FOUND OR run.finished_at IS NOT NULL THEN
        RAISE EXCEPTION 'compaction run % is not open', p_run USING ERRCODE = 'LDG07';
    END IF;

    IF p_reference_kind NOT IN (2, 3, 5) OR asked NOT BETWEEN 1 AND 10000
       OR (SELECT count(DISTINCT x) FROM unnest(p_round_ids) AS x) <> asked THEN
        RAISE EXCEPTION 'a batch is 1 to 10000 distinct rounds of kind 2, 3 or 5 (asked: % of kind %)', asked, p_reference_kind
            USING ERRCODE = 'LDG07';
    END IF;

    -- Every round asked is compactable now — or nothing is done.
    SELECT count(*), min(c.round_id), max(c.round_id), min(c.ended_at), max(c.ended_at)
      INTO allowed, first_round, last_round, ended_from, ended_until
      FROM ledger.compactable_rounds(ledger.compaction_limit(run.cutoff)) AS c
     WHERE c.reference_kind = p_reference_kind AND c.round_id = ANY (p_round_ids);
    IF allowed <> asked THEN
        RAISE EXCEPTION 'batch of run %: % of the % rounds of kind % asked may not be compacted (not ended, not before the limit %, or the newest of their game)',
                        p_run, asked - allowed, asked, p_reference_kind, ledger.compaction_limit(run.cutoff)
            USING ERRCODE = 'LDG08';
    END IF;

    -- A round's escrow goes with it only empty, and only with every entry it ever had among the batch's.
    IF escrow_kind IS NOT NULL THEN
        SELECT a.id INTO bad_escrow
          FROM ledger.account AS a
         WHERE a.kind = escrow_kind AND a.owner_id = ANY (p_round_ids)
           AND (a.balance <> 0
                OR EXISTS (SELECT 1
                             FROM ledger.entry AS e
                             JOIN ledger.transaction AS t ON t.id = e.transaction_id
                            WHERE e.account_id = a.id
                              -- coalesce: a transaction with no reference must count as another's, not vanish in a NULL.
                              AND NOT coalesce(t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids), false)))
         LIMIT 1;
        IF FOUND THEN
            RAISE EXCEPTION 'batch of run %: the escrow account % of its rounds is not empty, or has entries of other transactions', p_run, bad_escrow
                USING ERRCODE = 'LDG08';
        END IF;
    END IF;

    -- Coins minted against a round never go with it: minting stays recognisable (V002, coin_issue).
    SELECT t.reference_id AS round_id, t.id AS transaction_id INTO bad
      FROM ledger.transaction AS t
      JOIN ledger.entry AS e ON e.transaction_id = t.id
      JOIN ledger.account AS a ON a.id = e.account_id
     WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids) AND a.kind = 90
     ORDER BY t.reference_id, t.id
     LIMIT 1;
    IF FOUND THEN
        RAISE EXCEPTION 'batch of run %: round % has ledger transaction % with an entry on coin_issuance — coins minted against a round are never compacted; nothing is compacted',
                        p_run, bad.round_id, bad.transaction_id
            USING ERRCODE = 'LDG08';
    END IF;

    -- Only the kinds a round of this kind posts: a bet, a settlement and a void (Tài Xỉu, Sicbo); a hold, a settlement and
    -- a void (card games). Anything else that names the round is not the round's to take with it.
    SELECT t.reference_id AS round_id, t.id AS transaction_id, t.kind INTO bad
      FROM ledger.transaction AS t
     WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids)
       AND t.kind <> ALL (CASE p_reference_kind WHEN 3 THEN ARRAY[23, 21, 22] ELSE ARRAY[20, 21, 22] END::smallint[])
     ORDER BY t.reference_id, t.id
     LIMIT 1;
    IF FOUND THEN
        RAISE EXCEPTION 'batch of run %: round % has ledger transaction % of kind %, which a round of reference kind % never posts; nothing is compacted',
                        p_run, bad.round_id, bad.transaction_id, bad.kind, p_reference_kind
            USING ERRCODE = 'LDG08';
    END IF;

    -- Each player's main account moved exactly as the batch's positions say, game by game: debited what it staked,
    -- credited what came back (staked + won - lost) — the identity N3 checks over the compacted part, checked here
    -- while the rows to judge by are still there. A batch that passes this can never turn N3 red.
    SELECT x.* INTO bad
      FROM (
        WITH posted AS (
            SELECT a.owner_id AS player_id, g.game_id,
                   coalesce(sum(-e.amount) FILTER (WHERE e.amount < 0), 0) AS debited,
                   coalesce(sum(e.amount) FILTER (WHERE e.amount > 0), 0) AS credited,
                   array_agg(DISTINCT t.reference_id ORDER BY t.reference_id) AS rounds
              FROM ledger.transaction AS t
              JOIN (SELECT r.id, r.game_id FROM game.round AS r WHERE p_reference_kind = 2 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.sicbo_round AS r WHERE p_reference_kind = 5 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.card_round AS r WHERE p_reference_kind = 3 AND r.id = ANY (p_round_ids)) AS g
                ON g.id = t.reference_id
              JOIN ledger.entry AS e ON e.transaction_id = t.id
              JOIN ledger.account AS a ON a.id = e.account_id AND a.kind = 1
             WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids)
             GROUP BY a.owner_id, g.game_id
        ), said AS (
            SELECT p.player_id, p.game_id, sum(p.staked) AS staked, sum(p.staked + p.won - p.lost) AS returned,
                   array_agg(DISTINCT p.round_id ORDER BY p.round_id) AS rounds
              FROM report.round_positions('-infinity'::timestamptz, 'infinity'::timestamptz) AS p
             WHERE p.reference_kind = p_reference_kind AND p.round_id = ANY (p_round_ids)
             GROUP BY p.player_id, p.game_id
        )
        SELECT coalesce(o.player_id, s.player_id) AS player_id, coalesce(o.game_id, s.game_id) AS game_id,
               array_to_string(coalesce(o.rounds, s.rounds), ', ') AS rounds,
               coalesce(o.debited, 0) AS debited, coalesce(o.credited, 0) AS credited,
               coalesce(s.staked, 0) AS staked, coalesce(s.returned, 0) AS returned
          FROM posted AS o
          FULL JOIN said AS s ON s.player_id = o.player_id AND s.game_id = o.game_id
         WHERE coalesce(o.debited, 0) <> coalesce(s.staked, 0) OR coalesce(o.credited, 0) <> coalesce(s.returned, 0)
         ORDER BY 1, 2
         LIMIT 1) AS x;
    IF FOUND THEN
        RAISE EXCEPTION 'batch of run %: player %, game %, round(s) %: the rounds'' ledger transactions debited its main account % and credited it %, its positions say % staked and % returned — the money did not move as the rows say; nothing is compacted',
                        p_run, bad.player_id, bad.game_id, bad.rounds, bad.debited, bad.credited, bad.staked, bad.returned
            USING ERRCODE = 'LDG08';
    END IF;

    -- What will go, counted before anything goes.
    SELECT count(*) INTO n_transactions
      FROM ledger.transaction AS t
     WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids);

    SELECT count(*), count(*) FILTER (WHERE a.kind = escrow_kind AND a.owner_id = ANY (p_round_ids))
      INTO n_entries, n_escrow_entries
      FROM ledger.transaction AS t
      JOIN ledger.entry AS e ON e.transaction_id = t.id
      JOIN ledger.account AS a ON a.id = e.account_id
     WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids);

    SELECT count(*) INTO n_escrows
      FROM ledger.account AS a
     WHERE a.kind = escrow_kind AND a.owner_id = ANY (p_round_ids);

    IF p_reference_kind = 2 THEN
        SELECT jsonb_build_object(
                   'game.bet',          (SELECT count(*) FROM game.bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.round_player', (SELECT count(*) FROM game.round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.round_side',   (SELECT count(*) FROM game.round_side AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 5 THEN
        SELECT jsonb_build_object(
                   'game.sicbo_bet',          (SELECT count(*) FROM game.sicbo_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sicbo_round_gate',   (SELECT count(*) FROM game.sicbo_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sicbo_round_player', (SELECT count(*) FROM game.sicbo_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sicbo_round',        asked)
          INTO game_rows;
    ELSE
        SELECT jsonb_build_object(
                   'game.card_round_seat', (SELECT count(*) FROM game.card_round_seat AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.card_round',      asked)
          INTO game_rows;
    END IF;

    INSERT INTO ledger.compaction_batch (run_id, reference_kind, rounds, first_round_id, last_round_id, ended_from, ended_until,
                                         transactions, entries, escrow_entries, escrows, rows_deleted)
    VALUES (p_run, p_reference_kind, asked, first_round, last_round, ended_from, ended_until,
            n_transactions, n_entries, n_escrow_entries, n_escrows, game_rows)
    RETURNING id INTO batch;

    -- What leaves each account, per game: the record that keeps balance = compacted + remaining entries.
    INSERT INTO ledger.compaction_account (batch_id, account_id, game_id, debited, credited, entries, first_seq, last_seq)
    SELECT batch, e.account_id, g.game_id,
           coalesce(sum(-e.amount) FILTER (WHERE e.amount < 0), 0),
           coalesce(sum(e.amount) FILTER (WHERE e.amount > 0), 0),
           count(*), min(e.account_seq), max(e.account_seq)
      FROM ledger.transaction AS t
      JOIN (SELECT r.id, r.game_id FROM game.round AS r WHERE p_reference_kind = 2 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.sicbo_round AS r WHERE p_reference_kind = 5 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.card_round AS r WHERE p_reference_kind = 3 AND r.id = ANY (p_round_ids)) AS g
        ON g.id = t.reference_id
      JOIN ledger.entry AS e ON e.transaction_id = t.id
      JOIN ledger.account AS a ON a.id = e.account_id
     WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids)
       AND NOT (a.kind IS NOT DISTINCT FROM escrow_kind AND a.owner_id = ANY (p_round_ids))
     GROUP BY e.account_id, g.game_id;

    -- Whole transactions sum to zero and every escrow that goes is empty: what is recorded sums to zero too.
    SELECT coalesce(sum(c.credited - c.debited), 0), coalesce(sum(c.entries), 0)
      INTO imbalance, recorded
      FROM ledger.compaction_account AS c
     WHERE c.batch_id = batch;
    IF imbalance <> 0 OR recorded + n_escrow_entries <> n_entries THEN
        RAISE EXCEPTION 'batch % of run %: what it records sums to % (entries recorded % + escrow % of %)',
                        batch, p_run, imbalance, recorded, n_escrow_entries, n_entries
            USING ERRCODE = 'LDG08';
    END IF;

    -- Then it goes: the game's rows (children first), the ledger's, the escrows, the rounds. Each delete removes
    -- exactly what was counted.
    FOR game_table, counted IN
        SELECT k, v::integer
          FROM jsonb_each_text(game_rows) AS j(k, v)
         ORDER BY CASE k WHEN 'game.bet' THEN 1 WHEN 'game.sicbo_bet' THEN 1 WHEN 'game.card_round_seat' THEN 1
                         WHEN 'game.round_player' THEN 2 WHEN 'game.sicbo_round_gate' THEN 2
                         WHEN 'game.round_side' THEN 3 WHEN 'game.sicbo_round_player' THEN 3
                         ELSE 9 END
    LOOP
        IF game_table IN ('game.round', 'game.sicbo_round', 'game.card_round') THEN
            CONTINUE;  -- the rounds go last, after the ledger
        END IF;

        EXECUTE format('DELETE FROM %s AS x WHERE x.round_id = ANY ($1)', game_table) USING p_round_ids;
        GET DIAGNOSTICS deleted = ROW_COUNT;
        IF deleted <> counted THEN
            RAISE EXCEPTION 'batch % of run %: % rows of % deleted, % counted', batch, p_run, deleted, game_table, counted
                USING ERRCODE = 'LDG08';
        END IF;
    END LOOP;

    DELETE FROM ledger.entry AS e
     USING ledger.transaction AS t
     WHERE e.transaction_id = t.id AND t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids);
    GET DIAGNOSTICS deleted = ROW_COUNT;
    IF deleted <> n_entries THEN
        RAISE EXCEPTION 'batch % of run %: % entries deleted, % counted', batch, p_run, deleted, n_entries USING ERRCODE = 'LDG08';
    END IF;

    DELETE FROM ledger.transaction AS t WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids);
    GET DIAGNOSTICS deleted = ROW_COUNT;
    IF deleted <> n_transactions THEN
        RAISE EXCEPTION 'batch % of run %: % transactions deleted, % counted', batch, p_run, deleted, n_transactions USING ERRCODE = 'LDG08';
    END IF;

    IF escrow_kind IS NOT NULL THEN
        DELETE FROM ledger.account AS a WHERE a.kind = escrow_kind AND a.owner_id = ANY (p_round_ids);
        GET DIAGNOSTICS deleted = ROW_COUNT;
        IF deleted <> n_escrows THEN
            RAISE EXCEPTION 'batch % of run %: % escrow accounts deleted, % counted', batch, p_run, deleted, n_escrows USING ERRCODE = 'LDG08';
        END IF;
    END IF;

    IF p_reference_kind = 2 THEN
        DELETE FROM game.round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 5 THEN
        DELETE FROM game.sicbo_round AS r WHERE r.id = ANY (p_round_ids);
    ELSE
        -- Its hold's answer stays: the tombstone that refuses the round id to a hold sent again (THIET-KE-P7B §3).
        DELETE FROM game.card_round AS r WHERE r.id = ANY (p_round_ids);
    END IF;
    GET DIAGNOSTICS deleted = ROW_COUNT;
    IF deleted <> asked THEN
        RAISE EXCEPTION 'batch % of run %: % rounds deleted, % asked', batch, p_run, deleted, asked USING ERRCODE = 'LDG08';
    END IF;

    RETURN batch;
END
$$;

-- Finishes a run: only when nothing it may compact is left. Returns the limit everything below was compacted to.
CREATE FUNCTION ledger.finish_compaction(p_run bigint)
    RETURNS timestamptz
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    run   ledger.compaction_run;
    left_ integer;
    until timestamptz;
BEGIN
    SELECT * INTO run FROM ledger.compaction_run AS r WHERE r.id = p_run FOR UPDATE;
    IF NOT FOUND OR run.finished_at IS NOT NULL THEN
        RAISE EXCEPTION 'compaction run % is not open', p_run USING ERRCODE = 'LDG07';
    END IF;

    -- What it was due to remove (ledger.overdue_rounds), not what is compactable now: a game that opens a round during
    -- the run makes its kept round compactable — the next run's to take, not a reason to fail this one.
    SELECT count(*) INTO left_ FROM ledger.overdue_rounds(ledger.compaction_limit(run.cutoff));
    IF left_ > 0 THEN
        RAISE EXCEPTION 'compaction run % cannot finish: % rounds it was due to compact are left', p_run, left_ USING ERRCODE = 'LDG07';
    END IF;

    until := ledger.compaction_limit(run.cutoff);
    UPDATE ledger.compaction_run AS r SET finished_at = clock_timestamp(), compacted_until = until WHERE r.id = p_run;
    RETURN until;
END
$$;

-- Deletes every escrow account of a Tài Xỉu or Sicbo round that no longer exists, if it is empty and has never had an
-- entry: what a bet batch sent again after its round was compacted leaves (the round stores open a round's escrow before
-- its transaction, which the round's absence then refuses). One with money or an entry is a fault: it stays, and the
-- reconciliation reports it (NoRoundTransactionOutlivesItsRound). Returns how many it deleted.
CREATE FUNCTION ledger.sweep_orphan_escrows()
    RETURNS integer
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    swept integer;
BEGIN
    DELETE FROM ledger.account AS a
     WHERE ((a.kind = 20 AND NOT EXISTS (SELECT 1 FROM game.round AS r WHERE r.id = a.owner_id))
            OR (a.kind = 21 AND NOT EXISTS (SELECT 1 FROM game.sicbo_round AS r WHERE r.id = a.owner_id)))
       AND a.balance = 0 AND a.entry_seq = 0
       AND NOT EXISTS (SELECT 1 FROM ledger.entry AS e WHERE e.account_id = a.id);
    GET DIAGNOSTICS swept = ROW_COUNT;
    RETURN swept;
END
$$;

-- ---------------------------------------------------------------------------------------------------
-- Privileges. ledger_compactor: what its functions need, nothing more. The runtime role: read the record and the
-- statistics, EXECUTE the functions — never DELETE anything itself.
-- ---------------------------------------------------------------------------------------------------

GRANT SELECT ON ledger.transaction, ledger.entry, ledger.account TO ledger_compactor;
GRANT SELECT ON game.round, game.round_player, game.round_side, game.bet,
                game.sicbo_round, game.sicbo_round_player, game.sicbo_round_gate, game.sicbo_bet,
                game.card_round, game.card_round_seat TO ledger_compactor;
GRANT DELETE ON ledger.entry, ledger.transaction, ledger.account TO ledger_compactor;
GRANT DELETE ON game.round, game.round_player, game.round_side, game.bet,
                game.sicbo_round, game.sicbo_round_player, game.sicbo_round_gate, game.sicbo_bet,
                game.card_round, game.card_round_seat TO ledger_compactor;
GRANT SELECT, INSERT ON report.rollup_day, report.player_day TO ledger_compactor;
GRANT SELECT, INSERT ON ledger.compaction_run, ledger.compaction_batch, ledger.compaction_account TO ledger_compactor;
GRANT UPDATE (finished_at, compacted_until) ON ledger.compaction_run TO ledger_compactor;

ALTER FUNCTION report.roll_up_day(date, timestamptz, timestamptz, text) OWNER TO ledger_compactor;
ALTER FUNCTION ledger.start_compaction(text, timestamptz) OWNER TO ledger_compactor;
ALTER FUNCTION ledger.compact_rounds(bigint, smallint, bigint[]) OWNER TO ledger_compactor;
ALTER FUNCTION ledger.finish_compaction(bigint) OWNER TO ledger_compactor;
ALTER FUNCTION ledger.sweep_orphan_escrows() OWNER TO ledger_compactor;

REVOKE ALL ON FUNCTION report.roll_up_day(date, timestamptz, timestamptz, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION ledger.start_compaction(text, timestamptz) FROM PUBLIC;
REVOKE ALL ON FUNCTION ledger.compact_rounds(bigint, smallint, bigint[]) FROM PUBLIC;
REVOKE ALL ON FUNCTION ledger.finish_compaction(bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION ledger.sweep_orphan_escrows() FROM PUBLIC;

GRANT SELECT ON report.rollup_day, report.player_day TO platform_app;
GRANT SELECT ON ledger.compaction_run, ledger.compaction_batch, ledger.compaction_account TO platform_app;
GRANT EXECUTE ON FUNCTION report.roll_up_day(date, timestamptz, timestamptz, text) TO platform_app;
GRANT EXECUTE ON FUNCTION ledger.start_compaction(text, timestamptz) TO platform_app;
GRANT EXECUTE ON FUNCTION ledger.compact_rounds(bigint, smallint, bigint[]) TO platform_app;
GRANT EXECUTE ON FUNCTION ledger.finish_compaction(bigint) TO platform_app;
GRANT EXECUTE ON FUNCTION ledger.sweep_orphan_escrows() TO platform_app;
