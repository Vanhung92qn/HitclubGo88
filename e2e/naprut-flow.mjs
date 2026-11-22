#!/usr/bin/env node
// Acceptance harness for the players' money requests (docs/THIET-KE-NAP-RUT.md §4): the real web client, on a machine of its own, against a real API, game host,
// worker, admin host and database started here (e2e/naprut-local.mjs). The cashier is the client's own (TopupPopup, CashoutPopup).
//   Nạp      the lobby's Nạp: the sandbox bank listed (its icon loaded from /rs/static), chosen, a slip of 20,000 sent — the popup says so, the history shows it
//            awaiting; the admin approves it under the page's "Nạp" tab; the worker issues the coins; the lobby's balance shows them.
//   Rút 1    the lobby's Rút: the bank chosen, 250,000 asked — held at once (the lobby's balance drops); the admin refuses it with a reason under the "Rút"
//            tab; the coins come back; the withdrawal history shows it refused, the reason behind its detail button.
//   Rút 2    300,000 asked, approved: the held coins leave circulation; the balance stays down.
//   Least    30,000 asked, under the server's least of 50,000: nothing held — the server refuses it (client patch #61), or a client built before #61
//            stops it at its own old floor of 200,000.
//   Cộng/trừ the admin's own page, apart from the requests: 5,000 added and 2,000 taken on it; the lobby follows; its history lists them by direction.
// After the flow the runner reconciles the books.
//
// Environment: BASE_URL, E2E_PG, E2E_PSQL, E2E_ARTIFACTS_DIR, E2E_CHROME, E2E_SIGNUP_GRANT; E2E_ADMIN_URL, E2E_ADMIN_USER, E2E_ADMIN_PASSWORD, E2E_ADMIN_OTPAUTH.
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const SIGNUP_GRANT = Number(process.env.E2E_SIGNUP_GRANT ?? 10_000_000);
const BOOT_MS = 180_000;
const STEP_MS = 30_000;

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

class Recorder {
  constructor(dir) {
    this.dir = dir;
    this.started = Date.now();
    this.steps = [];
    this.pageErrors = [];
    this.httpErrors = [];
    this.adminConsole = [];
    this.calls = [];
  }

  now() { return Date.now() - this.started; }

  step(name, ok, detail) {
    this.steps.push({ atMs: this.now(), name, ok: Boolean(ok), detail });
    console.log(`${ok ? 'ok  ' : 'FAIL'} ${name}${ok || detail === undefined ? '' : ` :: ${JSON.stringify(detail).slice(0, 700)}`}`);
    return Boolean(ok);
  }

  async call(command, since, timeoutMs = STEP_MS) {
    const until = Date.now() + timeoutMs;
    while (Date.now() < until) {
      const found = this.calls.find((c) => c.atMs >= since && c.command === command && c.body !== undefined);
      if (found) return found;
      await sleep(100);
    }
    return null;
  }

  async save() {
    await fs.mkdir(this.dir, { recursive: true });
    await fs.writeFile(path.join(this.dir, 'steps.json'), JSON.stringify(this.steps, null, 1));
    await fs.writeFile(path.join(this.dir, 'calls.json'), JSON.stringify(this.calls, null, 1));
    await fs.writeFile(path.join(this.dir, 'errors.json'), JSON.stringify({ page: this.pageErrors, http: this.httpErrors, admin: this.adminConsole }, null, 1));
  }
}

