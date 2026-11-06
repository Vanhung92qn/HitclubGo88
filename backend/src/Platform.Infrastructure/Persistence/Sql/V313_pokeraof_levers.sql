-- Poker AOF's levers and its admin page (gid 426, docs/THIET-KE-POKER-AOF.md section 11, step H; owner approved 2026-11-07, Q12).
-- The sandbox allows them (docs/TINH-NANG-CHO-PHEP.md): a deal's holes (the bias by label, one player's set hand), a showdown's board
-- (one hand's set winner, the game's auto-lose percent in game.result_control). The holes are chosen at the deal, the board at the close
-- — after every seat has decided. The levers play only while the lab is closed (sign-up closed): that gate is the C# side's (the host's
-- PokerTableStore.LeversOn, the admin's PokerAofAdmin), as for every game.
--
-- Nothing here decides a card (C#: Games.Poker.Aof.AofDealSteering, AofBoardSteering; Platform.Infrastructure.Games.Poker). This file
-- declares the orders, their log, who may write them, and the admin's board — read through a SECURITY DEFINER function: the admin's
-- role reads no hand directly.

-- ---------------------------------------------------------------------------------------------------------------------
-- The bias by label: in this percent of deals, the strongest holes go to the highest ranks (TEST 6, BOT 2, VIP 7, the others).
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.poker_deal_bias (
    game_id     smallint    PRIMARY KEY REFERENCES game.game_switch (game_id),
    percent     smallint    NOT NULL DEFAULT 0,
    rank_test   smallint    NOT NULL DEFAULT 3,
    rank_bot    smallint    NOT NULL DEFAULT 2,
    rank_vip    smallint    NOT NULL DEFAULT 0,
    rank_other  smallint    NOT NULL DEFAULT 0,
    updated_by  text        NOT NULL,
    updated_at  timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_poker_deal_bias_percent CHECK (percent BETWEEN 0 AND 100),
    CONSTRAINT ck_poker_deal_bias_ranks CHECK (rank_test BETWEEN 0 AND 4 AND rank_bot BETWEEN 0 AND 4 AND rank_vip BETWEEN 0 AND 4
                                               AND rank_other BETWEEN 0 AND 4),
    CONSTRAINT ck_poker_deal_bias_by CHECK (updated_by ~ '^(admin|worker):[a-z0-9_]{3,32}$')
);

INSERT INTO game.poker_deal_bias (game_id, updated_by) VALUES (426, 'worker:migration');

-- ---------------------------------------------------------------------------------------------------------------------
-- A player's set hand: its two cards at its next deal of the game — the strongest or the weakest of many deals drawn, or the two
-- named (Games.Poker.Card codes). One pending order per player and game; the deal that applies it says so in the same transaction.
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.poker_hole_order (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    game_id     smallint    NOT NULL REFERENCES game.game_switch (game_id),
    player_id   bigint      NOT NULL REFERENCES identity.player (id),
    -- 1 strongest - 2 weakest - 3 named.
    wish        smallint    NOT NULL,
    named       smallint[],
    -- 1 pending - 2 applied - 3 cancelled.
    status      smallint    NOT NULL DEFAULT 1,
    created_by  text        NOT NULL,
    note        text,
    created_at  timestamptz NOT NULL DEFAULT now(),
    hand_id     bigint      REFERENCES game.poker_hand (id),
    applied_at  timestamptz,
    reason      text,
    CONSTRAINT ck_poker_hole_order_wish CHECK (wish IN (1, 2, 3) AND (wish = 3) = (named IS NOT NULL)),
    CONSTRAINT ck_poker_hole_order_named CHECK (named IS NULL OR (cardinality(named) = 2 AND named[1] BETWEEN 0 AND 51
                                                                 AND named[2] BETWEEN 0 AND 51 AND named[1] <> named[2])),
    CONSTRAINT ck_poker_hole_order_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_poker_hole_order_applied CHECK ((status = 2) = (hand_id IS NOT NULL) AND (hand_id IS NULL) = (applied_at IS NULL)),
    CONSTRAINT ck_poker_hole_order_by CHECK (created_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_poker_hole_order_note CHECK (note IS NULL OR length(note) <= 500),
    CONSTRAINT ck_poker_hole_order_reason CHECK (reason IS NULL OR length(reason) <= 200)
);

CREATE UNIQUE INDEX uq_poker_hole_order_pending ON game.poker_hole_order (game_id, player_id) WHERE status = 1;
CREATE INDEX ix_poker_hole_order_game ON game.poker_hole_order (game_id, id DESC);

-- ---------------------------------------------------------------------------------------------------------------------
-- A hand's set winner: the board of its showdown is one where the player wins every pot it is in alone — if one of the boards drawn is.
-- One pending order per hand; the close that applies it says whether it was reached.
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.poker_winner_order (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    hand_id     bigint      NOT NULL REFERENCES game.poker_hand (id),
    player_id   bigint      NOT NULL REFERENCES identity.player (id),
    -- 1 pending - 2 applied - 3 cancelled.
    status      smallint    NOT NULL DEFAULT 1,
    created_by  text        NOT NULL,
    note        text,
    created_at  timestamptz NOT NULL DEFAULT now(),
    applied_at  timestamptz,
    reached     boolean,
    reason      text,
    CONSTRAINT ck_poker_winner_order_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_poker_winner_order_applied CHECK ((status = 2) = (applied_at IS NOT NULL) AND (reached IS NOT NULL) = (status = 2)),
    CONSTRAINT ck_poker_winner_order_by CHECK (created_by ~ '^(admin|worker):[a-z0-9_]{3,32}$'),
    CONSTRAINT ck_poker_winner_order_note CHECK (note IS NULL OR length(note) <= 500),
    CONSTRAINT ck_poker_winner_order_reason CHECK (reason IS NULL OR length(reason) <= 200)
);

CREATE UNIQUE INDEX uq_poker_winner_order_pending ON game.poker_winner_order (hand_id) WHERE status = 1;
CREATE INDEX ix_poker_winner_order_hand ON game.poker_winner_order (hand_id, id DESC);

-- An order moves once, from pending; what it asked never changes (assert-only: nothing is written here).
CREATE FUNCTION game.poker_order_assert_update()
    RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF OLD.status <> 1 AND NEW IS DISTINCT FROM OLD THEN
        RAISE EXCEPTION '% order %: it moved already (status %)', TG_TABLE_NAME, OLD.id, OLD.status
            USING ERRCODE = 'GAM02';
    END IF;

    IF NEW.status NOT IN (1, 2, 3) OR (NEW.status = 1 AND NEW IS DISTINCT FROM OLD) THEN
        RAISE EXCEPTION '% order %: a pending order only moves to applied or cancelled', TG_TABLE_NAME, OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE FUNCTION game.poker_hole_order_assert_update()
    RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.id, NEW.game_id, NEW.player_id, NEW.wish, NEW.named, NEW.created_by, NEW.note, NEW.created_at)
       IS DISTINCT FROM (OLD.id, OLD.game_id, OLD.player_id, OLD.wish, OLD.named, OLD.created_by, OLD.note, OLD.created_at) THEN
        RAISE EXCEPTION 'poker hole order %: what it asked never changes', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE FUNCTION game.poker_winner_order_assert_update()
    RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.id, NEW.hand_id, NEW.player_id, NEW.created_by, NEW.note, NEW.created_at)
       IS DISTINCT FROM (OLD.id, OLD.hand_id, OLD.player_id, OLD.created_by, OLD.note, OLD.created_at) THEN
        RAISE EXCEPTION 'poker winner order %: what it asked never changes', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_poker_hole_order_moves_once BEFORE UPDATE ON game.poker_hole_order
    FOR EACH ROW EXECUTE FUNCTION game.poker_order_assert_update();
