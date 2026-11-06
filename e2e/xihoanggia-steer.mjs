#!/usr/bin/env node
// The admin's levers of Xì Hoàng Gia end to end (docs/THIET-KE-XI-HOANG-GIA.md §18, step J4), on the local stack (e2e/xihoanggia-local.mjs with
// E2E_ADMIN=1; nothing leaves this machine). The admin signs in with its password and the TOTP code of its otpauth URI and opens "Chỉnh cầu → Xì
// Hoàng Gia"; a player signs up in the real web client and sits at a public table; the admin sets "Ngũ Linh, không đôi" for that table with the
// page's own controls; the player plays the round it is dealt — the dealer the client is shown is the database's: five cards not above 21 —; the
// money is what a Ngũ Linh dealer makes it; the page shows the order reached and the round in its history as SET. Then the player's solo table:
// the admin sets "Xì Bàng" for it, the round is dealt the dealer's two aces and the hand loses twice. Xì Hoàng Gia on the auto-lose page; no page
// error, no 5xx, no escrow left holding money.
//
// Environment (set by e2e/xihoanggia-local.mjs): BASE_URL, E2E_PG, E2E_PSQL, E2E_ARTIFACTS_DIR, E2E_CHROME; E2E_ADMIN_URL (the admin host's own
// https origin), E2E_ADMIN_USER and E2E_ADMIN_PASSWORD (the admin the runner bootstrapped), E2E_ADMIN_OTPAUTH (the otpauth:// URI it printed).
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import crypto from 'node:crypto';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';
import { Recorder, attach, enterGame, money, pageHelpers, playRound, psql, shot, sleep, waitFor, CHIP, JOIN_MS, STEP_MS } from './xihoanggia-flow.mjs';

// A card's wire code from its index (Games.XiDach.Card): rank then suit — C hearts, R diamonds, H clubs, B spades.
const code = (index) => `${'A23456789MJQK'[index % 13]}${'CRHB'[Math.floor(index / 13)]}`;
// The admin host takes 60 requests a minute from an address (its own polls included): the harness reads its rows from the database instead.
const PAGE_MS = 15_000;

// RFC 6238 with the otpauth URI's own parameters (SHA1, 6 digits, 30 s unless it says otherwise) — e2e/sicbo-admin.mjs's.
function totp(uri, at = Date.now()) {
  const query = new URL(uri).searchParams;
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
  let bits = '';
  for (const c of query.get('secret').replace(/=+$/, '').toUpperCase()) bits += alphabet.indexOf(c).toString(2).padStart(5, '0');
  const key = Buffer.from(bits.match(/.{8}/g).map((byte) => parseInt(byte, 2)));
  const period = Number(query.get('period') ?? 30);
  const digits = Number(query.get('digits') ?? 6);
  const counter = Buffer.alloc(8);
  counter.writeBigUInt64BE(BigInt(Math.floor(at / 1000 / period)));
  const mac = crypto.createHmac((query.get('algorithm') ?? 'SHA1').toLowerCase(), key).update(counter).digest();
  const offset = mac[mac.length - 1] & 15;
  return String((mac.readUInt32BE(offset) & 0x7fffffff) % 10 ** digits).padStart(digits, '0');
}

// What a hand of two cards counts (Q3: an ace 10 or 11), and whether it is a natural: enough for the player's stood hand.
function twoCards([first, second]) {
  const points = (index) => (index % 13 === 0 ? 0 : Math.min(index % 13 + 1, 10));
  const aces = [first, second].filter((index) => index % 13 === 0).length;
  if (aces === 2) return { natural: 'xi-bang', total: 21 };
  if (aces === 1 && [first, second].some((index) => index % 13 >= 9)) return { natural: 'xi-dach', total: 21 };
  const faces = points(first) + points(second);
  const total = aces === 1 ? (faces + 11 <= 21 ? faces + 11 : faces + 10) : faces;
  return { natural: null, total };
}

// The most a dealer of five cards can be at least: every ace 1 (a hand of four or five counts its aces 1).
const lowTotal = (cards) => cards.reduce((sum, index) => sum + (index % 13 === 0 ? 1 : Math.min(index % 13 + 1, 10)), 0);

