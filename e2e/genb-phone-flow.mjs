#!/usr/bin/env node
// The players' phone activation in the sandbox (docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.12) through a gen B portal's own client: the
// released web build, on the site e2e/genb-local.mjs makes (phase phone-flow), driven through the client's own components — a button
// pressed by running its prefab clickEvents, as the other gen B flows press one. No SMS is sent anywhere: the code is written into the
// player's inbox, and this flow reads it from there, the way a player reads it.
//   1. logged in through the login popup (the captcha's answer read from the test database); the account popup opened on its info tab,
//      where the player has no number yet: the "Kích hoạt SĐT" button is the one shown, in the words the profile sends
//      (activePhoneNumberData.textKichHoat, [H] T627/PopupUserInfo.ts:147-149)
//   2. that button opens PopupActivePhone on tab 1, not the switchboard's tab 3: the profile says
//      needShowPopupActiveWithSwitchboard is false ([H] T613/PopupActivePhone.ts:111-120)
//   3. a number that is not a Vietnamese mobile is refused in the portal's words, and nothing is written
//   4. a mobile number: the popup turns to its code tab, says the code went to the inbox, and the six digits are there — one mail of
//      lobby.mail, whose title and sender are the feature's, holding the code the database keeps
//   5. a wrong code is refused in the portal's words; the right one activates the number and the popup says so
//   6. the account popup now shows the number masked, with no activate button
//   7. the number is still there after a reload of the page
// Every step demands no CSP violation and no uncaught page error — but the known defects of the client build this run uses, and only
// those, are excused by name (e2e/genb-phone-defects.mjs; the lead, 27/12). Nothing here is the VPS's; no code, number or token is printed.
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import path from 'node:path';
import { chromium } from 'playwright';
import { excuseOf } from './genb-phone-defects.mjs';

const env = process.env;
const cfg = {
  base: env.BASE_URL, portal: env.E2E_PORTAL, pg: env.E2E_PG, psql: env.E2E_PSQL, username: env.E2E_USERNAME,
  password: env.E2E_PASSWORD, artifacts: env.E2E_ARTIFACTS_DIR,
};
if (Object.values(cfg).some((v) => !v)) {
  console.error('genb-phone-flow.mjs is run by e2e/genb-local.mjs (E2E_PHASES=phone-flow)');
  process.exit(2);
}

// The client build this run serves, as genb-local.mjs read it (build-info.json) and measured it (the table of sha256 of every file
// served): a known defect is excused on that build alone, so an unnamed build — a new one, or the same commit built again — has nothing
// excused. Not in cfg above: a run against a build with no build-info.json still has to work, it simply excuses nothing.
const BUILD = { commit: env.E2E_CLIENT_COMMIT ?? '', table: env.E2E_CLIENT_TABLE ?? '' };

// The number this run activates: a mobile of the 09 range, made from the run's own clock so two runs against one database never meet
// over the unique index. The one it is refused for first is ten characters long (the client refuses nine or fewer by itself,
// [H] T613/PopupActivePhone.ts:290-293) and of no Vietnamese mobile range.
const MOBILE = `09${String(Date.now() % 100_000_000).padStart(8, '0')}`;
const NOT_A_MOBILE = '0123456789';
const MASKED = [...MOBILE].map((c, i) => (i > MOBILE.length - 6 ? '*' : c)).join('');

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
const answerOf = (token) => query(
  `SELECT answer FROM identity.captcha WHERE token_hash = '\\x${crypto.createHash('sha256').update(token, 'utf8').digest('hex')}'::bytea AND used_at IS NULL`);
// The player's row of identity.player_phone, by the columns asked for. Empty when there is no row at all. Since V824 that row holds the
// code of an activation in flight only: the number itself lands in identity.phone_link, whichever way it was activated.
const row = (columns) => query(
  `SELECT ${columns} FROM identity.player_phone f JOIN identity.player p ON p.id = f.player_id WHERE p.username = '${cfg.username}'`).split('|');
