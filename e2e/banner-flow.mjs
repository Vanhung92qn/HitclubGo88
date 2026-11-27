#!/usr/bin/env node
// Acceptance harness for the lobby's banners and the live-chat button (docs/HOP-DONG-TAI-KHOAN-SANH.md §5; V530, V531): the real web client and the real admin
// page, on a machine of their own, against a real API, game host, worker, admin host and database started here (e2e/banner-local.mjs), under the site's CSP.
//   Admin     signs in, opens "Banner & CSKH": uploads four pictures through the page's own file field, sets each one's click (withdrawal · game 422 · a link ·
//             phone activation) and turns it on through its own controls, puts the game first, sets the two live-chat links.
//   Logged out  the login screen's default banner is the first banner shown (the Api's answer at /rs/static/sun_default_banner/banner0.png).
//   Player    signs up: fetchBanner lists the four, the lobby loads three (the phone one dropped by the client: the player holds more than 100,000), each
//             picture from /api100/gameapi/public/banner/; a click on each lands where it says — the withdrawal popup opens, the lobby's playGame is asked
//             for 422, the link is opened. The live-chat button opens the plain link; a VIP player's opens the VIP one.
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs/promises';
import path from 'node:path';
import zlib from 'node:zlib';
import { chromium } from 'playwright';

const BOOT_MS = 180_000;
const STEP_MS = 30_000;
const SITE = process.env.E2E_SITE;
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

class Recorder {
  constructor(dir) {
    this.dir = dir;
    this.started = Date.now();
    this.steps = [];
    this.pageErrors = [];
    this.httpErrors = [];
    this.csp = [];
    this.adminConsole = [];
    this.calls = [];
  }

  now() { return Date.now() - this.started; }

  step(name, ok, detail) {
    this.steps.push({ atMs: this.now(), name, ok: Boolean(ok), detail });
    console.log(`${ok ? 'ok  ' : 'FAIL'} ${name}${ok || detail === undefined ? '' : ` :: ${JSON.stringify(detail).slice(0, 700)}`}`);
    return Boolean(ok);
  }

  async save() {
    await fs.mkdir(this.dir, { recursive: true });
    await fs.writeFile(path.join(this.dir, 'steps.json'), JSON.stringify(this.steps, null, 1));
    await fs.writeFile(path.join(this.dir, 'calls.json'), JSON.stringify(this.calls, null, 1));
    await fs.writeFile(path.join(this.dir, 'errors.json'), JSON.stringify({ page: this.pageErrors, http: this.httpErrors, csp: this.csp, admin: this.adminConsole }, null, 1));
  }
}

function psql(sql) {
  const run = spawnSync(process.env.E2E_PSQL ?? 'psql', [process.env.E2E_PG, '-Atc', sql], { encoding: 'utf8', env: { ...process.env, PGCLIENTENCODING: 'UTF8' } });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}

// RFC 6238 with the otpauth URI's own parameters, as e2e/naprut-flow.mjs.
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

// A real PNG of one colour, 516 × 846 (the size the page suggests): signature, IHDR, IDAT, IEND, each CRC right.
function png(rgb, width = 516, height = 846) {
  const crcTable = Array.from({ length: 256 }, (_, n) => { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; return c >>> 0; });
  const crc = (buf) => { let c = 0xffffffff; for (const b of buf) c = crcTable[(c ^ b) & 0xff] ^ (c >>> 8); return (c ^ 0xffffffff) >>> 0; };
  const chunk = (kind, data) => {
    const length = Buffer.alloc(4); length.writeUInt32BE(data.length);
    const body = Buffer.concat([Buffer.from(kind, 'ascii'), data]);
    const sum = Buffer.alloc(4); sum.writeUInt32BE(crc(body));
    return Buffer.concat([length, body, sum]);
  };
  const header = Buffer.alloc(13);
  header.writeUInt32BE(width, 0); header.writeUInt32BE(height, 4); header[8] = 8; header[9] = 2;
  const row = Buffer.concat([Buffer.from([0]), Buffer.from(Array.from({ length: width }, () => rgb).flat())]);
  const raw = Buffer.concat(Array.from({ length: height }, () => row));
  return Buffer.concat([Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]), chunk('IHDR', header), chunk('IDAT', zlib.deflateSync(raw)), chunk('IEND', Buffer.alloc(0))]);
}