// The dealer's line the client was last told for round <gn>: the "-1" line of a public state (ps), its cards (field 11, ";").
function shownDealer(rec, gn) {
  const frames = rec.messages.filter((m) => m.direction === 'in' && m.data && typeof m.data === 'object' && typeof m.data.ps === 'string'
    && String(m.data.gn ?? '').replace('#', '') === String(gn));
  for (const frame of frames.reverse()) {
    const line = frame.data.ps.split(',').find((l) => l.startsWith('-1:'));
    const cards = line?.split(':')[10];
    if (cards) return cards.split(';').filter(Boolean);
  }
  return [];
}

async function signIn(admin, rec) {
  await admin.goto(process.env.E2E_ADMIN_URL, { waitUntil: 'load', timeout: 60_000 });
  const status = await admin.evaluate(async (body) => {
    const res = await fetch('/api/admin/login', { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify(body) });
    return res.status;
  }, { username: process.env.E2E_ADMIN_USER, password: process.env.E2E_ADMIN_PASSWORD, totp: totp(process.env.E2E_ADMIN_OTPAUTH) });
  if (!rec.step('admin: signs in with its password and its TOTP code', status === 200, status)) return false;
  await admin.reload({ waitUntil: 'load' });
  await admin.locator('.nav-item', { hasText: 'Chỉnh cầu' }).first().click();
  await admin.locator('.nav-item', { hasText: 'Xì Hoàng Gia' }).first().click();
  const drawn = await waitFor(admin, () => (document.querySelector('.page-title')?.textContent ?? '').includes('Xì Hoàng Gia')
    && document.querySelectorAll('.xd-table').length >= 6 && document.querySelectorAll('[aria-label="Kết cục"] .chip').length === 11, null, STEP_MS);
  return rec.step('admin: "Chỉnh cầu → Xì Hoàng Gia" shows the six public tables and the eleven outcomes', drawn,
    await admin.evaluate(() => ({ tables: document.querySelectorAll('.xd-table').length, title: document.querySelector('.page-title')?.textContent })));
}

/** Sets an outcome for a table with the page's own controls; the database's pending row for the table ("kind:points:pair:by"). */
async function setFromPage(admin, rec, tableId, outcome, pair, label) {
  await admin.locator('select.xd-select').selectOption(String(tableId));
  await admin.locator('[aria-label="Kết cục"] .chip', { hasText: outcome }).click();
  if (pair !== null) await admin.locator('[aria-label="Cái Đôi"] .chip', { hasText: pair ? 'Có' : 'Không' }).click();
  await admin.locator('.sb-actions .btn.primary').click();
  rec.step(`${label}: the page answers it is set`, await waitFor(admin, () => [...document.querySelectorAll('.toast.ok')].some((t) => t.textContent.includes('Đã đặt')), null, STEP_MS),
    await admin.evaluate(() => [...document.querySelectorAll('.toast')].map((t) => t.textContent)));
  return psql(`SELECT kind || ':' || coalesce(points::text, '-') || ':' || pair || ':' || created_by FROM game.xidach_result_override WHERE table_id = ${tableId} AND status = 1`);
}

/** The order applied to round <gn> and the round: "status|reached|steered|dealer cards". */
function appliedTo(gn) {
  return psql(`SELECT o.status || '|' || coalesce(o.reached::text, '-') || '|' || r.steered || '|' || array_to_string(r.dealer_cards, ',')
                 FROM game.xidach_result_override AS o JOIN game.xidach_round AS r ON r.id = o.round_id WHERE r.game_id = 422 AND r.gn = ${gn}`).split('|');
}

/** The player's hand of round <gn> (hand 0), as stored. */
const handOf = (playerId, gn) => psql(`SELECT array_to_string(h.cards, ',') FROM game.xidach_hand AS h JOIN game.xidach_round AS r ON r.id = h.round_id
                                         WHERE r.game_id = 422 AND r.gn = ${gn} AND h.player_id = ${playerId} AND h.hand_no = 0`).split(',').map(Number);

