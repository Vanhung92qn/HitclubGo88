#!/usr/bin/env node
// Acceptance harness for the phone verification over the players' Telegram bot (docs/THIET-KE-XAC-MINH-SDT.md §10): the real web client, on a machine of
// its own, against a real API, game host, worker, admin host and database started here (e2e/phone-local.mjs), and a fake Bot API in place of Telegram.
// The popups are the client's own (KichHoatSDTPopup, OTPPopup, ProfilesPopup); this build is before client patch #63.
//   Bot      the admin's "Bot Telegram" page: no token; the fake token pasted and saved; the worker checks it (getMe) and the page names the bot; the switch
//            on; "Đang chạy".
//   Kích hoạt  a new player's profile: Kích hoạt, no number; 0912345678 typed — the OTP popup opens with the bot's words (the API's gate reads the bot's row
//            at most every 10 s: a "đang tạm đóng" is tried again); the player shares their own contact with the bot (the fake hands the worker that
//            update); the bot sends "MÃ XÁC MINH … <code>NNNNNN</code>" (Telegram HTML); the code typed — "Kích hoạt SĐT thành công.", the number masked everywhere the client keeps it.
//   Reload   the page reloaded: the client logs in again with its refresh token, a fresh LogIn whose cmd 100 carries ph — the profile still shows it.
//   Hủy      the profile's Hủy SĐT, confirmed: the API sends "MÃ HỦY SỐ ĐIỆN THOẠI … <code>NNNNNN</code>" to the linked chat; the code typed — "Hủy SĐT thành công.", no number;
//            a reload shows none either.
//   Forwarded  a contact that is someone else's (contact.user_id ≠ from.id): "⛔ Bot chỉ nhận số điện thoại của <b>chính bạn</b>…", and no code.
//   Link     (V492, client patch #64) getOTPCode's data.telegramStart, kept as its hash; "LẤY MÃ OTP" opens nothing, "MỞ TELEGRAM" opens
//            ?start=<code>; the bot greets the account by name, the code names it, and the link is spent once the code is given.
//   Email    the profile's Thêm email: registerEmail keeps the address (no code); #64 shows it masked, and every LogIn's cmd 100 "em" carries it.
//
// Environment: BASE_URL, E2E_PG, E2E_PSQL, E2E_ARTIFACTS_DIR, E2E_CHROME; E2E_ADMIN_URL, E2E_ADMIN_USER, E2E_ADMIN_PASSWORD, E2E_ADMIN_OTPAUTH;
// E2E_TELEGRAM_FAKE (the fake Bot API's base URL), E2E_BOT_TOKEN (the fake's made-up token: pasted on the admin page, never written anywhere).
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const BOOT_MS = 180_000;
const STEP_MS = 30_000;
// The API reads the bot's row at most every 10 s (TelegramBotGate.Fresh): a closed answer is tried again within this.
const GATE_MS = 15_000;
// The worker reads the bot's row every 5 s while it is idle (TelegramPollTimings.Production.Idle): a check it would make, it makes within this.
const CHECK_MS = 20_000;
const BOT_NAME = 'phone_e2e_bot';
const PHONE = '0912345678';
const MASKED = '*****45678';
const PLAYER_TELEGRAM = 777000;

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

// Whatever this harness writes or prints passes through here: the token, its secret part and "bot<id>" never leave it (an error's message or a page's
// text could quote them).
const SECRETS = (() => {
  const token = process.env.E2E_BOT_TOKEN ?? '';
  const colon = token.indexOf(':');
  return colon > 0 ? [token, token.slice(colon + 1), `bot${token.slice(0, colon)}`] : [];
})();
const redact = (text) => SECRETS.reduce((t, secret) => t.split(secret).join('<token>'), String(text));

class Recorder {
  constructor(dir) {
    this.dir = dir;
    this.started = Date.now();
    this.steps = [];
    this.pageErrors = [];
    this.httpErrors = [];
    this.adminConsole = [];
    this.adminHttp = [];
    this.calls = [];
  }

  now() { return Date.now() - this.started; }

  step(name, ok, detail) {
    const safe = detail === undefined ? undefined : JSON.parse(redact(JSON.stringify(detail) ?? 'null'));
    this.steps.push({ atMs: this.now(), name, ok: Boolean(ok), detail: safe });
    console.log(`${ok ? 'ok  ' : 'FAIL'} ${name}${ok || detail === undefined ? '' : ` :: ${JSON.stringify(safe).slice(0, 700)}`}`);
    return Boolean(ok);
  }

  async call(command, since, timeoutMs = STEP_MS, where = () => true) {
    const until = Date.now() + timeoutMs;
    while (Date.now() < until) {
      const found = this.calls.find((c) => c.atMs >= since && c.command === command && c.body !== undefined && where(c));
      if (found) return found;
      await sleep(100);
    }
    return null;
  }

  async save(extra) {
    await fs.mkdir(this.dir, { recursive: true });
    await fs.writeFile(path.join(this.dir, 'steps.json'), redact(JSON.stringify(this.steps, null, 1)));
    await fs.writeFile(path.join(this.dir, 'calls.json'), redact(JSON.stringify(this.calls, null, 1)));
    await fs.writeFile(path.join(this.dir, 'errors.json'), redact(JSON.stringify({ page: this.pageErrors, http: this.httpErrors, admin: this.adminConsole, adminHttp: this.adminHttp }, null, 1)));
    if (extra) await fs.writeFile(path.join(this.dir, 'bot-messages.json'), redact(JSON.stringify(extra, null, 1)));
  }
}

function psql(sql) {
  const run = spawnSync(process.env.E2E_PSQL ?? 'psql', [process.env.E2E_PG, '-Atc', sql], { encoding: 'utf8', env: { ...process.env, PGCLIENTENCODING: 'UTF8' } });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}

async function poll(fn, timeoutMs = STEP_MS, everyMs = 300) {
  const until = Date.now() + timeoutMs;
  while (Date.now() < until) {
    const value = await fn();
    if (value) return value;
    await sleep(everyMs);
  }
  return null;
}

// RFC 6238 with the otpauth URI's own parameters (SHA1, 6 digits, 30 s unless it says otherwise) — as e2e/bot-admin.mjs.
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

// ---- The fake Bot API's own doors (e2e/phone-local.mjs): what the bot sent, a queued update, how many calls each method got. Never the token.
const telegram = {
  async messages() {
    const res = await fetch(new URL('_control/messages', process.env.E2E_TELEGRAM_FAKE));
    return res.json();
  },
  async calls() {
    const res = await fetch(new URL('_control/calls', process.env.E2E_TELEGRAM_FAKE));
    return res.json();
  },
  async queue(update) {
    const res = await fetch(new URL('_control/queue', process.env.E2E_TELEGRAM_FAKE), {
      method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify(update),
    });
    return res.ok;
  },
  // The first message to a chat after the seq-th one whose text matches; null when none came in time.
  async sent(chatId, pattern, afterSeq, timeoutMs = STEP_MS) {
    return poll(async () => (await this.messages()).find((m) => m.seq > afterSeq && m.chat_id === chatId && pattern.test(m.text ?? '')) ?? null, timeoutMs, 250);
  },
  async lastSeq() {
    const all = await this.messages();
    return all.length ? all[all.length - 1].seq : 0;
  },
};

// A contact shared in a private chat: from the Telegram user `from`, of the number of the user `owner` (the sharer's own when they are the same).
const contact = (updateId, from, phone, owner) => ({
  update_id: updateId,
  message: { message_id: updateId - 1000, from: { id: from, is_bot: false }, chat: { id: from, type: 'private' }, contact: { phone_number: phone, user_id: owner } },
});

// A text in a private chat from the Telegram user `from` (a /start with the game's link, client patch #64).
const text = (updateId, from, body) => ({
  update_id: updateId,
  message: { message_id: updateId - 1000, from: { id: from, is_bot: false }, chat: { id: from, type: 'private' }, text: body },
});

