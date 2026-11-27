-- V521 (stamp 20261127101000): the admin's giftcode functions (docs/THIET-KE-GIFTCODE.md §8).
--
-- Writes (SECURITY DEFINER, owned by giftcode_admin, V520 — NOLOGIN, a member of nothing): create a campaign with its codes, add
-- codes, set a campaign's status, change its settings, revoke a code. Each locks a campaign OR a code, never both and never an
-- account: a use locks accounts (the ledger, by id) → campaign → code, so no wait between them can ever turn into a cycle.
-- The admin host (backoffice_app) audits each write in the same transaction (BackofficeAudit). A click sent again does nothing
-- new: a campaign by its request id and request hash, an addition of codes by its request id.
--
-- What a write may not do it refuses by name (a SQLSTATE of its own — the admin host turns each into words):
--   GFT02 the request is already another campaign or addition · GFT03 a code exists already (generated codes: drawn again;
--   typed codes: named to the admin) · GFT04 an account is not a person (or no such username) · GFT05 an account has a code of
--   the campaign already · GFT06 the codes do not fit the campaign's kind · GFT07 the campaign is ended · GFT08 codes a player below
--   what a player took already.
-- A campaign's caps are V520's CHECKs: a change below what is used already fails ck_giftcode_campaign_uses / _budget (23514). Codes a
-- player has no counter to CHECK: the change is refused under the campaign's lock (GFT08) — a cap below a player's uses would leave the
-- reconciliation's GiftcodeWithinItsLimits failing for ever, and the books not clean stop the nightly compaction (review 1, finding 1).
-- A click is serialized on its request id (a transaction's advisory lock): one request sent to two campaigns at once is one of them, and
-- GFT02 for the other (review 1, finding 6).
-- Its kind, amounts and secret are not among any function's parameters (GFT01 is V520's backstop).
--
-- Reads (owned by admin_board_reader, V140): campaigns, one campaign, its codes, its uses — never a secret, never a hash. The
-- business day's start is the caller's (BusinessCalendar: one place for the day, CLAUDE.md rule 14), never now()::date.

-- ---------------------------------------------------------------------------------------------------
-- Writes
-- ---------------------------------------------------------------------------------------------------

-- The codes of one click into a campaign: kind 1 and 2 any number of codes, each with p_uses uses; kind 3 one code per account
-- (p_players, usernames, in the order of p_codes), one use each. Returns how many codes were written.
CREATE FUNCTION game.giftcode_insert_codes(
    p_campaign bigint, p_kind smallint, p_request uuid, p_codes text[], p_players text[], p_uses integer)
    RETURNS integer
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    wanted  integer := coalesce(cardinality(p_codes), 0);
    written text[];
    taken   text[];
    strange text[];
    named   text[];
