-- V813: a pop of HITCLUB's jackpot (V812) shared at Live Xóc Đĩa 2306 and Live Tài Xỉu 2305 (docs/THIET-KE-HU.md §13.10; the owner 2026-12-27:
-- a player's part is its stake on the popped gate ÷ everyone's there on our table × the jackpot). The house pays the players' shares as every
-- pop of the shared jackpot's (V031: game.jackpot_pop, game.jackpot_share, one ledger transfer keyed by the pop).
--
--   1. game.live_source_pay: from which of our rounds on a pop is shared, a game a row. 🔴 'infinity' — nothing is paid — until the database's
--      owner sets it: the runtime role reads it, no more. Set it to now(), never to the past: what the table showed of its guests is kept
--      from the close on, and a round before it has none.
--   2. game.live_source_pop_outcome: what came of a pop, decided once a round of the source's: shared (its game.jackpot_pop), or why not.
--   3. game.jackpot_pop.origin 3: the source's pop. One a round (ux_jackpot_pop_round) and one an outcome, however it was told; written only
--      for a pop the source told, on its gate, of its amount: what its history says, or — the pop known with the round's result, the history
--      minutes behind — the jackpot as it stood at the result of the round before, the number the whole table saw while betting. Measured
--      2026-12-27: round 1037321 paid 1,544,904,135, exactly round 1037320's.
--   4. What the table showed of its guests is kept at the close of a round with a player's bet, as the C5 tables' (V389, V434).
--   5. The board tells what came of each pop.
--
-- Live-safe (LiveMigration): two new tables; the CHECKs changed scan game.jackpot_pop (a few rows a day) and game.live_guest_close (empty but
-- for a round being decided) under their ALTER's lock; a colour before this version writes no origin 3, and its rows pass every check here.

CREATE TABLE game.live_source_pay (
    game_id smallint    PRIMARY KEY,
    since   timestamptz NOT NULL DEFAULT 'infinity',
    CONSTRAINT ck_live_source_pay_game CHECK (game_id IN (2305, 2306))
);

INSERT INTO game.live_source_pay (game_id) VALUES (2305), (2306);

GRANT SELECT ON game.live_source_pay TO platform_app, admin_board_reader;

CREATE TABLE game.live_source_pop_outcome (
    game_id      smallint    NOT NULL,
    session_id   bigint      NOT NULL,
    -- Our round on it (game.live_bet_round.id). No foreign key: the ledger's compaction takes the round in time.
    round_id     bigint      NOT NULL,
    -- Decided after our round had settled: the round's result told the table no pop.
    late         boolean     NOT NULL,
    -- Shared; or why not: 1 our round was refunded, 2 the gate is none of the game's, 3 no player of ours stood on it, 4 what the table showed of
    -- its guests there is not known, 5 the round popped the portal's own jackpot.
    pop_id       bigint      UNIQUE REFERENCES game.jackpot_pop (id),
    reason       smallint,
    decided_at   timestamptz NOT NULL DEFAULT clock_timestamp(),
    -- The players' shares: paid (the ledger has the transfer), or the last try and what stopped it.
    paid_at      timestamptz,
    pay_tried_at timestamptz,
    pay_error    text,
    PRIMARY KEY (game_id, session_id),
    CONSTRAINT fk_live_source_pop_outcome_pop FOREIGN KEY (game_id, session_id) REFERENCES game.live_source_pop (game_id, session_id),
    CONSTRAINT ck_live_source_pop_outcome_one CHECK ((pop_id IS NULL) = (reason IS NOT NULL)),
    CONSTRAINT ck_live_source_pop_outcome_reason CHECK (reason BETWEEN 1 AND 5),
    CONSTRAINT ck_live_source_pop_outcome_paid CHECK (pop_id IS NOT NULL OR (paid_at IS NULL AND pay_tried_at IS NULL AND pay_error IS NULL)),
    CONSTRAINT ck_live_source_pop_outcome_error CHECK (pay_error IS NULL OR (paid_at IS NULL AND pay_tried_at IS NOT NULL AND length(pay_error) <= 500))
);

CREATE INDEX ix_live_source_pop_outcome_owed ON game.live_source_pop_outcome (game_id, session_id) WHERE pop_id IS NOT NULL AND paid_at IS NULL;

-- Decided once, paid once. Assert only (CLAUDE.md §3.3).
CREATE FUNCTION game.live_source_pop_outcome_assert_once() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF OLD.paid_at IS NOT NULL
       OR (NEW.game_id, NEW.session_id, NEW.round_id, NEW.late, NEW.pop_id, NEW.reason, NEW.decided_at)
          IS DISTINCT FROM (OLD.game_id, OLD.session_id, OLD.round_id, OLD.late, OLD.pop_id, OLD.reason, OLD.decided_at) THEN
        RAISE EXCEPTION 'live source pop %/%: decided once, paid once', OLD.game_id, OLD.session_id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_live_source_pop_outcome_assert_once
    BEFORE UPDATE ON game.live_source_pop_outcome
    FOR EACH ROW EXECUTE FUNCTION game.live_source_pop_outcome_assert_once();

