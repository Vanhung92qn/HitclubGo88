#!/usr/bin/env node
// The admin's levers of Poker AOF end to end (docs/THIET-KE-POKER-AOF.md §11, step H), on the local stack (e2e/pokeraof-local.mjs with
// E2E_ADMIN=1; nothing leaves this machine). The admin signs in with its password and the TOTP code of its otpauth URI and opens "Chỉnh cầu → Poker
// AOF"; two players sign up in the real web client and sit at one two-seat table. While their first hand waits for its first move, the page shows
// every hole of it — the database's —; the admin presses "Set thắng" for the weaker hole and sets the other player's next hand to A♠ A♥ with the
// page's own form. Both go all in: the set winner takes the pot (its order reached, the hand steered and in the page's history as such); the next
// hand deals the named aces — the client's own cards are them. No page error, no 5xx.
//
// Environment (set by e2e/pokeraof-local.mjs): BASE_URL, E2E_PG, E2E_PSQL, E2E_ARTIFACTS_DIR, E2E_CHROME; E2E_ADMIN_URL (the admin host's own https
// origin), E2E_ADMIN_USER and E2E_ADMIN_PASSWORD (the admin the runner bootstrapped), E2E_ADMIN_OTPAUTH (the otpauth:// URI it printed).
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import crypto from 'node:crypto';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';
import { Recorder, attach, psql, shot, waitFor } from './xihoanggia-flow.mjs';
import { Player, pageHelpers, enterGame, joinTable, playHand, gnOf, STEP_MS, HAND_MS } from './pokeraof-flow.mjs';

// The family's card code ((face − 1) × 4 + suit; ♠ 0 · ♣ 1 · ♦ 2 · ♥ 3) as the page writes it, and as the client's image index (suit × 13 + face − 1,
// ♥ 0 · ♦ 1 · ♣ 2 · ♠ 3: PokerAofWire.WireCard).
const cardName = (code) => `${['A', '2', '3', '4', '5', '6', '7', '8', '9', '10', 'J', 'Q', 'K'][Math.floor(code / 4)]}${['♠', '♣', '♦', '♥'][code % 4]}`;
const wireCard = (code) => (3 - (code % 4)) * 13 + Math.floor(code / 4);
const ACE_OF_SPADES = 0;
const ACE_OF_HEARTS = 3;

// RFC 6238 with the otpauth URI's own parameters (SHA1, 6 digits, 30 s unless it says otherwise) — e2e/xihoanggia-steer.mjs's.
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

async function signIn(admin, rec) {
  await admin.goto(process.env.E2E_ADMIN_URL, { waitUntil: 'load', timeout: 60_000 });
  const status = await admin.evaluate(async (body) => {
    const res = await fetch('/api/admin/login', { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify(body) });
    return res.status;
  }, { username: process.env.E2E_ADMIN_USER, password: process.env.E2E_ADMIN_PASSWORD, totp: totp(process.env.E2E_ADMIN_OTPAUTH) });
  if (!rec.step('admin: signs in with its password and its TOTP code', status === 200, status)) return false;
  await admin.reload({ waitUntil: 'load' });
  await admin.locator('.nav-item', { hasText: 'Chỉnh cầu' }).first().click();
  await admin.locator('.nav-item', { hasText: 'Poker AOF' }).first().click();
  const drawn = await waitFor(admin, () => (document.querySelector('.pa-title')?.textContent ?? '').includes('Poker AOF')
    && document.querySelectorAll('[aria-label="Kiểu"] button').length === 3, null, STEP_MS);
  return rec.step('admin: "Chỉnh cầu → Poker AOF" shows its levers', drawn, await admin.evaluate(() => document.querySelector('.pa-title')?.textContent));
}

async function toastSaid(admin, text) {
  return waitFor(admin, (t) => [...document.querySelectorAll('.pa-toast.ok')].some((x) => x.textContent.includes(t)), text, STEP_MS);
}

