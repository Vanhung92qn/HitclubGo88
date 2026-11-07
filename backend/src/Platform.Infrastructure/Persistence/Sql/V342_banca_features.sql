-- Bắn Cá's special fish (docs/THIET-KE-BAN-CA.md §9.1, approved by the owner on 2026-11-07; plan step G): a catch that takes
-- other fish along — the bomb's blast, the king's soldiers, a school's leader's followers — and the laser a squid's catch
-- grants: the player's own, held 24 hours, fired once, its beam killing fish up to its budget at the bet of the squid's bullet.
--
-- Money moves exactly as before: every fish is a row of game.banca_kill (one fish pays once, whoever kills it, by its primary
-- key), paid by the batch that inserts it, into the session's escrow from the house, in the batch's one transaction. A fish
-- taken along names its catch (cause_fish_id: the catch's fish, of the same bullet); a fish of a laser's beam names its laser
-- (laser_id, at the laser's bet), and no bullet.
--
-- Live: a new table and its sequence; on game.banca_kill a column made nullable, two nullable columns, constraints added
-- (a short scan of a table of a few rows: the game is closed), grants.

CREATE SEQUENCE game.banca_laser_id_seq AS bigint;

CREATE TABLE game.banca_laser (
    id                 bigint      PRIMARY KEY DEFAULT nextval('game.banca_laser_id_seq'),
    player_id          bigint      NOT NULL REFERENCES identity.player (id),
    -- The catch that granted it: its session, its batch, the squid. No foreign key: a laser outlives its session's compaction.
    granted_session_id bigint      NOT NULL,
    granted_seq        integer     NOT NULL,
    squid_fish_id      bigint      NOT NULL,
    -- The bet of the bullet that caught the squid: what each multiplier of its beam pays.
    bet                bigint      NOT NULL,
    budget             integer     NOT NULL,
    -- 1 held · 2 fired · 3 expired unfired.
    status             smallint    NOT NULL DEFAULT 1,
    granted_at         timestamptz NOT NULL DEFAULT clock_timestamp(),
    expires_at         timestamptz NOT NULL,
    -- Fired: the session and the batch that fired it, and the multipliers of the fish its beam killed, at most its budget.
    fired_session_id   bigint,
    fired_seq          integer,
    spent              integer,
    ended_at           timestamptz,
    CONSTRAINT uq_banca_laser_bet UNIQUE (id, bet),
    CONSTRAINT ck_banca_laser_bet CHECK (bet BETWEEN 1 AND 900719925474),
    CONSTRAINT ck_banca_laser_budget CHECK (budget BETWEEN 1 AND 10000 AND granted_seq >= 1 AND squid_fish_id >= 1),
    CONSTRAINT ck_banca_laser_status CHECK (status IN (1, 2, 3)),
    CONSTRAINT ck_banca_laser_fired CHECK (
        (status = 2) = (fired_session_id IS NOT NULL) AND (status = 2) = (fired_seq IS NOT NULL) AND (status = 2) = (spent IS NOT NULL)
        AND (status = 1) = (ended_at IS NULL)),
    CONSTRAINT ck_banca_laser_spent CHECK (spent IS NULL OR spent BETWEEN 0 AND budget),
    CONSTRAINT ck_banca_laser_expires CHECK (expires_at > granted_at)
);

-- One held laser a player: the client shows one laser gun at a time (gfLaserGun.ts).
CREATE UNIQUE INDEX uq_banca_laser_held ON game.banca_laser (player_id) WHERE status = 1;
CREATE INDEX ix_banca_laser_granted ON game.banca_laser (granted_session_id, granted_seq);
CREATE INDEX ix_banca_laser_fired ON game.banca_laser (fired_session_id, fired_seq) WHERE status = 2;

CREATE FUNCTION game.banca_laser_guard() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF (NEW.id, NEW.player_id, NEW.granted_session_id, NEW.granted_seq, NEW.squid_fish_id, NEW.bet, NEW.budget, NEW.granted_at, NEW.expires_at)
       IS DISTINCT FROM (OLD.id, OLD.player_id, OLD.granted_session_id, OLD.granted_seq, OLD.squid_fish_id, OLD.bet, OLD.budget, OLD.granted_at, OLD.expires_at) THEN
        RAISE EXCEPTION 'banca laser %: what it was granted with never changes', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_banca_laser_guard';
    END IF;

    IF OLD.status <> 1 THEN
        RAISE EXCEPTION 'banca laser %: a laser fires or expires once', OLD.id USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_banca_laser_guard';
    END IF;

    RETURN NEW;
END;
$$;

CREATE TRIGGER trg_banca_laser_guard
    BEFORE UPDATE ON game.banca_laser
    FOR EACH ROW EXECUTE FUNCTION game.banca_laser_guard();

-- The catches: a bullet's own catch (cause and laser null), a fish its catch took along (cause_fish_id: that catch's fish,
-- same bullet, same bet), a fish of a laser's beam (laser_id, no bullet, the laser's bet). A bullet catches one fish of its
-- own; whatever comes along names it.
ALTER TABLE game.banca_kill
    ALTER COLUMN bullet_id DROP NOT NULL,
    ADD COLUMN cause_fish_id bigint,
    ADD COLUMN laser_id bigint,
    DROP CONSTRAINT uq_banca_kill_bullet,
    ADD CONSTRAINT uq_banca_kill_catch UNIQUE (desk_id, fish_id, session_id, bullet_id),
    ADD CONSTRAINT ck_banca_kill_source CHECK ((bullet_id IS NULL) <> (laser_id IS NULL) AND (cause_fish_id IS NULL OR bullet_id IS NOT NULL)),
    ADD CONSTRAINT fk_banca_kill_cause FOREIGN KEY (desk_id, cause_fish_id, session_id, bullet_id)
        REFERENCES game.banca_kill (desk_id, fish_id, session_id, bullet_id),
    ADD CONSTRAINT fk_banca_kill_laser FOREIGN KEY (laser_id, bet) REFERENCES game.banca_laser (id, bet);

-- A bullet's own catch, once (V340's uq_banca_kill_bullet, for the bullet's own fish only).
CREATE UNIQUE INDEX uq_banca_kill_bullet ON game.banca_kill (session_id, bullet_id) WHERE cause_fish_id IS NULL AND bullet_id IS NOT NULL;
CREATE INDEX ix_banca_kill_laser ON game.banca_kill (laser_id) WHERE laser_id IS NOT NULL;

GRANT USAGE ON SEQUENCE game.banca_laser_id_seq TO platform_app;
GRANT SELECT ON game.banca_laser TO platform_app;
GRANT INSERT (id, player_id, granted_session_id, granted_seq, squid_fish_id, bet, budget, expires_at) ON game.banca_laser TO platform_app;
GRANT UPDATE (status, fired_session_id, fired_seq, spent, ended_at) ON game.banca_laser TO platform_app;
GRANT INSERT (cause_fish_id, laser_id) ON game.banca_kill TO platform_app;
