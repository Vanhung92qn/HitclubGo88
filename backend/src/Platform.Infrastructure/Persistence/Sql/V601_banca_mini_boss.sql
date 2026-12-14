-- Hải Thần's (2400) mini boss and lucky fish (step B3b of the lane's plan, approved by the portal lead 15/12; docs/THIET-KE-BAN-CA.md
-- §2.8): Trấn Hải Thần (fish kind 33) marches in parade 0 with its four guards; every hit on it may drop a fin, break its next armour
-- piece or strike its gem, which catches it. V601's stamp (20261215092000) is the lane's block from the portal lead; it deploys after
-- V600 and V582 (20261215090000), and V602 (20261215093000) after it. On EVERY database, Sunwin's too (CLAUDE.md §9); 2400's switch
-- stays CLOSED.
--
-- What it brings:
--   * game.banca_miniboss: each 2400 desk's boss of a parade (desk, its fish id) — the pieces broken (0–4; 5 caught). A piece breaks
--     only by a conditional update from the stage it was decided at, in the batch's transaction (CLAUDE.md rule 18, as game.banca_frog):
--     another seat's hit that broke it first wins it, and the later one pays nothing. Only a 2400 desk's: (desk_id, game_id) → desk.
--     Its stage only goes up: an AFTER trigger asserts it (no side effect, CLAUDE.md §3.3).
--   * game.banca_award kind 4, a hit on the boss: ordinal its client's ItemID — 1 a fin (×2–×10, the boss unchanged), 5 the shield
--     ×120, 4 the trident ×90, 2 the bracer ×60, 3 the helmet ×30 —, won = bet × multiplier. The gem (6) is the boss's catch: its
--     game.banca_kill row (via 0, ×150), its guards still alive via 1. Each piece once a boss: V602's unique index.
--   * game.banca_kill.lucky: a lucky fish's times (1 none; 2–5), already in its multiplier — a bullet's catch (via 0) or a laser's
--     (via 2) only; a fish taken along, a roar's, a free bullet's, never.
--
-- Live-safe: a new table; a column with a constant default (kept in the catalog: no rewrite); the new and the widened CHECKs added
-- NOT VALID — they hold every row written from now on and read no row now; V602 validates them, without blocking a write. Each lock
-- (ACCESS EXCLUSIVE on game.banca_kill and game.banca_award, for a catalog change) is asked under the migrator's lock timeout
-- (LiveMigration): held by a host, the migration gives way (55P03) and is tried again whole. No row is read or changed.

CREATE TABLE game.banca_miniboss (
    desk_id      bigint   NOT NULL,
    game_id      smallint NOT NULL DEFAULT 2400,
    boss_fish_id bigint   NOT NULL,
    -- The pieces broken, in the order shield, trident, bracer, helmet (0–4); 5 the boss caught.
    stage        smallint NOT NULL DEFAULT 0,
    version      bigint   NOT NULL DEFAULT 0,
    PRIMARY KEY (desk_id, boss_fish_id),
    CONSTRAINT fk_banca_miniboss_desk FOREIGN KEY (desk_id, game_id) REFERENCES game.banca_desk (id, game_id),
    CONSTRAINT ck_banca_miniboss CHECK (game_id = 2400 AND boss_fish_id >= 1 AND stage BETWEEN 0 AND 5 AND version >= 0)
);

CREATE FUNCTION game.banca_miniboss_guard() RETURNS trigger
    LANGUAGE plpgsql AS $$
BEGIN
    IF NEW.desk_id <> OLD.desk_id OR NEW.game_id <> OLD.game_id OR NEW.boss_fish_id <> OLD.boss_fish_id
       OR NEW.stage <= OLD.stage OR NEW.version <= OLD.version THEN
        RAISE EXCEPTION 'banca mini boss % of desk %: its stage only goes up, with its version', OLD.boss_fish_id, OLD.desk_id
            USING ERRCODE = 'check_violation', CONSTRAINT = 'trg_banca_miniboss_guard';
    END IF;
    RETURN NULL;
END;
$$;

CREATE TRIGGER trg_banca_miniboss_guard
    AFTER UPDATE ON game.banca_miniboss
    FOR EACH ROW EXECUTE FUNCTION game.banca_miniboss_guard();

ALTER TABLE game.banca_award
    DROP CONSTRAINT ck_banca_award_kind,
    ADD CONSTRAINT ck_banca_award_kind CHECK (
        (kind = 1 AND ordinal BETWEEN 1 AND 6 AND chance_bp BETWEEN 1 AND 10000 AND rtp_bp BETWEEN 0 AND 10000 AND multiplier IS NULL
                  AND won = (rtp_bp * bet) / chance_bp)
        OR (kind = 2 AND ordinal = 1 AND chance_bp IS NULL AND rtp_bp IS NULL AND multiplier BETWEEN 3 AND 5 AND won = bet * multiplier)
        OR (kind = 3 AND ordinal = 1 AND chance_bp IS NULL AND rtp_bp IS NULL AND multiplier = 60 AND won = 0)
        OR (kind = 3 AND ordinal = 2 AND chance_bp IS NULL AND rtp_bp IS NULL AND multiplier = 140 AND won = bet * multiplier)
        OR (kind = 3 AND ordinal = 3 AND chance_bp IS NULL AND rtp_bp IS NULL AND multiplier = 220 AND won = bet * multiplier)
        OR (kind = 4 AND chance_bp IS NULL AND rtp_bp IS NULL AND won = bet * multiplier
                     AND ((ordinal = 1 AND multiplier BETWEEN 2 AND 10) OR (ordinal = 5 AND multiplier = 120) OR (ordinal = 4 AND multiplier = 90)
                          OR (ordinal = 2 AND multiplier = 60) OR (ordinal = 3 AND multiplier = 30)))) NOT VALID;

ALTER TABLE game.banca_kill
    ADD COLUMN lucky smallint NOT NULL DEFAULT 1,
    ADD CONSTRAINT ck_banca_kill_lucky CHECK (lucky BETWEEN 1 AND 5 AND multiplier % lucky = 0 AND (lucky = 1 OR via IN (0, 2))) NOT VALID;

GRANT SELECT, INSERT (desk_id, boss_fish_id) ON game.banca_miniboss TO platform_app;
GRANT UPDATE (stage, version) ON game.banca_miniboss TO platform_app;
GRANT INSERT (lucky) ON game.banca_kill TO platform_app;
