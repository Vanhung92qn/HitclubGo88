#!/usr/bin/env node
// Drives the real admin page of one player (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §2, part A) on the local stack of
// e2e/player-detail-admin-local.mjs: a player made by the worker's own create-account (its grant, its login), given a verified number, an
// email, a mail and an admin's act on it. The superadmin signs in with its password and the TOTP code of its otpauth URI, opens Quản lý ›
// Người chơi, opens the player from the list, and the page says who it is (the number and the email in full), its main account holding
// the grant, today's net, the seats it holds (none); then each tab — the statement's grant, the login and its address, the mail, the
// admin's act —, an open Đào Vàng session (its stake is out of the main account: a tile, and where the player is), and back to the list.
// At 1280 and 400 px, no page error, no 5xx, no CSP violation.
//
// Environment (set by e2e/player-detail-admin-local.mjs):
//   E2E_ADMIN_URL       the admin host's own https origin
//   E2E_ADMIN_USER      the admin the runner bootstrapped, and E2E_ADMIN_PASSWORD its password
//   E2E_ADMIN_OTPAUTH   the otpauth:// URI the bootstrap printed (its secret makes the codes)
//   E2E_PLAYER, E2E_PLAYER_ID, E2E_GRANT  the player the runner made and the coins it was granted
//   E2E_ARTIFACTS_DIR   where the screenshots and steps go
//   E2E_CHROME          the browser (default the machine's Chrome)
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const STEP_MS = 30_000;

const steps = [];
const pageErrors = [];
const httpErrors = [];
function step(name, ok, detail) {
  steps.push({ name, ok: Boolean(ok), detail });
  console.log(`${ok ? 'ok  ' : 'FAIL'} player-detail: ${name}${ok || detail === undefined ? '' : ` :: ${JSON.stringify(detail).slice(0, 600)}`}`);
  return Boolean(ok);
}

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