GRANT SELECT, INSERT, UPDATE (paid_at, pay_tried_at, pay_error) ON game.live_source_pop_outcome TO platform_app;
GRANT SELECT ON game.live_source_pop_outcome TO admin_board_reader;

ALTER TABLE game.jackpot_pop
    DROP CONSTRAINT ck_jackpot_pop_origin,
    DROP CONSTRAINT ck_jackpot_pop_rule_game,
    ADD CONSTRAINT ck_jackpot_pop_origin CHECK (origin IN (1, 2, 3)),
    ADD CONSTRAINT ck_jackpot_pop_rule_game CHECK (origin = 1 OR (origin = 2 AND game_id IN (100, 2009)) OR (origin = 3 AND game_id IN (2305, 2306)));

COMMENT ON COLUMN game.jackpot_pop.origin IS
    'Who popped it: 1 an operator''s ask (decided by its round''s close), 2 the game''s rule (born popped; V772), 3 the jackpot of the source the live table is played on (born popped; V813).';
COMMENT ON CONSTRAINT ck_jackpot_pop_rule_game ON game.jackpot_pop IS
    'A pop by the game''s rule (origin 2) is Tai Xiu''s (100) or Xoc Dia 2009''s Phoenix room''s; the source''s (origin 3) is 2305''s or 2306''s (V774, V803, V813).';

DROP TRIGGER trg_jackpot_pop_born_popped ON game.jackpot_pop;
CREATE TRIGGER trg_jackpot_pop_born_popped
    BEFORE INSERT ON game.jackpot_pop
    FOR EACH ROW
    WHEN (NEW.status = 2 AND NEW.origin NOT IN (2, 3))
    EXECUTE FUNCTION game.jackpot_pop_assert_born();

-- A pop of the source's is one it told, on a round of ours it is shared at. Assert only (CLAUDE.md §3.3).
CREATE FUNCTION game.jackpot_pop_assert_source() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT EXISTS (
        SELECT 1
          FROM game.live_source_pop AS s
          JOIN game.live_source_pay AS w ON w.game_id = s.game_id
          JOIN game.live_bet_round  AS r ON r.game_id = s.game_id AND r.session_id = s.session_id
         WHERE s.game_id = NEW.game_id AND s.session_id = NEW.gn AND s.gate = NEW.gate
           AND r.id = NEW.round_id AND r.status IN (2, 3) AND r.opens_at >= w.since
           AND NEW.amount = coalesce(s.amount, (SELECT l.jackpot_amount_at_result
                                                  FROM game.live_round AS l
                                                 WHERE l.game_id = s.game_id AND l.session_id = s.session_id - 1))) THEN
        RAISE EXCEPTION 'jackpot pop of game % round %: not one its source told', NEW.game_id, NEW.round_id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_jackpot_pop_of_source
    BEFORE INSERT ON game.jackpot_pop
    FOR EACH ROW
    WHEN (NEW.origin = 3)
    EXECUTE FUNCTION game.jackpot_pop_assert_source();

ALTER TABLE game.live_guest_close DROP CONSTRAINT ck_live_guest_close_game;
ALTER TABLE game.live_guest_close ADD CONSTRAINT ck_live_guest_close_game CHECK (game_id IN (305, 306, 324, 327, 329, 2305, 2306));