// The page's own helpers, on the client's components (looked up by their registered class names).
function pageHelpers() {
  // Every socket the page opens, so a test can drop them as a phone does to a page in the background (client patch #63b).
  const NativeSocket = window.WebSocket;
  const sockets = [];
  function TrackedSocket(...args) {
    const ws = new NativeSocket(...args);
    sockets.push(ws);
    return ws;
  }
  TrackedSocket.prototype = NativeSocket.prototype;
  for (const k of ['CONNECTING', 'OPEN', 'CLOSING', 'CLOSED']) TrackedSocket[k] = NativeSocket[k];
  window.WebSocket = TrackedSocket;
  window.__nt = {
    sockets,
    cls(name) { return window.cc && cc.js.getClassByName(name); },
    // By each component's own class name: two bundles may register a class of one name, and a lookup by name finds only one of them.
    components(name) {
      const scene = window.cc && cc.director.getScene();
      if (!scene) return [];
      return scene.getComponentsInChildren(cc.Component).filter((c) => cc.js.getClassName(c) === name && c.node && c.node.activeInHierarchy);
    },
    component(name) { return this.components(name)[0] || null; },
    // A popup that is open: its node stays active once hidden, its black screen does not (CommonPopup.ts:232-240, hide()).
    opened(name) { return this.components(name).find((c) => c.black_screen && c.black_screen.active) || null; },
    // The message popups open now (CommonPopup.ts:71-78: one is open while its black screen is up): the popup controllers' own and any other.
    popups() {
      const found = new Set();
      for (const name of ['BasePopupController', 'PopupController']) {
        const c = this.cls(name);
        const inst = c && c.getInstance && c.getInstance();
        if (inst && inst.commonPopup) found.add(inst.commonPopup);
      }
      for (const p of this.components('CommonPopup')) found.add(p);
      return [...found].filter((p) => p && p.node && p.node.activeInHierarchy && p.black_screen && p.black_screen.active);
    },
    lobby() { const c = this.cls('LobbyViewController'); return c ? c.instance : null; },
    lobbyState() {
      const lobby = this.lobby();
      return {
        ready: Boolean(lobby), loggedIn: Boolean(lobby && lobby.loggedin_node && lobby.loggedin_node.active), name: lobby && lobby.lb_name ? lobby.lb_name.string : null,
      };
    },
    toast() { const c = this.cls('NotiView'); const n = c && (c.instance || (c.getInstance && c.getInstance())); return n && n.message ? n.message.string : null; },
    popup() { const open = this.popups(); return open.length ? open.map((p) => (p.lbl_message ? p.lbl_message.string : '')).join(' | ') : null; },
    // Its OK counts only once its black screen is up (client patch #10, CommonPopup.ts:110-115).
    popupOk() {
      const p = this.popups().find((o) => o.btn_ok && o.btn_ok.node.activeInHierarchy);
      if (!p) return false;
      p.btn_ok.node.emit('click', p.btn_ok);
      return true;
    },
    popupClosed() { return this.popups().length === 0; },
    // GameConfigManager.phoneNumber (GameConfigManager.ts:156): what the client keeps of the number.
    phoneNumber() { const c = this.cls('GameConfigManager'); return c ? c.phoneNumber : undefined; },
    // GameConfigManager.email: the profile's address (client patch #64 sets it from registerEmail and from cmd 100's em).
    email() { const c = this.cls('GameConfigManager'); return c ? c.email : undefined; },
    click(button) { button.node.emit('click', button); },
    openProfile() { const lobby = this.lobby(); this.click(lobby.btn_profiles); },
    // The profile as a person reads it (ProfilesPopup.setProfiles, ProfilesPopup.ts:425-446).
    profile() {
      const p = this.opened('ProfilesPopup');
      if (!p) return null;
      return {
        phone: p.lbl_phoneNumber.string,
        phoneShown: p.lbl_phoneNumber.node.activeInHierarchy,
        activate: p.btn_kichhoat.node.activeInHierarchy,
        unlink: p.btn_huySDT.node.activeInHierarchy,
        email: p.lbl_email.string,
        emailShown: p.lbl_email.node.activeInHierarchy,
        addEmail: p.btn_kichhoat_email.node.activeInHierarchy,
      };
    },
    closeProfile() { const p = this.opened('ProfilesPopup'); if (p) p.close(); },
    // The OTP popup in its words-only mode (OTPPopup.ts:107-131), and where its words sit against the code box.
    otp() {
      const o = this.opened('OTPPopup');
      if (!o) return null;
      const box = (node) => {
        const t = node.getComponent('cc.UITransform');
        const r = t.getBoundingBoxToWorld();
        return { x: Math.round(r.x), y: Math.round(r.y), width: Math.round(r.width), height: Math.round(r.height), rect: r };
      };
      const label = box(o.lbl_otpMessage1.node);
      const code = box(o.edtBox_otp.node);
      const size = o.lbl_otpMessage1.node.getComponent('cc.UITransform').contentSize;
      return {
        message: o.lbl_otpMessage1.string,
        messageShown: o.lbl_otpMessage1.node.activeInHierarchy,
        codeBoxShown: o.edtBox_otp.node.activeInHierarchy,
        labelSize: { width: Math.round(size.width), height: Math.round(size.height) },
        fontSize: o.lbl_otpMessage1.fontSize,
        lineHeight: o.lbl_otpMessage1.lineHeight,
        label: { x: label.x, y: label.y, width: label.width, height: label.height },
        codeBox: { x: code.x, y: code.y, width: code.width, height: code.height },
        overlaps: label.rect.intersects(code.rect),
      };
    },
    // Client patch #63b: the OTP popup's "MỞ TELEGRAM" as a person sees it, and where the page shows it (for a real click).
    telegramButton() {
      const o = this.opened('OTPPopup');
      const b = o && o.btn_telegram;
      if (!b) return null;
      const label = b.getComponentInChildren('cc.Label');
      return { shown: b.activeInHierarchy, label: label ? label.string : null, at: b.activeInHierarchy ? this.point(b) : null, ok: this.point(o.btn_sendOTP.node) };
    },
    // The middle of a node's own box in the page's CSS pixels, through its canvas's camera, scaled to the canvas element. Its own box:
    // getBoundingBoxToWorld takes in its children (OK's holds "MỞ TELEGRAM").
    point(node) {
      let n = node;
      let canvas = null;
      while (n && !(canvas = n.getComponent('cc.Canvas'))) n = n.parent;
      const t = node.getComponent('cc.UITransform');
      const middle = t.convertToWorldSpaceAR(new cc.Vec3((0.5 - t.anchorX) * t.width, (0.5 - t.anchorY) * t.height, 0));
      const s = canvas.cameraComponent.worldToScreen(middle, new cc.Vec3());
      const el = cc.game.canvas;
      const box = el.getBoundingClientRect();
      return { x: box.left + (s.x * box.width) / el.width, y: box.top + ((el.height - s.y) * box.height) / el.height };
    },
    // Counts the lobby's calls to close the OTP popup (each socket's login makes one: LobbyViewController.onLoggedIn, onMinigameLoggedIn).
    countOtpHides() {
      const pc = this.cls('PopupController').getInstance();
      if (!pc.__otpHides) {
        const hide = pc.hideOTPPopup;
        pc.__otpHides = { n: 0 };
        pc.hideOTPPopup = function () { pc.__otpHides.n += 1; return hide.apply(this, arguments); };
      }
      return pc.__otpHides.n;
    },
    // Drops the open lobby and minigame sockets as a phone does to a page in the background; the client logs them in again.
    dropSockets() {
      const open = sockets.filter((s) => s.readyState === 1 && /\/ws\/(cardgame|minigame)/.test(s.url));
      open.forEach((s) => s.close());
      return open.map((s) => new URL(s.url).pathname);
    },
  };
}

