-- Kho Bau Aztec / Treasures of Aztec (635), the first C6 game of the Hitclub + Go88 line and the twelfth version of the
-- cc30 slot family (docs/cong/go88/THIET-KE-SLOT-AZTEC.md, docs/cong/go88/HOP-DONG-AZTEC.md). V1105: chat 53's own number;
-- EF 20261229151000.
--
-- The family's tables carry it as they are (V280, V281, V282, V283, V961, V962, V963, V1000, V1071, V1080): a session is a
-- paid spin with its whole cascade and the free round it may open, a step is a row, the compaction takes a session over 30
-- days and keeps its pops. Nothing new is created here; no row of 635 can exist before this, because its switch does not
-- exist yet.
--
-- 🔴 What is new is only the TRANSPORT, and the transport writes nothing of its own: the client of 635 is not a cc30 client
-- at all but a plain REST one (GET /c6/slots/game-info, POST /c6/slots/spin, GET /c6/slots/tickets) with a Centrifuge
-- WebSocket beside it for the wallet. Every coin it moves still goes through Cc30SlotSessionStore and the family's own
-- tables, under account kind 67 and reference kind 25 like every other version, which is why there is no table here.
--
-- It has NO JACKPOT, as Khung Long 633 has none (V1070): the captured lobby of both portals gives the tile gp-slot-aztec an
-- empty jackPotType with no mucCuocJackpots, and the client carries no jackpot class. So it writes no row to
-- game.cc30_slot_pool - a row here by mistake would be a pool nothing ever pays out of - and it DOES write one to
-- game.cc30_slot_version (V1071), which is how the admin panel's Slot section finds a version that keeps no pool.
--
-- New here:
--   * its switch, CLOSED: an operator opens it (game-switch 635 open). 🔴 It stays closed until a client build carries
--     patch AZ1, because until then the client still asks the vendor's own address and the page's CSP refuses it;
--   * no lease: nothing drives a session, each player's own spin does, so game.session_game carries it for the deploy's
--     probe and the admin (GameStatusCoverageTests).
--
-- Live: rows of three reference tables, no lock a running session holds past its transaction.

-- ---------------------------------------------------------------------------------------------------
-- Its switch, CLOSED, the game served by each player's own session, and its line in the family's list.
-- ---------------------------------------------------------------------------------------------------

INSERT INTO game.game_switch (game_id, open, changed_at, changed_by, note)
VALUES (635, false, now(), 'migration V1105', 'Kho Bau Aztec is brought in closed: it opens with game-switch 635 open, once a client build carries patch AZ1');

INSERT INTO game.session_game (game_id) VALUES (635);

INSERT INTO game.cc30_slot_version (game_id) VALUES (635);
