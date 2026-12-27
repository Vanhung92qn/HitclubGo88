-- Sicbo Super, canonical id 3407 (3000 + 407, docs/cong/README.md §5): the generation-B clients' second Sicbo, bundle ktek_rng_3932,
-- scene R3932 on the cc30 socket of Hitclub and Go88 (docs/cong/go88/THIET-KE-SICBO-SUPER.md; ticket 37 of đợt 4; range V1005-V1014,
-- EF 2026122821xxxx).
--
-- Like Dragon (V1005) it brings no account kind, no reference kind and no round table of its own: the 52 gates, what each pays and how
-- a round settles are the family's (Games.Sicbo), every row of a round is already keyed by game_id, and the four places that count a
-- game's rounds already read Sicbo by game_id. What it DOES bring is one thing Dragon has not: "Tụ Phú Quý".
--
-- 🔴 Tụ Phú Quý (docs/cong/go88/THIET-KE-SICBO-SUPER.md §4, the former operator's own rules page content_bonus.png): when BETTING
-- CLOSES, each gate has its own chance of having its rate replaced by a higher one for that round. It is not the toad of 407
-- (game.sicbo_round.bonus_gate / bonus_multiplier): the toad is drawn with the dice at the open and lands on one winning gate, this is
-- drawn at the close, before anybody knows the result, and lands on any number of gates. So it needs rows, not a pair of columns.
--
-- game.sicbo_round_rich_gate holds them. A NEW TABLE rather than new columns on game.sicbo_round, which the lead asked for, because:
--   * it needs no backfill at all, which was the point of asking for nullable columns (V554's lesson, 2026-12-08: a backfill UPDATE on
--     a populated table fired a BEFORE UPDATE transition assert and killed the migrator);
--   * a round may raise up to 42 gates, so a pair of columns cannot hold it;
--   * every invariant the rules enforce in C# is then enforced here too, by CHECK and by key, not by convention (CLAUDE.md §3): a gate
--     once per round, a raise always above the gate's own rate, a "×2" badge that is exactly twice and a "×3" that is exactly three
--     times, and never a raise on "Cược một mặt" (gates 33-38), whose return is a ladder of three that one raised rate cannot say.
-- Rounds of 407 and 2407 simply have no rows here.
--
-- Live-safe: one new table, two inserted rows, and ledger.compact_rounds redefined behind the compactor's advisory lock (as V555)
-- so a run in progress finishes first. No lock any running round waits on.

-- ---------------------------------------------------------------------------------------------------
-- The gates Tụ Phú Quý raised, written in the transaction that closes the round and never touched again.
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.sicbo_round_rich_gate (
    round_id       bigint   NOT NULL REFERENCES game.sicbo_round (id),
    gate           smallint NOT NULL,
    -- The gate's own rate, so a frame and a settlement read the round's numbers and never the paytable of the day.
    normal_payout  smallint NOT NULL,
    -- The raised rate: what the client prints and what the bet gets back per coin.
    payout         smallint NOT NULL,
    -- The client's bonusType: 1 no badge, 2 "×2", 3 "×3" (GameDefine3932.js:236-240).
    badge          smallint NOT NULL,
    PRIMARY KEY (round_id, gate),
    CONSTRAINT ck_sicbo_round_rich_gate_gate CHECK (gate BETWEEN 1 AND 52),
    CONSTRAINT ck_sicbo_round_rich_gate_not_single_face CHECK (gate NOT BETWEEN 33 AND 38),
    CONSTRAINT ck_sicbo_round_rich_gate_normal CHECK (normal_payout BETWEEN 1 AND 181),
    CONSTRAINT ck_sicbo_round_rich_gate_badge CHECK (badge IN (1, 2, 3)),
    CONSTRAINT ck_sicbo_round_rich_gate_payout CHECK (
        payout > normal_payout
        AND (badge <> 2 OR payout = 2 * normal_payout)
        AND (badge <> 3 OR payout = 3 * normal_payout))
);

-- Written ONLY in the transaction that closes the round: the close moves the round to 2 first, so by the time this fires the round it
-- names is closed. The round is read FOR SHARE, the lock a bet batch takes on it, so a statement that slips in beside a close waits for
-- it and is then judged against the status the close left.
CREATE FUNCTION game.sicbo_assert_rich_gates_written_at_close() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seen record;
BEGIN
    FOR seen IN
        SELECT r.id, r.status
          FROM game.sicbo_round AS r
         WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w))
           FOR SHARE
    LOOP
        IF seen.status <> 2 THEN
            RAISE EXCEPTION 'sicbo round % is not being closed (status %): its rich gates are drawn once, at the close',
                            seen.id, seen.status
                USING ERRCODE = 'GAM03';
        END IF;
    END LOOP;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_sicbo_round_rich_gate_assert_insert_at_close
    AFTER INSERT ON game.sicbo_round_rich_gate
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.sicbo_assert_rich_gates_written_at_close();

