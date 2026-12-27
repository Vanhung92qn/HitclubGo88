-- V812: Live Tài Xỉu 2305 and Live Xóc Đĩa 2306 show the jackpot of HITCLUB's own tables, the ones their rounds are read from (docs/THIET-KE-HU.md
-- §13.10; the owner 2026-12-27). Shown alone: nothing here pays, and no pop of the source is told at the table as a pop yet.
--
--   1. game.live_source_pop: the pops the source tells, one row a round, for ever, filled as they are told: the round's own result says that
--      it popped and, at Live Xóc Đĩa, on which gate; the amount comes minutes later, with the source's own history (its 15011 / 14011). The
--      gate and the amount are the source's word: they follow neither from the dice nor from the coins of the round, nor from the jackpot of
--      the round before. What is told once stands; a telling that differs is kept beside it, for the admin page.
--   2. game.live_source_pool(game): the source's jackpot as last told with a round (game.live_round, written once by the reader of the page),
--      or NULL while the source tells none: the table then keeps the portal's own jackpot, as before. One place answers it for the host, the
--      round's decision, the ask and the admin page.
--   3. The ask is refused 'source' while the table shows the source's jackpot; the board tells that jackpot and its newest pops.
--
-- Live-safe (LiveMigration): a new table, a new function, two functions replaced in place (owners and grants kept).

CREATE TABLE game.live_source_pop (
    game_id      smallint    NOT NULL,
    -- The dealer's round, as game.live_round.session_id. No foreign key: the source tells pops of rounds older than our rows.
    session_id   bigint      NOT NULL,
    -- The gate as the source numbers it, NULL while it has not told it; and as our rules do (LiveSourceGates), NULL for a number that is none
    -- of the game's too.
    eid          integer,
    gate         smallint,
    -- What popped, and when it was first told: NULL until the source's history has the round.
    amount       bigint,
    amount_told_at timestamptz,
    -- The source's own time of the pop (Vietnam's), the text it sends as it sends it: the pages print it so. NULL when it told none.
    told_at      text,
    recorded_at  timestamptz NOT NULL DEFAULT clock_timestamp(),
    -- The last telling that differed from the row.
    other_eid    integer,
    other_amount bigint,
    other_at     timestamptz,
    PRIMARY KEY (game_id, session_id),
    CONSTRAINT ck_live_source_pop_game CHECK (game_id IN (2305, 2306)),
    CONSTRAINT ck_live_source_pop_gate CHECK (gate IS NULL OR (eid IS NOT NULL AND gate BETWEEN 1 AND 7)),
    -- The clients count in JavaScript numbers (CLAUDE.md §3.2 rule 13).
    CONSTRAINT ck_live_source_pop_amount CHECK (amount BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_live_source_pop_amount_told CHECK ((amount IS NULL) = (amount_told_at IS NULL)),
    CONSTRAINT ck_live_source_pop_told_at CHECK (length(told_at) BETWEEN 1 AND 40),
    CONSTRAINT ck_live_source_pop_other CHECK ((other_eid IS NULL AND other_amount IS NULL) = (other_at IS NULL))
);

-- What a row says of the pop is written once, column by column. Assert only — it raises, it changes nothing (CLAUDE.md §3.3).
CREATE FUNCTION game.live_source_pop_assert_once() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (OLD.game_id, OLD.session_id, OLD.recorded_at) IS DISTINCT FROM (NEW.game_id, NEW.session_id, NEW.recorded_at)
       OR (OLD.eid IS NOT NULL AND (NEW.eid, NEW.gate) IS DISTINCT FROM (OLD.eid, OLD.gate))
       OR (OLD.amount IS NOT NULL AND (NEW.amount, NEW.amount_told_at) IS DISTINCT FROM (OLD.amount, OLD.amount_told_at))
       OR (OLD.told_at IS NOT NULL AND NEW.told_at IS DISTINCT FROM OLD.told_at) THEN
        RAISE EXCEPTION 'live source pop %/%: what the source told is written once', OLD.game_id, OLD.session_id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_live_source_pop_assert_once
    BEFORE UPDATE ON game.live_source_pop
    FOR EACH ROW EXECUTE FUNCTION game.live_source_pop_assert_once();

GRANT SELECT, INSERT, UPDATE (eid, gate, amount, amount_told_at, told_at, other_eid, other_amount, other_at) ON game.live_source_pop TO platform_app;
GRANT SELECT ON game.live_source_pop TO admin_board_reader;

