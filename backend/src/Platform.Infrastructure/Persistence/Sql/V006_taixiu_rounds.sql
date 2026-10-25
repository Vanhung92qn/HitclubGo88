-- Tài Xỉu (gid 100): its rounds, bets and players' positions, and the lease of the host that drives them
-- (docs/THIET-KE-P5.md §4.2–4.4, approved 2026-10-09).
--
-- Business decisions — who wins, what balancing refunds, which bets are taken — live in C# (Games.TaiXiu,
-- Platform.Infrastructure.Games.TaiXiu). This file declares what must hold whatever the code does:
--   * a round moves only 1 → 2 → 3 (closed, settled) or 1 → 5 → 4 (frozen to void, voided)   (assert-only trigger)
--   * a round with dice is never voided, and its dice and outcome never change once drawn    (same trigger)
--   * at most one live round (1, 2 or 5) per game: the next cannot open before the money of the last is done
--                                                                                            (partial unique index)
--   * session numbers are unique per game                                                     (UNIQUE)
--   * a player holds one side per round; every bet is on its player's side                    (key + foreign key)
--   * the runtime role cannot insert a round in any state but open, nor rewrite what it was played under
--                                                                                            (column privileges)
-- Money never moves here: bets, settlement and voids are ledger transactions that write these rows in the same database
-- transaction (PostgresLedger.PostWithinLockedAsync).

CREATE SCHEMA game;
GRANT USAGE ON SCHEMA game TO platform_app;

-- ---------------------------------------------------------------------------------------------------
-- The lease: which host drives a game's rounds. Correctness never depends on it — every transition is conditional and
-- the constraints above hold for any number of drivers — it keeps one host from doing the work twice and lets recovery
-- know whether a driver was present when betting had to close (THIET-KE-P5 §4.8).
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.lease (
    game_id      smallint    PRIMARY KEY,
    -- Host name of the holder (a container keeps it across a restart): a restarted container takes its lease back at once.
    holder_host  text,
    -- One per process start: the holder of THIS lease, as transitions name it.
    holder_id    uuid,
    -- Bumped by every acquisition: a transition names the epoch it holds, so a holder that lost the lease cannot act.
    epoch        bigint      NOT NULL DEFAULT 0,
    expires_at   timestamptz NOT NULL DEFAULT '-infinity',
    -- Set by a draining holder: any other host may take the lease at once.
    offered      boolean     NOT NULL DEFAULT false,
    CONSTRAINT ck_lease_holder CHECK ((holder_host IS NULL) = (holder_id IS NULL)),
    CONSTRAINT ck_lease_epoch CHECK (epoch >= 0)
);

INSERT INTO game.lease (game_id) VALUES (100);

