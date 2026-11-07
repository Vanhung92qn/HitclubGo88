-- Bắn Cá (gid 400, bundle cc30-fish4-1993): the rooms' money rules, the desks and the seeds of their fish worlds, a player's
-- sessions at a desk, their batches, bullets and catches, the escrow kind of a session, and the switch — inserted CLOSED
-- (docs/THIET-KE-BAN-CA.md §6, approved 2026-11-07). V340: the lane's own number (V340–V349), stamp 20261107170000.
--
-- A session is one sitting at a desk: the player's whole main balance goes into the session's escrow when it opens (the
-- buy-in), every batch of the player's shots, catches and refunds moves money between that escrow and the house in ONE
-- database transaction, and the escrow goes back to the main account when it closes. Business decisions live in C#
-- (Games.BanCa, Platform.Infrastructure.Games.BanCa). This file declares what must hold whatever the code does:
--   * one open session per player, one per seat of a desk, one per table ticket                      (partial unique)
--   * a session's money columns move only with its batch number, which moves by one; its top-ups by one; it closes once
--     and never changes after; what it was opened with never changes                                   (assert-only trigger)
--   * a closed session paid back exactly buy-in + top-ups − staked + won + refunded                     (CHECK)
--   * a bullet is written once with its bet and the batch that charged it, and resolves once: missed, caught or refunded,
--     in that batch or a later one                                                                      (CHECK + trigger)
--   * a fish of a desk is caught once; a bullet catches one fish, at the bullet's own bet, at its own desk (keys)
--   * a catch pays bet × multiplier                                                                       (CHECK)
-- Money never moves here: a session's buy-in, its batches, its top-ups and its close are ledger transactions (reference kind
-- 30) that write these rows in the same database transaction — or, for a batch whose money nets to nothing, an ordinary
-- transaction that writes the same rows. The ledger's non-negative balance keeps a session's escrow honest.

-- ---------------------------------------------------------------------------------------------------
-- The rooms: their bullet levels (BetConfig on the wire, at most 10 and rising: the client's limits) and return to player.
-- Read by the game host when a player enters; the admin's levers change them (docs/THIET-KE-BAN-CA.md §11). A level is at
-- most 900719925474 (Games.BanCa.CatchOdds.MostBet): no catch pays more than 10000 bullets, so every pay is exact in
-- JavaScript (rule 13) and a batch never fails on its arithmetic.
-- ---------------------------------------------------------------------------------------------------

CREATE FUNCTION game.banca_bets_rise(p_bets bigint[]) RETURNS boolean
    LANGUAGE sql
    IMMUTABLE
    SET search_path = pg_catalog, pg_temp
AS $$
    SELECT coalesce(bool_and(p_bets[i] < p_bets[i + 1]), true)
      FROM generate_subscripts(p_bets, 1) AS i
     WHERE i < cardinality(p_bets)
$$;

CREATE TABLE game.banca_room (
    room_kind  smallint    PRIMARY KEY,
    bets       bigint[]    NOT NULL,
    rtp_bp     integer     NOT NULL,
    updated_at timestamptz NOT NULL DEFAULT now(),
    CONSTRAINT ck_banca_room_kind CHECK (room_kind IN (1, 3, 4)),
    CONSTRAINT ck_banca_room_bets CHECK (cardinality(bets) BETWEEN 1 AND 10
                                         AND array_position(bets, NULL) IS NULL
                                         AND 0 < ALL (bets) AND 900719925474 >= ALL (bets)
                                         AND game.banca_bets_rise(bets)),
    CONSTRAINT ck_banca_room_rtp CHECK (rtp_bp BETWEEN 0 AND 10000)
);

-- Q2 and Q3, approved 2026-11-07 (Games.BanCa.Rooms.Defaults; a test keeps the two the same).
INSERT INTO game.banca_room (room_kind, bets, rtp_bp) VALUES
    (1, '{100,200,500,1000,2000,5000,10000,20000,50000,100000}', 9600),
    (3, '{1000,2000,5000,10000,20000,50000,100000,200000,500000,1000000}', 9600),
    (4, '{1000,2000,5000,10000,20000,50000,100000,200000,500000,1000000}', 9600);

-- ---------------------------------------------------------------------------------------------------
-- The desks: four seats and one fish world, a pure function of its seed from its world's start (Games.BanCa.FishSchedule).
-- ---------------------------------------------------------------------------------------------------

CREATE SEQUENCE game.banca_desk_id_seq AS bigint;

CREATE TABLE game.banca_desk (
    id               bigint      PRIMARY KEY,
    game_id          smallint    NOT NULL,
    room_kind        smallint    NOT NULL REFERENCES game.banca_room (room_kind),
    -- A cryptographic draw: the world generator spreads it, and decides no money with it.
    seed             bigint      NOT NULL,
    -- The world's millisecond 0: a fish's BuildTick on the wire is this plus its time in the world. Before the desk opened,
    -- so that the first player finds the sea already full.
    world_started_at timestamptz NOT NULL,
    opened_at        timestamptz NOT NULL DEFAULT clock_timestamp(),
    closed_at        timestamptz,
    CONSTRAINT ck_banca_desk_game CHECK (game_id = 400),
    CONSTRAINT ck_banca_desk_world CHECK (world_started_at <= opened_at),
    CONSTRAINT ck_banca_desk_closed CHECK (closed_at IS NULL OR closed_at >= opened_at)
);

CREATE INDEX ix_banca_desk_open ON game.banca_desk (room_kind) WHERE closed_at IS NULL;

CREATE FUNCTION game.banca_desk_guard() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.id, NEW.game_id, NEW.room_kind, NEW.seed, NEW.world_started_at, NEW.opened_at)
       IS DISTINCT FROM (OLD.id, OLD.game_id, OLD.room_kind, OLD.seed, OLD.world_started_at, OLD.opened_at) THEN
        RAISE EXCEPTION 'banca desk %: its world never changes', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_banca_desk_guard';
    END IF;

    IF OLD.closed_at IS NOT NULL AND NEW.closed_at IS DISTINCT FROM OLD.closed_at THEN
        RAISE EXCEPTION 'banca desk %: a desk closes once', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_banca_desk_guard';
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_banca_desk_guard
    BEFORE UPDATE ON game.banca_desk
    FOR EACH ROW EXECUTE FUNCTION game.banca_desk_guard();

