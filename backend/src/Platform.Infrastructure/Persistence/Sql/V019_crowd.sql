-- P7c, the Tài Xỉu crowd tier (owner approved 2026-10-13; docs/THIET-KE-P7C.md). The room should look as busy as a real
-- one — about 2,500 bettors and ~2 billion a round at the peak — without a ledger write per bettor: two crowd POOLS (one per
-- side) bet real money in chunks through the bet writer, and the display shows each chunk as the shares it was split into,
-- named after crowd IDENTITIES. Every coin shown on the table is money in the round's escrow.
--
--   1. A third kind of player, 3 'crowd': the pools and the identities. Every place that picks bots says kind = 2 — the two
--      directors' rosters, Sicbo's seats, rename-bots, create-bots — so kind 3 is never a bot of the directors, never renamed,
--      never counted as one (THIET-KE-P7C §4.1). Rankings leave kind 3 out with the test accounts.
--   2. game.crowd_settings: every knob of a game's crowd, one row per game, bounded by CHECKs; the crowd director reads it at
--      every round, the operator changes it (worker command crowd-settings) and later the admin pages (§14).
--   3. game.crowd_pool: which kind-3 player is a game's pool for which side (one side per player per round: OtherSide).
--   4. game.crowd_chunk: a pool chunk's split — the shares it is shown as — stored ONCE, before the chunk's bet, so every host,
--      every build and every later read shows it the same (§6). Ledger compaction deletes it with its round (V020).
--   5. identity.keep_bot_logins keeps the pools' logins alive as the bots' (kinds 2 and 3).
--
-- Live: new tables whose foreign keys reference game.game_switch, identity.player and game.round (the lock of a new constraint,
-- not of a row), a row in identity.player_kind and one in game.crowd_settings, and a function replaced; a lock the migrator
-- cannot have it gives way to and is tried again, as any migration here (LiveMigration).

INSERT INTO identity.player_kind (code, name) VALUES (3, 'crowd');

CREATE TABLE game.crowd_settings (
    game_id          smallint    PRIMARY KEY REFERENCES game.game_switch (game_id),
    -- The crowd of this game bets and is shown.
    enabled          boolean     NOT NULL,
    -- How many crowd names a round shows at the peak hour, both sides together.
    peak_bettors     integer     NOT NULL,
    -- The pools' own (base) stake per side at the peak hour.
    peak_stake       bigint      NOT NULL,
    -- 24 values, local hours 0..23: the share of the peak, in percent.
    hourly_percent   smallint[]  NOT NULL,
    -- The ± noise of a round's targets, in percent.
    jitter_percent   smallint    NOT NULL,
    -- One chunk per side every this long.
    chunk_ms         integer     NOT NULL,
    -- The largest share a crowd name is shown betting: bigger bets are the kind-2 bots'.
    share_max        bigint      NOT NULL,
    -- The loss ceiling of a round (owner, 2026-10-13: 5 billion): the pools never lean more than this to one side,
    -- |pool Tài − pool Xỉu|; what the pools match between themselves is neutral but for the rake.
    counter_cap      bigint      NOT NULL,
    -- The most one chunk adds to lean against the room, and the share of the room's lean it closes at most.
    counter_step_max bigint      NOT NULL,
    counter_percent  smallint    NOT NULL,
    -- No leaning in the last this-long of betting: a last-second pile is refunded by the balancing, never matched at once.
    counter_quiet_ms integer     NOT NULL,
    changed_at       timestamptz NOT NULL,
    changed_by       text        NOT NULL,
    CONSTRAINT ck_crowd_settings_peak_bettors CHECK (peak_bettors BETWEEN 0 AND 20000),
    CONSTRAINT ck_crowd_settings_peak_stake CHECK (peak_stake BETWEEN 0 AND 100000000000),
    CONSTRAINT ck_crowd_settings_hourly_percent CHECK (cardinality(hourly_percent) = 24 AND 0 <= ALL (hourly_percent)
                                                        AND 100 >= ALL (hourly_percent)),
    CONSTRAINT ck_crowd_settings_jitter_percent CHECK (jitter_percent BETWEEN 0 AND 50),
    CONSTRAINT ck_crowd_settings_chunk_ms CHECK (chunk_ms BETWEEN 500 AND 10000),
    CONSTRAINT ck_crowd_settings_share_max CHECK (share_max BETWEEN 10000 AND 1000000000),
    CONSTRAINT ck_crowd_settings_counter_cap CHECK (counter_cap BETWEEN 0 AND 100000000000),
    CONSTRAINT ck_crowd_settings_counter_step_max CHECK (counter_step_max BETWEEN 0 AND 100000000000),
    CONSTRAINT ck_crowd_settings_counter_percent CHECK (counter_percent BETWEEN 0 AND 100),
    CONSTRAINT ck_crowd_settings_counter_quiet_ms CHECK (counter_quiet_ms BETWEEN 0 AND 60000),
    CONSTRAINT ck_crowd_settings_changed_by CHECK (length(btrim(changed_by)) BETWEEN 1 AND 100)
);

