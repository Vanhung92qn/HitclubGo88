#!/usr/bin/env node
// The end-to-end harness of Phỏm (gid 8) — A STUB until the game is plugged into a host (docs/HOP-DONG-PHOM.md §12: it
// waits for the lead's p6-framework package). It exits 2 ("misconfiguration") so that nothing mistakes it for a run.
//
// What it will do, on the model of tienlen-flow.mjs — players in browser contexts of their own drive the REAL web client
// against BASE_URL in CODEC (msgpack, or json: ?useWSJson=true&useCardGameWSJson=true), on the path a player takes:
//   rounds  two players at a table of four seats: lobby → GAME BÀI → the Phỏm icon → the stake's tile (313, no Mu) → the
//           table; SẴN SÀNG / BẮT ĐẦU (cmd 5 for both: _autoReady is false for Phỏm, AlonePokerFullScreenGameView.ts:272);
//           whole rounds with the real buttons — draw, eat when offered, lay in the laying turn, send, throw — one turn
//           left to the machine, one illegal 857 through the page's own socket (cmd 1 c 405 and the client's toast).
//   four    four players, one table; the names hidden until the deal; a card eaten so its owner plays a turn more (no
//           "chuyển bài": a turn two in a row at the end).
//   flows   a tab hidden and shown on the seat's turn, a page reloaded (the resume snapshot of §4), a declaration.
// In every scenario: every frame against the contract (phom-frames.mjs — 204 never, cmc never, fT 13 never); a drawn
// card on the drawer's page only; every 853.fP.mX and 855.ps[].mX to the coin against the independent money module
// (phom-rules.mjs); every meld of 854 / 856 a meld of the rules.
//
// The buttons are the component's own (AlonePhomFullScreenGameView.ts:45-82): bocBaiBtn / bocBaiBtn2 (852), anBaiBtn /
// anBaiBtn2 (853), haPhomBtn (854), guiBaiBtn (856), danhBaiBtn (857), baoUBtn (858), xepBaiBtn (arrange, nothing sent);
// readyBtn / startBtn of BaseBettingGame. A card is chosen by a tap on the selectCard node (its TOUCH_START handler, PFS:174).
import { PHOM } from './phom-frames.mjs';
import { holdInStakes } from './phom-rules.mjs';

console.error(`phom-flow: not wired yet — gid ${PHOM} has no host; the hold it will check is ${holdInStakes(2)} stakes at two seats.`);
process.exit(2);