-- ---------------------------------------------------------------------------------------------------
-- The sessions: one sitting of one player at one seat of a desk, and the money it holds.
-- ---------------------------------------------------------------------------------------------------

CREATE SEQUENCE game.banca_session_id_seq AS bigint;

CREATE TABLE game.banca_session (
    -- Taken from the sequence BEFORE the buy-in's transaction: its key, its reference and its escrow's owner name it.
    id            bigint      PRIMARY KEY,
    game_id       smallint    NOT NULL,
    player_id     bigint      NOT NULL REFERENCES identity.player (id),
    login_id      bigint      NOT NULL,
    desk_id       bigint      NOT NULL REFERENCES game.banca_desk (id),
    seat          smallint    NOT NULL,
    -- SHA-256 of the table ticket the desk socket presents as its subprotocol (docs/HOP-DONG-BAN-CA.md §2.3); never the ticket.
    ticket_hash   bytea       NOT NULL,
    -- 1 open · 2 closed (the escrow went back to the main account).
    status        smallint    NOT NULL DEFAULT 1,
    -- The last batch written; the next is batch_seq + 1. Every batch moves it by exactly one.
    batch_seq     integer     NOT NULL DEFAULT 0,
    -- What the escrow was given: the main balance at the open, then each top-up.
    buy_in        bigint      NOT NULL,
    top_ups       bigint      NOT NULL DEFAULT 0,
    top_up_count  integer     NOT NULL DEFAULT 0,
    -- The sums of the session's batches: bullets charged, catches paid, bullets refunded.
    staked        bigint      NOT NULL DEFAULT 0,
    won           bigint      NOT NULL DEFAULT 0,
    refunded      bigint      NOT NULL DEFAULT 0,
    -- What went back to the main account at the close.
    cashed_out    bigint,
    -- Until when a socket holds the seat; past it, any host's sweep closes the session.
    held_until    timestamptz NOT NULL,
    -- The business day the session began on (Asia/Ho_Chi_Minh: Platform.Core.Time.BusinessCalendar).
    business_day  date        NOT NULL,
    opened_at     timestamptz NOT NULL DEFAULT clock_timestamp(),
    last_batch_at timestamptz,
    closed_at     timestamptz,
    CONSTRAINT ck_banca_session_game CHECK (game_id = 400),
    CONSTRAINT ck_banca_session_seat CHECK (seat BETWEEN 0 AND 3),
    CONSTRAINT ck_banca_session_status CHECK (status IN (1, 2)),
    CONSTRAINT ck_banca_session_ticket CHECK (octet_length(ticket_hash) = 32),
    CONSTRAINT ck_banca_session_counts CHECK (batch_seq >= 0 AND top_up_count >= 0),
    CONSTRAINT ck_banca_session_money CHECK (
        buy_in BETWEEN 1 AND 9007199254740991 AND top_ups BETWEEN 0 AND 9007199254740991 AND staked BETWEEN 0 AND 9007199254740991
        AND won BETWEEN 0 AND 9007199254740991 AND refunded BETWEEN 0 AND 9007199254740991),
    -- What the escrow holds, by the session's own sums: never below nothing (the ledger holds the account to it too).
    CONSTRAINT ck_banca_session_holds CHECK (buy_in + top_ups - staked + won + refunded BETWEEN 0 AND 9007199254740991),
    CONSTRAINT ck_banca_session_closed CHECK ((status = 1) = (closed_at IS NULL) AND (status = 1) = (cashed_out IS NULL)),
    CONSTRAINT ck_banca_session_paid_back CHECK (cashed_out IS NULL OR cashed_out = buy_in + top_ups - staked + won + refunded),
    -- What a catch names: its session at its desk.
    CONSTRAINT uq_banca_session_desk UNIQUE (id, desk_id)
);

