-- V540 (stamp 20261127120000): the admin's player detail page, part A — reads only (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §2; the owner,
-- 2026-11-27: "xem mọi thứ về một người").
--
--   identity.admin_player_profile(player)            who the player is: names, kind, label, status, when and where the account was made,
--                                                    the avatar, the verified number and its Telegram user, the email, the newest login.
--   game.admin_player_money(player)                  the money the player has outside rounds: the accounts it owns, its open Bắn Cá and
--                                                    Trên Dưới sessions, its withdrawals held, and what its money orders and giftcodes
--                                                    added up to.
--   game.admin_player_seats(player)                  where the database knows the player is: the seats it holds, its live login.
--   identity.admin_player_logins(player, before, n)  its logins, newest first: when, until when, why they ended, from where, on what.
--   game.admin_player_statement(player, before, n)   its main account's entries, newest first, each with its reference and the game it
--                                                    belongs to — the ledger's raw rows (P7b keeps 30 days of them).
--   game.admin_player_nets(player, from)             its main account's net since an instant, by game — every game, from the raw rows.
--   game.admin_player_lifetime(player)               its lifetime by game, as the statistics count it (report.player_lifetime).
--   game.admin_player_mail(player, before, n)       the mail in its box, newest first.
--   game.admin_player_giftcodes(player, before, n)   the giftcodes it took, newest first.
--
-- Every function is admin_board_reader's (SECURITY DEFINER, the path pinned), EXECUTE only to backoffice_app — which still reads no
-- password hash. The full number, the email, the addresses and devices leave the database; the admin host masks or drops them for an
-- admin who is not a superadmin (the owner, 2026-11-27, Q9). The audit trail backoffice_app reads itself (V030); an index for it here.
-- Live: functions created, grants, one index on audit.event (small: the admins' acts and sign-ins).

-- What admin_board_reader reads that it did not: the columns below only (it reads many others already, V140 onwards).
GRANT SELECT (id, username, display_name, kind, label, status, created_at, created_ip, is_test_account, avatar_id) ON identity.player TO admin_board_reader;
GRANT SELECT (player_id, phone, telegram_user_id, linked_at) ON identity.phone_link TO admin_board_reader;
GRANT SELECT (player_id, email, set_at) ON identity.player_email TO admin_board_reader;
GRANT SELECT (id, player_id, created_at, last_used_at, expires_at, revoked_at, revoke_reason, device_id, platform_id, ip, user_agent)
    ON identity.login TO admin_board_reader;
GRANT SELECT (id, account_id, transaction_id, amount, balance_after, account_seq, created_at) ON ledger.entry TO admin_board_reader;
GRANT SELECT (id, kind, reference_kind, reference_id, created_at) ON ledger.transaction TO admin_board_reader;
GRANT SELECT (id, kind, owner_id, balance, asset) ON ledger.account TO admin_board_reader;
GRANT SELECT (id, player_id, sender, title, sent_at, sent_by, read_at, deleted_at) ON lobby.mail TO admin_board_reader;
GRANT SELECT (id, player_id, amount, source, status, created_at, done_at) ON game.admin_money_adjust TO admin_board_reader;
GRANT SELECT (id, campaign_id, code_id, player_id, amount, redeemed_at) ON game.giftcode_redemption TO admin_board_reader;
GRANT SELECT (id, table_id, seat, player_id, seated_at, left_at) ON game.card_seat TO admin_board_reader;
GRANT SELECT (id, game_id) ON game.card_table TO admin_board_reader;
GRANT SELECT (id, game_id, table_id, seat_no, player_id, sat_at, left_at) ON game.poker_seat TO admin_board_reader;
GRANT SELECT (id, table_id, player_id, seat_no, joined_at, left_at) ON game.chan_seat TO admin_board_reader;
GRANT SELECT (id, table_id, player_id, joined_at, left_at) ON game.coup_seat TO admin_board_reader;
GRANT SELECT (id, table_id, player_id, joined_at, left_at) ON game.xidach_seat TO admin_board_reader;
GRANT SELECT (id, game_id) ON game.xidach_table TO admin_board_reader;
GRANT SELECT (id, game_id, room, seat, player_id, joined_at, left_at) ON game.blackjack_seat TO admin_board_reader;
GRANT SELECT (id, game_id, player_id, stake, status, credit, started_at) ON game.trenduoi_session TO admin_board_reader;
GRANT SELECT (id, game_id, player_id, desk_id, seat, status, buy_in, top_ups, opened_at) ON game.banca_session TO admin_board_reader;
-- The game a reference belongs to: every round table's (id, game_id), and the few references that are not a round.
GRANT SELECT (id, game_id) ON game.round, game.sicbo_round, game.xocdia_round, game.baucua_round, game.rongho_round, game.roulette_round,
    game.xeng_round, game.sunrong_round, game.qilin_round, game.xidach_round, game.coup_round, game.baccarat_round, game.blackjack_round,
    game.aviator_round, game.keno_round, game.chan_round, game.live_bet_round, game.card_round, game.lode_draw, game.slot_spin,
    game.slot_gamble, game.cc30_slot_session, game.jackpot_pop, game.live_tip, game.poker_hand
    TO admin_board_reader;

-- The admin's page reads a player's trail by its target ('player:<id>'), newest first.
CREATE INDEX ix_audit_event_target ON audit.event (target, id DESC) WHERE target IS NOT NULL;

-- The game (gid) a ledger reference belongs to, or NULL: a reference of no game (the safe, a money order, a giftcode) or a row P7b
-- compacted. One read by primary key; reference kinds as Platform.Core's LedgerReferenceKind numbers them.
CREATE FUNCTION game.admin_reference_game(p_kind smallint, p_id bigint)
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
           END
$$;

CREATE FUNCTION identity.admin_player_profile(p_player bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object(
               'id', p.id, 'username', p.username, 'displayName', p.display_name, 'kind', p.kind, 'label', p.label,
               'effectiveLabel', coalesce(p.label, p.kind), 'status', p.status, 'isTestAccount', p.is_test_account,
               'createdAt', p.created_at, 'createdIp', host(p.created_ip), 'avatarId', p.avatar_id,
               'phone', (SELECT jsonb_build_object('phone', l.phone, 'telegramUserId', l.telegram_user_id, 'linkedAt', l.linked_at)
                           FROM identity.phone_link AS l WHERE l.player_id = p.id),
               'email', (SELECT jsonb_build_object('email', e.email, 'setAt', e.set_at)
                           FROM identity.player_email AS e WHERE e.player_id = p.id),
               -- The newest login, by its player index; whether it lives is the admin host's reading (the application's clock).
               'login', (SELECT jsonb_build_object('id', l.id, 'createdAt', l.created_at, 'lastUsedAt', l.last_used_at,
                                                   'expiresAt', l.expires_at, 'revokedAt', l.revoked_at, 'revokeReason', l.revoke_reason)
                           FROM identity.login AS l WHERE l.player_id = p.id ORDER BY l.id DESC LIMIT 1))
      FROM identity.player AS p
     WHERE p.id = p_player
$$;

CREATE FUNCTION game.admin_player_money(p_player bigint)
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

CREATE FUNCTION game.admin_player_seats(p_player bigint)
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
              FROM game.trenduoi_session AS s WHERE s.player_id = p_player AND s.status = 1) AS x
