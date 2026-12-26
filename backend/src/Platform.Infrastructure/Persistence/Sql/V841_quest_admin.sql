-- The quests at the admin panel ("Nhiệm vụ", ticket 06 item 2; over V775's lobby.quest): the owner makes a quest, changes it, turns it off,
-- orders it, removes one nobody has claimed, and sees who has been paid. V841.
--
-- V775 said the catalog is changed by a migration alone; from here the admin panel changes it, by the same shape the banners use (V530):
--   * The writes are SECURITY DEFINER functions owned by quest_writer, a NOLOGIN role that holds exactly the grants on lobby.quest they
--     need and nothing else (CLAUDE.md §3.3). One advisory lock serialises them, so a new quest's id and place are the owner's alone to
--     pick, and two admins at once cannot give out one id twice.
--   * The reads are admin_board_reader's, which sees lobby.quest, lobby.quest_claim and the player's name (V140) — never the ledger.
--   * backoffice_app EXECUTEs the functions and nothing else of the tables; the admin host writes its audit row in the same transaction.
--
-- What the admin may NOT do here, and why:
--   * change a quest's group (daily): lobby.quest_claim's foreign key carries it ((id, daily), uq_quest_group), so a quest already paid
--     for would lose its claims. A quest of the other group is a new quest.
--   * remove a quest someone has claimed: the same foreign key refuses it, and the claim rows are never rewritten
--     (trg_quest_claim_refuse_change). Turning it off (enabled = false) takes it off every player's board at once.
-- The CHECKs of V775 have the last word on every field; the admin service refuses the same before the database, so a bad field never
-- reaches it (the client's top-up words among them, ck_quest_content_no_top_up).
--
-- No money here: a reward is paid by the Api's claim (QuestReward 41), out of the promotion budget, and this page only says how much a
-- quest pays. Live: a role, five write functions, two read functions, one index and grants; nothing a running round holds is locked
-- (lobby.quest is read by the Api at each board, a small table).

-- ---------------------------------------------------------------------------------------------------
-- The role that owns the admin's writes (a member of nothing, with no members — checked both ways, as V480's news_mail_writer).
-- ---------------------------------------------------------------------------------------------------

DO $$
DECLARE
    offending text;
BEGIN
    IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'quest_writer') THEN
        CREATE ROLE quest_writer;
    END IF;

    SELECT string_agg(format('%s is a member of %s', m.member::regrole, m.roleid::regrole), '; ')
      INTO offending
      FROM pg_catalog.pg_auth_members AS m
     WHERE m.member = 'quest_writer'::regrole OR m.roleid = 'quest_writer'::regrole;

    IF offending IS NOT NULL THEN
        RAISE EXCEPTION 'quest_writer must not be a member of any role, nor have members: %', offending;
    END IF;
END
$$;

ALTER ROLE quest_writer NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT;

-- The page reads a player's claims newest first, by pages (keyset on the time): from this index alone.
CREATE INDEX ix_quest_claim_claimed ON lobby.quest_claim (claimed_at DESC, player_id DESC);

-- ---------------------------------------------------------------------------------------------------
-- The admin's writes (SECURITY DEFINER, quest_writer)
-- ---------------------------------------------------------------------------------------------------

-- Adds a quest at the end of its group, with everything the page sent. Raises QST02 when the catalog is full: 40 is far past the eight the
-- owner wrote and keeps the client's popup a list one can read.
CREATE FUNCTION lobby.admin_add_quest(
    p_code text, p_daily boolean, p_title text, p_content text, p_measure smallint, p_games smallint[], p_card_tables boolean,
    p_target bigint, p_reward bigint, p_lobby_game_id text, p_enabled boolean) RETURNS smallint
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE
    v_id smallint;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('lobby.quest'));
    IF (SELECT count(*) FROM lobby.quest) >= 40 THEN
        RAISE EXCEPTION 'The catalog holds at most 40 quests.' USING ERRCODE = 'QST02';
    END IF;

    INSERT INTO lobby.quest (id, code, daily, title, content, measure, games, card_tables, target, reward, lobby_game_id, position, enabled)
    VALUES (
        (SELECT coalesce(max(q.id), 0) + 1 FROM lobby.quest AS q),
        p_code, p_daily, p_title, p_content, p_measure, p_games, p_card_tables, p_target, p_reward, p_lobby_game_id,
        (SELECT coalesce(max(q.position), 0) + 1 FROM lobby.quest AS q WHERE q.daily = p_daily),
        p_enabled)
    RETURNING id INTO v_id;
    RETURN v_id;
END
$$;

-- Changes a quest, its group apart. False when there is no such quest.
CREATE FUNCTION lobby.admin_update_quest(
    p_id smallint, p_code text, p_title text, p_content text, p_measure smallint, p_games smallint[], p_card_tables boolean,
    p_target bigint, p_reward bigint, p_lobby_game_id text, p_enabled boolean) RETURNS boolean
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('lobby.quest'));
    UPDATE lobby.quest
       SET code = p_code, title = p_title, content = p_content, measure = p_measure, games = p_games, card_tables = p_card_tables,
           target = p_target, reward = p_reward, lobby_game_id = p_lobby_game_id, enabled = p_enabled
     WHERE id = p_id;
    RETURN FOUND;