CREATE UNIQUE INDEX uq_banca_session_open ON game.banca_session (player_id) WHERE status = 1;
CREATE UNIQUE INDEX uq_banca_session_seat ON game.banca_session (desk_id, seat) WHERE status = 1;
CREATE UNIQUE INDEX uq_banca_session_ticket ON game.banca_session (ticket_hash);
CREATE INDEX ix_banca_session_held ON game.banca_session (held_until) WHERE status = 1;
CREATE INDEX ix_banca_session_player ON game.banca_session (player_id, id DESC);
CREATE INDEX ix_banca_session_closed ON game.banca_session (closed_at) WHERE status = 2;

CREATE FUNCTION game.banca_session_guard() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF OLD.status <> 1 THEN
        RAISE EXCEPTION 'banca session %: a closed session never changes', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_banca_session_guard';
    END IF;

    IF (NEW.id, NEW.game_id, NEW.player_id, NEW.login_id, NEW.desk_id, NEW.seat, NEW.ticket_hash, NEW.buy_in, NEW.business_day, NEW.opened_at)
       IS DISTINCT FROM (OLD.id, OLD.game_id, OLD.player_id, OLD.login_id, OLD.desk_id, OLD.seat, OLD.ticket_hash, OLD.buy_in, OLD.business_day, OLD.opened_at) THEN
        RAISE EXCEPTION 'banca session %: what it was opened with never changes', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_banca_session_guard';
    END IF;

    IF NEW.batch_seq NOT IN (OLD.batch_seq, OLD.batch_seq + 1) THEN
        RAISE EXCEPTION 'banca session %: batches go one by one', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_banca_session_guard';
    END IF;

    -- The batch's sums move with the batch only, and only up.
    IF NEW.batch_seq = OLD.batch_seq AND (NEW.staked, NEW.won, NEW.refunded, NEW.last_batch_at) IS DISTINCT FROM (OLD.staked, OLD.won, OLD.refunded, OLD.last_batch_at) THEN
        RAISE EXCEPTION 'banca session %: its sums change only with a batch', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_banca_session_guard';
    END IF;

    IF NEW.staked < OLD.staked OR NEW.won < OLD.won OR NEW.refunded < OLD.refunded THEN
        RAISE EXCEPTION 'banca session %: its sums never go down', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_banca_session_guard';
    END IF;

    IF NEW.top_up_count NOT IN (OLD.top_up_count, OLD.top_up_count + 1)
       OR (NEW.top_up_count = OLD.top_up_count AND NEW.top_ups <> OLD.top_ups)
       OR (NEW.top_up_count = OLD.top_up_count + 1 AND NEW.top_ups <= OLD.top_ups) THEN
        RAISE EXCEPTION 'banca session %: a top-up adds money, one at a time', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_banca_session_guard';
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_banca_session_guard
    BEFORE UPDATE ON game.banca_session
    FOR EACH ROW EXECUTE FUNCTION game.banca_session_guard();