BEGIN
    IF wanted = 0 OR array_position(p_codes, NULL) IS NOT NULL
       OR (p_kind IN (1, 2) AND (coalesce(cardinality(p_players), 0) > 0 OR p_uses IS NULL OR p_uses < 1))
       OR (p_kind = 3 AND (coalesce(cardinality(p_players), 0) <> wanted OR array_position(p_players, NULL) IS NOT NULL
                           OR (SELECT count(DISTINCT u) FROM unnest(p_players) AS u) <> wanted))
       OR (SELECT count(DISTINCT c) FROM unnest(p_codes) AS c) <> wanted THEN
        RAISE EXCEPTION 'the codes do not fit a campaign of kind %', p_kind USING ERRCODE = 'GFT06';
    END IF;

    IF p_kind = 3 THEN
        SELECT array_agg(u ORDER BY u) INTO strange
          FROM unnest(p_players) AS u
         WHERE NOT EXISTS (SELECT FROM identity.player AS p WHERE p.username = u AND p.kind = 1);

        IF strange IS NOT NULL THEN
            RAISE EXCEPTION 'not persons: %', array_to_string(strange[1:20], ', ') USING ERRCODE = 'GFT04';
        END IF;

        SELECT array_agg(p.username ORDER BY p.username) INTO named
          FROM game.giftcode_code AS c
          JOIN identity.player AS p ON p.id = c.player_id
         WHERE c.campaign_id = p_campaign AND p.username = ANY (p_players);

        IF named IS NOT NULL THEN
            RAISE EXCEPTION 'already named in the campaign: %', array_to_string(named[1:20], ', ') USING ERRCODE = 'GFT05';
        END IF;
    END IF;

    WITH made AS (
        INSERT INTO game.giftcode_code (campaign_id, kind, code, player_id, most_uses, request_id)
        SELECT p_campaign, p_kind, x.code, p.id, CASE WHEN p_kind = 3 THEN 1 ELSE p_uses END, p_request
          FROM unnest(p_codes, CASE WHEN p_kind = 3 THEN p_players ELSE array_fill(NULL::text, ARRAY[wanted]) END) AS x (code, username)
          LEFT JOIN identity.player AS p ON p_kind = 3 AND p.username = x.username AND p.kind = 1
        ON CONFLICT (code) DO NOTHING
        RETURNING code)
    SELECT array_agg(code) INTO written FROM made;

    IF coalesce(cardinality(written), 0) <> wanted THEN
        SELECT array_agg(c ORDER BY c) INTO taken
          FROM unnest(p_codes) AS c
         WHERE NOT (c = ANY (coalesce(written, ARRAY[]::text[])));

        RAISE EXCEPTION 'codes exist already: %', array_to_string(taken[1:20], ', ') USING ERRCODE = 'GFT03';
    END IF;

    RETURN wanted;
END;
$$;

-- A campaign and its codes, in one statement of the admin's. The same request with the same hash is the same campaign (its codes
-- as they were written: a generated batch sent again is not drawn again); with another hash, GFT02.
CREATE FUNCTION game.admin_create_giftcode_campaign(
    p_request uuid, p_hash bytea, p_name text, p_note text, p_kind smallint, p_amount_least bigint, p_amount_most bigint, p_secret bytea,
    p_starts_at timestamptz, p_ends_at timestamptz, p_daily_from smallint, p_daily_to smallint, p_most_uses integer, p_budget bigint,
    p_per_player smallint, p_daily_most integer, p_new_within_days smallint, p_needs_phone boolean, p_least_deposit bigint,
    p_labels smallint[], p_mail boolean, p_codes text[], p_players text[], p_code_uses integer, p_by text)
    RETURNS jsonb
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    made   bigint;
    before bytea;
    codes  integer;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtextextended('giftcode-request:' || p_request::text, 0));

    INSERT INTO game.giftcode_campaign (
        request_id, request_hash, name, note, kind, amount_least, amount_most, secret, starts_at, ends_at, daily_from, daily_to,
        most_uses, budget, per_player, daily_most, new_within_days, needs_phone, least_deposit, labels, mail, created_by)
    VALUES (
        p_request, p_hash, p_name, p_note, p_kind, p_amount_least, p_amount_most, p_secret, p_starts_at, p_ends_at, p_daily_from, p_daily_to,
        p_most_uses, p_budget, p_per_player, p_daily_most, p_new_within_days, p_needs_phone, p_least_deposit, p_labels, p_mail, p_by)
    ON CONFLICT (request_id) DO NOTHING
    RETURNING id INTO made;

    IF made IS NULL THEN
        SELECT c.id, c.request_hash INTO made, before FROM game.giftcode_campaign AS c WHERE c.request_id = p_request;

        IF before IS DISTINCT FROM p_hash THEN
            RAISE EXCEPTION 'request % is already a campaign with another content', p_request USING ERRCODE = 'GFT02';
        END IF;

        SELECT count(*) INTO codes FROM game.giftcode_code AS x WHERE x.request_id = p_request AND x.campaign_id = made;
        RETURN jsonb_build_object('campaignId', made, 'codes', codes, 'replayed', true);
    END IF;

    codes := game.giftcode_insert_codes(made, p_kind, p_request, p_codes, p_players, p_code_uses);
    RETURN jsonb_build_object('campaignId', made, 'codes', codes, 'replayed', false);
END;
$$;