CREATE TRIGGER trg_poker_hole_order_asked BEFORE UPDATE ON game.poker_hole_order
    FOR EACH ROW EXECUTE FUNCTION game.poker_hole_order_assert_update();
CREATE TRIGGER trg_poker_winner_order_moves_once BEFORE UPDATE ON game.poker_winner_order
    FOR EACH ROW EXECUTE FUNCTION game.poker_order_assert_update();
CREATE TRIGGER trg_poker_winner_order_asked BEFORE UPDATE ON game.poker_winner_order
    FOR EACH ROW EXECUTE FUNCTION game.poker_winner_order_assert_update();

-- ---------------------------------------------------------------------------------------------------------------------
-- The levers that played on a hand: 1 set hand - 2 bias (at the deal), 3 set winner - 4 auto lose (at the close). Never a card.
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.poker_steer (
    hand_id     bigint      NOT NULL REFERENCES game.poker_hand (id),
    lever       smallint    NOT NULL,
    order_id    bigint,
    reached     boolean     NOT NULL,
    candidates  integer     NOT NULL,
    created_at  timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (hand_id, lever),
    CONSTRAINT ck_poker_steer_lever CHECK (lever BETWEEN 1 AND 4 AND (lever IN (1, 3)) = (order_id IS NOT NULL)),
    CONSTRAINT ck_poker_steer_candidates CHECK (candidates >= 1)
);