async function run(admin, page, rec, player) {
  if (!await signIn(admin, rec)) return;
  const user = process.env.E2E_ADMIN_USER;
  const entered = await enterGame(page, rec, player);
  if (!entered) return;
  const { playerId, tables } = entered;

  // ---- A public table: the second room (the first plays with nobody). The wire names it "3966" and its row's id on six digits
  // (XiDachWire.TableId); the admin page and the database by the row's id.
  const wireId = String(tables[1]);
  const tableId = Number(wireId.slice(4));
  const joinSince = rec.now();
  rec.step(`the room ${wireId} clicked`, await page.evaluate((t) => window.__xd.joinRoom(t), wireId));
  const jtr = await rec.next('in', 'jtr', null, joinSince, JOIN_MS);
  if (!rec.step('jtr: at the public table', jtr && jtr.data?.[wireId]?.pt === 0, jtr?.data)) return;
  await sleep(2_000);
  await page.evaluate(() => window.__xd.closePopups());

  const pending = await setFromPage(admin, rec, tableId, 'Ngũ Linh', false, 'public');
  rec.step('public: the database holds "Ngũ Linh, không đôi" pending for the table, by the admin', pending === `3:-:false:admin:${user}`, pending);
  rec.step('public: the table\'s card on the page shows it waiting', await waitFor(admin, () =>
    [...document.querySelectorAll('.xd-table.pending')].some((card) => card.textContent.includes('Ngũ Linh')), null, PAGE_MS));
  await shot(admin, rec, 'admin-pending');

  const before = money(playerId).balance;
  const gn = await playRound(page, rec, playerId, 'public');
  if (!gn) return;
  const [status, reached, steered, dealerText] = appliedTo(gn);
  const dealer = dealerText.split(',').map(Number);
  rec.step('public: the order was applied to that round and reached; the round steered', status === '2' && reached === 'true' && steered === 'true', { status, reached, steered });
  rec.step('public: the dealer holds five cards, not above 21 (Ngũ Linh), its first two no pair', dealer.length === 5 && lowTotal(dealer) <= 21
    && dealer[0] % 13 !== dealer[1] % 13, dealer.map(code));
  const shown = shownDealer(rec, gn);
  rec.step('public: the client was shown that very dealer', shown.join(',') === dealer.map(code).join(','), { shown, dealer: dealer.map(code) });
  const mine = twoCards(handOf(playerId, gn));
  const expected = mine.natural === 'xi-bang' ? 2 * CHIP : mine.natural === 'xi-dach' ? CHIP : mine.total < 16 ? -CHIP : -2 * CHIP;
  const after = money(playerId).balance;
  rec.step('public: the wallet moved as a Ngũ Linh dealer makes it (twice the stake against a stood hand of 16 and more)', after - before === expected,
    { before, after, expected, hand: mine });
  rec.step('admin: the orders show it reached at its round', await waitFor(admin, (g) =>
    [...document.querySelectorAll('.pill.ok')].some((p) => p.textContent.includes(`Đạt · ván #${g}`)), gn, PAGE_MS));
  rec.step('admin: the history shows the round SET, Ngũ Linh, reached', await waitFor(admin, (g) =>
    [...document.querySelectorAll('tr')].some((row) => row.textContent.includes(`#${g}`) && row.textContent.includes('SET') && row.textContent.includes('Ngũ Linh')
      && row.textContent.includes('đạt')), gn, PAGE_MS));
  await shot(admin, rec, 'admin-reached');

  // ---- The solo table: "Xì Bàng", dealt at once.
  const soloSince = rec.now();
  rec.step('"Bàn riêng" pressed', await page.evaluate(() => window.__xd.joinSolo()));
  if (!rec.step('jtr: at the solo table', await rec.next('in', 'jtr', null, soloSince, JOIN_MS))) return;
  await sleep(2_000);
  await page.evaluate(() => window.__xd.closePopups());
  const soloTable = Number(psql(`SELECT id FROM game.xidach_table WHERE game_id = 422 AND kind = 2 AND owner_id = ${playerId}`));
  if (!rec.step('admin: the page lists the player\'s solo table once it sits', await waitFor(admin, (u) =>
    [...document.querySelectorAll('select.xd-select option')].some((o) => o.textContent.includes(u)), player.username, PAGE_MS))) return;
  const soloPending = await setFromPage(admin, rec, soloTable, 'Xì Bàng', null, 'solo');
  rec.step('solo: the database holds "Xì Bàng" (a pair) pending for the solo table', soloPending === `5:-:true:admin:${user}`, soloPending);
  const soloBefore = money(playerId).balance;
  const soloGn = await playRound(page, rec, playerId, 'solo', { solo: true, stand: false });
  if (!soloGn) return;
  const [soloStatus, soloReached, soloSteered, soloDealer] = appliedTo(soloGn);
  rec.step('solo: dealt the dealer\'s two aces, the order reached at the deal, the round steered',
    soloStatus === '2' && soloReached === 'true' && soloSteered === 'true' && soloDealer.split(',').map(Number).every((index) => index % 13 === 0)
      && soloDealer.split(',').length === 2, { soloStatus, soloReached, soloSteered, dealer: soloDealer.split(',').map(Number).map(code) });
  const soloCards = handOf(playerId, soloGn);
  rec.step('solo: the hand keeps its two cards — nobody draws after the dealer\'s natural (no "chống non" either)', soloCards.length === 2, soloCards.map(code));
  const soloHand = twoCards(soloCards);
  const soloExpected = soloHand.natural === 'xi-bang' ? 0 : -2 * CHIP;
  rec.step('solo: the hand lost twice (a Xì Bàng dealer takes everything but a Xì Bàng twice)', money(playerId).balance - soloBefore === soloExpected,
    { soloBefore, after: money(playerId).balance, soloExpected, hand: soloHand });

  // ---- Auto-lose lists the game.
  await admin.locator('.nav-item', { hasText: 'Auto thua' }).first().click();
  rec.step('admin: Xì Hoàng Gia is on the auto-lose page', await waitFor(admin, () => document.body.textContent.includes('Xì Hoàng Gia'), null, PAGE_MS));

  rec.step('no 5xx', rec.httpErrors.length === 0, rec.httpErrors);
  rec.step('no page error (the client\'s nor the admin page\'s)', rec.pageErrors.length === 0, rec.pageErrors.slice(0, 8));
  rec.step('the books: no ended round\'s escrow holds money',
    psql('SELECT count(*) FROM game.xidach_round AS r JOIN ledger.account AS a ON a.kind = 66 AND a.owner_id = r.id WHERE r.status IN (4, 5, 6) AND a.balance <> 0') === '0');
}