async function run(admin, rec, a, b) {
  const stamp = Date.now().toString(36).slice(-6);
  const users = [a, b].map((p, i) => ({ username: `aofsu${stamp}${i}`, password: 'secret123', displayName: `aofs${stamp}${i}` }));
  // The players sign up first: a sign-up hashes its password, slow on a machine also drawing three pages — the client gives up past ~10 s.
  if (!await enterGame(rec, a, users[0]) || !await enterGame(rec, b, users[1])) return;
  if (!await signIn(admin, rec)) return;
  const players = [a, b];
  const tableId = await joinTable(rec, a);
  if (!tableId) return;
  const from = a.rec.now();
  if (!rec.step('both at one table', (await joinTable(rec, b)) === tableId)) return;
  const table = Number(tableId.slice(4));

  // ---- The first hand dealt: the page shows every hole of it, the database's.
  const dealt = await a.rec.next('in', 'pse', null, from, HAND_MS);
  if (!rec.step('hand 1 dealt (pse)', dealt)) return;
  const gn = gnOf(dealt.data);
  const rows = psql(`SELECT string_agg(hs.player_id || ':' || array_to_string(hs.hole, ',') || ':' || hs.odds_deal, ';' ORDER BY hs.seat_no)
                       FROM game.poker_hand_seat AS hs JOIN game.poker_hand AS h ON h.id = hs.hand_id WHERE h.table_id = ${table} AND h.gn = ${gn}`)
    .split(';').map((r) => r.split(':')).map(([player, hole, odds]) => ({ player: Number(player), hole: hole.split(',').map(Number), odds: Number(odds) }));
  // The page draws each hole with the client's card pictures, face up: the pictures' names (alt) of the table's seats.
  const card = admin.locator(`.pa-table[data-table="${table}"]`);
  const shown = await waitFor(admin, ([t, holes]) => {
    const alts = [...document.querySelectorAll(`.pa-table[data-table="${t}"] .pa-seat-cards img`)].map((i) => i.getAttribute('alt'));
    return holes.every((h) => alts.includes(h));
  }, [table, rows.flatMap((r) => r.hole.map(cardName))], STEP_MS);
  rec.step('admin: the page shows both holes of the hand, as the database has them', shown,
    { rows, alts: await admin.evaluate((t) => [...document.querySelectorAll(`.pa-table[data-table="${t}"] .pa-seat-cards img`)].map((i) => i.getAttribute('alt')), table) });
  await shot(admin, rec, 'admin-hand');

  // ---- "Set thắng" for the weaker hole; the other's next hand set to A♠ A♥.
  const weaker = rows.reduce((x, y) => (y.odds < x.odds ? y : x));
  const winner = players.find((p) => p.id === weaker.player);
  const other = players.find((p) => p !== winner);
  await card.locator(`.pa-seat[data-player="${winner.id}"]`).getByRole('button', { name: 'Set thắng' }).click();
  rec.step(`admin: "Set thắng" pressed for ${winner.name} (the weaker hole, ${weaker.odds / 10} %)`, await toastSaid(admin, 'thắng'),
    await admin.evaluate(() => [...document.querySelectorAll('.pa-toast')].map((t) => t.textContent)));
  rec.step('the order waits in the database for the hand', psql(`SELECT count(*) FROM game.poker_winner_order AS o JOIN game.poker_hand AS h ON h.id = o.hand_id
                                                                 WHERE h.table_id = ${table} AND h.gn = ${gn} AND o.player_id = ${winner.id} AND o.status = 1`) === '1');
  await admin.locator('select[aria-label="Người chơi"]').selectOption(String(other.id));
  await admin.locator('[aria-label="Kiểu"] button', { hasText: 'Đích danh' }).click();
  await admin.locator(`[data-card="${ACE_OF_SPADES}"]`).click();
  await admin.locator(`[data-card="${ACE_OF_HEARTS}"]`).click();
  await admin.getByRole('button', { name: 'Đặt lệnh' }).click();
  rec.step(`admin: "Set bài" A♠ A♥ for ${other.name}'s next hand`, await toastSaid(admin, 'ván kế tiếp'),
    await admin.evaluate(() => [...document.querySelectorAll('.pa-toast')].map((t) => t.textContent)));

  // ---- Both all in: the set winner takes the pot.
  const played = await playHand(rec, players, tableId, 'hand 1 (set winner, all in)', ['allin', 'allin'], { from });
  if (!played) return;
  const won = played.rows.find((r) => r[0] === winner.id);
  rec.step(`hand 1: ${winner.name}, the weaker hole, won`, won && won[4] > 0, played.rows);
  rec.step('hand 1: its order reached, the hand steered', psql(`SELECT o.status || ':' || o.reached || ':' || h.steered FROM game.poker_winner_order AS o
                                                                 JOIN game.poker_hand AS h ON h.id = o.hand_id WHERE h.id = ${played.handId}`) === '2:true:true');
  const told = winner.rec.heard('in', 'fsr').at(-1);
  rec.step(`hand 1: ${winner.name}'s client is told it won (mwa)`, Number(String(told?.data?.mwa ?? '').split(':')[2]) > 0, told?.data?.mwa);

  // ---- The next hand: the named aces, on the client too.
  const next = await playHand(rec, players, tableId, 'hand 2 (set hand)', ['fold']);
  if (!next) return;
  rec.step(`hand 2: ${other.name} was dealt A♠ A♥`, psql(`SELECT array_to_string(hole, ',') FROM game.poker_hand_seat WHERE hand_id = ${next.handId} AND player_id = ${other.id}`) === `${ACE_OF_SPADES},${ACE_OF_HEARTS}`);
  const mine = other.rec.heard('in', 'dpse').at(-1);
  const cards = String(mine?.data?.mhc ?? '').split(':')[1]?.split('|').map(Number).sort((x, y) => x - y);
  rec.step(`hand 2: ${other.name}'s client shows them`, JSON.stringify(cards) === JSON.stringify([wireCard(ACE_OF_SPADES), wireCard(ACE_OF_HEARTS)].sort((x, y) => x - y)), mine?.data?.mhc);
  rec.step('hand 2: the set hand applied to it', psql(`SELECT status || ':' || hand_id FROM game.poker_hole_order WHERE player_id = ${other.id} ORDER BY id DESC LIMIT 1`) === `2:${next.handId}`);

  // ---- The page's history: hand 1 steered by "Set thắng".
  rec.step('admin: the history shows hand 1 with its lever', await waitFor(admin, (n) => [...document.querySelectorAll('.pa-hrow')].some((r) => r.textContent.includes(`#${n}`) && r.textContent.includes('Set thắng')), gn, STEP_MS));
  await shot(admin, rec, 'admin-history');
  // The hand opened again from the history: its table, every hole, the lever.
  await admin.locator('.pa-hrow', { hasText: `#${gn}` }).first().click();
  rec.step('admin: hand 1 opens again as its table', await waitFor(admin, () => Boolean(document.querySelector('.pa-drawer .pa-felt-wrap.steered')), null, STEP_MS));
  await admin.waitForTimeout(1800);
  await shot(admin, rec, 'admin-hand-opened');
  await admin.keyboard.press('Escape');
  await admin.evaluate(() => window.scrollTo(0, 0));
  await admin.screenshot({ path: path.join(rec.dir, 'admin-full.png'), fullPage: true });
  await admin.locator('.nav-item', { hasText: 'Auto thua' }).first().click();
  rec.step('admin: Poker AOF on the auto-lose page', await waitFor(admin, () => document.body.textContent.includes('Poker AOF'), null, STEP_MS));

  for (const p of players) {
    rec.step(`${p.name}: no 5xx, no page error`, p.rec.httpErrors.length === 0 && p.rec.pageErrors.length === 0, { http: p.rec.httpErrors, page: p.rec.pageErrors.slice(0, 5) });
  }
  rec.step('admin: no 5xx, no page error', rec.httpErrors.length === 0 && rec.pageErrors.length === 0, { http: rec.httpErrors, page: rec.pageErrors.slice(0, 5) });
}