-- More codes into a campaign that is not ended. The same request into the same campaign with as many codes (and, for a kind 3
-- campaign, the same accounts) is the same addition; anything else under the request is GFT02.
CREATE FUNCTION game.admin_add_giftcodes(
    p_campaign bigint, p_request uuid, p_codes text[], p_players text[], p_code_uses integer, p_by text)
    RETURNS jsonb
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    found_kind   smallint;
    found_status smallint;
    elsewhere    boolean;
    before       integer;
    same_players boolean;
    codes        integer;
BEGIN
    PERFORM pg_advisory_xact_lock(hashtextextended('giftcode-request:' || p_request::text, 0));

    SELECT c.kind, c.status INTO found_kind, found_status FROM game.giftcode_campaign AS c WHERE c.id = p_campaign FOR UPDATE;

    IF found_kind IS NULL THEN
        RETURN NULL;
    END IF;

    SELECT bool_or(x.campaign_id <> p_campaign), count(*) INTO elsewhere, before FROM game.giftcode_code AS x WHERE x.request_id = p_request;

    IF before > 0 THEN
        SELECT coalesce(array_agg(p.username ORDER BY p.username), ARRAY[]::text[])
               = coalesce((SELECT array_agg(u ORDER BY u) FROM unnest(p_players) AS u), ARRAY[]::text[])
          INTO same_players
          FROM game.giftcode_code AS x
          JOIN identity.player AS p ON p.id = x.player_id
         WHERE x.request_id = p_request;

        IF elsewhere OR before <> coalesce(cardinality(p_codes), 0) OR NOT same_players THEN
            RAISE EXCEPTION 'request % is already another addition of codes', p_request USING ERRCODE = 'GFT02';
        END IF;

        RETURN jsonb_build_object('campaignId', p_campaign, 'codes', before, 'replayed', true);
    END IF;

    IF found_status = 3 THEN
        RAISE EXCEPTION 'giftcode campaign % is ended', p_campaign USING ERRCODE = 'GFT07';
    END IF;

    codes := game.giftcode_insert_codes(p_campaign, found_kind, p_request, p_codes, p_players, p_code_uses);

    UPDATE game.giftcode_campaign SET changed_by = p_by, changed_at = clock_timestamp() WHERE id = p_campaign;
    RETURN jsonb_build_object('campaignId', p_campaign, 'codes', codes, 'replayed', false);
END;
$$;

-- Pause (2), run again (1) or end (3, final) a campaign. Returns the status it has now; NULL for no such campaign.
CREATE FUNCTION game.admin_set_giftcode_campaign_status(p_campaign bigint, p_status smallint, p_by text)
    RETURNS smallint
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    found_status smallint;
BEGIN
    IF p_status IS NULL OR p_status NOT IN (1, 2, 3) THEN
        RAISE EXCEPTION 'no giftcode campaign status %', p_status USING ERRCODE = '22023';
    END IF;

    SELECT c.status INTO found_status FROM game.giftcode_campaign AS c WHERE c.id = p_campaign FOR UPDATE;

    IF found_status IS NULL OR found_status = p_status THEN
        RETURN found_status;
    END IF;

    IF found_status = 3 THEN
        RAISE EXCEPTION 'giftcode campaign % is ended', p_campaign USING ERRCODE = 'GFT07';
    END IF;

    UPDATE game.giftcode_campaign SET status = p_status, changed_by = p_by, changed_at = clock_timestamp() WHERE id = p_campaign;
    RETURN p_status;
END;
$$;

-- What may change of a campaign that is not ended: everything but its kind, amounts and secret. A cap below what is used already
-- fails V520's CHECK (23514, ck_giftcode_campaign_uses or ck_giftcode_campaign_budget). Returns false for no such campaign.
CREATE FUNCTION game.admin_update_giftcode_campaign(
    p_campaign bigint, p_name text, p_note text, p_starts_at timestamptz, p_ends_at timestamptz, p_daily_from smallint,
    p_daily_to smallint, p_most_uses integer, p_budget bigint, p_per_player smallint, p_daily_most integer, p_new_within_days smallint,
    p_needs_phone boolean, p_least_deposit bigint, p_labels smallint[], p_mail boolean, p_by text)
    RETURNS boolean
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    found_status     smallint;
    found_per_player smallint;
    most_taken       bigint;
