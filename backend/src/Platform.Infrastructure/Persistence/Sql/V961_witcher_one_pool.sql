-- The Witcher (620): ONE jackpot pool for every bet level, not one a level - and the sessions say which pool they played for.
-- V961: chat 35's own number; EF 20261228161000. It follows V960, which brought the game in with five GRAND pools, one a level.
--
-- Why: the version's client reads a SINGLE jackpot key. Jackpot9985.renderJackpot (T553/Jackpot9985.js:20-31) overrides the
-- family's own (T322/Jackpot.js:98-112) and takes jackpotData[JP_NAMES[0]] - the bare "GRAND" once TWITCHER_JP_ is stripped -
-- so a levelled key (TWITCHER_JP_5_GRAND) leaves the game's jackpot label at 0. A browser run of e2e/genb-witcher-flow.mjs saw
-- exactly that on 2026-12-27. The recorded frames spell the key the same (TutorialDataSpin9985.json trialJpl
-- "TWITCHER_JP_GRAND;..."), and so does the lobby: all four bet tabs of kts_9985 carry mucCuoc "TWITCHER_JP_GRAND". And jud
-- goes out to every socket on the one channel presence-9985-jackpot, so a bare key could not carry a number of one level
-- anyway. One key, therefore one pool: the level-1 one, seeded 10,000 coins of that level (500,000), fed 1 % of whatever a
-- spin really staked. Games.Slots.Witcher.WitcherGame.PoolLevel says the same; Cc30SlotSchemaTests holds the two together.
--
-- Live-safe: a nullable column added and backfilled on game.cc30_slot_session, then set NOT NULL; the guard trigger replaced;
-- two grants; V474's game.slot_admin_jackpots replaced (its two joins read a pop's pool by the session's level); four pool rows
-- of 620 removed. The ALTERs take the table ACCESS EXCLUSIVE for an instant; the migrator gives way after
-- LiveMigration.LockTimeout and tries again.

-- ---------------------------------------------------------------------------------------------------
-- pool_level: the bet level whose pools the session played for. Declared, never worked out again from bet_level
-- (CLAUDE.md section 3.1 rule 5) - the reconciliation reads the pools a session may move by this column.
-- ---------------------------------------------------------------------------------------------------
ALTER TABLE game.cc30_slot_session ADD COLUMN pool_level smallint;

COMMENT ON COLUMN game.cc30_slot_session.pool_level IS
    'The bet level whose pools this session played for (Games.Slots.Cc30.ICc30Slot.PoolBet): its own bet_level for a version that keeps a pool at every level, the one shared level for a version that keeps a single pool (the Witcher, 620: always 1).';

-- Every session so far is of a version that keeps a pool at every bet level, so its pool level IS its bet level: no row of 620
-- can exist (its switch has never been opened) and the versions before it are the family's own.
--
-- The backfill touches every existing row, finished ones included. trg_cc30_slot_session_guard (V280) is a BEFORE UPDATE
-- FOR EACH ROW assert with no WHEN clause, so it fires on this update and refuses it twice over (a finished session never
-- changes; a session moves one version a step). Turn that one trigger off for the backfill alone. Safe: the ADD COLUMN above
-- holds game.cc30_slot_session ACCESS EXCLUSIVE to COMMIT, so no other writer runs while it is off; it is turned back on
-- before any further statement; and on a rollback the whole migration - this included - reverts.
ALTER TABLE game.cc30_slot_session DISABLE TRIGGER trg_cc30_slot_session_guard;

UPDATE game.cc30_slot_session SET pool_level = bet_level WHERE pool_level IS NULL;

ALTER TABLE game.cc30_slot_session ENABLE TRIGGER trg_cc30_slot_session_guard;

ALTER TABLE game.cc30_slot_session ALTER COLUMN pool_level SET NOT NULL;

-- 1 to 10, as bet_level is (V390: the client keys the tenth level "a") - a session of the tenth level backfills to 10 here.
ALTER TABLE game.cc30_slot_session ADD CONSTRAINT ck_cc30_slot_session_pool_level CHECK (pool_level BETWEEN 1 AND 10);

-- V280's INSERT grant names its columns one by one: the runtime role writes the new one with the rest of what a session opens
-- with. It is never updated - no UPDATE grant, and the guard above holds it besides.
GRANT INSERT (pool_level) ON game.cc30_slot_session TO platform_app;