-- And never rewritten: a round that is cut off mid-way comes back to the gates it drew. The runtime role has no UPDATE grant either;
-- this is the second lock on the same door. DELETE is NOT refused here, and the trigger must not refuse it: P7b deletes a round's
-- detail when the round passes 30 days (see the last section), and a BEFORE DELETE that always raises would stop the whole run. What
-- keeps a row safe from a delete is the privileges: of the roles, only ledger_compactor may, and only for what it compacts.
CREATE FUNCTION game.sicbo_rich_gate_never_changes() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    RAISE EXCEPTION 'a sicbo rich gate is written once, at the close: game.sicbo_round_rich_gate takes no %', lower(TG_OP)
        USING ERRCODE = 'GAM03';
END
$$;

CREATE TRIGGER trg_sicbo_round_rich_gate_never_changes
    BEFORE UPDATE ON game.sicbo_round_rich_gate
    FOR EACH ROW EXECUTE FUNCTION game.sicbo_rich_gate_never_changes();

-- ---------------------------------------------------------------------------------------------------
-- The game itself: its lease row and its switch, CLOSED. An operator opens it (game-switch 3407 open).
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.lease (game_id) VALUES (3407);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (3407, false, now(), 'migration V1009', 'Sicbo Super (gen-B 3932) is brought in closed: it opens with game-switch 3407 open');

-- ---------------------------------------------------------------------------------------------------
-- Privileges: the runtime role adds and reads, the admin pages read, P7b deletes. Nobody updates.
-- ---------------------------------------------------------------------------------------------------

GRANT SELECT ON game.sicbo_round_rich_gate TO platform_app;
GRANT INSERT (round_id, gate, normal_payout, payout, badge) ON game.sicbo_round_rich_gate TO platform_app;

-- The admin board reads a round's raised gates beside its gates (V301); it writes nothing.
GRANT SELECT ON game.sicbo_round_rich_gate TO admin_board_reader;

-- P7b: what a batch counts of the table (its rounds) and the delete itself, as V555 grants Lo De's set results.
GRANT SELECT (round_id), DELETE ON game.sicbo_round_rich_gate TO ledger_compactor;

-- ---------------------------------------------------------------------------------------------------
-- P7b takes the raised gates with their round.
--
-- game.sicbo_round_rich_gate names its round by a foreign key, and ledger.compact_rounds deletes a batch's rounds: a batch holding a
-- round with raised gates would be refused whole (23503) and rolled back, exactly as Lo De's set results stopped P7b for eleven
-- nights (V555). So a batch of kind 5 now counts and deletes them, in the loop that deletes a round's children before the round.
-- Nothing else of the function changes; a test reads the definition before this one and compares the two but for that one line.
--
-- Not while a compaction runs (as V555): the compactor's advisory lock, taken first, makes this wait for a run in progress and
-- refuses one that would start meanwhile, until this commits.
-- ---------------------------------------------------------------------------------------------------

SELECT pg_advisory_xact_lock(4850180330788967473);