-- ---------------------------------------------------------------------------------------------------
-- A session's batches: what each one wrote, written last in its own transaction. Bullets and catches carry the batch's
-- number; the reconciliation holds that they add up to this row and to the batch's ledger transaction, if it has one (a
-- batch whose money nets to nothing has none: the ledger moves money, not nothing).
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.banca_batch (
    session_id bigint      NOT NULL REFERENCES game.banca_session (id),
    seq        integer     NOT NULL,
    -- Bullets charged, and their bets.
    shots      integer     NOT NULL,
    staked     bigint      NOT NULL,
    -- Fires the escrow could not pay: never charged, never written as bullets.
    refused    integer     NOT NULL,
    -- Hits resolved (missed or caught), the catches among them and what they paid.
    hits       integer     NOT NULL,
    caught     integer     NOT NULL,
    won        bigint      NOT NULL,
    -- Bullets refunded, and their bets.
    refunds    integer     NOT NULL,
    refunded   bigint      NOT NULL,
    -- SHA-256 of what the batch was asked to write (BanCaBatch.Intent): a batch retried after an unknown outcome finds
    -- itself here and is read back, never written twice — a batch without money has no ledger key to find.
    intent_hash bytea      NOT NULL,
    written_at timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY (session_id, seq),
    CONSTRAINT ck_banca_batch_seq CHECK (seq >= 1),
    CONSTRAINT ck_banca_batch_intent CHECK (octet_length(intent_hash) = 32),
    CONSTRAINT ck_banca_batch_counts CHECK (shots >= 0 AND refused >= 0 AND hits >= 0 AND caught BETWEEN 0 AND hits AND refunds >= 0),
    CONSTRAINT ck_banca_batch_money CHECK (staked BETWEEN 0 AND 9007199254740991 AND won BETWEEN 0 AND 9007199254740991 AND refunded BETWEEN 0 AND 9007199254740991)
);

-- ---------------------------------------------------------------------------------------------------
-- A session's bullets: one row each, written by the batch that charged its bet, resolved once by a later batch or the same.
-- A fire the escrow could not pay never becomes a bullet. Bullet ids are the client's (its clock's milliseconds, one a shot).
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.banca_bullet (
    session_id   bigint   NOT NULL REFERENCES game.banca_session (id),
    bullet_id    bigint   NOT NULL,
    bet          bigint   NOT NULL,
    fired_seq    integer  NOT NULL,
    -- 1 missed (it hit and caught nothing) · 2 caught · 3 refunded (the client dropped it unflown); null while in flight.
    outcome      smallint,
    resolved_seq integer,
    PRIMARY KEY (session_id, bullet_id),
    -- What a catch names: the bullet at its own bet.
    CONSTRAINT uq_banca_bullet_bet UNIQUE (session_id, bullet_id, bet),
    CONSTRAINT ck_banca_bullet_bet CHECK (bet BETWEEN 1 AND 900719925474),
    CONSTRAINT ck_banca_bullet_seq CHECK (fired_seq >= 1),
    CONSTRAINT ck_banca_bullet_outcome CHECK (outcome IN (1, 2, 3)),
    CONSTRAINT ck_banca_bullet_resolved CHECK ((outcome IS NULL) = (resolved_seq IS NULL) AND (resolved_seq IS NULL OR resolved_seq >= fired_seq))
);

CREATE INDEX ix_banca_bullet_flying ON game.banca_bullet (session_id) WHERE outcome IS NULL;
CREATE INDEX ix_banca_bullet_fired ON game.banca_bullet (session_id, fired_seq);
CREATE INDEX ix_banca_bullet_resolved ON game.banca_bullet (session_id, resolved_seq) WHERE resolved_seq IS NOT NULL;

CREATE FUNCTION game.banca_bullet_guard() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.session_id, NEW.bullet_id, NEW.bet, NEW.fired_seq) IS DISTINCT FROM (OLD.session_id, OLD.bullet_id, OLD.bet, OLD.fired_seq) THEN
        RAISE EXCEPTION 'banca bullet %/%: a bullet''s bet and charge never change', OLD.session_id, OLD.bullet_id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_banca_bullet_guard';
    END IF;

    IF OLD.outcome IS NOT NULL THEN
        RAISE EXCEPTION 'banca bullet %/%: a bullet resolves once', OLD.session_id, OLD.bullet_id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_banca_bullet_guard';
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_banca_bullet_guard
    BEFORE UPDATE ON game.banca_bullet
    FOR EACH ROW EXECUTE FUNCTION game.banca_bullet_guard();