const sha256 = (buf) => crypto.createHash('sha256').update(buf).digest('hex');

// The page's own helpers, on the client's components (looked up by their registered class names), as e2e/naprut-flow.mjs.
function pageHelpers() {
  window.__nt = {
    cls(name) { return window.cc && cc.js.getClassByName(name); },
    components(name) {
      const scene = window.cc && cc.director.getScene();
      if (!scene) return [];
      return scene.getComponentsInChildren(cc.Component).filter((c) => cc.js.getClassName(c) === name && c.node && c.node.activeInHierarchy);
    },
    component(name) { return this.components(name)[0] || null; },
    lobby() { const c = this.cls('LobbyViewController'); return c ? c.instance : null; },
    lobbyState() {
      const lobby = this.lobby();
      return { ready: Boolean(lobby), loggedIn: Boolean(lobby && lobby.loggedin_node && lobby.loggedin_node.active), name: lobby && lobby.lb_name ? lobby.lb_name.string : null };
    },
    // The banner view as the lobby holds it: the sprite names of the pictures it loaded, and the one shown.
    banners() {
      const b = this.component('Banner');
      if (!b) return null;
      return { loaded: (b.sprFrame_banners || []).map((f) => f && f.name), shown: b.spr_banner && b.spr_banner.spriteFrame ? b.spr_banner.spriteFrame.name : null };
    },
    // A click on the loaded picture named `name`, as the client's own TOUCH_END would make it (BannerView.ts:66-81 then :83).
    clickBanner(name) {
      const b = this.component('Banner');
      const frame = b && (b.sprFrame_banners || []).find((f) => f && f.name === name);
      if (!frame) return false;
      b.spr_banner.spriteFrame = frame;
      b.clickOnBanner();
      return true;
    },
  };
  // What the client asked the browser to open: desktop's sys.openURL is window.open (BannerView.ts:92, LobbyViewController.ts:507,517).
  const open = window.open;
  window.open = function opened(url, ...rest) {
    (window.__opened = window.__opened || []).push(String(url));
    return open.call(this, url, ...rest);
  };
  document.addEventListener('securitypolicyviolation', (e) => {
    (window.__csp = window.__csp || []).push(`${e.violatedDirective} ${e.blockedURI}`);
  });
}

function attach(page, rec, who) {
  page.on('pageerror', (e) => rec.pageErrors.push({ who, atMs: rec.now(), text: `${e.name}: ${e.message}`.slice(0, 600) }));
  page.on('console', (m) => {
    const text = m.text();
    if (m.type() === 'error' && !text.includes('Failed to load resource')) rec.pageErrors.push({ who, atMs: rec.now(), text: `console: ${text}`.slice(0, 600) });
  });
  page.on('response', async (response) => {
    const url = new URL(response.url());
    if (response.status() >= 500) rec.httpErrors.push({ who, atMs: rec.now(), url: url.pathname, status: response.status() });
    const banner = url.pathname.startsWith('/api100/gameapi/public/banner/') || url.pathname.startsWith('/rs/static/sun_default_banner/');
    if (url.pathname === '/gw/sa/' || url.pathname === '/api100/gameapi/public/user/vip' || url.pathname === '/id' || banner) {
      const call = { who, atMs: rec.now(), path: url.pathname, command: url.searchParams.get('command') ?? url.pathname, status: response.status(), type: response.headers()['content-type'] };
      if (url.pathname === '/id') call.sent = (response.request().postData() ?? '').replace(/"password":"[^"]*"/g, '"password":"…"').slice(0, 300);
      rec.calls.push(call);
      try {
        if (banner) {
          const body = await response.body();
          call.sha256 = sha256(body);
          call.bytes = body.length;
        } else {
          call.body = await response.json();
        }
      } catch {
        call.body = null;
      }
    }
  });
  page.on('dialog', (d) => d.dismiss().catch(() => {}));
}