$$;

CREATE FUNCTION identity.admin_player_logins(p_player bigint, p_before bigint, p_limit integer)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT coalesce(jsonb_agg(o.line ORDER BY o.id DESC), '[]'::jsonb)
      FROM (SELECT l.id, jsonb_build_object(
                       'id', l.id, 'createdAt', l.created_at, 'lastUsedAt', l.last_used_at, 'expiresAt', l.expires_at,
                       'revokedAt', l.revoked_at, 'revokeReason', l.revoke_reason, 'ip', host(l.ip), 'userAgent', l.user_agent,
                       'deviceId', l.device_id, 'platformId', l.platform_id) AS line
              FROM identity.login AS l
             WHERE l.player_id = p_player AND (p_before IS NULL OR l.id < p_before)
             ORDER BY l.id DESC
             LIMIT greatest(1, least(coalesce(p_limit, 50), 200))) AS o
$$;

CREATE FUNCTION game.admin_player_statement(p_player bigint, p_before bigint, p_limit integer)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    -- The main account's entries by (account_id, account_seq): the newest first, before an account_seq.
    WITH main AS (SELECT a.id FROM ledger.account AS a WHERE a.kind = 1 AND a.owner_id = p_player AND a.asset = 1),
    page AS (SELECT e.account_seq, e.amount, e.balance_after, e.created_at, t.kind AS tx_kind, t.reference_kind, t.reference_id
               FROM main
               JOIN ledger.entry AS e ON e.account_id = main.id
               JOIN ledger.transaction AS t ON t.id = e.transaction_id
              WHERE p_before IS NULL OR e.account_seq < p_before
              ORDER BY e.account_seq DESC
              LIMIT greatest(1, least(coalesce(p_limit, 50), 200)))
    SELECT coalesce(jsonb_agg(jsonb_build_object(
               'seq', p.account_seq, 'at', p.created_at, 'amount', p.amount, 'balanceAfter', p.balance_after, 'txKind', p.tx_kind,
               'refKind', p.reference_kind, 'refId', p.reference_id,
               'gameId', CASE WHEN p.reference_kind IS NOT NULL AND p.reference_id IS NOT NULL
                              THEN game.admin_reference_game(p.reference_kind, p.reference_id) END)
             ORDER BY p.account_seq DESC), '[]'::jsonb)
      FROM page AS p
$$;