END
$$;

-- Turns a quest on or off (off: it is on nobody's board, and a reward of it cannot be claimed). False when there is no such quest.
CREATE FUNCTION lobby.admin_set_quest_enabled(p_id smallint, p_enabled boolean) RETURNS boolean
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('lobby.quest'));
    UPDATE lobby.quest SET enabled = p_enabled WHERE id = p_id;
    RETURN FOUND;
END
$$;

-- Moves a quest one place up (p_up) or down WITHIN ITS GROUP: the group is numbered 1..n in its order, then the quest swaps with its
-- neighbour. False when there is no such quest, or it is already first (up) / last (down) of its group.
CREATE FUNCTION lobby.admin_move_quest(p_id smallint, p_up boolean) RETURNS boolean
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE
    v_daily boolean;
    v_place smallint;
    v_other smallint;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('lobby.quest'));
    SELECT q.daily INTO v_daily FROM lobby.quest AS q WHERE q.id = p_id;
    IF v_daily IS NULL THEN
        RETURN false;
    END IF;

    UPDATE lobby.quest AS q
       SET position = n.place
      FROM (SELECT x.id, row_number() OVER (ORDER BY x.position, x.id)::smallint AS place
              FROM lobby.quest AS x WHERE x.daily = v_daily) AS n
     WHERE q.id = n.id AND q.position <> n.place;

    SELECT q.position INTO v_place FROM lobby.quest AS q WHERE q.id = p_id;
    SELECT q.id INTO v_other
      FROM lobby.quest AS q
     WHERE q.daily = v_daily AND q.position = v_place + CASE WHEN p_up THEN -1 ELSE 1 END;
    IF v_other IS NULL THEN
        RETURN false;
    END IF;

    UPDATE lobby.quest SET position = v_place WHERE id = v_other;
    UPDATE lobby.quest SET position = v_place + CASE WHEN p_up THEN -1 ELSE 1 END WHERE id = p_id;
    RETURN true;
END
$$;

-- Removes a quest and returns what it was (for the admin host's audit row); NULL when there is no such quest. A quest someone has claimed
-- is refused by lobby.quest_claim's foreign key (23503), never by a count read here.
CREATE FUNCTION lobby.admin_delete_quest(p_id smallint) RETURNS jsonb
    LANGUAGE plpgsql SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
DECLARE
    v_was jsonb;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtext('lobby.quest'));
    DELETE FROM lobby.quest WHERE id = p_id
    RETURNING jsonb_build_object(
        'code', code, 'daily', daily, 'title', title, 'measure', measure, 'games', games, 'cardTables', card_tables,
        'target', target, 'reward', reward, 'lobbyGameId', lobby_game_id, 'enabled', enabled)
         INTO v_was;
    RETURN v_was;
END
$$;

-- ---------------------------------------------------------------------------------------------------
-- The page's reads (admin_board_reader)
-- ---------------------------------------------------------------------------------------------------

-- Every quest in the board's order, with what it has paid in all and since p_day_start (the business day's start, which the admin service
-- works out through BusinessCalendar — CLAUDE.md rule 14: never a date of the database's).
CREATE FUNCTION lobby.admin_quests(p_day_start timestamptz) RETURNS jsonb
    LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
    SELECT coalesce(jsonb_agg(
               jsonb_build_object(
                   'id', q.id, 'code', q.code, 'daily', q.daily, 'title', q.title, 'content', q.content, 'measure', q.measure,
                   'games', q.games, 'cardTables', q.card_tables, 'target', q.target, 'reward', q.reward,
                   'lobbyGameId', q.lobby_game_id, 'position', q.position, 'enabled', q.enabled, 'createdAt', q.created_at,
                   'claims', paid.claims, 'paid', paid.coins, 'claimsToday', paid.claims_today, 'paidToday', paid.coins_today)
               ORDER BY q.daily DESC, q.position, q.id), '[]'::jsonb)
      FROM lobby.quest AS q
      LEFT JOIN LATERAL (
          SELECT count(*) AS claims,
                 coalesce(sum(k.amount), 0)::bigint AS coins,
                 count(*) FILTER (WHERE k.claimed_at >= p_day_start) AS claims_today,
                 coalesce(sum(k.amount) FILTER (WHERE k.claimed_at >= p_day_start), 0)::bigint AS coins_today
            FROM lobby.quest_claim AS k
           WHERE k.quest_id = q.id) AS paid ON true
$$;