const waitFor = async (page, predicate, arg, timeoutMs = STEP_MS) => {
  try {
    await page.waitForFunction(predicate, arg, { timeout: timeoutMs, polling: 100 });
    return true;
  } catch {
    return false;
  }
};

const shot = (page, rec, name) => page.screenshot({ path: path.join(rec.dir, `${name}.png`) }).catch(() => {});

// Where a link the client opened went: this page (web mobile: window.location.href) or a new tab (desktop: sys.openURL → window.open), BannerView.ts:87-93,
// LobbyViewController.ts:500-509.
const openedAt = async (context, page, prefix) => {
  const asked = await page.evaluate(() => window.__opened || []).catch(() => []);
  return asked.find((u) => u.startsWith(prefix)) ?? [page, ...context.pages()].map((p) => (p.isClosed() ? '' : p.url())).find((u) => u.startsWith(prefix)) ?? null;
};

async function poll(fn, timeoutMs = STEP_MS, everyMs = 200) {
  const until = Date.now() + timeoutMs;
  while (Date.now() < until) {
    const value = await fn();
    if (value) return value;
    await sleep(everyMs);
  }
  return null;
}

// ---- The admin's part: everything through its page.
async function adminSetUp(admin, rec, files) {
  await admin.goto(process.env.E2E_ADMIN_URL, { waitUntil: 'load', timeout: 60_000 });
  const signedIn = await admin.evaluate(async (body) => {
    const res = await fetch('/api/admin/login', { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify(body) });
    return res.status;
  }, { username: process.env.E2E_ADMIN_USER, password: process.env.E2E_ADMIN_PASSWORD, totp: totp(process.env.E2E_ADMIN_OTPAUTH) });
  if (!rec.step('the admin signs in with its password and its TOTP code', signedIn === 200, signedIn)) return false;
  await admin.reload({ waitUntil: 'load' });
  await admin.locator('.nav-item', { hasText: 'Banner & CSKH' }).first().click();
  if (!rec.step('the admin opens "Banner & CSKH"', await admin.locator('h1', { hasText: 'Banner & CSKH' }).first().waitFor({ timeout: STEP_MS }).then(() => true, () => false))) return false;

  // Four pictures through the page's own file field; each shows its checks first, then "Tải ảnh lên".
  for (const [i, file] of files.entries()) {
    await admin.locator('.bn-add input[type=file]').setInputFiles({ name: `banner${i}.png`, mimeType: 'image/png', buffer: file.bytes });
    if (!rec.step(`picture ${i + 1}: the page reads it 516 × 846 before sending`, await admin.locator('.bn-add .bn-tag', { hasText: '516 × 846' }).first().waitFor({ timeout: STEP_MS }).then(() => true, () => false))) return false;
    await admin.locator('.bn-add .bn-primary').click();
    if (!rec.step(`picture ${i + 1} uploaded: a banner, off`, await admin.locator('.bn-row').nth(i).waitFor({ timeout: STEP_MS }).then(() => true, () => false))) return false;
  }
  await shot(admin, rec, 'admin-uploaded');

  // Each banner's click, set and saved, then turned on — the page's own select, fields and switch.
  for (const [i, file] of files.entries()) {
    const row = admin.locator('.bn-row').nth(i);
    await row.locator('select').first().selectOption(String(file.action));
    if (file.action === 1) await row.locator('.bn-form input:not([type=datetime-local])').first().fill(file.link);
    if (file.action === 2) await row.locator('select').nth(1).selectOption(String(file.gameId));
    if (file.window) {
      // Typed in Vietnam time, as the page asks: from an hour ago until tomorrow — shown now.
      const vn = (ms) => new Date(Date.now() + ms + 7 * 3600_000).toISOString().slice(0, 16);
      await row.locator('input[type=datetime-local]').nth(0).fill(vn(-3600_000));
      await row.locator('input[type=datetime-local]').nth(1).fill(vn(24 * 3600_000));
    }
    await row.locator('.bn-primary', { hasText: 'Lưu' }).click();
    await poll(async () => (await row.locator('.bn-primary', { hasText: 'Lưu' }).isDisabled()) || null, 10_000);
    await row.locator('.bn-switch').click();
    if (!rec.step(`banner ${i + 1} set (${file.label}) and on`, await row.locator('.bn-state', { hasText: 'Đang hiện' }).waitFor({ timeout: STEP_MS }).then(() => true, () => false))) return false;
  }

  // The game's banner up to first: the login screen's picture.
  await admin.locator('.bn-row').nth(1).locator('.bn-icon-btn', { hasText: '↑' }).click();
  if (!rec.step('the game banner moved first, marked as the login screen\'s picture',
    await admin.locator('.bn-row').first().locator('.bn-tag.gold').waitFor({ timeout: STEP_MS }).then(() => true, () => false))) return false;

  // The two live-chat links.
  await admin.locator('.bn-field input').nth(0).fill(`${SITE}/cskh-thuong`);
  await admin.locator('.bn-field input').nth(1).fill(`${SITE}/cskh-vip`);
  await admin.locator('.bn-card .bn-primary', { hasText: 'Lưu link' }).click();
  const links = await poll(() => psql('SELECT chat_url || \' \' || vip_chat_url FROM game.lobby_support') || null, 10_000);
  if (!rec.step('the live-chat links saved', links === `${SITE}/cskh-thuong ${SITE}/cskh-vip`, links)) return false;
  await shot(admin, rec, 'admin-set');
  const span = psql("SELECT round(extract(epoch FROM ends_at - starts_at) / 3600) FROM game.lobby_banner WHERE action = 1");
  rec.step('the link banner window, typed in Vietnam time, saved as 25 hours from an hour ago', span === '25', span);
  const audited = Number(psql("SELECT count(*) FROM audit.event WHERE action LIKE 'lobby.banner.%' OR action = 'lobby.support.links'"));
  return rec.step('every change audited: 4 uploads, 4 saves, 4 switches, 1 move, the links', audited === 14, audited);
}

