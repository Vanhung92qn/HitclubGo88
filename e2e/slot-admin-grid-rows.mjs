#!/usr/bin/env node
// The admin's Slot section, step C (docs/THIET-KE-ADMIN-SLOT.md §9), all 17 games: the only check of the frames no runner plays with an admin
// — Mini Slot (199, 202, 219), the big slots (204, 205, 217, 218), cascade (411, 431) — and a second one of the other cc30 versions (the real
// client beside the admin page: e2e/slot-admin-grid.mjs). Platform.GameHost.Tests' SlotAdminGridTests plays real rows on a real database
// and writes, for each, what the page reads (the admin's spin / session read) beside what the client heard (a spin's sbs, a step's mx). This
// script lays each grid with the PAGE's own code (backend/src/Platform.Admin/web/src/slotGrid.ts, the functions SlotParts.tsx and MiniSlot.tsx
// draw with) and the client's grid with the CLIENT's rule, and compares them cell for cell, row by row from the top of the screen:
//   * a spin: the client's column i takes [sbs[i], sbs[i + R], sbs[i + 2R]] (KimCuong_SlotMachineCmp.ts:74, DragonBall_SlotMachineCmp.ts:58,
//     AS_SlotMachineCmp.ts:74, MIB_SlotMachineCmp.ts:74, BigCity_SlotMachineCmp.ts:76, Diablo_SlotMachineCmp.ts:58), its first symbol lowest
//     (the Mini Slot lane's reading, MiniSlot.tsx:24-25); Mini Poker's five cards in a row, in order;
//   * a cc30 step: mx by reel, row 0 on top (cc-common SlotUtils.ts:110-117), each cell the client's code as the frame writes it.
//
// Usage (Node 22: type stripping): node --experimental-strip-types e2e/slot-admin-grid-rows.mjs [rows.json]
//   rows.json: SLOT_ADMIN_GRID_ROWS of the test, or backend/tests/Platform.GameHost.Tests/bin/Debug/net10.0/slot-admin-grid-rows.json
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import fs from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const file = process.argv[2] ?? path.join(here, '../backend/tests/Platform.GameHost.Tests/bin/Debug/net10.0/slot-admin-grid-rows.json');
const grid = await import(pathToFileURL(path.join(here, '../backend/src/Platform.Admin/web/src/slotGrid.ts')).href);

let rows;
try {
  rows = JSON.parse(await fs.readFile(file, 'utf8'));
} catch (error) {
  console.error(`the rows of SlotAdminGridTests could not be read (${file}): ${error.message}`);
  process.exit(2);
}

// The spin games' reels (MiniSlot.tsx GAMES): Mini Poker's five cards are no grid.
const SPIN_REELS = { 199: 0, 202: 3, 219: 5, 204: 5, 205: 5, 217: 5, 218: 5 };

function clientSpin(game, sbs) {
  const reels = SPIN_REELS[game];
  if (reels === 0) return sbs.map(String);
  const columns = [];
  for (let i = 0; i < reels; i++) columns.push([sbs[i], sbs[i + reels], sbs[i + 2 * reels]]);
  const out = [];
  for (let fromTop = 0; fromTop < 3; fromTop++) for (const column of columns) out.push(String(column[2 - fromTop]));
  return out;
}

function pageSpin(game, symbols) {
  const reels = SPIN_REELS[game];
  if (reels === 0) return symbols.map(String);
  return grid.spinScreenOrder(reels).map((cell) => String(symbols[cell]));
}

function clientStep(game, mx) {
  const reels = grid.CC30_REELS[game];
  const height = mx.length / reels;
  const out = [];
  for (let row = 0; row < height; row++) for (let reel = 0; reel < reels; reel++) out.push(String(mx[reel * height + row]));
  return out;
}

function pageStep(game, shown) {
  const drawn = grid.stepGrid(game, shown);
  return drawn ? grid.stepGridCodes(game, drawn) : null;
}

const tally = new Map();
const mismatches = [];
for (const row of rows) {
  const key = `${row.game}`;
  if (!tally.has(key)) tally.set(key, { rows: 0, cells: 0, open: 0, gridless: 0 });
  const t = tally.get(key);
  const client = row.kind === 'spin' ? clientSpin(row.game, row.client) : clientStep(row.game, row.client);
  const page = row.kind === 'spin' ? pageSpin(row.game, row.page) : pageStep(row.game, row.page);
  if (page === null) {
    // The page draws no grid of an option (2) or a pick (4), nor of Na Tra's Luyện Công (its frame rebuilds a grid the step never had:
    // NaTraFrames.cs:464-488); any other step must have one.
    t.gridless++;
    if (!(row.command === 2 || row.command === 4 || (row.game === 421 && row.command === 3))) {
      mismatches.push({ game: row.game, id: row.id, version: row.version, command: row.command, why: 'the page draws no grid of a step the client drew' });
    }
    continue;
  }
  t.rows++;
  t.cells += client.length;
  if (row.open) t.open++;
  if (JSON.stringify(page) !== JSON.stringify(client)) mismatches.push({ game: row.game, id: row.id, version: row.version, client, page });
}

const games = [199, 202, 219, 204, 205, 217, 218, 421, 418, 429, 433, 432, 330, 412, 411, 431, 333];
const missing = games.filter((g) => !(tally.get(String(g))?.rows > 0));
for (const g of games) {
  const t = tally.get(String(g)) ?? { rows: 0, cells: 0, open: 0, gridless: 0 };
  console.log(`     game ${g}: ${t.rows} grids, ${t.cells} cells${t.open ? `, ${t.open} of an open session` : ''}${t.gridless ? `; ${t.gridless} steps the page draws no grid of` : ''}`);
}
const pass = mismatches.length === 0 && missing.length === 0;
console.log(`${pass ? 'ok  ' : 'FAIL'} the admin's Slot section draws ${rows.length} real rows of ${games.length} games as the client drew them; `
  + `${mismatches.length} mismatches${missing.length ? `; no grid of ${missing.join(', ')}` : ''}`);
for (const m of mismatches.slice(0, 5)) console.log(`     ${JSON.stringify(m).slice(0, 400)}`);
process.exit(pass ? 0 : 1);