// The player's one number (identity.phone_link, V824): its Telegram user is null when the code came through the inbox, as it does here.
const link = (columns) => query(
  `SELECT ${columns} FROM identity.phone_link l JOIN identity.player p ON p.id = l.player_id WHERE p.username = '${cfg.username}'`).split('|');
// The code the database keeps for the player: read here only to type it, never printed.
const openCode = () => row('coalesce(f.code, \'\')')[0];

let ok = true;
function check(name, passed, detail) {
  console.log(`${passed ? 'PASS' : 'FAIL'} ${name}${passed || detail === undefined ? '' : ` — ${JSON.stringify(detail).slice(0, 600)}`}`);
  ok = ok && Boolean(passed);
  return Boolean(passed);
}

// ---- in the client's page
function installHelpers() {
  window.__csp = [];
  window.addEventListener('securitypolicyviolation', (e) => window.__csp.push({ directive: e.effectiveDirective, blocked: String(e.blockedURI).slice(0, 48) }), true);
  window.__tp = {
    cls(name) { const m = typeof window.__require === 'function' ? window.__require(name) : null; return (m && (m.default || m[name])) || null; },
    manager(name) { return this.cls(name).getInstance(); },
    scene() { return window.cc && cc.director && cc.director.getScene(); },
    live(name) {
      const s = this.scene();
      const c = s && this.cls(name);
      return c ? s.getComponentsInChildren(c).find((x) => x.isValid && x.enabledInHierarchy) || null : null;
    },
    press(handler) {
      const b = this.scene().getComponentsInChildren(cc.Button).find((x) => x.enabledInHierarchy && x.interactable && x.clickEvents.some((e) => e.handler === handler));
      if (!b) return false;
      cc.Component.EventHandler.emitEvents(b.clickEvents, new cc.Event.EventCustom('touchend', true));
      b.node.emit('click', b);
      return true;
    },
    captchaToken() { const m = this.manager('CaptchaManager'); return m && m.getToken ? m.getToken() : null; },
    inLobby() {
      const c = this.cls('LobbyViewController');
      return Boolean(c && c.Instance && c.Instance.isValid && this.manager('GamePlayManager').token);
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
    // What the portal sent for the popup: the client replaces its own built-in object with it whole
    // ([H] T606/GameConfigManager.ts:973-974), so a key missing here is a key the popup reads as undefined.
    profilePhone() {
      const d = this.manager('GameConfigManager').activePhoneNumberData;
      return d ? { ...d } : null;
    },
    // The account popup on its info tab (POPUP_USER_INFO_TAB_TYPE.USER_INFO = 0).
    openAccount() { return Boolean(this.manager('CommonPrefabsManager').showPopupUserInfo(0)); },
    // What that tab says about the phone: the number it prints, whether the row is shown at all, and the button it offers.
    account() {
      const p = this.live('PopupUserInfo');
      if (!p) return null;
      return {
        number: p.lbPhoneNumber ? p.lbPhoneNumber.string : null,
        rowShown: Boolean(p.lbPhoneNumber && p.lbPhoneNumber.node.parent.active),
        activate: Boolean(p.btnActivePhone && p.btnActivePhone.active),
        words: p.textKichHoat ? p.textKichHoat.string : null,
        held: this.manager('GamePlayManager').phoneNumber,
      };
    },
    held() { return this.manager('GamePlayManager').phoneNumber; },
    // The phone popup, through the very button of the account popup ([H] T627/PopupUserInfo.ts:333-337: btnActivePhone and
    // btnChangePhone both call onBtnChangePhoneClicked; only one of the two is ever shown).
    openPhone() { return this.press('onBtnChangePhoneClicked'); },
    phone() {
      const p = this.live('PopupActivePhone');
      if (!p) return null;
      return {
        tab1: Boolean(p.tab1 && p.tab1.active),
        tab2: Boolean(p.tab2 && p.tab2.active),
        tab3: Boolean(p.tab3 && p.tab3.active),
        title: p.lbTitle ? p.lbTitle.string : null,
        words: p.textKichHoat && p.textKichHoat.node.active ? p.textKichHoat.string : null,
      };
    },
    // Ask for a code: the number typed into the popup's own EditBox, then its own button
    // ([H] T613/PopupActivePhone.ts:290-293 → onBtnActive at :206-231).
    askCode(number) {
      const p = this.live('PopupActivePhone');
      if (!p) return false;
      p.edbPhoneNumber.string = number;
      return this.press('onBtnActiveSms');
    },
    // Hand the code in: the popup's second EditBox and its Xác nhận ([H] T613/PopupActivePhone.ts:233-262).
    sendCode(code) {
      const p = this.live('PopupActivePhone');
      if (!p) return false;
      p.sendPhoneNumber.string = code;
      return this.press('onClickXacNhan');
    },
    phoneShown() { return Boolean(this.live('PopupActivePhone')); },
    // Every message the client is showing now (its toasts and message popups are Labels).
    words() {
      return this.scene().getComponentsInChildren(cc.Label).filter((l) => l.enabledInHierarchy).map((l) => l.string).filter(Boolean);
    },
  };
}

const { hostname } = new URL(cfg.base);
const browser = await chromium.launch({
  executablePath: env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
  args: [`--host-resolver-rules=MAP ${hostname} 127.0.0.1`],
});
const context = await browser.newContext({ viewport: { width: 1280, height: 720 }, ignoreHTTPSErrors: true });
const page = await context.newPage();
const pageErrors = [];
const rest = [];
page.on('pageerror', (e) => pageErrors.push(String(e.stack ?? e).split('\n').slice(0, 4).join(' | ').slice(0, 400)));
page.on('response', (r) => {
  const asked = new URL(r.url()).pathname;
  if (asked.startsWith('/api/pay/phone/')) rest.push({ asked, status: r.status() });
});
await page.addInitScript(installHelpers);
const inPage = (fn, arg) => page.evaluate(fn, arg);
const shot = (name) => page.screenshot({ path: path.join(cfg.artifacts, `phone-${cfg.portal}-${name}.png`) }).catch(() => {});
const csp = () => inPage(() => window.__csp).catch(() => []);
// Waits for the portal's own words on the page — the whole sentence, not a prefix a tab's title could also start with.
const sawWords = async (sentence, timeoutMs = 15_000) => until(async () => {
  const words = await inPage(() => window.__tp.words()).catch(() => []);
  return words.includes(sentence) ? sentence : null;
}, timeoutMs);

async function toLogin(reload = true) {
  if (reload) await page.goto(cfg.base);
  let pressed = 0;
  const shown = await until(async () => {
    if (await inPage(() => window.__tp.inLobby()).catch(() => false)) return 'lobby';
    if (await inPage(() => Boolean(window.__tp.live('PopupDangNhap') && window.__tp.captchaToken())).catch(() => false)) return 'login';
    if (Date.now() - pressed > 5_000 && await inPage(() => window.__tp.press('onClickDangNhap')).catch(() => false)) pressed = Date.now();
    return null;
  }, 150_000);
  if (!shown) throw new Error('neither the lobby nor the login popup');
  return shown;
}
// One press of the login button with the image the client holds now. Null when that image is not one the database can answer — it was
// just replaced (the popup fetches another whenever the one it holds has expired) — and the caller tries again.
async function signIn() {
  await sleep(1_500); // PopupDangNhap.checkTimeLogin drops a press within 1 s of the one before
  const token = await inPage(() => window.__tp.captchaToken());
  const answer = token ? answerOf(token) : '';
  if (!answer) return null;
  await inPage(([u, p, c]) => window.__tp.logIn(u, p, c), [cfg.username, cfg.password, answer]);
  return token;
}
const inLobby = (ms = 40_000) => until(() => inPage(() => window.__tp.inLobby()).catch(() => false), ms);
async function enterTheLobby() {
  if (await toLogin() === 'lobby') return;
  for (let tries = 0; tries < 3; tries += 1) {
    await signIn();
    if (await inLobby()) return;
  }
  throw new Error('not logged in');
}

async function main() {
  // 1.
  await enterTheLobby();
  await sleep(7_000);
  check('the player has no number yet', row('count(*)')[0] === '0', row('count(*)'));
  const profile = await inPage(() => window.__tp.profilePhone());
  check('the portal sends the popup its own settings', Boolean(profile) && profile.needShowPopupActiveWithSwitchboard === false
    && profile.isActiveWithOTP === true && profile.isActiveSms === false && Boolean(profile.textKichHoat) && Boolean(profile.textKichHoatPopup), profile);
  check('the account popup opens on its info tab', await inPage(() => window.__tp.openAccount()));
  const empty = await until(() => inPage(() => window.__tp.account()), 15_000);
  await shot('account-empty');
  if (!check('it offers "Kích hoạt SĐT" and shows no number', Boolean(empty) && empty.activate && !empty.rowShown && empty.held === ''
    && empty.words === profile.textKichHoat, empty)) return;

  // 2.
  check('that button opens the phone popup', await inPage(() => window.__tp.openPhone()));
  const open = await until(async () => {
    const p = await inPage(() => window.__tp.phone());
    return p && p.tab1 ? p : null;
  }, 20_000);
  await shot('phone-popup');
  if (!check('the popup opens on its own tab, not the switchboard\'s', Boolean(open) && open.tab1 && !open.tab2 && !open.tab3
    && open.words === profile.textKichHoatPopup, open)) return;

  // 3.
  check('a number that is not a Vietnamese mobile is asked for', await inPage((n) => window.__tp.askCode(n), NOT_A_MOBILE));
  check('it is refused in the portal\'s words', Boolean(await sawWords('Số điện thoại không hợp lệ. Chỉ nhận số di động Việt Nam.')));
  check('nothing was written for it', row('count(*)')[0] === '0', row('count(*)'));

  // 4.
  const mailsBefore = Number(query(`SELECT count(*) FROM lobby.mail m JOIN identity.player p ON p.id = m.player_id WHERE p.username = '${cfg.username}'`));
  check('a mobile number is asked for', await inPage((n) => window.__tp.askCode(n), MOBILE));
  const onTab2 = await until(async () => {
    const p = await inPage(() => window.__tp.phone());
    return p && p.tab2 ? p : null;
  }, 20_000);
  if (!check('the popup turns to its code tab', Boolean(onTab2) && onTab2.tab2 && !onTab2.tab1, onTab2)) return;
  check('it says where the code went: the inbox, not a phone (P1)', Boolean(await sawWords('Mã xác thực đã gửi vào Hộp thư của bạn.')));
  check('/api/pay/phone/send-otp answered 200',
    Boolean(await until(() => rest.some((r) => r.asked === '/api/pay/phone/send-otp' && r.status === 200), 10_000)), rest);
  const code = await until(() => openCode() || null, 10_000);
  if (!check('a six-digit code waits in the database, the number not yet active',
    Boolean(code) && /^[0-9]{6}$/.test(code) && link('count(*)')[0] === '0', { digits: code ? code.length : 0 })) return;
  const mail = query(`SELECT m.title, m.sent_by, m.content LIKE '%' || f.code || '%'
    FROM lobby.mail m JOIN identity.player p ON p.id = m.player_id JOIN identity.player_phone f ON f.player_id = p.id
    WHERE p.username = '${cfg.username}' ORDER BY m.id DESC LIMIT 1`).split('|');
  check('one mail of the feature is in the player\'s inbox, and it carries the code',
    mail[0] === 'Mã kích hoạt số điện thoại' && mail[1] === 'phone-activation' && mail[2] === 't'
    && Number(query(`SELECT count(*) FROM lobby.mail m JOIN identity.player p ON p.id = m.player_id WHERE p.username = '${cfg.username}'`)) === mailsBefore + 1,
    { title: mail[0], sentBy: mail[1], holdsTheCode: mail[2] });

  // 5.
  const wrong = String((Number(code) + 1) % 1_000_000).padStart(6, '0');
  check('a wrong code is handed in', await inPage((c) => window.__tp.sendCode(c), wrong));
  check('it is refused in the portal\'s words', Boolean(await sawWords('Mã xác thực không đúng hoặc đã hết hạn.')));
  check('the number is still not active', link('count(*)')[0] === '0', link('count(*)'));
  await sleep(1_000);
  check('the right code is handed in', await inPage((c) => window.__tp.sendCode(c), code));
  check('the popup says the number is saved', Boolean(await sawWords('Cập nhật số điện thoại thành công!')));
  await shot('activated');
  check('/api/pay/phone/verify-otp answered 200 twice',
    rest.filter((r) => r.asked === '/api/pay/phone/verify-otp' && r.status === 200).length === 2, rest);
  // The one home of a number (V824): the link, its Telegram user null because this code came through the inbox, and the code is spent.
  check('the number is the account\'s in identity.phone_link, with no code left',
    await until(() => link('l.phone, l.telegram_user_id IS NULL, l.kind').join('|') === `84${MOBILE.slice(1)}|t|1`, 8_000)
    && row('coalesce(f.code, \'-\')')[0] === '-',
    { link: link('l.phone, l.telegram_user_id IS NULL, l.kind'), code: row('coalesce(f.code, \'-\')') });
  // psql prints a boolean column as t/f — but ::text makes it "true", so no cast here.
  const linkEvents = () => query(
    `SELECT count(*), bool_and(e.telegram_user_id IS NULL) FROM identity.phone_event e`
    + ` JOIN identity.player p ON p.id = e.player_id WHERE p.username = '${cfg.username}' AND e.kind = 1`);
  check('the activation left one kind-1 event, with no Telegram user either', linkEvents() === '1|t', linkEvents());
  check('the popup is gone and the client holds the number',
    Boolean(await until(async () => !await inPage(() => window.__tp.phoneShown()), 10_000))
    && await inPage(() => window.__tp.held()) === MOBILE);

  // 6. The account popup is gone with it: opening the phone popup destroys it ([H] T627/PopupUserInfo.ts:333-336). The player opens it
  //    again, as they would.
  await sleep(1_000);
  check('the account popup opens again', await inPage(() => window.__tp.openAccount()));
  const filled = await until(async () => {
    const a = await inPage(() => window.__tp.account());
    return a && a.rowShown ? a : null;
  }, 15_000);
  await shot('account-filled');
  check('it shows the number masked, with no activate button',
    Boolean(filled) && filled.number === MASKED && !filled.activate, filled);

  // 7.
  const back = await toLogin();
  if (back === 'login') {
    let entered = false;
    for (let tries = 0; tries < 3 && !entered; tries += 1) {
      await signIn();
      entered = Boolean(await inLobby());
    }
    if (!check('logged in again after the reload', entered)) return;
  }
  await sleep(7_000);
  check('the account popup opens after the reload', await inPage(() => window.__tp.openAccount()));
  const again = await until(async () => {
    const a = await inPage(() => window.__tp.account());
    return a && a.rowShown ? a : null;
  }, 15_000);
  await shot('after-reload');
  check(`the number is there again after a reload (came back through the ${back})`,
    Boolean(again) && again.number === MASKED && !again.activate && again.held === MOBILE, again);
}

try {
  await main();
} catch (error) {
  ok = false;
  await shot('failed');
  console.log(`FAIL the flow stopped: ${String(error?.stack ?? error).slice(0, 800)}`);
} finally {
  check('no CSP violation on the page', (await csp()).length === 0, await csp());
  // The build's own known defects (LY1, HT1) are named, counted and let through; everything else fails the phase.
  const excused = pageErrors.map((text) => excuseOf(BUILD.commit, BUILD.table, text));
  const loose = pageErrors.filter((_, i) => excused[i] === null);
  const forgiven = [...new Set(excused.filter((key) => key !== null))].sort();
  console.log(`---- page errors: ${pageErrors.length}, of them excused ${pageErrors.length - loose.length}`
    + `${forgiven.length ? ` (${forgiven.join(', ')} of build ${BUILD.commit.slice(0, 9)})` : ''}`);
  check('no uncaught error on the page but this build\'s known ones', loose.length === 0, loose.slice(0, 5));
  await browser.close();
}
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-phone-flow`);
process.exit(ok ? 0 : 1);