async function player(context, rec, who, account, { vip }) {
  const page = await context.newPage();
  attach(page, rec, who);
  await page.goto(process.env.BASE_URL, { waitUntil: 'commit', timeout: BOOT_MS });
  if (!rec.step(`${who}: the lobby is ready, logged out`, await waitFor(page, () => {
    const s = window.__nt && window.__nt.lobbyState();
    const popups = window.__nt && window.__nt.cls('PopupController');
    return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
  }, null, BOOT_MS))) return null;

  await page.evaluate(() => { const lobby = window.__nt.lobby(); lobby.btn_register.node.emit('click', lobby.btn_register); });
  if (!rec.step(`${who}: the register popup opens`, await waitFor(page, () => Boolean(window.__nt.component('RegisterPopup'))))) return null;
  await page.evaluate((p) => {
    const r = window.__nt.component('RegisterPopup');
    r.edtBox_username.string = p.username;
    r.edtBox_password.string = p.password;
    r.edtBox_retype_password.string = p.password;
    r.edtBox_displayname.string = p.displayName;
    r.registerAcc();
  }, account);
  if (!rec.step(`${who}: signed up, logged in`, await waitFor(page, (name) => { const s = window.__nt.lobbyState(); return s.loggedIn && s.name === name; }, account.displayName))) {
    await shot(page, rec, `${who}-signup-failed`);
    return null;
  }
  if (vip) psql(`UPDATE identity.player SET label = 7 WHERE username = '${account.username}'`);
  return page;
}

