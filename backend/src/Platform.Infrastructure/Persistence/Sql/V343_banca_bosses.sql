-- Bắn Cá's rooms 3 and 4 (docs/THIET-KE-BAN-CA.md §10.1, approved by the owner on 2026-11-07; plan step H): the dragon's balls,
-- the golden frog's stages and coins, the two jackpots and their pops.
--
-- Money moves as before — in the batch's one transaction, between the session's escrow and the house — and now the room's
-- jackpot too: every bullet of room 3 or 4 puts 1% of its bet into its room's jackpot (JackpotReal, owner 400 000 000 000 + the
-- room), and a pop pays the whole jackpot into the winner's escrow and seeds it again from the house, in the same transaction.
--
--   * game.banca_jackpot: a room's seed and share (a test keeps them as Games.BanCa.BossJackpots says).
--   * game.banca_award: what a bullet on a boss won — a dragon ball (1–6 of a visit), a yin-yang coin, a frog's stage — one a
--     bullet (a bullet resolves once: outcome 4). A ball pays the room's return over its chance; a coin ×3–×5; a stage ×140
--     or ×220; the frog's first stage, the roar, pays through the fish it kills (game.banca_kill, via 3), so its row pays nothing.
--   * game.banca_pop: a jackpot popped by a bullet (outcome 5): the dragon's seventh ball of a visit (once a visit), the frog's
--     last stage or a critical shot. What it paid and the seed that refilled the jackpot.
--   * game.banca_frog: each room-4 desk's frog — its stage (0–3, 4 popped until it re-arms), moved only by a conditional
--     update in the batch that pays for it (rule 18): a stage another seat reached first pays nothing.
--   * game.banca_kill gets a "via": 0 a bullet's own catch, 1 taken along, 2 a laser's beam, 3 the frog's roar.
--
-- Live: new tables; on game.banca_bullet a CHECK widened; on game.banca_kill a column with a default and constraints (a short
-- scan of a table the closed game keeps small); grants.

CREATE TABLE game.banca_jackpot (
    room_kind     smallint PRIMARY KEY REFERENCES game.banca_room (room_kind),
    seed          bigint   NOT NULL,
    contribute_bp integer  NOT NULL,
    CONSTRAINT ck_banca_jackpot_room CHECK (room_kind IN (3, 4)),
    CONSTRAINT ck_banca_jackpot_seed CHECK (seed BETWEEN 1 AND 9007199254740991),
    CONSTRAINT ck_banca_jackpot_contribute CHECK (contribute_bp BETWEEN 0 AND 10000)
);

INSERT INTO game.banca_jackpot (room_kind, seed, contribute_bp) VALUES (3, 50000000, 100), (4, 50000000, 100);

-- A bullet resolves once: missed (1), caught (2), refunded (3), won an award of a boss (4), popped a jackpot (5).
ALTER TABLE game.banca_bullet
    DROP CONSTRAINT ck_banca_bullet_outcome,
    ADD CONSTRAINT ck_banca_bullet_outcome CHECK (outcome IN (1, 2, 3, 4, 5));

