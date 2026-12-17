-- The house's leg of a card round (docs/cong/go88/HOP-DONG-CAO-RUA.md §18, approved by the lead 2026-12-17): a round of the
-- hold-per-round model may be paid by the house IN ITS OWN SETTLEMENT — Cào Rùa's bonus of J♥ Q♥ K♥, three stakes. The house
-- pays from its capital (ledger account kind 31, V002: a singleton allowed below zero), in the settlement's one ledger
-- transaction (kind 21, reference kind 3): no account kind, no reference kind, no transaction kind is added. Its bounds:
--   * a game names how many stakes of its tables the house may pay a round: house_bonus_stakes, 0 for every game but those
--     that pay one (Cào Rùa's own migration writes 3);
--     a game's bound only ever goes UP (the lead's review of H1, 2026-12-17): a game that should pay no bonus changes its C#
--     rules (TableRules.HouseBonusStakes = 0), never this column — lowered, the rounds it paid before sit above the new bound:
--     the reconciliation reports them and any later UPDATE of such a row meets GAM20. No trigger on card_game holds this: a
--     rule for whoever writes a migration;
--   * a round records what the house paid it: house_paid, 0 but on a SETTLED round of the hold model
--     (ck_card_round_house_paid), and never above its stake times its game's house_bonus_stakes (GAM20, below).
-- Σ of a settled round's nets + its rake = its house_paid: the store's brake, the frame and the reconciliation hold it; the
-- ledger's own zero-sum (deferred to COMMIT) holds the postings.
--
-- Live: a column with a constant default (no rewrite) on each table; the round's check added NOT VALID — enforced from now on,
-- the rows already there validated by V762 in a transaction of its own (the pattern of V050 / V059). No backfill, no UPDATE:
-- every row there takes 0 from the default.

ALTER TABLE game.card_game
    ADD COLUMN house_bonus_stakes smallint NOT NULL DEFAULT 0
        CONSTRAINT ck_card_game_house_bonus_stakes CHECK (house_bonus_stakes BETWEEN 0 AND 100);

ALTER TABLE game.card_round
    ADD COLUMN house_paid bigint NOT NULL DEFAULT 0;
ALTER TABLE game.card_round
    ADD CONSTRAINT ck_card_round_house_paid
        CHECK (house_paid >= 0 AND (house_paid = 0 OR (status = 2 AND money_model = 1))) NOT VALID;

-- What the house paid a round is within what its game lets it pay: its stake times its game's house_bonus_stakes. On an
-- INSERT as on an UPDATE (the lead, condition 1): no path inserts a round already settled today, and a check that relied on
-- that would open the day one does. Assert-only (CLAUDE.md §8); AFTER, so that it sees the row as written.
CREATE FUNCTION game.card_round_assert_house_paid() RETURNS trigger
    LANGUAGE plpgsql
    SET search_path = pg_catalog, pg_temp
AS $$
DECLARE
    most numeric;
BEGIN
    SELECT NEW.stake::numeric * g.house_bonus_stakes INTO most FROM game.card_game AS g WHERE g.game_id = NEW.game_id;
    IF most IS NULL OR NEW.house_paid > most THEN
        RAISE EXCEPTION 'card round % of game % is paid % by the house, above % (its stake times its game''s house_bonus_stakes)',
            NEW.id, NEW.game_id, NEW.house_paid, coalesce(most, 0)
            USING ERRCODE = 'GAM20';
    END IF;

    RETURN NULL;
END
$$;

CREATE TRIGGER trg_card_round_assert_house_paid
    AFTER INSERT OR UPDATE ON game.card_round
    FOR EACH ROW WHEN (NEW.house_paid <> 0) EXECUTE FUNCTION game.card_round_assert_house_paid();

-- The settlement writes it (V013 grants by column); the admin reads it (V210).
GRANT UPDATE (house_paid) ON game.card_round TO platform_app;
GRANT SELECT (house_paid) ON game.card_round TO backoffice_app;
