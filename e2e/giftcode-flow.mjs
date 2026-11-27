#!/usr/bin/env node
// Acceptance harness for giftcodes (docs/THIET-KE-GIFTCODE.md §10 step 6): the real web client and the real admin page, against a real API, game host, worker,
// admin host and database started here (e2e/giftcode-local.mjs). The giftcode tab is the client's own (TopupPopup tab 5, GiftCodeView); no client patch.
//   Chung   the admin makes "Lì xì Tết" on its page: one shared code TET2027, 50.000đ, a mail. The player opens Nạp, the Giftcode tab, types "tet 2027": the
//           popup says it, the lobby's balance shows +50.000, the mail is there. Typed again: told as taken. A code that is not one: told so.
//   Lô      the admin makes a batch of 3 codes of 10.000–20.000đ, pauses it on the page: a code of it is "paused" to the player; run again: taken, a step of
//           1.000 within the range.
//   Admin   the page shows the uses by itself (no reload), with the player.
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

// RFC 6238 with the otpauth URI's own parameters (SHA1, 6 digits, 30 s unless it says otherwise) — as e2e/naprut-flow.mjs.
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

// The page's own helpers, on the client's components (looked up by their registered class names) — as e2e/naprut-flow.mjs.
function pageHelpers() {
  window.__nt = {
    cls(name) { return window.cc && cc.js.getClassByName(name); },
    components(name) {
      const scene = window.cc && cc.director.getScene();
      if (!scene) return [];
      return scene.getComponentsInChildren(cc.Component).filter((c) => cc.js.getClassName(c) === name && c.node && c.node.activeInHierarchy);
    },
    component(name) { return this.components(name)[0] || null; },
    // The message popups open now (GiftCodeView.ts:145 asks the lobby's PopupController).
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
      return { ready: Boolean(lobby), loggedIn: Boolean(lobby && lobby.loggedin_node && lobby.loggedin_node.active), name: lobby && lobby.lb_name ? lobby.lb_name.string : null };
    },
    gold() { const lobby = this.lobby(); return lobby && lobby.lb_tien ? Number(lobby.lb_tien.string.replace(/[^0-9]/g, '')) : null; },
    // The toast (NotiView, GiftCodeView.ts:155).
    toast() { const c = this.cls('NotiView'); const n = c && (c.instance || (c.getInstance && c.getInstance())); return n && n.message ? n.message.string : null; },
    popup() { const open = this.popups(); return open.length ? open.map((p) => (p.lbl_message ? p.lbl_message.string : '')).join(' | ') : null; },
    popupOk() {
      const p = this.popups().find((o) => o.btn_ok && o.btn_ok.node.activeInHierarchy);
      if (!p) return false;
      p.btn_ok.node.emit('click', p.btn_ok);
      return true;
    },
    popupClosed() { return this.popups().length === 0; },
    // The top-up popup's Giftcode tab (TopupPopup.ts:133-139, 312-319): its toggle checked, the view shown.
    giftcodeTab() {
      const topup = this.component('TopupPopup');
      if (!topup || !topup.tog_phuongThucNap[5]) return false;
      topup.tog_phuongThucNap[5].isChecked = true;
      return Boolean(this.component('GiftCodeView'));
    },
    // A person's typing and tap of "Nạp" (GiftCodeView.ts:114-133).
    typeGiftcode(code) {
      const view = this.component('GiftCodeView');
      if (!view) return false;
      view.edt_giftcode.string = code;
      view.requestNapGiftcode();
      return true;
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
    if (url.pathname === '/gw/paygate/') {
      let command = url.searchParams.get('command');
      let sent = null;
      if (response.request().method() === 'POST') {
        try { sent = JSON.parse(response.request().postData() ?? 'null'); command = sent?.command ?? command; } catch { /* not JSON */ }
      }
      const call = { atMs: rec.now(), path: url.pathname, method: response.request().method(), command, sent, status: response.status() };
      rec.calls.push(call);
      try { call.body = await response.json(); } catch { call.body = null; }
    }
  });
  page.on('dialog', (d) => d.dismiss().catch(() => {}));
  page.on('requestfailed', (r) => rec.httpErrors.push({ atMs: rec.now(), url: r.url().slice(0, 200), failed: r.failure()?.errorText ?? 'failed' }));
}

const waitFor = async (page, predicate, arg, timeoutMs = STEP_MS) => {
  try {
    await page.waitForFunction(predicate, arg, { timeout: timeoutMs, polling: 100 });
    return true;
  } catch {
    return false;
  }
};