function psql(sql) {
  const run = spawnSync(process.env.E2E_PSQL ?? 'psql', [process.env.E2E_PG, '-v', 'ON_ERROR_STOP=1', '-Atc', sql], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}

// Gone from the page (the page reads again after a write): waited for, never counted at once.
const gone = (locator, timeout = STEP_MS) => locator.first().waitFor({ state: 'detached', timeout }).then(() => true, () => false);

const shown = (locator, timeout = STEP_MS) => locator.first().waitFor({ timeout }).then(() => true, () => false);
const vnd = (n) => Number(n).toLocaleString('vi-VN');

async function run(page, dir) {
  const player = process.env.E2E_PLAYER;
  const grant = vnd(process.env.E2E_GRANT);
  await page.addInitScript(() => {
    window.__csp = [];
    document.addEventListener('securitypolicyviolation', (e) => window.__csp.push(`${e.violatedDirective} ${e.blockedURI}`));
  });
  await page.goto(process.env.E2E_ADMIN_URL, { waitUntil: 'load', timeout: 60_000 });
  const signedIn = await page.evaluate(async (body) => {
    const res = await fetch('/api/admin/login', { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify(body) });
    return res.status;
  }, { username: process.env.E2E_ADMIN_USER, password: process.env.E2E_ADMIN_PASSWORD, totp: totp(process.env.E2E_ADMIN_OTPAUTH) });
  if (!step('the admin signs in with its password and its TOTP code', signedIn === 200, signedIn)) return;
  await page.reload({ waitUntil: 'load' });

  // ---- The list, then the player from it.
  await page.locator('.nav-item', { hasText: 'Người chơi' }).first().click();
  const open = page.locator('button.pd-open', { hasText: `@${player}` });
  if (!step('the list shows the player, a button that opens it', await shown(open), player)) return;
  // Version 2 (the owner, 2026-11-27): the row's money button gave way to "Chi tiết", which opens the page.
  const row = page.locator('tbody tr', { has: open });
  step('the list has no money button left', await page.locator('.mn-adjust').count() === 0);
  const view = row.locator('button.pd-view', { hasText: 'Chi tiết' });
  if (!step('each row has its "Chi tiết" button', await shown(view))) return;
  await view.first().click();

  const hero = page.locator('.pd-hero');
  step('the page says who the player is', await shown(hero.locator('.pd-name', { hasText: 'pdetailname1' }))
    && await shown(hero.locator('.pd-handle', { hasText: `@${player} · #${process.env.E2E_PLAYER_ID}` })));
  step('a superadmin reads the number and the email in full', await shown(hero.locator('.pd-link', { hasText: '0912345678' }))
    && await shown(hero.locator('dd', { hasText: 'nguyenvana@gmail.com' })));
  step('the player has a live login', await shown(hero.locator('.pd-live')));
  step('the main account holds the grant', await shown(page.locator('.pd-tile.main strong', { hasText: grant })), grant);
  step('the money in and the money out are two tiles', await shown(page.locator('.pd-tile.in', { hasText: 'Đã nạp' }))
    && await shown(page.locator('.pd-tile.out', { hasText: 'Đã rút' }))
    && await page.locator('.pd-tile', { hasText: 'Đã nạp / đã rút' }).count() === 0);
  const motion = await page.evaluate(() => ({
    aurora: getComputedStyle(document.querySelector('.pd-aurora')).animationName,
    tile: getComputedStyle(document.querySelector('.pd-tile')).animationName,
    ring: getComputedStyle(document.querySelector('.pd-avatar.pd-on'), '::after').animationName,
  }));
  step('the page moves: the aurora, the tiles rising, the live ring', motion.aurora === 'pd-aurora' && motion.tile === 'pd-rise' && motion.ring === 'pd-ring', motion);
  step('today\'s net adds up to the grant', await shown(page.locator('.pd-total .pd-net', { hasText: `+${grant}` })), grant);
  step('the player sits nowhere', await shown(page.locator('.pd-empty', { hasText: 'Không ngồi bàn nào' })));
  await page.locator('.pd-seg button', { hasText: 'Trọn đời' }).click();
  step('the lifetime, with no rounds yet, says so', await shown(page.locator('.pd-empty', { hasText: 'Chưa có ván nào' })));
  await page.screenshot({ path: path.join(dir, 'player-detail-1280.png'), fullPage: true });

  // ---- The tabs.
  const tabs = page.locator('.pd-tabs');
  step('the statement lists the grant, the balance after it', await shown(tabs.locator('tbody tr', { hasText: `+${grant}` })));
  await tabs.locator('.pd-tabbar button', { hasText: 'Phiên & thiết bị' }).click();
  step('the logins list the sign-up\'s, live, with its address', await shown(tabs.locator('tbody tr .pd-live'))
    && await shown(tabs.locator('tbody tr td.pd-mono', { hasText: /\d+\.\d+\.\d+\.\d+|::1/ })));
  await tabs.locator('.pd-tabbar button', { hasText: 'Lệnh tiền' }).click();
  step('the money orders: none yet', await shown(tabs.locator('.tbl-empty', { hasText: 'Chưa có lệnh tiền nào' })));
  await tabs.locator('.pd-tabbar button', { hasText: 'Giftcode' }).click();
  step('the giftcodes (a superadmin\'s tab): none', await shown(tabs.locator('.tbl-empty', { hasText: 'Chưa dùng giftcode nào' })));
  await tabs.locator('.pd-tabbar button', { hasText: 'Thư' }).click();
  step('the mail in the box', await shown(tabs.locator('tbody tr', { hasText: 'Chao mung tan thu' })));
  await tabs.locator('.pd-tabbar button', { hasText: 'Nhật ký admin' }).click();
  step('the admin\'s act on the player, its address shown to a superadmin', await shown(tabs.locator('tbody tr', { hasText: 'player.label.set' }))
    && await shown(tabs.locator('tbody tr', { hasText: '198.51.100.4' })));
  await page.screenshot({ path: path.join(dir, 'player-detail-audit-1280.png'), fullPage: true });

  // ---- A phone's width.
  await page.setViewportSize({ width: 400, height: 860 });
  await page.waitForTimeout(400);
  const narrow = await page.evaluate(() => ({ page: document.documentElement.scrollWidth, screen: window.innerWidth }));
  step('at 400 px the page is no wider than the screen', narrow.page <= narrow.screen + 1, narrow);
  await page.screenshot({ path: path.join(dir, 'player-detail-phone.png'), fullPage: true });
  await page.setViewportSize({ width: 1280, height: 900 });

  // ---- An open Đào Vàng session (V1133): the stake it holds is a tile and the session is where the player is; ended, both go.
  const id = process.env.E2E_PLAYER_ID;
  psql(`INSERT INTO game.daovang_session (id, game_id, player_id, login_id, stake, mines, layout, opened, gold, held, watch_token, deadline_at, business_day)
        SELECT nextval('game.daovang_session_id_seq'), 607, ${id}, max(l.id), 250000, 2, 3, '{5,6}', 2, 308000, gen_random_uuid(),
               now() + interval '30 minutes', (now() AT TIME ZONE 'Asia/Ho_Chi_Minh')::date
          FROM identity.login AS l WHERE l.player_id = ${id}`);
  const refresh = page.locator('button.pd-refresh');
  const session = page.locator('.pd-tile.game', { hasText: 'Phiên Đào Vàng đang mở' });
  await refresh.click();
  step('an open Đào Vàng session: its stake, what taking it now pays, and where the player is',
    await shown(session.locator('strong', { hasText: vnd(250000) })) && await shown(session.filter({ hasText: `2 ô vàng · nhận ngay ${vnd(308000)}` }))
    && await shown(page.locator('.pd-seats li', { hasText: 'Phiên Đào Vàng' })));
  await page.screenshot({ path: path.join(dir, 'player-detail-session-1280.png'), fullPage: true });
  psql(`UPDATE game.daovang_session SET status = 2, ended_at = now() WHERE player_id = ${id} AND status = 1`);
  await refresh.click();
  step('the session ended: neither is left', await gone(session) && await shown(page.locator('.pd-empty', { hasText: 'Không ngồi bàn nào' })));

  // ---- Part B1 (docs/THIET-KE-CHI-TIET-NGUOI-CHOI.md §3): the account's writes, each with its reason, each checked in the database.
  const modal = page.locator('.pd-modal');
  const act = async (button, fill) => {
    await hero.locator(button).first().click();
    await modal.waitFor({ timeout: STEP_MS });
    if (fill) await fill();
    await modal.locator('textarea').fill('e2e: thao tác thử của trang');
    await modal.locator('.pd-modal-foot button').last().click();
  };

  await act('button.pd-danger:not(.ghost)', () => modal.locator('.pd-spans button', { hasText: '1 ngày' }).click());
  step('a lock for a day: the pill and a chip say so, the database holds it and no login lives',
    await shown(hero.locator('.pill', { hasText: 'Khoá' })) && await shown(hero.locator('.pd-ban', { hasText: 'Khoá tới' }))
      && psql(`SELECT status FROM identity.player WHERE id = ${id}`) === '2'
      && psql(`SELECT count(*) FROM identity.login WHERE player_id = ${id} AND revoked_at IS NULL`) === '0'
      && psql(`SELECT count(*) FROM identity.login WHERE player_id = ${id} AND revoke_reason = 8`) !== '0');

  await act('button.pd-ok');
  step('an unlock: active again, no chip', await shown(hero.locator('.pill', { hasText: 'Hoạt động' }))
    && await hero.locator('.pd-ban').count() === 0 && psql(`SELECT status FROM identity.player WHERE id = ${id}`) === '1');

  const hashBefore = psql(`SELECT md5(password_hash) FROM identity.player WHERE id = ${id}`);
  await act('button:has-text("Đặt lại mật khẩu")');
  const drawn = await modal.locator('.pd-password-box code').textContent({ timeout: STEP_MS }).catch(() => '');
  step('a new password, shown once, 12 characters; the hash changed', /^[A-Za-z2-9]{12}$/.test(drawn ?? '')
    && psql(`SELECT md5(password_hash) FROM identity.player WHERE id = ${id}`) !== hashBefore, drawn?.length);
  await modal.locator('.pd-modal-foot button', { hasText: 'Đã ghi lại' }).click();
  step('the password lives nowhere but that box: not in the audit', psql(`SELECT count(*) FROM audit.event WHERE detail::text LIKE '%${drawn}%'`) === '0');

  await act('button:has-text("Đổi tên")', () => modal.locator('input').first().fill('pdrenamed1'));
  step('a new name shows at once', await shown(hero.locator('.pd-name', { hasText: 'pdrenamed1' }))
    && psql(`SELECT display_name FROM identity.player WHERE id = ${id}`) === 'pdrenamed1');

  // ---- Part B2 (§4): a ban of the family of Bầu Cua at once, then its lift, each checked in the database.
  const inForce = () => psql(`SELECT count(*) FROM identity.player_restriction WHERE player_id = ${id} AND what = 2 AND lifted_at IS NULL`);
  let offered = [];
  await act('button:has-text("Cấm game")', async () => {
    offered = (await modal.locator('.pd-games .pd-spans button').allTextContents()).sort();
    await modal.locator('.pd-family-name', { hasText: 'Bầu Cua' }).click();
    await modal.locator('.pd-spans button', { hasText: '1 ngày' }).click();
    await page.screenshot({ path: path.join(dir, 'player-detail-ban-dialog.png') });
  });
  // Every game this line's portals play, each once: the switches but the nine of the Sunwin wire.
  const played = Number(psql('SELECT count(*) FROM game.game_switch WHERE game_id NOT IN (1, 2, 4, 5, 7, 8, 400, 407, 420)'));
  step('the ban dialog offers every game the portals play, each once', offered.length === played && new Set(offered).size === played
    && !offered.some((name) => /^Game \d/.test(name)), [offered.length, played]);
  step('a ban of the family of Bầu Cua: its chips, four rows in force, its logins untouched',
    await shown(hero.locator('.pd-ban', { hasText: 'Cấm Bầu Cua 4 ô tới' })) && inForce() === '4'
      && psql(`SELECT string_agg(game_id::text, ',' ORDER BY game_id) FROM identity.player_restriction WHERE player_id = ${id} AND what = 2 AND lifted_at IS NULL`) === '323,2012,3012,4012');
  await act('button:has-text("Gỡ cấm game")');
  step('the lift of all four: no chip, nothing in force',
    await gone(hero.locator('.pd-ban', { hasText: 'Cấm ' })) && inForce() === '0');

  // Every group pressed: more games than one call names (64), so the page sends them in turns.
  await act('button:has-text("Cấm game")', async () => {
    for (const group of await modal.locator('.pd-family-name').all()) await group.click();
    await modal.locator('.pd-spans button', { hasText: '1 ngày' }).click();
  });
  step('a ban of every group at once: every game the portals play is in force, six named and the others counted', played > 64
    && await gone(modal) && await shown(hero.locator('.pd-ban', { hasText: `và ${played - 6} mục khác` })) && await hero.locator('.pd-ban').count() === 7
    && inForce() === String(played), [played, inForce()]);
  await page.screenshot({ path: path.join(dir, 'player-detail-banned-everywhere-1280.png'), fullPage: true });
  await act('button:has-text("Gỡ cấm game")');
  step('and the lift of them all: no chip, nothing in force',
    await gone(hero.locator('.pd-ban', { hasText: 'Cấm ' })) && inForce() === '0', inForce());

  // ---- Part B3 (§5): the chat closed everywhere for a day, then in the family of Xóc Đĩa for good; then all of it lifted.
  const muted = () => psql(`SELECT count(*) FROM identity.player_restriction WHERE player_id = ${id} AND what = 3 AND lifted_at IS NULL`);
  await act('button:has-text("Khoá chat")', () => modal.locator('.pd-spans button', { hasText: '1 ngày' }).click());
  step('a chat ban everywhere: its chip, one row with no game',
    await shown(hero.locator('.pd-ban', { hasText: 'Khoá chat mọi game tới' }))
      && psql(`SELECT count(*) FROM identity.player_restriction WHERE player_id = ${id} AND what = 3 AND lifted_at IS NULL AND game_id IS NULL`) === '1');
  await act('button:has-text("Khoá chat")', async () => {
    await modal.locator('.pd-spans button', { hasText: 'Chọn game' }).click();
    await modal.locator('.pd-family-name', { hasText: 'Xóc Đĩa' }).click();
    await modal.locator('.pd-spans button', { hasText: 'Vĩnh viễn' }).click();
    await page.screenshot({ path: path.join(dir, 'player-detail-mute-dialog.png') });
  });
  step('a chat ban of the family of Xóc Đĩa, for good: its chips, four rows in force (the everywhere one kept)',
    await shown(hero.locator('.pd-ban', { hasText: 'Khoá chat Xóc Đĩa SevenGates' })) && muted() === '4'
      && psql(`SELECT string_agg(coalesce(game_id::text, 'all'), ',' ORDER BY game_id NULLS FIRST) FROM identity.player_restriction WHERE player_id = ${id} AND what = 3 AND lifted_at IS NULL`) === 'all,321,2009,2306', muted());
  await page.screenshot({ path: path.join(dir, 'player-detail-muted-1280.png'), fullPage: true });
  await act('button:has-text("Gỡ khoá chat")');
  step('the lift of everywhere and the three games: no chat chip, nothing in force',
    await gone(hero.locator('.pd-ban', { hasText: 'Khoá chat' })) && muted() === '0');

  await tabs.locator('.pd-tabbar button', { hasText: 'Hạn chế' }).click();
  step('the restrictions tab keeps the lock, lifted', await shown(tabs.locator('tbody tr', { hasText: 'Khoá tài khoản' }))
    && await shown(tabs.locator('tbody tr', { hasText: 'gỡ lúc' })));

  await act('button.pd-danger.ghost:has-text("Đóng vĩnh viễn")', () => modal.locator('.pd-field input').last().fill(player));
  step('a closing for good: closed, its chip, status 3', await shown(hero.locator('.pill', { hasText: 'Đã đóng' }))
    && await shown(hero.locator('.pd-ban', { hasText: 'Đã đóng vĩnh viễn' })) && psql(`SELECT status FROM identity.player WHERE id = ${id}`) === '3');
  await page.screenshot({ path: path.join(dir, 'player-detail-closed-1280.png'), fullPage: true });
  step('fourteen acts audited (lock, unlock, password, name, a ban, its lift, the ban of every game and its lift in two turns each, two chat bans, their lift, closing)', psql(`SELECT count(*) FROM audit.event WHERE target = 'player:${id}' AND action IN ('player.lock', 'player.unlock', 'player.password.reset', 'player.rename', 'player.game.ban', 'player.game.lift', 'player.chat.ban', 'player.chat.lift', 'player.close')`) === '14');

  // ---- Back to the list: a closed account leaves it, and comes back when asked for by its status.
  await page.locator('.pd-back').first().click();
  await page.waitForTimeout(800);
  step('back to the list, the closed account not in it', await page.locator('button.pd-open', { hasText: `@${player}` }).count() === 0);
  await page.locator('select[aria-label="Trạng thái"]').selectOption('3');
  step('the status "Đã đóng" lists it', await shown(page.locator('button.pd-open', { hasText: `@${player}` })));

  const csp = await page.evaluate(() => window.__csp ?? []);
  step('no CSP violation', csp.length === 0, csp.slice(0, 6));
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
    await fs.writeFile(path.join(dir, 'player-detail-steps.json'), JSON.stringify(steps, null, 1)).catch(() => {});
    await browser.close();
  }
  console.log(`${failed ? 'FAIL' : 'PASS'} player-detail ${steps.filter((s) => s.ok).length}/${steps.length}`);
  process.exit(failed ? 1 : 0);
}

await main();
