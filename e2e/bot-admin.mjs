#!/usr/bin/env node
// Drives the real admin page "Hệ thống › Bot & bàn ảo" (docs/THIET-KE-QUAN-LY-BOT.md §13) on the local stack (e2e/bot-admin-local.mjs): the admin signs in with
// its password and the TOTP code of its otpauth URI and opens the page; it shows version 1 (the seed) and the game host's read of it; the stock tab counts the
// crowd names and wallet bots the worker made. With the page's own inputs and buttons the admin:
//   1. sets Sicbo's chat to 600 lines an hour and saves — version 2, 90 s ahead, audited; the host sees it at once and applies it when it holds;
//   2. unlocks Rồng Hổ's capacity and raises its guests: the preview says which games' names move — and drops it, nothing saved;
//   3. hides Xóc Đĩa thường and saves version 3, then cancels it on the strip — the host never applies it;
//   4. saves Tài Xỉu's crowd numbers (V444), audited;
// the log tab shows every version, its changes, the cancel. The page at 1280 and 390 px, no page error, no 5xx, no CSP violation.
//
// Environment (set by e2e/bot-admin-local.mjs): E2E_PG, E2E_PSQL, E2E_ARTIFACTS_DIR, E2E_ADMIN_URL, E2E_ADMIN_USER, E2E_ADMIN_PASSWORD, E2E_ADMIN_OTPAUTH,
// E2E_CROWD, E2E_BOTS, E2E_CHROME. Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import crypto from 'node:crypto';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';
import { Recorder, psql } from './xihoanggia-flow.mjs';

const STEP_MS = 30_000;
// A saved version holds 90 s after it is saved (BotAdmin.HoldsAfter); a host reads every 10 s.
const HOLD_MS = 90_000;
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