-- What a session was opened with never changes: pool_level joins that tuple. V280's function, one column longer.
CREATE OR REPLACE FUNCTION game.cc30_slot_session_guard() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF OLD.status <> 1 THEN
        RAISE EXCEPTION 'cc30 slot session %: a finished session never changes', OLD.id
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_cc30_slot_session_guard';
    END IF;

    IF (NEW.id, NEW.public_id, NEW.game_id, NEW.player_id, NEW.login_id, NEW.bet_level, NEW.pool_level, NEW.extra_level, NEW.coin,
        NEW.total_bet, NEW.outcome_from, NEW.business_day, NEW.opened_at)
       IS DISTINCT FROM
       (OLD.id, OLD.public_id, OLD.game_id, OLD.player_id, OLD.login_id, OLD.bet_level, OLD.pool_level, OLD.extra_level, OLD.coin,
        OLD.total_bet, OLD.outcome_from, OLD.business_day, OLD.opened_at) THEN
        RAISE EXCEPTION 'cc30 slot session %: what it was opened with never changes', OLD.id
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_cc30_slot_session_guard';
    END IF;

    -- Every update is one step: the client numbers them 1, 2, 3... and leaves the game on a gap (gameStateSlot.ts:682-690).
    IF NEW.version <> OLD.version + 1 THEN
        RAISE EXCEPTION 'cc30 slot session %: a session moves one version a step', OLD.id
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_cc30_slot_session_guard';
    END IF;

    IF NEW.won < OLD.won THEN
        RAISE EXCEPTION 'cc30 slot session %: what a session paid never shrinks', OLD.id
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_cc30_slot_session_guard';
    END IF;

    RETURN NEW;
END;
$$;