function psql(sql) {
  const run = spawnSync(process.env.E2E_PSQL ?? 'psql', [process.env.E2E_PG, '-Atc', sql], { encoding: 'utf8' });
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

// The page's own helpers, on the client's components (looked up by their registered class names).
function pageHelpers() {
  window.__nt = {
    cls(name) { return window.cc && cc.js.getClassByName(name); },
    // By each component's own class name: two bundles may register a class of one name, and a lookup by name finds only one of them.
    components(name) {
      const scene = window.cc && cc.director.getScene();
      if (!scene) return [];
      return scene.getComponentsInChildren(cc.Component).filter((c) => cc.js.getClassName(c) === name && c.node && c.node.activeInHierarchy);
    },
    component(name) { return this.components(name)[0] || null; },
    // The message popups open now. Each popup controller keeps its own CommonPopup: the deposit slip view asks
    // BasePopupController (NganHangTaoPhieuTopupView.ts:262), the withdrawal view the lobby's PopupController
    // (NganHangCashoutView.ts:236). One is open while its black screen is up (CommonPopup.ts:71-78).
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
    gold() { const lobby = this.lobby(); return lobby && lobby.lb_tien ? Number(lobby.lb_tien.string.replace(/[^0-9]/g, '')) : null; },
    toast() { const c = this.cls('NotiView'); const n = c && (c.instance || (c.getInstance && c.getInstance())); return n && n.message ? n.message.string : null; },
    // The message popup (CommonPopup) as a person reads it, and its OK.
    popup() { const open = this.popups(); return open.length ? open.map((p) => (p.lbl_message ? p.lbl_message.string : '')).join(' | ') : null; },
    // Its OK counts only once its black screen is up (client patch #10, CommonPopup.ts:110-115): a tap during its opening is passed by, as a person's would be.
    popupOk() {
      const p = this.popups().find((o) => o.btn_ok && o.btn_ok.node.activeInHierarchy);
      if (!p) return false;
      p.btn_ok.node.emit('click', p.btn_ok);
      return true;
    },
    popupClosed() { return this.popups().length === 0; },
    // A bank of a cashier view's list, by the name the list gives its node (the bank's name once its icon loaded).
    bankNode(viewName, bank) {
      const view = this.component(viewName);
      if (!view || !view.listNganHang) return null;
      const walk = (node) => {
        if (node.name === bank) return node;
        for (const child of node.children) {
          const found = walk(child);
          if (found) return found;
        }
        return null;
      };
      return walk(view.listNganHang.node);
    },
    chooseBank(viewName, bank) {
      const view = this.component(viewName);
      const node = this.bankNode(viewName, bank);
      if (!view || !node) return false;
      view.choosedBank({ target: node });
      return true;
    },
    // History lines as the popup shows them: amount, state, bank, detail button.
    lines(itemName) {
      return this.components(itemName).map((item) => ({
        amount: item.lbl_sotien ? item.lbl_sotien.string : null,
        state: item.lbl_trangthai ? item.lbl_trangthai.string : null,
        bank: item.lbl_nganhang ? item.lbl_nganhang.string : null,
        detail: item.btn_detail ? item.btn_detail.node.activeInHierarchy : null,
        notes: item.info ? item.info.notes : null,
      }));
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
    if (url.pathname === '/gw/paygate/' || url.pathname.startsWith('/rs/static/')) {
      const call = { atMs: rec.now(), path: url.pathname, command: url.searchParams.get('command') ?? url.pathname, query: Object.fromEntries(url.searchParams), status: response.status() };
      rec.calls.push(call);
      try {
        call.body = url.pathname === '/gw/paygate/' ? await response.json() : { status: response.status() };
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

// The message popup's OK, as a person taps it: once it counts, and then the popup gone.
const ok = async (page) => (await waitFor(page, () => window.__nt.popupOk(), null, 10_000)) && waitFor(page, () => window.__nt.popupClosed(), null, 10_000);

const shot = (page, rec, name) => page.screenshot({ path: path.join(rec.dir, `${name}.png`) }).catch(() => {});

const row = (id) => psql(`SELECT status || ' ' || coalesce(balance_after::text, '-') || ' ' || coalesce(note, '-') FROM game.admin_money_adjust WHERE id = ${id}`);
const mainOf = (playerId) => Number(psql(`SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = ${playerId}`));
const held = (id) => Number(psql(`SELECT coalesce((SELECT balance FROM ledger.account WHERE kind = 91 AND owner_id = ${id}), -1)`));
const coins = (n) => n.toLocaleString('vi-VN');
// The credit mails of this fresh player. The title is Vietnamese; psql runs with the statement as a Windows argument, not UTF-8 safe, so the
// predicate stays ASCII — and nothing else mails a brand-new account in this flow, so every mail here is a "bạn đã được cộng tiền". The
// title and content themselves are asserted in the unit tests.
const mailCount = (playerId) => Number(psql(`SELECT count(*) FROM lobby.mail WHERE player_id = ${playerId}`));

async function adminSignIn(admin, rec) {
  await admin.goto(process.env.E2E_ADMIN_URL, { waitUntil: 'load', timeout: 60_000 });
  const signedIn = await admin.evaluate(async (body) => {
    const res = await fetch('/api/admin/login', { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify(body) });
    return res.status;
  }, { username: process.env.E2E_ADMIN_USER, password: process.env.E2E_ADMIN_PASSWORD, totp: totp(process.env.E2E_ADMIN_OTPAUTH) });
  if (!rec.step('the admin signs in with its password and its TOTP code', signedIn === 200, signedIn)) return false;
  await admin.reload({ waitUntil: 'load' });
  await admin.locator('.nav-item', { hasText: 'Nạp tiền' }).first().click();
  return rec.step('the admin opens "Nạp tiền"', await admin.locator('h3', { hasText: 'Yêu cầu nạp chờ duyệt' }).first().waitFor({ timeout: STEP_MS }).then(() => true, () => false));
}

// Go to one of the money pages from the menu (deposits and withdrawals are pages of their own now, the owner 2026-11-23).
async function adminGo(admin, label) {
  await admin.reload({ waitUntil: 'load' });
  await admin.locator('.nav-item', { hasText: label }).first().click();
}

// The admin decides a request: its own page (Nạp tiền for a deposit, Rút tiền for a withdrawal), its card, then the two clicks a person makes.
async function adminDecide(admin, rec, id, approve, reason, direction) {
  const deposit = direction === 'Nạp';
  await adminGo(admin, deposit ? 'Nạp tiền' : 'Rút tiền');
  if (!rec.step(`the "${deposit ? 'Nạp tiền' : 'Rút tiền'}" page shows its queue`, await admin.locator('h3', { hasText: `Yêu cầu ${deposit ? 'nạp' : 'rút'} chờ duyệt` }).first().waitFor({ timeout: STEP_MS }).then(() => true, () => false))) return false;
  const card = admin.locator('.mn-request', { hasText: `#${id}` });
  if (!rec.step(`request #${id} shows in the queue`, await card.first().waitFor({ timeout: STEP_MS + 10_000 }).then(() => true, () => false))) return false;
  await admin.waitForTimeout(800); // the page's own rise-in, so the picture shows the card
  await shot(admin, rec, `admin-queue-${id}`);
  if (approve) {
    await card.locator('button', { hasText: 'Duyệt' }).first().click();
    await card.locator('button', { hasText: 'Xác nhận duyệt' }).click();
  } else {
    await card.locator('button', { hasText: 'Từ chối' }).first().click();
    await card.locator('input').fill(reason);
    await card.locator('button', { hasText: 'Xác nhận từ chối' }).click();
  }
  return rec.step(`request #${id} leaves the queue once decided`, await card.first().waitFor({ state: 'detached', timeout: STEP_MS }).then(() => true, () => false));
}

async function openCashier(page, rec, button, popup, view, since) {
  await page.evaluate((name) => { const lobby = window.__nt.lobby(); lobby[name].node.emit('click', lobby[name]); }, button);
  const listed = await waitFor(page, (a) => Boolean(window.__nt.component(a.popup) && window.__nt.bankNode(a.view, 'Techcombank')), { popup, view });
  const bankAccounts = await rec.call('fetchBankAccounts', since, 5_000);
  const icon = rec.calls.find((c) => c.atMs >= since && c.path === '/rs/static/lb_icon_bank_techcombank.png');
  return rec.step(`${popup}: the configured bank Techcombank is listed — fetchBankAccounts answered, its icon loaded from /rs/static`,
    listed && bankAccounts?.body?.status === 0 && icon?.status === 200, { listed, bankAccounts: bankAccounts?.body?.status, icon: icon?.status });
}

async function run(page, admin, rec, player) {
  await page.goto(process.env.BASE_URL, { waitUntil: 'commit', timeout: BOOT_MS });
  if (!rec.step('the lobby is ready, logged out', await waitFor(page, () => {
    const s = window.__nt && window.__nt.lobbyState();
    const popups = window.__nt && window.__nt.cls('PopupController');
    return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
  }, null, BOOT_MS))) return;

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
  rec.step(`the lobby shows the sign-up grant ${coins(SIGNUP_GRANT)}`, await waitFor(page, (g) => window.__nt.gold() === g, SIGNUP_GRANT), await page.evaluate(() => window.__nt.gold()));

  // ---- Nạp: the slip, then the history awaiting.
  let since = rec.now();
  if (!await openCashier(page, rec, 'btn_nap', 'TopupPopup', 'NganHangTaoPhieuTopupView', since)) return;
  rec.step('the deposit slip view chooses the bank and shows its account', await page.evaluate(() => {
    if (!window.__nt.chooseBank('NganHangTaoPhieuTopupView', 'Techcombank')) return false;
    const view = window.__nt.component('NganHangTaoPhieuTopupView');
    return view.lbl_sotaikhoan.string === '0123456789' && view.currentBankInfo != null;
  }));
  await shot(page, rec, 'nap-slip');
  since = rec.now();
  await page.evaluate(() => {
    const view = window.__nt.component('NganHangTaoPhieuTopupView');
    view.edt_sotien.string = '20000';
    view.edt_nguoigui.string = 'Nguyen Van A';
    view.edt_ghichu.string = 'e2e nap';
    view.requestNapTien();
  });
  const slip = await rec.call('createTransactionSlip', since);
  const depositId = Number(psql(`SELECT coalesce(max(id), 0) FROM game.admin_money_adjust WHERE player_id = ${playerId} AND amount > 0`));
  rec.step('createTransactionSlip slipType 1: status 0, the request awaits (nothing moved)',
    slip?.body?.status === 0 && slip.query.slipType === '1' && row(depositId).startsWith('0 ') && mainOf(playerId) === SIGNUP_GRANT, slip?.body);
  rec.step('the popup says the request was sent', await waitFor(page, (id) => (window.__nt.popup() ?? '').includes(`Đã gửi yêu cầu nạp tiền 20.000đ (#${id})`), depositId),
    await page.evaluate(() => window.__nt.popup()));
  await ok(page);
  rec.step('the deposit history shows it awaiting', await waitFor(page, () => window.__nt.lines('NapNganHangHistoryItemView').some((l) => l.state === 'Đang xử lý' && l.amount.startsWith('20'))),
    await page.evaluate(() => window.__nt.lines('NapNganHangHistoryItemView')));
  await shot(page, rec, 'nap-history-awaiting');

  // ---- The admin approves it; the worker issues the coins; the lobby shows them.
  if (!await adminSignIn(admin, rec)) return;

  // The "Cài đặt nạp / rút" page: the bank grid (V478), the configured bank marked, and its editor's live VietQR. Early, before the polling
  // trips the admin's rate limiter. The write path (admin → DB → client) is proven by the cashier contract test.
  await adminGo(admin, 'Cài đặt nạp / rút');
  await admin.locator('h3', { hasText: 'Ngân hàng hiển thị cho người chơi' }).first().waitFor({ timeout: STEP_MS });
  const techCard = admin.locator('.mn-bankcard', { hasText: 'Techcombank' }).first();
  await techCard.waitFor({ timeout: STEP_MS });
  rec.step('the settings bank grid marks Techcombank configured and taking deposits',
    (await techCard.getAttribute('class') ?? '').includes('on')
      && (await techCard.locator('.mn-tag', { hasText: 'Nạp' }).first().getAttribute('class') ?? '').includes('on'),
    await techCard.innerText().catch(() => 'n/a'));
  await techCard.click();
  const qr = admin.locator('.mn-qr-img');
  const shown = await qr.waitFor({ timeout: STEP_MS }).then(() => true, () => false);
  // Wait for the <img> to actually decode its VietQR PNG (complete with a real width), not just be in the DOM.
  const loaded = shown && await qr.evaluate((img) => new Promise((done) => {
    const ok = () => done(img.complete && img.naturalWidth > 10);
    if (img.complete) { ok(); return; }
    img.addEventListener('load', ok, { once: true });
    img.addEventListener('error', () => done(false), { once: true });
    setTimeout(() => done(img.complete && img.naturalWidth > 10), 8_000);
  })).catch(() => false);
  rec.step('the bank editor shows a live VietQR image for the account', loaded, { shown, loaded });
  await shot(admin, rec, 'admin-bank-settings');
  await admin.locator('.mn-bankmodal button', { hasText: 'Đóng' }).first().click();

  if (!await adminDecide(admin, rec, depositId, true, null, 'Nạp')) return;
  rec.step('the worker issues the deposit: done, the main account +20,000', await poll(() => row(depositId).startsWith('2 ') && mainOf(playerId) === SIGNUP_GRANT + 20_000), row(depositId));
  rec.step('the lobby shows the new balance (cmd 310)', await waitFor(page, (g) => window.__nt.gold() === g, SIGNUP_GRANT + 20_000), await page.evaluate(() => window.__nt.gold()));
  rec.step('the approved deposit mailed the player "bạn đã được cộng tiền"', await poll(() => mailCount(playerId) === 1), mailCount(playerId));
  await page.evaluate(() => {
    for (const name of ['NapNganHangHistoryPopup', 'TopupPopup']) { const c = window.__nt.component(name); if (c) (c.close ? c.close() : c.hide()); }
  });

  // ---- Rút 1: held at once, refused with a reason, given back.
  let balance = SIGNUP_GRANT + 20_000;
  since = rec.now();
  if (!await openCashier(page, rec, 'btn_rut', 'CashoutPopup', 'NganHangCashoutView', since)) return;
  const withdraw = async (amount) => {
    const at = rec.now();
    await page.evaluate((a) => {
      window.__nt.chooseBank('NganHangCashoutView', 'Techcombank');
      const view = window.__nt.component('NganHangCashoutView');
      view.edt_sotaikhoan.string = '0123456789';
      view.edt_tentaikhoan.string = 'NGUYEN VAN A';
      view.edt_sotienrut.string = String(a);
      view.btn_rut.node.emit('click', view.btn_rut);
    }, amount);
    return at;
  };
  since = await withdraw(250_000);
  const held1 = await rec.call('createTransactionSlip', since);
  const refusedId = Number(psql(`SELECT coalesce(max(id), 0) FROM game.admin_money_adjust WHERE player_id = ${playerId} AND amount < 0`));
  rec.step('createTransactionSlip slipType 2: status 0, 250,000 held at once',
    held1?.body?.status === 0 && held1.query.slipType === '2' && held(refusedId) === 250_000 && mainOf(playerId) === balance - 250_000, { body: held1?.body, held: held(refusedId), main: mainOf(playerId) });
  rec.step('the popup says the coins are held', await waitFor(page, (id) => (window.__nt.popup() ?? '').includes(`Đã gửi yêu cầu rút tiền 250.000đ (#${id})`), refusedId),
    await page.evaluate(() => window.__nt.popup()));
  await ok(page);
  rec.step('the lobby shows the balance less the held coins', await waitFor(page, (g) => window.__nt.gold() === g, balance - 250_000), await page.evaluate(() => window.__nt.gold()));
  rec.step('the withdrawal history shows it awaiting', await waitFor(page, () => window.__nt.lines('RutNganHangHistoryItemView').some((l) => l.state === 'Đang xử lý')),
    await page.evaluate(() => window.__nt.lines('RutNganHangHistoryItemView')));
  await shot(page, rec, 'rut-history-awaiting');

  if (!await adminDecide(admin, rec, refusedId, false, 'Sai thông tin tài khoản', 'Rút')) return;
  rec.step('the worker gives the held coins back: refused, the hold empty, the main account whole',
    await poll(() => row(refusedId).startsWith('3 ') && held(refusedId) === 0 && mainOf(playerId) === balance), { row: row(refusedId), held: held(refusedId), main: mainOf(playerId) });
  rec.step('the lobby shows the coins back', await waitFor(page, (g) => window.__nt.gold() === g, balance), await page.evaluate(() => window.__nt.gold()));
  await page.evaluate(() => { const c = window.__nt.component('RutNganHangHistoryPopup'); if (c) c.fetchHistory(); });
  rec.step('the withdrawal history shows it refused, the reason behind its detail button',
    await waitFor(page, () => window.__nt.lines('RutNganHangHistoryItemView').some((l) => l.state === 'Từ chối, đã hoàn xu' && l.detail && l.notes === 'Sai thông tin tài khoản')),
    await page.evaluate(() => window.__nt.lines('RutNganHangHistoryItemView')));
  await shot(page, rec, 'rut-history-refused');
  await page.evaluate(() => { const c = window.__nt.component('RutNganHangHistoryPopup'); if (c) c.hide(); });

  // ---- Rút 2: approved — the held coins leave circulation.
  since = await withdraw(300_000);
  const held2 = await rec.call('createTransactionSlip', since);
  const approvedId = Number(psql(`SELECT coalesce(max(id), 0) FROM game.admin_money_adjust WHERE player_id = ${playerId} AND amount < 0`));
  rec.step('a second withdrawal request holds 300,000', held2?.body?.status === 0 && approvedId !== refusedId && held(approvedId) === 300_000, held2?.body);
  await ok(page);
  if (!await adminDecide(admin, rec, approvedId, true, null, 'Rút')) return;
  balance -= 300_000;
  rec.step('the worker takes the held coins out of circulation: done, the hold empty, the main account down',
    await poll(() => row(approvedId).startsWith('2 ') && held(approvedId) === 0 && mainOf(playerId) === balance), { row: row(approvedId), held: held(approvedId), main: mainOf(playerId) });
  await shot(admin, rec, 'admin-after');
  await page.evaluate(() => { const c = window.__nt.component('RutNganHangHistoryPopup'); if (c) c.hide(); });

  // ---- Under the server's least (50,000): nothing is held. A client with patch #61 sends the slip and the server refuses it in its own
  // words; a client built before #61 stops it itself at its old floor of 200,000 (NganHangCashoutView.ts:133).
  since = await withdraw(30_000);
  await sleep(1_500);
  const under = rec.calls.find((c) => c.atMs >= since && c.command === 'createTransactionSlip');
  const toast = (await page.evaluate(() => window.__nt.toast())) ?? '';
  const asked = Number(psql(`SELECT count(*) FROM game.admin_money_adjust WHERE player_id = ${playerId} AND amount = -30000`));
  rec.step(under
    ? 'under the server\'s least of 50,000 the server refuses the slip (client #61) and holds nothing'
    : 'under the server\'s least of 50,000 nothing is held - this client build is before #61 and stops it at its own 200,000',
  asked === 0 && mainOf(playerId) === balance && (under ? under.body?.status !== 0 && toast.includes('tối thiểu là 50.000') : toast.includes('200,000')),
  { sent: Boolean(under), body: under?.body, toast });
  await shot(page, rec, 'rut-floor');
  await page.evaluate(() => { const c = window.__nt.component('CashoutPopup'); if (c) c.hide(); });

  // ---- "Cộng / trừ xu", a page of its own: the admin adds 5,000 and takes 2,000 on the page; the lobby follows each; the history lists
  // them apart from the players' requests, by direction.
  await admin.reload({ waitUntil: 'load' });
  await admin.locator('.nav-item', { hasText: 'Cộng / trừ tiền' }).first().click();
  if (!rec.step('the admin opens "Cộng / trừ tiền", a page apart', await admin.locator('h3', { hasText: 'Chọn người chơi' }).first().waitFor({ timeout: STEP_MS }).then(() => true, () => false))) return;
  const adminAdjust = async (mode, amount, reason) => {
    const word = mode === 'add' ? 'Cộng' : 'Trừ';
    await admin.locator('.mn-tabs button', { hasText: word }).first().click();
    await admin.locator('.mn-find input').fill(player.username);
    const hit = admin.locator('.mn-hit', { hasText: `@${player.username}` });
    await hit.first().waitFor({ timeout: STEP_MS });
    await hit.locator('button', { hasText: word }).first().click();
    const dialog = admin.locator('.mn-modal');
    await dialog.locator('#mn-amount').fill(String(amount));
    await dialog.locator('#mn-reason').fill(reason);
    await dialog.locator('.mn-actions button.btn:not(.ghost)').first().click();
    await dialog.locator('button', { hasText: 'Xác nhận' }).first().click();
    const answered = await dialog.locator('.mn-answer.ok').first().waitFor({ timeout: STEP_MS + 10_000 }).then(() => true, () => false);
    await shot(admin, rec, `admin-coins-${mode}`);
    await dialog.locator('button', { hasText: 'Đóng' }).first().click();
    return answered;
  };
  balance += 5_000;
  rec.step('the admin adds 5,000 on the page: the dialog answers done, the main account +5,000', await adminAdjust('add', 5_000, 'e2e cộng xu') && await poll(() => mainOf(playerId) === balance), mainOf(playerId));
  rec.step('the lobby shows the added coins (cmd 310)', await waitFor(page, (g) => window.__nt.gold() === g, balance), await page.evaluate(() => window.__nt.gold()));
  rec.step('adding 5,000 mailed the player too (a cộng mails, from either page)', await poll(() => mailCount(playerId) === 2), mailCount(playerId));
  balance -= 2_000;
  rec.step('the admin takes 2,000 on the page: the dialog answers done, the main account -2,000', await adminAdjust('take', 2_000, 'e2e trừ xu') && await poll(() => mainOf(playerId) === balance), mainOf(playerId));
  rec.step('the lobby shows the taken coins (cmd 310)', await waitFor(page, (g) => window.__nt.gold() === g, balance), await page.evaluate(() => window.__nt.gold()));
  rec.step('taking 2,000 mails nothing (the owner: only a cộng tells the player)', mailCount(playerId) === 2, mailCount(playerId));
  // The admin's own orders (source 1), never a player's request (source 2). One API read (both directions) retried past the admin host's
  // rate limit (429) — this busy a flow drains its token bucket; a per-direction read would spend its retries before the bucket refills.
  await admin.locator('.mn-tabs button', { hasText: 'Cộng' }).first().click();
  await shot(admin, rec, 'admin-coins-history');
  let orders = [];
  for (let attempt = 0; attempt < 15; attempt++) {
    const r = await admin.evaluate(async () => {
      const res = await fetch('/api/admin/money-adjustments?source=1&size=20', { headers: { Accept: 'application/json' } });
      return { status: res.status, body: res.ok ? await res.json() : null };
    });
    if (r.status === 200) { orders = r.body; break; }
    await admin.waitForTimeout(3_000);
  }
  const added = orders.filter((o) => o.amount > 0);
  const taken = orders.filter((o) => o.amount < 0);
  rec.step('its history lists the admin\'s own orders by direction, never a player\'s request',
    added.length === 1 && added[0].reason === 'e2e cộng xu' && added[0].amount === 5_000
      && taken.length === 1 && taken[0].reason === 'e2e trừ xu' && taken[0].amount === -2_000
      && !orders.some((o) => o.source === 2),
    { orders: orders.map((o) => `${o.amount} ${o.reason} s${o.source}`) });

  rec.step('no 5xx', rec.httpErrors.length === 0, rec.httpErrors);
  rec.step('no page error', rec.pageErrors.length === 0, rec.pageErrors.slice(0, 8));
}

async function main() {
  for (const name of ['BASE_URL', 'E2E_PG', 'E2E_ADMIN_URL', 'E2E_ADMIN_USER', 'E2E_ADMIN_PASSWORD', 'E2E_ADMIN_OTPAUTH']) {
    if (!process.env[name]) {
      console.error(`${name} is not set`);
      process.exit(2);
    }
  }
  const stamp = new Date().toISOString().replace(/[:.]/g, '-');
  const dir = process.env.E2E_ARTIFACTS_DIR ?? path.join('e2e-artifacts', `naprut-${stamp}`);
  await fs.mkdir(dir, { recursive: true });
  const rec = new Recorder(dir);
  const suffix = stamp.slice(11, 19).replace(/-/g, '');
  const player = { username: `naprut${suffix}`, password: 'secret123', displayName: `nr${suffix}` };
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
    admin.on('console', (m) => { if (m.type() === 'error') rec.adminConsole.push(m.text()); });
    admin.on('pageerror', (e) => rec.adminConsole.push(String(e)));
    await run(page, admin, rec, player);
  } catch (error) {
    rec.step('the run ended by an error', false, String(error?.stack ?? error));
  } finally {
    failed = rec.steps.some((s) => !s.ok) || rec.steps.length === 0;
    if (failed && page && !page.isClosed()) await page.screenshot({ path: path.join(dir, 'at-failure.png') }).catch(() => {});
    await rec.save().catch(() => {});
    await browser.close();
  }
  console.log(`${failed ? 'FAIL' : 'PASS'} ${rec.steps.filter((s) => s.ok).length}/${rec.steps.length} — ${dir}`);
  process.exit(failed ? 1 : 0);
}

await main();
