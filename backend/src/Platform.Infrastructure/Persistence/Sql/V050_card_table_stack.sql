-- The card tables' SECOND money model, the TABLE STACK (mua chip vào bàn) — docs/THIET-KE-VI-BAN.md, approved 2026-10-26.
-- First game: Liêng (gid 5, its own migration V060 writes its row here); later Poker and Xì Tố.
--
-- A player's chips are money in their table stack (ledger account kind 3, V002: never below 0, one per player): bought from
-- the main account (T1, transaction kind 24), held there across rounds, and cashed out to the main account when the sitting
-- ends (T4, kind 25). A round of this model posts NOTHING at its deal (T2: the round and each seat's chips at the deal are
-- written under the stacks' locks) and ONE transaction at its end (T3, kind 21: between the stacks of its seats and the
-- rake's pending account); its void moves no money. In the ledger its transactions name the round under reference kind 9
-- and the sitting under kind 10 (C#: LedgerReferenceKind) — never kind 3, so nothing of the hold model's compaction,
-- reconciliation and history ever meets a transaction of this model.
--
-- Live: columns with a constant default or none (no rewrite) and their checks added NOT VALID on the round tables — enforced
-- from now on, the rows already there validated by V059 in a transaction of its own, which reads them without stopping
-- their writers (docs/VAN-HANH.md, "Migration trên bảng lớn"; review rs-vb1, M1) —, a new small table, transaction kinds,
-- grants, trigger functions and three report functions replaced (CREATE OR REPLACE keeps owners and grants).

-- ---------------------------------------------------------------------------------------------------
-- Which money model a card game plays under, and every round under its game's
-- ---------------------------------------------------------------------------------------------------

-- 1 hold-per-round (Tiến Lên, Sâm, Phỏm, Mậu Binh) · 2 table stack (Liêng).
ALTER TABLE game.card_game
    ADD COLUMN money_model smallint NOT NULL DEFAULT 1 CONSTRAINT ck_card_game_money_model CHECK (money_model IN (1, 2));

-- What the round was dealt under, for good (the transition trigger below). Model 2: each seat's hold is ITS OWN chips at the
-- deal, at least the stake; the round's hold is the largest of them (so ck_card_round_hold and ck_card_round_money hold as
-- written: the rake's base within (dealt − 1) × the largest chips — the store's brake asks the exact Σ chips − least chips).
ALTER TABLE game.card_round
    ADD COLUMN money_model smallint NOT NULL DEFAULT 1;
ALTER TABLE game.card_round
    ADD CONSTRAINT ck_card_round_money_model CHECK (money_model IN (1, 2)) NOT VALID;

-- Model 2, settled: the seat's table stack right after the settlement — its chips at the deal and its net (the deferred
-- trigger below). NULL for every seat of a hold-per-round round, whose table stack is 0 after its settlement.
ALTER TABLE game.card_round_seat
    ADD COLUMN chips_after bigint;
ALTER TABLE game.card_round_seat
    ADD CONSTRAINT ck_card_round_seat_chips_after CHECK (chips_after IS NULL OR chips_after BETWEEN 0 AND 9007199254740991) NOT VALID;

-- A round is inserted under its game's model: a hold-per-round round of a stack game, or the reverse, is a fault of the
-- caller. Assert-only (CLAUDE.md §8).
CREATE FUNCTION game.card_round_assert_model() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NEW.money_model IS DISTINCT FROM (SELECT g.money_model FROM game.card_game AS g WHERE g.game_id = NEW.game_id) THEN
        RAISE EXCEPTION 'card round % of game % is dealt under money model %, which is not its game''s', NEW.id, NEW.game_id, NEW.money_model
            USING ERRCODE = 'GAM18';
    END IF;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_card_round_assert_model
    AFTER INSERT ON game.card_round
    FOR EACH ROW EXECUTE FUNCTION game.card_round_assert_model();

