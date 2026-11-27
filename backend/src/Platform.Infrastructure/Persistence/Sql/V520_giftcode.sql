-- V520 (stamp 20261127100000): giftcodes — a code a player types in the client's top-up popup (tab "Giftcode") for coins into
-- the main account (docs/THIET-KE-GIFTCODE.md; the owner 2026-11-27, P8).
--
--   * game.giftcode_campaign holds the rules of a campaign: the kind of its codes (1 one shared code · 2 a batch of codes, each
--     for a few · 3 one code per named account), its amount (fixed, or drawn in [least, most] by steps of 1.000 from its secret —
--     the same player and code always draw the same, so a use sent again is the same ledger intent), its time, daily hours, caps
--     (uses, budget, codes per player, uses per business day) and audience (new accounts, verified phone, deposited, labels).
--     Its counters used / paid move with each use, in the use's ledger transaction; the caps are CHECKs, never a convention.
--   * game.giftcode_code: a code, UNIQUE over every campaign, 4 to 24 letters and digits; its uses and its count; a code of a
--     kind 3 campaign names its one account (a person: kind 1, by the foreign key — never a bot, never a crowd name).
--   * game.giftcode_redemption: one use — one player, one code, once (UNIQUE), the amount; its money is the one ledger
--     transaction referenced (36, code id) and keyed giftcode:<code id>:<player id> (LedgerReferenceKind.Giftcode). Never
--     compacted (no P7b for reference kind 36: a standalone transaction, like a safe move or an admin adjustment).
--   * game.giftcode_miss: a code typed that is not one (or is revoked, or another's): the anti-guessing limit counts them by
--     player and by address over 15 minutes. Each miss written deletes up to 100 misses older than a day: the table stays small
--     without a job.
--
-- What never changes (asserted by BEFORE UPDATE triggers that only RAISE — CLAUDE.md §3.3, a BEFORE trigger has no side effect):
-- a campaign's kind, amounts, secret and request; an ended campaign stays ended; counters never go down; a code's text,
-- campaign, kind, account and uses never change; a revoked code stays revoked as it was. The admin's functions (V521) refuse
-- these with a name before the trigger is ever reached; the trigger is the backstop.
--
-- Who may do what: the API (platform_app) reads campaigns and codes (the secret too: it draws the amount), moves only the
-- counters, writes uses and misses. The admin host writes through V521's SECURITY DEFINER functions owned by giftcode_admin —
-- a new NOLOGIN role, a member of nothing — and reads through admin_board_reader (V140), which never sees a secret.
--
-- Live: a role, four new tables and grants; nothing a running round holds is locked.

DO $$
DECLARE
    offending text;
BEGIN
    IF NOT EXISTS (SELECT FROM pg_catalog.pg_roles WHERE rolname = 'giftcode_admin') THEN
        CREATE ROLE giftcode_admin;
    END IF;

    -- A member of the role would borrow its writes; the role a member of anything could do more than this file says.
    -- Refused loudly, never revoked silently (as V002, V140 and V475 do for theirs).
    SELECT string_agg(format('%s is a member of %s', m.member::regrole, m.roleid::regrole), '; ')
      INTO offending
      FROM pg_catalog.pg_auth_members AS m
     WHERE m.member = 'giftcode_admin'::regrole OR m.roleid = 'giftcode_admin'::regrole;

    IF offending IS NOT NULL THEN
        RAISE EXCEPTION 'giftcode_admin must not be a member of any role, nor have members: %', offending;
    END IF;
END
$$;

ALTER ROLE giftcode_admin NOLOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS NOINHERIT;

-- ---------------------------------------------------------------------------------------------------
-- Campaigns
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.giftcode_campaign (
    id              bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The admin page's click: the same request with the same content (request_hash, SHA-256 of what the admin asked) is the
    -- same campaign; with another content an error (GFT02).
    request_id      uuid        NOT NULL,
    request_hash    bytea       NOT NULL,
    name            text        NOT NULL,
    note            text,
    kind            smallint    NOT NULL,
    -- 1 running · 2 paused · 3 ended (final).
    status          smallint    NOT NULL DEFAULT 1,
    amount_least    bigint      NOT NULL,
    amount_most     bigint      NOT NULL,
    -- 32 bytes of the cryptographic RNG: the key of the amount's draw (GiftcodeAmount.Of). Never shown.
    secret          bytea       NOT NULL,
    starts_at       timestamptz NOT NULL,
    ends_at         timestamptz NOT NULL,
    -- Minutes of the business day (Vietnam), a window across midnight when from > to; both or neither.
    daily_from      smallint,
    daily_to        smallint,
    most_uses       integer,
    budget          bigint,
    per_player      smallint    NOT NULL,
    daily_most      integer,
    new_within_days smallint,
    needs_phone     boolean     NOT NULL,
    least_deposit   bigint,
    -- The effective labels (COALESCE(label, kind), V034) a use is for: persons only — 1 user, 4–7 marketing, admin, test, vip.
    labels          smallint[],
    mail            boolean     NOT NULL,
    used            integer     NOT NULL DEFAULT 0,
    paid            bigint      NOT NULL DEFAULT 0,
    created_by      text        NOT NULL,
    created_at      timestamptz NOT NULL DEFAULT clock_timestamp(),
    changed_by      text,
    changed_at      timestamptz,
    CONSTRAINT uq_giftcode_campaign_request UNIQUE (request_id),
    -- The codes' foreign key carries the kind (a kind 3 code names its account, and only it).
    CONSTRAINT uq_giftcode_campaign_kind UNIQUE (id, kind),
    CONSTRAINT ck_giftcode_campaign_request_hash CHECK (octet_length(request_hash) = 32),
    CONSTRAINT ck_giftcode_campaign_name CHECK (char_length(btrim(name)) BETWEEN 1 AND 80),
    CONSTRAINT ck_giftcode_campaign_note CHECK (note IS NULL OR char_length(note) BETWEEN 1 AND 500),
    CONSTRAINT ck_giftcode_campaign_kind CHECK (kind IN (1, 2, 3)),
    CONSTRAINT ck_giftcode_campaign_status CHECK (status IN (1, 2, 3)),
    -- GiftcodeRules.ProblemOf, "amount" and "amount_step": at most 1.000.000.000 a use; a drawn amount by steps of 1.000.
    CONSTRAINT ck_giftcode_campaign_amount CHECK (amount_least >= 1 AND amount_most >= amount_least AND amount_most <= 1000000000),
    CONSTRAINT ck_giftcode_campaign_amount_step CHECK (amount_least = amount_most OR (amount_least % 1000 = 0 AND amount_most % 1000 = 0)),
    CONSTRAINT ck_giftcode_campaign_secret CHECK (octet_length(secret) = 32),
    CONSTRAINT ck_giftcode_campaign_time CHECK (ends_at > starts_at),
    CONSTRAINT ck_giftcode_campaign_hours CHECK (
        (daily_from IS NULL) = (daily_to IS NULL)
        AND (daily_from IS NULL OR (daily_from BETWEEN 0 AND 1439 AND daily_to BETWEEN 0 AND 1439 AND daily_from <> daily_to))),
    CONSTRAINT ck_giftcode_campaign_limits CHECK (
        (most_uses IS NULL OR most_uses >= 1) AND (daily_most IS NULL OR daily_most >= 1) AND per_player BETWEEN 1 AND 100
        AND (new_within_days IS NULL OR new_within_days BETWEEN 1 AND 3650)
        AND (least_deposit IS NULL OR least_deposit BETWEEN 1 AND 1000000000000)),
    CONSTRAINT ck_giftcode_campaign_budget_range CHECK (budget IS NULL OR budget BETWEEN amount_most AND 1000000000000),
    CONSTRAINT ck_giftcode_campaign_labels CHECK (
        labels IS NULL
        OR (cardinality(labels) BETWEEN 1 AND 5 AND labels <@ ARRAY[1, 4, 5, 6, 7]::smallint[] AND array_position(labels, NULL) IS NULL)),
    -- 🔴 The caps a use can never pass: the money moves only with these counters, in the same transaction.
    CONSTRAINT ck_giftcode_campaign_uses CHECK (used >= 0 AND (most_uses IS NULL OR used <= most_uses)),
    CONSTRAINT ck_giftcode_campaign_budget CHECK (budget IS NULL OR paid <= budget),
    CONSTRAINT ck_giftcode_campaign_paid CHECK (paid BETWEEN used::bigint * amount_least AND used::bigint * amount_most),
    CONSTRAINT ck_giftcode_campaign_created_by CHECK (char_length(created_by) BETWEEN 1 AND 100),
    CONSTRAINT ck_giftcode_campaign_changed CHECK ((changed_by IS NULL) = (changed_at IS NULL))
);

CREATE INDEX ix_giftcode_campaign_newest ON game.giftcode_campaign (id DESC);

-- ---------------------------------------------------------------------------------------------------
-- Codes
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.giftcode_code (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    campaign_id bigint      NOT NULL,
    kind        smallint    NOT NULL,
    -- COLLATE "C": byte order owned by PostgreSQL (as usernames and idempotency keys).
    code        text        COLLATE "C" NOT NULL,
    -- The account a kind 3 code is for; a person (kind 1) by the foreign key.
    player_id   bigint,
    player_kind smallint    NOT NULL DEFAULT 1,
    most_uses   integer     NOT NULL,
    used        integer     NOT NULL DEFAULT 0,
    -- The admin's click that made the code (a campaign's creation, or an addition of codes): a click sent again adds nothing.
    request_id  uuid        NOT NULL,
    created_at  timestamptz NOT NULL DEFAULT clock_timestamp(),
    revoked_at  timestamptz,
    revoked_by  text,
    CONSTRAINT uq_giftcode_code UNIQUE (code),
    -- The uses' foreign key: a use is of a code of its campaign.
    CONSTRAINT uq_giftcode_code_campaign UNIQUE (id, campaign_id),
    CONSTRAINT fk_giftcode_code_campaign FOREIGN KEY (campaign_id, kind) REFERENCES game.giftcode_campaign (id, kind),
    CONSTRAINT fk_giftcode_code_player FOREIGN KEY (player_id, player_kind) REFERENCES identity.player (id, kind),
    -- GiftcodeCodes.Normalize: what a player's text becomes.
    CONSTRAINT ck_giftcode_code_text CHECK (code ~ '^[A-Z0-9]{4,24}$'),
    CONSTRAINT ck_giftcode_code_player_kind CHECK (player_kind = 1),
    CONSTRAINT ck_giftcode_code_named CHECK ((kind = 3) = (player_id IS NOT NULL)),
    CONSTRAINT ck_giftcode_code_most_uses CHECK (most_uses BETWEEN 1 AND 100000000 AND (kind <> 3 OR most_uses = 1)),
    -- 🔴 A code is never used more than it may be.
    CONSTRAINT ck_giftcode_code_uses CHECK (used BETWEEN 0 AND most_uses),
    CONSTRAINT ck_giftcode_code_revoked CHECK ((revoked_at IS NULL) = (revoked_by IS NULL)),
    CONSTRAINT ck_giftcode_code_revoked_by CHECK (revoked_by IS NULL OR char_length(revoked_by) BETWEEN 1 AND 100)
);

