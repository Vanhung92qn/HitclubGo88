-- V1133: the admin's page of a player holds the games that came after it (the lead, 2026-12-29; docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §2).
-- Four of V540's functions, replaced with every line they had:
--   * game.admin_reference_game: the nine games with a reference kind of their own since — Keno 2415 (38), Bát Môn (39), Tam Hoa (40),
--     Đào Vàng (47), Plinko (48), Number Game (49), Hắc Hồng (50), Cò Quay Nga (51), Long Tu (52). The page read "Loại 39" for their money
--     in "Lãi lỗ theo game", and a dash in the statement.
--   * game.admin_player_money, 'daoVang': an open Đào Vàng session. It holds its stake outside the main account for up to half an hour
--     after its last rock, as a Trên Dưới session does, and the page told of nothing.
--   * game.admin_player_seats, family 'daovang': that session, as where the player is.
--   * game.admin_player_lifetime: the same nine games, which the statistics do not count (report.round_positions, V357): their rounds were in
--     no line of "Trọn đời", and the page's note named other games as the missing ones.
--
-- Their owner (admin_board_reader) and who runs them stay. It reads each of these tables already, for their own games' pages, but Plinko's
-- spins: here, what a spin was and what it moved, never where its balls fell.
-- LobbyGameNamesTests holds the kinds against Platform.Core's LedgerReferenceKind: a new kind with no line here, and no name of its own on
-- the page, turns it red; and so does a game whose rounds the lifetime counts nowhere, or twice.
--
-- Live-safe: functions replaced in place, one grant. The admin host still serving meanwhile reads every key it knows.

GRANT SELECT (id, game_id, player_id, total_bet, bins_won, wheel_won, mini_won, jackpot_won) ON game.plinko_spin TO admin_board_reader;

-- The game (gid) a ledger reference belongs to, or NULL: a reference of no game (the safe, a money order, a giftcode) or a row P7b
-- compacted. One read by primary key; reference kinds as Platform.Core's LedgerReferenceKind numbers them.
CREATE OR REPLACE FUNCTION game.admin_reference_game(p_kind smallint, p_id bigint)
    RETURNS smallint
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT CASE p_kind
               WHEN 2  THEN (SELECT r.game_id FROM game.round AS r WHERE r.id = p_id)
               WHEN 3  THEN (SELECT r.game_id FROM game.card_round AS r WHERE r.id = p_id)
               WHEN 5  THEN (SELECT r.game_id FROM game.sicbo_round AS r WHERE r.id = p_id)
               WHEN 6  THEN (SELECT r.game_id FROM game.xocdia_round AS r WHERE r.id = p_id)
               WHEN 7  THEN (SELECT r.game_id FROM game.baucua_round AS r WHERE r.id = p_id)
               WHEN 9  THEN (SELECT r.game_id FROM game.card_round AS r WHERE r.id = p_id)
               WHEN 10 THEN (SELECT t.game_id FROM game.card_seat AS s JOIN game.card_table AS t ON t.id = s.table_id WHERE s.id = p_id)
               WHEN 11 THEN (SELECT r.game_id FROM game.baccarat_round AS r WHERE r.id = p_id)
               WHEN 12 THEN (SELECT r.game_id FROM game.rongho_round AS r WHERE r.id = p_id)
               WHEN 13 THEN (SELECT r.game_id FROM game.lode_draw AS r WHERE r.id = p_id)
               WHEN 14 THEN (SELECT r.game_id FROM game.blackjack_round AS r WHERE r.id = p_id)
               WHEN 15 THEN (SELECT r.game_id FROM game.slot_spin AS r WHERE r.id = p_id)
               WHEN 16 THEN (SELECT r.game_id FROM game.trenduoi_session AS r WHERE r.id = p_id)
               WHEN 17 THEN (SELECT r.game_id FROM game.roulette_round AS r WHERE r.id = p_id)
               WHEN 18 THEN (SELECT r.game_id FROM game.aviator_round AS r WHERE r.id = p_id)
               WHEN 19 THEN (SELECT r.game_id FROM game.slot_gamble AS r WHERE r.id = p_id)
               WHEN 20 THEN (SELECT r.game_id FROM game.sunrong_round AS r WHERE r.id = p_id)
               WHEN 21 THEN (SELECT r.game_id FROM game.keno_round AS r WHERE r.id = p_id)
               WHEN 22 THEN (SELECT r.game_id FROM game.xeng_round AS r WHERE r.id = p_id)
               WHEN 23 THEN (SELECT r.game_id FROM game.xidach_round AS r WHERE r.id = p_id)
               WHEN 24 THEN (SELECT r.game_id FROM game.jackpot_pop AS r WHERE r.id = p_id)
               WHEN 25 THEN (SELECT r.game_id FROM game.cc30_slot_session AS r WHERE r.id = p_id)
               WHEN 26 THEN (SELECT r.game_id FROM game.qilin_round AS r WHERE r.id = p_id)
               WHEN 27 THEN (SELECT r.game_id FROM game.poker_hand AS r WHERE r.id = p_id)
               WHEN 28 THEN (SELECT r.game_id FROM game.chan_round AS r WHERE r.id = p_id)
               WHEN 29 THEN (SELECT r.game_id FROM game.coup_round AS r WHERE r.id = p_id)
               WHEN 30 THEN (SELECT r.game_id FROM game.banca_session AS r WHERE r.id = p_id)
               WHEN 31 THEN (SELECT r.game_id FROM game.poker_seat AS r WHERE r.id = p_id)
               WHEN 32 THEN (SELECT r.game_id FROM game.live_bet_round AS r WHERE r.id = p_id)
               WHEN 33 THEN (SELECT r.game_id FROM game.live_tip AS r WHERE r.id = p_id)
               -- A live jackpot pop is referenced by our round (V389).
               WHEN 34 THEN (SELECT r.game_id FROM game.live_bet_round AS r WHERE r.id = p_id)
               WHEN 38 THEN (SELECT r.game_id FROM game.keno_twenty_of_eighty_round AS r WHERE r.id = p_id)
               WHEN 39 THEN (SELECT r.game_id FROM game.batmon_round AS r WHERE r.id = p_id)
               WHEN 40 THEN (SELECT r.game_id FROM game.tamhoa_round AS r WHERE r.id = p_id)
               WHEN 47 THEN (SELECT r.game_id FROM game.daovang_session AS r WHERE r.id = p_id)
               WHEN 48 THEN (SELECT r.game_id FROM game.plinko_spin AS r WHERE r.id = p_id)
               WHEN 49 THEN (SELECT r.game_id FROM game.number_game_round AS r WHERE r.id = p_id)
               WHEN 50 THEN (SELECT r.game_id FROM game.hachong_round AS r WHERE r.id = p_id)
               WHEN 51 THEN (SELECT r.game_id FROM game.russianroulette_round AS r WHERE r.id = p_id)
               WHEN 52 THEN (SELECT r.game_id FROM game.longtu_round AS r WHERE r.id = p_id)
           END