-- V013's transition trigger, with the money model among what a round was dealt under.
CREATE OR REPLACE FUNCTION game.card_round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 3, 4)) OR (OLD.status = 4 AND NEW.status = 3)) THEN
        RAISE EXCEPTION 'card round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM11';
    END IF;

    IF (NEW.id, NEW.table_id, NEW.game_id, NEW.host_slot, NEW.host_epoch, NEW.stake, NEW.hold, NEW.dealt, NEW.rake_bp,
        NEW.rules_version, NEW.parameters, NEW.held_at, NEW.hold_applied, NEW.money_model)
       IS DISTINCT FROM
       (OLD.id, OLD.table_id, OLD.game_id, OLD.host_slot, OLD.host_epoch, OLD.stake, OLD.hold, OLD.dealt, OLD.rake_bp,
        OLD.rules_version, OLD.parameters, OLD.held_at, OLD.hold_applied, OLD.money_model) THEN
        RAISE EXCEPTION 'card round % keeps what it was dealt under: its table, its host, its stake, its hold, its seats, its rate, its rules, its parameters and its money model', OLD.id
            USING ERRCODE = 'GAM12';
    END IF;

    -- Who voided a round by hand, and why, is written by the move to "voided", and by nothing else.
    IF (NEW.voided_by, NEW.void_note) IS DISTINCT FROM (OLD.voided_by, OLD.void_note) AND NOT (NEW.status = 3 AND OLD.status IN (1, 4)) THEN
        RAISE EXCEPTION 'card round % is given who voided it by its void alone', OLD.id
            USING ERRCODE = 'GAM12';
    END IF;

    -- The time a round was quarantined is written by the move to "quarantined", and kept by the void that may follow.
    IF NEW.quarantined_at IS DISTINCT FROM OLD.quarantined_at AND NOT (OLD.status = 1 AND NEW.status = 4) THEN
        RAISE EXCEPTION 'card round % is given its quarantine time by the move to "quarantined" alone', OLD.id
            USING ERRCODE = 'GAM12';
    END IF;

    RETURN NEW;
END
$$;

-- V013's seats-at-insert check: no more seats than the deal named, and each holds what its model says — the round's hold
-- (model 1); its own chips, from the stake up to the round's hold (model 2).
CREATE OR REPLACE FUNCTION game.card_round_seat_assert_insert() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    wrong record;
BEGIN
    FOR wrong IN
        SELECT r.id, r.dealt, r.hold, r.money_model, count(*) AS seats,
               count(*) FILTER (WHERE (r.money_model = 1 AND s.hold <> r.hold)
                                   OR (r.money_model = 2 AND (s.hold > r.hold OR s.hold < r.stake))) AS other_holds
          FROM game.card_round AS r
          JOIN game.card_round_seat AS s ON s.round_id = r.id
         WHERE r.id = ANY (ARRAY(SELECT DISTINCT w.round_id FROM written AS w))
         GROUP BY r.id, r.dealt, r.hold, r.money_model
        HAVING count(*) > r.dealt
            OR count(*) FILTER (WHERE (r.money_model = 1 AND s.hold <> r.hold)
                                   OR (r.money_model = 2 AND (s.hold > r.hold OR s.hold < r.stake))) > 0
    LOOP
        RAISE EXCEPTION 'card round % (money model %) was dealt to % seats holding % (at most, for model 2): it has % seats, % of them holding another amount',
                        wrong.id, wrong.money_model, wrong.dealt, wrong.hold, wrong.seats, wrong.other_holds
            USING ERRCODE = 'GAM14';
    END LOOP;

    RETURN NULL;
END
$$;