async function poll(test, timeoutMs, everyMs = 500) {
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
const hostRow = () => psql("SELECT coalesce((SELECT coalesce(applied_version, 0) || ' ' || coalesce(newest_seen, 0) || ' ' || coalesce(refused, '') FROM game.bot_settings_host ORDER BY seen_at DESC LIMIT 1), '')");

async function tab(page, label) {
  await page.locator('.bm-tab', { hasText: label }).click();
}

async function pick(page, gameId) {
  await tab(page, 'Điều chỉnh');
  await page.locator('.bm-gitem', { has: page.locator(`small:text-is("${gameId}")`) }).click();
  return shown(page.locator('.bm-title .bm-gid', { hasText: `gid ${gameId}` }));
}

async function field(page, label) {
  return page.locator('.bm-field', { has: page.locator(`text="${label}"`) }).locator('input').first();
}

async function save(page, rec, note, version) {
  const bar = page.locator('.bm-savebar');
  if (!rec.step(`version ${version}: the save bar previews the change`, await shown(bar.locator('.bm-ln')))) return false;
  await bar.locator('.bm-note').fill(note);
  await bar.locator('.bm-btn.primary', { hasText: 'Áp dụng sau 90 giây' }).click();
  return rec.step(`version ${version}: saved, the page says so`, await shown(page.locator('.bm-notice', { hasText: `Đã lưu bản ${version}` })));
}

async function run(page, rec) {
  // ---- Sign in, open the page: version 1 (the seed) in force, the game host's read of it.
  await page.goto(process.env.E2E_ADMIN_URL, { waitUntil: 'load', timeout: 60_000 });
  const signedIn = await page.evaluate(async (body) => {
    const res = await fetch('/api/admin/login', { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify(body) });
    return res.status;
  }, { username: process.env.E2E_ADMIN_USER, password: process.env.E2E_ADMIN_PASSWORD, totp: totp(process.env.E2E_ADMIN_OTPAUTH) });
  if (!rec.step('the admin signs in with its password and its TOTP code', signedIn === 200, signedIn)) return;
  await page.reload({ waitUntil: 'load' });
  await page.locator('.nav-item', { hasText: 'Bot & bàn ảo' }).first().click();
  if (!rec.step('the page opens on version 1', await shown(page.locator('.bm-strip .bm-ver', { hasText: 'Bản 1' })))) return;
  rec.step('the game host reads the seed: version 1 applied, reported', await poll(() => (hostRow().startsWith('1 1') ? hostRow() : null), STEP_MS), hostRow());
  rec.step('the strip shows the host has it', await shown(page.locator('.bm-strip .bm-pill.ok', { hasText: '1/1 host đã nhận' }), STEP_MS + 10_000));
  const tiles = await page.locator('.bm-tile').count();
  rec.step('the overview: four tiles, every game of the seed listed', tiles === 4 && await shown(page.locator('.bm-view', { hasText: 'Xóc Đĩa Tứ Linh' })), { tiles });
  await page.screenshot({ path: path.join(rec.dir, 'overview-1280.png'), fullPage: true });

  // ---- The stock: the worker's crowd names and wallet bots.
  await tab(page, 'Kho bot');
  const stock = await poll(() => page.evaluate(() => document.querySelector('.bm-view')?.textContent ?? '').then((text) => (text.includes('Bot ví theo số dư') ? text : null)), STEP_MS);
  const crowd = Number(process.env.E2E_CROWD).toLocaleString('vi-VN');
  rec.step(`the stock counts the ${process.env.E2E_CROWD} crowd names and the wallet bots`, stock && stock.includes(crowd), { crowd, sample: stock?.slice(0, 400) });
  await page.screenshot({ path: path.join(rec.dir, 'stock-1280.png'), fullPage: true });

  // ---- 1. Sicbo's chat 1200 -> 600 lines an hour: version 2, audited, held 90 s ahead.
  if (!rec.step('Điều chỉnh → Sicbo (407)', await pick(page, 407))) return;
  const chat = await field(page, 'Câu mỗi giờ');
  rec.step('Sicbo chats 1,200 lines an hour in the seed', (await chat.inputValue()) === '1200', await chat.inputValue());
  await chat.fill('600');
  rec.step('the knob is marked edited in the list', await shown(page.locator('.bm-gitem[aria-current="true"] .bm-edited')));
  rec.step('the preview: Sicbo · Câu mỗi giờ 1200 → 600, no name moves',
    await shown(page.locator('.bm-savebar .bm-ln', { hasText: 'Sicbo' })) && await shown(page.locator('.bm-savebar', { hasText: 'Không game nào đổi tên.' })));
  if (!await save(page, rec, 'e2e: Sicbo nói ít hơn', 2)) return;
  const v2 = psql("SELECT base_version || ' ' || round(extract(epoch FROM effective_at - created_at)) || ' ' || (created_by IS NOT NULL) || ' ' || coalesce(note, '') FROM game.bot_settings_version WHERE version = 2");
  rec.step('version 2: on version 1, 90 s ahead, by the admin, with its note', v2 === '1 90 true e2e: Sicbo nói ít hơn', v2);
  rec.step('version 2 holds Sicbo at 600 and every other game as it was',
    psql('SELECT chat_per_hour FROM game.bot_game_settings WHERE version = 2 AND game_id = 407') === '600'
    && psql(`SELECT count(*) FROM game.bot_game_settings AS b JOIN game.bot_game_settings AS a ON a.game_id = b.game_id AND a.version = 1
             WHERE b.version = 2 AND (b.game_id = 407 OR row(b.visible, b.seats_size, b.guests_size, b.day_permille, b.racers, b.chat_per_hour, b.top_on)
               IS DISTINCT FROM row(a.visible, a.seats_size, a.guests_size, a.day_permille, a.racers, a.chat_per_hour, a.top_on))`) === '1');
  rec.step('the save is audited', psql("SELECT count(*) FROM audit.event WHERE action = 'bots.settings.save' AND target = 'version:2'") === '1');
  rec.step('the strip: version 2 waits, the countdown runs', await shown(page.locator('.bm-strip .bm-pill.wait', { hasText: 'Bản 2 chờ' })));
  rec.step('the host sees version 2 before it holds, and keeps 1', await poll(() => (hostRow().startsWith('1 2') ? hostRow() : null), STEP_MS), hostRow());
  await page.screenshot({ path: path.join(rec.dir, 'pending-1280.png'), fullPage: true });

  // ---- 2. A capacity change previewed and dropped: the names it would move, nothing saved.
  if (!rec.step('Điều chỉnh → Rồng Hổ (507)', await pick(page, 507))) return;
  await page.locator('.bm-btn', { hasText: 'Đổi sức chứa…' }).click();
  const guests = await field(page, 'Khách lúc đông (tên)');
  await guests.fill('300');
  rec.step('the preview says the names move, and where', await shown(page.locator('.bm-savebar .bm-warn', { hasText: 'Tên đổi một lần' })),
    await page.locator('.bm-savebar').textContent().catch(() => ''));
  await page.screenshot({ path: path.join(rec.dir, 'capacity-preview.png'), fullPage: true });
  await page.locator('.bm-savebar .bm-btn', { hasText: 'Bỏ thay đổi' }).click();
  rec.step('dropped: no save bar, no version 3', await page.locator('.bm-savebar').count() === 0
    && psql('SELECT count(*) FROM game.bot_settings_version') === '2');

  // ---- Version 2 holds: the host applies it.
  const holds = Date.parse(psql("SELECT to_char(effective_at AT TIME ZONE 'UTC', 'YYYY-MM-DD\"T\"HH24:MI:SS.MS\"Z\"') FROM game.bot_settings_version WHERE version = 2"));
  await sleep(Math.max(0, holds - Date.now()));
  rec.step('the host applies version 2 once it holds', await poll(() => (hostRow().startsWith('2 2') ? hostRow() : null), 30_000), hostRow());
  rec.step('the strip: version 2 in force', await shown(page.locator('.bm-strip .bm-ver', { hasText: 'Bản 2' }), STEP_MS));

  // ---- 3. Xóc Đĩa thường hidden, saved as version 3 and cancelled on the strip: the host never applies it.
  if (!rec.step('Điều chỉnh → Xóc Đĩa thường (9)', await pick(page, 9))) return;
  await page.locator('.bm-edithead .bm-sw[aria-label="Hiện bot"]').click();
  if (!await save(page, rec, 'e2e: ẩn rồi huỷ', 3)) return;
  rec.step('version 3 hides game 9', psql('SELECT visible FROM game.bot_game_settings WHERE version = 3 AND game_id = 9') === 'f');
  const cancel = page.locator('.bm-strip .bm-btn', { hasText: 'Huỷ bản chờ' });
  if (!rec.step('the strip offers to cancel version 3', await shown(cancel))) return;
  await cancel.click();
  rec.step('cancelled, the page says so', await shown(page.locator('.bm-notice', { hasText: 'Đã huỷ bản 3' })));
  rec.step('the cancel is a row, audited', psql('SELECT count(*) FROM game.bot_settings_cancel WHERE version = 3') === '1'
    && psql("SELECT count(*) FROM audit.event WHERE action = 'bots.settings.cancel' AND target = 'version:3'") === '1');
  const holds3 = Date.parse(psql("SELECT to_char(effective_at AT TIME ZONE 'UTC', 'YYYY-MM-DD\"T\"HH24:MI:SS.MS\"Z\"') FROM game.bot_settings_version WHERE version = 3"));
  await sleep(Math.max(0, holds3 - Date.now()) + 15_000);
  rec.step('past its time the host still applies version 2', hostRow().startsWith('2 '), hostRow());

  // ---- 4. Tài Xỉu's crowd numbers (V444): saved on their own, audited.
  await tab(page, 'Kho bot');
  const before = Number(psql('SELECT peak_bettors FROM game.crowd_settings WHERE game_id = 100'));
  const peak = await field(page, 'Người cược lúc đông');
  await peak.fill(String(before + 7));
  await page.locator('.bm-btn.primary', { hasText: 'Lưu đám đông Tài Xỉu' }).click();
  rec.step("Tài Xỉu's crowd saved, the page says so", await shown(page.locator('.bm-saveacts .bm-dim', { hasText: 'Đã lưu' })));
  rec.step("the row holds it, by the admin, audited", psql("SELECT peak_bettors || ' ' || (changed_by IS NOT NULL) FROM game.crowd_settings WHERE game_id = 100") === `${before + 7} true`
    && psql("SELECT count(*) FROM audit.event WHERE action = 'bots.crowd.set'") === '1');

  // ---- The log: three versions, version 2's change, version 3 cancelled.
  await tab(page, 'Nhật ký');
  rec.step('the log lists versions 1-3', await page.locator('.bm-ev').count() === 3);
  rec.step('the log: version 2 changed Sicbo 1200 → 600', await shown(page.locator('.bm-ev', { hasText: 'bản 2' }).locator('li', { hasText: '1200 → 600' })));
  rec.step('the log: version 3 cancelled', await shown(page.locator('.bm-ev', { hasText: 'bản 3 · đã huỷ' })));
  await page.screenshot({ path: path.join(rec.dir, 'log-1280.png'), fullPage: true });

  // ---- 390 px: nothing runs off the side, on every tab.
  await page.setViewportSize({ width: 390, height: 844 });
  for (const label of ['Tổng quan', 'Kho bot', 'Điều chỉnh', 'Nhật ký']) {
    await tab(page, label);
    await sleep(500);
    const narrow = await page.evaluate(() => ({ scroll: document.documentElement.scrollWidth, width: window.innerWidth }));
    rec.step(`${label} at 390 px: nothing runs off the side`, narrow.scroll <= narrow.width + 1, narrow);
    await page.screenshot({ path: path.join(rec.dir, `390-${label.replace(/\s+/g, '-')}.png`), fullPage: true });
  }
  await page.setViewportSize({ width: 1280, height: 900 });
}

async function main() {
  for (const name of ['E2E_PG', 'E2E_ADMIN_URL', 'E2E_ADMIN_USER', 'E2E_ADMIN_PASSWORD', 'E2E_ADMIN_OTPAUTH', 'E2E_CROWD']) {
    if (!process.env[name]) {
      console.error(`${name} is not set`);
      process.exit(2);
    }
  }
  const stamp = new Date().toISOString().replace(/[:.]/g, '-');
  const dir = process.env.E2E_ARTIFACTS_DIR ? path.join(process.env.E2E_ARTIFACTS_DIR, 'bot-admin') : path.join('e2e-artifacts', `bot-admin-${stamp}`);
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