-- ---------------------------------------------------------------------------------------------------------------------
-- The runtime role: reads the levers, applies an order (conditional on its status), logs, and marks a hand steered at its deal.
-- ---------------------------------------------------------------------------------------------------------------------

GRANT SELECT ON game.poker_deal_bias, game.poker_hole_order, game.poker_winner_order, game.poker_steer TO platform_app;
GRANT UPDATE (status, hand_id, applied_at, reason) ON game.poker_hole_order TO platform_app;
GRANT UPDATE (status, applied_at, reached, reason) ON game.poker_winner_order TO platform_app;
GRANT INSERT (hand_id, lever, order_id, reached, candidates) ON game.poker_steer TO platform_app;
GRANT INSERT (steered) ON game.poker_hand TO platform_app;

-- ---------------------------------------------------------------------------------------------------------------------
-- The admin's role: the bias, set hands and their cancelling, the bots' settings — written directly, one transaction with the audit line
-- (PokerAofAdmin); a set winner through game.admin_order_poker_winner (it reads the hand); the board through game.poker_admin_table.
-- ---------------------------------------------------------------------------------------------------------------------

GRANT SELECT ON game.poker_deal_bias TO backoffice_app;
GRANT UPDATE (percent, rank_test, rank_bot, rank_vip, rank_other, updated_by, updated_at) ON game.poker_deal_bias TO backoffice_app;
GRANT SELECT ON game.poker_hole_order TO backoffice_app;
GRANT INSERT (game_id, player_id, wish, named, created_by, note) ON game.poker_hole_order TO backoffice_app;
GRANT UPDATE (status, reason) ON game.poker_hole_order TO backoffice_app;
GRANT SELECT ON game.poker_winner_order TO backoffice_app;
GRANT UPDATE (status, reason) ON game.poker_winner_order TO backoffice_app;
GRANT SELECT ON game.poker_bot_settings TO backoffice_app;
GRANT UPDATE (enabled, skill, waiting_per_group, join_min_ms, join_max_ms, think_min_ms, think_max_ms, hands_min, hands_max, changed_at, changed_by)
    ON game.poker_bot_settings TO backoffice_app;

-- A set winner for a hand still acting, for a player dealt in it who has not folded; a pending order of the hand is replaced.
CREATE FUNCTION game.admin_order_poker_winner(p_game_id smallint, p_hand_id bigint, p_player_id bigint, p_by text, p_note text)
    RETURNS jsonb
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_id bigint;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM game.poker_hand AS h WHERE h.id = p_hand_id AND h.game_id = p_game_id AND h.status = 1) THEN
        RETURN jsonb_build_object('refused', 'hand');
    END IF;

    IF NOT EXISTS (SELECT 1 FROM game.poker_hand_seat AS hs WHERE hs.hand_id = p_hand_id AND hs.player_id = p_player_id AND hs.action IN (0, 1)) THEN
        RETURN jsonb_build_object('refused', 'player');
    END IF;

    FOR attempt IN 1..3 LOOP
        UPDATE game.poker_winner_order SET status = 3, reason = 'Thay bằng lệnh mới.' WHERE hand_id = p_hand_id AND status = 1;
        BEGIN
            INSERT INTO game.poker_winner_order (hand_id, player_id, created_by, note)
            VALUES (p_hand_id, p_player_id, p_by, p_note)
            RETURNING id INTO v_id;
            RETURN jsonb_build_object('id', v_id);
        EXCEPTION WHEN unique_violation THEN
            NULL;
        END;
    END LOOP;

    RETURN jsonb_build_object('refused', 'busy');
END
$$;

REVOKE ALL ON FUNCTION game.admin_order_poker_winner(smallint, bigint, bigint, text, text) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.admin_order_poker_winner(smallint, bigint, bigint, text, text) TO backoffice_app;
GRANT SELECT (id, game_id, status) ON game.poker_hand TO result_setter;
GRANT SELECT (hand_id, player_id, action) ON game.poker_hand_seat TO result_setter;
GRANT SELECT (id, hand_id, status),
      INSERT (hand_id, player_id, created_by, note),
      UPDATE (status, reason) ON game.poker_winner_order TO result_setter;
ALTER FUNCTION game.admin_order_poker_winner(smallint, bigint, bigint, text, text) OWNER TO result_setter;