async function run(browser, admin, rec, accounts) {
  const files = [
    { label: 'rút tiền', action: 4, bytes: png([200, 40, 40]), command: 'banner_cashout_' },
    { label: 'game 422', action: 2, gameId: 422, bytes: png([40, 160, 60]), command: 'banner_game_' },
    { label: 'link, with a window', action: 1, link: `${SITE}/su-kien-banner`, window: true, bytes: png([40, 60, 200]), command: `*openurl*${SITE}/su-kien-banner` },
    { label: 'kích hoạt SĐT', action: 5, bytes: png([220, 180, 30]), command: 'banner_activate' },
  ];
  files[1].command = 'banner_slot_422';
  if (!await adminSetUp(admin, rec, files)) return;

  const context = await browser.newContext({ viewport: { width: 1400, height: 720 }, serviceWorkers: 'block', ignoreHTTPSErrors: true });
  await context.addInitScript(pageHelpers);
  // A tab the client opened: where it went, and why it did not load if it did not (artifacts only).
  context.on('page', (p) => p.on('requestfailed', (r) => rec.calls.push({ who: 'tab', atMs: rec.now(), path: r.url(), failure: r.failure()?.errorText })));

  // ---- The login screen's default banner: the first shown (the game's), from the Api.
  const page = await player(context, rec, 'player', accounts[0], { vip: false });
  if (!page) return;
  const firstDefault = rec.calls.find((c) => c.path === '/rs/static/sun_default_banner/banner0.png' && c.status === 200);
  rec.step('the login screen loaded its default banner from the Api, and it is the first banner shown (game 422)',
    firstDefault && firstDefault.sha256 === sha256(files[1].bytes) && firstDefault.type === 'image/png', firstDefault);

  // ---- After the login: fetchBanner, the pictures, what the lobby holds.
  const listed = await poll(() => rec.calls.find((c) => c.who === 'player' && c.command === 'fetchBanner' && c.body));
  const items = listed?.body?.data?.items ?? [];
  rec.step('fetchBanner lists the four, in order, with the commands the client reads',
    items.length === 4 && items.map((i) => i.url).join('|') === [files[1], files[0], files[2], files[3]].map((f) => f.command).join('|'), items);
  const pictures = await poll(() => {
    const got = rec.calls.filter((c) => c.who === 'player' && c.path.startsWith('/api100/gameapi/public/banner/') && c.status === 200);
    return got.length >= 3 ? got : null;
  });
  rec.step('the lobby loaded three pictures from /api100/gameapi/public/banner/, byte for byte the uploaded ones (the phone banner not even asked)',
    pictures && pictures.length === 3 && [files[0], files[1], files[2]].every((f) => pictures.some((p) => p.sha256 === sha256(f.bytes)))
      && !pictures.some((p) => p.path.includes('banner_activate-')), pictures?.map((p) => p.path));
  const held = await poll(() => page.evaluate(() => { const b = window.__nt.banners(); return b && b.loaded.length === 3 ? b : null; }));
  rec.step('the lobby holds the three, the phone one dropped by the client (the player holds more than 100,000)',
    held && ['banner_cashout_', 'banner_slot_422', files[2].command].every((n) => held.loaded.includes(n)), held);
  await sleep(1_500);
  await shot(page, rec, 'lobby-banners');

  // ---- Each click lands where it says.
  await page.evaluate(() => window.__nt.clickBanner('banner_cashout_'));
  rec.step('a click on the withdrawal banner opens the withdrawal popup', await waitFor(page, () => Boolean(window.__nt.component('CashoutPopup'))));
  await shot(page, rec, 'click-cashout');
  await page.evaluate(() => { const c = window.__nt.component('CashoutPopup'); if (c) c.hide(); });
  await waitFor(page, () => !window.__nt.component('CashoutPopup'), null, 10_000);

  const asked = await page.evaluate(() => {
    const lobby = window.__nt.lobby();
    const played = [];
    const real = lobby.playGame;
    lobby.playGame = (gid) => { played.push(gid); };
    window.__nt.clickBanner('banner_slot_422');
    lobby.playGame = real;
    return played;
  });
  rec.step('a click on the game banner asks the lobby to play game 422', asked.length === 1 && asked[0] === 422, asked);

  await page.evaluate((name) => window.__nt.clickBanner(name), files[2].command);
  const left = await poll(() => openedAt(context, page, `${SITE}/su-kien-banner`));
  rec.step('a click on the link banner opens the link', left === `${SITE}/su-kien-banner`, { left, pages: context.pages().map((p) => p.url()) });

  // ---- The live-chat button: the plain link for a player, the VIP one for a VIP.
  for (const [who, account, vip, expected] of [['plain', accounts[1], false, '/cskh-thuong'], ['vip', accounts[2], true, '/cskh-vip']]) {
    const chat = await player(context, rec, who, account, { vip });
    if (!chat) return;
    await chat.evaluate(() => { const lobby = window.__nt.lobby(); lobby.btn_livechat.node.emit('click', lobby.btn_livechat); });
    const answered = await poll(() => rec.calls.find((c) => c.who === who && c.path === '/api100/gameapi/public/user/vip' && c.body));
    const went = await poll(() => openedAt(context, chat, SITE + expected));
    rec.step(`${who}: the live-chat button asks user/vip (is_vip ${vip}) and opens ${expected}`,
      answered?.body?.data?.result?.[0]?.is_vip === vip && went === SITE + expected, { answered: answered?.body, went, urls: context.pages().map((p) => p.url()) });
  }

  // ---- The default banner follows the order: the withdrawal banner first now, so a fresh logged-out page shows it.
  await admin.locator('.bn-row').nth(1).locator('.bn-icon-btn', { hasText: '↑' }).click();
  await admin.locator('.bn-row').first().locator('.bn-tag.gold').waitFor({ timeout: STEP_MS }).catch(() => {});
  const fresh = await browser.newContext({ viewport: { width: 1400, height: 720 }, serviceWorkers: 'block', ignoreHTTPSErrors: true });
  await fresh.addInitScript(pageHelpers);
  const out = await fresh.newPage();
  attach(out, rec, 'logged-out');
  await out.goto(process.env.BASE_URL, { waitUntil: 'commit', timeout: BOOT_MS });
  const second = await poll(() => rec.calls.find((c) => c.who === 'logged-out' && c.path === '/rs/static/sun_default_banner/banner0.png' && c.status === 200), BOOT_MS);
  rec.step('reordered, the login screen\'s banner is the new first (the withdrawal\'s), with no deploy', second?.sha256 === sha256(files[0].bytes), second);
  await waitFor(out, () => { const b = window.__nt.banners(); return b && b.shown && b.shown.includes('sun_default_banner'); }, null, BOOT_MS);
  await sleep(1_000);
  await shot(out, rec, 'login-screen-banner');

  const csp = [];
  for (const p of context.pages().concat(fresh.pages())) {
    if (!p.isClosed()) csp.push(...await p.evaluate(() => window.__csp || []).catch(() => []));
  }
  rec.step('no CSP violation', csp.length === 0, csp);
  rec.step('no 5xx', rec.httpErrors.length === 0, rec.httpErrors);
  rec.step('no page error', rec.pageErrors.length === 0, rec.pageErrors.slice(0, 8));
  rec.step('no admin page error', rec.adminConsole.length === 0, rec.adminConsole.slice(0, 8));
}

