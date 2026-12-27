#!/usr/bin/env node
// Sicbo Super's own chỉnh cầu page (3407; docs/cong/go88/HOP-DONG-SICBO-SUPER.md) on the local gen B stack
// (e2e/genb-local.mjs with E2E_PHASES=sicbosuper-admin: the portal's hosts and its admin host, nobody playing).
//
// The Sicbo board is ONE page a version, told apart by the gid in its route (Sicbo.tsx, as Baccarat's and Xì Dách's are): what is
// proved here is that THIS version has its own page, drawn with its own pictures, and what it looks like on a phone and on a desk:
//   1. 3407's switch opened by the worker, as the operator opens it; the admin signs in with its password and its TOTP code;
//      "Chỉnh cầu → Sicbo Super (Hitclub/Go88)" opens the page, titled for this version and no other;
//   2. the family's 52 gates are drawn, and the board says it is 3407's — the switch it names and the round it shows;
//   3. 🔴 every picture of a die on the page comes from /sicbo-super/ (cut from ktek_rng_3932, public/sicbo-super/SOURCES.md) and
//      loads: a version with its own art must not fall back to the family's;
//   4. 🔴 no toad: this version banks no bonus (SicboVariants.Super, BonusOdds.Never), so the page offers no way to order one;
//   5. "Auto thua" lists it, and the board itself carries no auto-lose control (the owner's rule: that lives on its own page);
//   6. four pictures for the owner — 390×844 and 1440×900, light and dark — and at 390 px the page is no wider than the screen;
//   7. no page error, no 5xx.
// Nothing here moves money: the runner reconciles the books once the phase is over. What an admin's ORDER does to a round is held by
// the family's own flow (e2e/sicbo-admin.mjs) and by the host's tests; this one does not lay one.
//
// Environment (set by e2e/genb-local.mjs): as plinko-admin.mjs's.
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const GAME = 3407;
const STEP_MS = 60_000;
const NAV = 'Sicbo Super (Hitclub/Go88)';
// This version's own pictures (public/sicbo-super/SOURCES.md): the page lays them over the family's folder for these files alone.
const OWN_ART = '/sicbo-super/';
// The four the owner asked for (H:/giao-viec/dot-4/00-CHUNG.md, "Xem thử").
const SHOTS = [
  { name: 'sicbosuper-admin-390-light.png', width: 390, height: 844, theme: 'light' },
  { name: 'sicbosuper-admin-390-dark.png', width: 390, height: 844, theme: 'dark' },
  { name: 'sicbosuper-admin-1440-light.png', width: 1440, height: 900, theme: 'light' },
  { name: 'sicbosuper-admin-1440-dark.png', width: 1440, height: 900, theme: 'dark' },
];
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

const steps = [];
const pageErrors = [];
const httpErrors = [];
function step(name, ok, detail) {
  steps.push({ name, ok: Boolean(ok), detail });
  console.log(`${ok ? 'ok  ' : 'FAIL'} sicbosuper-admin: ${name}${ok || detail === undefined ? '' : ` :: ${JSON.stringify(detail).slice(0, 600)}`}`);
  return Boolean(ok);
}

async function until(test, timeoutMs, everyMs = 250) {
  const end = Date.now() + timeoutMs;
  while (Date.now() < end) {
    const value = await test();
    if (value) return value;
    await sleep(everyMs);
  }
  return null;
}