-- One code per named account in a campaign; the page's pages of a campaign's codes; a click's codes.
CREATE UNIQUE INDEX uq_giftcode_code_named ON game.giftcode_code (campaign_id, player_id) WHERE player_id IS NOT NULL;
CREATE INDEX ix_giftcode_code_campaign ON game.giftcode_code (campaign_id, id DESC);
CREATE INDEX ix_giftcode_code_request ON game.giftcode_code (request_id);

-- ---------------------------------------------------------------------------------------------------
-- Uses
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.giftcode_redemption (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    campaign_id bigint      NOT NULL,
    code_id     bigint      NOT NULL,
    player_id   bigint      NOT NULL REFERENCES identity.player (id),
    amount      bigint      NOT NULL,
    -- The database's clock, never the writer's.
    redeemed_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    -- 🔴 One player takes one code once.
    CONSTRAINT uq_giftcode_redemption UNIQUE (code_id, player_id),
    CONSTRAINT fk_giftcode_redemption_code FOREIGN KEY (code_id, campaign_id) REFERENCES game.giftcode_code (id, campaign_id),
    CONSTRAINT ck_giftcode_redemption_amount CHECK (amount BETWEEN 1 AND 1000000000)
);

-- A player's uses in a campaign (codes per player); a campaign's uses of a business day and its page of uses; a player's uses.
CREATE INDEX ix_giftcode_redemption_player ON game.giftcode_redemption (campaign_id, player_id);
CREATE INDEX ix_giftcode_redemption_time ON game.giftcode_redemption (campaign_id, redeemed_at);
CREATE INDEX ix_giftcode_redemption_of ON game.giftcode_redemption (player_id, id DESC);

