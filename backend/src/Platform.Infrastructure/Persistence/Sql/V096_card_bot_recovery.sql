-- Card-game bots: the recovery (docs/THIET-KE-BOT-GAME-BAI.md §12, owner 2026-10-28). A bot whose business-day loss
-- crossed its game's cap (game.card_bot_settings, V094: loss_cap, recovery_mode, recovery_exit, recover_with_people_only)
-- is dealt better cards until its net for the day is back at the exit — by the game host's deal levers (V093), whose
-- journal now names a third lever:
--
--   lever 3   a bot's recovery: no set hand, and one of two goals —
--             'recover:light'   the bias: the recovering bot's cards the strongest of the table;
--             'recover:strong'  the strongest of many deals for it.
--
-- Money never moves here: the round dealt holds and settles as any round does. Live-safe (LiveMigration): the journal's
-- CHECKs replaced, each validated at once over its rows — a small table, written behind the deals by the game host
-- alone, which writes a line that gave way again. Numbered V096, after the bots' V094–V095.

ALTER TABLE game.card_deal_rigging
    DROP CONSTRAINT ck_cdr_lever,
    DROP CONSTRAINT ck_cdr_goal,
    ADD CONSTRAINT ck_cdr_lever   CHECK (lever IN (1, 2, 3) AND (lever = 2) = (set_hand_id IS NOT NULL)),
    ADD CONSTRAINT ck_cdr_goal    CHECK (goal ~ '^(bias|strongest|weakest|named:[a-z_]{2,32}|recover:(light|strong))$'),
    -- A recovery's goal is a recovery's, and only a recovery has one.
    ADD CONSTRAINT ck_cdr_recover CHECK ((lever = 3) = (goal ~ '^recover:'));