BEGIN
    SELECT c.status, c.per_player INTO found_status, found_per_player FROM game.giftcode_campaign AS c WHERE c.id = p_campaign FOR UPDATE;

    IF found_status IS NULL THEN
        RETURN false;
    END IF;

    IF found_status = 3 THEN
        RAISE EXCEPTION 'giftcode campaign % is ended', p_campaign USING ERRCODE = 'GFT07';
    END IF;

    -- Under the campaign's lock: no use of it is written meanwhile (a use locks the campaign too). Only when codes a player go down:
    -- the scan of the campaign's uses holds the lock that uses (and every coin issue behind coin_issuance) wait for.
    IF p_per_player < found_per_player THEN
        SELECT max(n) INTO most_taken
          FROM (SELECT count(*) AS n FROM game.giftcode_redemption AS r WHERE r.campaign_id = p_campaign GROUP BY r.player_id) AS taken;

        IF p_per_player < coalesce(most_taken, 0) THEN
            RAISE EXCEPTION 'giftcode campaign %: a player took % codes already', p_campaign, most_taken USING ERRCODE = 'GFT08';
        END IF;
    END IF;

    UPDATE game.giftcode_campaign
       SET name = p_name, note = p_note, starts_at = p_starts_at, ends_at = p_ends_at, daily_from = p_daily_from, daily_to = p_daily_to,
           most_uses = p_most_uses, budget = p_budget, per_player = p_per_player, daily_most = p_daily_most,
           new_within_days = p_new_within_days, needs_phone = p_needs_phone, least_deposit = p_least_deposit, labels = p_labels,
           mail = p_mail, changed_by = p_by, changed_at = clock_timestamp()
     WHERE id = p_campaign;
    RETURN true;
END;
$$;

-- Revoke a code: from now on it is "not found" to every player; its uses stay. A revoked code stays as it was revoked.
-- Returns {revokedAt, revokedBy, already}; NULL for no such code.
CREATE FUNCTION game.admin_revoke_giftcode(p_code bigint, p_by text)
    RETURNS jsonb
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    is_there boolean;
    revoked  timestamptz;
    revoker  text;
BEGIN
    SELECT true, c.revoked_at, c.revoked_by INTO is_there, revoked, revoker FROM game.giftcode_code AS c WHERE c.id = p_code FOR UPDATE;

    IF is_there IS NULL THEN
        RETURN NULL;
    END IF;

    IF revoked IS NOT NULL THEN
        RETURN jsonb_build_object('revokedAt', revoked, 'revokedBy', revoker, 'already', true);
    END IF;

    UPDATE game.giftcode_code SET revoked_at = clock_timestamp(), revoked_by = p_by WHERE id = p_code RETURNING revoked_at INTO revoked;
    RETURN jsonb_build_object('revokedAt', revoked, 'revokedBy', p_by, 'already', false);
END;
$$;

-- ---------------------------------------------------------------------------------------------------
-- Reads
-- ---------------------------------------------------------------------------------------------------

-- A campaign as the page shows it (one shape for the list and the detail); NULL for none. p_day_from: the start of the business
-- day. Its columns by name: the reader may not read a secret, so never c.*.
CREATE FUNCTION game.giftcode_campaign_line(p_id bigint, p_day_from timestamptz)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT jsonb_build_object(
        'id', c.id, 'name', c.name, 'note', c.note, 'kind', c.kind, 'status', c.status,
        'amountLeast', c.amount_least, 'amountMost', c.amount_most, 'startsAt', c.starts_at, 'endsAt', c.ends_at,
        'dailyFrom', c.daily_from, 'dailyTo', c.daily_to, 'mostUses', c.most_uses, 'budget', c.budget, 'perPlayer', c.per_player,
        'dailyMost', c.daily_most, 'newWithinDays', c.new_within_days, 'needsPhone', c.needs_phone, 'leastDeposit', c.least_deposit,
        'labels', c.labels, 'mail', c.mail, 'used', c.used, 'paid', c.paid,
        'createdBy', c.created_by, 'createdAt', c.created_at, 'changedBy', c.changed_by, 'changedAt', c.changed_at,
        'codes', (SELECT count(*) FROM game.giftcode_code AS x WHERE x.campaign_id = c.id),
        'revoked', (SELECT count(*) FROM game.giftcode_code AS x WHERE x.campaign_id = c.id AND x.revoked_at IS NOT NULL),
        'usedToday', (SELECT count(*) FROM game.giftcode_redemption AS r WHERE r.campaign_id = c.id AND r.redeemed_at >= p_day_from),
        'paidToday', (SELECT coalesce(sum(r.amount), 0) FROM game.giftcode_redemption AS r
                       WHERE r.campaign_id = c.id AND r.redeemed_at >= p_day_from))
      FROM game.giftcode_campaign AS c
     WHERE c.id = p_id
