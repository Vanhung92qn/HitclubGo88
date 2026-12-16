-- Xì Dách AutoDrawTo21, canonical id 2422: the gen-B clients' Xì Dách (Hitclub, Go88; client gid 7994, bundle ktek_rng_7994), the
-- family's second version beside Hoàng Gia (422) (step X2 of docs/cong/THIET-KE-XI-DACH-DOI-B.md; lead's range V720-V729, EF
-- 2026122010xxxx). The same rules, money path and escrow kind (AccountKind.XiDachRoundEscrow = 66, LedgerReferenceKind.XiDachRound = 23)
-- as 422: no new account or reference kind.
--
-- What it brings:
--   * 2422's switch, CLOSED (an operator opens it: game-switch 2422 open), and its lease row.
--   * 2422's public tables (§8.5, the lead's 2026-12-16): three tiers of two tables, the tiers of 422 (stake 1,000 / 100,000 /
--     1,000,000; main at most 200 times the stake; side and cross 1,000 to a tenth of the main's most; entry twice the stake). FOUR
--     players' seats a table: the client's capacity (tbi[1]) counts the dealer, who sits in the last place, the player itself in the
--     first (ktTable.js:93-95, :209), and only places 2 to 5 can be cross-bet (g7994CurrentPlayer.js:168-174) — a capacity of 5 lets
--     every other player be. The first table runs with nobody, as 422's first. No solo table: the client has none (XiDachVariant.HasSolo).
--   * ix_xidach_bet_player_command: the store refuses a bet whose command id stands in another round of the player (§4 T1, §8.8;
--     XiDachRoundStore.PlaceBetsAsync), read under the table's lock.
--   * The end of V720's deploy window: its DEFAULT 422 on xidach_setting.game_id and its key on the player alone
--     (uq_xidach_setting_player) go; the store wrote around the key and no longer does. Deployed with V720 at once (the lead,
--     2026-12-16: the line's production is built anew, and no client of this line plays 422, so no host writes 422's setting): a host of
--     the code before V720 would fail its ON CONFLICT (player_id) with 42P10 — a refused setting, no money.
--   * backoffice_app reads (id, game_id) of game.xidach_table: the admin's cancel of a set result names its game
--     (XiDachResultAdmin.ClearAsync), now that two versions have tables.
--
-- Live-safe: new rows; the index is built under a SHARE lock on game.xidach_bet (writes of bets wait for it; the table holds the rounds
-- not yet compacted); the two drops take ACCESS EXCLUSIVE on game.xidach_setting for a moment. Each lock under the migrator's lock
-- timeout (LiveMigration): held by a host, it gives way (55P03) and is tried again whole.

INSERT INTO game.xidach_table (game_id, kind, stake, entry, main_most, side_least, side_most, capacity, always_on) VALUES
    (2422, 1, 1000, 2000, 200000, 1000, 20000, 4, true),
    (2422, 1, 1000, 2000, 200000, 1000, 20000, 4, false),
    (2422, 1, 100000, 200000, 20000000, 1000, 2000000, 4, false),
    (2422, 1, 100000, 200000, 20000000, 1000, 2000000, 4, false),
    (2422, 1, 1000000, 2000000, 200000000, 1000, 20000000, 4, false),
    (2422, 1, 1000000, 2000000, 200000000, 1000, 20000000, 4, false);

INSERT INTO game.lease (game_id) VALUES (2422);

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (2422, false, now(), 'migration V721', 'Xi Dach AutoDrawTo21 (gen-B 7994) is brought in closed: it opens with game-switch 2422 open');

CREATE INDEX ix_xidach_bet_player_command ON game.xidach_bet (player_id, command_id);

ALTER TABLE game.xidach_setting ALTER COLUMN game_id DROP DEFAULT;
ALTER TABLE game.xidach_setting DROP CONSTRAINT uq_xidach_setting_player;

GRANT SELECT (id, game_id) ON game.xidach_table TO backoffice_app;
