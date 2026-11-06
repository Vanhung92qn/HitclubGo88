-- Xi Hoang Gia step K (docs/THIET-KE-XI-HOANG-GIA.md section 19, the owner's Q23-Q29 approved 2026-11-07): virtual guests at the public
-- tables - crowd names (identity.player kind 3: a name, no wallet, no login; V019) the driver seats, that bet for show and hold REAL
-- cards of the round's one deck. A guest's hand and its moves are game.xidach_hand and game.xidach_move rows as a player's are (the deal
-- draws them from the same deck, the dealer's plan checks them, a cross bet on the guest reads its first two cards); its bet and its
-- wallet are only shown: no position, no bet row, no account, no ledger entry. This is the exception to THIET-KE-BOT-CHUNG rule 3's
-- "0 database rows" the owner approved (Q23); its "0 ledger entries" holds whole. This file declares what must hold whatever the code does:
--   * a guest is a crowd name, at a public table, at one table at a time, at most three at a table; it keeps its table, its name and its
--     joining, and leaves once                                               (assert-only triggers, partial unique index, CHECK)
--   * a guest's shown bet is written while its round takes bets, for a guest seated at the round's table, shown within the betting, once
--     a round (PRIMARY KEY), and never changed                               (assert-only triggers, no UPDATE grant)
--   * a crowd name never sits at a table as a player, never holds a position and never places a bet: money is a player's alone
--   * a hand is dealt to a player with a position in its round or to a guest with a shown bet in it, never to anyone else
-- A cross bet may name a guest (game.xidach_bet.target_id): the store admits one on a guest whose bet shows, the settlement pays it by
-- the guest's first two cards (Games.XiDach.Settlement). V265 compacts the shown bets with their rounds (ledger.compact_rounds).
--
-- The admin board (V263's game.xidach_admin_table) shows each table's guests and each guest hand's shown bet: the dealer plays against the
-- guests' hands too, so the page tells them apart from the players' (whose money is in "positions" and "bettors", as before).
--
-- Live: two new tables; triggers added to the seat, position, bet and hand tables (each takes its table's lock for a moment); the board
-- replaced (CREATE OR REPLACE keeps its owner and grants); grants.

-- ---------------------------------------------------------------------------------------------------------------------
-- Guests at the public tables
-- ---------------------------------------------------------------------------------------------------------------------

CREATE TABLE game.xidach_guest (
    id            bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    table_id      bigint      NOT NULL REFERENCES game.xidach_table (id),
    -- A crowd name: identity.player kind 3 (xidach_guest_assert_insert).
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    joined_at     timestamptz NOT NULL,
    left_at       timestamptz,
    -- The wallet shown at its seat: display only - no account holds it, no ledger entry moves it; it follows the guest's shown results.
    wallet_shown  bigint      NOT NULL,
    CONSTRAINT ck_xidach_guest_left CHECK (left_at IS NULL OR left_at >= joined_at),
    CONSTRAINT ck_xidach_guest_wallet CHECK (wallet_shown BETWEEN 0 AND 9007199254740991)
);

-- A guest sits at one table at a time.
CREATE UNIQUE INDEX uq_xidach_guest_player ON game.xidach_guest (player_id) WHERE left_at IS NULL;
CREATE INDEX ix_xidach_guest_table ON game.xidach_guest (table_id) WHERE left_at IS NULL;

-- Every statement that seats guests: crowd names at public tables, three at most at a table. The driver seats them under the table's
-- lock, so the count is the store's own discipline asserted.
CREATE FUNCTION game.xidach_guest_assert_insert() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    wrong record;
BEGIN
    SELECT w.player_id, w.table_id INTO wrong
      FROM written AS w
      JOIN identity.player AS p ON p.id = w.player_id
      JOIN game.xidach_table AS t ON t.id = w.table_id
     WHERE p.kind <> 3 OR t.kind <> 1 OR w.left_at IS NOT NULL
     LIMIT 1;
    IF FOUND THEN
        RAISE EXCEPTION 'xidach guest %: a guest is a crowd name, seated at a public table (table %)', wrong.player_id, wrong.table_id
            USING ERRCODE = 'GAM03';
    END IF;

    SELECT g.table_id INTO wrong
      FROM game.xidach_guest AS g
     WHERE g.left_at IS NULL AND g.table_id IN (SELECT w.table_id FROM written AS w)
     GROUP BY g.table_id
    HAVING count(*) > 3
     LIMIT 1;
    IF FOUND THEN
        RAISE EXCEPTION 'xidach table % seats at most 3 guests', wrong.table_id
            USING ERRCODE = 'GAM03';
    END IF;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_xidach_guest_assert_insert
    AFTER INSERT ON game.xidach_guest
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.xidach_guest_assert_insert();

-- A guest keeps its table, its name and its joining; one that left changes no more. Assert-only (CLAUDE.md section 8).
CREATE FUNCTION game.xidach_guest_assert_update() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.id, NEW.table_id, NEW.player_id, NEW.joined_at) IS DISTINCT FROM (OLD.id, OLD.table_id, OLD.player_id, OLD.joined_at)
       OR (OLD.left_at IS NOT NULL AND NEW IS DISTINCT FROM OLD) THEN
        RAISE EXCEPTION 'xidach guest % keeps its table, its name and its joining, and a guest that left changes no more', OLD.id
            USING ERRCODE = 'GAM04';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_xidach_guest_assert_update
    BEFORE UPDATE ON game.xidach_guest
    FOR EACH ROW EXECUTE FUNCTION game.xidach_guest_assert_update();

-- A guest's main bet as its seat shows it, from shown_at: no position, no escrow, no ledger. Written once, at its round's opening.
CREATE TABLE game.xidach_guest_bet (
    round_id   bigint      NOT NULL REFERENCES game.xidach_round (id),
    player_id  bigint      NOT NULL REFERENCES identity.player (id),
    amount     bigint      NOT NULL,
    shown_at   timestamptz NOT NULL,
    PRIMARY KEY (round_id, player_id),
    CONSTRAINT ck_xidach_guest_bet_amount CHECK (amount BETWEEN 1 AND 9007199254740991)
);

-- Written while its round takes bets (V260's check, the round read FOR SHARE as a bet reads it).
CREATE TRIGGER trg_xidach_guest_bet_assert_insert_betting
    AFTER INSERT ON game.xidach_guest_bet
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.xidach_assert_written_while_betting();

-- For a guest seated at its round's table - a public one -, shown within the betting.
CREATE FUNCTION game.xidach_guest_bet_assert_insert() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    wrong record;
BEGIN
    SELECT w.round_id, w.player_id INTO wrong
      FROM written AS w
      JOIN game.xidach_round AS r ON r.id = w.round_id
     WHERE r.solo OR w.shown_at < r.betting_at OR w.shown_at >= r.closes_at
        OR NOT EXISTS (SELECT 1 FROM game.xidach_guest AS g WHERE g.table_id = r.table_id AND g.player_id = w.player_id AND g.left_at IS NULL)
     LIMIT 1;
    IF FOUND THEN
        RAISE EXCEPTION 'xidach round %: player % is no guest seated at its table, or its bet would show outside the betting', wrong.round_id, wrong.player_id
            USING ERRCODE = 'GAM03';
    END IF;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_xidach_guest_bet_assert_insert
    AFTER INSERT ON game.xidach_guest_bet
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.xidach_guest_bet_assert_insert();

-- ---------------------------------------------------------------------------------------------------------------------
-- Money is a player's alone
-- ---------------------------------------------------------------------------------------------------------------------

-- A crowd name never sits as a player, never holds a position, never places a bet (a cross bet may only NAME a guest, target_id).
CREATE FUNCTION game.xidach_assert_no_crowd() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    crowd bigint;
BEGIN
    SELECT w.player_id INTO crowd
      FROM written AS w
      JOIN identity.player AS p ON p.id = w.player_id
     WHERE p.kind = 3
     LIMIT 1;
    IF FOUND THEN
        RAISE EXCEPTION 'player % is a crowd name: at Xi Dach it sits as no player and stakes nothing (game.%)', crowd, TG_TABLE_NAME
            USING ERRCODE = 'GAM03';
    END IF;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_xidach_seat_assert_no_crowd
    AFTER INSERT ON game.xidach_seat
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.xidach_assert_no_crowd();

CREATE TRIGGER trg_xidach_round_player_assert_no_crowd
    AFTER INSERT ON game.xidach_round_player
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.xidach_assert_no_crowd();

CREATE TRIGGER trg_xidach_bet_assert_no_crowd
    AFTER INSERT ON game.xidach_bet
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.xidach_assert_no_crowd();

-- Every dealt hand is its round's: a player's with a position in it, or a guest's (hand 0) with a shown bet in it.
CREATE FUNCTION game.xidach_hand_assert_owner() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    wrong record;
BEGIN
    SELECT w.round_id, w.player_id, w.hand_no INTO wrong
      FROM written AS w
     WHERE NOT EXISTS (SELECT 1 FROM game.xidach_round_player AS p WHERE p.round_id = w.round_id AND p.player_id = w.player_id)
       AND NOT (w.hand_no = 0 AND EXISTS (SELECT 1 FROM game.xidach_guest_bet AS g WHERE g.round_id = w.round_id AND g.player_id = w.player_id))
     LIMIT 1;
    IF FOUND THEN
        RAISE EXCEPTION 'xidach round %: hand % of player % is dealt to nobody with a position or a shown bet in the round',
                        wrong.round_id, wrong.hand_no, wrong.player_id
            USING ERRCODE = 'GAM03';
    END IF;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_xidach_hand_assert_owner
    AFTER INSERT ON game.xidach_hand
    REFERENCING NEW TABLE AS written
    FOR EACH STATEMENT EXECUTE FUNCTION game.xidach_hand_assert_owner();

-- ---------------------------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: guests are seated, their wallets shown and their leaving written; shown bets are only added.
-- ---------------------------------------------------------------------------------------------------------------------

GRANT SELECT ON game.xidach_guest, game.xidach_guest_bet TO platform_app;
GRANT INSERT (table_id, player_id, joined_at, wallet_shown) ON game.xidach_guest TO platform_app;
GRANT UPDATE (left_at, wallet_shown) ON game.xidach_guest TO platform_app;
GRANT INSERT (round_id, player_id, amount, shown_at) ON game.xidach_guest_bet TO platform_app;

-- ---------------------------------------------------------------------------------------------------------------------
-- The admin board (V263), with each table's guests and each guest hand's shown bet
-- ---------------------------------------------------------------------------------------------------------------------

CREATE OR REPLACE FUNCTION game.xidach_admin_table(p_game_id smallint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH shown AS (
        SELECT t.id, t.kind, t.owner_id, t.stake, t.capacity
          FROM game.xidach_table AS t
         WHERE t.game_id = p_game_id
           AND (t.kind = 1
                OR EXISTS (SELECT 1 FROM game.xidach_seat AS s WHERE s.table_id = t.id AND s.left_at IS NULL)
                OR EXISTS (SELECT 1 FROM game.xidach_round AS r WHERE r.table_id = t.id AND r.status IN (1, 2, 3))
                OR EXISTS (SELECT 1 FROM game.xidach_result_override AS o WHERE o.table_id = t.id AND o.status = 1))
    ),
    newest AS (
        SELECT DISTINCT ON (r.table_id)
               r.id, r.table_id, r.gn, r.status, r.solo, r.opens_at, r.betting_at, r.closes_at, r.dealt_at, r.draw_at, r.host_at,
               r.result_at, r.finish_at, r.end_at, r.ends_at, r.turn_hand, r.turn_ends_at, r.dealer_cards, r.steered
          FROM game.xidach_round AS r
          JOIN shown AS t ON t.id = r.table_id
         ORDER BY r.table_id, r.id DESC
    ),
    settled AS (
        SELECT r.id, r.gn, r.table_id, r.solo, r.dealer_cards, r.steered, r.settled_at
          FROM game.xidach_round AS r
         WHERE r.game_id = p_game_id AND r.status = 4
         ORDER BY r.gn DESC
         LIMIT 60
    )
    SELECT jsonb_build_object(
        'now', clock_timestamp(),
        'open', coalesce((SELECT s.open FROM game.game_switch AS s WHERE s.game_id = p_game_id), false),
        'autoLosePercent', coalesce((SELECT c.auto_lose_percent FROM game.result_control AS c WHERE c.game_id = p_game_id), 0),
        'tables', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', t.id,
                       'kind', t.kind,
                       'stake', t.stake,
                       'capacity', t.capacity,
                       'owner', (SELECT jsonb_build_object('id', p.id, 'name', p.display_name, 'username', p.username)
                                   FROM identity.player AS p WHERE p.id = t.owner_id),
                       'seated', (SELECT count(*) FROM game.xidach_seat AS s WHERE s.table_id = t.id AND s.left_at IS NULL),
                       'guests', (SELECT count(*) FROM game.xidach_guest AS g WHERE g.table_id = t.id AND g.left_at IS NULL),
                       'round', (
                           SELECT jsonb_build_object(
                                      'id', r.id,
                                      'gn', r.gn,
                                      'status', r.status,
                                      'solo', r.solo,
                                      'opensAt', r.opens_at,
                                      'bettingAt', r.betting_at,
                                      'closesAt', r.closes_at,
                                      'dealtAt', r.dealt_at,
                                      'drawAt', r.draw_at,
                                      'hostAt', r.host_at,
                                      'resultAt', r.result_at,
                                      'finishAt', r.finish_at,
                                      'endAt', r.end_at,
                                      'endsAt', r.ends_at,
                                      'turnHand', r.turn_hand,
                                      'turnEndsAt', r.turn_ends_at,
                                      'dealer', to_jsonb(r.dealer_cards),
                                      'steered', r.steered,
                                      'lever', CASE WHEN EXISTS (SELECT 1 FROM game.xidach_result_override AS o WHERE o.round_id = r.id AND o.status = 2) THEN 'set'
                                                    WHEN r.steered THEN 'auto' END,
                                      'hands', coalesce((
                                          SELECT jsonb_agg(jsonb_build_object(
                                                     'playerId', h.player_id,
                                                     'name', p.display_name,
                                                     'handNo', h.hand_no,
                                                     'cards', to_jsonb(h.cards),
                                                     'stood', h.stood,
                                                     'autoDrawn', h.auto_drawn,
                                                     'dealerCount', h.dealer_count,
                                                     'guestBet', (SELECT gb.amount FROM game.xidach_guest_bet AS gb
                                                                   WHERE gb.round_id = h.round_id AND gb.player_id = h.player_id))
                                                 ORDER BY h.player_id, h.hand_no)
                                            FROM game.xidach_hand AS h
                                            JOIN identity.player AS p ON p.id = h.player_id
                                           WHERE h.round_id = r.id), '[]'::jsonb),
                                      'bets', coalesce((
                                          SELECT jsonb_agg(jsonb_build_object(
                                                     'playerId', b.player_id, 'handNo', b.hand_no, 'gate', b.gate, 'targetId', b.target_id, 'total', b.total)
                                                 ORDER BY b.player_id, b.hand_no, b.gate, b.target_id)
                                            FROM (SELECT x.player_id, x.hand_no, x.gate, x.target_id, max(x.total) AS total
                                                    FROM game.xidach_bet AS x
                                                   WHERE x.round_id = r.id
                                                   GROUP BY x.player_id, x.hand_no, x.gate, x.target_id) AS b), '[]'::jsonb),
                                      'positions', coalesce((
                                          SELECT jsonb_agg(jsonb_build_object(
                                                     'playerId', rp.player_id, 'name', p.display_name, 'kind', p.kind, 'stake', rp.stake,
                                                     'returned', rp.returned, 'extraDue', rp.extra_due, 'extraPaid', rp.extra_paid)
                                                 ORDER BY rp.player_id)
                                            FROM game.xidach_round_player AS rp
                                            JOIN identity.player AS p ON p.id = rp.player_id
                                           WHERE rp.round_id = r.id), '[]'::jsonb))
                             FROM newest AS r
                            WHERE r.table_id = t.id),
                       'pending', (
                           SELECT jsonb_build_object(
                                      'id', o.id, 'kind', o.kind, 'points', o.points, 'pair', o.pair,
                                      'createdBy', o.created_by, 'createdAt', o.created_at, 'note', o.note)
                             FROM game.xidach_result_override AS o
                            WHERE o.table_id = t.id AND o.status = 1))
                   ORDER BY t.kind, t.id)
              FROM shown AS t
        ), '[]'::jsonb),
        'bettors', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'id', rp.player_id,
                       'name', p.display_name,
                       'username', p.username,
                       'kind', p.kind,
                       'effLabel', coalesce(p.label, p.kind),
                       'tableId', r.table_id,
                       'gn', r.gn,
                       'stake', rp.stake,
                       'returned', rp.returned,
                       'extraPaid', rp.extra_paid,
                       'balance', coalesce((SELECT sum(a.balance) FROM ledger.account AS a
                                             WHERE a.owner_id = rp.player_id AND a.kind IN (1, 2)), 0)::bigint,
                       'pnl', coalesce((SELECT sum(pl.won - pl.lost) FROM report.player_lifetime(rp.player_id) AS pl), 0)::bigint,
                       'ip', (SELECT host(lg.ip) FROM identity.login AS lg
                               WHERE lg.player_id = rp.player_id AND lg.ip IS NOT NULL
                               ORDER BY lg.last_used_at DESC
                               LIMIT 1))
                   ORDER BY rp.stake DESC, rp.player_id)
              FROM newest AS r
              JOIN game.xidach_round_player AS rp ON rp.round_id = r.id
              JOIN identity.player AS p ON p.id = rp.player_id
             WHERE p.kind = 1
        ), '[]'::jsonb),
        'orders', coalesce((
            SELECT jsonb_agg(to_jsonb(x) ORDER BY x.id DESC)
              FROM (SELECT o.id,
                           o.table_id   AS "tableId",
                           o.kind,
                           o.points,
                           o.pair,
                           o.status,
                           o.created_by AS "createdBy",
                           o.created_at AS "createdAt",
                           o.note,
                           (SELECT r.gn FROM game.xidach_round AS r WHERE r.id = o.round_id) AS gn,
                           o.applied_at AS "appliedAt",
                           o.reached,
                           o.reason
                      FROM game.xidach_result_override AS o
                      JOIN game.xidach_table AS t ON t.id = o.table_id
                     WHERE t.game_id = p_game_id
                     ORDER BY o.id DESC
                     LIMIT 20) AS x
        ), '[]'::jsonb),
        'history', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'gn', h.gn,
                       'tableId', h.table_id,
                       'solo', h.solo,
                       'dealer', to_jsonb(h.dealer_cards),
                       'settledAt', h.settled_at,
                       'players', (SELECT count(*) FROM game.xidach_round_player AS rp WHERE rp.round_id = h.id),
                       'staked', (SELECT coalesce(sum(rp.stake), 0) FROM game.xidach_round_player AS rp WHERE rp.round_id = h.id)::bigint,
                       'returned', (SELECT coalesce(sum(rp.returned), 0) FROM game.xidach_round_player AS rp WHERE rp.round_id = h.id)::bigint,
                       'extraPaid', (SELECT coalesce(sum(rp.extra_paid), 0) FROM game.xidach_round_player AS rp WHERE rp.round_id = h.id)::bigint,
                       'steered', h.steered,
                       'lever', CASE WHEN EXISTS (SELECT 1 FROM game.xidach_result_override AS o WHERE o.round_id = h.id AND o.status = 2) THEN 'set'
                                     WHEN h.steered THEN 'auto' END,
                       'order', (SELECT jsonb_build_object('kind', o.kind, 'points', o.points, 'pair', o.pair, 'reached', o.reached)
                                   FROM game.xidach_result_override AS o WHERE o.round_id = h.id AND o.status = 2))
                   ORDER BY h.gn DESC)
              FROM settled AS h
        ), '[]'::jsonb)
    );
$$;


-- What the reader reads of the guests: who sits where, and the bets they show.
GRANT SELECT (table_id, player_id, left_at) ON game.xidach_guest TO admin_board_reader;
GRANT SELECT (round_id, player_id, amount) ON game.xidach_guest_bet TO admin_board_reader;