const ok = async (page) => (await waitFor(page, () => window.__nt.popupOk(), null, 10_000)) && waitFor(page, () => window.__nt.popupClosed(), null, 10_000);

const shot = (page, rec, name) => page.screenshot({ path: path.join(rec.dir, `${name}.png`) }).catch(() => {});

const mainOf = (playerId) => Number(psql(`SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = ${playerId}`));
const coins = (n) => n.toLocaleString('vi-VN');

// The words the player must never read (the owner, 2026-11-23): "xu" as a word, "duyệt", "admin".
const UNSAID = [/(?<![\p{L}\p{N}])xu(?![\p{L}\p{N}])/iu, /duyệt/iu, /admin/iu];
function stringsOf(value, into = []) {
  if (typeof value === 'string') into.push(value);
  else if (Array.isArray(value)) value.forEach((v) => stringsOf(v, into));
  else if (value && typeof value === 'object') Object.values(value).forEach((v) => stringsOf(v, into));
  return into;
}

async function adminSignIn(admin, rec) {
  await admin.goto(process.env.E2E_ADMIN_URL, { waitUntil: 'load', timeout: 60_000 });
  const signedIn = await admin.evaluate(async (body) => {
    const res = await fetch('/api/admin/login', { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify(body) });
    return res.status;
  }, { username: process.env.E2E_ADMIN_USER, password: process.env.E2E_ADMIN_PASSWORD, totp: totp(process.env.E2E_ADMIN_OTPAUTH) });
  if (!rec.step('the admin signs in with its password and its TOTP code', signedIn === 200, signedIn)) return false;
  await admin.reload({ waitUntil: 'load' });
  await admin.locator('.nav-item', { hasText: 'Giftcode' }).first().click();
  return rec.step('the admin opens "Giftcode"', await admin.locator('h1', { hasText: 'Giftcode' }).first().waitFor({ timeout: STEP_MS }).then(() => true, () => false));
}

// The admin makes codes on its page as a person does: "Tạo mã", the kind's card, the few fields, "Tạo mã" — then the codes just made show at
// once (the owner, 2026-11-27: codes handed out by hand), and the campaign's detail behind them.
async function adminCreate(admin, rec, campaign) {
  await admin.locator('.page-head button', { hasText: 'Tạo mã' }).first().click();
  const form = admin.locator('.gc-modal');
  await form.waitFor({ timeout: STEP_MS });
  await form.locator('.gc-kindcard', { hasText: campaign.kindLabel }).click();
  await form.locator('.field', { hasText: 'Tên chiến dịch' }).locator('input').fill(campaign.name);
  const amounts = form.locator('.field', { hasText: 'Tiền mỗi lần nhận' });
  if (campaign.most) {
    await amounts.locator('button', { hasText: 'Ngẫu nhiên' }).click();
    await amounts.locator('input.num').nth(0).fill(String(campaign.least));
    await amounts.locator('input.num').nth(1).fill(String(campaign.most));
  } else {
    await amounts.locator('input.num').first().fill(String(campaign.least));
  }
  // The options folded show what is in force: the default sends the mail.
  const summary = await form.locator('.gc-summary').textContent().catch(() => '') ?? '';
  rec.step(`"${campaign.name}": the folded options say what is in force (one code a person, the mail)`,
    summary.includes('1 mã / người') && summary.includes('Gửi thư báo'), summary);
  if (campaign.code) {
    await form.locator('.gc-main .field').first().locator('input').fill(campaign.code);
    await form.locator('.field', { hasText: 'Số người dùng được' }).locator('input').fill(String(campaign.uses));
  } else {
    await form.locator('.field', { hasText: 'Số mã' }).locator('input').fill(String(campaign.count));
    await form.locator('.gc-more-toggle').click();
    await form.locator('.field', { hasText: 'Chữ đầu mã' }).locator('input').fill(campaign.prefix);
  }
  await admin.waitForTimeout(400);
  await shot(admin, rec, `admin-form-${campaign.prefix ?? campaign.code}`);
  await form.locator('button.mn-gold-btn', { hasText: 'Tạo mã' }).click();

  const ready = admin.locator('.gc-ready');
  const shown = await ready.waitFor({ timeout: STEP_MS }).then(() => true, () => false);
  const id = Number(psql(`SELECT coalesce(max(id), 0) FROM game.giftcode_campaign`));
  const made = psql(`SELECT string_agg(code, ' ' ORDER BY id) FROM game.giftcode_code WHERE campaign_id = ${id}`).split(' ');
  await poll(async () => (await ready.locator('.gc-ready-code').count()) === made.length, 10_000, 200);
  const listed = await ready.locator('.gc-ready-code').allInnerTexts();
  rec.step(`"${campaign.name}": the codes just made show at once, every one in the order made`,
    shown && listed.join(' ') === made.join(' '), { listed, made });
  await admin.waitForTimeout(500);
  await shot(admin, rec, `admin-ready-${campaign.prefix ?? campaign.code}`);
  await ready.locator('button[aria-label="Đóng"]').click();
  const opened = await admin.locator('.gc-detail-name', { hasText: campaign.name }).first().waitFor({ timeout: STEP_MS }).then(() => true, () => false);
  return rec.step(`the admin makes "${campaign.name}" on its page: its detail opens`, opened && id > 0, { opened, id }) ? id : null;
}