$$;

-- The newest campaigns (p_before pages back by id).
CREATE FUNCTION game.admin_giftcode_campaigns(p_before bigint, p_limit integer, p_day_from timestamptz)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT coalesce(jsonb_agg(game.giftcode_campaign_line(o.id, p_day_from) ORDER BY o.id DESC), '[]'::jsonb)
      FROM (SELECT c.id
              FROM game.giftcode_campaign AS c
             WHERE p_before IS NULL OR c.id < p_before
             ORDER BY c.id DESC
             LIMIT greatest(1, least(coalesce(p_limit, 50), 200))) AS o
$$;

-- One campaign; NULL for none.
CREATE FUNCTION game.admin_giftcode_campaign(p_id bigint, p_day_from timestamptz)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT game.giftcode_campaign_line(p_id, p_day_from)
$$;

-- A campaign's codes, newest first; p_search finds a code by its text or its named account's username (contained, either case).
-- Up to 5.000 a page: the page's CSV reads a whole batch at once.
CREATE FUNCTION game.admin_giftcode_codes(p_campaign bigint, p_search text, p_before bigint, p_limit integer)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT coalesce(jsonb_agg(o.line ORDER BY o.id DESC), '[]'::jsonb)
      FROM (SELECT x.id, jsonb_build_object(
                   'id', x.id, 'code', x.code, 'playerId', x.player_id, 'username', p.username, 'mostUses', x.most_uses, 'used', x.used,
                   'createdAt', x.created_at, 'revokedAt', x.revoked_at, 'revokedBy', x.revoked_by) AS line
              FROM game.giftcode_code AS x
              LEFT JOIN identity.player AS p ON p.id = x.player_id
             WHERE x.campaign_id = p_campaign
               AND (p_before IS NULL OR x.id < p_before)
               AND (nullif(btrim(p_search), '') IS NULL
                    OR strpos(x.code, upper(btrim(p_search))) > 0
                    OR strpos(p.username, lower(btrim(p_search))) > 0)
             ORDER BY x.id DESC
             LIMIT greatest(1, least(coalesce(p_limit, 100), 5000))) AS o
$$;

-- A campaign's uses (or one player's in it), newest first.
CREATE FUNCTION game.admin_giftcode_redemptions(p_campaign bigint, p_player bigint, p_before bigint, p_limit integer)
    RETURNS jsonb
    LANGUAGE sql
    STABLE
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT coalesce(jsonb_agg(o.line ORDER BY o.id DESC), '[]'::jsonb)
      FROM (SELECT r.id, jsonb_build_object(
                   'id', r.id, 'codeId', r.code_id, 'code', x.code, 'playerId', r.player_id, 'username', p.username,
                   'displayName', p.display_name, 'amount', r.amount, 'redeemedAt', r.redeemed_at) AS line
              FROM game.giftcode_redemption AS r
              JOIN game.giftcode_code AS x ON x.id = r.code_id
              JOIN identity.player AS p ON p.id = r.player_id
             WHERE r.campaign_id = p_campaign
               AND (p_player IS NULL OR r.player_id = p_player)
               AND (p_before IS NULL OR r.id < p_before)
             ORDER BY r.id DESC
             LIMIT greatest(1, least(coalesce(p_limit, 100), 500))) AS o
$$;

-- ---------------------------------------------------------------------------------------------------
-- Who may do what
-- ---------------------------------------------------------------------------------------------------