-- V013's deferred check, at the COMMIT of the round's deal: exactly the seats the deal named — and, model 2, the round's
-- hold IS the largest chips of its seats (not a number above every seat's).
CREATE OR REPLACE FUNCTION game.card_round_assert_seats() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    seats bigint;
    most  bigint;
BEGIN
    SELECT count(*), max(s.hold) INTO seats, most FROM game.card_round_seat AS s WHERE s.round_id = NEW.id;
    IF seats <> NEW.dealt THEN
        RAISE EXCEPTION 'card round % was dealt to % seats and has % seat rows', NEW.id, NEW.dealt, seats
            USING ERRCODE = 'GAM14';
    END IF;

    IF NEW.money_model = 2 AND most IS DISTINCT FROM NEW.hold THEN
        RAISE EXCEPTION 'card round % (table stack) holds % and the largest chips of its seats are %', NEW.id, NEW.hold, most
            USING ERRCODE = 'GAM14';
    END IF;

    RETURN NULL;
END
$$;

-- V013's deferred check of a settled round: every seat has its result — and its chips after it as its model says: none
-- (model 1), its chips at the deal and its net (model 2).
CREATE OR REPLACE FUNCTION game.card_round_assert_settled() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    missing bigint;
    wrong   bigint;
BEGIN
    SELECT count(*) FILTER (WHERE s.net IS NULL),
           count(*) FILTER (WHERE s.net IS NOT NULL
                              AND ((NEW.money_model = 1 AND s.chips_after IS NOT NULL)
                                   OR (NEW.money_model = 2 AND s.chips_after IS DISTINCT FROM s.hold + s.net)))
      INTO missing, wrong
      FROM game.card_round_seat AS s
     WHERE s.round_id = NEW.id;
    IF missing > 0 THEN
        RAISE EXCEPTION 'card round % is settled and % of its seats have no result', NEW.id, missing
            USING ERRCODE = 'GAM16';
    END IF;

    IF wrong > 0 THEN
        RAISE EXCEPTION 'card round % (money model %) is settled and % of its seats have chips after it its model does not allow', NEW.id, NEW.money_model, wrong
            USING ERRCODE = 'GAM16';
    END IF;

    RETURN NULL;
END
$$;

-- ---------------------------------------------------------------------------------------------------
-- The deal's intent (T2) and the buy-ins (T1)
-- ---------------------------------------------------------------------------------------------------

-- A model-2 deal posts nothing, so the ledger keeps no intent for its round id: its answer — applied or refused — keeps the
-- SHA-256 of what the deal stated. The same id asked again with the same intent is a replay (or its refusal again); with
-- another, a conflict — never a second round, nor another deal's refusal.
ALTER TABLE game.card_hold_answer
    ADD COLUMN intent bytea;
ALTER TABLE game.card_hold_answer
    ADD CONSTRAINT ck_card_hold_answer_intent CHECK (intent IS NULL OR length(intent) = 32) NOT VALID;

-- What became of buy-in n of a sitting — said once, for good, as the answer of a round id (card_hold_answer):
--   applied  the buy-in's ledger transaction committed (written in that transaction, claimed before any of its checks);
--   refused  it was examined and refused: no money moved, and n is SPENT. Every attempt of (sitting, n), whenever its
--            bytes reach the database, reads this refusal — an attempt the host gave up on a connection is executed when it
--            arrives, and would otherwise commit a buy-in its table took as refused (review of the frame, FM2-3).
-- With the SHA-256 of what the buy-in stated: the same (sitting, n) asked with another intent is a conflict, never the old
-- answer (CLAUDE.md rule 3; review rs-vb1, L6).
-- The table counts its sittings' buy-ins in memory; a sitting is a row, a new sitting a new row, so (sitting, n) never
-- repeats across a restart (the lesson of the old system: a key holding a counter of the process, back at 1 after it).
CREATE TABLE game.card_buy_in (
    seat_row_id  bigint      NOT NULL REFERENCES game.card_seat (id),
    n            integer     NOT NULL,
    applied      boolean     NOT NULL,
    -- Refused: why (C#: BuyInRefusal).
    refusal      smallint,
    intent       bytea       NOT NULL,
    answered_at  timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY (seat_row_id, n),
    CONSTRAINT ck_card_buy_in_n CHECK (n >= 0),
    CONSTRAINT ck_card_buy_in_refusal CHECK (applied = (refusal IS NULL) AND (refusal IS NULL OR refusal BETWEEN 1 AND 99)),
    CONSTRAINT ck_card_buy_in_intent CHECK (length(intent) = 32)
);

INSERT INTO ledger.transaction_kind (code, name) VALUES (24, 'table_buy_in'), (25, 'table_cash_out');

-- ---------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: the new columns, and buy-ins answered once (no UPDATE, no DELETE).
-- ---------------------------------------------------------------------------------------------------

GRANT INSERT (money_model) ON game.card_round TO platform_app;
GRANT UPDATE (chips_after) ON game.card_round_seat TO platform_app;
GRANT INSERT (intent) ON game.card_hold_answer TO platform_app;
GRANT SELECT ON game.card_buy_in TO platform_app;
GRANT INSERT (seat_row_id, n, applied, refusal, intent) ON game.card_buy_in TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- Statistics and compaction keep to the hold-per-round model (docs/THIET-KE-VI-BAN.md §11 Q-F: the table stack's history
-- and compaction come later). V024's definitions, every branch kept, with `r.money_model = 1` on the card branch: a round
-- of the table stack is never a position, never compactable, never overdue — and ledger.compact_rounds, which takes only
-- what ledger.compactable_rounds names, refuses it (LDG08).
-- 🔴 A later migration that replaces these must start from THESE definitions.
-- ---------------------------------------------------------------------------------------------------

CREATE OR REPLACE FUNCTION report.round_positions(p_from timestamptz, p_until timestamptz, p_players bigint[] DEFAULT NULL)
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
    -- Xoc Dia (V023): settled 3 (returned came back), voided 4 (the stake came back); no rake.
    SELECT p.player_id, r.game_id, 6::smallint, r.id, e.ended_at,
           (r.status = 3)::integer, (r.status = 4)::integer,
           p.stake,
           CASE WHEN r.status = 4 THEN p.stake ELSE 0 END,
           0::bigint,
           greatest(n.net, 0), greatest(-n.net, 0),
           0::bigint,
           0::bigint
      FROM game.xocdia_round AS r
     CROSS JOIN LATERAL (SELECT coalesce(r.settled_at, r.voided_at) AS ended_at) AS e
      JOIN game.xocdia_round_player AS p ON p.round_id = r.id
     CROSS JOIN LATERAL (SELECT CASE WHEN r.status = 3 THEN p.returned - p.stake ELSE 0 END AS net) AS n
     WHERE r.status IN (3, 4)
       AND coalesce(r.settled_at, r.voided_at) >= p_from AND coalesce(r.settled_at, r.voided_at) < p_until
       AND (p_players IS NULL OR p.player_id = ANY (p_players))
    UNION ALL
    -- Bau Cua (V021): settled 3 (returned came back), voided 4 (the stake came back); no rake.
    SELECT p.player_id, r.game_id, 7::smallint, r.id, e.ended_at,
           (r.status = 3)::integer, (r.status = 4)::integer,
           p.stake,
           CASE WHEN r.status = 4 THEN p.stake ELSE 0 END,
           0::bigint,
           greatest(n.net, 0), greatest(-n.net, 0),
           0::bigint,
           0::bigint
      FROM game.baucua_round AS r
     CROSS JOIN LATERAL (SELECT coalesce(r.settled_at, r.voided_at) AS ended_at) AS e
      JOIN game.baucua_round_player AS p ON p.round_id = r.id
     CROSS JOIN LATERAL (SELECT CASE WHEN r.status = 3 THEN p.returned - p.stake ELSE 0 END AS net) AS n
     WHERE r.status IN (3, 4)
       AND coalesce(r.settled_at, r.voided_at) >= p_from AND coalesce(r.settled_at, r.voided_at) < p_until
       AND (p_players IS NULL OR p.player_id = ANY (p_players))
    UNION ALL
    -- Card games of the hold-per-round model (V050): settled 2 (hold + net came back, the net after the seat's rake),
    -- voided 3 (the hold came back). The table stack's rounds are not here.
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
     WHERE r.status IN (2, 3) AND r.money_model = 1
       AND r.ended_at >= p_from AND r.ended_at < p_until
       AND (p_players IS NULL OR s.player_id = ANY (p_players))
$$;

CREATE OR REPLACE FUNCTION ledger.compactable_rounds(p_limit timestamptz)
    RETURNS TABLE (reference_kind smallint, round_id bigint, ended_at timestamptz)
    LANGUAGE sql
    STABLE
AS $$
    WITH lim AS (SELECT p_limit AS until),
    newest_round AS (SELECT n.game_id, max(n.sid) AS sid FROM game.round AS n GROUP BY n.game_id),
    newest_sicbo AS (SELECT n.game_id, max(n.gn) AS gn FROM game.sicbo_round AS n GROUP BY n.game_id),
    newest_xocdia AS (SELECT n.game_id, n.room, max(n.gn) AS gn FROM game.xocdia_round AS n GROUP BY n.game_id, n.room),
    newest_baucua AS (SELECT n.game_id, max(n.gn) AS gn FROM game.baucua_round AS n GROUP BY n.game_id),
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
    SELECT 6::smallint, r.id, coalesce(r.settled_at, r.voided_at)
      FROM lim, game.xocdia_round AS r
      JOIN newest_xocdia AS m ON m.game_id = r.game_id AND m.room = r.room
     WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < lim.until AND r.gn < m.gn
    UNION ALL
    SELECT 7::smallint, r.id, coalesce(r.settled_at, r.voided_at)
      FROM lim, game.baucua_round AS r
      JOIN newest_baucua AS m ON m.game_id = r.game_id
     WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < lim.until AND r.gn < m.gn
    UNION ALL
    SELECT 3::smallint, r.id, r.ended_at
      FROM lim, game.card_round AS r
      JOIN newest_card AS m ON m.game_id = r.game_id
     WHERE r.status IN (2, 3) AND r.money_model = 1 AND r.ended_at < lim.until AND r.id < m.id
$$;

CREATE OR REPLACE FUNCTION ledger.overdue_rounds(p_limit timestamptz)
    RETURNS TABLE (reference_kind smallint, round_id bigint, ended_at timestamptz)
    LANGUAGE sql
    STABLE
AS $$
    WITH ended AS (
        SELECT 2::smallint AS kind, r.game_id, 0::smallint AS part, r.sid AS rank, r.id, coalesce(r.settled_at, r.voided_at) AS ended_at
          FROM game.round AS r
         WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < p_limit
        UNION ALL
        SELECT 5::smallint, r.game_id, 0::smallint, r.gn, r.id, coalesce(r.settled_at, r.voided_at)
          FROM game.sicbo_round AS r
         WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < p_limit
        UNION ALL
        SELECT 6::smallint, r.game_id, r.room, r.gn, r.id, coalesce(r.settled_at, r.voided_at)
          FROM game.xocdia_round AS r
         WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < p_limit
        UNION ALL
        SELECT 7::smallint, r.game_id, 0::smallint, r.gn, r.id, coalesce(r.settled_at, r.voided_at)
          FROM game.baucua_round AS r
         WHERE r.status IN (3, 4) AND coalesce(r.settled_at, r.voided_at) < p_limit
        UNION ALL
        SELECT 3::smallint, r.game_id, 0::smallint, r.id, r.id, r.ended_at
          FROM game.card_round AS r
         WHERE r.status IN (2, 3) AND r.money_model = 1 AND r.ended_at < p_limit
    ), last AS (
        SELECT e.kind, e.game_id, e.part, max(e.rank) AS rank FROM ended AS e GROUP BY e.kind, e.game_id, e.part
    )
    SELECT e.kind, e.id, e.ended_at
      FROM ended AS e
      JOIN last AS l ON l.kind = e.kind AND l.game_id = e.game_id AND l.part = e.part
     WHERE e.rank < l.rank
$$;
