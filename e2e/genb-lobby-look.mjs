#!/usr/bin/env node
// "Mùa & link sảnh" (V830) end to end, on the stack e2e/genb-local.mjs makes (phase lobby-look): an admin changes the look on the admin's
// own page, a player loads the client and finds it.
//   1. the page as the database starts: Noel on, no link; in the client the community panel says "coming soon"
//   2. each season turned on with its button; the client loaded anew is dressed in it
//   3. a link that is not https refused, in the page's words; the four links saved; in the client each button opens its own
// It also takes the pictures the page shows of the seasons: season/<portal>/<season>.webp in the artifacts, to be copied into
// backend/src/Platform.Admin/web/public/season/<portal>/ when a client release changes how a season looks.
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { chromium } from 'playwright';
import { totp } from './totp.mjs';

const env = process.env;
const cfg = {
  base: env.BASE_URL, portal: env.E2E_PORTAL, pg: env.E2E_PG, psql: env.E2E_PSQL, username: env.E2E_USERNAME, password: env.E2E_PASSWORD, artifacts: env.E2E_ARTIFACTS_DIR,
  admin: env.E2E_ADMIN_URL, adminUser: env.E2E_ADMIN_USER, adminPassword: env.E2E_ADMIN_PASSWORD, otpauth: env.E2E_ADMIN_OTPAUTH,
};
if (Object.values(cfg).some((v) => !v)) {
  console.error('genb-lobby-look.mjs is run by e2e/genb-local.mjs (E2E_PHASES=lobby-look)');
  process.exit(2);
}
const SEASONS = (env.E2E_SEASONS ?? '0,1,2,4,5,6,7,3').split(',').map(Number);
const LINKS = { liveChatUrl: 'https://chat.example/room?id=1', telegramUrl: 'https://t.me/example', facebookUrl: 'https://facebook.com/example', hotlines: '0901234567\n0907 654 321' };
// How old the look the Api answers with may be (SimmsJsonProfiles.Fresh), and a second.
const SEEN_BY_THE_API_MS = 6_000;
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
async function until(check, timeoutMs, everyMs = 250) {
  const deadline = Date.now() + timeoutMs;
  for (;;) {
    const found = await check();
    if (found) return found;
    if (Date.now() > deadline) return null;
    await sleep(everyMs);
  }
}
function query(statement) {
  const run = spawnSync(cfg.psql, [cfg.pg, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}
const answerOf = (token) => query(`SELECT answer FROM identity.captcha WHERE token_hash = '\\x${crypto.createHash('sha256').update(token, 'utf8').digest('hex')}'::bytea AND used_at IS NULL`);

let ok = true;
function check(name, passed, detail) {
  console.log(`${passed ? 'PASS' : 'FAIL'} ${name}${passed || detail === undefined ? '' : ` — ${JSON.stringify(detail).slice(0, 600)}`}`);
  ok = ok && Boolean(passed);
  return Boolean(passed);
}

// ---- in the client's page
function installHelpers() {
  window.__opened = [];
  // The client opens a link by clicking an <a target="_blank"> it made (T024/GameUtils.ts:968): kept, not followed.
  const click = HTMLAnchorElement.prototype.click;
  HTMLAnchorElement.prototype.click = function kept() {
    if (this.target === '_blank') window.__opened.push(this.href);
    else click.call(this);
  };
  window.__ll = {
    cls(name) { const m = typeof window.__require === 'function' ? window.__require(name) : null; return (m && (m.default || m[name])) || null; },
    manager(name) { return this.cls(name).getInstance(); },
    live(name) { const s = window.cc && cc.director && cc.director.getScene(); const c = s && this.cls(name); return c ? s.getComponentsInChildren(c).find((x) => x.isValid && x.enabledInHierarchy) || null : null; },
    button(handler) { return cc.director.getScene().getComponentsInChildren(cc.Button).filter((b) => b.clickEvents.some((e) => e.handler === handler)); },
    press(handler) {
      const b = this.button(handler).find((x) => x.enabledInHierarchy && x.interactable);
      if (!b) return false;
      cc.Component.EventHandler.emitEvents(b.clickEvents, new cc.Event.EventCustom('touchend', true));
      b.node.emit('click', b);
      return true;
    },
    logIn(username, password, captcha) {
      const p = this.live('PopupDangNhap');
      p.username.string = username;
      p.password.string = password;
      if (p.textBoxcaptcha) p.textBoxcaptcha.string = captcha;
      if (p.tgAutoLogin) p.tgAutoLogin.isChecked = false;
      const b = p.btnDangNhap;
      cc.Component.EventHandler.emitEvents(b.clickEvents, new cc.Event.EventCustom('touchend', true));
      b.node.emit('click', b);
    },
    inLobby() { const l = this.cls('LobbyViewController') && this.cls('LobbyViewController').Instance; return Boolean(l && l.isValid && this.manager('GamePlayManager').token); },
    season() { return window.__require('RMCThemeConfig').getCurrentTheme(); },
    support() { return Object.fromEntries(['onClickHotLine', 'onClickSupportTelegram', 'onClickFacebook'].map((h) => { const b = this.button(h)[0]; return [h, b.node.active && b.interactable]; })); },
    toast() { return cc.director.getScene().getComponentsInChildren(cc.Label).filter((l) => l.enabledInHierarchy).map((l) => l.string).find((s) => s.startsWith('Tính năng')) || null; },
    hotlines() { const p = this.live('PopupHotline'); return p ? p.getComponentsInChildren(cc.Label).filter((l) => l.enabledInHierarchy).map((l) => l.string) : null; },
  };
}

const { hostname } = new URL(cfg.base);
const browser = await chromium.launch({
  executablePath: env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
  args: [`--host-resolver-rules=MAP ${hostname} 127.0.0.1`],
});
const problems = [];
const noPicture = new Set(); // the page's pictures of the seasons, before the first run made them
const client = await (await browser.newContext({ viewport: { width: 1280, height: 720 }, ignoreHTTPSErrors: true })).newPage();
const admin = await (await browser.newContext({ viewport: { width: 1280, height: 900 }, ignoreHTTPSErrors: true })).newPage();
admin.on('pageerror', (e) => problems.push(`admin: ${e}`));
admin.on('response', (r) => {
  const asked = new URL(r.url()).pathname;
  if (r.status() < 400 || asked === '/api/admin/me') return;
  if (!asked.startsWith('/season/')) problems.push(`admin: ${r.status()} ${asked}`);
  else noPicture.add(asked);
});
await client.addInitScript(installHelpers);
const inClient = (fn, arg) => client.evaluate(fn, arg);
const shot = (page, name, options) => page.screenshot({ path: path.join(cfg.artifacts, `look-${cfg.portal}-${name}.png`), ...options });

// The client loaded anew, logged in (it keeps its session over a reload), its lobby drawn.
async function enter() {
  await client.goto(cfg.base);
  let pressed = 0;
  const inLobby = () => inClient(() => window.__ll.inLobby()).catch(() => false);
  const shown = await until(async () => {
    if (await inLobby()) return 'lobby';
    if (await inClient(() => Boolean(window.__ll.live('PopupDangNhap') && window.__ll.manager('CaptchaManager').getToken())).catch(() => false)) return 'login';
    if (Date.now() - pressed > 5_000 && await inClient(() => window.__ll.press('onClickDangNhap')).catch(() => false)) pressed = Date.now();
    return null;
  }, 150_000);
  if (!shown) throw new Error('neither the lobby nor the login popup');
  if (shown === 'lobby') {
    await sleep(7_000);
    return;
  }
  for (let tries = 0; tries < 3; tries += 1) {
    await sleep(1_200); // PopupDangNhap.checkTimeLogin drops a press within 1 s of the one before
    const captcha = answerOf(await inClient(() => window.__ll.manager('CaptchaManager').getToken()));
    await inClient(([u, p, c]) => window.__ll.logIn(u, p, c), [cfg.username, cfg.password, captcha]);
    if (await until(inLobby, 40_000)) {
      await sleep(7_000);
      return;
    }
  }
  throw new Error('not logged in');
}

// A picture of 640 × 360 from a screenshot, by the browser's own encoder.
async function small(png) {
  const page = await browser.newPage();
  const webp = await page.evaluate(async (base64) => {
    const bitmap = await createImageBitmap(new Blob([Uint8Array.from(atob(base64), (c) => c.charCodeAt(0))]));
    const canvas = new OffscreenCanvas(640, 360);
    const g = canvas.getContext('2d');
    g.imageSmoothingQuality = 'high';
    g.drawImage(bitmap, 0, 0, 640, 360);
    const bytes = new Uint8Array(await (await canvas.convertToBlob({ type: 'image/webp', quality: 0.8 })).arrayBuffer());
    return btoa(Array.from(bytes, (b) => String.fromCharCode(b)).join(''));
  }, png.toString('base64'));
  await page.close();
  return Buffer.from(webp, 'base64');
}

async function main() {
  // 1.
  await admin.goto(cfg.admin, { waitUntil: 'load' });
  const signedIn = await admin.evaluate(async (body) => (await fetch('/api/admin/login', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) })).status,
    { username: cfg.adminUser, password: cfg.adminPassword, totp: totp(cfg.otpauth) });
  if (!check('the admin signs in', signedIn === 200, signedIn)) return;
  await admin.reload({ waitUntil: 'load' });
  await admin.locator('.nav-item', { hasText: 'Mùa & link sảnh' }).first().click();
  await admin.locator('.ll-season').first().waitFor();
  const lit = () => admin.locator('.ll-season.on').getAttribute('data-season');
  check('the page: eight seasons, Noel on', await admin.locator('.ll-season').count() === 8 && await lit() === '3', await lit());
  await enter();
  check('the client is in Noel, the hotline and both community buttons off', await inClient(() => window.__ll.season()) === 3
    && Object.values(await inClient(() => window.__ll.support())).every((on) => !on), await inClient(() => window.__ll.support()));
  await inClient(() => window.__ll.press('onClickMenu'));
  await sleep(1_200);
  await shot(client, 'menu');
  await inClient(() => window.__ll.press('onClickMenuListHoTro'));
  check('"Cộng đồng" with no link says "coming soon"', await until(() => inClient(() => window.__ll.toast()), 5_000));

  // 2.
  const pictures = path.join(cfg.artifacts, 'season', cfg.portal);
  fs.mkdirSync(pictures, { recursive: true });
  for (const season of SEASONS) {
    if (await lit() !== String(season)) {
      await admin.locator(`.ll-season[data-season="${season}"] button`).click();
      await admin.locator(`.ll-season.on[data-season="${season}"]`).waitFor();
      await sleep(SEEN_BY_THE_API_MS);
    }
    await enter();
    const seen = await inClient(() => window.__ll.season());
    check(`season ${season}: the client is dressed in it`, seen === season, seen);
    const png = await shot(client, `season-${season}`);
    fs.writeFileSync(path.join(pictures, `${season}.webp`), await small(png));
  }

  // 3.
  await admin.fill('#ll-telegramUrl', 'http://t.me/example');
  problems.length = 0;
  await admin.locator('.ll-primary').click();
  const refused = await admin.locator('.ll-toast.fail').textContent();
  check('a link that is not https is refused in the page\'s words', refused.startsWith('Link Telegram phải bắt đầu bằng https://'), refused);
  problems.length = 0; // the 400 above
  for (const [key, value] of Object.entries(LINKS)) await admin.fill(`#ll-${key}`, value);
  await admin.locator('.ll-primary').click();
  await admin.locator('.ll-toast.ok').waitFor();
  // The page reads the board again after its "saved": the numbers come back as they were kept.
  check('the four links are saved', await until(async () => await admin.inputValue('#ll-hotlines') === '0901234567\n0907654321', 5_000), await admin.inputValue('#ll-hotlines'));
  await shot(admin, 'admin-wide', { fullPage: true });
  await admin.setViewportSize({ width: 390, height: 844 });
  await sleep(400);
  const over = await admin.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
  check('the page is no wider than a phone', over <= 0, over);
  await shot(admin, 'admin-phone', { fullPage: true });
  await sleep(SEEN_BY_THE_API_MS);
  await enter();
  check('the client shows the three buttons', Object.values(await inClient(() => window.__ll.support())).every(Boolean), await inClient(() => window.__ll.support()));
  const opens = async (...handlers) => {
    for (const handler of handlers) {
      if (!await inClient((h) => window.__ll.press(h), handler)) return `${handler} cannot be pressed`;
      await sleep(900);
    }
    return inClient(() => window.__opened.pop() ?? null);
  };
  check('live chat opens its link', await opens('onClickMenu', 'onClickLiveChat') === LINKS.liveChatUrl);
  await inClient(() => window.__ll.live('LobbyViewController').onClickMenuListHoTro());
  await sleep(900);
  await shot(client, 'community');
  check('Telegram opens its link', await opens('onClickSupportTelegram') === LINKS.telegramUrl);
  await inClient(() => window.__ll.live('LobbyViewController').onClickMenuListHoTro());
  await sleep(900);
  check('Facebook opens its link', await opens('onClickFacebook') === LINKS.facebookUrl);
  await inClient(() => window.__ll.live('LobbyViewController').onClickHotLine());
  const numbers = await until(() => inClient(() => window.__ll.hotlines()), 10_000);
  await sleep(900);
  await shot(client, 'hotline');
  check('the hotline popup lists both numbers', numbers && ['0901.23.4567', '0907.65.4321'].every((n) => numbers.some((line) => line.includes(n))), numbers);
}

try {
  await main();
} catch (error) {
  ok = false;
  await shot(client, 'failed').catch(() => {});
  await shot(admin, 'failed-admin').catch(() => {});
  console.log(`FAIL the flow stopped: ${String(error?.stack ?? error).slice(0, 800)}`);
} finally {
  await browser.close();
}
check('the admin page: no error, no refused request', problems.length === 0, problems.slice(0, 5));
if (noPicture.size > 0) console.log(`note: the page has no picture at ${[...noPicture].join(', ')}: copy this run's`);
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-lobby-look`);
process.exit(ok ? 0 : 1);