function attach(page, rec) {
  page.on('pageerror', (e) => rec.pageErrors.push({ atMs: rec.now(), text: `${e.name}: ${e.message}`.slice(0, 600) }));
  page.on('console', (m) => {
    const text = m.text();
    if (m.type() === 'error' && !text.includes('Failed to load resource')) rec.pageErrors.push({ atMs: rec.now(), text: `console: ${text}`.slice(0, 600) });
  });
  page.on('response', async (response) => {
    const url = new URL(response.url());
    if (response.status() >= 500) rec.httpErrors.push({ atMs: rec.now(), url: url.pathname, status: response.status() });
    if (url.pathname === '/id' && response.request().method() === 'POST') {
      let sent = null;
      try { sent = JSON.parse(response.request().postData() ?? 'null'); } catch { sent = null; }
      if (sent?.command === 'registerEmail') {
        const call = { atMs: rec.now(), path: url.pathname, command: sent.command, query: { email: sent.email }, status: response.status() };
        rec.calls.push(call);
        try { call.body = await response.json(); } catch { call.body = null; }
      }
    }
    if (url.pathname === '/gw/paygate/' || url.pathname === '/gw/acs') {
      const call = { atMs: rec.now(), path: url.pathname, command: url.searchParams.get('command'), query: Object.fromEntries(url.searchParams), status: response.status() };
      rec.calls.push(call);
      try {
        call.body = await response.json();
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

// ---- The admin's page.
async function adminBot(admin, rec) {
  await admin.goto(process.env.E2E_ADMIN_URL, { waitUntil: 'load', timeout: 60_000 });
  const signedIn = await admin.evaluate(async (body) => {
    const res = await fetch('/api/admin/login', { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify(body) });
    return res.status;
  }, { username: process.env.E2E_ADMIN_USER, password: process.env.E2E_ADMIN_PASSWORD, totp: totp(process.env.E2E_ADMIN_OTPAUTH) });
  rec.adminSignedInAt = rec.now();
  if (!rec.step('the admin signs in with its password and its TOTP code', signedIn === 200, signedIn)) return false;
  await admin.reload({ waitUntil: 'load' });
  await admin.locator('.nav-item', { hasText: 'Bot Telegram' }).first().click();
  if (!rec.step('the admin opens Hệ thống › "Bot Telegram"', await admin.locator('h2', { hasText: 'Bot Telegram xác minh SĐT' }).first().waitFor({ timeout: STEP_MS }).then(() => true, () => false))) return false;
  const pill = admin.locator('.tg-pill');
  const pillText = () => pill.first().innerText().then((t) => t.trim(), () => null);
  rec.step('the page says "Chưa có token"', await poll(async () => (await pillText()) === 'Chưa có token', 10_000), await pillText());
  rec.step('the host holds the bot key (no "chưa có khoá" warning)', !(await admin.locator('.tg-alert.bad', { hasText: 'TELEGRAM_BOT_KEY' }).count()));
  const before = await telegram.calls();
  rec.step('nothing has called the Bot API yet', Object.keys(before).length === 0, before);

  await admin.locator('#tg-token').fill(process.env.E2E_BOT_TOKEN);
  await admin.locator('button[type="submit"]', { hasText: 'Lưu token' }).click();
  // A new token is a dangerous write (B6, THIET-KE-VONG-DOI-DU-LIEU.md §19): the page asks a fresh TOTP code before anything is written —
  // the next step's, the login spent this one — then sends the same save again.
  const stepUp = admin.locator('.su-card', { hasText: 'Nhập lại mã TOTP' }).first();
  const asked = await stepUp.waitFor({ timeout: STEP_MS }).then(() => true, () => false);
  if (!rec.step('"Lưu token" first asks a fresh TOTP code, nothing saved yet (step-up)',
    asked && psql('SELECT token_sealed IS NULL FROM identity.telegram_bot') === 't', { asked })) return false;
  await stepUp.locator('input.otp').fill(totp(process.env.E2E_ADMIN_OTPAUTH, Date.now() + 30_000));
  await stepUp.locator('button[type="submit"]', { hasText: 'Xác nhận' }).click();
  const saved =await admin.locator('.tg-alert.ok', { hasText: 'Đã lưu token mới' }).first().waitFor({ timeout: STEP_MS }).then(() => true, () => false);
  rec.step('"Lưu token": saved, and the token box is emptied', saved && (await admin.locator('#tg-token').inputValue()) === '',
    { saved, version: psql('SELECT version FROM identity.telegram_bot') });
  rec.step('the token is sealed in the database (no plain token in its row)',
    psql("SELECT token_sealed IS NOT NULL AND position(convert_to('AAEe2etoken', 'UTF8') in token_sealed) = 0 FROM identity.telegram_bot") === 't');

  // The page's own words: "Dán token vào ô ở trên rồi bấm Lưu token. Đợi trạng thái chuyển từ “Đang kiểm” sang tên bot, rồi bật công tắc."
  // (TelegramBot.tsx), and the "off" status: "Token đã được kiểm. Bật công tắc…". The worker must check the token while the bot is still off.
  const named = admin.locator('.tg-name', { hasText: `@${BOT_NAME}` }).first();
  const checkedWhileOff = await named.waitFor({ timeout: CHECK_MS }).then(() => true, () => false);
  const whileOff = { pill: await pillText(), getMe: (await telegram.calls()).getMe ?? null, row: psql("SELECT enabled || ' v' || version || ' checked ' || coalesce(checked_version::text, '-') FROM identity.telegram_bot") };
  rec.step(`the worker checks the new token while the bot is off and the page names @${BOT_NAME} (the page says: wait for the name, then turn it on)`,
    checkedWhileOff && whileOff.pill === 'Đang tắt', whileOff);
  await shot(admin, rec, 'admin-bot-saved');

  await admin.locator('button.tg-switch').click();
  const running = await poll(async () => (await pillText()) === 'Đang chạy' && (await named.count()) > 0, STEP_MS + 10_000, 500);
  const calls = await telegram.calls();
  rec.step(`the switch on: the page says "Đang chạy" and names @${BOT_NAME}`, Boolean(running), { pill: await pillText(), calls });
  rec.step('the worker called getMe with the token, and no host called the Bot API with another token',
    (calls.getMe?.good ?? 0) >= 1 && Object.values(calls).every((c) => c.other === 0), calls);
  const ariaOn = await admin.locator('button.tg-switch').getAttribute('aria-checked');
  rec.step('the switch shows on', ariaOn === 'true', ariaOn);
  await admin.waitForTimeout(800); // the page's own rise-in, so the picture shows it whole
  await shot(admin, rec, 'admin-bot-running');
  return Boolean(running);
}

// ---- The player's side.
async function openProfile(page, rec, label) {
  await page.evaluate(() => window.__nt.openProfile());
  const open = await waitFor(page, () => Boolean(window.__nt.profile()));
  await page.waitForTimeout(600); // its opening, so what it shows is what it settled on
  const profile = await page.evaluate(() => window.__nt.profile());
  rec.step(`${label}: the profile opens`, open, profile);
  return profile;
}

async function closeProfile(page) {
  await page.evaluate(() => window.__nt.closeProfile());
  await waitFor(page, () => !window.__nt.profile(), null, 10_000);
}

// Types a code into the open OTP popup and sends it (OTPPopup.ts:72-95: it hides itself right after).
async function sendCode(page, code) {
  await page.evaluate((c) => {
    const o = window.__nt.opened('OTPPopup');
    o.edtBox_otp.string = c;
    window.__nt.click(o.btn_sendOTP);
  }, code);
}

// ---- Phase 2 (V491): the player's phone on the admin's page — the list's masked chip and filter, the drawer (in full: this admin is a
// superadmin), the admin's unlink with a reason, and the bot's day.
async function openPlayers(admin, player) {
  await admin.locator('.nav-item', { hasText: 'Người chơi' }).first().click();
  const search = admin.locator('input[placeholder^="Tìm theo tên đăng nhập"]');
  await search.waitFor({ timeout: STEP_MS });
  await search.fill(player.username);
  const row = admin.locator('tbody tr', { hasText: `@${player.username}` }).first();
  return row.waitFor({ timeout: STEP_MS }).then(() => row, () => null);
}

async function openPhoneDrawer(admin, row) {
  if (!row) return null;
  await row.locator('.pp-chip, .pp-chip-none').first().click();
  const drawer = admin.locator('.pp-drawer');
  return drawer.waitFor({ timeout: STEP_MS }).then(() => drawer, () => null);
}

async function closePhoneDrawer(admin) {
  await admin.locator('.pp-close').click();
  await admin.locator('.pp-drawer').waitFor({ state: 'detached', timeout: 10_000 }).catch(() => {});
}

async function botToday(admin) {
  await admin.locator('.nav-item', { hasText: 'Bot Telegram' }).first().click();
  const card = admin.locator('.tg-card', { hasText: 'Hôm nay' }).first();
  await card.locator('dd').first().waitFor({ timeout: STEP_MS }).catch(() => {});
  const facts = {};
  for (const fact of await card.locator('dl > div').all()) {
    facts[(await fact.locator('dt').textContent()).trim()] = Number((await fact.locator('dd').innerText()).trim().split(/\s/)[0]);
  }
  return facts;
}

async function adminSeesTheLink(admin, rec, player) {
  const row = await openPlayers(admin, player);
  if (!rec.step('Phase 2: Người chơi lists the player with the masked number in its SĐT column',
    Boolean(row) && (await row.locator('.pp-chip').innerText()).includes(MASKED), row ? await row.innerText() : null)) return;
  const filterBy = async (value) => {
    await admin.locator('select[aria-label="SĐT"]').selectOption(value);
    await admin.waitForTimeout(800);
    return admin.locator('tbody tr', { hasText: `@${player.username}` }).count();
  };
  rec.step('Phase 2: the SĐT filter keeps the player under "đã kích hoạt" and drops it under "chưa"', (await filterBy('yes')) === 1 && (await filterBy('no')) === 0);
  await filterBy('');
  const drawer = await openPhoneDrawer(admin, await openPlayers(admin, player));
  const shown = drawer ? {
    number: (await drawer.locator('.pp-number').innerText()).trim(),
    facts: (await drawer.locator('.pp-facts').innerText()).trim(),
    events: await drawer.locator('.pp-event').count(),
    first: (await drawer.locator('.pp-event').first().innerText()).trim(),
    unlink: await drawer.locator('.pp-unlink').count(),
  } : null;
  rec.step(`Phase 2: the drawer shows a superadmin the number in full (${PHONE}), its Telegram user ${PLAYER_TELEGRAM}, one "Gắn số", and the unlink`,
    shown?.number === PHONE && shown.facts.includes(String(PLAYER_TELEGRAM)) && shown.events === 1 && shown.first.includes('Gắn số') && shown.unlink === 1, shown);
  await admin.waitForTimeout(600);
  await shot(admin, rec, 'admin-phone-drawer');
  if (drawer) await closePhoneDrawer(admin);
  const today = await botToday(admin);
  rec.step('Phase 2: the bot\'s day counts the link and the code it was made with', today['Gắn số'] >= 1 && today['Mã gắn đã phát'] >= 1, today);
}

async function adminUnlinks(page, admin, rec, player, playerId) {
  // The player links the number again (the API as the page calls it: the UI's path is the one above).
  let seq = await telegram.lastSeq();
  const token = await page.evaluate(() => window.__nt.cls('GameConfigManager').serverAccessToken);
  const paygate = (command) => page.request.get(new URL(`gw/paygate/?command=${command}`, process.env.BASE_URL).href, { headers: { Authorization: token } })
    .then((r) => r.json());
  const asked = await paygate(`getOTPCode&type=1&phone=${PHONE}`);
  await telegram.queue(contact(1003, PLAYER_TELEGRAM, '+84912345678', PLAYER_TELEGRAM));
  const linkMessage = await telegram.sent(PLAYER_TELEGRAM, /MÃ XÁC MINH[\s\S]*<code>(\d{6})<\/code>/, seq);
  const code = /<code>(\d{6})<\/code>/.exec(linkMessage?.text ?? '')?.[1];
  const linked = code ? await paygate(`activePhone&otp=${code}`) : null;
  if (!rec.step('Phase 2: the player links the number again (getOTPCode, the bot\'s code, activePhone)',
    asked?.status === 0 && linked?.status === 0 && psql(`SELECT count(*) FROM identity.phone_link WHERE player_id = ${playerId}`) === '1', { asked, linked })) return;

  // The admin removes it, with a reason the player is never told.
  const reason = 'E2E: người chơi mất Telegram <b>&</b> đã xác nhận';
  const drawer = await openPhoneDrawer(admin, await openPlayers(admin, player));
  if (!rec.step('Phase 2: the admin opens the player\'s phone drawer again', Boolean(drawer))) return;
  await drawer.locator('#pp-reason').fill(reason);
  await drawer.locator('button.pp-danger', { hasText: 'Gỡ SĐT…' }).click();
  seq = await telegram.lastSeq();
  await drawer.locator('.pp-confirm button.pp-danger').click();
  const done = await drawer.locator('.pp-done').waitFor({ timeout: STEP_MS }).then(() => true, () => false);
  const after = done ? {
    none: await drawer.locator('.pp-none').count(),
    first: (await drawer.locator('.pp-event').first().innerText()).trim(),
  } : null;
  rec.step('Phase 2: "Gỡ SĐT" with a reason: done, the drawer says "Chưa kích hoạt" and its newest event is "Admin gỡ" with the reason',
    done && after.none === 1 && after.first.includes('Admin gỡ') && after.first.includes('đã xác nhận'), after);
  rec.step('Phase 2: one event kind 3 with the admin and the reason; the audit row holds the masked number and no full number nor reason',
    psql(`SELECT count(*) FROM identity.phone_event WHERE player_id = ${playerId} AND kind = 3 AND admin_id IS NOT NULL AND reason LIKE 'E2E:%'`) === '1'
      && psql("SELECT count(*) FROM audit.event WHERE action = 'player.phone.unlink' AND detail->>'phone' = '*****45678' AND detail::text NOT LIKE '%912345678%' AND detail::text NOT LIKE '%E2E%'") === '1');

  // The worker's bot tells the number's owner — neutral words, never the reason — at its next turn (after a long poll: up to ~50 s).
  const notice = await telegram.sent(PLAYER_TELEGRAM, /SỐ ĐIỆN THOẠI ĐÃ ĐƯỢC GỠ/, seq, 75_000);
  rec.step('Phase 2: the bot tells the owner\'s chat "SỐ ĐIỆN THOẠI ĐÃ ĐƯỢC GỠ" (Telegram HTML, 09•••••678), without the admin\'s reason; the event says told',
    Boolean(notice) && notice.parse_mode === 'HTML' && notice.text.includes('09•••••678') && !notice.text.includes('E2E') && !notice.text.includes('xác nhận')
      && psql(`SELECT notice FROM identity.phone_event WHERE player_id = ${playerId} AND kind = 3`) === '1', notice?.text ?? null);
  await admin.waitForTimeout(600);
  await shot(admin, rec, 'admin-phone-unlinked');
  await closePhoneDrawer(admin);

  // The list's chip is gone, the bot's day counts the admin's unlink; the player's page, reloaded, has no number.
  const row = await openPlayers(admin, player);
  rec.step('Phase 2: the list shows the player without a number', Boolean(row) && (await row.locator('.pp-chip').count()) === 0);
  const today = await botToday(admin);
  rec.step('Phase 2: the bot\'s day counts one admin\'s unlink and the player\'s own', today['Admin gỡ hộ'] === 1 && today['Người chơi tự hủy'] === 1, today);
  await admin.waitForTimeout(600);
  await shot(admin, rec, 'admin-bot-today');
  await page.reload({ waitUntil: 'commit', timeout: BOOT_MS });
  if (rec.step('Phase 2: the player\'s page reloads logged in', await waitFor(page, (name) => {
    const s = window.__nt && window.__nt.lobbyState();
    return s && s.loggedIn && s.name === name;
  }, player.displayName, BOOT_MS))) {
    rec.step('Phase 2: cmd 100 carries no number after the admin\'s unlink', await waitFor(page, () => window.__nt.phoneNumber() === '', null, 10_000),
      await page.evaluate(() => window.__nt.phoneNumber()));
  }
}

async function run(page, admin, rec, player) {
  // get-bid as the client asks it before login (BEConfigLoaderView.ts:295), through the site as the page's own call goes.
  const getBidUrl = new URL('gw/acs?command=get-bid&distId=default&versionId=20&platformId=4&appId=web', process.env.BASE_URL);
  const closedBid = await (await page.request.get(getBidUrl.href)).text();
  rec.step('with no bot, get-bid ends with "telegramBot":"" (client patch #63: nothing opens)', closedBid.endsWith(',"telegramBot":""}}}'), closedBid.slice(-40));

  // ---- a. The bot, on the admin's page.
  if (!await adminBot(admin, rec)) return;

  // The API's gate keeps its copy ≤ 10 s: get-bid names the bot within that, and every other byte stays as it was.
  const openBid = await poll(async () => {
    const text = await (await page.request.get(getBidUrl.href)).text();
    return text.endsWith(`,"telegramBot":"${BOT_NAME}"}}}`) ? text : null;
  }, GATE_MS + 5_000);
  rec.step(`get-bid names the bot once it is on: "telegramBot":"${BOT_NAME}", every other byte as with no bot`,
    openBid === closedBid.replace(',"telegramBot":""}}}', `,"telegramBot":"${BOT_NAME}"}}}`), openBid?.slice(-60) ?? null);

  // ---- b. A new player asks to link a number.
  // t.me never reached: a window the client opens (client patch #63) gets a stand-in page.
  await page.context().route('https://t.me/**', (route) => route.fulfill({ status: 200, contentType: 'text/html', body: '<p>t.me stand-in</p>' }));
  await page.goto(process.env.BASE_URL, { waitUntil: 'commit', timeout: BOOT_MS });
  if (!rec.step('the lobby is ready, logged out', await waitFor(page, () => {
    const s = window.__nt && window.__nt.lobbyState();
    const popups = window.__nt && window.__nt.cls('PopupController');
    return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
  }, null, BOOT_MS))) return;
  const bootBid = await rec.call('get-bid', 0, 1_000);
  rec.step(`the page's own get-bid at boot named @${BOT_NAME}`, bootBid?.body?.data?.config?.telegramBot === BOT_NAME, bootBid?.body?.data?.config?.telegramBot);
  // Client patch #63 is in this build when GameConfigManager has its telegramBot (GameConfigManager.ts:234): its steps run, else they are
  // skipped and the popup must be as it was.
  const has63 = await page.evaluate(() => typeof window.__nt.cls('GameConfigManager').telegramBot === 'string');
  rec.step(has63
    ? `client patch #63 in this build: GameConfigManager.telegramBot is "${BOT_NAME}"`
    : 'client build without patch #63 (no GameConfigManager.telegramBot): its steps are skipped, the popup must be as it was',
  !has63 || await page.evaluate((bot) => window.__nt.cls('GameConfigManager').telegramBot === bot, BOT_NAME));
  // Client patch #64 when GameConfigManager has its telegramStart: "LẤY MÃ OTP" opens nothing, the OTP popup's button opens the request's link,
  // and the email is shown without a code.
  const has64 = await page.evaluate(() => typeof window.__nt.cls('GameConfigManager').telegramStart === 'string');
  rec.step(has64 ? 'client patch #64 in this build (GameConfigManager.telegramStart)' : 'client build without patch #64: its steps are skipped', true);

  await page.evaluate(() => { const lobby = window.__nt.lobby(); lobby.btn_register.node.emit('click', lobby.btn_register); });
  if (!rec.step('the register popup opens', await waitFor(page, () => Boolean(window.__nt.component('RegisterPopup'))))) return;
  await page.evaluate((p) => {
    const r = window.__nt.component('RegisterPopup');
    r.edtBox_username.string = p.username;
    r.edtBox_password.string = p.password;
    r.edtBox_retype_password.string = p.password;
    r.edtBox_displayname.string = p.displayName;
    r.registerAcc();
  }, player);
  if (!rec.step('signed up, logged in', await waitFor(page, (name) => { const s = window.__nt.lobbyState(); return s.loggedIn && s.name === name; }, player.displayName))) return;
  const playerId = Number(psql(`SELECT id FROM identity.player WHERE username = '${player.username}'`));

  let profile = await openProfile(page, rec, 'before');
  rec.step('the profile shows Kích hoạt, no number, no Hủy SĐT; the client keeps no number',
    profile && profile.activate && !profile.unlink && !profile.phoneShown && (await page.evaluate(() => window.__nt.phoneNumber())) === '', profile);
  await shot(page, rec, 'profile-before');

  await page.evaluate(() => { const p = window.__nt.opened('ProfilesPopup'); window.__nt.click(p.btn_kichhoat); });
  if (!rec.step('Kích hoạt opens KichHoatSDTPopup', await waitFor(page, () => Boolean(window.__nt.opened('KichHoatSDTPopup'))),
    await page.evaluate(() => { const k = window.__nt.opened('KichHoatSDTPopup'); return k ? { title: k.lbl_title.string, words: k.lbl_KichHoatMessage.string } : null; }))) return;
  const kich = await page.evaluate(() => {
    const k = window.__nt.opened('KichHoatSDTPopup');
    const label = k.btn_kichhoat.getComponentInChildren('cc.Label');
    return { words: k.lbl_KichHoatMessage.string, button: label ? label.string : null };
  });
  rec.step(has63
    ? 'client patch #63: the button says "LẤY MÃ OTP" and the line says the code comes through Telegram'
    : 'without patch #63 the popup is as it was: "KÍCH HOẠT", "Vui lòng nhập SĐT của bạn"',
  has63
    ? kich.button === 'LẤY MÃ OTP'
      && kich.words === (has64 ? 'Nhập SĐT rồi bấm Lấy mã OTP. Mã gửi qua bot Telegram.' : 'Nhập SĐT rồi bấm Lấy mã OTP. Telegram sẽ mở bot để gửi mã cho bạn.')
    : kich.button === 'KÍCH HOẠT' && kich.words === 'Vui lòng nhập SĐT của bạn', kich);
  await page.waitForTimeout(1_000); // its opening, so the picture is the settled one
  await shot(page, rec, 'activate-popup');

  // Every window the page opens, and where it went (client patch #63 opens t.me in the press).
  const opened = [];
  page.on('popup', async (popup) => {
    const atMs = rec.now();
    await popup.waitForURL(/^https:\/\/t\.me\//, { timeout: 10_000 }).catch(() => {});
    opened.push({ atMs, url: popup.url() });
    await popup.close().catch(() => {});
  });

  // The number typed and KÍCH HOẠT pressed; a "đang tạm đóng" (the API's gate saw the bot's row before it opened) is pressed again, as a person would.
  let asked = null;
  let closedAnswers = 0;
  const askUntil = Date.now() + GATE_MS + 10_000;
  while (Date.now() < askUntil) {
    const since = rec.now();
    await page.evaluate((phone) => {
      const k = window.__nt.opened('KichHoatSDTPopup');
      if (!k) return;
      k.edtBox_SDT.string = phone;
      window.__nt.click(k.btn_kichhoat);
    }, PHONE);
    asked = await rec.call('getOTPCode', since, 10_000);
    if (asked?.body?.status === 0) break;
    if (!(asked?.body?.data?.message ?? '').includes('đang tạm đóng')) break;
    closedAnswers += 1;
    await sleep(2_000);
  }
  if (!rec.step(`getOTPCode type 1 phone ${PHONE}: status 0, the words name @${BOT_NAME} (${closedAnswers} "đang tạm đóng" before)`,
    asked?.body?.status === 0 && asked.query.type === '1' && asked.query.phone === PHONE && (asked.body.data?.message ?? '').includes(`@${BOT_NAME}`), asked)) return;
  const requested = asked.body.data.message;
  // V492: the request's own link, kept only as its hash (base64url of 24 bytes is base64 with two letters swapped, no padding).
  const start = asked.body.data.telegramStart ?? null;
  rec.step('getOTPCode type 1 carries data.telegramStart: 32 base64url characters, kept only as its SHA-256',
    /^[A-Za-z0-9_-]{32}$/.test(start ?? '')
      && psql(`SELECT count(*) FROM identity.phone_request WHERE player_id = ${playerId} AND state = 0 AND start_hash = sha256(decode(translate('${start}', '-_', '+/'), 'base64'))`) === '1'
      && psql(`SELECT count(*) FROM identity.phone_request WHERE position(convert_to('${start}', 'UTF8') in start_hash) > 0`) === '0', start);
  const presses = closedAnswers + 1;
  if (has64) {
    await sleep(1_500); // a window the press would open
    rec.step('client patch #64: "LẤY MÃ OTP" opens no window (Telegram opens from the OTP popup)', opened.length === 0, opened);
  } else if (has63) {
    rec.step(`client patch #63: each press opened https://t.me/${BOT_NAME}?start=otp (${presses} press(es))`,
      Boolean(await poll(async () => opened.length >= presses, 10_000)) && opened.length === presses
        && opened.every((o) => o.url === `https://t.me/${BOT_NAME}?start=otp`), opened);
  } else {
    rec.step('without patch #63 the press opens no window', opened.length === 0, opened);
  }
  rec.step('the API opened one request for the account, the number normalised (84…)',
    psql(`SELECT count(*) || ' ' || max(phone) FROM identity.phone_request WHERE player_id = ${playerId} AND state = 0`) === '1 84912345678');

  if (!rec.step('KichHoatSDTPopup closes and the OTP popup opens with those words',
    await waitFor(page, (words) => !window.__nt.opened('KichHoatSDTPopup') && (window.__nt.otp()?.message === words), requested),
    await page.evaluate(() => window.__nt.otp()))) return;
  await page.waitForTimeout(1_000); // its opening and the label's own resize, so the picture and the sizes are the settled ones
  const otpView = await page.evaluate(() => window.__nt.otp());
  rec.step(`the OTP popup's words (label ${otpView.labelSize.width}×${otpView.labelSize.height}, font ${otpView.fontSize}) do not overlap its code box`,
    otpView.messageShown && otpView.codeBoxShown && !otpView.overlaps, otpView);
  await shot(page, rec, 'otp-link');

  // ---- b2. Client patch #63b, when this build has it (OTPPopup.isPhoneOTP): "MỞ TELEGRAM" beside OK, and the popup stays open while the
  // sockets log in again (as on coming back from Telegram). Without it, the same drop shows the bug #63b fixes.
  const has63b = await page.evaluate(() => typeof window.__nt.opened('OTPPopup').isPhoneOTP === 'function');
  rec.step(has63b ? 'client patch #63b in this build (OTPPopup.isPhoneOTP)' : 'client build without patch #63b: its button is skipped, the drop below must close the popup', true);
  if (has63b) {
    const button = await page.evaluate(() => window.__nt.telegramButton());
    rec.step('client patch #63b: "MỞ TELEGRAM" shows beside OK, on its left, on one row', button?.shown && button.label === 'MỞ TELEGRAM'
      && button.at.x < button.ok.x && Math.abs(button.at.y - button.ok.y) < 2, button);
    // A code in the box first: were the press to reach OK too, it would send activePhone.
    await page.evaluate(() => { window.__nt.opened('OTPPopup').edtBox_otp.string = '000000'; });
    const pressedAt = rec.now();
    const windowsBefore = opened.length;
    await page.mouse.click(button.at.x, button.at.y);
    await poll(async () => opened.length > windowsBefore, 10_000);
    await page.waitForTimeout(1_500);
    const link = `https://t.me/${BOT_NAME}?start=${has64 ? start : 'otp'}`;
    rec.step(`client patch #63b: a real press on "MỞ TELEGRAM" opens ${has64 ? 'the request\'s own link (#64) ' : ''}${link.replace(start, '<start>')}, sends no code, the popup stays`,
      opened.length === windowsBefore + 1 && opened[opened.length - 1].url === link
        && !rec.calls.some((c) => c.atMs >= pressedAt && (c.command === 'activePhone' || c.command === 'deactivePhone'))
        && await page.evaluate(() => Boolean(window.__nt.opened('OTPPopup'))), opened.slice(windowsBefore));
    await page.evaluate(() => { window.__nt.opened('OTPPopup').edtBox_otp.string = ''; });
    await shot(page, rec, 'otp-link-telegram-button');
  }

  // The lobby and minigame sockets dropped and logged in again: each login asks the lobby to close the OTP popup.
  const hidesBefore = await page.evaluate(() => window.__nt.countOtpHides());
  const droppedSockets = await page.evaluate(() => window.__nt.dropSockets());
  const loggedInAgain = await poll(async () => (await page.evaluate(() => window.__nt.countOtpHides())) >= hidesBefore + 2, 30_000);
  await page.waitForTimeout(1_000);
  const stillOpen = await page.evaluate((words) => window.__nt.otp()?.message === words, requested);
  rec.step(has63b
    ? `client patch #63b: ${droppedSockets.join(' + ')} dropped and logged in again, and the OTP popup is still open`
    : `without #63b: ${droppedSockets.join(' + ')} dropped and logged in again, and the OTP popup closed (the bug #63b fixes)`,
  droppedSockets.length === 2 && Boolean(loggedInAgain) && stillOpen === has63b, { droppedSockets, loggedInAgain, stillOpen });
  if (!stillOpen) {
    // The player asks again: the popup opens as after getOTPCode (KichHoatSDTPopup.activateCallback, with the answer it had).
    await page.evaluate((words) => window.__nt.component('KichHoatSDTPopup').activateCallback(JSON.stringify({ status: 0, data: { message: words } })), requested);
    if (!rec.step('the OTP popup is open again for the code', await waitFor(page, (words) => window.__nt.otp()?.message === words, requested, 10_000))) return;
  }

  // ---- c. The player opens the bot through the request's link (what "MỞ TELEGRAM" opened: /start <code>), then shares their own number.
  let seq = await telegram.lastSeq();
  rec.step('the fake hands the worker the /start of the request\'s link', await telegram.queue(text(1000, PLAYER_TELEGRAM, `/start ${start}`)));
  const greeting = await telegram.sent(PLAYER_TELEGRAM, /^👋 <b>Xin chào /, seq);
  rec.step(`the bot greets the account by name, "Xin chào ${player.displayName}!", with the number typed (09•••••678) and the share button`,
    Boolean(greeting) && greeting.text.startsWith(`👋 <b>Xin chào ${player.displayName}!</b>`) && greeting.text.includes('<b>09•••••678</b>')
      && greeting.parse_mode === 'HTML' && greeting.reply_markup?.keyboard?.[0]?.[0]?.request_contact === true, greeting?.text);
  rec.step('the request names the Telegram user that opened its link',
    psql(`SELECT telegram_user_id FROM identity.phone_request WHERE player_id = ${playerId} AND state = 0`) === String(PLAYER_TELEGRAM));
  seq = await telegram.lastSeq();
  rec.step('the fake hands the worker the contact the player shares (their own number)',
    await telegram.queue(contact(1001, PLAYER_TELEGRAM, '+84912345678', PLAYER_TELEGRAM)));
  const linkMessage = await telegram.sent(PLAYER_TELEGRAM, /MÃ XÁC MINH[\s\S]*<code>(\d{6})<\/code>/, seq);
  const linkCode = /MÃ XÁC MINH[\s\S]*<code>(\d{6})<\/code>/.exec(linkMessage?.text ?? '')?.[1] ?? null;
  if (!rec.step('the bot sends the code to that chat in Telegram HTML: "MÃ XÁC MINH", <code>NNNNNN</code> (a tap copies it), số <b>09•••••678</b>, with the share button',
    Boolean(linkCode) && linkMessage.parse_mode === 'HTML' && linkMessage.text.includes('<b>09•••••678</b>') && linkMessage.reply_markup?.keyboard?.[0]?.[0]?.request_contact === true,
    { text: linkMessage?.text, markup: linkMessage?.reply_markup })) return;
  rec.step(`the code came through the link: it names the account (👤 Tài khoản: <b>${player.displayName}</b>), and the link is spent`,
    linkMessage.text.includes(`👤 Tài khoản: <b>${player.displayName}</b>`)
      && psql(`SELECT count(*) FROM identity.phone_request WHERE player_id = ${playerId} AND start_hash IS NOT NULL`) === '0', linkMessage.text);
  rec.step('the database keeps only the code\'s hash, never the code',
    psql(`SELECT count(*) FROM identity.phone_code WHERE phone = '84912345678' AND state = 0 AND position(convert_to('${linkCode}', 'UTF8') in hash) = 0`) === '1');

  // ---- d. The code typed.
  let since = rec.now();
  await sendCode(page, linkCode);
  const activated = await rec.call('activePhone', since);
  rec.step(`activePhone: status 0 "Kích hoạt SĐT thành công.", data.phone ${MASKED}`,
    activated?.body?.status === 0 && activated.body.data?.message === 'Kích hoạt SĐT thành công.' && activated.body.data?.phone === MASKED && activated.query.otp === linkCode, activated?.body);
  rec.step('the OTP popup hides itself after sending', await waitFor(page, () => !window.__nt.opened('OTPPopup'), null, 10_000));
  rec.step('the toast says "Kích hoạt SĐT thành công."', await waitFor(page, () => window.__nt.toast() === 'Kích hoạt SĐT thành công.', null, 10_000),
    await page.evaluate(() => window.__nt.toast()));
  rec.step(`GameConfigManager.phoneNumber is "${MASKED}"`, await waitFor(page, (m) => window.__nt.phoneNumber() === m, MASKED, 10_000),
    await page.evaluate(() => window.__nt.phoneNumber()));
  rec.step('the database links the account to the number and the Telegram user that shared it',
    psql(`SELECT phone || ' ' || telegram_user_id || ' ' || telegram_chat_id FROM identity.phone_link WHERE player_id = ${playerId}`) === `84912345678 ${PLAYER_TELEGRAM} ${PLAYER_TELEGRAM}`);
  await shot(page, rec, 'activated-toast');
  profile = await openProfile(page, rec, 'after Kích hoạt');
  rec.step(`the profile shows ${MASKED} and Hủy SĐT, no Kích hoạt`, profile && profile.phone === MASKED && profile.phoneShown && profile.unlink && !profile.activate, profile);
  await shot(page, rec, 'profile-linked');

  // ---- d2. The email: Thêm email, typed, kept as typed (no code: the owner, 2026-11-25).
  rec.step('the profile shows Thêm email, no address', profile && profile.addEmail && !profile.emailShown, profile);
  await page.evaluate(() => { const p = window.__nt.opened('ProfilesPopup'); window.__nt.click(p.btn_kichhoat_email); });
  if (!rec.step('Thêm email opens ActiveEmailPopup', await waitFor(page, () => Boolean(window.__nt.opened('ActiveEmailPopup'))))) return;
  since = rec.now();
  await page.evaluate(() => {
    const a = window.__nt.opened('ActiveEmailPopup');
    a.edtBox_email.string = 'NguyenVanA@Gmail.COM';
    window.__nt.click(a.btn_kichhoat);
  });
  const registered = await rec.call('registerEmail', since);
  rec.step('registerEmail: status 0 "Đã lưu email của bạn."', registered?.body?.status === 0 && registered.body.data?.message === 'Đã lưu email của bạn.'
    && registered.query.email === 'NguyenVanA@Gmail.COM', registered?.body);
  rec.step('the database keeps the address in its form (the domain in lower case)',
    psql(`SELECT email FROM identity.player_email WHERE player_id = ${playerId}`) === 'NguyenVanA@gmail.com');
  if (has64) {
    rec.step('client patch #64: the toast says "Đã lưu email của bạn.", no email OTP popup, GameConfigManager.email is the address masked',
      await waitFor(page, () => window.__nt.toast() === 'Đã lưu email của bạn.' && window.__nt.email() === 'N***A@Gmail.COM', null, 10_000)
        && !(await page.evaluate(() => Boolean(window.__nt.opened('OTPMailPopup')))), await page.evaluate(() => ({ toast: window.__nt.toast(), email: window.__nt.email() })));
  } else {
    rec.step('without patch #64 the email OTP popup opens (the server offers no verifyEmail): closed by hand',
      await waitFor(page, () => Boolean(window.__nt.opened('OTPMailPopup')), null, 10_000));
    await page.evaluate(() => { const o = window.__nt.opened('OTPMailPopup'); if (o) o.hide(); });
  }
  await shot(page, rec, 'email-saved');
  await closeProfile(page);

  // ---- e. A reload: a fresh LogIn with the refresh token; the client keeps nothing across it, so the number it shows comes from cmd 100's ph alone
  // (LobbyViewController.ts:2201-2218).
  await page.reload({ waitUntil: 'commit', timeout: BOOT_MS });
  if (!rec.step('reload: logged in again by itself', await waitFor(page, (name) => {
    const s = window.__nt && window.__nt.lobbyState();
    return s && s.loggedIn && s.name === name;
  }, player.displayName, BOOT_MS))) return;
  rec.step(`reload: cmd 100 carried ph — GameConfigManager.phoneNumber is "${MASKED}"`, await waitFor(page, (m) => window.__nt.phoneNumber() === m, MASKED, 10_000),
    await page.evaluate(() => window.__nt.phoneNumber()));
  rec.step(has64 ? 'reload: cmd 100 carried em — GameConfigManager.email is "N***A@gmail.com"' : 'reload without patch #64: the client does not read em (GameConfigManager.email stays "")',
    await waitFor(page, (want) => window.__nt.email() === want, has64 ? 'N***A@gmail.com' : '', 10_000), await page.evaluate(() => window.__nt.email()));
  profile = await openProfile(page, rec, 'after the reload');
  rec.step(`reload: the profile still shows ${MASKED} and Hủy SĐT`, profile && profile.phone === MASKED && profile.phoneShown && profile.unlink && !profile.activate, profile);
  if (has64) {
    rec.step('reload: the profile shows the address N***A@gmail.com, no Thêm email', profile && profile.email === 'N***A@gmail.com' && profile.emailShown && !profile.addEmail, profile);
  }
  await shot(page, rec, 'profile-after-reload');
  await closeProfile(page);
  await adminSeesTheLink(admin, rec, player);
  profile = await openProfile(page, rec, 'before Hủy');

  // ---- f. Hủy SĐT: confirmed, the code sent by the API to the linked chat, typed.
  seq = await telegram.lastSeq();
  await page.evaluate(() => { const p = window.__nt.opened('ProfilesPopup'); window.__nt.click(p.btn_huySDT); });
  const question = 'Bạn có chắc chắn muốn hủy số điện thoại này?';
  rec.step('Hủy SĐT asks first', await waitFor(page, (q) => (window.__nt.popup() ?? '').includes(q), question, 10_000), await page.evaluate(() => window.__nt.popup()));
  since = rec.now();
  rec.step('the question\'s OK is pressed', await waitFor(page, () => window.__nt.popupOk(), null, 10_000));
  const unlinkAsked = await rec.call('getOTPCode', since, STEP_MS, (c) => c.query.type === '2');
  rec.step('getOTPCode type 2: status 0 "Mã hủy SĐT đã gửi tới Telegram của bạn. Nhập mã vào đây."',
    unlinkAsked?.body?.status === 0 && unlinkAsked.body.data?.message === 'Mã hủy SĐT đã gửi tới Telegram của bạn. Nhập mã vào đây.' && unlinkAsked.query.phone === undefined, unlinkAsked);
  rec.step('the OTP popup opens with those words', await waitFor(page, () => window.__nt.otp()?.message === 'Mã hủy SĐT đã gửi tới Telegram của bạn. Nhập mã vào đây.', null, 10_000),
    await page.evaluate(() => window.__nt.otp()));
  await page.waitForTimeout(800);
  await shot(page, rec, 'otp-unlink');
  if (has63b) {
    const button = await page.evaluate(() => window.__nt.telegramButton());
    const windowsBefore = opened.length;
    const pressedAt = rec.now();
    if (button?.shown) await page.mouse.click(button.at.x, button.at.y);
    await poll(async () => opened.length > windowsBefore, 10_000);
    await page.waitForTimeout(1_000);
    rec.step(`client patch #63b: on the unlink code's popup, "MỞ TELEGRAM" opens the bot's chat https://t.me/${BOT_NAME} (no start), sends nothing, the popup stays`,
      Boolean(button?.shown) && opened.length === windowsBefore + 1 && opened[opened.length - 1].url === `https://t.me/${BOT_NAME}`
        && !rec.calls.some((c) => c.atMs >= pressedAt && c.command === 'deactivePhone') && await page.evaluate(() => Boolean(window.__nt.opened('OTPPopup'))),
      { button, opened: opened.slice(windowsBefore) });
  }
  const unlinkMessage = await telegram.sent(PLAYER_TELEGRAM, /MÃ HỦY SỐ ĐIỆN THOẠI[\s\S]*<code>(\d{6})<\/code>/, seq, 10_000);
  const unlinkCode = /MÃ HỦY SỐ ĐIỆN THOẠI[\s\S]*<code>(\d{6})<\/code>/.exec(unlinkMessage?.text ?? '')?.[1] ?? null;
  if (!rec.step('the API sent "MÃ HỦY SỐ ĐIỆN THOẠI", <code>NNNNNN</code>, in Telegram HTML to the linked chat (before it answered)',
    Boolean(unlinkCode) && unlinkMessage.parse_mode === 'HTML' && Boolean(unlinkAsked) && unlinkMessage.at <= rec.started + unlinkAsked.atMs, { text: unlinkMessage?.text, sentAt: unlinkMessage?.at, answeredAt: unlinkAsked ? rec.started + unlinkAsked.atMs : null })) return;
  since = rec.now();
  await sendCode(page, unlinkCode);
  const deactivated = await rec.call('deactivePhone', since);
  rec.step('deactivePhone: status 0 "Hủy SĐT thành công."', deactivated?.body?.status === 0 && deactivated.body.data?.message === 'Hủy SĐT thành công.' && deactivated.query.otp === unlinkCode, deactivated?.body);
  rec.step('the toast says "Hủy SĐT thành công."', await waitFor(page, () => window.__nt.toast() === 'Hủy SĐT thành công.', null, 10_000), await page.evaluate(() => window.__nt.toast()));
  rec.step('GameConfigManager.phoneNumber is ""', await waitFor(page, () => window.__nt.phoneNumber() === '', null, 10_000), await page.evaluate(() => window.__nt.phoneNumber()));
  rec.step('the database holds no link for the account', psql(`SELECT count(*) FROM identity.phone_link WHERE player_id = ${playerId}`) === '0');
  await shot(page, rec, 'unlinked-toast');
  profile = await openProfile(page, rec, 'after Hủy');
  rec.step('the profile shows Kích hoạt again, no number', profile && profile.activate && !profile.unlink && !profile.phoneShown, profile);
  await closeProfile(page);

  // The server says the same: after a reload, cmd 100's ph is empty.
  await page.reload({ waitUntil: 'commit', timeout: BOOT_MS });
  if (rec.step('reload after Hủy: logged in again by itself', await waitFor(page, (name) => {
    const s = window.__nt && window.__nt.lobbyState();
    return s && s.loggedIn && s.name === name;
  }, player.displayName, BOOT_MS))) {
    profile = await openProfile(page, rec, 'after Hủy and a reload');
    rec.step('reload after Hủy: no number, Kích hoạt shown', profile && profile.activate && !profile.unlink && !profile.phoneShown
      && (await page.evaluate(() => window.__nt.phoneNumber())) === '', profile);
    await closeProfile(page);
  }

  // ---- g. Someone else's contact, forwarded: refused in the bot's own words, and no code.
  seq = await telegram.lastSeq();
  const codesBefore = Number(psql('SELECT count(*) FROM identity.phone_code'));
  rec.step('the fake hands the worker a contact that is someone else\'s (contact.user_id ≠ from.id)',
    await telegram.queue(contact(1002, PLAYER_TELEGRAM, '+84987654321', 888000)));
  const notYours = await telegram.sent(PLAYER_TELEGRAM, /^⛔ Bot chỉ nhận số điện thoại của <b>chính bạn<\/b>/, seq);
  await sleep(1_000); // anything the bot would send after it
  const after = (await telegram.messages()).filter((m) => m.seq > seq);
  rec.step('the bot answers "⛔ Bot chỉ nhận số điện thoại của <b>chính bạn</b>…" and sends no code; the database issued none',
    Boolean(notYours) && !after.some((m) => /MÃ XÁC MINH/.test(m.text ?? '')) && Number(psql('SELECT count(*) FROM identity.phone_code')) === codesBefore
      && psql("SELECT count(*) FROM identity.phone_code WHERE phone = '84987654321'") === '0',
    { after: after.map((m) => m.text) });

  // ---- h. Phase 2: the admin removes the number of a player who lost their Telegram.
  await adminUnlinks(page, admin, rec, player, playerId);

  const calls = await telegram.calls();
  rec.step('every Bot API call carried the good token', Object.values(calls).every((c) => c.other === 0), calls);
  rec.step('no 5xx', rec.httpErrors.length === 0, rec.httpErrors);
  rec.step('no page error', rec.pageErrors.length === 0, rec.pageErrors.slice(0, 8));
  rec.step('no admin page error', rec.adminConsole.length === 0, rec.adminConsole.slice(0, 8));
  // Before the sign-in the page asks who is signed in (401); nothing else the admin's page asked may have failed.
  const adminFailed = rec.adminHttp.filter((r) => !(r.status === 401 && r.atMs <= rec.adminSignedInAt));
  rec.step('nothing the admin page asked failed (but the 401 before its sign-in)', adminFailed.length === 0, rec.adminHttp);
}

async function main() {
  for (const name of ['BASE_URL', 'E2E_PG', 'E2E_ADMIN_URL', 'E2E_ADMIN_USER', 'E2E_ADMIN_PASSWORD', 'E2E_ADMIN_OTPAUTH', 'E2E_TELEGRAM_FAKE', 'E2E_BOT_TOKEN']) {
    if (!process.env[name]) {
      console.error(`${name} is not set`);
      process.exit(2);
    }
  }
  const stamp = new Date().toISOString().replace(/[:.]/g, '-');
  const dir = process.env.E2E_ARTIFACTS_DIR ?? path.join('e2e-artifacts', `phone-${stamp}`);
  await fs.mkdir(dir, { recursive: true });
  const rec = new Recorder(dir);
  const suffix = stamp.slice(11, 19).replace(/-/g, '');
  const player = { username: `phone${suffix}`, password: 'secret123', displayName: `ph${suffix}` };
  const browser = await chromium.launch({
    executablePath: process.env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    headless: true,
    args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist', '--window-size=1400,800'],
  });
  let failed = false;
  let page = null;
  try {
    const context = await browser.newContext({ viewport: { width: 1400, height: 720 }, serviceWorkers: 'block', ignoreHTTPSErrors: true });
    await context.addInitScript(pageHelpers);
    page = await context.newPage();
    attach(page, rec);
    const adminContext = await browser.newContext({ viewport: { width: 1400, height: 1000 }, ignoreHTTPSErrors: true });
    const admin = await adminContext.newPage();
    // As the player's page: a resource the browser reports failing is told apart by its answer (adminHttp), not by its console line.
    admin.on('console', (m) => { if (m.type() === 'error' && !m.text().includes('Failed to load resource')) rec.adminConsole.push(m.text()); });
    admin.on('pageerror', (e) => rec.adminConsole.push(String(e)));
    admin.on('response', (r) => { if (r.status() >= 400) rec.adminHttp.push({ atMs: rec.now(), url: new URL(r.url()).pathname, status: r.status() }); });
    await run(page, admin, rec, player);
  } catch (error) {
    rec.step('the run ended by an error', false, String(error?.stack ?? error));
  } finally {
    failed = rec.steps.some((s) => !s.ok) || rec.steps.length === 0;
    if (failed && page && !page.isClosed()) await page.screenshot({ path: path.join(dir, 'at-failure.png') }).catch(() => {});
    await rec.save(await telegram.messages().catch(() => null)).catch(() => {});
    await browser.close();
  }
  console.log(`${failed ? 'FAIL' : 'PASS'} ${rec.steps.filter((s) => s.ok).length}/${rec.steps.length} — ${dir}`);
  process.exit(failed ? 1 : 0);
}

await main();