-- ---------------------------------------------------------------------------------------------------
-- The catches: a fish of a desk's world is caught once (whoever shot it); a bullet catches one fish, at its own bet, at its
-- session's desk. The first transaction that inserts the row is paid; a second gets nothing, in its own transaction.
-- ---------------------------------------------------------------------------------------------------

CREATE TABLE game.banca_kill (
    desk_id    bigint      NOT NULL REFERENCES game.banca_desk (id),
    fish_id    bigint      NOT NULL,
    session_id bigint      NOT NULL,
    bullet_id  bigint      NOT NULL,
    seq        integer     NOT NULL,
    fish_kind  integer     NOT NULL,
    bet        bigint      NOT NULL,
    multiplier integer     NOT NULL,
    won        bigint      NOT NULL,
    killed_at  timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY (desk_id, fish_id),
    CONSTRAINT uq_banca_kill_bullet UNIQUE (session_id, bullet_id),
    CONSTRAINT fk_banca_kill_bullet FOREIGN KEY (session_id, bullet_id, bet) REFERENCES game.banca_bullet (session_id, bullet_id, bet),
    CONSTRAINT fk_banca_kill_desk FOREIGN KEY (session_id, desk_id) REFERENCES game.banca_session (id, desk_id),
    CONSTRAINT ck_banca_kill_fish CHECK (fish_id >= 1 AND fish_kind >= 0 AND seq >= 1),
    CONSTRAINT ck_banca_kill_pays CHECK (multiplier BETWEEN 1 AND 10000 AND won = bet * multiplier AND won <= 9007199254740991)
);

CREATE INDEX ix_banca_kill_seq ON game.banca_kill (session_id, seq);
CREATE INDEX ix_banca_kill_recent ON game.banca_kill (desk_id, killed_at);

-- ---------------------------------------------------------------------------------------------------
-- The ledger: a session's escrow. Owned by its game.banca_session.id.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO ledger.account_kind (code, name, allow_negative, singleton) VALUES
    (72, 'ban_ca_session_escrow', false, false);

-- ---------------------------------------------------------------------------------------------------
-- The switch, CLOSED: an operator opens it (game-switch 400 open). No lease, no round: each player's session serves it.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (400, false, now(), 'migration V340', 'Ban Ca is brought in closed: it opens with game-switch 400 open');

INSERT INTO game.session_game (game_id) VALUES (400);

-- ---------------------------------------------------------------------------------------------------
-- Privileges of the runtime role: rows are added and moved forward, never rewritten or deleted.
-- ---------------------------------------------------------------------------------------------------

GRANT USAGE ON SEQUENCE game.banca_desk_id_seq, game.banca_session_id_seq TO platform_app;
GRANT SELECT ON game.banca_room, game.banca_desk, game.banca_session, game.banca_batch, game.banca_bullet, game.banca_kill TO platform_app;

GRANT INSERT (id, game_id, room_kind, seed, world_started_at, opened_at) ON game.banca_desk TO platform_app;
GRANT UPDATE (closed_at) ON game.banca_desk TO platform_app;

GRANT INSERT (id, game_id, player_id, login_id, desk_id, seat, ticket_hash, buy_in, held_until, business_day) ON game.banca_session TO platform_app;
GRANT UPDATE (status, batch_seq, top_ups, top_up_count, staked, won, refunded, cashed_out, held_until, last_batch_at, closed_at) ON game.banca_session TO platform_app;

GRANT INSERT (session_id, seq, shots, staked, refused, hits, caught, won, refunds, refunded, intent_hash) ON game.banca_batch TO platform_app;
GRANT INSERT (session_id, bullet_id, bet, fired_seq) ON game.banca_bullet TO platform_app;
GRANT UPDATE (outcome, resolved_seq) ON game.banca_bullet TO platform_app;
GRANT INSERT (desk_id, fish_id, session_id, bullet_id, seq, fish_kind, bet, multiplier, won) ON game.banca_kill TO platform_app;
