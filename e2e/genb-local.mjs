#!/usr/bin/env node
// Runs e2e/genb-flow.mjs on this machine for ONE gen B portal (Pha 2.1 + 2.2, docs/cong/go88/HOP-DONG-DANG-NHAP.md; nothing leaves the
// machine): a database of its own on the test cluster, migrated — and stamped with the portal (V570) — by the real migrator, the real API,
// game host and worker run as that portal, and in front of them what the portal's door does on the VPS (deploy/portal/Caddyfile, :8080):
// its headers and CSP, its public health, the gen B client's REST to the api, its two sockets to the game host, every other path a file of
// the portal's client release. The routes, the headers and the CSP are READ from the Caddyfile, not copied here: the door changes, the run
// follows. The release is the client lane's build, served file for file as tools/client_release.py --portal publishes it (nothing added).
// The flow runs twice: sign-up closed (production's switch, deploy/compose.yml), then the api restarted with it open. Once both are over,
// the worker's own reconciliation of the books must find them clean. Nothing here is the VPS's.
//
// Environment:
//   E2E_PORTAL          go88 | hitclub — the portal the hosts serve (Platform:Portal) and the client's profile path (/8go88, /ahit)
//   E2E_CLIENT_ROOT     the portal client's web build (required; read only). 🔴 The builds the portals SERVE, released 27/12, are
//                       C:/Hitclubgo88/Client/_build/hitclub-2712z/web-mobile (commit e8e90d79e) and .../go88-2712z/web-mobile (dfe04d110):
//                       the last "ĐÃ PHÁT HÀNH" entry of each portal's VA-CLIENT.md names it. The *-2612 and *-1712 builds, H:/clients/_build
//                       and Client/<portal>/build are older, so a run on them measures client defects that are already patched (the lane of
//                       Hắc Hồng, 27/12). Every artifact of a run carries the build's commit: read it before taking a client defect for a
//                       live one.
//   E2E_ADMIN_PG        libpq URL of the cluster's admin role (the test cluster's: it creates and drops one database)
//   E2E_APP_PASSWORD    the runtime role's password on that cluster (the migrator sets it)
//   E2E_BACKOFFICE_PASSWORD  likewise the admin role's (the migrator sets it; the admin host runs on it in the phases txmd5-admin and fish4)
//   E2E_ARTIFACTS_DIR   the hosts' logs and the flow's artifacts (required: keep them out of the repo)
//   E2E_PSQL            psql (default C:/pg-test/pgsql/bin/psql.exe)
//   E2E_OPENSSL         openssl (default on the PATH): the site's throwaway certificate (the door's site is https behind Sunwin's Caddy)
//   E2E_PHASES          what to run, comma separated (default closed,open): closed and open are genb-flow.mjs (a browser) with sign-up closed,
//                       then open; wire is genb-wire.mjs (no browser: the client's requests, in its order, with the site's Origin);
//                       txmd5-wire is genb-txmd5-wire.mjs (Tài Xỉu MD5's round without a browser), txmd5-flow genb-txmd5-flow.mjs (the
//                       same through the client's MD5 window, landscape then portrait); txmd5-admin txmd5-admin.mjs (Tài Xỉu MD5's admin page,
//                       driven in a browser: the admin host runs too, as the portal, behind an https origin of its own, its SPA from
//                       backend/src/Platform.Admin/web/dist — npm run build there first); with any of them the hosts run MD5's rounds of 20 s of bets;
//                       bigslot-flow is genb-bigslot-flow.mjs (Thần Tài 204 → 2204 through the client's own scene: a spin, X2, a pop, both
//                       histories; E2E_BIGSLOT_STEPS=3 stops after the spin), 2204's switch opened on this run's own database by the worker;
//                       tayduky-flow is genb-tayduky-flow.mjs (Tây Du Ký 218 → 606 through the client's own scene: its room chooser, a
//                       winning spin, a losing one, the gift round of three baskets, out through "back" and in again, the bet history),
//                       606's switch opened on this run's own database by the worker; minislot-admin is minislot-admin.mjs (Tây Du Ký's
//                       levers on the admin's Mini Slot page, driven in a browser as txmd5-admin is: its jackpots and symbols, a grid and a
//                       pop ordered, the bots and the virtual jackpot history switched, auto thua saved), 606's switch opened the same way;
//                       minislot-admin-meo is that same script with E2E_MINISLOT_GAME=605, driving Mèo Tài Lộc's levers instead;
//                       meotailoc-flow is genb-meotailoc-flow.mjs (Mèo Tài Lộc 224 → 605 through the client's own scene: a winning round,
//                       a losing one, out to the lobby and in again), 605's switch opened on this run's own database by the worker;
//                       witcher-flow is genb-witcher-flow.mjs (The Witcher 620 — the first Ktek slot, the cc30 slot family's variant A —
//                       through the client's own scene g9985: the lobby's keyed jackpot of the tile kts_9985, the join on the cc30 socket,
//                       a spin that pays nothing and two the server draws, the free game of eight the client plays by itself, a jackpot
//                       popped, both history popups and their detail, out to the lobby), 620's switch opened on this run's own database
//                       by the script;
//                       ankhe-flow is genb-ankhe-flow.mjs (Ăn Khế Trả Vàng 624 — the second Ktek slot, variant A — through the client's own
//                       scene g9998: the lobby's three keyed jackpots of the tile kts_9998, the join carrying all twenty pools keyed by
//                       the spin's coin, a spin that pays nothing and two the server draws, the free game with the red bird pressed, the
//                       mini game opened coin by coin until the GRAND pops, with the board half open come back in, both history popups,
//                       out to the lobby), 624's switch opened on this run's own database by the script;
//                       ngulong-flow is genb-ngulong-flow.mjs (Ngũ Long 627 — the second Ktek slot, and the first of the family with more
//                       than one pool — through the client's own scene g9987: the lobby's THREE keyed jackpots of the tile kts_9987, the
//                       join on the cc30 socket, a spin that pays nothing and two the server draws, the free game whose dragon the player
//                       picks, a GRAND popped, both history popups, out to the lobby), 627's switch opened on this run's own database by
//                       the script;
//                       sontinhthuytinh-flow is genb-sontinhthuytinh-flow.mjs (Sơn Tinh Thuỷ Tinh 625 — the family's second version, the
//                       first that pays by fixed lines and keeps a pool at every bet level — through the client's own scene g9999: the
//                       lobby's keyed jackpots of the tile kts_9999, the join, a spin that pays nothing and two the server draws, the free
//                       game of five, the mini game of fifteen chests LEFT mid-way and resumed, a jackpot popped, both history popups, out
//                       to the lobby), 625's switch opened on this run's own database by the script;
//                       pitchrhythm-flow is genb-pitchrhythm-flow.mjs (Nhịp Điệu Sân Cỏ 631 — the family's first variant C, the short
//                       parameter names and the flat step — through the client's own scene g9710: the lobby's five keyed jackpots of the
//                       tile kts_9710, the join on the cc30 socket, a spin that pays nothing and two the server draws, a free round left
//                       in the middle of and resumed from the tile again, a jackpot popped inside its round, both history popups, out to
//                       the lobby), 631's switch opened on this run's own database by the script;
//                       khunglong-flow is genb-khunglong-flow.mjs (Khủng Long 633 — the family's first version with NO JACKPOT at all
//                       and the first with a BUY button on a variant C scene — through the client's own scene g9809: no line for
//                       kts_9809 on the lobby's jackpot board, the join with its two extra levels, a spin that pays nothing and two the
//                       server draws with their cascades, a free round left in the middle of and resumed from the tile again, the buy
//                       button pressed for real, the bet history, out to the lobby), 633's switch opened on this run's own database by
//                       the script — and 631's with it, so the lobby has a jackpot board for 633 to be absent from;
//                       tulinh-flow is genb-tulinh-flow.mjs (Kho Báu Tứ Linh 628 — the family's first game whose extra bet BUYS the
//                       beasts in gold, and the first with two free games to choose between — through the client's own scene g9991: the
//                       lobby's five keyed jackpots of the tile kts_9991, the join on the cc30 socket, a spin that pays nothing and two
//                       the server draws, six Scatters that open the choice, TOP UP taken and played out, a FREE GAME left in the middle
//                       of and resumed, the golden bowl opened on a GRAND, both history popups, out to the lobby), 628's switch opened on
//                       this run's own database by the script;
//                       thongo-flow is genb-thongo-flow.mjs (Thỏ Ngố 632 — the family's second variant C, and the first whose jackpot
//                       can pop more than once inside one round — through the client's own scene g9697: the lobby's four keyed
//                       jackpots of the tile kts_9697, the join on the cc30 socket, a spin that pays nothing and two the server draws,
//                       a free round the page is STOPPED inside and then loaded again to resume from the tile, every pop of an ordered
//                       jackpot against the books, both history popups, out through the back button), 632's switch opened on this run's
//                       own database by the script;
//                       cleopatra-flow is genb-cleopatra-flow.mjs (Bí Mật Cleopatra 630 — the third of variant A, and the family's
//                       FIRST game with a gamble — through the client's own scene g9988: the lobby's five keyed jackpots of the tile
//                       kts_9988, one a bet level, the join on the cc30 socket, a spin that pays nothing and two the server draws, the
//                       ten free spins the Scatters open LEFT in the middle of and resumed, the hold-and-respin board whose every turn
//                       goes out as a mini game request and never a respin, the GRAND popped by the wild on all five reels of a free
//                       spin, a win gambled round by round and then taken, both history popups, out to the lobby), 630's switch opened
//                       on this run's own database by the script;
//                       cc30slot-admin-cleopatra is cc30slot-admin.mjs with E2E_CC30_GAME=630, driving Bí Mật Cleopatra's five pools;
//                       guardianlions-flow is genb-guardianlions-flow.mjs (Su Tu Ho Ve 634 — the family's third variant C, its
//                       widest bet ladder (THIRTEEN levels, "1".."9" then "a".."d"), its first board of six reels by eight, and
//                       the second version whose extra bet BUYS the free round — through the client's own scene g9775: the lobby's
//                       four keyed jackpots of the tile kts_9775, the join on the cc30 socket with the ladder and the two extra
//                       levels, every part of the game walked up its chain of parents to prove a player SEES it, a spin that pays
//                       nothing and two the server draws, a free round the page is STOPPED inside step by step and then loaded again
//                       to resume from the tile, the Buy Feature button pressed and its purchase played out, the GRAND poured out by
//                       a lion that collected twenty Scatters, both history popups, out through the back button), 634's switch opened
//                       on this run's own database by the script;
//                       ngokhong-flow is genb-ngokhong-flow.mjs (Hắc Thoại Ngộ Không 621 — the third Ktek slot, and the FIRST of the
//                       family's variant B: the short request names (jg, ng, fg, rg) and a step that rides flat in the body
//                       (KHAO-SAT-KTEK.md §3.3) — through the client's own scene g9831: the lobby's ELEVEN keyed jackpots of the tile
//                       kts_9831, one a bet level, the join on the cc30 socket, a spin that pays nothing and two the server draws, the
//                       free game whose spins and respins the client plays by itself, the GRAND popped by the sixth Yêu Vương, both
//                       history popups, out to the lobby), 621's switch opened on this run's own database by the script;
//                       cunghyphattai-flow is genb-cunghyphattai-flow.mjs (Cung Hỷ Phát Tài 629 — the family's widest jackpot ladder, four
//                       tiers at every one of six bet levels, and the first whose pop is three steps deep — through the client's own scene g9968:
//                       the lobby's four keyed jackpots of the tile kts_9968, the join on the cc30 socket, a spin that pays nothing and two the
//                       server draws, the bonus bar's credits collected by the Gong, a free round LEFT mid-way and resumed, a GRAND popped by the
//                       wheel that round leaves owed — the page frozen and reloaded there too — both history popups, out to the lobby), 629's
//                       switch opened on this run's own database by the script;
//                       linhchau-flow is genb-linhchau-flow.mjs (Linh Châu Ất Tỵ 623 — variant B as well, but with jg, ng and fg
//                       alone: no respin, no mini game, no free-game option — through the client's own scene g9848: the lobby's FOUR
//                       keyed jackpots of the tile kts_9848 (levels 7 to 10) against the TEN the join carries, a spin that pays
//                       nothing and two the server draws, the eight-spin free round the client plays by itself, that round left
//                       mid-way and resumed after a reload, a GRAND popped INSIDE a round that then plays on, both history popups,
//                       out to the lobby and in again), 623's switch opened on this run's own database by the script;
//                       sacxuanchotet-flow is genb-sacxuanchotet-flow.mjs (Sắc Xuân Chợ Tết 622 — the family's first DIAMOND, six
//                       reels of [2,3,4,4,3,2] paid all ways from BOTH ends and multiplied by two mascots, a cat on the left that eats
//                       the red envelopes and a tiger on the right that eats the gold pouches — through the client's own scene g9906:
//                       the lobby's SEVEN keyed jackpots of the tile kts_9906, one a bet level, the join on the cc30 socket under the
//                       short names, a spin that pays nothing and two the server draws, the free game whose spins and falls the client
//                       plays by itself, a free game left in the middle of and resumed, the GRAND popped by three JP on a free spin,
//                       both history popups, out to the lobby and in again), 622's switch opened on this run's own database by the
//                       script;
//                       reenter-flow is genb-reenter-flow.mjs (every Ktek game with a scene of its own, on a login of its own: in from
//                       its tile, out through its back button, in again with every picture alive, out again; E2E_REENTER names some of
//                       them), each switch opened on this run's own database by the script;
//                       look-flow is genb-look-flow.mjs (the games with no browser play test of their own, or those E2E_LOOK names, each
//                       opened from its tile on a login of its own and stood at for E2E_LOOK_SECONDS: no socket lost, no error, nothing
//                       refused, its pictures kept to be read), each switch opened on this run's own database by the script, Keno's guests
//                       on and 800 names made for them;
//                       livecasino-flow is genb-livecasino-flow.mjs (the lobby's "Livestream" tile: its ten rooms, its tabs, and a room of
//                       each kind opened);
//                       slot-soak is genb-slot-soak.mjs (every cc30 slot, or those E2E_SOAK names, played for a long time on a login of
//                       its own with the engine's clock run E2E_SOAK_SPEED times as fast (8): E2E_SOAK_SPINS paid spins (120), most the
//                       server draws and the rest ordered into free rounds, jackpots and mini games or bought; what the books and the spin
//                       button leave unmoved for E2E_SOAK_STALL seconds (45) is a stall, shot, and the page loaded again to see the round
//                       go on; E2E_SOAK_RELOAD=n loads the page again in the middle of every n-th round (0, none); E2E_SOAK_CAP_MIN caps a
//                       game's minutes (20)), each switch opened on this run's own database by the script;
//                       cc30slot-admin is cc30slot-admin.mjs (the cc30 slot family's admin page, driven in a browser as plinko-admin is,
//                       for the version E2E_CC30_GAME names — 620 by default: every pool of it at its seed, the orders the version
//                       takes, one laid for the runner's player and cancelled again, no auto-lose control on the page, auto thua saved
//                       from its own page and read back here), that game's switch opened on this run's own database by the worker;
//                       cc30slot-admin-ankhe is that same script with E2E_CC30_GAME=624, driving Ăn Khế Trả Vàng's twenty pools instead;
//                       sicbosuper-admin is sicbosuper-admin.mjs (Sicbo Super 3407's own chỉnh cầu page, driven in a browser: the
//                       family's 52 gates drawn, every die and result word of them cut from the bundle ktek_rng_3932 and none of the
//                       family's, no bonus picker at all since this version banks none, no auto-lose control on the page, "Auto thua"
//                       listing it, and four pictures at 390×844 and 1440×900 in light and dark for the owner), 3407's switch opened
//                       on this run's own database by the worker;
//                       numbergame-flow is genb-numbergame-flow.mjs (Number Game 129874 → 609 through the client's own scene — the six
//                       tables of its chooser, a round whose three balls an operator ordered, a winning bet and a losing one, both
//                       histories, its chat, and Lô Đề Siêu Tốc 2303's chat beside it, which shares the very same plugin): 609's switch
//                       and 2303's opened on this run's own database by the worker, its master and a crowd of 800 names on (the room's
//                       guests: their tickets on the page's own board and their lines in its chat);
//                       cardswire is genb-cards-wire.mjs (no browser: two players at a table of Sâm 2002, card-table step B2), cards is
//                       genb-flow.mjs's round of Sâm through the page's buttons against a second seat on node's socket — with either the
//                       game host holds the card tables of slot 1, made to serve by the worker's tables-switch, and 2002's switch is opened
//                       on this run's own database by the worker's game-switch (the portal's stays as the owner sets it);
//                       cardsplaces is genb-cards-places.mjs (no browser: four players at a table of Tiến Lên Miền Nam 3001, places and
//                       knock-outs counted over up to 20 rounds); cards4 is genb-flow.mjs's table of four of Miền Nam: the page makes it
//                       through its "create a table" popup and plays against three seats on node's sockets, one of them knocked out
//                       (tienLenFourPhase). Once the phases are over the game's switch is closed again, as it came in, and read back
//                       fish is genb-flow.mjs's Bắn Cá (2400, the bundle ktek_fish_1999; Bắn Cá step B5.2, docs/cong/go88/HOP-DONG-BAN-CA.md)
//                       through the site as production fronts it — Sunwin's Caddy then the portal's door, both real, in Docker
//                       (genb-caddy-front.mjs) — with the release's /app-config.json given IPMaster1 "/ws/banca" there when it has none;
//                       2400's switch is opened on this run's own database by the worker's game-switch, and closed again once the phases
//                       are over; fish4 is genb-flow.mjs's room 4 of Bắn Cá 2400, "Đón Lộc Thần Tiền" (Bắn Cá step P4e): the same site and
//                       switch, the lobby's two gods' jackpots, the golden god shot until it drops its items, then an admin's order to pop
//                       its jackpot placed from the admin page (the admin host runs too, as for txmd5-admin: npm run build its SPA first);
//                       xocdia-wire is genb-xocdia-wire.mjs (no browser: Xóc Đĩa 2009, the client's gid 9, at a house room —
//                       docs/cong/go88/HOP-DONG-XOC-DIA.md, step XC3): the game host holds the card tables' slot as for cardswire (the
//                       gen B lobby is theirs), 2009's switch is opened on this run's own database alone and closed again once the
//                       phases are over, and the run's own admin host sets the room's next result by its API (no SPA); xocdia-measure
//                       is genb-xocdia-measure.mjs (a browser: the wait from Xóc Đĩa's tile to its list and room, the frames drawn, the
//                       long tasks, the resources and the socket's frames by cmd, Bầu Cua 2012 beside it — its switch opened and closed
//                       again by the script), on the same site and switch. A run's phases are card games' or Xóc Đĩa's, never both;
//                       batmon-wire is genb-batmon-wire.mjs (no browser: a round of Bát Môn 601, the client's vgmn_99 —
//                       docs/cong/go88/HOP-DONG-BAT-MON.md, step B8): the hosts run with its jackpot on (Jackpot:Games:601:Enabled), the
//                       script opens 601's switch on this run's own database by the worker's game-switch and closes it again, and the
//                       run's own admin host sets the round's result by its API (no SPA);
//                       batmon-flow is genb-batmon-flow.mjs (a browser: Bát Môn through the client's own scene — the lobby tile's jackpot
//                       label, the guests' stakes, count and chat, its seven popups): the jackpot on as for batmon-wire, the guests and
//                       their chat too, 800 names made by the worker's create-crowd before the hosts start;
//                       plinko-flow is genb-plinko-flow.mjs (a browser: Plinko 608 through the client's own scene — its tile vgs_270, a
//                       "Thử Vận May" made certain by filling its meter in the database, the mini game that opens, and two spins whose
//                       balls an operator ordered: one plain, one that fills the Spin Bonus bar and spins the lucky wheel), 608's switch
//                       opened on this run's own database by the worker's game-switch and closed again when it is over;
//                       tamhoa-wire is genb-tamhoa-wire.mjs (no browser: a round of Tam Hoa 602, the client's vgmn_89 —
//                       docs/cong/go88/HOP-DONG-TAM-HOA.md, step TH8): the same as batmon-wire for 602 (Jackpot:Games:602:Enabled, its
//                       switch opened and closed again by the script, the round's result set by the run's own admin host);
//                       longtu-wire is genb-longtu-wire.mjs (no browser: a round of Long Tu 612, the client's vgmn_203 —
//                       docs/cong/go88/HOP-DONG-LONG-TU.md, step L5): the script opens 612's switch on this run's own database by the
//                       worker's game-switch and closes it again; no jackpot and no admin (the game shows the cards it drew);
//                       longtu-flow is genb-longtu-flow.mjs (a browser: the same game through the client's own scene, T595/LongTuController
//                       — the ticket's step 4 and the lead's word of 2026-12-27): the script opens 612's switch, walks in from the lobby
//                       tile vgmn_203, bets on the cell the turn opened, watches the last cards turned over and the result, reads the
//                       ledger at every step, then leaves for the lobby and walks in again;
//                       hachong-wire is genb-hachong-wire.mjs (no browser: a round of Hắc Hồng 610, the client's vgmn_88 —
//                       docs/cong/go88/HOP-DONG-HAC-HONG.md, step HH8): as tamhoa-wire for 610 (Jackpot:Games:610:Enabled, its switch
//                       opened and closed again by the script) but WITHOUT the admin — the game's admin page is its own package, so the
//                       round shows the cards it drew and the script checks the commitment the open published;
//                       hachong-flow is genb-hachong-flow.mjs (a browser: Hắc Hồng 610 through the client's own scene — the lobby tile's
//                       jackpot label, the virtual table's guests counted and betting on the felt, their chat, the money they did NOT move,
//                       a pop on the hearts entry asked by the worker, then the six popups), with its virtual table and chat on;
//                       daovang-flow is genb-daovang-flow.mjs (a browser: Đào Vàng 607 through the client's own scene, the body of which
//                       is T091/MineSweeperController — docs/cong/go88/HOP-DONG-DAO-VANG.md, the ticket's step 4): the script opens 607's
//                       switch on this run's own database and plays a session to a win, one to a bomb, drops the socket mid-session and
//                       walks out to the lobby and in again, reading the ledger and game.daovang_session at every step;
//                       russianroulette-wire is genb-russianroulette-wire.mjs (no browser: a round of Co Quay Nga 611, the client's
//                       vgmn_98 - docs/cong/go88/HOP-DONG-CO-QUAY-NGA.md, step RR9): as hachong-wire for 611 (Jackpot:Games:611:Enabled,
//                       its switch opened and closed again by the script, no admin - the game's admin page is its own package, so the
//                       round shows the result it drew and the script checks the commitment the open published);
//                       russianroulette-flow is genb-russianroulette-flow.mjs (a browser: Co Quay Nga 611 through the client's own
//                       scene - the lobby tile vgmn_98, a colour gate and a chamber gate tapped by the table's own hit test, the
//                       shooting show watched whole, the balance against the ledger, out to the lobby and in again, the bet history in
//                       the game), the same switch and jackpot as russianroulette-wire;
//                       cardsbots is genb-cards-bots.mjs (no browser: one player at a table of its own, bots beside it — the card bots'
//                       generation-B package, step B5; Tiến Lên's bots, step T7): E2E_CARD_GID 15, 5, 1 or 11, alone in its run; the
//                       worker's create-bots makes E2E_CARD_BOTS bots (default 20, 120 for look-flow; 60 for 1 and 11, whose pools take some twenty)
//                       before the hosts start, the game's row of game.card_bot_settings is the one the migrator left (V764, V765:
//                       on), its switch opened as for cardswire, and the run's own admin host serves the card bots page
//                       baucuabonus-flow is genb-baucuabonus-flow.mjs (a browser: Bầu Cua Bonus 3012 through the client's own scene —
//                       the lobby tile vgmn_97, the guests at the table, a round bet gate by gate, the two cells lit at the close, the
//                       bowl, a win through a cell and a loss, the chat, the menu's popups, and the table whole on coming back):
//                       its switch opened by the script and closed again, its master on, and E2E_CROWD_NAMES names (default 800) made by
//                       the worker's create-crowd before the hosts start, the table 3012's own (V955: 14 seats, 120 guests at the peak);
//                       baucuamini-flow is genb-baucuamini-flow.mjs (a browser: Bầu Cua Mini 4012 — the first Ktek TABLE game — through
//                       the client's own components, the lobby tile ktmn_5998 opening it as a MINI game over the lobby, not a scene: the
//                       cc30 join and the server's chip ladder, a round an operator set to three Bầu won and one set to three Nai lost,
//                       each round's lucky number, out of the mini game and back in mid-round, and the books against the ledger); 4012's
//                       switch is opened on this run's database by the script itself, and its jar switched on as the portals write it
//                       sicbodragon-flow is genb-sicbodragon-flow.mjs (a browser: Sicbo Dragon 2407 — the first CROWDED Ktek table game —
//                       through the client's own components, the lobby tile ktrng_3998 opening the SCENE R3998 at its table, on screen: the
//                       long-key cc30 join, a round an operator set to 6-5-4 won on Tai and one set to 1-2-3 lost, the commitment opened,
//                       the guests' chat, the four popups, out by the table's own menu to the lobby and back in mid-round, and the books
//                       against the ledger); 2407's switch is opened on this run's database by the script itself, and its guests come from
//                       the configuration below, as Bau Cua Bonus's do
//                       baccarat-flow is genb-baccarat-flow.mjs (a browser: Baccarat 2420 — the second CROWDED Ktek table game, and the
//                       first whose rounds deal cards — through the client's own components, the lobby tile ktrng_3997 opening the SCENE
//                       R3997 at its table, on screen: the long-key cc30 join, the five gates with the rates the frame sent, a round an
//                       operator set to a Banker win and one to a Player win, the coup against the books, the guests' chat, the four
//                       popups, out by the table's own menu to the lobby and back in mid-round, and the books against the ledger);
//                       2420's switch is opened on this run's database by the script itself, and its guests come from the configuration
//                       below, as Sicbo Dragon's do
//                       sicbosuper-flow is genb-sicbosuper-flow.mjs (a browser: Sicbo Super 3407 — the family's second crowded Ktek table,
//                       and the first that speaks the SHORT key dialect, so every frame is its own event — through the client's own
//                       components, the lobby tile ktrng_3932 opening the SCENE R3932 at its table, on screen: the join under the table's
//                       id with the seven-field pi, a round an operator set to 6-5-4 won on Tai and one set to 1-2-3 lost with the stake
//                       laid by a TAP where the client's own polygon says the gate is, the commitment spliced at 0, Tu Phu Quy's raised
//                       gates against the books, the guests' chat, the four popups, out by the table's own menu to the lobby and back in
//                       mid-round, and the books against the ledger); 3407's switch is opened on this run's database by the script itself,
//                       and its guests come from the configuration below, as 2407's do
//                       rongho3919-flow is genb-rongho3919-flow.mjs (a browser: Rồng Hổ 2507 — the first Ktek table game of the SHORT cc30
//                       names — through the client's own components, the lobby tile ktrng_3919 opening the SCENE R3919 at its table, on
//                       screen: the join with its nineteen gates and the server's chip ladder, a round an operator set to K♠/4♥ won on
//                       Rồng and one set to 2♠/Q♥ lost, a round nobody steered opened from its own md5, the guests' chat, the four
//                       popups, out by the table's menu to the lobby and back in mid-round, and the books against the ledger); 2507's
//                       switch is opened on this run's database by the script itself, and its guests come from the configuration below
//                       xidach-flow is genb-xidach-flow.mjs (a browser: Xì Dách 2422 — the one Ktek game with a room of tables and a hand of
//                       the player's own — through the lobby tile ktc_7994: the room, a seat by "Chơi nhanh" and by a table's row, the bets,
//                       the cards and the stands laid by TAPS, a bust and a Xì Bàng an operator set, chống non, the page loaded again with
//                       cards in hand, the crowd's names in the seats beside him and a cross bet on one of them, a leave asked for
//                       mid-round, the popups, the chat, sent away after five rounds without a bet, and the books against the ledger);
//                       2422's switch is opened on this run's database by the script itself, its guests come from the configuration below
//                       lobby-look is genb-lobby-look.mjs (a browser: the lobby's season and support links changed on the admin's page, seen in
//                       the client; its pictures of the seasons are the page's): the admin host as for txmd5-admin, its SPA built first;
//                       lode-flow is genb-lode-flow.mjs (a browser: Lô Đề 302 through the client's own scene — every region and every bet
//                       tab of it, a ticket in the client's two steps, both histories, a ticket refused, the results and statistics tabs):
//                       302's switch opened on this run's own database by the script and closed again, the game host's driver reading the
//                       two result sources as production does;
//                       totp-flow is genb-totp-flow.mjs (a browser: the player's own authenticator through the security tab of the account
//                       popup — its QR drawn from a data: PNG under the door's CSP, activated, "ask at every login" saved, then asked for
//                       at the next login as code 271), the api given a sealing key this run makes and throws away;
//                       captcha-colour is genb-captcha-colour.mjs (a browser: the second kind of captcha — six symbols in two colours, of
//                       which the player types those of the colour the label names — read off the client's own label at the login popup
//                       and at the sign-up popup, then answered), the api started with Identity__CaptchaColourShare=100 for that phase
//   E2E_FISH_RELEASED   1: the phase fish judges the build as released, the condition to open 2400 on a portal (HOP-DONG-BAN-CA.md §0):
//                       its /app-config.json served as it is, never given IPMaster1, and D-IPM red unless it names IPMaster1 "/ws/banca";
//                       genb-flow.mjs gives the desk's touch listener no camera, and D-CAM is red unless it aims a tap by itself (§3.3)
//   E2E_CARD_GID        the client's gid of the card game the phases cardswire, cards, cardsplaces and cards4 play (default 2): 2 Sâm
//                       (2002), 1 Tiến Lên Đếm Lá (2001), 11 Tiến Lên Miền Nam (3001), 6 Poker (6, Sunwin's own: chips bought at the join),
//                       5 Liêng (2005: Sunwin's rules with three full betting rounds, chips bought at the join), 7 Xì Tố (2007: no cap on
//                       a raise, betting from the third card, chips bought at the join), 4 Mậu Binh (2004: rows, scoops and fouls priced by
//                       the client's help image; its hold on the main account), 8 Phỏm (2008: eats priced 1, 2, 2 and 4, a lay or a send
//                       down to one card wins; a hold per round), 18 Catte (603: four tricks, the shown round and the sixth card; a
//                       hold per round), 15 Cào Rùa (604: three cards turned over, draws again on a tie, J♥ Q♥ K♥ paid by the house; a
//                       hold per round).
//                       Its switch is the one opened on this run's database; with 1 or 11 cardswire is genb-tienlen-wire.mjs, with 6
//                       genb-poker-wire.mjs (four players: three seats and one who sits down to watch), with 5 genb-lieng-wire.mjs (three
//                       seats), with 7 genb-xito-wire.mjs (three seats), with 4 genb-maubinh-wire.mjs (three seats), with 8
//                       genb-phom-wire.mjs (three seats), with 18 genb-catte-wire.mjs (three seats at a table of six; the run's own
//                       admin host sets one round's instant win), with 15 genb-caorua-wire.mjs (three seats at a table of nine; the run's
//                       own admin host sets one round's J♥ Q♥ K♥), and cards plays Poker through the page against two seats on node's
//                       sockets. cardsplaces and cards4 are 11's alone; 4, 5, 7, 8, 15 and 18 run cardswire alone
//   E2E_CLIENT_ROLE     served | candidate: whether the build at E2E_CLIENT_ROOT is the one the portal serves or a candidate for release,
//                       written into every artifact of the run beside its commit and its table (required with a card phase)
//   E2E_UNTIL           captcha: the browser flow stops after its captcha steps (a build that cannot log in yet: Go88's 41bdc9a8)
//   E2E_SITE_HOST       the site's name (default genb.test), mapped to 127.0.0.1 for the browser (Chrome's --host-resolver-rules) and
//                       in the certificate; never localhost nor 127.0.0.1: on those the client turns off cfWeb.isEnabled as it reads a
//                       profile that sends cfWeb (patched sources: Hitclub GCM:815, Go88 GCM:803), so a run there never sees what cfWeb does on the
//                       portal's real name (the portal lead's S2, 14/12)
//   E2E_KEEP            1: leave the hosts running at the end, for a person to look at the site (the run keeps the lock below with them)
//   E2E_PORT_WAIT_MIN   how long a run waits, in minutes, for a lane of this machine to come free (default 30). Three runs fit side by side,
//                       each in a lane of its own ports (18700-18706, 18710-18716, 18720-18726) and its own database, a socket listening
//                       on the port below the lane's first (18699, 18709, 18719) its lock for its whole life; a fish phase runs in the
//                       first lane alone, and two runs on one PostgreSQL never overlap. A run that finds no lane waits, looking every
//                       10 s, then fails with E2E_PORT_WAIT (exit 75) before starting anything. A port still held once the lane is its
//                       own fails it with E2E_PORTS_LEFT (exit 76): the fish phase's containers that a run which died left, or a run of
//                       a copy without the lock
// The player of the flow is made here by the worker's create-account, as an operator makes one while sign-up is closed; its password is
// made for this run and handed to the flow in its environment alone, never written anywhere.
import { spawn, spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import http from 'node:http';
import https from 'node:https';
import net from 'node:net';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { startFront, stopFront } from './genb-caddy-front.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const backend = path.join(here, '..', 'backend');
const psql = process.env.E2E_PSQL ?? 'C:/pg-test/pgsql/bin/psql.exe';
const adminUrl = process.env.E2E_ADMIN_PG;
const appPassword = process.env.E2E_APP_PASSWORD;
const backofficePassword = process.env.E2E_BACKOFFICE_PASSWORD;
const artifacts = process.env.E2E_ARTIFACTS_DIR;
const portal = process.env.E2E_PORTAL;
const clientRoot = process.env.E2E_CLIENT_ROOT;
// Each portal's profile path, as its patched client reads it (HOP-DONG-DANG-NHAP.md §1.5: GCM:90 of each client).
const PROFILE_PATHS = { go88: '/8go88', hitclub: '/ahit' };
const phases = (process.env.E2E_PHASES ?? 'closed,open').split(',').map((p) => p.trim()).filter(Boolean);
if (!adminUrl || !appPassword || !backofficePassword || !artifacts || !PROFILE_PATHS[portal] || !clientRoot) {
  console.error('E2E_PORTAL (go88|hitclub), E2E_CLIENT_ROOT, E2E_ADMIN_PG, E2E_APP_PASSWORD, E2E_BACKOFFICE_PASSWORD and E2E_ARTIFACTS_DIR are required');
  process.exit(2);
}
// Each phase's script (the phases closed and open are the browser's flow, with sign-up closed then open; cards is the browser's flow too).
const SCRIPTS = {
  closed: 'genb-flow.mjs', open: 'genb-flow.mjs', wire: 'genb-wire.mjs', 'txmd5-wire': 'genb-txmd5-wire.mjs', 'txmd5-flow': 'genb-txmd5-flow.mjs',
  'txmd5-admin': 'txmd5-admin.mjs', cardswire: 'genb-cards-wire.mjs', cards: 'genb-flow.mjs', cardsplaces: 'genb-cards-places.mjs',
  cards4: 'genb-flow.mjs', fish: 'genb-flow.mjs', fish4: 'genb-flow.mjs', 'bigslot-flow': 'genb-bigslot-flow.mjs',
  'tayduky-flow': 'genb-tayduky-flow.mjs', 'minislot-admin': 'minislot-admin.mjs', 'minislot-admin-meo': 'minislot-admin.mjs',
  'plinko-admin': 'plinko-admin.mjs', 'cc30slot-admin': 'cc30slot-admin.mjs', 'cc30slot-admin-ankhe': 'cc30slot-admin.mjs',
  'sicbosuper-admin': 'sicbosuper-admin.mjs',
  'meotailoc-flow': 'genb-meotailoc-flow.mjs', 'witcher-flow': 'genb-witcher-flow.mjs', 'ankhe-flow': 'genb-ankhe-flow.mjs',
  'ngulong-flow': 'genb-ngulong-flow.mjs', 'sontinhthuytinh-flow': 'genb-sontinhthuytinh-flow.mjs',
  'pitchrhythm-flow': 'genb-pitchrhythm-flow.mjs', 'tulinh-flow': 'genb-tulinh-flow.mjs',
  'khunglong-flow': 'genb-khunglong-flow.mjs',
  'thongo-flow': 'genb-thongo-flow.mjs',
  'cleopatra-flow': 'genb-cleopatra-flow.mjs', 'cc30slot-admin-cleopatra': 'cc30slot-admin.mjs',
  'guardianlions-flow': 'genb-guardianlions-flow.mjs',
  'ngokhong-flow': 'genb-ngokhong-flow.mjs',
  'cunghyphattai-flow': 'genb-cunghyphattai-flow.mjs',
  'linhchau-flow': 'genb-linhchau-flow.mjs',
  'sacxuanchotet-flow': 'genb-sacxuanchotet-flow.mjs',
  'numbergame-flow': 'genb-numbergame-flow.mjs',
  'xocdia-wire': 'genb-xocdia-wire.mjs', 'batmon-wire': 'genb-batmon-wire.mjs', 'batmon-flow': 'genb-batmon-flow.mjs', 'tamhoa-wire': 'genb-tamhoa-wire.mjs',
  'hachong-wire': 'genb-hachong-wire.mjs', 'hachong-flow': 'genb-hachong-flow.mjs',
  'russianroulette-wire': 'genb-russianroulette-wire.mjs', 'russianroulette-flow': 'genb-russianroulette-flow.mjs',
  'plinko-flow': 'genb-plinko-flow.mjs',
  'daovang-flow': 'genb-daovang-flow.mjs',
  'longtu-wire': 'genb-longtu-wire.mjs', 'longtu-flow': 'genb-longtu-flow.mjs',
  cardsbots: 'genb-cards-bots.mjs',
  'xocdia-measure': 'genb-xocdia-measure.mjs', 'lobby-look': 'genb-lobby-look.mjs', 'lode-flow': 'genb-lode-flow.mjs',
  'baucuabonus-flow': 'genb-baucuabonus-flow.mjs', 'baucuamini-flow': 'genb-baucuamini-flow.mjs',
  'sicbodragon-flow': 'genb-sicbodragon-flow.mjs', 'sicbosuper-flow': 'genb-sicbosuper-flow.mjs',
  'baccarat-flow': 'genb-baccarat-flow.mjs',
  'rongho3919-flow': 'genb-rongho3919-flow.mjs',
  'xidach-flow': 'genb-xidach-flow.mjs',
  'reenter-flow': 'genb-reenter-flow.mjs',
  'look-flow': 'genb-look-flow.mjs',
  'aztec-flow': 'genb-aztec-flow.mjs',
  'aztec-soak': 'genb-aztec-flow.mjs',
  'slot-soak': 'genb-slot-soak.mjs',
  'livecasino-flow': 'genb-livecasino-flow.mjs',
  'totp-flow': 'genb-totp-flow.mjs',
  'captcha-colour': 'genb-captcha-colour.mjs',
  'phone-flow': 'genb-phone-flow.mjs',
};
// The card games a run can open, by the client's gid: the game in the books, and the coins each player is made with — at quick play's
// stake (the highest whose hold the balance covers) a balance some twice the hold, so a seat can lose a few rounds and keep its seat:
// Đếm Lá holds 112 stakes (5,000,000: 20,000), Miền Nam 16 (7,000,000: 200,000). Poker buys forty stakes at the least as it joins
// (10,000,000: 200,000), and its long stack buys all of it. Liêng buys ten stakes as it joins (10,000,000: 1,000,000), all of it. Xì
// Tố sits at the stake 100,000 its list offers and buys a hundred stakes, the most, all of it: a raise above twenty stakes fits. Mậu
// Binh 2004 offers the stakes whose four-seat hold (432 stakes) the balance covers (10,000,000: 20,000) and plays one round. Phỏm
// holds 17 stakes for every other seat, 51 at its four seats (10,000,000: 100,000): a seat at three loses 34 stakes at the most a round.
// Catte holds 12 stakes a seat at any size; its table of six takes the stake whose three rounds' worst, 36 stakes, the balance covers
// (10,000,000: 200,000). Cào Rùa holds one stake a seat; its table of nine takes the highest stake, 50,000 (5,000,000: a hundred stakes).
const CARD_GAMES = {
  2: { book: 2002, coins: '5000000' }, 1: { book: 2001, coins: '5000000' }, 11: { book: 3001, coins: '7000000' }, 6: { book: 6, coins: '10000000' },
  5: { book: 2005, coins: '10000000' }, 7: { book: 2007, coins: '10000000' }, 4: { book: 2004, coins: '10000000' }, 8: { book: 2008, coins: '10000000' },
  18: { book: 603, coins: '10000000' }, 15: { book: 604, coins: '5000000' },
};
const cardGid = Number(process.env.E2E_CARD_GID ?? '2');
const cardGame = CARD_GAMES[cardGid];
const CARD_PHASES = ['cardswire', 'cards', 'cardsplaces', 'cards4', 'cardsbots'];
// Bots beside one player (cardsbots): the games whose bots it sits with, alone in a run — bots would sit at another phase's table too.
const BOTS_PHASE = phases.includes('cardsbots');
// The games looked at (look-flow) with the bots a portal has: the card tables among them are empty without. Each card game's pools take some
// twenty and keep them, and a player at a table of a game opened later is left alone when none is free.
const LOOK_FLOW = phases.includes('look-flow');
// The lobby looked at tile by tile (E2E_LOOK=lobby): the jackpots a portal runs, read from its own compose file.
const PORTAL_JACKPOTS = LOOK_FLOW && process.env.E2E_LOOK === 'lobby'
  ? Object.fromEntries([...fs.readFileSync(path.join(here, '..', 'deploy', 'compose.portal.yml'), 'utf8').matchAll(/^ +(Jackpot__Games__\d+__Enabled): "true"/gm)].map(([, key]) => [key, 'true']))
  : {};
const CARD_BOTS = Number(process.env.E2E_CARD_BOTS ?? (LOOK_FLOW ? '120' : '20'));
if (BOTS_PHASE && (phases.length !== 1 || ![15, 5, 1, 11].includes(cardGid) || !Number.isInteger(CARD_BOTS) || CARD_BOTS < 1)) {
  console.error(`E2E_PHASES cardsbots: alone in its run, E2E_CARD_GID 15, 5, 1 or 11, E2E_CARD_BOTS a count (got ${process.env.E2E_PHASES}, ${process.env.E2E_CARD_GID}, ${process.env.E2E_CARD_BOTS})`);
  process.exit(2);
}
// The phases that seat four players: the three others are made too.
const FOUR_SEATS = ['cardsplaces', 'cards4'];
const clientRole = process.env.E2E_CLIENT_ROLE ?? '';
if (!cardGame || (phases.some((p) => FOUR_SEATS.includes(p)) && cardGid !== 11)
  || ([4, 5, 7, 8, 15, 18].includes(cardGid) && phases.some((p) => CARD_PHASES.includes(p) && p !== 'cardswire' && p !== 'cardsbots'))) {
  console.error(`E2E_CARD_GID is 2, 1, 11, 6, 5, 7, 4, 8, 15 or 18 (cardsplaces, cards4: 11 alone; 4, 5, 7, 8, 15, 18: cardswire alone), got ${process.env.E2E_CARD_GID}`);
  process.exit(2);
}
// Xóc Đĩa 2009 (the client's gid 9; V585 brings its switch in closed): its phases sit at a house room, each player made with coins enough
// for the bets of its script at the 1,000 table and a refused rebet of more than it holds.
const XOCDIA_PHASES = ['xocdia-wire', 'xocdia-measure'];
const XOCDIA = phases.some((p) => XOCDIA_PHASES.includes(p));
const XOCDIA_GAME = { book: 2009, coins: '5000000' };
if (XOCDIA && phases.some((p) => CARD_PHASES.includes(p))) {
  console.error('E2E_PHASES: a run\'s phases are card games\' or Xóc Đĩa\'s, never both (one game\'s switch is opened on the run\'s database)');
  process.exit(2);
}
// Bát Môn 601 (V750 brings its switch in closed): its script opens the switch on the run's database and closes it again; the hosts run
// with its jackpot on, so its lobby row, its pool and its 6006's tJpV are on the wire.
const BATMON = phases.includes('batmon-wire');
// The same table with its guests on (HOP-DONG-BAT-MON.md §8.5), seen in a browser.
const BATMON_FLOW = phases.includes('batmon-flow');
const DAOVANG_FLOW = phases.includes('daovang-flow');
// Tam Hoa 602 likewise (V790 brings its switch in closed): its jackpot on, so its pool and its 11006's JNV are on the wire.
const TAMHOA = phases.includes('tamhoa-wire');
// Hắc Hồng 610 likewise (V920 brings its switch in closed): its jackpot on, so its pool is on the lobby's row and in its 5006.
const HACHONG = phases.includes('hachong-wire');
// Co Quay Nga 611 likewise (V930 brings its switch in closed): its jackpot on, so its pool is on the lobby's row and in its 8006.
const RUSSIANROULETTE = phases.includes('russianroulette-wire') || phases.includes('russianroulette-flow');
const HACHONG_FLOW = phases.includes('hachong-flow');
// Long Tu 612 likewise (V940 brings its switch in closed): it has no jackpot, so the wire phase turns nothing on. The flow phase does
// show its table's guests (HOP-DONG-LONG-TU.md §8.4) — its master below, and their places from the configuration there.
const LONGTU_FLOW = phases.includes('longtu-flow');
// Number Game 609 through the page with its room's guests on (HOP-DONG-NUMBER-GAME.md §6.1): its master on here, the guests
// themselves a crowd of the run's own (below) — V901's production row is a share of a reserve of 25,000, which a run of minutes
// with a few thousand names would show one guest of.
const NUMBERGAME_FLOW = phases.includes('numbergame-flow');
// Bầu Cua Bonus 3012 through the page with its table's guests on (HOP-DONG-BAU-CUA-BONUS.md §4.1): its switch opened by the script and
// closed again, its master on here, and the guests themselves the bot settings' own row (V955) on the run's database — as production has
// them, so the run needs names enough for the settings' reserve to give 3012 a table (create-crowd below).
const BAUCUABONUS_FLOW = phases.includes('baucuabonus-flow');
const BAUCUAMINI_FLOW = phases.includes('baucuamini-flow');
// Plinko 608 through the page: its ranking and its jackpot's pops are the crowd's, so the run needs names; the rest of it asks for none.
const PLINKO_FLOW = phases.includes('plinko-flow');
// The cc30 slots with a jackpot: their history popup shows the crowd's pops among the real ones (V1129), so the run has a crowd.
const SLOT_POPS_FLOW = ['witcher', 'ngokhong', 'sacxuanchotet', 'linhchau', 'ankhe', 'sontinhthuytinh', 'ngulong', 'tulinh', 'cunghyphattai', 'cleopatra',
  'pitchrhythm', 'thongo', 'guardianlions'].some((slot) => phases.includes(`${slot}-flow`));
// Sicbo Dragon 2407 through the page with its table's guests on (HOP-DONG-SICBO-DRAGON.md §10): its switch opened by the script, its
// master and its chat on here, and its crowd read from the configuration (below) — not from V1006's row — for the reason Bau Cua Bonus's
// is: a name is judged by the version in force when ITS stint began, so a database just migrated shows almost nobody for twenty minutes.
const SICBODRAGON_FLOW = phases.includes('sicbodragon-flow');
// Baccarat 2420 through the page with its table's guests on (HOP-DONG-BACCARAT-3997.md §11): its switch opened by the script, its master
// and its chat on here, and its crowd read from the configuration (below) — not from V1041's row — for the reason Sicbo Dragon's is.
const BACCARAT_FLOW = phases.includes('baccarat-flow');
// Sicbo Super 3407 through the page, the same way: its switch opened by the script, its own master and chat on here (SicboBotOptions
// .SuperSection is switched apart from Dragon's and Tai Phu's), and its crowd read from the configuration rather than from V1010's row.
const SICBOSUPER_FLOW = phases.includes('sicbosuper-flow');
// Rồng Hổ 2507 through the page with its table's guests on (HOP-DONG-RONG-HO-3919.md §9): its switch opened by the script, its master
// and its chat on here, and its crowd read from the configuration (below) — not from V1076's row — for the reason Sicbo Dragon's is.
const RONGHO3919_FLOW = phases.includes('rongho3919-flow');
// Xì Dách 2422 through the page with its tables' guests on (THIET-KE-XI-DACH-DOI-B.md §12), its crowd read from the configuration (below) and
// not from V1125's row, for the reason Sicbo Dragon's is.
const XIDACH_FLOW = phases.includes('xidach-flow');
// The run's crowd: its reserve and the names made for it, one number (a place then shows about its Size). E2E_CROWD_NAMES to change it.
const BAUCUABONUS_NAMES = Number(process.env.E2E_CROWD_NAMES ?? '800');
if (BAUCUABONUS_FLOW && (!Number.isInteger(BAUCUABONUS_NAMES) || BAUCUABONUS_NAMES < 1 || BAUCUABONUS_NAMES > 50_000)) {
  console.error(`E2E_CROWD_NAMES is 1 to 50000 (got ${process.env.E2E_CROWD_NAMES})`);
  process.exit(2);
}
// The game whose switch the run opens: Xóc Đĩa's, or the card game's.
const runGame = XOCDIA ? XOCDIA_GAME : cardGame;
if (phases.some((p) => CARD_PHASES.includes(p) || XOCDIA_PHASES.includes(p)) && !['served', 'candidate'].includes(clientRole)) {
  console.error('E2E_CLIENT_ROLE (served | candidate) is required with a card or Xóc Đĩa phase: the artifacts say which build they ran');
  process.exit(2);
}
// Tiến Lên's round, Poker's, Liêng's, Xì Tố's, Mậu Binh's, Phỏm's, Catte's and Cào Rùa's without a browser are scripts of their own; Sâm's
// stays genb-cards-wire.mjs.
if (cardGid !== 2) {
  SCRIPTS.cardswire = {
    6: 'genb-poker-wire.mjs', 5: 'genb-lieng-wire.mjs', 7: 'genb-xito-wire.mjs', 4: 'genb-maubinh-wire.mjs', 8: 'genb-phom-wire.mjs', 18: 'genb-catte-wire.mjs',
    15: 'genb-caorua-wire.mjs',
  }[cardGid] ?? 'genb-tienlen-wire.mjs';
}
if (phases.length === 0 || phases.some((p) => !SCRIPTS[p])) {
  console.error(`E2E_PHASES names ${Object.keys(SCRIPTS).join(', ')} (got ${process.env.E2E_PHASES})`);
  process.exit(2);
}
if (!fs.existsSync(path.join(clientRoot, 'index.html'))) {
  console.error(`no client build at ${clientRoot} (index.html missing: a build in progress?)`);
  process.exit(2);
}
// The build's own record, beside web-mobile (the client lane's build script): its commit decides which known defects the flow excuses.
const buildInfoFile = path.join(clientRoot, '..', 'build-info.json');
const buildInfo = fs.existsSync(buildInfoFile) ? JSON.parse(fs.readFileSync(buildInfoFile, 'utf8')) : {};
if (buildInfo.portal !== undefined && buildInfo.portal !== portal) {
  console.error(`the build at ${clientRoot} is ${buildInfo.portal}'s, not ${portal}'s`);
  process.exit(2);
}
// The table of sha256 of the files the site serves, hashed as the client lane hashes a build (in web-mobile:
// find . -type f -print0 | LC_ALL=C sort -z | xargs -0 sha256sum -b, then the sha256 of that table) — of the files, not of
// build-info.json's word: an excuse of genb-flow.mjs that names a table holds on that table alone.
function tableOf(root) {
  const files = [];
  const walk = (dir) => {
    for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
      const at = path.join(dir, entry.name);
      if (entry.isDirectory()) walk(at);
      else if (entry.isFile()) files.push(`./${path.relative(root, at).split(path.sep).join('/')}`);
    }
  };
  walk(root);
  files.sort((a, b) => Buffer.compare(Buffer.from(a, 'utf8'), Buffer.from(b, 'utf8')));
  const table = crypto.createHash('sha256');
  for (const file of files) table.update(`${crypto.createHash('sha256').update(fs.readFileSync(path.join(root, file))).digest('hex')} *${file}\n`);
  return { files: files.length, sha256: table.digest('hex') };
}
const clientTable = tableOf(clientRoot);
console.log(`the client build: commit ${buildInfo.commit ?? 'not recorded'}, ${clientTable.files} files, table ${clientTable.sha256}`);