-- Who has been paid, newest first: one page of p_limit, from before p_before (NULL: from the newest), of quest p_quest_id (NULL: every
-- quest). From ix_quest_claim_claimed.
CREATE FUNCTION lobby.admin_quest_claims(p_quest_id smallint, p_before timestamptz, p_limit integer) RETURNS jsonb
    LANGUAGE sql STABLE SECURITY DEFINER SET search_path = pg_catalog, pg_temp AS $$
    SELECT coalesce(jsonb_agg(
               jsonb_build_object(
                   'playerId', k.player_id, 'username', p.username, 'questId', k.quest_id, 'code', q.code, 'daily', k.daily,
                   'period', k.period, 'amount', k.amount, 'claimedAt', k.claimed_at)
               ORDER BY k.claimed_at DESC, k.player_id DESC), '[]'::jsonb)
      FROM (SELECT c.player_id, c.quest_id, c.daily, c.period, c.amount, c.claimed_at
              FROM lobby.quest_claim AS c
             WHERE (p_quest_id IS NULL OR c.quest_id = p_quest_id)
               AND (p_before IS NULL OR c.claimed_at < p_before)
             ORDER BY c.claimed_at DESC, c.player_id DESC
             LIMIT least(greatest(p_limit, 1), 200)) AS k
      JOIN lobby.quest AS q ON q.id = k.quest_id
      JOIN identity.player AS p ON p.id = k.player_id
$$;

-- ---------------------------------------------------------------------------------------------------
-- Grants
-- ---------------------------------------------------------------------------------------------------

GRANT USAGE ON SCHEMA lobby TO quest_writer, backoffice_app;

-- The writer reads what its UPDATE and DELETE name (V486's lesson: a WHERE needs SELECT on its columns) and nothing else of the database.
GRANT SELECT, DELETE ON lobby.quest TO quest_writer;
GRANT INSERT (id, code, daily, title, content, measure, games, card_tables, target, reward, lobby_game_id, position, enabled)
    ON lobby.quest TO quest_writer;
GRANT UPDATE (code, title, content, measure, games, card_tables, target, reward, lobby_game_id, position, enabled)
    ON lobby.quest TO quest_writer;
ALTER FUNCTION lobby.admin_add_quest(text, boolean, text, text, smallint, smallint[], boolean, bigint, bigint, text, boolean)
    OWNER TO quest_writer;
ALTER FUNCTION lobby.admin_update_quest(smallint, text, text, text, smallint, smallint[], boolean, bigint, bigint, text, boolean)
    OWNER TO quest_writer;
ALTER FUNCTION lobby.admin_set_quest_enabled(smallint, boolean) OWNER TO quest_writer;
ALTER FUNCTION lobby.admin_move_quest(smallint, boolean) OWNER TO quest_writer;
ALTER FUNCTION lobby.admin_delete_quest(smallint) OWNER TO quest_writer;

GRANT SELECT ON lobby.quest TO admin_board_reader;
GRANT SELECT ON lobby.quest_claim TO admin_board_reader;
ALTER FUNCTION lobby.admin_quests(timestamptz) OWNER TO admin_board_reader;
ALTER FUNCTION lobby.admin_quest_claims(smallint, timestamptz, integer) OWNER TO admin_board_reader;

-- backoffice_app EXECUTEs the functions, and nothing else of the tables.
REVOKE ALL ON FUNCTION lobby.admin_add_quest(text, boolean, text, text, smallint, smallint[], boolean, bigint, bigint, text, boolean) FROM PUBLIC;
REVOKE ALL ON FUNCTION lobby.admin_update_quest(smallint, text, text, text, smallint, smallint[], boolean, bigint, bigint, text, boolean) FROM PUBLIC;
REVOKE ALL ON FUNCTION lobby.admin_set_quest_enabled(smallint, boolean) FROM PUBLIC;
REVOKE ALL ON FUNCTION lobby.admin_move_quest(smallint, boolean) FROM PUBLIC;
REVOKE ALL ON FUNCTION lobby.admin_delete_quest(smallint) FROM PUBLIC;
REVOKE ALL ON FUNCTION lobby.admin_quests(timestamptz) FROM PUBLIC;
REVOKE ALL ON FUNCTION lobby.admin_quest_claims(smallint, timestamptz, integer) FROM PUBLIC;
GRANT EXECUTE ON FUNCTION lobby.admin_add_quest(text, boolean, text, text, smallint, smallint[], boolean, bigint, bigint, text, boolean) TO backoffice_app;
GRANT EXECUTE ON FUNCTION lobby.admin_update_quest(smallint, text, text, text, smallint, smallint[], boolean, bigint, bigint, text, boolean) TO backoffice_app;
GRANT EXECUTE ON FUNCTION lobby.admin_set_quest_enabled(smallint, boolean) TO backoffice_app;
GRANT EXECUTE ON FUNCTION lobby.admin_move_quest(smallint, boolean) TO backoffice_app;
GRANT EXECUTE ON FUNCTION lobby.admin_delete_quest(smallint) TO backoffice_app;
GRANT EXECUTE ON FUNCTION lobby.admin_quests(timestamptz) TO backoffice_app;
GRANT EXECUTE ON FUNCTION lobby.admin_quest_claims(smallint, timestamptz, integer) TO backoffice_app;