-- ---------------------------------------------------------------------------------------------------
-- Misses (the anti-guessing limit, docs/THIET-KE-GIFTCODE.md §7)
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.giftcode_miss (
    id        bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    player_id bigint      NOT NULL REFERENCES identity.player (id),
    -- ClientAddress.PartitionOf: an IPv4 address, or an IPv6 /64.
    address   text        COLLATE "C" NOT NULL,
    missed_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    CONSTRAINT ck_giftcode_miss_address CHECK (char_length(address) BETWEEN 1 AND 64)
);

CREATE INDEX ix_giftcode_miss_player ON game.giftcode_miss (player_id, missed_at);
CREATE INDEX ix_giftcode_miss_address ON game.giftcode_miss (address, missed_at);
CREATE INDEX ix_giftcode_miss_time ON game.giftcode_miss (missed_at);

-- ---------------------------------------------------------------------------------------------------
-- What never changes (assert only: RAISE, never a write — CLAUDE.md §3.3)
-- ---------------------------------------------------------------------------------------------------

CREATE FUNCTION game.giftcode_campaign_assert_update()
    RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NEW.id <> OLD.id OR NEW.request_id <> OLD.request_id OR NEW.request_hash <> OLD.request_hash OR NEW.kind <> OLD.kind
       OR NEW.amount_least <> OLD.amount_least OR NEW.amount_most <> OLD.amount_most OR NEW.secret <> OLD.secret
       OR NEW.created_by <> OLD.created_by OR NEW.created_at <> OLD.created_at THEN
        RAISE EXCEPTION 'giftcode campaign %: its kind, amounts, secret and request never change', OLD.id USING ERRCODE = 'GFT01';
    END IF;

    IF OLD.status = 3 AND NEW.status <> 3 THEN
        RAISE EXCEPTION 'giftcode campaign % is ended', OLD.id USING ERRCODE = 'GFT01';
    END IF;

    IF NEW.used < OLD.used OR NEW.paid < OLD.paid THEN
        RAISE EXCEPTION 'giftcode campaign %: its counters never go down', OLD.id USING ERRCODE = 'GFT01';
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_giftcode_campaign_assert_update
    BEFORE UPDATE ON game.giftcode_campaign
    FOR EACH ROW EXECUTE FUNCTION game.giftcode_campaign_assert_update();