function worker(args) {
  const dll = process.env.E2E_WORKER_DLL;
  const run = spawnSync('dotnet', [dll, ...args], {
    encoding: 'utf8',
    cwd: path.dirname(dll),
    env: { ...process.env, ConnectionStrings__Platform: process.env.E2E_APP_CONNECTION, Platform__Portal: process.env.E2E_PORTAL, BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh' },
  });
  if (run.status !== 0) throw new Error(`worker ${args[0]} (${run.status}): ${run.stdout} ${run.stderr}`);
  return run.stdout.trim();
}

// RFC 6238 with the otpauth URI's own parameters (SHA1, 6 digits, 30 s unless it says otherwise).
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

// The version's page, reached as a person reaches it. Its group may already be open: a second click would fold it.
async function openPage(page) {
  if (!(await page.locator('.nav-item', { hasText: NAV }).first().isVisible())) {
    await page.locator('.nav-item', { hasText: 'Chỉnh cầu' }).first().click();
  }

  await page.locator('.nav-item', { hasText: NAV }).first().click();
}

async function run(page, dir) {
  // 3407 comes in closed (V1009): the operator opens it, and so does this flow, on the run's own database alone.
  const switched = JSON.parse(worker(['game-switch', String(GAME), 'open', '--by', 'e2e-sicbosuper', '--note', 'sicbosuper-admin']));
  if (!step('3407\'s switch opened by the worker', Boolean(switched), switched)) return;
  await page.goto(process.env.E2E_ADMIN_URL, { waitUntil: 'load', timeout: 60_000 });
  const signedIn = await page.evaluate(async (body) => {
    const res = await fetch('/api/admin/login', { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify(body) });
    return res.status;
  }, { username: process.env.E2E_ADMIN_USER, password: process.env.E2E_ADMIN_PASSWORD, totp: totp(process.env.E2E_ADMIN_OTPAUTH) });
  if (!step('the admin signs in with its password and its TOTP code', signedIn === 200, signedIn)) return;
  await page.reload({ waitUntil: 'load' });

  // The page exists only where this portal's hosts serve 3407 (gamePages.tsx portalGame, /api/admin/portal-games).
  const listed = await until(() => page.locator('.nav-item', { hasText: 'Chỉnh cầu' }).first().isVisible().then((v) => v || null), STEP_MS);
  if (!step('"Chỉnh cầu" is in the menu', listed, null)) return;
  await openPage(page);
  const drawn = await until(() => page.evaluate(() => ({
    gates: document.querySelectorAll('.tp-cell[data-gate]').length,
    title: document.querySelector('h1.page-title')?.textContent ?? '',
  })).then((d) => (d.gates === 52 ? d : null)), STEP_MS);
  if (!step('"Chỉnh cầu → Sicbo Super": the family\'s 52 gates are drawn', drawn, drawn)) return;
  step('the page is titled for THIS version, not another', drawn.title.startsWith('Sicbo Super ·'), drawn.title);

  // The board the page is reading is 3407's, as the page's own request says.
  const mine = await page.evaluate(async (gid) => {
    const res = await fetch(`/api/admin/games/${gid}/sicbo-table`, { headers: { Accept: 'application/json' } });
    return res.ok ? { status: res.status, hasBonus: (await res.json()).hasBonus } : { status: res.status };
  }, GAME);
  step('the board answers for 3407, and its rules bank no toad bonus', mine.status === 200 && mine.hasBonus === false, mine);
  // The switch line is "Công tắc <gid> <MỞ|ĐÓNG>": the gid is the version's own, never a literal on the page.
  const switchLine = await page.evaluate(() => /Công tắc\s+\d+\s*(MỞ|ĐÓNG|—)/.exec(document.body.textContent ?? '')?.[0] ?? '');
  step('the page names this version\'s own switch, open', switchLine.includes(String(GAME)) && switchLine.includes('MỞ'), switchLine);

  // 🔴 The version's own art: the page lays /sicbo-super/ over the family's folder for the files it has its own of.
  const pictures = await page.evaluate(async () => {
    const all = [...document.querySelectorAll('img')].filter((img) => /\/(dice-\d|dice3d-\d|word-(tai|xiu|bao))\.png$/.test(new URL(img.src).pathname));
    await Promise.all(all.map((img) => (img.complete ? null : new Promise((resolve) => { img.onload = resolve; img.onerror = resolve; }))));
    return {
      count: all.length,
      broken: all.filter((img) => img.naturalWidth === 0).map((img) => new URL(img.src).pathname),
      folders: [...new Set(all.map((img) => new URL(img.src).pathname.replace(/[^/]+$/, '')))].sort(),
    };
  });
  step('the page draws dice and result words, and every one of them loads', pictures.count > 0 && pictures.broken.length === 0, pictures.broken);
  step('and all of them are Super\'s own, none the family\'s', pictures.folders.length === 1 && pictures.folders[0] === OWN_ART, pictures.folders);

  // 🔴 No toad: this version banks no bonus, so there is no way to order one.
  const bonus = await page.evaluate(() => ({
    pickers: document.querySelectorAll('.tp-bonuspick').length,
    days: document.querySelectorAll('.tp-bonuses').length,
    thiem: document.querySelectorAll('.tp-thiem').length,
    words: (document.body.textContent ?? '').includes('Thiềm Thừ'),
  }));
  step('no bonus picker, no toad counter, not even the word: this version pays none',
    bonus.pickers === 0 && bonus.days === 0 && bonus.thiem === 0 && !bonus.words, bonus);

  // 🔴 Auto thua is a page of its own (the owner, 2026-11-08), and this board carries no control of it.
  const ownLever = await page.evaluate(() => document.querySelectorAll('.tp-frame input[type=range], .tp-frame input[type=number]').length);
  step('the board carries no auto-lose control of its own', ownLever === 0, ownLever);
  await page.locator('.nav-item', { hasText: 'Auto thua' }).first().click();
  const autoLose = await until(() => page.evaluate(() => ((document.body.textContent ?? '').includes('Sicbo Super') ? true : null)), STEP_MS);
  step('the auto-lose page lists Sicbo Super', autoLose, null);
  await openPage(page);
  const back = await until(() => page.evaluate(() => (document.querySelectorAll('.tp-cell[data-gate]').length === 52 ? true : null)), STEP_MS);
  if (!step('back on the board', back, null)) return;

  // The four pictures for the owner, and the phone width proved on the narrow ones.
  for (const shot of SHOTS) {
    await page.setViewportSize({ width: shot.width, height: shot.height });
    await page.evaluate((theme) => document.documentElement.setAttribute('data-theme', theme), shot.theme);
    await until(() => page.evaluate(() => (document.querySelectorAll('.tp-cell[data-gate]').length === 52 ? true : null)), STEP_MS, 500);
    await sleep(800);
    await page.screenshot({ path: path.join(dir, shot.name), fullPage: true });
    if (shot.width === 390) {
      const narrow = await page.evaluate(() => ({ page: document.documentElement.scrollWidth, screen: window.innerWidth }));
      step(`at 390 px (${shot.theme}) the page is no wider than the screen`, narrow.page <= narrow.screen, narrow);
    }
  }

  const written = await Promise.all(SHOTS.map((shot) => fs.stat(path.join(dir, shot.name)).then((s) => s.size > 0).catch(() => false)));
  step('four pictures written: 390×844 and 1440×900, light and dark', written.every(Boolean), SHOTS.map((s) => s.name));

  step('no page error', pageErrors.length === 0, pageErrors.slice(0, 6));
  step('no 5xx', httpErrors.length === 0, httpErrors.slice(0, 6));
}

async function main() {
  const dir = process.env.E2E_ARTIFACTS_DIR;
  await fs.mkdir(dir, { recursive: true });
  const browser = await chromium.launch({
    executablePath: process.env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    headless: true,
  });
  let failed = false;
  try {
    const context = await browser.newContext({ viewport: { width: 1280, height: 900 }, ignoreHTTPSErrors: true });
    const page = await context.newPage();
    page.on('pageerror', (e) => pageErrors.push(`${e.name}: ${e.message}`.slice(0, 400)));
    page.on('console', (m) => { if (m.type() === 'error' && !m.text().includes('Failed to load resource')) pageErrors.push(`console: ${m.text()}`.slice(0, 400)); });
    page.on('response', (r) => { if (r.status() >= 500) httpErrors.push(`${r.status()} ${r.url()}`); });
    await run(page, dir);
  } catch (error) {
    step('the run ended by an error', false, String(error?.stack ?? error));
  } finally {
    failed = steps.some((s) => !s.ok) || steps.length === 0;
    await fs.writeFile(path.join(dir, 'sicbosuper-admin-steps.json'), JSON.stringify(steps, null, 1)).catch(() => {});
    await browser.close();
  }
  console.log(`${failed ? 'FAIL' : 'PASS'} sicbosuper-admin ${steps.filter((s) => s.ok).length}/${steps.length}`);
  process.exit(failed ? 1 : 0);
}

await main();
