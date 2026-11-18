-- V440 (stamp 20261118100000): the bot settings, versioned (docs/THIET-KE-QUAN-LY-BOT.md §4; owner 2026-11-18 "duyệt bắt đầu triển"):
--   * game.bot_settings_version: one row a version of the WHOLE settings — the crowd's reserve, an effective time, who saved it.
--     Insert-only, a straight chain (a version is its base's next: two saves on the same base, the primary key refuses one), and a
--     version saved by a person takes effect at least 60 s later, so every game host — both colours — reads it before it holds.
--   * game.bot_game_settings: each game's knobs in a version (a row a game a version, the whole set every time).
--   * game.bot_settings_cancel: a version cancelled before it held (insert-only, at least 60 s before its time, the newest only).
--   * game.bot_settings_host: each game host's last read — which version it applies, the newest it saw, a version it refused.
-- Read by the game hosts (platform_app), written by the admin host (backoffice_app: insert only, beside its audit row in the same
-- transaction). The triggers only assert (CLAUDE.md §3.3). Live-safe: new tables, nothing a game reads today is touched.

CREATE TABLE game.bot_settings_version (
    version         bigint      PRIMARY KEY CHECK (version >= 1),
    -- The version this one was edited from. A straight chain: the trigger makes a version its base's next, so two saves on one
    -- base both ask for the same version and the primary key lets one land.
    base_version    bigint      REFERENCES game.bot_settings_version (version),
    effective_at    timestamptz NOT NULL,
    -- How many crowd names the shares are sized for: the crowd's identities (create-crowd).
    reserve         integer     NOT NULL CHECK (reserve >= 1),
    created_at      timestamptz NOT NULL DEFAULT now(),
    -- Null only for the seed.
    created_by      bigint      NULL REFERENCES backoffice.admin_user (id),
    note            text        NULL CHECK (char_length(note) <= 200),
    CONSTRAINT ck_bot_settings_version_chain CHECK ((version = 1) = (base_version IS NULL))
);

CREATE TABLE game.bot_game_settings (
    version             bigint      NOT NULL REFERENCES game.bot_settings_version (version),
    game_id             smallint    NOT NULL CHECK (game_id >= 1),
    -- The game shows its bots now (its seats, guests, audience, chat and top); the compose switch still mounts the table.
    visible             boolean     NOT NULL,
    seats_size          integer     NOT NULL CHECK (seats_size >= 0),
    seats_stay          numeric(3,1) NOT NULL CHECK (seats_stay BETWEEN 1 AND 20),
    guests_size         integer     NOT NULL CHECK (guests_size >= 0),
    guests_stay         numeric(3,1) NOT NULL CHECK (guests_stay BETWEEN 1 AND 20),
    -- The game's day: per mille of its fullest, by local hour (Asia/Ho_Chi_Minh), 24 values.
    day_permille        smallint[]  NOT NULL
        CHECK (array_ndims(day_permille) = 1 AND cardinality(day_permille) = 24 AND 0 <= ALL (day_permille) AND 1000 >= ALL (day_permille)),
    racers              integer     NOT NULL CHECK (racers >= 0),
    -- Null: the game has no such knob.
    per_desk_most       smallint    NULL CHECK (per_desk_most BETWEEN 0 AND 3),
    bet_percent         smallint    NULL CHECK (bet_percent BETWEEN 0 AND 100),
    audience_peak       integer     NULL CHECK (audience_peak >= 0),
    chat_on             boolean     NULL,
    chat_per_hour       integer     NULL CHECK (chat_per_hour BETWEEN 0 AND 3600),
    icon_permille       smallint    NULL CHECK (icon_permille BETWEEN 0 AND 1000),
    talk_unwatched      boolean     NULL,
    history_lines       smallint    NULL CHECK (history_lines BETWEEN 0 AND 50),
    tip_every_seconds   smallint    NULL CHECK (tip_every_seconds BETWEEN 1 AND 3600),
    tips_per_minute     smallint    NULL CHECK (tips_per_minute BETWEEN 1 AND 120),
    top_on              boolean     NULL,
    leader_least        bigint      NULL CHECK (leader_least >= 0),
    leader_most         bigint      NULL CHECK (leader_most >= 0),
    PRIMARY KEY (version, game_id),
    CONSTRAINT ck_bot_game_settings_leader CHECK (leader_least IS NULL OR leader_most IS NULL OR leader_least <= leader_most)
);

CREATE TABLE game.bot_settings_cancel (
    version         bigint      PRIMARY KEY REFERENCES game.bot_settings_version (version),
    cancelled_at    timestamptz NOT NULL DEFAULT now(),
    cancelled_by    bigint      NOT NULL REFERENCES backoffice.admin_user (id)
);

CREATE TABLE game.bot_settings_host (
    -- The host's machine name (its container), as the round drivers name their lease.
    host            text        PRIMARY KEY CHECK (char_length(host) BETWEEN 1 AND 128),
    applied_version bigint      NULL,
    newest_seen     bigint      NULL,
    -- Why the host refused a version (it broke a rule), or null.
    refused         text        NULL CHECK (char_length(refused) <= 1000),
    seen_at         timestamptz NOT NULL
);

-- ---------------------------------------------------------------------------------------------------
-- A version: the next of its base, and — saved by a person — held no sooner than a minute on, so every host has read it.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.bot_settings_version_holds() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF TG_OP <> 'INSERT' THEN
        RAISE EXCEPTION 'bot settings version %: a version is never changed nor removed; save a new one', OLD.version
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_bot_settings_version_holds';
    END IF;

    IF NEW.base_version IS NOT NULL AND NEW.version <> NEW.base_version + 1 THEN
        RAISE EXCEPTION 'bot settings version %: the version after % is %', NEW.version, NEW.base_version, NEW.base_version + 1
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_bot_settings_version_holds';
    END IF;

    IF NEW.created_by IS NOT NULL AND NEW.effective_at < now() + interval '60 seconds' THEN
        RAISE EXCEPTION 'bot settings version %: takes effect at %, under a minute on; every host must read it first', NEW.version, NEW.effective_at
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_bot_settings_version_holds';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_bot_settings_version_holds
    BEFORE INSERT OR UPDATE OR DELETE ON game.bot_settings_version
    FOR EACH ROW EXECUTE FUNCTION game.bot_settings_version_holds();

-- ---------------------------------------------------------------------------------------------------
-- A game's knobs belong to their version for good.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.bot_game_settings_hold() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    RAISE EXCEPTION 'bot settings version %, game %: a version is never changed nor removed; save a new one', OLD.version, OLD.game_id
        USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_bot_game_settings_hold';
END
$$;

CREATE TRIGGER trg_bot_game_settings_hold
    BEFORE UPDATE OR DELETE ON game.bot_game_settings
    FOR EACH ROW EXECUTE FUNCTION game.bot_game_settings_hold();

-- ---------------------------------------------------------------------------------------------------
-- A cancel: of the newest version, a minute or more before it holds — after that a host may already apply it.
-- ---------------------------------------------------------------------------------------------------
CREATE FUNCTION game.bot_settings_cancel_holds() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    v_effective_at timestamptz;
    v_newest bigint;
BEGIN
    IF TG_OP <> 'INSERT' THEN
        RAISE EXCEPTION 'bot settings cancel of %: a cancel is never changed nor removed', OLD.version
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_bot_settings_cancel_holds';
    END IF;

    SELECT v.effective_at INTO v_effective_at FROM game.bot_settings_version AS v WHERE v.version = NEW.version;
    SELECT max(v.version) INTO v_newest FROM game.bot_settings_version AS v;
    IF NEW.version <> v_newest THEN
        RAISE EXCEPTION 'bot settings version %: only the newest version (%) may be cancelled', NEW.version, v_newest
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_bot_settings_cancel_holds';
    END IF;

    IF now() > v_effective_at - interval '60 seconds' THEN
        RAISE EXCEPTION 'bot settings version %: takes effect at %, too soon to cancel; save a new version instead', NEW.version, v_effective_at
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_bot_settings_cancel_holds';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_bot_settings_cancel_holds
    BEFORE INSERT OR UPDATE OR DELETE ON game.bot_settings_cancel
    FOR EACH ROW EXECUTE FUNCTION game.bot_settings_cancel_holds();

-- The game hosts read every version; they write their own read.
GRANT SELECT ON game.bot_settings_version, game.bot_game_settings, game.bot_settings_cancel TO platform_app;
GRANT SELECT, INSERT, UPDATE ON game.bot_settings_host TO platform_app;

-- The admin host saves versions and cancels: insert only, never an update or a delete.
GRANT SELECT, INSERT ON game.bot_settings_version, game.bot_game_settings, game.bot_settings_cancel TO backoffice_app;
GRANT SELECT ON game.bot_settings_host TO backoffice_app;