// The site as production fronts it (the fish phases alone: room 1, and room 4's gods): Sunwin's Caddy in Docker on 127.0.0.1, then the
// portal's door.
const FISH_PHASES = ['fish', 'fish4'];
const FISH = phases.some((p) => FISH_PHASES.includes(p));

// ---- Three runs at a time on this machine, each in a lane: its own ports, its own database name, its own lock. Two runs in one lane break
// each other, the later one dying EADDRINUSE halfway through its setup (three lanes of work met that way, 15/12), so a run holds its lane's
// lock for its whole life — a socket listening on the port below the lane's first, which the operating system takes back however the process
// ends: no lock is ever left behind, no lock file. The fish phase's containers have fixed names: the first lane alone. A run also holds its
// PostgreSQL for its whole life, by the server's port: two runs on one server would migrate its cluster-wide roles at once (XX000), and a
// game host alone holds some 55 of a test server's 100 connections. A run that finds no lane, or its server taken, waits (a look every
// LOCK_LOOK_MS, at most E2E_PORT_WAIT_MIN minutes) and, the wait over, fails with E2E_PORT_WAIT before it starts anything. Once the lane is
// its own, a port still held belongs to no run of this script: the fish phase's containers that a run which died left, or a run of a copy
// without the lock. That fails the run with E2E_PORTS_LEFT, before anything is started; nothing is stopped for it.
const FIRST_PORT = 18700;
const LANE_PORTS = 10;
const lanePort = (lane, at) => FIRST_PORT + LANE_PORTS * lane + at;
const lockPort = (lane) => lanePort(lane, -1);
// A copy of this script from before the lanes knows the first one alone, so the others are taken first.
const LANES = FISH ? [0] : [1, 2, 0];
const SERVER_LOCK_PORT = 19_000 + (Number(new URL(adminUrl).port || '5432') % 1_000);
const LOCK_LOOK_MS = 10_000;
const PORT_WAIT_EXIT = 75;
const PORTS_LEFT_EXIT = 76;
const portWaitMinutes = Number(process.env.E2E_PORT_WAIT_MIN ?? '30');
if (!Number.isFinite(portWaitMinutes) || portWaitMinutes < 0) {
  console.error(`E2E_PORT_WAIT_MIN is a number of minutes, 0 or more (got ${process.env.E2E_PORT_WAIT_MIN})`);
  process.exit(2);
}
// A listening socket on the port, or null when another process holds it.
const listenOn = (port) => new Promise((resolve, reject) => {
  const server = net.createServer();
  server.once('error', (error) => (error.code === 'EADDRINUSE' ? resolve(null) : reject(error)));
  server.listen(port, '127.0.0.1', () => resolve(server));
});
const lockWait = Date.now();
let serverLock = null;
let laneLock = null;
let lane = -1;
// Takes what is still missing: the server first, then a lane. What holds the run back, or null once it has both.
const heldBackBy = async () => {
  serverLock ??= await listenOn(SERVER_LOCK_PORT);
  if (!serverLock) return `another run on this PostgreSQL (127.0.0.1:${SERVER_LOCK_PORT})`;
  for (const each of LANES) {
    laneLock = await listenOn(lockPort(each));
    if (laneLock) {
      lane = each;
      return null;
    }
  }
  return `every lane taken (127.0.0.1:${LANES.map(lockPort).join(', ')})`;
};
for (let back = await heldBackBy(); back !== null; back = await heldBackBy()) {
  const waited = Date.now() - lockWait;
  if (waited >= portWaitMinutes * 60_000) {
    console.error(`FAIL E2E_PORT_WAIT: ${back} after ${portWaitMinutes} min (E2E_PORT_WAIT_MIN); nothing of this run was started`);
    process.exit(PORT_WAIT_EXIT);
  }
  console.log(`waiting, ${back}: ${Math.round(waited / 1_000)} s of ${portWaitMinutes * 60} s`);
  await new Promise((resolve) => setTimeout(resolve, Math.min(LOCK_LOOK_MS, portWaitMinutes * 60_000 - waited)));
}
// Held until the process ends; they do not keep node alive by themselves (with E2E_KEEP the site does, and the locks stay with the hosts).
serverLock.unref();
laneLock.unref();