$$;

CREATE OR REPLACE FUNCTION game.admin_player_money(p_player bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object(
               -- The accounts the player owns: main 1, safe 2, card table stack 3, Poker table stack 69.
               'accounts', coalesce((SELECT jsonb_agg(jsonb_build_object('kind', a.kind, 'balance', a.balance) ORDER BY a.kind)
                                       FROM ledger.account AS a
                                      WHERE a.owner_id = p_player AND a.kind IN (1, 2, 3, 69) AND a.asset = 1), '[]'::jsonb),
               -- An open Bắn Cá session and what its escrow (72, owned by the session) holds.
               'banca', (SELECT jsonb_build_object('id', s.id, 'gameId', s.game_id, 'deskId', s.desk_id, 'seat', s.seat,
                                                   'buyIn', s.buy_in, 'topUps', s.top_ups, 'openedAt', s.opened_at,
                                                   'escrow', (SELECT a.balance FROM ledger.account AS a
                                                               WHERE a.kind = 72 AND a.owner_id = s.id AND a.asset = 1))
                           FROM game.banca_session AS s WHERE s.player_id = p_player AND s.status = 1),
               -- An open Trên Dưới session: the credit its escrow (29) holds.
               'trenDuoi', (SELECT jsonb_build_object('id', s.id, 'gameId', s.game_id, 'stake', s.stake, 'credit', s.credit,
                                                      'startedAt', s.started_at)
                              FROM game.trenduoi_session AS s WHERE s.player_id = p_player AND s.status = 1),
               -- An open Đào Vàng session (V880): the stake its escrow (79) holds, the rocks of gold so far, and what taking the money now
               -- pays. Not the board: where its bombs are is not told before it ends.
               'daoVang', (SELECT jsonb_build_object('id', s.id, 'gameId', s.game_id, 'stake', s.stake, 'gold', s.gold, 'held', s.held,
                                                     'startedAt', s.started_at)
                             FROM game.daovang_session AS s WHERE s.player_id = p_player AND s.status = 1),
               -- The player's withdrawal requests still held (91, owned by the request), awaiting the admin's decision.
               'withdrawalsHeld', coalesce((SELECT jsonb_agg(jsonb_build_object('id', m.id, 'amount', -m.amount, 'createdAt', m.created_at,
                                                                                 'held', h.balance) ORDER BY m.id DESC)
                                              FROM game.admin_money_adjust AS m
                                              JOIN ledger.account AS h ON h.kind = 91 AND h.owner_id = m.id AND h.asset = 1
                                             WHERE m.player_id = p_player AND h.balance > 0), '[]'::jsonb),
               -- What the money orders done (status 2, V475) added up to, by source (1 the admin's, 2 the player's requests) and direction.
               'orders', (SELECT jsonb_build_object(
                                     'deposited', coalesce(sum(m.amount) FILTER (WHERE m.source = 2 AND m.amount > 0), 0),
                                     'withdrawn', coalesce(-sum(m.amount) FILTER (WHERE m.source = 2 AND m.amount < 0), 0),
                                     'added', coalesce(sum(m.amount) FILTER (WHERE m.source = 1 AND m.amount > 0), 0),
                                     'taken', coalesce(-sum(m.amount) FILTER (WHERE m.source = 1 AND m.amount < 0), 0))
                            FROM game.admin_money_adjust AS m
                           WHERE m.player_id = p_player AND m.status = 2),
               'giftcodes', (SELECT jsonb_build_object('count', count(*), 'amount', coalesce(sum(r.amount), 0))
                               FROM game.giftcode_redemption AS r WHERE r.player_id = p_player))
$$;

CREATE OR REPLACE FUNCTION game.admin_player_seats(p_player bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    -- Each table keeps one open seat a player (its unique index WHERE left_at IS NULL): at most one row each.
    SELECT coalesce(jsonb_agg(x.line ORDER BY x.since DESC), '[]'::jsonb)
      FROM (SELECT jsonb_build_object('family', 'card', 'gameId', t.game_id, 'tableId', s.table_id, 'seat', s.seat, 'since', s.seated_at) AS line,
                   s.seated_at AS since
              FROM game.card_seat AS s JOIN game.card_table AS t ON t.id = s.table_id
             WHERE s.player_id = p_player AND s.left_at IS NULL
            UNION ALL
            SELECT jsonb_build_object('family', 'poker', 'gameId', s.game_id, 'tableId', s.table_id, 'seat', s.seat_no, 'since', s.sat_at), s.sat_at
              FROM game.poker_seat AS s WHERE s.player_id = p_player AND s.left_at IS NULL
            UNION ALL
            SELECT jsonb_build_object('family', 'chan', 'gameId', 408, 'tableId', s.table_id, 'seat', s.seat_no, 'since', s.joined_at), s.joined_at
              FROM game.chan_seat AS s WHERE s.player_id = p_player AND s.left_at IS NULL
            UNION ALL
            SELECT jsonb_build_object('family', 'coup', 'gameId', 402, 'tableId', s.table_id, 'since', s.joined_at), s.joined_at
              FROM game.coup_seat AS s WHERE s.player_id = p_player AND s.left_at IS NULL
            UNION ALL
            SELECT jsonb_build_object('family', 'xidach', 'gameId', t.game_id, 'tableId', s.table_id, 'since', s.joined_at), s.joined_at
              FROM game.xidach_seat AS s JOIN game.xidach_table AS t ON t.id = s.table_id
             WHERE s.player_id = p_player AND s.left_at IS NULL
            UNION ALL
            SELECT jsonb_build_object('family', 'blackjack', 'gameId', s.game_id, 'room', s.room, 'seat', s.seat, 'since', s.joined_at), s.joined_at
              FROM game.blackjack_seat AS s WHERE s.player_id = p_player AND s.left_at IS NULL
            UNION ALL
            SELECT jsonb_build_object('family', 'banca', 'gameId', s.game_id, 'deskId', s.desk_id, 'seat', s.seat, 'since', s.opened_at), s.opened_at
              FROM game.banca_session AS s WHERE s.player_id = p_player AND s.status = 1
            UNION ALL
            SELECT jsonb_build_object('family', 'trenduoi', 'gameId', s.game_id, 'since', s.started_at), s.started_at
              FROM game.trenduoi_session AS s WHERE s.player_id = p_player AND s.status = 1
            UNION ALL
            SELECT jsonb_build_object('family', 'daovang', 'gameId', s.game_id, 'since', s.started_at), s.started_at
              FROM game.daovang_session AS s WHERE s.player_id = p_player AND s.status = 1) AS x
$$;

CREATE OR REPLACE FUNCTION game.admin_player_lifetime(p_player bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    -- The games the statistics know (report.player_lifetime, V505), and the nine they do not: P7b neither rolls up nor deletes their
    -- rounds, so their own rows hold all of a player's life. Each position as report.round_positions reckons one: settled (3), what came
    -- back against the stake; voided (4), the stake came back.
    -- 🔴 A game the statistics come to know leaves this list in the same migration, or it counts twice (LobbyGameNamesTests).
    WITH own AS (
        SELECT r.game_id, r.status, p.stake, p.returned
          FROM game.keno_twenty_of_eighty_round_player AS p JOIN game.keno_twenty_of_eighty_round AS r ON r.id = p.round_id
         WHERE p.player_id = p_player AND r.status IN (3, 4)
        UNION ALL
        SELECT r.game_id, r.status, p.stake, p.returned
          FROM game.batmon_round_player AS p JOIN game.batmon_round AS r ON r.id = p.round_id
         WHERE p.player_id = p_player AND r.status IN (3, 4)
        UNION ALL
        SELECT r.game_id, r.status, p.stake, p.returned
          FROM game.tamhoa_round_player AS p JOIN game.tamhoa_round AS r ON r.id = p.round_id
         WHERE p.player_id = p_player AND r.status IN (3, 4)
        UNION ALL
        SELECT r.game_id, r.status, p.stake, p.returned
          FROM game.hachong_round_player AS p JOIN game.hachong_round AS r ON r.id = p.round_id
         WHERE p.player_id = p_player AND r.status IN (3, 4)
        UNION ALL
        SELECT r.game_id, r.status, p.stake, p.returned
          FROM game.russianroulette_round_player AS p JOIN game.russianroulette_round AS r ON r.id = p.round_id
         WHERE p.player_id = p_player AND r.status IN (3, 4)
        UNION ALL
        SELECT r.game_id, r.status, p.stake, p.returned
          FROM game.longtu_round_player AS p JOIN game.longtu_round AS r ON r.id = p.round_id
         WHERE p.player_id = p_player AND r.status IN (3, 4)
        UNION ALL
        -- Number Game: a position a segment, three segments a round. A round voided part way keeps what its settled segments paid.
        SELECT r.game_id, r.status, sum(p.stake)::bigint, sum(p.returned)::bigint
          FROM game.number_game_round_player AS p
          JOIN game.number_game_segment AS s ON s.id = p.segment_id
          JOIN game.number_game_round AS r ON r.id = s.round_id
         WHERE p.player_id = p_player AND r.status IN (3, 4)
         GROUP BY r.id
        UNION ALL
        -- Đào Vàng: a session whose money was taken (2), or a bomb (3), which holds nothing.
        SELECT d.game_id, 3::smallint, d.stake, d.held FROM game.daovang_session AS d WHERE d.player_id = p_player AND d.status IN (2, 3)
        UNION ALL
        -- Plinko: a spin is ended the moment it is written; the mini game of a won try bets nothing.
        SELECT k.game_id, 3::smallint, k.total_bet, k.bins_won + k.wheel_won + k.mini_won + k.jackpot_won
          FROM game.plinko_spin AS k WHERE k.player_id = p_player
    ),
    parts AS (
        SELECT l.game_id, l.rounds, l.voided_rounds, l.staked, l.won, l.lost, l.rake FROM report.player_lifetime(p_player) AS l
        UNION ALL
        SELECT o.game_id, count(*) FILTER (WHERE o.status = 3), count(*) FILTER (WHERE o.status = 4), sum(o.stake)::bigint,
               sum(greatest(n.net, 0))::bigint, sum(greatest(-n.net, 0))::bigint, 0::bigint
          FROM own AS o
         CROSS JOIN LATERAL (SELECT coalesce(o.returned, CASE WHEN o.status = 4 THEN o.stake ELSE 0 END) - o.stake AS net) AS n
         GROUP BY o.game_id
    )
    SELECT coalesce(jsonb_agg(jsonb_build_object('gameId', l.game_id, 'rounds', l.rounds, 'voidedRounds', l.voided_rounds, 'staked', l.staked,
                                                 'won', l.won, 'lost', l.lost, 'rake', l.rake, 'net', l.won - l.lost)
                              ORDER BY l.game_id), '[]'::jsonb)
      FROM parts AS l
$$;