async function typeCode(page, rec, code, since) {
  await page.evaluate((c) => window.__nt.typeGiftcode(c), code);
  return rec.call('preUseGiftCodeWeb', since);
}

async function run(page, admin, rec, player) {
  await page.goto(process.env.BASE_URL, { waitUntil: 'commit', timeout: BOOT_MS });
  if (!rec.step('the lobby is ready, logged out', await waitFor(page, () => {
    const s = window.__nt && window.__nt.lobbyState();
    const popups = window.__nt && window.__nt.cls('PopupController');
    return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
  }, null, BOOT_MS))) return;

  // The player is made through /id as the register popup sends it (the register popup itself is not what this flow tests), then signs in
  // through the client's own login popup.
  const made = await page.evaluate(async (p) => {
    const res = await fetch('/id', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ command: 'register', ...p }) });
    return (await res.json()).status;
  }, player);
  if (!rec.step('the player is made through /id', made === 0, made)) return;
  await page.evaluate(() => { const lobby = window.__nt.lobby(); lobby.btn_login.node.emit('click', lobby.btn_login); });
  if (!rec.step('the login popup opens', await waitFor(page, () => Boolean(window.__nt.component('LoginPopup'))))) return;
  await page.evaluate((p) => {
    const l = window.__nt.component('LoginPopup');
    l.is_logging = false;
    l.edtBox_username.string = p.username;
    l.edtBox_password.string = p.password;
    l.loginAcc();
  }, player);
  if (!rec.step('signed in', await waitFor(page, (name) => { const s = window.__nt.lobbyState(); return s.loggedIn && s.name === name; }, player.displayName),
    await page.evaluate(() => ({ popup: window.__nt.popup(), state: window.__nt.lobbyState() })))) return;
  const playerId = Number(psql(`SELECT id FROM identity.player WHERE username = '${player.username}'`));
  rec.step(`the lobby shows the sign-up grant ${coins(SIGNUP_GRANT)}`, await waitFor(page, (g) => window.__nt.gold() === g, SIGNUP_GRANT));

  // ---- The admin makes the shared campaign on its page.
  if (!await adminSignIn(admin, rec)) return;
  const shared = await adminCreate(admin, rec, { name: 'Lì xì Tết', kindLabel: 'Mã chung', least: 50_000, code: 'TET2027', uses: 100 });
  if (!shared) return;
  rec.step('the database holds it as the page asked: one shared code TET2027, 50.000đ, 100 uses, a mail',
    psql(`SELECT c.kind || ' ' || c.amount_least || ' ' || c.amount_most || ' ' || c.mail || ' ' || x.code || ' ' || x.most_uses FROM game.giftcode_campaign AS c JOIN game.giftcode_code AS x ON x.campaign_id = c.id WHERE c.id = ${shared}`) === '1 50000 50000 true TET2027 100',
    psql(`SELECT c.kind || ' ' || c.amount_least || ' ' || c.mail || ' ' || x.code FROM game.giftcode_campaign AS c JOIN game.giftcode_code AS x ON x.campaign_id = c.id WHERE c.id = ${shared}`));
  await shot(admin, rec, 'admin-shared');

  // ---- The player: Nạp, the Giftcode tab, the code typed as a person might.
  await page.evaluate(() => { const lobby = window.__nt.lobby(); lobby.btn_nap.node.emit('click', lobby.btn_nap); });
  if (!rec.step('the top-up popup opens', await waitFor(page, () => Boolean(window.__nt.component('TopupPopup'))))) return;
  if (!rec.step('its Giftcode tab shows the code box', await waitFor(page, () => window.__nt.giftcodeTab()))) return;
  await shot(page, rec, 'client-giftcode-tab');
  let since = rec.now();
  const taken = await typeCode(page, rec, 'tet 2027', since);
  rec.step('preUseGiftCodeWeb is a POST of JSON, answered status 0', taken?.method === 'POST' && taken?.body?.status === 0 && taken?.sent?.code === 'tet 2027', taken);
  const popped = await waitFor(page, () => (window.__nt.popup() ?? '') === 'Nhận giftcode thành công! Bạn được cộng 50.000đ vào tài khoản.');
  rec.step('the popup says "Nhận giftcode thành công! Bạn được cộng 50.000đ vào tài khoản."', popped, await page.evaluate(() => window.__nt.popup()));
  await shot(page, rec, 'client-taken');
  await ok(page);
  rec.step('the main account +50.000 in the ledger', mainOf(playerId) === SIGNUP_GRANT + 50_000, mainOf(playerId));
  rec.step('the lobby shows the new balance', await waitFor(page, (g) => window.__nt.gold() === g, SIGNUP_GRANT + 50_000), await page.evaluate(() => window.__nt.gold()));
  rec.step('one mail "Nhận giftcode thành công" — in the money transaction',
    await poll(() => Number(psql(`SELECT count(*) FROM lobby.mail WHERE player_id = ${playerId}`)) === 1), psql(`SELECT count(*) FROM lobby.mail WHERE player_id = ${playerId}`));

  since = rec.now();
  const again = await typeCode(page, rec, 'TET2027', since);
  const at = psql(`SELECT to_char(redeemed_at AT TIME ZONE 'Asia/Ho_Chi_Minh', 'HH24:MI DD/MM/YYYY') FROM game.giftcode_redemption WHERE player_id = ${playerId}`);
  const told = `Bạn đã nhận giftcode này rồi: +50.000đ lúc ${at}.`;
  rec.step('typed again: status 1, told as taken, with its time', again?.body?.status === 1 && again.body.data?.message === told, again?.body);
  rec.step('the toast says it', await waitFor(page, (t) => window.__nt.toast() === t, told), await page.evaluate(() => window.__nt.toast()));
  rec.step('no second coins', mainOf(playerId) === SIGNUP_GRANT + 50_000, mainOf(playerId));

  since = rec.now();
  const wrong = await typeCode(page, rec, 'SAI2027', since);
  rec.step('a code that is not one: "Mã giftcode không đúng. Vui lòng kiểm tra lại."',
    wrong?.body?.status === 1 && wrong.body.data?.message === 'Mã giftcode không đúng. Vui lòng kiểm tra lại.', wrong?.body);
  await shot(page, rec, 'client-wrong');

  // ---- The admin's page follows by itself: the use, with the player.
  rec.step('the campaign page shows the use by itself (no reload), with the player',
    await admin.locator('.tbl td', { hasText: `@${player.username}` }).first().waitFor({ timeout: STEP_MS }).then(() => true, () => false));
  await shot(admin, rec, 'admin-shared-used');

  // ---- A batch, paused then run again.
  await admin.locator('button', { hasText: '← Danh sách' }).first().click();
  const batch = await adminCreate(admin, rec, { name: 'Lô VIP', kindLabel: 'Mã trao tay', least: 10_000, most: 20_000, count: 3, prefix: 'VIP' });
  if (!batch) return;
  const codes = psql(`SELECT string_agg(code, ' ' ORDER BY id) FROM game.giftcode_code WHERE campaign_id = ${batch}`).split(' ');
  rec.step('three codes of the prefix and the alphabet, 8 random symbols', codes.length === 3 && codes.every((c) => /^VIP[2-9A-HJ-NP-Z]{8}$/.test(c)), codes);
  const shownCodes = await admin.locator('button.gc-copy').allInnerTexts();
  rec.step('the page lists them', codes.every((c) => shownCodes.includes(c)), shownCodes);
  await admin.locator('button', { hasText: 'Tạm dừng' }).first().click();
  rec.step('paused on the page', await poll(() => psql(`SELECT status FROM game.giftcode_campaign WHERE id = ${batch}`) === '2'));
  since = rec.now();
  const paused = await typeCode(page, rec, codes[0].toLowerCase(), since);
  rec.step('a code of a paused campaign: "Chương trình giftcode đang tạm dừng, vui lòng quay lại sau."',
    paused?.body?.data?.message === 'Chương trình giftcode đang tạm dừng, vui lòng quay lại sau.', paused?.body);
  await admin.locator('button', { hasText: 'Tiếp tục' }).first().click();
  rec.step('run again on the page', await poll(() => psql(`SELECT status FROM game.giftcode_campaign WHERE id = ${batch}`) === '1'));
  since = rec.now();
  const drawn = await typeCode(page, rec, codes[0], since);
  const amount = Number(/cộng ([\d.]+)đ/.exec(drawn?.body?.data?.message ?? '')?.[1]?.replace(/\./g, '') ?? 0);
  rec.step('taken: a drawn amount, a step of 1.000 within 10.000–20.000', drawn?.body?.status === 0 && amount >= 10_000 && amount <= 20_000 && amount % 1_000 === 0, drawn?.body);
  await ok(page);
  rec.step('the ledger holds both uses, and nothing else of the player moved', mainOf(playerId) === SIGNUP_GRANT + 50_000 + amount, mainOf(playerId));
  // The codes list says who took the code handed out, by itself (no reload), and "Chưa dùng" lists the two others.
  const takenRow = admin.locator('.tbl tr', { hasText: codes[0] });
  rec.step('the codes list says who took the code, and that it is used',
    await poll(async () => {
      const text = await takenRow.first().innerText().catch(() => '');
      return text.includes(`@${player.username}`) && text.includes('Đã dùng');
    }, STEP_MS, 500), await takenRow.first().innerText().catch(() => 'n/a'));
  await admin.locator('.gc-codebar .chip', { hasText: 'Chưa dùng' }).click();
  const unused = await poll(async () => {
    const listed = await admin.locator('button.gc-copy').allInnerTexts();
    return listed.length === 2 && !listed.includes(codes[0]) ? listed : null;
  }, 10_000, 300);
  rec.step('"Chưa dùng" lists the two codes not yet handed in', Boolean(unused), unused);
  await shot(admin, rec, 'admin-codes-taken');

  // ---- Every word the player read says "tiền", never "xu", nothing of an approval or an admin; it saw the words.
  const answers = rec.calls.filter((c) => c.path === '/gw/paygate/' && c.method === 'POST' && c.body).flatMap((c) => stringsOf(c.body));
  const mails = psql(`SELECT title || ' ' || content FROM lobby.mail WHERE player_id = ${playerId} ORDER BY id`).split('\n').filter(Boolean);
  const said = [...answers, ...mails];
  const unsaid = said.filter((words) => UNSAID.some((re) => re.test(words)));
  rec.step('nothing the player read says "xu", "duyệt" or "admin"',
    unsaid.length === 0 && mails.length === 2 && said.some((w) => w.startsWith('Nhận giftcode thành công!')) && said.some((w) => w.startsWith('Bạn đã nhận giftcode này rồi')),
    { unsaid, checked: said.length, mails });

  rec.step('no 5xx', rec.httpErrors.length === 0, rec.httpErrors);
  rec.step('no page error', rec.pageErrors.length === 0, rec.pageErrors.slice(0, 8));
  rec.step('no admin page error', rec.adminConsole.length === 0, rec.adminConsole.slice(0, 8));
}

async function main() {
  for (const name of ['BASE_URL', 'E2E_PG', 'E2E_ADMIN_URL', 'E2E_ADMIN_USER', 'E2E_ADMIN_PASSWORD', 'E2E_ADMIN_OTPAUTH']) {
    if (!process.env[name]) {
      console.error(`${name} is not set`);
      process.exit(2);
    }
  }
  const stamp = new Date().toISOString().replace(/[:.]/g, '-');
  const dir = process.env.E2E_ARTIFACTS_DIR ?? path.join('e2e-artifacts', `giftcode-${stamp}`);
  await fs.mkdir(dir, { recursive: true });
  const rec = new Recorder(dir);
  const suffix = stamp.slice(11, 19).replace(/-/g, '');
  const player = { username: `gift${suffix}`, password: 'secret123', displayName: `gc${suffix}` };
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
    // The page's own reads before the sign-in answer 401, the browser's favicon 404: resources, not errors of the page.
    admin.on('console', (m) => { if (m.type() === 'error' && !m.text().startsWith('Failed to load resource')) rec.adminConsole.push(m.text()); });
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