-- V812's, with what came of each of the source's pops; the asks are the operators' alone.
CREATE OR REPLACE FUNCTION game.live_jackpot_admin_table(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH live AS (
        SELECT r.id, r.session_id, r.status, r.opens_at, r.closes_at, r.closed_at, r.settled_at, r.voided_at, r.result_raw
          FROM game.live_bet_round AS r
         WHERE r.game_id = p_game_id
         ORDER BY r.id DESC
         LIMIT 1
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'round', (
            SELECT jsonb_build_object(
                       'gn', l.session_id, 'status', l.status, 'opensAt', l.opens_at, 'closesAt', l.closes_at, 'closedAt', l.closed_at,
                       'settledAt', l.settled_at, 'voidedAt', l.voided_at, 'result', l.result_raw)
              FROM live AS l
        ),
        'gates', coalesce((
            SELECT jsonb_agg(jsonb_build_object('gate', g.gate, 'stake', g.stake, 'players', g.players) ORDER BY g.gate)
              FROM (SELECT b.gate, sum(b.amount)::bigint AS stake, count(DISTINCT b.player_id) AS players
                      FROM game.live_bet AS b
                      JOIN live AS l ON l.id = b.round_id
                     GROUP BY b.gate) AS g
        ), '[]'::jsonb),
        'bettors', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', lp.player_id,
                       'name', p.display_name,
                       'username', p.username,
                       'stake', lp.stake,
                       'returned', lp.returned,
                       'gates', coalesce((
                           SELECT jsonb_agg(jsonb_build_object('gate', s.gate, 'stake', s.stake) ORDER BY s.gate)
                             FROM (SELECT b.gate, sum(b.amount)::bigint AS stake
                                     FROM game.live_bet AS b
                                    WHERE b.round_id = lp.round_id AND b.player_id = lp.player_id
                                    GROUP BY b.gate) AS s
                       ), '[]'::jsonb))
                   ORDER BY lp.stake DESC, lp.player_id)
              FROM game.live_bet_player AS lp
              JOIN live                 AS l ON l.id = lp.round_id
              JOIN identity.player      AS p ON p.id = lp.player_id
        ), '[]'::jsonb),
        'jackpot', (
            SELECT jsonb_build_object(
                       'amount', j.amount, 'seed', j.seed, 'contributionBps', j.contribution_bps, 'cap', j.cap,
                       'asks', coalesce((
                           SELECT jsonb_agg(jsonb_build_object(
                                      'id', a.id, 'gn', a.gn, 'gate', a.gate, 'status', a.status, 'askedBy', a.asked_by,
                                      'askedAt', a.asked_at, 'decidedAt', a.decided_at, 'reason', a.reason, 'amount', a.amount,
                                      'note', a.note, 'realShares', a.real_shares, 'realPaid', a.real_paid)
                                  ORDER BY a.id DESC)
                             FROM (
                               SELECT k.id, k.gn, k.gate, k.status, k.asked_by, k.asked_at, k.decided_at, k.reason, k.amount, k.note,
                                      (SELECT count(*) FROM game.jackpot_share AS s WHERE s.pop_id = k.id AND s.wallet) AS real_shares,
                                      (SELECT coalesce(sum(s.won), 0) FROM game.jackpot_share AS s WHERE s.pop_id = k.id AND s.wallet)::bigint AS real_paid
                                 FROM game.jackpot_pop AS k
                                WHERE k.game_id = p_game_id AND k.origin = 1
                                ORDER BY k.id DESC
                                LIMIT 10
                             ) AS a
                       ), '[]'::jsonb))
              FROM game.jackpot_pool AS j
             WHERE j.game_id = p_game_id
        ),
        'source', (
            SELECT jsonb_build_object(
                       'amount', x.amount,
                       -- From which of our rounds on a pop is shared; null while none is.
                       'paidSince', (SELECT nullif(w.since, 'infinity'::timestamptz) FROM game.live_source_pay AS w WHERE w.game_id = p_game_id),
                       'pops', coalesce((
                           SELECT jsonb_agg(jsonb_build_object(
                                      'gn', s.session_id, 'gate', s.gate, 'eid', s.eid, 'amount', s.amount, 'at', s.told_at, 'recordedAt', s.recorded_at,
                                      'otherEid', s.other_eid, 'otherAmount', s.other_amount,
                                      -- Our round on it, whether its pops are shared, and what came of this one.
                                      'round', r.status, 'due', coalesce(r.opens_at >= w.since, false),
                                      'reason', o.reason, 'late', o.late, 'shared', p.amount, 'players', v.players, 'won', v.won,
                                      'paidAt', o.paid_at, 'payError', o.pay_error)
                                  ORDER BY s.session_id DESC)
                             FROM (SELECT * FROM game.live_source_pop AS k WHERE k.game_id = p_game_id ORDER BY k.session_id DESC LIMIT 10) AS s
                             JOIN game.live_source_pay              AS w ON w.game_id = s.game_id
                             LEFT JOIN game.live_bet_round          AS r ON r.game_id = s.game_id AND r.session_id = s.session_id
                             LEFT JOIN game.live_source_pop_outcome AS o ON o.game_id = s.game_id AND o.session_id = s.session_id
                             LEFT JOIN game.jackpot_pop             AS p ON p.id = o.pop_id
                            CROSS JOIN LATERAL (SELECT count(*) AS players, coalesce(sum(h.won), 0)::bigint AS won
                                                  FROM game.jackpot_share AS h
                                                 WHERE h.pop_id = o.pop_id AND h.wallet) AS v
                       ), '[]'::jsonb))
              FROM (SELECT game.live_source_pool(p_game_id) AS amount) AS x
             WHERE x.amount IS NOT NULL
        )
    );
$$;