-- ---------------------------------------------------------------------------------------------------
-- The admin's Slot section reads a pop's pool by the same column (V474's game.slot_admin_jackpots, two joins): the pops of a
-- period and the last pop of each pool. Read by s.bet_level, a pop from a session of bet level 5 would find no pool of the
-- Witcher at all - the pop line would carry no pool and the pool's "last pop" would stay empty. V474's function, verbatim save
-- those two joins; its owner, its REVOKE and its GRANT stand (CREATE OR REPLACE keeps them).
-- ---------------------------------------------------------------------------------------------------

-- The function runs as admin_board_reader, which is granted its columns one by one (V281, V282, V470, V471).
GRANT SELECT (pool_level) ON game.cc30_slot_session TO admin_board_reader;

CREATE OR REPLACE FUNCTION game.slot_admin_jackpots(p_from timestamptz, p_to timestamptz) RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    WITH spin_pops AS (
        SELECT 'spin' AS family, s.id, s.game_id, s.pool_id, s.stake AS level, NULL::smallint AS tier, s.jackpot_won AS amount, 0::bigint AS boost,
               s.player_id, s.outcome_from AS source, s.created_at AS at
          FROM game.slot_spin AS s
         WHERE s.jackpot_won > 0 AND s.created_at >= p_from AND s.created_at < p_to
    ),
    session_pops AS (
        SELECT 'cc30' AS family, s.id, s.game_id, p.id AS pool_id, s.bet_level::bigint AS level, t.jackpot_tier AS tier, t.jackpot_won AS amount,
               t.boost, s.player_id, s.outcome_from AS source, t.created_at AS at
          FROM game.cc30_slot_step AS t
          JOIN game.cc30_slot_session AS s ON s.id = t.session_id
          LEFT JOIN game.cc30_slot_pool AS p ON p.game_id = s.game_id AND p.bet_level = s.pool_level AND p.tier = t.jackpot_tier
         WHERE t.jackpot_tier IS NOT NULL AND t.created_at >= p_from AND t.created_at < p_to
    ),
    pops AS (
        SELECT * FROM spin_pops UNION ALL SELECT * FROM session_pops
    ),
    -- The last pop of each pool, whenever it was (the raw rows: the compaction's 30 days).
    last_spin_pop AS (
        SELECT DISTINCT ON (s.pool_id) s.pool_id, s.jackpot_won AS amount, s.created_at AS at
          FROM game.slot_spin AS s WHERE s.jackpot_won > 0 ORDER BY s.pool_id, s.id DESC
    ),
    last_session_pop AS (
        SELECT DISTINCT ON (p.id) p.id AS pool_id, t.jackpot_won + t.boost AS amount, t.created_at AS at
          FROM game.cc30_slot_step AS t
          JOIN game.cc30_slot_session AS s ON s.id = t.session_id
          JOIN game.cc30_slot_pool AS p ON p.game_id = s.game_id AND p.bet_level = s.pool_level AND p.tier = t.jackpot_tier
         WHERE t.jackpot_tier IS NOT NULL
         ORDER BY p.id, t.created_at DESC
    )
    SELECT jsonb_build_object(
        'pools', (SELECT coalesce(jsonb_agg(x.line ORDER BY x.game_id, x.level, x.tier), '[]'::jsonb) FROM (
            SELECT p.game_id, p.stake AS level, 0 AS tier, jsonb_build_object(
                       'family', 'spin', 'gameId', p.game_id, 'level', p.stake, 'tier', NULL, 'seed', p.seed, 'contributionBp', p.contribution_bp,
                       'balance', a.balance, 'amount', greatest(coalesce(a.balance, 0), p.seed), 'lastPopAt', l.at, 'lastPopAmount', l.amount) AS line
              FROM game.slot_pool AS p
              LEFT JOIN ledger.account AS a ON a.kind = 28 AND a.owner_id = p.id
              LEFT JOIN last_spin_pop AS l ON l.pool_id = p.id
            UNION ALL
            SELECT p.game_id, p.bet_level, p.tier, jsonb_build_object(
                       'family', 'cc30', 'gameId', p.game_id, 'level', p.bet_level, 'tier', p.tier, 'seed', p.seed, 'contributionBp', p.contribution_bp,
                       'balance', a.balance, 'amount', greatest(coalesce(a.balance, 0), p.seed), 'lastPopAt', l.at, 'lastPopAmount', l.amount)
              FROM game.cc30_slot_pool AS p
              LEFT JOIN ledger.account AS a ON a.kind = 67 AND a.owner_id = p.id
              LEFT JOIN last_session_pop AS l ON l.pool_id = p.id) AS x),
        'pops', coalesce((
            SELECT jsonb_agg(jsonb_build_object(
                       'family', x.family, 'id', x.id, 'gameId', x.game_id, 'level', x.level, 'tier', x.tier, 'amount', x.amount, 'boost', x.boost,
                       'playerId', x.player_id, 'username', p.username, 'displayName', p.display_name, 'bot', p.kind = 2,
                       'test', p.is_test_account OR coalesce(p.label = 6, false), 'source', x.source, 'at', x.at) ORDER BY x.at DESC)
              FROM (SELECT * FROM pops ORDER BY at DESC LIMIT 200) AS x
              JOIN identity.player AS p ON p.id = x.player_id), '[]'::jsonb),
        'feeds', (SELECT coalesce(jsonb_agg(jsonb_build_object('gameId', f.game_id, 'contribution', f.contribution, 'topUp', f.top_up,
                                                             'pops', f.pops, 'popped', f.popped) ORDER BY f.game_id), '[]'::jsonb)
                    FROM (SELECT x.game_id, sum(x.contribution) AS contribution, sum(x.top_up) AS top_up, sum(x.pops) AS pops, sum(x.popped) AS popped
                            FROM (SELECT s.game_id, s.contribution, s.top_up, (s.jackpot_won > 0)::integer AS pops, s.jackpot_won AS popped
                                    FROM game.slot_spin AS s WHERE s.created_at >= p_from AND s.created_at < p_to
                                  UNION ALL
                                  SELECT s.game_id, t.contribution, t.top_up, (t.jackpot_tier IS NOT NULL)::integer, t.jackpot_won + t.boost
                                    FROM game.cc30_slot_step AS t
                                    JOIN game.cc30_slot_session AS s ON s.id = t.session_id
                                   WHERE t.created_at >= p_from AND t.created_at < p_to) AS x
                           GROUP BY x.game_id) AS f),
        'virtual', (SELECT coalesce(jsonb_object_agg(v.game_id, v.enabled), '{}'::jsonb) FROM game.slot_virtual_board AS v));
$$;

-- ---------------------------------------------------------------------------------------------------
-- The four pools 620 does not have: bet levels 2 to 5 (WitcherGame.PoolLevel is 1).
--
-- They were never played: 620 came in CLOSED (V960) and has not been opened on either portal, and a pool's ledger account is
-- made by the first paid spin that plays for it (Cc30SlotSessionStore, the only writer of kind 67). So each of them is either
-- no account at all, or an account that has never been written. A pool that HAS held money is a different matter: the money
-- would have to go back to the account it was seeded from by a ledger transaction of its own, and the account row kept
-- (CLAUDE.md section 3.1 rule 1 and 7) - which this migration does not do. It therefore asserts the case it was written for
-- and stops the deploy loudly if the other one ever turns up.
-- ---------------------------------------------------------------------------------------------------
DO $$
DECLARE
    written bigint;
BEGIN
    SELECT count(*) INTO written
      FROM game.cc30_slot_pool AS p
      JOIN ledger.account AS a ON a.kind = 67 AND a.owner_id = p.id
     WHERE p.game_id = 620 AND p.bet_level <> 1 AND (a.balance <> 0 OR a.entry_seq > 0);

    IF written > 0 THEN
        RAISE EXCEPTION 'V961: % of the Witcher''s pools at bet levels 2-5 have been written to. Give what they hold back to the account each was seeded from, by a ledger transaction, before removing them: a pool account with a balance is never deleted.', written
            USING ERRCODE = 'raise_exception';
    END IF;
END;
$$;

DELETE FROM ledger.account AS a
 USING game.cc30_slot_pool AS p
 WHERE a.kind = 67 AND a.owner_id = p.id AND p.game_id = 620 AND p.bet_level <> 1;

DELETE FROM game.cc30_slot_pool AS p
 WHERE p.game_id = 620 AND p.bet_level <> 1;