-- What a player took of a campaign (GFT08): who and where, never how much.
GRANT SELECT (campaign_id, player_id) ON game.giftcode_redemption TO giftcode_admin;

ALTER FUNCTION game.giftcode_insert_codes(bigint, smallint, uuid, text[], text[], integer) OWNER TO giftcode_admin;
ALTER FUNCTION game.admin_create_giftcode_campaign(
    uuid, bytea, text, text, smallint, bigint, bigint, bytea, timestamptz, timestamptz, smallint, smallint, integer, bigint, smallint,
    integer, smallint, boolean, bigint, smallint[], boolean, text[], text[], integer, text) OWNER TO giftcode_admin;
ALTER FUNCTION game.admin_add_giftcodes(bigint, uuid, text[], text[], integer, text) OWNER TO giftcode_admin;
ALTER FUNCTION game.admin_set_giftcode_campaign_status(bigint, smallint, text) OWNER TO giftcode_admin;
ALTER FUNCTION game.admin_update_giftcode_campaign(
    bigint, text, text, timestamptz, timestamptz, smallint, smallint, integer, bigint, smallint, integer, smallint, boolean, bigint,
    smallint[], boolean, text) OWNER TO giftcode_admin;
ALTER FUNCTION game.admin_revoke_giftcode(bigint, text) OWNER TO giftcode_admin;

ALTER FUNCTION game.giftcode_campaign_line(bigint, timestamptz) OWNER TO admin_board_reader;
ALTER FUNCTION game.admin_giftcode_campaigns(bigint, integer, timestamptz) OWNER TO admin_board_reader;
ALTER FUNCTION game.admin_giftcode_campaign(bigint, timestamptz) OWNER TO admin_board_reader;
ALTER FUNCTION game.admin_giftcode_codes(bigint, text, bigint, integer) OWNER TO admin_board_reader;
ALTER FUNCTION game.admin_giftcode_redemptions(bigint, bigint, bigint, integer) OWNER TO admin_board_reader;

REVOKE ALL ON FUNCTION game.giftcode_insert_codes(bigint, smallint, uuid, text[], text[], integer) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_create_giftcode_campaign(
    uuid, bytea, text, text, smallint, bigint, bigint, bytea, timestamptz, timestamptz, smallint, smallint, integer, bigint, smallint,
    integer, smallint, boolean, bigint, smallint[], boolean, text[], text[], integer, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_add_giftcodes(bigint, uuid, text[], text[], integer, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_set_giftcode_campaign_status(bigint, smallint, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_update_giftcode_campaign(
    bigint, text, text, timestamptz, timestamptz, smallint, smallint, integer, bigint, smallint, integer, smallint, boolean, bigint,
    smallint[], boolean, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_revoke_giftcode(bigint, text) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.giftcode_campaign_line(bigint, timestamptz) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_giftcode_campaigns(bigint, integer, timestamptz) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_giftcode_campaign(bigint, timestamptz) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_giftcode_codes(bigint, text, bigint, integer) FROM PUBLIC;
REVOKE ALL ON FUNCTION game.admin_giftcode_redemptions(bigint, bigint, bigint, integer) FROM PUBLIC;

GRANT EXECUTE ON FUNCTION game.admin_create_giftcode_campaign(
    uuid, bytea, text, text, smallint, bigint, bigint, bytea, timestamptz, timestamptz, smallint, smallint, integer, bigint, smallint,
    integer, smallint, boolean, bigint, smallint[], boolean, text[], text[], integer, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_add_giftcodes(bigint, uuid, text[], text[], integer, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_set_giftcode_campaign_status(bigint, smallint, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_update_giftcode_campaign(
    bigint, text, text, timestamptz, timestamptz, smallint, smallint, integer, bigint, smallint, integer, smallint, boolean, bigint,
    smallint[], boolean, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_revoke_giftcode(bigint, text) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_giftcode_campaigns(bigint, integer, timestamptz) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_giftcode_campaign(bigint, timestamptz) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_giftcode_codes(bigint, text, bigint, integer) TO backoffice_app;
GRANT EXECUTE ON FUNCTION game.admin_giftcode_redemptions(bigint, bigint, bigint, integer) TO backoffice_app;