CREATE FUNCTION game.giftcode_code_assert_update()
    RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NEW.id <> OLD.id OR NEW.campaign_id <> OLD.campaign_id OR NEW.kind <> OLD.kind OR NEW.code <> OLD.code
       OR NEW.player_id IS DISTINCT FROM OLD.player_id OR NEW.most_uses <> OLD.most_uses OR NEW.request_id <> OLD.request_id
       OR NEW.created_at <> OLD.created_at THEN
        RAISE EXCEPTION 'giftcode code %: its text, campaign, account and uses never change', OLD.id USING ERRCODE = 'GFT01';
    END IF;

    IF OLD.revoked_at IS NOT NULL AND (NEW.revoked_at IS DISTINCT FROM OLD.revoked_at OR NEW.revoked_by IS DISTINCT FROM OLD.revoked_by) THEN
        RAISE EXCEPTION 'giftcode code % is revoked', OLD.id USING ERRCODE = 'GFT01';
    END IF;

    IF NEW.used < OLD.used THEN
        RAISE EXCEPTION 'giftcode code %: its count never goes down', OLD.id USING ERRCODE = 'GFT01';
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_giftcode_code_assert_update
    BEFORE UPDATE ON game.giftcode_code
    FOR EACH ROW EXECUTE FUNCTION game.giftcode_code_assert_update();