CREATE TABLE game.banca_award (
    session_id   bigint      NOT NULL,
    bullet_id    bigint      NOT NULL,
    desk_id      bigint      NOT NULL,
    seq          integer     NOT NULL,
    -- The boss the bullet hit: the dragon's or the frog's fish id.
    boss_fish_id bigint      NOT NULL,
    -- 1 a dragon ball · 2 a yin-yang coin · 3 a frog's stage.
    kind         smallint    NOT NULL,
    -- A ball's number in its visit (1–6); a stage reached (1–3); a coin's 1.
    ordinal      smallint    NOT NULL,
    bet          bigint      NOT NULL,
    -- A ball's chance and the room's return it was paid at (parts of ten thousand); null for the rest.
    chance_bp    integer,
    rtp_bp       integer,
    -- A coin's or a stage's multiplier of the bet; null for a ball.
    multiplier   integer,
    won          bigint      NOT NULL,
    won_at       timestamptz NOT NULL DEFAULT clock_timestamp(),
    PRIMARY KEY (session_id, bullet_id),
    CONSTRAINT fk_banca_award_bullet FOREIGN KEY (session_id, bullet_id, bet) REFERENCES game.banca_bullet (session_id, bullet_id, bet),
    CONSTRAINT fk_banca_award_desk FOREIGN KEY (session_id, desk_id) REFERENCES game.banca_session (id, desk_id),
    CONSTRAINT ck_banca_award_kind CHECK (
        (kind = 1 AND ordinal BETWEEN 1 AND 6 AND chance_bp BETWEEN 1 AND 10000 AND rtp_bp BETWEEN 0 AND 10000 AND multiplier IS NULL
                  AND won = (rtp_bp * bet) / chance_bp)
        OR (kind = 2 AND ordinal = 1 AND chance_bp IS NULL AND rtp_bp IS NULL AND multiplier BETWEEN 3 AND 5 AND won = bet * multiplier)
        OR (kind = 3 AND ordinal = 1 AND chance_bp IS NULL AND rtp_bp IS NULL AND multiplier = 60 AND won = 0)
        OR (kind = 3 AND ordinal = 2 AND chance_bp IS NULL AND rtp_bp IS NULL AND multiplier = 140 AND won = bet * multiplier)
        OR (kind = 3 AND ordinal = 3 AND chance_bp IS NULL AND rtp_bp IS NULL AND multiplier = 220 AND won = bet * multiplier)),
    CONSTRAINT ck_banca_award_money CHECK (bet BETWEEN 1 AND 900719925474 AND won BETWEEN 0 AND 9007199254740991 AND seq >= 1)
);

-- A seat's balls of one visit, each once: the seventh is the pop.
CREATE UNIQUE INDEX uq_banca_award_ball ON game.banca_award (desk_id, boss_fish_id, session_id, ordinal) WHERE kind = 1;
CREATE INDEX ix_banca_award_seq ON game.banca_award (session_id, seq);

CREATE TABLE game.banca_pop (
    id           bigint      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    room_kind    smallint    NOT NULL REFERENCES game.banca_jackpot (room_kind),
    desk_id      bigint      NOT NULL,
    session_id   bigint      NOT NULL,
    bullet_id    bigint      NOT NULL,
    bet          bigint      NOT NULL,
    seq          integer     NOT NULL,
    boss_fish_id bigint      NOT NULL,
    -- 1 the dragon's seventh ball · 2 the frog's last stage · 3 the frog's critical shot.
    cause        smallint    NOT NULL,
    -- What the jackpot held and paid, and the seed it was refilled with.
    amount       bigint      NOT NULL,
    reseed       bigint      NOT NULL,
    popped_at    timestamptz NOT NULL DEFAULT clock_timestamp(),
    CONSTRAINT uq_banca_pop_bullet UNIQUE (session_id, bullet_id),
    CONSTRAINT fk_banca_pop_bullet FOREIGN KEY (session_id, bullet_id, bet) REFERENCES game.banca_bullet (session_id, bullet_id, bet),
    CONSTRAINT fk_banca_pop_desk FOREIGN KEY (session_id, desk_id) REFERENCES game.banca_session (id, desk_id),
    CONSTRAINT ck_banca_pop_cause CHECK ((room_kind = 3 AND cause = 1) OR (room_kind = 4 AND cause IN (2, 3))),
    CONSTRAINT ck_banca_pop_money CHECK (amount BETWEEN 1 AND 9007199254740991 AND reseed BETWEEN 1 AND 9007199254740991 AND seq >= 1)
);

-- A dragon pops once a visit.
CREATE UNIQUE INDEX uq_banca_pop_dragon ON game.banca_pop (desk_id, boss_fish_id) WHERE cause = 1;
CREATE INDEX ix_banca_pop_room ON game.banca_pop (room_kind, id DESC);