CREATE OR REPLACE FUNCTION ledger.compact_rounds(p_run bigint, p_reference_kind smallint, p_round_ids bigint[])
    RETURNS bigint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    run            ledger.compaction_run;
    asked          integer := coalesce(cardinality(p_round_ids), 0);
    allowed        integer;
    escrow_kind    smallint := CASE p_reference_kind WHEN 2 THEN 20 WHEN 5 THEN 21 WHEN 6 THEN 22 WHEN 7 THEN 23 WHEN 12 THEN 25 WHEN 13 THEN 26 WHEN 16 THEN 29 WHEN 11 THEN 24 WHEN 14 THEN 27 WHEN 17 THEN 60 WHEN 18 THEN 61 WHEN 19 THEN 62 WHEN 20 THEN 63 WHEN 21 THEN 64 WHEN 22 THEN 65 WHEN 26 THEN 68 WHEN 23 THEN 66 WHEN 28 THEN 70 WHEN 29 THEN 71 WHEN 30 THEN 72 WHEN 32 THEN 73 END;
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

    IF p_reference_kind NOT IN (2, 3, 5, 6, 7, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 25, 26, 28, 29, 30, 32) OR asked NOT BETWEEN 1 AND 10000
       OR (SELECT count(DISTINCT x) FROM unnest(p_round_ids) AS x) <> asked THEN
        RAISE EXCEPTION 'a batch is 1 to 10000 distinct rounds of kind 2, 3, 5, 6, 7, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 25, 26, 28, 29, 30 or 32 (asked: % of kind %)', asked, p_reference_kind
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
    -- a void (card games, Chắn). Anything else that names the round is not the round's to take with it.
    SELECT t.reference_id AS round_id, t.id AS transaction_id, t.kind INTO bad
      FROM ledger.transaction AS t
     WHERE t.reference_kind = p_reference_kind AND t.reference_id = ANY (p_round_ids)
       AND t.kind <> ALL (CASE p_reference_kind WHEN 3 THEN ARRAY[23, 21, 22] WHEN 28 THEN ARRAY[23, 21, 22] ELSE ARRAY[20, 21, 22] END::smallint[])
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
                    SELECT r.id, r.game_id FROM game.xocdia_round AS r WHERE p_reference_kind = 6 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.baucua_round AS r WHERE p_reference_kind = 7 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.rongho_round AS r WHERE p_reference_kind = 12 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.baccarat_round AS r WHERE p_reference_kind = 11 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.blackjack_round AS r WHERE p_reference_kind = 14 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.trenduoi_session AS r WHERE p_reference_kind = 16 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.roulette_round AS r WHERE p_reference_kind = 17 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.aviator_round AS r WHERE p_reference_kind = 18 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.xeng_round AS r WHERE p_reference_kind = 22 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.sunrong_round AS r WHERE p_reference_kind = 20 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.xidach_round AS r WHERE p_reference_kind = 23 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.qilin_round AS r WHERE p_reference_kind = 26 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.coup_round AS r WHERE p_reference_kind = 29 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.keno_round AS r WHERE p_reference_kind = 21 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.lode_draw AS r WHERE p_reference_kind = 13 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.slot_spin AS r WHERE p_reference_kind = 15 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.slot_gamble AS r WHERE p_reference_kind = 19 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.cc30_slot_session AS r WHERE p_reference_kind = 25 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.chan_round AS r WHERE p_reference_kind = 28 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.banca_session AS r WHERE p_reference_kind = 30 AND r.id = ANY (p_round_ids)
                    UNION ALL
                    SELECT r.id, r.game_id FROM game.live_bet_round AS r WHERE p_reference_kind = 32 AND r.id = ANY (p_round_ids)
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
                   'game.crowd_chunk',  (SELECT count(*) FROM game.crowd_chunk AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.taixiu_md5_round', (SELECT count(*) FROM game.taixiu_md5_round AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 5 THEN
        SELECT jsonb_build_object(
                   'game.sicbo_bet',          (SELECT count(*) FROM game.sicbo_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sicbo_round_gate',   (SELECT count(*) FROM game.sicbo_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sicbo_round_player', (SELECT count(*) FROM game.sicbo_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sicbo_round_rich_gate', (SELECT count(*) FROM game.sicbo_round_rich_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sicbo_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 7 THEN
        SELECT jsonb_build_object(
                   'game.baucua_bet',          (SELECT count(*) FROM game.baucua_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.baucua_round_gate',   (SELECT count(*) FROM game.baucua_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.baucua_round_player', (SELECT count(*) FROM game.baucua_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.baucua_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 12 THEN
        SELECT jsonb_build_object(
                   'game.rongho_bet',          (SELECT count(*) FROM game.rongho_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.rongho_round_gate',   (SELECT count(*) FROM game.rongho_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.rongho_round_player', (SELECT count(*) FROM game.rongho_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.rongho_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 17 THEN
        SELECT jsonb_build_object(
                   'game.roulette_bet',          (SELECT count(*) FROM game.roulette_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.roulette_cancel',       (SELECT count(*) FROM game.roulette_cancel AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.roulette_round_gate',   (SELECT count(*) FROM game.roulette_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.roulette_round_player', (SELECT count(*) FROM game.roulette_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.roulette_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 11 THEN
        SELECT jsonb_build_object(
                   'game.baccarat_bet',          (SELECT count(*) FROM game.baccarat_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.baccarat_round_gate',   (SELECT count(*) FROM game.baccarat_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.baccarat_round_player', (SELECT count(*) FROM game.baccarat_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.baccarat_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 14 THEN
        SELECT jsonb_build_object(
                   'game.blackjack_hand',         (SELECT count(*) FROM game.blackjack_hand AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.blackjack_pair_bet',     (SELECT count(*) FROM game.blackjack_pair_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.blackjack_round_player', (SELECT count(*) FROM game.blackjack_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.blackjack_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 16 THEN
        SELECT jsonb_build_object(
                   'game.trenduoi_result_override', (SELECT count(*) FROM game.trenduoi_result_override AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.trenduoi_step',            (SELECT count(*) FROM game.trenduoi_step AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.trenduoi_session',         asked)
          INTO game_rows;
    ELSIF p_reference_kind = 18 THEN
        SELECT jsonb_build_object(
                   'game.aviator_bet',   (SELECT count(*) FROM game.aviator_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.aviator_round', asked)
          INTO game_rows;
    ELSIF p_reference_kind = 22 THEN
        SELECT jsonb_build_object(
                   'game.xeng_bet',          (SELECT count(*) FROM game.xeng_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xeng_round_gate',   (SELECT count(*) FROM game.xeng_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xeng_round_player', (SELECT count(*) FROM game.xeng_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xeng_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 20 THEN
        SELECT jsonb_build_object(
                   'game.sunrong_bet',          (SELECT count(*) FROM game.sunrong_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sunrong_round_gate',   (SELECT count(*) FROM game.sunrong_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sunrong_round_player', (SELECT count(*) FROM game.sunrong_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.sunrong_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 23 THEN
        SELECT jsonb_build_object(
                   'game.xidach_bet',          (SELECT count(*) FROM game.xidach_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xidach_guest_bet',    (SELECT count(*) FROM game.xidach_guest_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xidach_move',         (SELECT count(*) FROM game.xidach_move AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xidach_hand',         (SELECT count(*) FROM game.xidach_hand AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xidach_round_player', (SELECT count(*) FROM game.xidach_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xidach_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 26 THEN
        SELECT jsonb_build_object(
                   'game.qilin_bet',          (SELECT count(*) FROM game.qilin_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.qilin_round_gate',   (SELECT count(*) FROM game.qilin_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.qilin_round_player', (SELECT count(*) FROM game.qilin_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.qilin_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 29 THEN
        SELECT jsonb_build_object(
                   'game.coup_move',  (SELECT count(*) FROM game.coup_move AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.coup_round', asked)
          INTO game_rows;
    ELSIF p_reference_kind = 21 THEN
        SELECT jsonb_build_object(
                   'game.keno_bet',          (SELECT count(*) FROM game.keno_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.keno_ticket',       (SELECT count(*) FROM game.keno_ticket AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.keno_round_gate',   (SELECT count(*) FROM game.keno_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.keno_round_player', (SELECT count(*) FROM game.keno_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.keno_round',        asked)
          INTO game_rows;
    ELSIF p_reference_kind = 13 THEN
        SELECT jsonb_build_object(
                   'game.lode_result_override', (SELECT count(*) FROM game.lode_result_override AS x WHERE x.draw_id = ANY (p_round_ids)),
                   'game.lode_ticket',          (SELECT count(*) FROM game.lode_ticket AS x WHERE x.draw_id = ANY (p_round_ids)),
                   'game.lode_draw',            asked)
          INTO game_rows;
    ELSIF p_reference_kind = 15 THEN
        SELECT jsonb_build_object('game.slot_spin', asked) INTO game_rows;
    ELSIF p_reference_kind = 19 THEN
        SELECT jsonb_build_object(
                   'game.slot_gamble_step', (SELECT count(*) FROM game.slot_gamble_step AS x WHERE x.gamble_id = ANY (p_round_ids)),
                   'game.slot_gamble',      asked)
          INTO game_rows;
    ELSIF p_reference_kind = 25 THEN
        SELECT jsonb_build_object(
                   'game.cc30_slot_force',   (SELECT count(*) FROM game.cc30_slot_force AS x WHERE x.applied_session_id = ANY (p_round_ids)),
                   'game.cc30_slot_step',    (SELECT count(*) FROM game.cc30_slot_step AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.cc30_slot_session', asked)
          INTO game_rows;
    ELSIF p_reference_kind = 28 THEN
        SELECT jsonb_build_object(
                   'game.chan_move',       (SELECT count(*) FROM game.chan_move AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.chan_steer',      (SELECT count(*) FROM game.chan_steer AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.chan_round_seat', (SELECT count(*) FROM game.chan_round_seat AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.chan_round',      asked)
          INTO game_rows;
    ELSIF p_reference_kind = 30 THEN
        SELECT jsonb_build_object(
                   'game.banca_kill',    (SELECT count(*) FROM game.banca_kill AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_award',   (SELECT count(*) FROM game.banca_award AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_pop',     (SELECT count(*) FROM game.banca_pop AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_cannon_shot', (SELECT count(*) FROM game.banca_cannon_shot AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_cannon',  (SELECT count(*) FROM game.banca_cannon AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_bullet',  (SELECT count(*) FROM game.banca_bullet AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_batch',   (SELECT count(*) FROM game.banca_batch AS x WHERE x.session_id = ANY (p_round_ids)),
                   'game.banca_session', asked)
          INTO game_rows;
    ELSIF p_reference_kind = 32 THEN
        SELECT jsonb_build_object(
                   'game.live_bet',        (SELECT count(*) FROM game.live_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.live_bet_player', (SELECT count(*) FROM game.live_bet_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.live_bet_round',  asked)
          INTO game_rows;
    ELSIF p_reference_kind = 6 THEN
        SELECT jsonb_build_object(
                   'game.xocdia_bet',          (SELECT count(*) FROM game.xocdia_bet AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xocdia_round_gate',   (SELECT count(*) FROM game.xocdia_round_gate AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xocdia_round_player', (SELECT count(*) FROM game.xocdia_round_player AS x WHERE x.round_id = ANY (p_round_ids)),
                   'game.xocdia_round',        asked)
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
            SELECT r.id, r.game_id FROM game.xocdia_round AS r WHERE p_reference_kind = 6 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.baucua_round AS r WHERE p_reference_kind = 7 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.rongho_round AS r WHERE p_reference_kind = 12 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.baccarat_round AS r WHERE p_reference_kind = 11 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.blackjack_round AS r WHERE p_reference_kind = 14 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.trenduoi_session AS r WHERE p_reference_kind = 16 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.roulette_round AS r WHERE p_reference_kind = 17 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.aviator_round AS r WHERE p_reference_kind = 18 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.xeng_round AS r WHERE p_reference_kind = 22 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.sunrong_round AS r WHERE p_reference_kind = 20 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.xidach_round AS r WHERE p_reference_kind = 23 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.qilin_round AS r WHERE p_reference_kind = 26 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.coup_round AS r WHERE p_reference_kind = 29 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.keno_round AS r WHERE p_reference_kind = 21 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.lode_draw AS r WHERE p_reference_kind = 13 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.slot_spin AS r WHERE p_reference_kind = 15 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.slot_gamble AS r WHERE p_reference_kind = 19 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.cc30_slot_session AS r WHERE p_reference_kind = 25 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.chan_round AS r WHERE p_reference_kind = 28 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.banca_session AS r WHERE p_reference_kind = 30 AND r.id = ANY (p_round_ids)
            UNION ALL
            SELECT r.id, r.game_id FROM game.live_bet_round AS r WHERE p_reference_kind = 32 AND r.id = ANY (p_round_ids)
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

    -- pops kept (V509): begin
    -- What a jackpot history shows of the batch's pops, kept before their rows go (docs/THIET-KE-VONG-DOI-DU-LIEU.md §5.5): each
    -- family by the very condition its history picks the pops among its raw rows with (SlotHistoryStore: jackpot_won > 0,
    -- Cc30SlotHistoryStore: jackpot_tier IS NOT NULL, BanCaSessionStore: every row of game.banca_pop), at its source's own instant.
    -- A pop kept twice breaks its primary key: nothing of the batch is done.
    IF p_reference_kind = 15 THEN
        INSERT INTO game.slot_pop_kept (spin_id, game_id, player_id, stake, jackpot_won, symbols, created_at, batch_id)
        SELECT s.id, s.game_id, s.player_id, s.stake, s.jackpot_won, s.symbols, s.created_at, batch
          FROM game.slot_spin AS s
         WHERE s.id = ANY (p_round_ids) AND s.jackpot_won > 0;
    ELSIF p_reference_kind = 25 THEN
        INSERT INTO game.cc30_slot_pop_kept (session_id, version, game_id, player_id, total_bet, jackpot_tier, jackpot_won, boost, created_at, batch_id)
        SELECT t.session_id, t.version, s.game_id, s.player_id, s.total_bet, t.jackpot_tier, t.jackpot_won, t.boost, t.created_at, batch
          FROM game.cc30_slot_step AS t
          JOIN game.cc30_slot_session AS s ON s.id = t.session_id
         WHERE t.session_id = ANY (p_round_ids) AND t.jackpot_tier IS NOT NULL;
    ELSIF p_reference_kind = 30 THEN
        INSERT INTO game.banca_pop_kept (pop_id, game_id, room_kind, session_id, player_id, bet, cause, amount, popped_at, batch_id)
        SELECT p.id, p.game_id, p.room_kind, p.session_id, s.player_id, p.bet, p.cause, p.amount, p.popped_at, batch
          FROM game.banca_pop AS p
          JOIN game.banca_session AS s ON s.id = p.session_id
         WHERE p.session_id = ANY (p_round_ids);
    END IF;
    -- pops kept (V509): end

    -- Then it goes: the game's rows (children first), the ledger's, the escrows, the rounds. Each delete removes
    -- exactly what was counted.
    FOR game_table, counted IN
        SELECT k, v::integer
          FROM jsonb_each_text(game_rows) AS j(k, v)
         ORDER BY CASE k WHEN 'game.bet' THEN 1 WHEN 'game.sicbo_bet' THEN 1 WHEN 'game.card_round_seat' THEN 1
                         WHEN 'game.baucua_bet' THEN 1 WHEN 'game.xocdia_bet' THEN 1 WHEN 'game.rongho_bet' THEN 1
                         WHEN 'game.baccarat_bet' THEN 1
                         WHEN 'game.blackjack_hand' THEN 1 WHEN 'game.blackjack_pair_bet' THEN 1
                         WHEN 'game.blackjack_round_player' THEN 3
                         WHEN 'game.roulette_bet' THEN 1 WHEN 'game.roulette_cancel' THEN 2 WHEN 'game.roulette_round_gate' THEN 3 WHEN 'game.roulette_round_player' THEN 4
                         WHEN 'game.aviator_bet' THEN 1
                         WHEN 'game.xeng_bet' THEN 1 WHEN 'game.xeng_round_gate' THEN 2 WHEN 'game.xeng_round_player' THEN 3
                         WHEN 'game.sunrong_bet' THEN 1 WHEN 'game.sunrong_round_gate' THEN 2 WHEN 'game.sunrong_round_player' THEN 3
                         WHEN 'game.xidach_bet' THEN 1 WHEN 'game.xidach_guest_bet' THEN 1 WHEN 'game.xidach_move' THEN 1 WHEN 'game.xidach_hand' THEN 1 WHEN 'game.xidach_round_player' THEN 2
                         WHEN 'game.chan_move' THEN 1 WHEN 'game.chan_round_seat' THEN 1 WHEN 'game.chan_steer' THEN 1
                         WHEN 'game.qilin_bet' THEN 1 WHEN 'game.qilin_round_gate' THEN 2 WHEN 'game.qilin_round_player' THEN 3
                         WHEN 'game.coup_move' THEN 1
                         WHEN 'game.keno_bet' THEN 1 WHEN 'game.keno_ticket' THEN 2 WHEN 'game.keno_round_gate' THEN 3 WHEN 'game.keno_round_player' THEN 4
                         WHEN 'game.lode_ticket' THEN 1
                         WHEN 'game.cc30_slot_force' THEN 1 WHEN 'game.cc30_slot_step' THEN 2
                         WHEN 'game.banca_kill' THEN 1 WHEN 'game.banca_award' THEN 1 WHEN 'game.banca_cannon_shot' THEN 2 WHEN 'game.banca_cannon' THEN 3
                         WHEN 'game.banca_pop' THEN 4 WHEN 'game.banca_bullet' THEN 5 WHEN 'game.banca_batch' THEN 6
                         WHEN 'game.round_player' THEN 2 WHEN 'game.sicbo_round_gate' THEN 2 WHEN 'game.baucua_round_gate' THEN 2 WHEN 'game.xocdia_round_gate' THEN 2 WHEN 'game.rongho_round_gate' THEN 2 WHEN 'game.baccarat_round_gate' THEN 2
                         WHEN 'game.round_side' THEN 3 WHEN 'game.sicbo_round_player' THEN 3 WHEN 'game.baucua_round_player' THEN 3 WHEN 'game.xocdia_round_player' THEN 3 WHEN 'game.rongho_round_player' THEN 3 WHEN 'game.baccarat_round_player' THEN 3
                         WHEN 'game.live_bet' THEN 1 WHEN 'game.live_bet_player' THEN 2
                         WHEN 'game.crowd_chunk' THEN 4
                         ELSE 9 END
    LOOP
        IF game_table IN ('game.round', 'game.sicbo_round', 'game.baucua_round', 'game.xocdia_round', 'game.rongho_round', 'game.lode_draw', 'game.baccarat_round', 'game.blackjack_round', 'game.slot_spin', 'game.trenduoi_session', 'game.roulette_round', 'game.aviator_round', 'game.slot_gamble', 'game.keno_round', 'game.xeng_round', 'game.sunrong_round', 'game.qilin_round', 'game.coup_round', 'game.xidach_round', 'game.cc30_slot_session', 'game.chan_round', 'game.banca_session', 'game.live_bet_round', 'game.card_round') THEN
            CONTINUE;  -- the rounds go last, after the ledger
        END IF;

        -- A Lô Đề ticket and set result (V555) name their draw by draw_id, Trên Dưới's rows, a cc30 slot's steps and a Bắn Cá session's catches, awards,
        -- frog guns and their shots, pops, bullets and batches their session by session_id, a cc30 slot's applied orders theirs by applied_session_id, an X2's picks their
        -- gamble by gamble_id; every other child its round by round_id.
        EXECUTE format('DELETE FROM %s AS x WHERE x.%I = ANY ($1)', game_table,
                       CASE game_table WHEN 'game.lode_ticket' THEN 'draw_id' WHEN 'game.lode_result_override' THEN 'draw_id' WHEN 'game.trenduoi_step' THEN 'session_id' WHEN 'game.trenduoi_result_override' THEN 'session_id' WHEN 'game.slot_gamble_step' THEN 'gamble_id' WHEN 'game.cc30_slot_step' THEN 'session_id' WHEN 'game.cc30_slot_force' THEN 'applied_session_id' WHEN 'game.banca_kill' THEN 'session_id' WHEN 'game.banca_award' THEN 'session_id' WHEN 'game.banca_pop' THEN 'session_id' WHEN 'game.banca_cannon_shot' THEN 'session_id' WHEN 'game.banca_cannon' THEN 'session_id' WHEN 'game.banca_bullet' THEN 'session_id' WHEN 'game.banca_batch' THEN 'session_id' ELSE 'round_id' END)
            USING p_round_ids;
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
    ELSIF p_reference_kind = 7 THEN
        DELETE FROM game.baucua_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 6 THEN
        DELETE FROM game.xocdia_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 12 THEN
        DELETE FROM game.rongho_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 17 THEN
        DELETE FROM game.roulette_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 11 THEN
        DELETE FROM game.baccarat_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 14 THEN
        DELETE FROM game.blackjack_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 16 THEN
        DELETE FROM game.trenduoi_session AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 18 THEN
        DELETE FROM game.aviator_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 22 THEN
        DELETE FROM game.xeng_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 20 THEN
        DELETE FROM game.sunrong_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 23 THEN
        DELETE FROM game.xidach_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 26 THEN
        DELETE FROM game.qilin_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 29 THEN
        DELETE FROM game.coup_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 21 THEN
        DELETE FROM game.keno_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 13 THEN
        DELETE FROM game.lode_draw AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 15 THEN
        DELETE FROM game.slot_spin AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 25 THEN
        DELETE FROM game.cc30_slot_session AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 19 THEN
        DELETE FROM game.slot_gamble AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 28 THEN
        DELETE FROM game.chan_round AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 30 THEN
        DELETE FROM game.banca_session AS r WHERE r.id = ANY (p_round_ids);
    ELSIF p_reference_kind = 32 THEN
        DELETE FROM game.live_bet_round AS r WHERE r.id = ANY (p_round_ids);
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