-- The admin's board: the game's switch and levers, its bots' settings, every open table with its seats and its hand — every hole of it,
-- the admin sees them all —, the orders, the last settled hands, and what the business day since p_since holds (hands, rake, the people's
-- and the bots' net, the hands steered).
CREATE FUNCTION game.poker_admin_table(p_game_id smallint, p_since timestamptz)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH hand_seats AS (
        SELECT hs.hand_id,
               jsonb_agg(jsonb_build_object(
                   'seat', hs.seat_no, 'playerId', hs.player_id, 'name', n.display_name, 'label', coalesce(n.label, n.kind), 'machine', hs.machine,
                   'hole', hs.hole, 'chips', hs.chips, 'committed', hs.committed, 'action', hs.action, 'oddsDeal', hs.odds_deal,
                   'oddsShow', hs.odds_show, 'net', hs.net, 'rake', hs.rake) ORDER BY hs.seat_no) AS seats
          FROM game.poker_hand_seat AS hs
          JOIN identity.player AS n ON n.id = hs.player_id
         WHERE hs.hand_id IN (SELECT h.id FROM game.poker_hand AS h WHERE h.game_id = p_game_id AND (h.status IN (1, 2) OR h.id IN (
                   SELECT x.id FROM game.poker_hand AS x WHERE x.game_id = p_game_id AND x.status = 3 ORDER BY x.id DESC LIMIT 60))
                   OR h.id IN (SELECT DISTINCT ON (y.table_id) y.id FROM game.poker_hand AS y JOIN game.poker_table AS yt ON yt.id = y.table_id
                                WHERE y.game_id = p_game_id AND yt.status = 1 ORDER BY y.table_id, y.id DESC))
         GROUP BY hs.hand_id
    ), levers AS (
        SELECT s.hand_id, jsonb_agg(jsonb_build_object('lever', s.lever, 'reached', s.reached, 'orderId', s.order_id) ORDER BY s.lever) AS levers
          FROM game.poker_steer AS s
         GROUP BY s.hand_id
    ), hands AS (
        SELECT h.id, h.table_id, jsonb_build_object(
                   'id', h.id, 'gn', h.gn, 'tableId', h.table_id, 'status', h.status, 'button', h.button, 'smallBlindSeat', h.small_blind_seat,
                   'bigBlindSeat', h.big_blind_seat, 'smallBlind', h.small_blind, 'bigBlind', h.big_blind, 'turnSeat', h.turn_seat,
                   'turnEndsAt', h.turn_ends_at, 'openedAt', h.opened_at, 'closedAt', h.closed_at, 'showdown', h.showdown, 'board', h.board,
                   'rake', h.rake, 'steered', h.steered, 'levers', coalesce(l.levers, '[]'::jsonb), 'seats', coalesce(hs.seats, '[]'::jsonb)) AS body
          FROM game.poker_hand AS h
          LEFT JOIN hand_seats AS hs ON hs.hand_id = h.id
          LEFT JOIN levers AS l ON l.hand_id = h.id
         WHERE h.id IN (SELECT hand_id FROM hand_seats)
    ), day AS (
        SELECT count(DISTINCT h.id) AS hands, coalesce(sum(hs.rake), 0) AS rake,
               coalesce(sum(hs.net) FILTER (WHERE NOT hs.machine), 0) AS people_net,
               coalesce(sum(hs.net) FILTER (WHERE hs.machine), 0) AS bots_net,
               count(DISTINCT h.id) FILTER (WHERE h.steered) AS steered
          FROM game.poker_hand AS h
          JOIN game.poker_hand_seat AS hs ON hs.hand_id = h.id
         WHERE h.game_id = p_game_id AND h.status = 3 AND h.settled_at >= p_since
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'since', p_since,
        'open', coalesce((SELECT s.open FROM game.game_switch AS s WHERE s.game_id = p_game_id), false),
        'autoLosePercent', coalesce((SELECT r.auto_lose_percent FROM game.result_control AS r WHERE r.game_id = p_game_id), 0),
        'bias', (SELECT jsonb_build_object('percent', b.percent, 'rankTest', b.rank_test, 'rankBot', b.rank_bot, 'rankVip', b.rank_vip,
                                           'rankOther', b.rank_other, 'updatedBy', b.updated_by, 'updatedAt', b.updated_at)
                   FROM game.poker_deal_bias AS b WHERE b.game_id = p_game_id),
        'bots', (SELECT jsonb_build_object('enabled', s.enabled, 'skill', s.skill, 'waitingPerGroup', s.waiting_per_group,
                                           'joinMinMs', s.join_min_ms, 'joinMaxMs', s.join_max_ms, 'thinkMinMs', s.think_min_ms,
                                           'thinkMaxMs', s.think_max_ms, 'handsMin', s.hands_min, 'handsMax', s.hands_max,
                                           'changedBy', s.changed_by, 'changedAt', s.changed_at)
                   FROM game.poker_bot_settings AS s WHERE s.game_id = p_game_id),
        'tables', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', t.id, 'level', t.level, 'capacity', t.capacity, 'smallBlind', lv.small_blind, 'bigBlind', lv.big_blind,
                       'minAmount', lv.min_amount, 'dealt', t.dealt,
                       'seats', coalesce((
                           SELECT jsonb_agg(jsonb_build_object(
                                      'seat', s.seat_no, 'playerId', s.player_id, 'name', n.display_name, 'label', coalesce(n.label, n.kind), 'machine', s.machine,
                                      'stack', coalesce((SELECT a.balance FROM ledger.account AS a WHERE a.kind = 69 AND a.owner_id = s.player_id), 0),
                                      'sittingOut', s.sitting_out_since IS NOT NULL, 'leaving', s.leave_after_hand) ORDER BY s.seat_no)
                             FROM game.poker_seat AS s JOIN identity.player AS n ON n.id = s.player_id
                            WHERE s.table_id = t.id AND s.left_at IS NULL), '[]'::jsonb),
                       'hand', (SELECT x.body FROM hands AS x WHERE x.table_id = t.id ORDER BY x.id DESC LIMIT 1))
                   ORDER BY t.level, t.capacity, t.id)
              FROM game.poker_table AS t
              JOIN game.poker_level AS lv ON lv.game_id = t.game_id AND lv.level = t.level AND lv.capacity = t.capacity
             WHERE t.game_id = p_game_id AND t.status = 1), '[]'::jsonb),
        'holeOrders', coalesce((
            SELECT jsonb_agg(o.body ORDER BY o.id DESC) FROM (
                SELECT ho.id, jsonb_build_object('id', ho.id, 'playerId', ho.player_id, 'name', n.display_name, 'wish', ho.wish, 'named', ho.named,
                                                 'status', ho.status, 'createdBy', ho.created_by, 'note', ho.note, 'createdAt', ho.created_at,
                                                 'handId', ho.hand_id, 'appliedAt', ho.applied_at, 'reason', ho.reason) AS body
                  FROM game.poker_hole_order AS ho JOIN identity.player AS n ON n.id = ho.player_id
                 WHERE ho.game_id = p_game_id
                 ORDER BY ho.id DESC LIMIT 20) AS o), '[]'::jsonb),
        'winnerOrders', coalesce((
            SELECT jsonb_agg(o.body ORDER BY o.id DESC) FROM (
                SELECT wo.id, jsonb_build_object('id', wo.id, 'handId', wo.hand_id, 'gn', h.gn, 'playerId', wo.player_id, 'name', n.display_name,
                                                 'status', wo.status, 'reached', wo.reached, 'reason', wo.reason, 'createdBy', wo.created_by,
                                                 'note', wo.note, 'createdAt', wo.created_at, 'appliedAt', wo.applied_at) AS body
                  FROM game.poker_winner_order AS wo
                  JOIN game.poker_hand AS h ON h.id = wo.hand_id AND h.game_id = p_game_id
                  JOIN identity.player AS n ON n.id = wo.player_id
                 ORDER BY wo.id DESC LIMIT 20) AS o), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(x.body ORDER BY x.id DESC) FROM hands AS x
             WHERE x.id IN (SELECT h.id FROM game.poker_hand AS h WHERE h.game_id = p_game_id AND h.status = 3 ORDER BY h.id DESC LIMIT 60)), '[]'::jsonb),
        'day', (SELECT jsonb_build_object('hands', d.hands, 'rake', d.rake, 'peopleNet', d.people_net, 'botsNet', d.bots_net, 'steered', d.steered)
                  FROM day AS d))
$$;

GRANT SELECT ON game.poker_level, game.poker_table, game.poker_seat, game.poker_hand, game.poker_hand_seat, game.poker_bot_settings,
                game.poker_deal_bias, game.poker_hole_order, game.poker_winner_order, game.poker_steer TO admin_board_reader;
GRANT SELECT (game_id, open) ON game.game_switch TO admin_board_reader;
GRANT SELECT (game_id, auto_lose_percent) ON game.result_control TO admin_board_reader;
ALTER FUNCTION game.poker_admin_table(smallint, timestamptz) OWNER TO admin_board_reader;
REVOKE ALL ON FUNCTION game.poker_admin_table(smallint, timestamptz) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION game.poker_admin_table(smallint, timestamptz) TO backoffice_app;