CREATE TABLE game.banca_frog (
    desk_id    bigint      PRIMARY KEY REFERENCES game.banca_desk (id),
    -- 0 armored · 1 left armor gone · 2 right armor gone · 3 armor gone · 4 popped, until rearms_at.
    stage      smallint    NOT NULL DEFAULT 0,
    version    bigint      NOT NULL DEFAULT 0,
    rearms_at  timestamptz,
    CONSTRAINT ck_banca_frog_stage CHECK (stage BETWEEN 0 AND 4 AND (stage = 4) = (rearms_at IS NOT NULL) AND version >= 0)
);

-- The fish a frog's roar kills: via 3, of the bullet whose award is the roar. The other vias as V342 has them.
ALTER TABLE game.banca_kill
    ADD COLUMN via smallint NOT NULL DEFAULT 0;

UPDATE game.banca_kill SET via = CASE WHEN laser_id IS NOT NULL THEN 2 WHEN cause_fish_id IS NOT NULL THEN 1 ELSE 0 END;

ALTER TABLE game.banca_kill
    DROP CONSTRAINT ck_banca_kill_source,
    ADD CONSTRAINT ck_banca_kill_source CHECK (
        (via = 0 AND bullet_id IS NOT NULL AND cause_fish_id IS NULL AND laser_id IS NULL)
        OR (via = 1 AND bullet_id IS NOT NULL AND cause_fish_id IS NOT NULL AND laser_id IS NULL)
        OR (via = 2 AND bullet_id IS NULL AND cause_fish_id IS NULL AND laser_id IS NOT NULL)
        OR (via = 3 AND bullet_id IS NOT NULL AND cause_fish_id IS NULL AND laser_id IS NULL));

-- A roar's fish names the roar of its bullet: an award row a foreign key cannot reach (only the roar's kills have one), so an
-- AFTER trigger asserts it — no side effect (CLAUDE.md §3.3).
CREATE FUNCTION game.banca_kill_roar_guard() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
BEGIN
    IF NEW.via = 3 AND NOT EXISTS (SELECT 1 FROM game.banca_award AS a
                                    WHERE a.session_id = NEW.session_id AND a.bullet_id = NEW.bullet_id AND a.kind = 3 AND a.ordinal = 1
                                      AND a.bet = NEW.bet AND a.seq = NEW.seq) THEN
        RAISE EXCEPTION 'banca kill %/%: a roar''s fish needs the roar of its bullet', NEW.desk_id, NEW.fish_id
            USING ERRCODE = 'foreign_key_violation', CONSTRAINT = 'trg_banca_kill_roar';
    END IF;

    RETURN NEW;
END;
$$;

CREATE CONSTRAINT TRIGGER trg_banca_kill_roar
    AFTER INSERT ON game.banca_kill
    DEFERRABLE INITIALLY IMMEDIATE
    FOR EACH ROW WHEN (NEW.via = 3) EXECUTE FUNCTION game.banca_kill_roar_guard();

-- A bullet's own catch, once (V342's index, now by via).
DROP INDEX game.uq_banca_kill_bullet;
CREATE UNIQUE INDEX uq_banca_kill_bullet ON game.banca_kill (session_id, bullet_id) WHERE via = 0;

GRANT SELECT ON game.banca_jackpot, game.banca_award, game.banca_pop, game.banca_frog TO platform_app;
GRANT INSERT (session_id, bullet_id, desk_id, seq, boss_fish_id, kind, ordinal, bet, chance_bp, rtp_bp, multiplier, won) ON game.banca_award TO platform_app;
GRANT INSERT (room_kind, desk_id, session_id, bullet_id, bet, seq, boss_fish_id, cause, amount, reseed) ON game.banca_pop TO platform_app;
GRANT INSERT (desk_id, stage, version, rearms_at) ON game.banca_frog TO platform_app;
GRANT UPDATE (stage, version, rearms_at) ON game.banca_frog TO platform_app;
GRANT INSERT (via) ON game.banca_kill TO platform_app;