-- ---------------------------------------------------------------------------------------------------
-- Rounds
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.round (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- The client's gid (100 = Tài Xỉu).
    game_id     smallint    NOT NULL,
    -- The session number players see ("#" + sid): consecutive per game, as the client asks sid − 1 and sid ± 1.
    sid         bigint      NOT NULL,
    -- 1 open · 2 closed (bets frozen, dice and every player's outcome stored) · 3 settled · 5 frozen to void · 4 voided.
    status      smallint    NOT NULL DEFAULT 1,
    -- What the round is played under, copied from the configuration when it opens.
    bet_ms      integer     NOT NULL,
    pay_ms      integer     NOT NULL,
    rake_bp     integer     NOT NULL,
    min_stake   bigint      NOT NULL,
    opens_at    timestamptz NOT NULL,
    closes_at   timestamptz NOT NULL,
    -- When the bets were frozen: by closing (2) or to void (5).
    closed_at   timestamptz,
    settled_at  timestamptz,
    voided_at   timestamptz,
    die1        smallint,
    die2        smallint,
    die3        smallint,
    -- Each side's total after balancing (the client's gBB).
    matched     bigint,
    CONSTRAINT uq_round_sid UNIQUE (game_id, sid),
    CONSTRAINT ck_round_sid CHECK (sid >= 1),
    CONSTRAINT ck_round_status CHECK (status IN (1, 2, 3, 4, 5)),
    -- Whole seconds (the client divides by 1000 without rounding); paying outlasts the client's 6 s shake.
    CONSTRAINT ck_round_durations CHECK (bet_ms > 0 AND bet_ms % 1000 = 0 AND pay_ms > 6000 AND pay_ms % 1000 = 0),
    CONSTRAINT ck_round_rake CHECK (rake_bp BETWEEN 0 AND 10000),
    CONSTRAINT ck_round_min_stake CHECK (min_stake BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_round_closes_at CHECK (closes_at = opens_at + bet_ms * interval '1 millisecond'),
    CONSTRAINT ck_round_frozen CHECK ((closed_at IS NULL) = (status = 1) AND (closed_at IS NULL OR closed_at >= opens_at)),
    CONSTRAINT ck_round_settled CHECK ((settled_at IS NULL) = (status <> 3)),
    CONSTRAINT ck_round_voided CHECK ((voided_at IS NULL) = (status <> 4)),
    -- Dice and outcome exactly when the round was closed (2) and after (3).
    CONSTRAINT ck_round_dice CHECK (
        (status IN (2, 3)) = (die1 IS NOT NULL AND die2 IS NOT NULL AND die3 IS NOT NULL AND matched IS NOT NULL)
        AND (status IN (2, 3) OR (die1 IS NULL AND die2 IS NULL AND die3 IS NULL AND matched IS NULL))),
    CONSTRAINT ck_round_faces CHECK (die1 BETWEEN 1 AND 6 AND die2 BETWEEN 1 AND 6 AND die3 BETWEEN 1 AND 6),
    CONSTRAINT ck_round_matched CHECK (matched BETWEEN 0 AND 9007199254740991)
);

-- One live round per game: the next opens only once the money of the last is done, and two drivers cannot both open one.
CREATE UNIQUE INDEX uq_round_live ON game.round (game_id) WHERE status IN (1, 2, 5);

-- Every UPDATE of a round is one of the four transitions, and what was drawn never changes. Assert-only: it decides
-- nothing, it refuses (CLAUDE.md §8). A round with dice — its result already told to players — can only be settled.
CREATE FUNCTION game.round_assert_transition() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NOT ((OLD.status = 1 AND NEW.status IN (2, 5))
         OR (OLD.status = 2 AND NEW.status = 3)
         OR (OLD.status = 5 AND NEW.status = 4)) THEN
        RAISE EXCEPTION 'round % cannot go from status % to %', OLD.id, OLD.status, NEW.status
            USING ERRCODE = 'GAM01';
    END IF;

    IF OLD.status = 2
       AND (NEW.die1, NEW.die2, NEW.die3, NEW.matched, NEW.closed_at)
           IS DISTINCT FROM (OLD.die1, OLD.die2, OLD.die3, OLD.matched, OLD.closed_at) THEN
        RAISE EXCEPTION 'round % keeps the dice, outcome and close time it was closed with', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    IF OLD.status = 5 AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'round % keeps the time it was frozen at', OLD.id
            USING ERRCODE = 'GAM02';
    END IF;

    RETURN NEW;
END
$$;

CREATE TRIGGER trg_round_assert_transition
    BEFORE UPDATE ON game.round
    FOR EACH ROW EXECUTE FUNCTION game.round_assert_transition();

-- ---------------------------------------------------------------------------------------------------
-- Live totals, positions and bets
-- ---------------------------------------------------------------------------------------------------

-- Each side's money and players, kept by the bet batches (the replies to 1000 and the 1008 totals read them).
CREATE TABLE game.round_side (
    round_id  bigint   NOT NULL REFERENCES game.round (id),
    side      smallint NOT NULL,
    stake     bigint   NOT NULL DEFAULT 0,
    players   integer  NOT NULL DEFAULT 0,
    PRIMARY KEY (round_id, side),
    CONSTRAINT ck_round_side_side CHECK (side IN (1, 2)),
    CONSTRAINT ck_round_side_stake CHECK (stake BETWEEN 0 AND 9007199254740991),
    CONSTRAINT ck_round_side_players CHECK (players >= 0)
);

-- One row per player and round: the key IS the rule "one side per player per round" (F8). The outcome columns are
-- written when the round closes, all three at once, and settlement pays exactly them.
CREATE TABLE game.round_player (
    round_id   bigint   NOT NULL REFERENCES game.round (id),
    player_id  bigint   NOT NULL REFERENCES identity.player (id),
    side       smallint NOT NULL,
    stake      bigint   NOT NULL,
    bets       integer  NOT NULL,
    refund     bigint,
    payout     bigint,
    rake       bigint,
    PRIMARY KEY (round_id, player_id),
    -- The target of game.bet's foreign key: a bet is on its player's side.
    CONSTRAINT uq_round_player_side UNIQUE (round_id, player_id, side),
    CONSTRAINT ck_round_player_side CHECK (side IN (1, 2)),
    CONSTRAINT ck_round_player_stake CHECK (stake BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_round_player_bets CHECK (bets >= 1),
    CONSTRAINT ck_round_player_outcome CHECK (
        (refund IS NULL) = (payout IS NULL) AND (payout IS NULL) = (rake IS NULL)
        AND (refund IS NULL OR (refund BETWEEN 0 AND stake AND payout BETWEEN 0 AND 9007199254740991 AND rake >= 0)))
);

-- A player's rounds, newest first: the bet history (1009) and the daily ranking.
CREATE INDEX ix_round_player_player ON game.round_player (player_id, round_id DESC);

CREATE TABLE game.bet (
    id          bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    -- Chosen by the host when the bet arrives: tells, after a batch whose outcome was unknown, whether this bet went in.
    request_id  uuid        NOT NULL,
    round_id    bigint      NOT NULL,
    player_id   bigint      NOT NULL,
    -- The login that placed it (no foreign key: ended logins are deleted by housekeeping, bets never are).
    login_id    bigint      NOT NULL,
    side        smallint    NOT NULL,
    amount      bigint      NOT NULL,
    placed_at   timestamptz NOT NULL DEFAULT now(),
    -- Written when the round closes: what balancing gave back to this bet.
    refund      bigint,
    CONSTRAINT uq_bet_request UNIQUE (request_id),
    CONSTRAINT fk_bet_position FOREIGN KEY (round_id, player_id, side)
        REFERENCES game.round_player (round_id, player_id, side),
    CONSTRAINT ck_bet_amount CHECK (amount BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_bet_refund CHECK (refund BETWEEN 0 AND amount)
);

-- A round's bets in placement order: balancing (last first), the session detail (1007).
CREATE INDEX ix_bet_round ON game.bet (round_id, id);

-- ---------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------

GRANT SELECT ON game.lease, game.round, game.round_side, game.round_player, game.bet TO platform_app;

GRANT UPDATE (holder_host, holder_id, epoch, expires_at, offered) ON game.lease TO platform_app;

-- No status, no close, no dice: a round is inserted open, and only a transition moves it.
GRANT INSERT (game_id, sid, bet_ms, pay_ms, rake_bp, min_stake, opens_at, closes_at) ON game.round TO platform_app;
GRANT UPDATE (status, closed_at, settled_at, voided_at, die1, die2, die3, matched) ON game.round TO platform_app;

GRANT INSERT (round_id, side) ON game.round_side TO platform_app;
GRANT UPDATE (stake, players) ON game.round_side TO platform_app;

GRANT INSERT (round_id, player_id, side, stake, bets) ON game.round_player TO platform_app;
GRANT UPDATE (stake, bets, refund, payout, rake) ON game.round_player TO platform_app;

GRANT INSERT (request_id, round_id, player_id, login_id, side, amount) ON game.bet TO platform_app;
GRANT UPDATE (refund) ON game.bet TO platform_app;