CREATE FUNCTION game.live_source_pool(p_game_id smallint)
    RETURNS bigint
    LANGUAGE plpgsql
    STABLE
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    -- How far back the source's jackpot is looked for: 200 rounds, some three hours of either table (35 rounds an hour measured 2026-12-26). A
    -- few rounds told without it (the page read late, the source connecting again) keep the last number; a page that tells it no more gives
    -- the table back to the portal's own jackpot; and a read stays short whatever the table's age.
    c_rounds CONSTANT integer := 200;
BEGIN
    RETURN (
        SELECT coalesce(r.jackpot_amount_at_result, r.jackpot_amount)
          FROM (SELECT l.session_id, l.jackpot_amount, l.jackpot_amount_at_result
                  FROM game.live_round AS l
                 WHERE l.game_id = p_game_id
                 ORDER BY l.session_id DESC
                 LIMIT c_rounds) AS r
         WHERE coalesce(r.jackpot_amount_at_result, r.jackpot_amount) > 0
         ORDER BY r.session_id DESC
         LIMIT 1);
END
$$;

REVOKE ALL ON FUNCTION game.live_source_pool(smallint) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.live_source_pool(smallint) TO platform_app, jackpot_asker, admin_board_reader;
GRANT SELECT (game_id, session_id, jackpot_amount, jackpot_amount_at_result) ON game.live_round TO jackpot_asker, admin_board_reader;

-- V811's, refused while the source's jackpot is the one shown.
CREATE OR REPLACE FUNCTION game.admin_ask_live_jackpot(p_game_id smallint, p_gate smallint, p_by text, p_note text)
    RETURNS jsonb
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_round bigint;
    v_gn    bigint;
    v_id    bigint;
BEGIN
    -- The two games alone: any other gid with a pool has an ask function of its own, on gates of its own.
    IF p_game_id IS NULL OR p_game_id NOT IN (2305, 2306) OR NOT EXISTS (SELECT 1 FROM game.jackpot_pool AS j WHERE j.game_id = p_game_id) THEN
        RETURN jsonb_build_object('refused', 'no_pool');
    END IF;

    IF p_gate IS NULL OR p_gate NOT BETWEEN 1 AND (CASE p_game_id WHEN 2305 THEN 2 ELSE 7 END) THEN
        RETURN jsonb_build_object('refused', 'gate');
    END IF;

    -- The table shows the source's jackpot: only the source pops it.
    IF game.live_source_pool(p_game_id) IS NOT NULL THEN
        RETURN jsonb_build_object('refused', 'source');
    END IF;

    SELECT r.id, r.session_id INTO v_round, v_gn
      FROM game.live_bet_round AS r
     WHERE r.game_id = p_game_id AND r.status = 1 AND r.closes_at > clock_timestamp() + interval '1 second'
     ORDER BY r.id DESC
     LIMIT 1
       FOR SHARE OF r;
    IF v_round IS NULL THEN
        RETURN jsonb_build_object('refused', 'closed');
    END IF;

    INSERT INTO game.jackpot_pop AS p (game_id, round_id, gn, gate, asked_at, asked_by, note, status)
    VALUES (p_game_id, v_round, v_gn, p_gate, clock_timestamp(), p_by, p_note, 1)
    ON CONFLICT (game_id, round_id) WHERE status IN (1, 2) DO NOTHING
    RETURNING p.id INTO v_id;
    IF v_id IS NULL THEN
        RETURN jsonb_build_object('refused', 'standing', 'gn', v_gn);
    END IF;

    RETURN jsonb_build_object('id', v_id, 'gn', v_gn);
END
$$;

-- V811's, with the source's jackpot and its newest pops.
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
                                WHERE k.game_id = p_game_id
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
                       'pops', coalesce((
                           SELECT jsonb_agg(jsonb_build_object(
                                      'gn', s.session_id, 'gate', s.gate, 'eid', s.eid, 'amount', s.amount, 'at', s.told_at, 'recordedAt', s.recorded_at,
                                      'otherEid', s.other_eid, 'otherAmount', s.other_amount)
                                  ORDER BY s.session_id DESC)
                             FROM (SELECT * FROM game.live_source_pop AS k WHERE k.game_id = p_game_id ORDER BY k.session_id DESC LIMIT 10) AS s
                       ), '[]'::jsonb))
              FROM (SELECT game.live_source_pool(p_game_id) AS amount) AS x
             WHERE x.amount IS NOT NULL
        )
    );
$$;
