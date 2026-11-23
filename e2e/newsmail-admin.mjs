#!/usr/bin/env node
// The News & Mail admin page in a real browser (News & Mail lane; run by e2e/newsmail-local.mjs): the admin signs in with its password and the TOTP code
// of its otpauth URI, opens "Tin tức & Thư", sees the ticker as a player reads it (DOMAIN.COM put as the site's host), adds a line with the token chip, is
// refused an emoji, turns a line on, moves one up and removes one — each change read back from the database and audited — and looks at every tab, at a
// phone's width and in the dark theme. The flow fails on a 5xx, a page error, a CSP violation or a page wider than the screen.
import crypto from 'node:crypto';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';
import { Recorder, psql } from './xihoanggia-flow.mjs';

const STEP_MS = 20_000;
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const DOMAIN = process.env.E2E_DOMAIN;

async function poll(test, timeoutMs, everyMs = 300) {
  const end = Date.now() + timeoutMs;
  while (Date.now() < end) {
    const value = await test();
    if (value) return value;
    await sleep(everyMs);
  }
  return null;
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

const shown = (locator, timeout = STEP_MS) => locator.first().waitFor({ timeout }).then(() => true, () => false);
const lines = () => psql("SELECT coalesce(string_agg(text || CASE WHEN enabled THEN '' ELSE ' (off)' END, ' | ' ORDER BY position, id), '') FROM game.lobby_notify_line");
const count = () => Number(psql('SELECT count(*) FROM game.lobby_notify_line'));
const audited = (action) => Number(psql(`SELECT count(*) FROM audit.event WHERE action = '${action}'`));
const fits = (page) => page.evaluate(() => document.scrollingElement.scrollWidth <= window.innerWidth + 1);
// The ticker's line at full strength (it fades in and out every 5 s, as the client's does): true once seen, within a cycle and a half.
const tickerShown = (page) => poll(() => page.evaluate(() => {
  const line = document.querySelector('.nm-ticker-line');
  return line !== null && line.textContent.length > 0 && Number(getComputedStyle(line).opacity) >= 0.95;
}), 7_500, 100);

// A screenshot of the page at rest: from the top, the motion settled, the toasts gone, the ticker's line fully in.
async function shot(page, rec, name) {
  await page.evaluate(() => window.scrollTo(0, 0));
  await poll(async () => (await page.locator('.nm-toast').count()) === 0, 7_000);
  await sleep(800);
  await tickerShown(page);
  await page.screenshot({ path: path.join(rec.dir, name), fullPage: true });
}

async function run(page, rec) {
  // ---- Sign in, open the page.
  await page.goto(process.env.E2E_ADMIN_URL, { waitUntil: 'load', timeout: 60_000 });
  const signedIn = await page.evaluate(async (body) => {
    const res = await fetch('/api/admin/login', { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify(body) });
    return res.status;
  }, { username: process.env.E2E_ADMIN_USER, password: process.env.E2E_ADMIN_PASSWORD, totp: totp(process.env.E2E_ADMIN_OTPAUTH) });
  if (!rec.step('the admin signs in with its password and its TOTP code', signedIn === 200, signedIn)) return;
  await page.reload({ waitUntil: 'load' });
  await page.locator('.nav-item', { hasText: 'Tin tức & Thư' }).first().click();

  // ---- The stage: the ticker as a player reads it, and the counts.
  const first = `Xu ảo, bảo mật tối đa tại ${DOMAIN}`;
  rec.step('the stage shows the ticker with the domain put in, upper-case', await shown(page.locator('.nm-ticker-line', { hasText: first })));
  rec.step('the stage counts the lines on: 2 of 10', await shown(page.locator('.nm-kpi', { hasText: 'Câu thông báo bật' }).locator('strong', { hasText: '2/10' })));
  rec.step('the stage counts the news in view: 3 of 20', await shown(page.locator('.nm-kpi', { hasText: 'Tin đang hiện' }).locator('strong', { hasText: '3/20' })));
  rec.step('the ticker turns to the next line within its 5 s', await shown(page.locator('.nm-ticker-line', { hasText: `Trải nghiệm và xem trực tiếp bóng đá tại ${DOMAIN}` }), 8_000));
  await shot(page, rec, 'notify-1280.png');

  // ---- Thông báo: the lines, as written and as shown.
  rec.step('the list shows the three lines, the last off', (await page.locator('.nm-line').count()) === 3 && (await page.locator('.nm-line.off').count()) === 1);
  rec.step('a line naming the domain shows it put in, and the words as written below', await shown(page.locator('.nm-line').first().locator('.nm-line-raw', { hasText: 'DOMAIN.COM' })));

  // Add, with the token chip.
  const input = page.locator('.nm-compose input').first();
  await input.fill('Nạp rút nhanh gọn, an toàn tại ');
  await page.locator('.nm-chip.token').click();
  rec.step('the chip writes the token where the cursor is', (await input.inputValue()) === 'Nạp rút nhanh gọn, an toàn tại DOMAIN.COM', await input.inputValue());
  rec.step('the preview shows what a player will read', await shown(page.locator('.nm-preview-line', { hasText: `Nạp rút nhanh gọn, an toàn tại ${DOMAIN}` })));
  await page.locator('.nm-compose .nm-primary').click();
  rec.step('added: a toast says so', await shown(page.locator('.nm-toast.ok', { hasText: 'Đã thêm câu thông báo.' })));
  rec.step('added: stored with the token, at the end, on', await poll(() => count() === 4 && lines().endsWith('Nạp rút nhanh gọn, an toàn tại DOMAIN.COM'), STEP_MS), lines());
  rec.step('added: the stage counts 3 of 10', await shown(page.locator('.nm-kpi strong', { hasText: '3/10' })));

  // An emoji is refused before it is sent.
  await input.fill('Chúc may mắn 😀');
  rec.step('an emoji: the preview says why and the button stays off', await shown(page.locator('.nm-preview.bad')) && await page.locator('.nm-compose .nm-primary').isDisabled());
  await input.fill('');

  // Turn the third line on.
  await page.locator('.nm-line').nth(2).locator('.nm-switch').click();
  rec.step('turned on: stored', await poll(() => !lines().includes('(off)'), STEP_MS), lines());
  rec.step('turned on: the stage counts 4 of 10', await shown(page.locator('.nm-kpi strong', { hasText: '4/10' })));

  // Move the fourth line up.
  await page.locator('.nm-line').nth(3).locator('.nm-icon-btn[title="Lên"]').click();
  rec.step('moved up: the new line is third now', await poll(() => lines().split(' | ')[2] === 'Nạp rút nhanh gọn, an toàn tại DOMAIN.COM', STEP_MS), lines());

  // Remove the last line, through its confirmation.
  await page.locator('.nm-line').nth(3).locator('.nm-icon-btn.danger').click();
  await page.locator('.nm-line').nth(3).locator('.nm-confirm .nm-ghost.danger').click();
  rec.step('removed: three lines are left', await poll(() => count() === 3, STEP_MS), lines());
  rec.step('every change audited: an add, an update (on), a move, a removal',
    audited('lobby.notify.add') === 1 && audited('lobby.notify.update') === 1 && audited('lobby.notify.move') === 1 && audited('lobby.notify.delete') === 1,
    { add: audited('lobby.notify.add'), update: audited('lobby.notify.update'), move: audited('lobby.notify.move'), delete: audited('lobby.notify.delete') });
  await shot(page, rec, 'notify-after-1280.png');

  // ---- Tin tức: the list in view, each with its source.
  await page.locator('.nm-tab', { hasText: 'Tin tức' }).click();
  rec.step('the news tab: the three news in view', await shown(page.locator('.nm-item', { hasText: 'GÓC CẢNH BÁO' })) && (await page.locator('.nm-stack .nm-card').first().locator('.nm-item').count()) === 3);
  rec.step('the badges: admin, automatic real, automatic virtual',
    await shown(page.locator('.nm-badge.admin')) && await shown(page.locator('.nm-badge.real')) && await shown(page.locator('.nm-badge.virtual')));
  await shot(page, rec, 'news-1280.png');

  // ---- Thư, Tự động.
  await page.locator('.nm-tab', { hasText: 'Thư' }).click();
  rec.step('the mail tab opens', await shown(page.locator('.nm-ctitle h2', { hasText: 'Soạn thư' })));
  await shot(page, rec, 'mail-1280.png');
  await page.locator('.nm-tab', { hasText: 'Tự động' }).click();
  rec.step('the automatic tab: two switches, both off', await shown(page.locator('.nm-feature')) && (await page.locator('.nm-feature .nm-switch.on').count()) === 0);
  await shot(page, rec, 'auto-1280.png');
  rec.step('no page wider than the screen at 1280', await fits(page));

  // ---- A phone, then the dark theme.
  await page.setViewportSize({ width: 390, height: 844 });
  await page.locator('.nm-tab').first().click();
  await sleep(600);
  rec.step('no page wider than the screen at 390', await fits(page), await page.evaluate(() => [document.scrollingElement.scrollWidth, window.innerWidth]));
  rec.step('the ticker shows its line in full at 390', Boolean(await tickerShown(page)));
  await shot(page, rec, 'notify-390.png');
  await page.setViewportSize({ width: 1280, height: 900 });
  await page.evaluate(() => document.documentElement.setAttribute('data-theme', 'dark'));
  await sleep(600);
  await shot(page, rec, 'notify-dark-1280.png');
}

async function main() {
  for (const name of ['E2E_PG', 'E2E_DOMAIN', 'E2E_ADMIN_URL', 'E2E_ADMIN_USER', 'E2E_ADMIN_PASSWORD', 'E2E_ADMIN_OTPAUTH']) {
    if (!process.env[name]) {
      console.error(`${name} is not set`);
      process.exit(2);
    }
  }
  const stamp = new Date().toISOString().replace(/[:.]/g, '-');
  const dir = process.env.E2E_ARTIFACTS_DIR ? path.join(process.env.E2E_ARTIFACTS_DIR, 'newsmail-admin') : path.join('e2e-artifacts', `newsmail-admin-${stamp}`);
  const browser = await chromium.launch({ executablePath: process.env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe', headless: true });
  const rec = new Recorder(dir);
  await fs.mkdir(rec.dir, { recursive: true });
  const csp = [];
  let page = null;
  try {
    const context = await browser.newContext({ viewport: { width: 1280, height: 900 }, ignoreHTTPSErrors: true });
    page = await context.newPage();
    await page.exposeFunction('__cspViolation', (v) => csp.push(v));
    await context.addInitScript(() => document.addEventListener('securitypolicyviolation', (e) => window.__cspViolation({ directive: e.violatedDirective, blocked: e.blockedURI })));
    page.on('pageerror', (e) => rec.pageErrors.push({ atMs: rec.now(), text: `${e.name}: ${e.message}`.slice(0, 600) }));
    page.on('response', (response) => {
      if (response.status() >= 500) rec.httpErrors.push({ atMs: rec.now(), url: new URL(response.url()).pathname, status: response.status() });
    });
    await run(page, rec);
    rec.step('no 5xx', rec.httpErrors.length === 0, rec.httpErrors);
    rec.step('no page error', rec.pageErrors.length === 0, rec.pageErrors.slice(0, 8));
    rec.step('no CSP violation', csp.length === 0, csp.slice(0, 8));
  } catch (error) {
    rec.step('the run ended by an error', false, String(error?.stack ?? error));
  } finally {
    if (rec.steps.some((s) => !s.ok) && page) await page.screenshot({ path: path.join(rec.dir, 'at-failure.png'), fullPage: true }).catch(() => {});
    await rec.save().catch(() => {});
    await browser.close();
  }
  const failed = rec.steps.length === 0 || rec.steps.some((s) => !s.ok);
  console.log(`${failed ? 'FAIL' : 'PASS'} ${rec.steps.filter((s) => s.ok).length}/${rec.steps.length} — ${dir}`);
  process.exit(failed ? 1 : 0);
}

await main();