CREATE FUNCTION game.admin_player_nets(p_player bigint, p_from timestamptz)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    -- Every main-account entry since p_from (the caller's clock), by game: a reference of no game counts under its reference kind.
    WITH main AS (SELECT a.id FROM ledger.account AS a WHERE a.kind = 1 AND a.owner_id = p_player AND a.asset = 1),
    moves AS (SELECT e.amount, t.reference_kind, t.reference_id,
                     CASE WHEN t.reference_kind IS NOT NULL AND t.reference_id IS NOT NULL
                          THEN game.admin_reference_game(t.reference_kind, t.reference_id) END AS game_id
                FROM main
                JOIN ledger.entry AS e ON e.account_id = main.id
                JOIN ledger.transaction AS t ON t.id = e.transaction_id
               WHERE e.created_at >= p_from)
    SELECT coalesce(jsonb_agg(jsonb_build_object('gameId', g.game_id, 'refKind', g.ref_kind, 'entries', g.entries, 'references', g.refs,
                                                 'net', g.net)
                              ORDER BY g.game_id NULLS LAST, g.ref_kind), '[]'::jsonb)
      FROM (SELECT m.game_id, CASE WHEN m.game_id IS NULL THEN m.reference_kind END AS ref_kind, count(*) AS entries,
                   count(DISTINCT (m.reference_kind, m.reference_id)) AS refs, sum(m.amount)::bigint AS net
              FROM moves AS m
             GROUP BY 1, 2) AS g
$$;

CREATE FUNCTION game.admin_player_lifetime(p_player bigint)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT coalesce(jsonb_agg(jsonb_build_object('gameId', l.game_id, 'rounds', l.rounds, 'voidedRounds', l.voided_rounds, 'staked', l.staked,
                                                 'won', l.won, 'lost', l.lost, 'rake', l.rake, 'net', l.won - l.lost)
                              ORDER BY l.game_id), '[]'::jsonb)
      FROM report.player_lifetime(p_player) AS l
$$;

CREATE FUNCTION game.admin_player_mail(p_player bigint, p_before bigint, p_limit integer)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    -- The mail still in the box (the box's index); a mail the player deleted is gone from it, as from the player's view.
    SELECT coalesce(jsonb_agg(o.line ORDER BY o.id DESC), '[]'::jsonb)
      FROM (SELECT m.id, jsonb_build_object('id', m.id, 'sender', m.sender, 'title', m.title, 'sentAt', m.sent_at, 'sentBy', m.sent_by,
                                            'readAt', m.read_at) AS line
              FROM lobby.mail AS m
             WHERE m.player_id = p_player AND m.deleted_at IS NULL AND (p_before IS NULL OR m.id < p_before)
             ORDER BY m.id DESC
             LIMIT greatest(1, least(coalesce(p_limit, 50), 200))) AS o
$$;

CREATE FUNCTION game.admin_player_giftcodes(p_player bigint, p_before bigint, p_limit integer)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT coalesce(jsonb_agg(o.line ORDER BY o.id DESC), '[]'::jsonb)
      FROM (SELECT r.id, jsonb_build_object('id', r.id, 'campaignId', r.campaign_id, 'codeId', r.code_id, 'amount', r.amount,
                                            'redeemedAt', r.redeemed_at) AS line
              FROM game.giftcode_redemption AS r
             WHERE r.player_id = p_player AND (p_before IS NULL OR r.id < p_before)
             ORDER BY r.id DESC
             LIMIT greatest(1, least(coalesce(p_limit, 50), 200))) AS o
$$;

ALTER FUNCTION game.admin_reference_game(smallint, bigint) OWNER TO admin_board_reader;
ALTER FUNCTION identity.admin_player_profile(bigint) OWNER TO admin_board_reader;
ALTER FUNCTION game.admin_player_money(bigint) OWNER TO admin_board_reader;
ALTER FUNCTION game.admin_player_seats(bigint) OWNER TO admin_board_reader;
ALTER FUNCTION identity.admin_player_logins(bigint, bigint, integer) OWNER TO admin_board_reader;
ALTER FUNCTION game.admin_player_statement(bigint, bigint, integer) OWNER TO admin_board_reader;
ALTER FUNCTION game.admin_player_nets(bigint, timestamptz) OWNER TO admin_board_reader;
ALTER FUNCTION game.admin_player_lifetime(bigint) OWNER TO admin_board_reader;
ALTER FUNCTION game.admin_player_mail(bigint, bigint, integer) OWNER TO admin_board_reader;
ALTER FUNCTION game.admin_player_giftcodes(bigint, bigint, integer) OWNER TO admin_board_reader;

REVOKE ALL ON FUNCTION game.admin_reference_game(smallint, bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION identity.admin_player_profile(bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_player_money(bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_player_seats(bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION identity.admin_player_logins(bigint, bigint, integer) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_player_statement(bigint, bigint, integer) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_player_nets(bigint, timestamptz) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_player_lifetime(bigint) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_player_mail(bigint, bigint, integer) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_player_giftcodes(bigint, bigint, integer) FROM PUBLIC;

-- admin_reference_game is called by the statement and the nets, as their owner: it is not the page's.
GRANT EXECUTE ON FUNCTION identity.admin_player_profile(bigint) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_player_money(bigint) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_player_seats(bigint) TO backoffice_app;
GRANT EXECUTE ON FUNCTION identity.admin_player_logins(bigint, bigint, integer) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_player_statement(bigint, bigint, integer) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_player_nets(bigint, timestamptz) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_player_lifetime(bigint) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_player_mail(bigint, bigint, integer) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_player_giftcodes(bigint, bigint, integer) TO backoffice_app;