async function main() {
  for (const name of ['BASE_URL', 'E2E_PG', 'E2E_ADMIN_URL', 'E2E_ADMIN_USER', 'E2E_ADMIN_PASSWORD', 'E2E_ADMIN_OTPAUTH']) {
    if (!process.env[name]) {
      console.error(`${name} is not set`);
      process.exit(2);
    }
  }
  const stamp = new Date().toISOString().replace(/[:.]/g, '-');
  const dir = process.env.E2E_ARTIFACTS_DIR ? path.join(process.env.E2E_ARTIFACTS_DIR, 'steer') : path.join('e2e-artifacts', `xihoanggia-steer-${stamp}`);
  await fs.mkdir(dir, { recursive: true });
  const rec = new Recorder(dir);
  const suffix = stamp.slice(11, 19).replace(/-/g, '');
  const player = { username: `xids${suffix}`, password: 'secret123', displayName: `xds${suffix}` };
  const browser = await chromium.launch({
    executablePath: process.env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    headless: true,
    args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist', '--window-size=1400,800'],
  });
  let failed = false;
  try {
    const game = await browser.newContext({ viewport: { width: 1400, height: 720 }, serviceWorkers: 'block', ignoreHTTPSErrors: true });
    await game.addInitScript(pageHelpers);
    const page = await game.newPage();
    attach(page, rec);
    const office = await browser.newContext({ viewport: { width: 1280, height: 900 }, ignoreHTTPSErrors: true });
    const admin = await office.newPage();
    admin.on('pageerror', (e) => rec.pageErrors.push({ atMs: rec.now(), text: `admin: ${e.name}: ${e.message}`.slice(0, 600) }));
    admin.on('response', (response) => {
      if (response.status() >= 500) rec.httpErrors.push({ atMs: rec.now(), url: `admin ${new URL(response.url()).pathname}`, status: response.status() });
    });
    await run(admin, page, rec, player);
  } catch (error) {
    rec.step('the run ended by an error', false, String(error?.stack ?? error));
  } finally {
    failed = rec.steps.some((s) => !s.ok) || rec.steps.length === 0;
    await rec.save().catch(() => {});
    await browser.close();
  }
  console.log(`${failed ? 'FAIL' : 'PASS'} ${rec.steps.filter((s) => s.ok).length}/${rec.steps.length} — ${dir}`);
  process.exit(failed ? 1 : 0);
}

await main();