-- A use is written once, as it was taken.
CREATE FUNCTION game.giftcode_redemption_refuse_change()
    RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    RAISE EXCEPTION 'a giftcode use is never changed nor deleted' USING ERRCODE = 'GFT01';
END;
$$;

CREATE TRIGGER trg_giftcode_redemption_refuse_change
    BEFORE UPDATE OR DELETE ON game.giftcode_redemption
    FOR EACH ROW EXECUTE FUNCTION game.giftcode_redemption_refuse_change();

-- ---------------------------------------------------------------------------------------------------
-- Who may do what
-- ---------------------------------------------------------------------------------------------------

-- The API: a use reads its campaign (the secret too) and code under FOR UPDATE, and moves only the counters.
GRANT SELECT ON game.giftcode_campaign TO platform_app;
GRANT UPDATE (used, paid) ON game.giftcode_campaign TO platform_app;
GRANT SELECT ON game.giftcode_code TO platform_app;
GRANT UPDATE (used) ON game.giftcode_code TO platform_app;
GRANT SELECT ON game.giftcode_redemption TO platform_app;
GRANT INSERT (campaign_id, code_id, player_id, amount) ON game.giftcode_redemption TO platform_app;
GRANT SELECT, DELETE ON game.giftcode_miss TO platform_app;
GRANT INSERT (player_id, address) ON game.giftcode_miss TO platform_app;

-- The admin's writer (V521's functions): a campaign and its codes, never a use, a miss, nor the counters.
GRANT USAGE ON SCHEMA game, identity TO giftcode_admin;
GRANT INSERT (request_id, request_hash, name, note, kind, amount_least, amount_most, secret, starts_at, ends_at, daily_from, daily_to,
              most_uses, budget, per_player, daily_most, new_within_days, needs_phone, least_deposit, labels, mail, created_by)
    ON game.giftcode_campaign TO giftcode_admin;
GRANT SELECT (id, request_id, request_hash, name, kind, status, amount_least, amount_most, most_uses, budget, per_player, used, paid)
    ON game.giftcode_campaign TO giftcode_admin;
GRANT UPDATE (status, name, note, starts_at, ends_at, daily_from, daily_to, most_uses, budget, per_player, daily_most,
              new_within_days, needs_phone, least_deposit, labels, mail, changed_by, changed_at)
    ON game.giftcode_campaign TO giftcode_admin;
GRANT INSERT (campaign_id, kind, code, player_id, most_uses, request_id) ON game.giftcode_code TO giftcode_admin;
GRANT SELECT (id, campaign_id, kind, code, player_id, most_uses, used, request_id, revoked_at, revoked_by)
    ON game.giftcode_code TO giftcode_admin;
GRANT UPDATE (revoked_at, revoked_by) ON game.giftcode_code TO giftcode_admin;
-- A kind 3 campaign names its accounts by username.
GRANT SELECT (id, kind, username) ON identity.player TO giftcode_admin;

-- The admin's reader (V521's read functions): everything but a campaign's secret and its request's hash.
GRANT SELECT (id, request_id, name, note, kind, status, amount_least, amount_most, starts_at, ends_at, daily_from, daily_to, most_uses,
              budget, per_player, daily_most, new_within_days, needs_phone, least_deposit, labels, mail, used, paid, created_by,
              created_at, changed_by, changed_at)
    ON game.giftcode_campaign TO admin_board_reader;
GRANT SELECT ON game.giftcode_code, game.giftcode_redemption TO admin_board_reader;