const DATABASE = `genb_${portal}_e2e${lane === 0 ? '' : `_${lane + 1}`}`;
const SITE_PORT = lanePort(lane, 0);
const API_PORT = lanePort(lane, 1);
const HOST_PORT = lanePort(lane, 2);
// The worker serves its health on a port of its own: on Kestrel's default it dies when something else holds 5000, and with it the outbox
// relay — no balance would reach a socket (cmd 317) after a transfer.
const WORKER_PORT = lanePort(lane, 3);
// The admin host and the https origin in front of it (the phases txmd5-admin and fish4: the admin's order of a god's pop; Poker's
// cardswire and Catte's, for their set hands).
const ADMIN_PORT = lanePort(lane, 4);
const ADMIN_SITE_PORT = lanePort(lane, 5);
const ADMIN_PHASES = ['txmd5-admin', 'fish4', 'lobby-look', 'minislot-admin', 'minislot-admin-meo', 'plinko-admin', 'cc30slot-admin', 'cc30slot-admin-ankhe',
  'cc30slot-admin-cleopatra', 'sicbosuper-admin'];
// Poker's round without a browser (E2E_CARD_GID 6), Catte's (18) and Cào Rùa's (15) set a hand through it too, by its API alone (no SPA);
// Xóc Đĩa's sets a room's result; Bát Môn's and Tam Hoa's set the round's result.
const ADMIN = phases.some((p) => ADMIN_PHASES.includes(p)) || ([6, 15, 18].includes(cardGid) && phases.includes('cardswire')) || phases.includes('xocdia-wire') || BATMON || TAMHOA
  || BOTS_PHASE;