async function main() {
  for (const name of ['BASE_URL', 'E2E_PG', 'E2E_ADMIN_URL', 'E2E_ADMIN_USER', 'E2E_ADMIN_PASSWORD', 'E2E_ADMIN_OTPAUTH']) {
    if (!process.env[name]) {
      console.error(`${name} is not set`);
      process.exit(2);
    }
  }
  const stamp = new Date().toISOString().replace(/[:.]/g, '-');
  const dir = process.env.E2E_ARTIFACTS_DIR ? path.join(process.env.E2E_ARTIFACTS_DIR, 'steer') : path.join('e2e-artifacts', `pokeraof-steer-${stamp}`);
  await fs.mkdir(dir, { recursive: true });
  const rec = new Recorder(dir);
  const browser = await chromium.launch({
    executablePath: process.env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    headless: true,
    args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist', '--window-size=1400,800'],
  });
  const players = [];
  try {
    for (const name of ['an', 'binh']) {
      const context = await browser.newContext({ viewport: { width: 1280, height: 720 }, serviceWorkers: 'block', ignoreHTTPSErrors: true });
      await context.addInitScript(pageHelpers);
      const page = await context.newPage();
      const heard = new Recorder(path.join(dir, name));
      heard.started = rec.started;
      attach(page, heard);
      players.push(new Player(name, page, heard));
    }
    const office = await browser.newContext({ viewport: { width: 1400, height: 1000 }, ignoreHTTPSErrors: true });
    const admin = await office.newPage();
    admin.on('pageerror', (e) => rec.pageErrors.push({ atMs: rec.now(), text: `admin: ${e.name}: ${e.message}`.slice(0, 600) }));
    admin.on('response', (response) => {
      if (response.status() >= 500) rec.httpErrors.push({ atMs: rec.now(), url: `admin ${new URL(response.url()).pathname}`, status: response.status() });
    });
    await run(admin, rec, ...players);
  } catch (error) {
    rec.step('the run ended by an error', false, String(error?.stack ?? error));
  }
  const failed = rec.steps.some((s) => !s.ok) || rec.steps.length === 0;
  for (const p of players) {
    if (failed) await p.page.screenshot({ path: path.join(dir, `${p.name}-at-failure.png`) }).catch(() => {});
    await p.rec.save().catch(() => {});
  }
  await rec.save().catch(() => {});
  await browser.close();
  console.log(`${failed ? 'FAIL' : 'PASS'} ${rec.steps.filter((s) => s.ok).length}/${rec.steps.length} — ${dir}`);
  process.exit(failed ? 1 : 0);
}

await main();
