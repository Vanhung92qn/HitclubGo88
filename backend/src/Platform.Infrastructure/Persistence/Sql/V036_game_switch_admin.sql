-- Game open/close for the P8 admin panel (Phase 3). The admin host (backoffice_app, V030) opens and closes a game
-- through the SAME statement the worker's tooling uses (GameSwitchStore.ToggleAsync), and reads game.lease.epoch and
-- game.card_game to tell which games it may open: a game with no driver yet (lease epoch 0) or one hosted by its tables
-- (game.card_game) does nothing when "opened", so the admin API refuses it. changed_by is "admin:<username>", and every
-- open/close writes an audit.event row in the same transaction.
--
-- Grant-only, no schema change. Numbered V036 (V031-V033 jackpot branches, V034 player labels, V035 lobby). Live-safe.
GRANT USAGE ON SCHEMA game TO backoffice_app;
GRANT SELECT ON game.game_switch TO backoffice_app;
GRANT UPDATE (open, changed_at, changed_by, note) ON game.game_switch TO backoffice_app;
-- Read-only, for the openability signal only (which games the admin may open).
GRANT SELECT ON game.lease TO backoffice_app;
GRANT SELECT ON game.card_game TO backoffice_app;