const FISH_SITE_PORT = lanePort(lane, 6);
// Its origin: Sunwin's site <portal>.<PLATFORM_SITE_HOST>, the edge run with PLATFORM_SITE_HOST=test (genb-caddy-front.mjs). The api builds
// the profile from it (Platform:PublicOrigin), as a portal's api from its own domain.
const FISH_ORIGIN = `https://${portal}.test:${FISH_SITE_PORT}`;
// The build judged as released (E2E_FISH_RELEASED=1): nothing of the run stands in for what the release must carry.
const FISH_RELEASED = process.env.E2E_FISH_RELEASED === '1';
// What the portal's release must name for the fish's lobby (HOP-DONG-BAN-CA.md §1.1; the client lane's B5.3).
const FISH_IP_MASTER = '/ws/banca';

// The ports of the run, each held by something else now.
const portsHeld = async () => {
  const held = [];
  for (const port of [SITE_PORT, API_PORT, HOST_PORT, WORKER_PORT, ADMIN_PORT, ADMIN_SITE_PORT, FISH_SITE_PORT]) {
    const probe = await listenOn(port);
    if (probe) await new Promise((resolve) => probe.close(resolve));
    else held.push(port);
  }
  return held;
};
// A run killed as it ran lets the lock go the moment its node dies, its hosts a moment later (on Windows they die with it, in the job
// object node puts its children in): the ports get PORTS_GRACE_MS to come free before they count as left behind.
const PORTS_GRACE_MS = 15_000;
const graceFrom = Date.now();
let portsLeft = await portsHeld();
while (portsLeft.length > 0 && Date.now() - graceFrom < PORTS_GRACE_MS) {
  await new Promise((resolve) => setTimeout(resolve, 1_000));
  portsLeft = await portsHeld();
}
if (portsLeft.length > 0) {
  console.error(`FAIL E2E_PORTS_LEFT: 127.0.0.1:${portsLeft.join(', ')} held while no run holds the lane — left by a run that died (the fish phase's containers) or held by a run without the lock: find it (Get-NetTCPConnection -LocalPort ${portsLeft[0]} | Select-Object OwningProcess; docker ps --filter name=genb-fish-); nothing of this run was started`);
  process.exit(PORTS_LEFT_EXIT);
}
console.log(`ok   lane ${lane + 1} of 3 (its lock 127.0.0.1:${lockPort(lane)}) held by pid ${process.pid}${Date.now() - lockWait >= 1_000 ? ` after ${Math.round((Date.now() - lockWait) / 1_000)} s of waiting` : ''}; ports ${SITE_PORT}-${FISH_SITE_PORT} free, database ${DATABASE}`);