-- Tài Xỉu's crowd, off: the owner's numbers (2,500 bettors, 1 billion a side at the peak, a 5 billion loss ceiling), and the
-- day's shape of BotAudience (thin at 5 h, fullest at 21-22 h).
INSERT INTO game.crowd_settings
       (game_id, enabled, peak_bettors, peak_stake, hourly_percent, jitter_percent, chunk_ms, share_max,
        counter_cap, counter_step_max, counter_percent, counter_quiet_ms, changed_at, changed_by)
VALUES (100, false, 2500, 1000000000,
        ARRAY[62, 52, 42, 33, 29, 28, 30, 37, 45, 53, 60, 65, 68, 68, 70, 73, 77, 82, 88, 94, 98, 100, 100, 82]::smallint[],
        8, 2500, 10000000, 5000000000, 500000000, 40, 3000, now(), 'V019');

CREATE TABLE game.crowd_pool (
    game_id   smallint NOT NULL REFERENCES game.game_switch (game_id),
    -- 1 Tài, 2 Xỉu (Games.TaiXiu.Side).
    side      smallint NOT NULL,
    player_id bigint   NOT NULL REFERENCES identity.player (id),
    PRIMARY KEY (game_id, side),
    CONSTRAINT uq_crowd_pool_player UNIQUE (player_id),
    CONSTRAINT ck_crowd_pool_side CHECK (side IN (1, 2))
);

-- BEFORE, read-only: a pool is a crowd player, never a person or a bot.
CREATE FUNCTION game.crowd_pool_is_crowd() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT EXISTS (SELECT FROM identity.player AS p WHERE p.id = NEW.player_id AND p.kind = 3) THEN
        RAISE EXCEPTION 'the crowd pool of game % side % must be a crowd player (kind 3), not player %', NEW.game_id, NEW.side,
            NEW.player_id
            USING ERRCODE = 'GAM17';
    END IF;
    RETURN NEW;
END
$$;

CREATE TRIGGER trg_crowd_pool_is_crowd
    BEFORE INSERT OR UPDATE ON game.crowd_pool
    FOR EACH ROW EXECUTE FUNCTION game.crowd_pool_is_crowd();

CREATE TABLE game.crowd_chunk (
    -- No CASCADE: ledger compaction deletes a round's chunks itself, and counts them (V020).
    round_id     bigint      NOT NULL REFERENCES game.round (id),
    side         smallint    NOT NULL,
    chunk_no     integer     NOT NULL,
    -- The chunk's bet: game.bet.request_id. A chunk whose bet never landed has no bet to join and is never shown.
    request_id   uuid        NOT NULL,
    -- The shares, in the order shown: who (a crowd identity) and how much. Σ amounts is the chunk bet's amount.
    identity_ids bigint[]    NOT NULL,
    amounts      bigint[]    NOT NULL,
    created_at   timestamptz NOT NULL,
    PRIMARY KEY (round_id, side, chunk_no),
    CONSTRAINT uq_crowd_chunk_request UNIQUE (request_id),
    CONSTRAINT ck_crowd_chunk_side CHECK (side IN (1, 2)),
    CONSTRAINT ck_crowd_chunk_no CHECK (chunk_no >= 0),
    CONSTRAINT ck_crowd_chunk_shares CHECK (cardinality(amounts) BETWEEN 1 AND 1000
                                            AND cardinality(identity_ids) = cardinality(amounts)
                                            AND 0 < ALL (amounts))
);

GRANT SELECT ON game.crowd_settings, game.crowd_pool, game.crowd_chunk TO platform_app;
GRANT INSERT ON game.crowd_pool, game.crowd_chunk TO platform_app;
GRANT UPDATE (enabled, peak_bettors, peak_stake, hourly_percent, jitter_percent, chunk_ms, share_max, counter_cap,
              counter_step_max, counter_percent, counter_quiet_ms, changed_at, changed_by)
    ON game.crowd_settings TO platform_app;

-- V018's function, for kinds 2 and 3: the pools bet through the same live-session check as the bots. Ownership and grants
-- stay as V018 made them (CREATE OR REPLACE keeps both).
CREATE OR REPLACE FUNCTION identity.keep_bot_logins(p_players bigint[], p_now timestamptz, p_lifetime interval) RETURNS integer
    LANGUAGE plpgsql
    SECURITY DEFINER
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    kept integer;
BEGIN
    IF p_now IS NULL OR p_lifetime IS NULL OR p_lifetime <= interval '0' OR p_lifetime > interval '30 days' THEN
        RAISE EXCEPTION 'identity.keep_bot_logins: a time, and a lifetime of more than nothing and at most 30 days, not % and %',
            p_now, p_lifetime
            USING ERRCODE = '22023';
    END IF;

    UPDATE identity.login AS l
       SET last_used_at = greatest(l.last_used_at, p_now),
           expires_at = greatest(l.expires_at, p_now + p_lifetime)
      FROM identity.player AS p
     WHERE p.id = l.player_id
       AND p.kind IN (2, 3)
       AND l.player_id = ANY (p_players)
       AND l.revoked_at IS NULL;
    GET DIAGNOSTICS kept = ROW_COUNT;
    RETURN kept;
END
$$;