async function main() {
  for (const name of ['BASE_URL', 'E2E_PG', 'E2E_SITE', 'E2E_ADMIN_URL', 'E2E_ADMIN_USER', 'E2E_ADMIN_PASSWORD', 'E2E_ADMIN_OTPAUTH']) {
    if (!process.env[name]) {
      console.error(`${name} is not set`);
      process.exit(2);
    }
  }
  const stamp = new Date().toISOString().replace(/[:.]/g, '-');
  const dir = process.env.E2E_ARTIFACTS_DIR ?? path.join('e2e-artifacts', `banner-${stamp}`);
  await fs.mkdir(dir, { recursive: true });
  const rec = new Recorder(dir);
  const suffix = stamp.slice(11, 19).replace(/-/g, '');
  const accounts = ['a', 'b', 'c'].map((x) => ({ username: `bnr${x}${suffix}`, password: 'secret123', displayName: `bn${x}${suffix}` }));
  const browser = await chromium.launch({
    executablePath: process.env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    headless: true,
    args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist', '--window-size=1400,800'],
  });
  let failed = false;
  try {
    const adminContext = await browser.newContext({ viewport: { width: 1400, height: 1100 }, ignoreHTTPSErrors: true });
    const admin = await adminContext.newPage();
    admin.on('console', (m) => { if (m.type() === 'error' && !m.text().includes('Failed to load resource')) rec.adminConsole.push(m.text()); });
    admin.on('pageerror', (e) => rec.adminConsole.push(String(e)));
    await run(browser, admin, rec, accounts);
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