const admin = new URL(adminUrl);
const adminAt = (database) => {
  const url = new URL(adminUrl);
  url.pathname = `/${database}`;
  return url.toString();
};
const sql = (database, statement) => {
  const run = spawnSync(psql, [adminAt(database), '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql ${statement}: ${run.stderr}`);
  return run.stdout.trim();
};
const connection = (user, password) =>
  `Host=${admin.hostname};Port=${admin.port};Database=${DATABASE};Username=${user};Password=${password};GSS Encryption Mode=Disable`;

const SITE_HOST = process.env.E2E_SITE_HOST ?? 'genb.test';
if (['localhost', '127.0.0.1', '::1', '[::1]'].includes(SITE_HOST) || SITE_HOST.endsWith('.localhost')) {
  console.error(`E2E_SITE_HOST must not be a loopback name (got ${SITE_HOST}): the client treats cfWeb differently there`);
  process.exit(2);
}
const SITE = `https://${SITE_HOST}:${SITE_PORT}`;
// Where the site really listens: the name above is only the browser's and the certificate's.
const SITE_ADDRESS = `https://127.0.0.1:${SITE_PORT}`;
const common = {
  Platform__Portal: portal,
  Platform__PublicOrigin: SITE,
  BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh',
  Identity__SignupGrant: '10000000',
  ASPNETCORE_ENVIRONMENT: 'Production',
  DOTNET_ENVIRONMENT: 'Production',
  TaiXiu__Bots__Enabled: 'false',
  TaiXiu__Bots__ChatEnabled: 'false',
  // Tài Xỉu MD5's phases wait for whole rounds: 20 s of bets instead of 50.
  ...(phases.some((p) => p.startsWith('txmd5')) ? { TaiXiu__Md5__BettingSeconds: '20' } : {}),
  ...PORTAL_JACKPOTS,
  ...(BATMON || BATMON_FLOW ? { Jackpot__Games__601__Enabled: 'true' } : {}),
  ...(BATMON_FLOW ? {
    BatMon__Bots__Enabled: 'true', BatMon__Bots__ChatEnabled: 'true', Crowd__Reserve: '800', Crowd__Uses__601__Guests__Size: '60', Crowd__Uses__601__Guests__StayMinutes: '6',
  } : {}),
  ...(NUMBERGAME_FLOW ? {
    NumberGame__Bots__Enabled: 'true',
    // 609's room read from the configuration, not from the bot settings: in a database just migrated every version begins now, and a
    // name is judged by the version in force when ITS stint began (CrowdNames, up to 20 minutes back) — so a run of minutes would see
    // almost nobody. A configured timeline is the same at every instant, so the room is full from the first window. Its knobs are then
    // the code's own (NumberGameGuests: 3 windows in a hundred a guest, 4 lines a minute).
    Crowd__Reserve: '800', Crowd__Uses__609__Guests__Size: '120', Crowd__Uses__609__Guests__StayMinutes: '10',
  } : {}),
  ...(TAMHOA ? { Jackpot__Games__602__Enabled: 'true' } : {}),
  ...(HACHONG || HACHONG_FLOW ? { Jackpot__Games__610__Enabled: 'true' } : {}),
  ...(RUSSIANROULETTE ? { Jackpot__Games__611__Enabled: 'true' } : {}),
  // Bầu Cua Mini's jar (V910), as the portals write it: the meter at the table and the lobby's row of ktmn_5998 come from it. Its bot
  // settings are V912's row, read as every other game's from the database (BotSettings:Source below).
  ...(BAUCUAMINI_FLOW ? { Jackpot__Games__4012__Enabled: 'true', BauCua__Mini__Bots__Enabled: 'true', BauCua__Mini__Bots__ChatEnabled: 'true' } : {}),
  // Sicbo Dragon's virtual table, its guests' chat and its virtual top winners (SicboBotOptions.DragonSection: switched apart from Tai
  // Phu's, which stays off). 2407's table as V1006 set it (13 seats of 5.5 minutes, 90 guests of 5), read from the configuration so the
  // table is full from the first round; the chat is capped at a minute's worth, raised so a run of minutes hears several lines.
  ...(SICBODRAGON_FLOW ? {
    Sicbo__Dragon__Bots__Enabled: 'true', Sicbo__Dragon__Bots__ChatEnabled: 'true', Sicbo__Dragon__Bots__ChatPerMinute: '30',
    Sicbo__Dragon__Bots__VirtualTopEnabled: 'true',
    Crowd__Reserve: '800', Crowd__Uses__2407__Seats__Size: '13', Crowd__Uses__2407__Seats__StayMinutes: '6',
    Crowd__Uses__2407__Guests__Size: '90', Crowd__Uses__2407__Guests__StayMinutes: '5',
    // The 20 racers of its top, as V1006 writes them on a portal: without them the day's board holds the real winners alone,
    // and with a player whose day is level the client toasts "no top winners" instead of opening the popup.
    Crowd__Uses__2407__Racers__Size: '20',
  } : {}),
  // Baccarat Classic's virtual table, its guests' chat and its virtual top winners (BaccaratBotOptions.ClassicSection: switched apart
  // from Kim Tài's, which stays off — one host runs both). 2420's table as V1041 set it (11 seat names for 5.5 minutes, of which the
  // table seats the six richest, and 90 standing guests for 5), read from the configuration so the table is full from the first round;
  // the chat is capped at a minute's worth, raised so a run of minutes hears several lines.
  ...(BACCARAT_FLOW ? {
    Baccarat__Classic__Bots__Enabled: 'true', Baccarat__Classic__Bots__ChatEnabled: 'true', Baccarat__Classic__Bots__ChatPerMinute: '30',
    Baccarat__Classic__Bots__VirtualTopEnabled: 'true',
    Crowd__Reserve: '800', Crowd__Uses__2420__Seats__Size: '11', Crowd__Uses__2420__Seats__StayMinutes: '6',
    Crowd__Uses__2420__Guests__Size: '90', Crowd__Uses__2420__Guests__StayMinutes: '5',
    // The 20 racers of its top, as V1041 writes them on a portal: without them the day's board holds the real winners alone, and with a
    // player whose day is level the client toasts "no top winners" instead of opening the popup.
    Crowd__Uses__2420__Racers__Size: '20',
  } : {}),
  // Sicbo Super's virtual table, its guests' chat and its virtual top winners (SicboBotOptions.SuperSection). 3407's table as V1010 set
  // it (9 seat names for 6 minutes — the table seats the seven richest of them — and 60 standing guests for 6), read from the
  // configuration so the table is full from the first round; the chat is capped at a minute's worth, raised so a run of minutes hears
  // several lines. 🔴 Not in the same run as sicbodragon-flow: the two would each set Crowd:Reserve.
  ...(SICBOSUPER_FLOW ? {
    Sicbo__Super__Bots__Enabled: 'true', Sicbo__Super__Bots__ChatEnabled: 'true', Sicbo__Super__Bots__ChatPerMinute: '30',
    Sicbo__Super__Bots__VirtualTopEnabled: 'true',
    Crowd__Reserve: '800', Crowd__Uses__3407__Seats__Size: '9', Crowd__Uses__3407__Seats__StayMinutes: '6',
    Crowd__Uses__3407__Guests__Size: '60', Crowd__Uses__3407__Guests__StayMinutes: '6',
    // The 20 racers of its top, as V1010 writes them on a portal: without them the day's board holds the real winners alone, and with a
    // player whose day is level the client toasts "no top winners" instead of opening the popup.
    Crowd__Uses__3407__Racers__Size: '20',
  } : {}),
  // Rồng Hổ's virtual table, its guests' chat and its virtual top winners (RongHoKtekBotOptions). 2507's table as V1076 set it
  // (12 seat names of 12 minutes, of whom the five richest sit, and 120 guests of 10), read from the configuration so the table is
  // full from the first round; its chat is capped by the minute, raised so a run of minutes hears several lines.
  ...(RONGHO3919_FLOW ? {
    RongHo__Ktek__Bots__Enabled: 'true', RongHo__Ktek__Bots__ChatEnabled: 'true', RongHo__Ktek__Bots__ChatPerMinute: '30',
    RongHo__Ktek__Bots__VirtualTopEnabled: 'true',
    Crowd__Reserve: '800', Crowd__Uses__2507__Seats__Size: '12', Crowd__Uses__2507__Seats__StayMinutes: '12',
    Crowd__Uses__2507__Guests__Size: '120', Crowd__Uses__2507__Guests__StayMinutes: '10',
    // The 20 racers of its top, as V1076 writes them on a portal: without them the day's board holds the real winners alone, and
    // with a player whose day is level the client toasts "no top winners" instead of opening the popup.
    Crowd__Uses__2507__Racers__Size: '20',
  } : {}),
  // Xì Dách's guests, their chat and its virtual top winners (XiDachBotOptions): V1125's row of 2422 read from the configuration, so guests sit
  // down with the player's first round.
  ...(XIDACH_FLOW ? {
    XiDach__AutoDrawTo21__Bots__Enabled: 'true', XiDach__AutoDrawTo21__Bots__ChatEnabled: 'true', XiDach__AutoDrawTo21__Bots__ChatPerMinute: '30',
    XiDach__AutoDrawTo21__Bots__VirtualTopEnabled: 'true',
    Crowd__Reserve: '800', Crowd__Uses__2422__Seats__Size: '12', Crowd__Uses__2422__Seats__StayMinutes: '10',
    Crowd__Uses__2422__Racers__Size: '20',
  } : {}),
  ...(BAUCUABONUS_FLOW ? {
    BauCua__Bonus__Bots__Enabled: 'true', BauCua__Bonus__Bots__ChatEnabled: 'true',
    // 300 an hour in the settings (V955): a run watches for minutes, not hours, so its guests talk as much in a minute.
    BauCua__Bonus__Bots__ChatPerHour: '1200',
    // 3012's table as the owner set it (V955), read from the configuration: in a database just migrated every bot settings version
    // begins now, and a name is judged by the version in force when ITS stint began (CrowdNames, up to 20 minutes back) — so a run of
    // minutes would see almost nobody. A configured timeline is the same at every instant, so the table is full from the first round.
    Crowd__Reserve: String(BAUCUABONUS_NAMES), Crowd__Uses__3012__Seats__Size: '14', Crowd__Uses__3012__Seats__StayMinutes: '14',
    Crowd__Uses__3012__Guests__Size: '120', Crowd__Uses__3012__Guests__StayMinutes: '10',
  } : {}),
  // 🔴 No Crowd:Uses or Crowd:Reserve beside BotSettings:Source=Database: a host refuses to start with both (CrowdUses.From). How many
  // guests 610 takes is the bot settings' row of it (V921), and the names are the ones created below.
  ...(HACHONG_FLOW ? { HacHong__Bots__Enabled: 'true', HacHong__Bots__ChatEnabled: 'true' } : {}),
  // As compose.yml: the bot settings are the database's. Without it a host reads none and shows no virtual table, whatever its master says
  // (the masters, <section>__Bots__Enabled, are the run's own environment; names: the worker's create-crowd). A phase whose crowd is in
  // the lines above reads those instead: one source only — a host given both refuses to start (BotSettingsCache).
  ...(BATMON_FLOW || BAUCUABONUS_FLOW || DAOVANG_FLOW || NUMBERGAME_FLOW || LONGTU_FLOW || SICBODRAGON_FLOW || BACCARAT_FLOW
    || SICBOSUPER_FLOW || RONGHO3919_FLOW || XIDACH_FLOW || LOOK_FLOW ? {} : { BotSettings__Source: 'Database' }),
  // Đào Vàng's virtual people: their places come from the configuration here, not from V881's version in the database (which has its own
  // test on real PostgreSQL). A version holds 90 s after it is written and a name is judged by the uses of its own stint, so a database
  // run would show its guests only twenty minutes in: too slow for a flow, and flaky before then. Read once at the host's start, so the
  // game is full of people from the first frame. 40 names of 800 at the peak, 6 minutes each.
  ...(DAOVANG_FLOW ? {
    DaoVang__Bots__Enabled: 'true', Crowd__Reserve: '800',
    Crowd__Uses__607__Guests__Size: '40', Crowd__Uses__607__Guests__StayMinutes: '6',
  } : {}),
  // Long Tu's guests, the same way and for the same reason (V942's version in the database has its own test on real PostgreSQL): 40 names
  // of 800 at the peak, 6 minutes each, and their chat on — without the bot settings a master of its own carries it (LongTuBotOptions).
  ...(LONGTU_FLOW ? {
    LongTu__Bots__Enabled: 'true', LongTu__Bots__ChatEnabled: 'true', Crowd__Reserve: '800',
    Crowd__Uses__612__Guests__Size: '40', Crowd__Uses__612__Guests__StayMinutes: '6',
  } : {}),
  // The guests of Keno 2415 and Tam Hoa 602 while the games are looked at (V1126's and V1130's rows of them, read from the configuration):
  // Keno's board "Cược mới", Tam Hoa's bets, both chats; and the card bots' talk, ten lines a minute at a table (V1132: a line and a half).
  ...(LOOK_FLOW ? {
    CardBots__ChatPerHour: '600',
    Keno__TwentyOfEighty__Bots__Enabled: 'true', TamHoa__Bots__Enabled: 'true', TamHoa__Bots__ChatEnabled: 'true', Crowd__Reserve: '800',
    Crowd__Uses__2415__Guests__Size: '40', Crowd__Uses__2415__Guests__StayMinutes: '10',
    Crowd__Uses__602__Guests__Size: '120', Crowd__Uses__602__Guests__StayMinutes: '10',
  } : {}),
  // As compose.portal.yml: a portal never opens an operator's socket.
  Live__Enabled: 'false',
  NO_COLOR: '1',
};
const appConnection = connection('platform_app', appPassword);
const appEnv = { ...process.env, ...common, ConnectionStrings__Platform: appConnection };

const dll = (project) => path.join(backend, 'src', project, 'bin', 'Debug', 'net10.0', `${project}.dll`);
const children = new Map();
// The card tables: on for a phase that sits at one (Tables:Slot, as a portal's game host holds them), off otherwise as before them. Xóc
// Đĩa's phases need them too: the gen B lobby's 300, 307 and 308 are the card tables' commands, a house game's gid handed to its game.
const TABLES = phases.some((p) => CARD_PHASES.includes(p)) || XOCDIA;
const TABLE_SLOT = '1';
fs.mkdirSync(artifacts, { recursive: true });
let stopping = false;
const stoppedEarly = [];
function start(project, env, label = project) {
  const out = fs.openSync(path.join(artifacts, `${label}.log`), 'a');
  const child = spawn('dotnet', [dll(project)], { env, cwd: path.dirname(dll(project)), stdio: ['ignore', out, out] });
  children.set(label, child);
  child.on('exit', (code) => {
    console.log(`${label} exited ${code}`);
    if (!stopping && !child.stoppedOnPurpose) stoppedEarly.push(`${label} (${code})`);
  });
  return child;
}
async function stop(label) {
  const child = children.get(label);
  if (!child || child.exitCode !== null) return;
  child.stoppedOnPurpose = true;
  const exited = new Promise((resolve) => child.on('exit', resolve));
  child.kill();
  await exited;
}

// ---- The database, stamped with the portal by the migrator (V570).
sql('postgres', `DROP DATABASE IF EXISTS ${DATABASE} WITH (FORCE)`);
sql('postgres', `CREATE DATABASE ${DATABASE}`);
// The migrator logs every command: past spawnSync's default 1 MiB, node kills it halfway (ENOBUFS).
const HOST_OUTPUT_LIMIT = 64 * 1024 * 1024;
const migrated = spawnSync('dotnet', [dll('Platform.Migrator')], {
  encoding: 'utf8',
  maxBuffer: HOST_OUTPUT_LIMIT,
  cwd: path.dirname(dll('Platform.Migrator')),
  env: {
    ...process.env,
    ...common,
    ConnectionStrings__Platform: `Host=${admin.hostname};Port=${admin.port};Database=${DATABASE};Username=${decodeURIComponent(admin.username)};Password=${decodeURIComponent(admin.password)};GSS Encryption Mode=Disable`,
    Database__AppRolePassword: appPassword,
    Database__BackofficeRolePassword: backofficePassword,
  },
});
if (migrated.status !== 0) {
  console.error('the migrator failed', { status: migrated.status, signal: migrated.signal, error: migrated.error?.code }, migrated.stdout.slice(-2000), migrated.stderr.slice(-2000));
  process.exit(1);
}
const stamped = sql(DATABASE, 'SELECT name FROM platform.portal');
if (stamped !== portal) {
  console.error(`FAIL the database is stamped ${JSON.stringify(stamped)}, not ${portal}`);
  process.exit(1);
}

// ---- The flow's player, made as an operator makes one while sign-up is closed.
// e2e + 9 digits: the only names the worker's e2e-transfer moves coins for (HarnessTransfer).
const username = `e2e${crypto.randomInt(100000000, 999999999)}`;
const password = `${crypto.randomBytes(9).toString('base64url').replace(/[^A-Za-z0-9]/g, 'x')}7q`;
const worker = (...args) => spawnSync('dotnet', [dll('Platform.Worker'), ...args], {
  encoding: 'utf8', maxBuffer: HOST_OUTPUT_LIMIT, cwd: path.dirname(dll('Platform.Worker')), env: appEnv,
});
const made = worker('create-account', username, password, `Genb${portal}`, TABLES ? runGame.coins : phases.includes('slot-soak') ? '500000000' : '5000000', '--owner-account');
if (made.status !== 0) {
  console.error(`FAIL create-account (${made.status}): ${(made.stdout ?? '').slice(-400)} ${(made.stderr ?? '').slice(-800)}`);
  process.exit(1);
}
// A table's other seats (cardswire: the second — Poker's: three more, Liêng's, Xì Tố's, Mậu Binh's, Phỏm's, Catte's and Cào Rùa's: two more —;
// cardsplaces: three more; Xóc Đĩa's room: three more), made alike.
const extraName = () => `e2e${crypto.randomInt(100000000, 999999999)}`;
const extraPassword = () => `${crypto.randomBytes(9).toString('base64url').replace(/[^A-Za-z0-9]/g, 'x')}7q`;
const others = [2, 3, 4].map(() => [extraName(), extraPassword()]);
const [[username2, password2], [username3, password3], [username4, password4]] = others;
let switchBefore = null;
if (TABLES) {
  const seats = BOTS_PHASE ? [] : phases.some((p) => FOUR_SEATS.includes(p)) || cardGid === 6 || XOCDIA ? others : others.slice(0, [4, 5, 7, 8, 15, 18].includes(cardGid) ? 2 : 1);
  let made2 = { status: 0 };
  for (const [i, [name, secret]] of seats.entries()) {
    if (made2.status === 0) made2 = worker('create-account', name, secret, `Genb${portal}${i + 2}`, runGame.coins, '--owner-account');
  }
  // Sâm 2002 (V572), Đếm Lá 2001 (V583), Miền Nam 3001 (V584), Poker 6 (V110), Liêng 2005 (V604), Xì Tố 2007 (V607), Mậu Binh 2004 (V580), Phỏm 2008 (V579),
  // Catte 603 (V760), Cào Rùa 604 (V763),
  // Xóc Đĩa 2009 (V585) come in closed: the run's game is opened here on this run's database alone, as an operator opens it — and closed
  // again once the phases are over.
  const gameNote = XOCDIA ? 'genb-local xocdia 2009' : `genb-local gid ${cardGid}`;
  switchBefore = sql(DATABASE, `SELECT open FROM game.game_switch WHERE game_id = ${runGame.book}`);
  const opened = made2.status === 0 ? worker('game-switch', String(runGame.book), 'open', '--by', 'e2e', '--note', gameNote) : made2;
  if (opened.status !== 0) {
    console.error(`FAIL the other players or ${runGame.book}'s switch (${opened.status}): ${(opened.stdout ?? '').slice(-400)} ${(opened.stderr ?? '').slice(-800)}`);
    process.exit(1);
  }
  const books = [...Object.values(CARD_GAMES).map((g) => g.book), XOCDIA_GAME.book];
  const openNow = sql(DATABASE, `SELECT coalesce(string_agg(game_id::text, ',' ORDER BY game_id), '') FROM game.game_switch WHERE open AND game_id IN (${books.join(', ')})`);
  if (openNow !== String(runGame.book)) {
    console.error(`FAIL of the games ${books.join(', ')} the run's database has open ${openNow || 'none'}, not ${runGame.book} alone`);
    process.exit(1);
  }
  console.log(`ok   of the games ${books.join(', ')} the run's database has ${runGame.book}'s switch open alone`);
}
if (BOTS_PHASE || LOOK_FLOW) {
  // The card bots' reserve, made as an operator makes it (docs/THIET-KE-BOT-GAME-BAI.md §4.4): wallets of different sums, each enough for
  // a buy-in at the least stake; the game host reads them as it starts.
  const bots = worker('create-bots', String(CARD_BOTS), '20000000', '50000000');
  const counted = bots.status === 0 ? sql(DATABASE, 'SELECT count(*) FROM identity.player WHERE kind = 2') : '';
  console.log(`${bots.status === 0 && counted === String(CARD_BOTS) ? 'ok  ' : 'FAIL'} create-bots ${CARD_BOTS}: ${counted || '-'} bots on the run's database ${(bots.stdout ?? '').trim().slice(0, 200)}`);
  if (bots.status !== 0 || counted !== String(CARD_BOTS)) process.exit(1);
}

if (BATMON_FLOW || HACHONG_FLOW || DAOVANG_FLOW || NUMBERGAME_FLOW || LONGTU_FLOW || SICBODRAGON_FLOW || BACCARAT_FLOW || SICBOSUPER_FLOW
  || RONGHO3919_FLOW || XIDACH_FLOW || LOOK_FLOW || BAUCUAMINI_FLOW || PLINKO_FLOW || SLOT_POPS_FLOW) {
  // The names the game's guests are drawn from, read by the game host as it starts. A name holds a place by its own share of the
  // settings' RESERVE (CrowdNames.Shows), which the bot settings fix at 25,000 whatever the crowd really is, so a game shows its
  // share of 25,000 — fewer names, fewer guests. 610 asks for 800 of 24,750 (V921), about 3 %: with the production crowd its felt
  // holds some two hundred of a busy hour, with 4,000 names some thirty. The flow of Hắc Hồng therefore makes the whole crowd.
  // 🔴 And a name is judged by the settings in force when ITS 20-minute stint began (CrowdNames, "the places a name is judged by"),
  // so a game whose row a migration has just added fills over the twenty minutes after that version takes effect, not at once.
  // 2407 asks for its 13 seats and 90 guests of a reserve of 800 (above): with the two equal a place shows about its Size, and
  // 2420 asks for its 11 and 90 of the same reserve.
  // 2507 asks for its 12 seats and 120 guests of the same 800; 2422 for its 12 seat names, of whom two sit beside a lone player.
  // A ranking takes its twenty from however many there are (CrowdTop): 4012's own top and 608's board and pops need no more, nor do the
  // cc30 slots' pops.
  const CROWD = HACHONG_FLOW ? '25000' : '800';  // 609 asks for its 800 of a reserve of 800 (above): a room of about 120 by the hour's fullness.
  const names = worker('create-crowd', CROWD);
  console.log(`${names.status === 0 ? 'ok  ' : 'FAIL'} create-crowd ${CROWD} ${(names.stdout ?? '').trim().slice(0, 200)}`);
  if (names.status !== 0) process.exit(1);
}

if (BAUCUABONUS_FLOW) {
  // As many names as the reserve above: with the two equal a place shows about its Size — 3012's 14 seats and, by the hour its day
  // gives, up to 120 standing guests. Read by the game host as it starts.
  const names = worker('create-crowd', String(BAUCUABONUS_NAMES));
  console.log(`${names.status === 0 ? 'ok  ' : 'FAIL'} create-crowd ${BAUCUABONUS_NAMES} ${(names.stdout ?? '').trim().slice(0, 200)}`);
  if (names.status !== 0) process.exit(1);
}

// ---- The door (deploy/portal/Caddyfile, its game site :8080), read from the file itself.
const caddyfile = fs.readFileSync(path.join(here, '..', 'deploy', 'portal', 'Caddyfile'), 'utf8').replace(/\r\n/g, '\n');
const siteBlock = (() => {
  const from = caddyfile.indexOf('http://:8080 {');
  const to = caddyfile.indexOf('\nhttp://:8081 {');
  if (from < 0 || to < from) throw new Error('deploy/portal/Caddyfile: no http://:8080 site before the :8081 one');
  return caddyfile.slice(from, to);
})();
// Every route the door proxies, in the file's own order: `@name path …`, then its `handle @name` — to the api (the file's own `upstream`
// snippet) or to the game host, a `rewrite * /prefix{uri}` put before the path, a header of its own over the site's (the picture in the Live
// tables' TV has its own policy). A game's own routes need no word here.
const onSite = (value) => value.replaceAll('{$PLATFORM_SITE_HOST}', `${SITE_HOST}:${SITE_PORT}`);
const ROUTES = [...siteBlock.split('\n').filter((line) => !/^\s*(#|$)/.test(line)).join('\n')
  .matchAll(/^\t@(\w+) path (.+)\n\thandle @\1 \{\n([\s\S]*?)^\t\}$/gm)].map(([, name, paths, body]) => ({
  name,
  paths: paths.trim().split(/\s+/),
  port: body.includes('import upstream api:8080') ? API_PORT : /^\s*name gamehost$/m.test(body) ? HOST_PORT : 0,
  prefix: /^\s*rewrite \* (\S+)\{uri\}$/m.exec(body)?.[1] ?? '',
  headers: Object.fromEntries([...body.matchAll(/^\s*header ([A-Za-z-]+) "(.*)"$/gm)].map(([, header, value]) => [header, onSite(value)])),
}));
const handled = siteBlock.match(/^\thandle @\w+/gm) ?? [];
const unread = ['publicHealth', 'genbRest', 'genbSockets', 'genbFish'].filter((name) => !ROUTES.some((route) => route.name === name));
if (ROUTES.length !== handled.length || ROUTES.some((route) => route.port === 0) || unread.length > 0) {
  throw new Error(`deploy/portal/Caddyfile: ${ROUTES.length} of ${handled.length} routes read (${ROUTES.map((r) => `${r.name}:${r.port}`).join(', ')}; missing ${unread.join(', ') || 'none'})`);
}
// Caddy's path matcher: exact, or a prefix when the pattern ends in *.
const matches = (patterns, pathname) => patterns.some((p) => (p.endsWith('*') ? pathname.startsWith(p.slice(0, -1)) : pathname === p));
const routeOf = (pathname) => ROUTES.find((route) => matches(route.paths, pathname));
const DOOR_HEADERS = (() => {
  const from = siteBlock.indexOf('\theader {\n');
  const to = siteBlock.indexOf('\n\t}', from);
  if (from < 0 || to < 0) throw new Error('deploy/portal/Caddyfile: no header block in the :8080 site');
  const headers = {};
  for (const line of siteBlock.slice(from + '\theader {\n'.length, to).split('\n')) {
    const m = /^\s*([A-Za-z-]+)\s+"(.*)"\s*$/.exec(line);
    if (m) headers[m[1]] = onSite(m[2]);
  }
  if (!headers['Content-Security-Policy']?.includes(`wss://${SITE_HOST}:${SITE_PORT}`)) throw new Error('the door\'s CSP names no wss origin of the site');
  return headers;
})();
if (!siteBlock.includes('header Cache-Control "no-cache"')) throw new Error('deploy/portal/Caddyfile: the release is no longer served no-cache');

const TYPES = {
  '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.json': 'application/json', '.css': 'text/css; charset=utf-8',
  '.png': 'image/png', '.jpg': 'image/jpeg', '.jpeg': 'image/jpeg', '.webp': 'image/webp', '.gif': 'image/gif', '.svg': 'image/svg+xml',
  '.ico': 'image/x-icon', '.wasm': 'application/wasm', '.bin': 'application/octet-stream', '.txt': 'text/plain; charset=utf-8', '.mp3': 'audio/mpeg',
  '.ogg': 'audio/ogg', '.wav': 'audio/wav', '.mp4': 'video/mp4', '.ttf': 'font/ttf', '.otf': 'font/otf', '.woff': 'font/woff', '.woff2': 'font/woff2',
};
const key = path.join(artifacts, 'site.key');
const certificate = path.join(artifacts, 'site.crt');
const cert = spawnSync(process.env.E2E_OPENSSL ?? 'openssl', ['req', '-x509', '-newkey', 'rsa:2048', '-nodes', '-days', '2', '-subj', `/CN=${SITE_HOST}`, '-addext', `subjectAltName=DNS:${SITE_HOST},IP:127.0.0.1`, '-keyout', key, '-out', certificate], { encoding: 'utf8' });
if (cert.status !== 0) throw new Error(`openssl: ${cert.stderr}`);

const proxyTo = ({ port, prefix, headers: own }, request, response) => {
  // As the door hands its upstreams the browser's address alone, behind Sunwin's Caddy that terminated TLS.
  const headers = { ...request.headers, 'x-forwarded-for': '127.0.0.1', 'x-forwarded-proto': 'https' };
  const proxied = http.request({ host: '127.0.0.1', port, path: `${prefix}${request.url}`, method: request.method, headers }, (answer) => {
    response.writeHead(answer.statusCode, { ...answer.headers, ...DOOR_HEADERS, ...own });
    answer.pipe(response);
  });
  // The upstream gone before it answered: 502, as the door's. Gone mid-answer (the api restarted between phases with a request in
  // flight): the head is out, so the browser's connection is cut, as a proxy's must be.
  proxied.on('error', () => {
    if (response.headersSent) {
      response.destroy();
      return;
    }
    response.writeHead(502, DOOR_HEADERS);
    response.end();
  });
  request.pipe(proxied);
};
const root = path.resolve(clientRoot);
const site = https.createServer({ key: fs.readFileSync(key), cert: fs.readFileSync(certificate) }, (request, response) => {
  const pathname = new URL(request.url, 'http://x').pathname;
  const route = routeOf(pathname);
  if (route) {
    proxyTo(route, request, response);
    return;
  }
  // Any other path: the release's files (the door's last handle), no-cache.
  let decoded;
  try {
    decoded = decodeURIComponent(pathname);
  } catch {
    response.writeHead(400, DOOR_HEADERS);
    response.end();
    return;
  }
  let file = path.resolve(root, `.${decoded}`);
  if (file !== root && !file.startsWith(root + path.sep)) {
    response.writeHead(403, DOOR_HEADERS);
    response.end();
    return;
  }
  if (fs.existsSync(file) && fs.statSync(file).isDirectory()) file = path.join(file, 'index.html');
  fs.readFile(file, (error, body) => {
    if (error) {
      response.writeHead(404, DOOR_HEADERS);
      response.end();
      return;
    }
    response.writeHead(200, { ...DOOR_HEADERS, 'content-type': TYPES[path.extname(file).toLowerCase()] ?? 'application/octet-stream', 'cache-control': 'no-cache' });
    response.end(body);
  });
});
site.on('upgrade', (request, socket, head) => {
  const pathname = new URL(request.url, 'http://x').pathname;
  const route = routeOf(pathname);
  if (route?.port !== HOST_PORT) {
    socket.end('HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\n\r\n');
    return;
  }
  const upstream = net.connect(HOST_PORT, '127.0.0.1', () => {
    const headers = { ...request.headers, 'x-forwarded-for': '127.0.0.1', 'x-forwarded-proto': 'https' };
    upstream.write(`${request.method} ${route.prefix}${request.url} HTTP/1.1\r\n${Object.entries(headers).map(([k, v]) => `${k}: ${v}`).join('\r\n')}\r\n\r\n`);
    upstream.write(head);
    socket.pipe(upstream);
    upstream.pipe(socket);
  });
  upstream.on('error', () => socket.destroy());
  socket.on('error', () => upstream.destroy());
});
await new Promise((resolve) => site.listen(SITE_PORT, '127.0.0.1', resolve));

async function ready(port, pathname) {
  for (let i = 0; i < 240; i++) {
    const code = await new Promise((resolve) => {
      const ask = http.get({ host: '127.0.0.1', port, path: pathname, timeout: 2_000 }, (answer) => {
        answer.resume();
        resolve(answer.statusCode);
      });
      ask.on('error', () => resolve(0));
      ask.on('timeout', () => {
        ask.destroy();
        resolve(0);
      });
    });
    if (code === 200) return true;
    await new Promise((resolve) => setTimeout(resolve, 500));
  }
  return false;
}

// Bắn Cá 2400 comes in closed: opened here on this run's own database alone, as an operator opens it — and closed again once the phases
// are over.
let fishSwitchBefore = null;
if (FISH) {
  fishSwitchBefore = sql(DATABASE, 'SELECT open FROM game.game_switch WHERE game_id = 2400');
  const opened = worker('game-switch', '2400', 'open', '--by', 'e2e', '--note', 'genb-local fish');
  if (opened.status !== 0) {
    console.error(`FAIL 2400's switch (${opened.status}): ${(opened.stdout ?? '').slice(-400)} ${(opened.stderr ?? '').slice(-800)}`);
    process.exit(1);
  }
}

// ---- The hosts. The game host sweeps its logins every 2 s (production: 30 s), so a login ended in the database reaches its sockets
// (code 105) within the flow's wait; nothing else differs from a portal's stack.
// The players' authenticators are sealed with a key of this run alone (Identity:TotpKey, optional in production: docs/cong/go88/
// HOP-DONG-DANG-NHAP.md §2.10) — never written anywhere but these processes, as the admin host's own key is.
const TOTP_KEY = crypto.randomBytes(32).toString('hex');
const apiEnv = (open) => ({
  ...appEnv, ASPNETCORE_URLS: `http://127.0.0.1:${API_PORT}`, Identity__RegistrationOpen: open ? 'true' : 'false', Identity__TotpKey: TOTP_KEY,
});
start('Platform.GameHost', {
  ...appEnv, ASPNETCORE_URLS: `http://127.0.0.1:${HOST_PORT}`, Identity__RegistrationOpen: 'false', Realtime__SweepSeconds: '2', ...(TABLES || LOOK_FLOW ? { Tables__Slot: TABLE_SLOT } : {}),
});
start('Platform.Worker', { ...appEnv, ASPNETCORE_URLS: `http://127.0.0.1:${WORKER_PORT}`, Identity__RegistrationOpen: 'false' });

// ---- The admin host, as the portal (its games' pages: /api/admin/portal-games): its own role, a TOTP key and an admin made for this run
// alone, never written anywhere but this process. Sign-up closed: the levers' lab gate.
const adminUser = 'txmd5admin';
const adminPassword = crypto.randomBytes(18).toString('base64url');
let otpauth = '';
let adminSite = null;
if (ADMIN) {
  const webroot = path.join(backend, 'src', 'Platform.Admin', 'web', 'dist');
  if (phases.some((p) => ADMIN_PHASES.includes(p)) && !fs.existsSync(path.join(webroot, 'index.html'))) throw new Error(`no admin SPA at ${webroot}: npm run build there first`);
  const adminEnv = {
    ...process.env,
    ...common,
    ConnectionStrings__Platform: connection('backoffice_app', backofficePassword),
    Admin__TotpKey: crypto.randomBytes(32).toString('hex'),
    Identity__RegistrationOpen: 'false',
    ASPNETCORE_WEBROOT: webroot,
  };
  const bootstrapped = spawnSync('dotnet', [dll('Platform.Admin'), '--bootstrap-admin', adminUser, 'TXMD5 Admin'], {
    input: `${adminPassword}\n`, encoding: 'utf8', cwd: path.dirname(dll('Platform.Admin')), env: adminEnv, maxBuffer: HOST_OUTPUT_LIMIT,
  });
  otpauth = (bootstrapped.stdout ?? '').split(/\r?\n/).find((line) => line.startsWith('otpauth://')) ?? '';
  if (bootstrapped.status !== 0 || !otpauth) throw new Error(`the admin bootstrap failed (${bootstrapped.status}): ${(bootstrapped.stderr ?? '').slice(-800)}`);
  start('Platform.Admin', { ...adminEnv, ASPNETCORE_URLS: `http://127.0.0.1:${ADMIN_PORT}` });
  // The admin's own origin, as Caddy gives it one on the VPS: every path to the admin host, told it came over https.
  adminSite = https.createServer({ key: fs.readFileSync(key), cert: fs.readFileSync(certificate) }, (request, response) => {
    const proxied = http.request(
      { host: '127.0.0.1', port: ADMIN_PORT, path: request.url, method: request.method, headers: { ...request.headers, 'x-forwarded-proto': 'https', 'x-forwarded-for': '127.0.0.1' } },
      (answer) => {
        response.writeHead(answer.statusCode, answer.headers);
        answer.pipe(response);
      });
    proxied.on('error', () => {
      response.writeHead(502);
      response.end();
    });
    request.pipe(proxied);
  });
  await new Promise((resolve) => adminSite.listen(ADMIN_SITE_PORT, '127.0.0.1', resolve));
}

let code = 0;
if (!await ready(HOST_PORT, '/health/live') || !await ready(WORKER_PORT, '/health/live') || (ADMIN && !await ready(ADMIN_PORT, '/health/live'))) {
  console.error(`FAIL a host did not come up: see ${artifacts}`);
  code = 1;
}
// The slot made to serve, as the deploy makes the colour it starts serve (deploy/scripts, tables-switch): until then no pool takes a seat.
// The host claims its slot as it starts; the switch is refused until it has, so it is asked again for a while.
if (code === 0 && (TABLES || LOOK_FLOW)) {
  let switched = null;
  for (let i = 0; i < 60 && switched?.status !== 0; i++) {
    if (i > 0) await new Promise((resolve) => setTimeout(resolve, 1_000));
    switched = worker('tables-switch', '--to', TABLE_SLOT, '--limit', '0', '--by', 'e2e');
  }
  console.log(`${switched.status === 0 ? 'ok  ' : 'FAIL'} tables-switch to slot ${TABLE_SLOT}: ${(switched.stdout ?? '').trim().slice(0, 300)}`);
  if (switched.status !== 0) code = 1;
}
for (const phase of code === 0 ? phases : []) {
  const open = phase === 'open';
  await stop('api');
  // captcha-colour wants the second kind every time: the share is the api's own setting, so the api is started again for that phase
  // alone (deploy writes 50; the code's default, with no key, is 0).
  start('Platform.Api', {
    ...apiEnv(open),
    ...(FISH_PHASES.includes(phase) ? { Platform__PublicOrigin: FISH_ORIGIN } : {}),
    ...(phase === 'captcha-colour' ? { Identity__CaptchaColourShare: '100' } : {}),
  }, 'api');
  if (!await ready(API_PORT, '/health/live')) {
    console.error(`FAIL the api did not come up (${phase}): see ${artifacts}`);
    code = 1;
    break;
  }
  console.log(phase === 'closed' || phase === 'open'
    ? `---- ${portal}: the flow with sign-up ${phase}`
    : {
      cardswire: `---- ${portal}: ${{ 2: 'a round of Sâm', 6: 'a round of Poker 6', 5: 'a round of Liêng 2005', 7: 'two rounds of Xì Tố 2007', 4: 'a round of Mậu Binh 2004', 8: 'rounds of Phỏm 2008', 18: 'rounds of Catte 603, one an instant win the admin set', 15: 'two rounds of Cào Rùa 604, one J♥ Q♥ K♥ the admin set' }[cardGid] ?? `rounds of ${cardGame.book}`} at a card table without a browser`,
      cards: `---- ${portal}: a round of ${{ 2: 'Sâm', 6: 'Poker 6' }[cardGid] ?? cardGame.book} through the page`,
      cardsplaces: `---- ${portal}: four seats of 3001 without a browser, places and knock-outs counted`,
      cards4: `---- ${portal}: a table of four of 3001 made and played through the page, three seats on node's sockets`,
      fish: `---- ${portal}: Bắn Cá through Sunwin's Caddy and the portal's door`,
      fish4: `---- ${portal}: Bắn Cá's room 4, its gods, their items and an admin's order, through Sunwin's Caddy and the portal's door`,
      'xocdia-wire': `---- ${portal}: a round of Xóc Đĩa 2009 (gid 9) at a house room without a browser, its result set by the run's admin`,
      'xocdia-measure': `---- ${portal}: Xóc Đĩa 2009 measured in a browser (tile → list → room), Bầu Cua 2012 beside it`,
      'batmon-wire': `---- ${portal}: a round of Bát Môn 601 (the client's vgmn_99) without a browser, its result set by the run's admin`,
      'batmon-flow': `---- ${portal}: Bát Môn 601 through the page, its guests on`,
      'baucuabonus-flow': `---- ${portal}: Bầu Cua Bonus 3012 through the page, its table's guests on`,
      'lode-flow': `---- ${portal}: Lô Đề 302 (the client's vgld_1005) through the page: every region's tabs, a ticket, both histories`,
      'tamhoa-wire': `---- ${portal}: a round of Tam Hoa 602 (the client's vgmn_89) without a browser, its result set by the run's admin`,
      'hachong-wire': `---- ${portal}: a round of Hắc Hồng 610 (the client's vgmn_88) without a browser, on the cards it drew`,
      'hachong-flow': `---- ${portal}: Hắc Hồng 610 through the page, its virtual table and chat on`,
      'plinko-flow': `---- ${portal}: Plinko 608 (the client's vgs_270) through the page: a won "Thu Van May", its mini game, and two spins the operator ordered`,
      'daovang-flow': `---- ${portal}: Đào Vàng 607 (the client's vgmn_230) through the page: a win, a bomb, the socket dropped, out and in again`,
      'russianroulette-wire': `---- ${portal}: a round of Cò Quay Nga 611 (the client's vgmn_98) without a browser, on the result it drew`,
      'longtu-wire': `---- ${portal}: a round of Long Tu 612 (the client's vgmn_203) without a browser, on the cards it drew`,
      'longtu-flow': `---- ${portal}: Long Tu 612 (the client's vgmn_203) through the page: in from the tile, a bet, the result, out and in again`,
      'russianroulette-flow': `---- ${portal}: Cò Quay Nga 611 through the page: the tile, two gates tapped, the show, the balance, the bet history`,
      cardsbots: `---- ${portal}: bots beside a player at a table of ${cardGame.book} without a browser (${CARD_BOTS} bots made)`,
      'tayduky-flow': `---- ${portal}: Tây Du Ký 606 (the client's vgs_218) through the page: its rooms, a win, a loss, the gift round, out and in again`,
      'meotailoc-flow': `---- ${portal}: Mèo Tài Lộc 605 through the page — a winning round, a losing one, out to the lobby and in again`,
      'minislot-admin': `---- ${portal}: Tây Du Ký 606 on the admin's Mini Slot page: its jackpots, a grid and a pop ordered, the switches, auto thua`,
      'witcher-flow': `---- ${portal}: The Witcher 620 (the client's kts_9985) through the page: the join, spins, the free game, a jackpot, both histories`,
      'ngulong-flow': `---- ${portal}: Ngũ Long 627 (the client's kts_9987) through the page: three keyed jackpots, spins, a dragon picked for the free game, a jackpot, both histories`,
      'baucuamini-flow': `---- ${portal}: Bầu Cua Mini 4012 (the client's ktmn_5998) through the page: the join, a round won, a round lost, out and back in`,
      'sontinhthuytinh-flow': `---- ${portal}: Sơn Tinh Thuỷ Tinh 625 (the client's kts_9999) through the page: the join, spins, the free game, the mini game left mid-way and resumed, a jackpot, both histories`,
      'pitchrhythm-flow': `---- ${portal}: Nhịp Điệu Sân Cỏ 631 (the client's kts_9710) through the page: the join, spins, a free round left and resumed, a jackpot, both histories`,
      'aztec-soak': `---- ${portal}: Kho Báu Aztec 635 played long: sixty rounds the server draws with NO order of an operator's, three of them bought, two of them left in the middle and walked back into; of every round: no "[C6_AZTEC] Skip", nothing thrown, no answer of 400 or worse, and the wallet on the screen = the round in the books = the ledger`,
      'aztec-flow': `---- ${portal}: Kho Báu Aztec 635 (the client's gps_aztec, the C6 door: plain REST and a Centrifuge socket) through the page: the socket up, the tile, a spin that pays nothing as ordered, one that cascades, a free round left and resumed, the feature buy, an answer lost and said again under the same spin_id, an empty wallet, the bet history`,
      'khunglong-flow': `---- ${portal}: Khủng Long 633 (the client's kts_9809) through the page: no pool and no line on the jackpot board, the join, spins with their cascades, a free round left and resumed, the BUY button pressed, the bet history`,
      'cleopatra-flow': `---- ${portal}: Bí Mật Cleopatra 630 (the client's kts_9988) through the page: the join, spins, the free game left and resumed, the bonus board, a jackpot, a win gambled and taken, both histories`,
      'cc30slot-admin-cleopatra': `---- ${portal}: Bí Mật Cleopatra 630 on the cc30 slot family's admin page: its five pools, the four orders it takes, one laid and cancelled, auto thua`,
      'tulinh-flow': `---- ${portal}: Kho Báu Tứ Linh 628 (the client's kts_9991) through the page: the join, spins, the choice of free games, TOP UP played, a FREE GAME left and resumed, the golden bowl's GRAND, both histories`,
      'thongo-flow': `---- ${portal}: Thỏ Ngố 632 (the client's kts_9697) through the page: four keyed jackpots, the join, spins, a free round the page was stopped inside and resumed, every pop of one round, both histories`,
      'guardianlions-flow': `---- ${portal}: Sư Tử Hộ Vệ 634 (the client's kts_9775) through the page: four keyed jackpots of thirteen pools, the join, every part of the game on screen, spins, a free round stopped inside and resumed, the Buy Feature bought, the GRAND, both histories`,
      'ngokhong-flow': `---- ${portal}: Hắc Thoại Ngộ Không 621 (the client's kts_9831) through the page: eleven keyed jackpots, the short dialect, spins, the free game with its respins, the GRAND, both histories`,
      'cunghyphattai-flow': `---- ${portal}: Cung Hỷ Phát Tài 629 (the client's kts_9968) through the page: twenty-four pools, spins, the bar's credits, a free round left and resumed, the wheel owed and resumed, the GRAND, both histories`,
      'linhchau-flow': `---- ${portal}: Linh Châu Ất Tỵ 623 (the client's kts_9848) through the page: four keyed jackpots of ten pools, the short dialect, spins, the eight-spin free round left and resumed, the GRAND inside it, both histories`,
      'sacxuanchotet-flow': `---- ${portal}: Sắc Xuân Chợ Tết 622 (the client's kts_9906) through the page: seven keyed jackpots, the diamond of six reels paid from both ends, the cat and the tiger, the free game, the GRAND, both histories`,
      'sicbodragon-flow': `---- ${portal}: Sicbo Dragon 2407 (the client's ktrng_3998) through the page: the table on screen from the tile, a round won on Tài and one lost, the commitment, the chat, the popups, out to the lobby and back in`,
      'baccarat-flow': `---- ${portal}: Baccarat 2420 (the client's ktrng_3997) through the page: the table on screen from the tile, a round won on Cái and one lost, the coup against the books, the chat, the popups, out to the lobby and back in`,
      'sicbosuper-flow': `---- ${portal}: Sicbo Super 3407 (the client's ktrng_3932, the SHORT dialect) through the page: the table on screen from the tile, a round won on Tài by a tap on the board and one lost, the commitment, Tụ Phú Quý, the chat, the popups, out to the lobby and back in`,
      'rongho3919-flow': `---- ${portal}: Rồng Hổ 2507 (the client's ktrng_3919) through the page: the table on screen from the tile, a round won on Rồng and one lost, a round opened from its own md5, the chat, the popups, out to the lobby and back in`,
      'xidach-flow': `---- ${portal}: Xì Dách 2422 (the client's ktc_7994) through the page: its room, a seat, hands bet, drawn and stood by taps, a double loss, chống non, the page loaded again with cards in hand, a leave registered, the popups, sent away`,
      'reenter-flow': `---- ${portal}: every Ktek game with a scene of its own, through the page: in from its tile, out through its back button, in again, out again`,
      'look-flow': `---- ${portal}: the games no browser had opened, each from its tile and stood at: sockets, errors, refusals, pictures`,
      'numbergame-flow': `---- ${portal}: Number Game 609 (the client's vgnb_1002) through the page: its six tables, a round ordered, a win, a loss, both histories, its chat and Lô Đề Siêu Tốc's`,
      'totp-flow': `---- ${portal}: the player's authenticator through the page: its QR under the door's CSP, activated, asked for at the login`,
      'minislot-admin-meo': `---- ${portal}: Mèo Tài Lộc 605 on the admin's Mini Slot page: its jackpots, a grid and a pop ordered, the switches, auto thua`,
      'captcha-colour': `---- ${portal}: the colour captcha through the page: its label above the image at the login and at the sign-up, answered`,
      'plinko-admin': `---- ${portal}: Plinko 608 on its admin page: its five jackpots, an order of bins, a pop ordered at one bet level, the switch, auto thua`,
      'cc30slot-admin': `---- ${portal}: The Witcher 620 on the cc30 slot family's admin page: its one pool, the orders it takes, one laid and cancelled, auto thua`,
      'ankhe-flow': `---- ${portal}: Ăn Khế Trả Vàng 624 (the client's kts_9998) through the page: the join with twenty pools, spins, the free game's bird, the mini game's coins, a jackpot, both histories`,
      'cc30slot-admin-ankhe': `---- ${portal}: Ăn Khế Trả Vàng 624 on the cc30 slot family's admin page: its twenty pools, the seven orders it takes, one laid and cancelled, auto thua`,
      'sicbosuper-admin': `---- ${portal}: Sicbo Super 3407 on its own chỉnh cầu page: the 52 gates, its own dice from ktek_rng_3932, no toad, auto thua, and the four pictures`,
    }[phase]
      ?? `---- ${portal}: ${SCRIPTS[phase]}`);
  // The fish phase's site: the two Caddy tiers in Docker, the release's /app-config.json given IPMaster1 when it has none (the client
  // lane's B5.3 writes it into the release; until then the run's own file stands in for it, there alone) — never with E2E_FISH_RELEASED,
  // where a release without it is D-IPM, red, and the flow still runs to show what a player then sees.
  let front = null;
  if (FISH_PHASES.includes(phase)) {
    const released = JSON.parse(fs.readFileSync(path.join(clientRoot, 'app-config.json'), 'utf8'));
    if (FISH_RELEASED) {
      const named = released.IPMaster1 === FISH_IP_MASTER;
      console.log(`${named ? 'ok  ' : 'FAIL'} D-IPM: the release's /app-config.json names IPMaster1 "${FISH_IP_MASTER}" — it has ${JSON.stringify(released.IPMaster1 ?? null)}`);
      if (!named) code = 1;
    }
    const appConfig = !FISH_RELEASED && released.IPMaster1 === undefined ? { ...released, IPMaster1: FISH_IP_MASTER } : null;
    try {
      front = await startFront({ portal, port: FISH_SITE_PORT, clientRoot, appConfig, apiPort: API_PORT, hostPort: HOST_PORT, artifacts });
      if (front.origin !== FISH_ORIGIN) throw new Error(`the front serves ${front.origin}, the api names ${FISH_ORIGIN}`);
      console.log(`ok   the front: ${front.origin} (edge certificates: ${front.issuers.join(', ')}; /app-config.json ${appConfig ? 'given IPMaster1 "/ws/banca"' : 'the release\'s own'})`);
    } catch (error) {
      console.error(`FAIL the front: ${String(error.message ?? error).slice(0, 800)}`);
      const left = stopFront();
      if (left.containers.length || left.networks.length) console.error(`FAIL the front left ${JSON.stringify(left)}`);
      code = 1;
      break;
    }
  }
  const flow = spawn('node', [path.join(here, SCRIPTS[phase])], {
    stdio: 'inherit',
    cwd: here,
    env: {
      ...process.env,
      // The site's throwaway certificate, trusted by node's own fetch and WebSocket (genb-wire.mjs); the browser ignores it (its context).
      NODE_EXTRA_CA_CERTS: certificate,
      BASE_URL: front ? `${front.origin}/` : `${SITE}/`,
      // The browser maps the site's name to the address (genb-flow.mjs); node connects to the address with the site's Origin (genb-wire.mjs).
      E2E_SITE_ADDRESS: front ? `https://127.0.0.1:${FISH_SITE_PORT}` : SITE_ADDRESS,
      E2E_CLIENT_COMMIT: buildInfo.commit ?? '',
      E2E_CLIENT_TABLE: clientTable.sha256,
      E2E_CLIENT_ROLE: clientRole,
      E2E_CARD_GID: String(cardGid),
      E2E_PHASE: phase,
      E2E_PORTAL: portal,
      E2E_PROFILE_PATH: PROFILE_PATHS[portal],
      E2E_PG: adminAt(DATABASE),
      E2E_PSQL: psql,
      E2E_USERNAME: username,
      E2E_PASSWORD: password,
      E2E_USERNAME2: username2,
      E2E_PASSWORD2: password2,
      E2E_USERNAME3: username3,
      E2E_PASSWORD3: password3,
      E2E_USERNAME4: username4,
      E2E_PASSWORD4: password4,
      E2E_ARTIFACTS_DIR: artifacts,
      E2E_WORKER_DLL: dll('Platform.Worker'),
      E2E_APP_CONNECTION: appConnection,
      ...(phase === 'totp-flow' ? { E2E_TOTP_KEY: TOTP_KEY } : {}),
      // One script drives both big slots' levers; the phase says which (minislot-admin.mjs GAMES).
      ...(phase === 'minislot-admin-meo' ? { E2E_MINISLOT_GAME: '605' } : {}),
      // One script holds both of Kho Báu Aztec's phases: the flow walks each part of the game once, the soak plays sixty
      // rounds in a row with no order of an operator's (genb-aztec-flow.mjs, soakRun).
      ...(phase === 'aztec-soak' ? { E2E_AZTEC_SOAK: '1' } : {}),
      // One script drives every cc30 slot's admin page; the phase says which version (cc30slot-admin.mjs VERSIONS).
      ...(phase === 'cc30slot-admin-ankhe' ? { E2E_CC30_GAME: '624' } : {}),
      ...(phase === 'cc30slot-admin-cleopatra' ? { E2E_CC30_GAME: '630' } : {}),
      ...(ADMIN_PHASES.includes(phase) || (phase === 'cardswire' && ADMIN) || phase === 'xocdia-wire' || phase === 'batmon-wire' || phase === 'tamhoa-wire'
        || phase === 'cardsbots'
        ? { E2E_ADMIN_URL: `https://127.0.0.1:${ADMIN_SITE_PORT}/`, E2E_ADMIN_USER: adminUser, E2E_ADMIN_PASSWORD: adminPassword, E2E_ADMIN_OTPAUTH: otpauth }
        : {}),
    },
  });
  const flowCode = await new Promise((resolve) => flow.on('exit', resolve));
  if (flowCode !== 0) code = 1;
  if (front) {
    const left = stopFront();
    const clean = left.containers.length === 0 && left.networks.length === 0;
    console.log(`${clean ? 'ok  ' : 'FAIL'} the front removed: ${JSON.stringify(left)}`);
    if (!clean) code = 1;
  }
}

if (process.env.E2E_KEEP !== '1') {
  // The hosts go first: their pools keep what they opened (a game host's loops hold some 55 of a test container's 100 connections),
  // and the reconciliation, a process of its own, then found no slot (53300) once in a while.
  stopping = true;
  for (const label of [...children.keys()]) await stop(label);
}
if (TABLES && process.env.E2E_KEEP !== '1') {
  // The game's switch as it came in: closed (an operator's command, as it was opened), read back from the database. A run that keeps
  // its hosts (E2E_KEEP) keeps the game open for them.
  const closed = worker('game-switch', String(runGame.book), 'close', '--by', 'e2e', '--note', `${XOCDIA ? 'genb-local xocdia 2009' : `genb-local gid ${cardGid}`} over`);
  const after = sql(DATABASE, `SELECT open FROM game.game_switch WHERE game_id = ${runGame.book}`);
  const back = closed.status === 0 && switchBefore === 'f' && after === 'f';
  console.log(`${back ? 'ok  ' : 'FAIL'} ${runGame.book}'s switch closed again, as it came in: before ${switchBefore}, after ${after}`);
  if (!back) code = 1;
}
if (FISH && process.env.E2E_KEEP !== '1') {
  const closed = worker('game-switch', '2400', 'close', '--by', 'e2e', '--note', 'genb-local fish over');
  const after = sql(DATABASE, 'SELECT open FROM game.game_switch WHERE game_id = 2400');
  const back = closed.status === 0 && fishSwitchBefore === 'f' && after === 'f';
  console.log(`${back ? 'ok  ' : 'FAIL'} 2400's switch closed again, as it came in: before ${fishSwitchBefore}, after ${after}`);
  if (!back) code = 1;
}
if (code === 0 || phases.length > 0) {
  // The runs kept (report.reconcile_run), counted while nothing else writes them: with E2E_KEEP the worker's job runs on, uncounted.
  const keptRuns = () => Number(sql(DATABASE, 'SELECT count(*) FROM report.reconcile_run'));
  const keptBefore = process.env.E2E_KEEP === '1' ? null : keptRuns();
  // The books, as the worker's job reads them.
  const reconciled = spawnSync('dotnet', [dll('Platform.Worker'), 'reconcile'], { encoding: 'utf8', maxBuffer: HOST_OUTPUT_LIMIT, cwd: path.dirname(dll('Platform.Worker')), env: appEnv });
  fs.writeFileSync(path.join(artifacts, 'reconcile.txt'), `${reconciled.stdout ?? ''}\n${reconciled.stderr ?? ''}`);
  console.log(`${reconciled.status === 0 ? 'ok  ' : 'FAIL'} the worker's reconciliation: ${(reconciled.stdout ?? '').trim().slice(0, 300)}`);
  if (reconciled.status !== 0) code = 1;
  if (keptBefore !== null) {
    // The operator's catch-up (TX MD5 step M5c, docs/VAN-HANH.md §6): the same run, kept — one row more, completed, its notice naming
    // the command — where `reconcile` above kept none.
    const afterReconcile = keptRuns();
    const caughtUp = spawnSync('dotnet', [dll('Platform.Worker'), 'reconcile-catch-up'], { encoding: 'utf8', maxBuffer: HOST_OUTPUT_LIMIT, cwd: path.dirname(dll('Platform.Worker')), env: appEnv });
    fs.writeFileSync(path.join(artifacts, 'reconcile-catch-up.txt'), `${caughtUp.stdout ?? ''}\n${caughtUp.stderr ?? ''}`);
    const afterCatchUp = keptRuns();
    const newest = sql(DATABASE, `SELECT concat_ws('|', r.failed IS NULL, EXISTS (SELECT 1 FROM jsonb_array_elements(r.notices) AS n
                                                                                     WHERE n ->> 'detail' LIKE 'run by the worker''s reconcile-catch-up, %'))
                                     FROM report.reconcile_run AS r ORDER BY r.id DESC LIMIT 1`);
    const kept = caughtUp.status === 0 && afterReconcile === keptBefore && afterCatchUp === keptBefore + 1 && newest === 't|t';
    console.log(`${kept ? 'ok  ' : 'FAIL'} the operator's catch-up: exit ${caughtUp.status}; runs kept ${keptBefore}, after reconcile ${afterReconcile}, after the catch-up ${afterCatchUp} (newest completed|named: ${newest}); ${(caughtUp.stdout ?? '').trim().slice(0, 300)}`);
    if (!kept) code = 1;
  }
}
if (stoppedEarly.length > 0) {
  console.error(`FAIL a host stopped before the flow was over: ${stoppedEarly.join(', ')} — see ${artifacts}`);
  code = 1;
}
console.log(`${code === 0 ? 'PASS' : 'FAIL'} ${portal}: ${phases.join(' + ')}`);

if (process.env.E2E_KEEP === '1') {
  console.log(`hosts left running at ${SITE}/ (${SITE_HOST} is 127.0.0.1: map it in the browser, as genb-flow.mjs does)`);
} else {
  site.close();
  adminSite?.close();
  process.exit(code);
}
