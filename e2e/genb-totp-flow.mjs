#!/usr/bin/env node
// The players' authenticator (docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.10 and §2.11) through a gen B portal's own client: the patched web
// build, on the site e2e/genb-local.mjs makes (phase totp-flow), driven through the client's own components — a button pressed by running
// its prefab clickEvents, as the other gen B flows press one. The api runs with a sealing key this run makes and throws away.
//   1. logged in through the login popup (the captcha's answer read from the test database); the account popup opened on its security tab,
//      as the client's own reminder opens it (CommonPrefabsManager.showPopupUserInfo(SECURITY))
//   2. the QR: /api/user/totp answers ONE data:image/png;base64 string, and the client's own new Image() (LUSE.showQRCode:141-160) draws it
//      into sprQR — under the portal door's CSP, with no securitypolicyviolation: img-src 'self' data: is what lets it through
//   3. activated with the code of the secret this run's key unseals from identity.player_totp: the tab flips to its "on" face, the client's
//      OTPInfo carries the five switches, confirmed_at is set
//   4. "Luôn yêu cầu" and both withdraw switches turned on, the popup closed: the client's own confirm, then its six digits, save them
//      (login_action = 1, withdraw, withdraw_safe) — the tab's own way of saving, on closing
//   5. logged out, logged in again: code 271 and the client's six-digit popup; a wrong code is refused in the portal's words and the popup
//      comes back; the right code opens the lobby. On 271 the client throws its captcha image away and clears the answer typed
//      (PopupDangNhap:516-523), so every call after the first carries an image nobody answered: ONE image is answered for the whole
//      login, and what lets the rest through is the challenge the portal keeps for the account (§2.11)
// Every step demands no CSP violation and no uncaught page error. Nothing here is the VPS's; no code, secret or token is printed.
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import path from 'node:path';
import { chromium } from 'playwright';
import { totp } from './totp.mjs';

const env = process.env;
const cfg = {
  base: env.BASE_URL, portal: env.E2E_PORTAL, pg: env.E2E_PG, psql: env.E2E_PSQL, username: env.E2E_USERNAME,
  password: env.E2E_PASSWORD, artifacts: env.E2E_ARTIFACTS_DIR, key: env.E2E_TOTP_KEY,
};
if (Object.values(cfg).some((v) => !v)) {
  console.error('genb-totp-flow.mjs is run by e2e/genb-local.mjs (E2E_PHASES=totp-flow)');
  process.exit(2);
}

// LY1, the account popup's defect on the builds in hand (not this tab's): its loyalty card binds before its own list of milestone nodes
// exists, so LayerLoyalty.clearMilestoneItems reads the length of null and throws — on any opening of the popup, whatever tab it opens
// on, and whatever the portal sends (the portal serves no loyalty of any kind). Excused only whole — an error of THAT signature, on the
// build and table named — and only here; with the fix built, this goes. Everything else on the page is still red.
const LOYALTY_DEFECT = new Map([
  ['hitclub d92db989d23bd4e17460c962812fc1b98b264a9a', '241d60eefef3c916596352bd9ee6c8015ea740249a3d21aff90e5138962227e1'],
  ['go88 b29a73f31fbf124d78cd22af43915d9f635fc294', 'd4af0dba0b878947939b195ca92960286efe2c7cf164ba9ec2894fc4977bfc23'],
]);
const loyaltyExcused = LOYALTY_DEFECT.get(`${cfg.portal} ${env.E2E_CLIENT_COMMIT ?? ''}`) === (env.E2E_CLIENT_TABLE ?? '');
const ofTheLoyaltyCard = (error) => loyaltyExcused && error.includes('clearMilestoneItems');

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
const row = (columns) => query(
  `SELECT ${columns} FROM identity.player_totp t JOIN identity.player p ON p.id = t.player_id WHERE p.username = '${cfg.username}'`).split('|');

// ---- the code an authenticator would show, from the secret the api sealed: the run's own key opens it (AES-256-GCM, nonce(12) || ct || tag(16)).
function secretOfTheRow() {
  const sealed = Buffer.from(row('encode(t.secret, \'hex\')')[0], 'hex');
  const decipher = crypto.createDecipheriv('aes-256-gcm', Buffer.from(cfg.key, 'hex'), sealed.subarray(0, 12));
  decipher.setAuthTag(sealed.subarray(sealed.length - 16));
  const secret = Buffer.concat([decipher.update(sealed.subarray(12, sealed.length - 16)), decipher.final()]);
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
  let bits = '';
  for (const byte of secret) bits += byte.toString(2).padStart(8, '0');
  let base32 = '';
  for (let i = 0; i + 5 <= bits.length; i += 5) base32 += alphabet[parseInt(bits.slice(i, i + 5), 2)];
  return `otpauth://totp/e2e?secret=${base32}`;
}
// A code of a step this run has not spent yet: every code is spent by the statement that uses it (§2.10), so each use waits for its own
// step. Never printed.
let spent = -1;
async function freshCode(uri) {
  for (;;) {
    const now = Date.now();
    const step = Math.floor(now / 30_000);
    // Not in the last two seconds of a step: the code would be sent in the next one (the ±1 window still takes it, but the step it spends
    // would not be the one this run counted).
    if (step !== spent && (now % 30_000) < 28_000) {
      spent = step;
      return totp(uri, now);
    }
    await sleep(500);
  }
}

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
    // The OK of the client's own two-button confirmation, as a tap on it runs.
    pressOk() {
      const p = this.live('Popup2Button');
      if (!p) return false;
      const b = p.node.getComponentsInChildren(cc.Button).find((x) => x.node.activeInHierarchy && x.clickEvents.some((e) => /ok/i.test(e.handler)));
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
    // The account popup on its security tab (POPUP_USER_INFO_TAB_TYPE.SECURITY = 1), as PopupRemindVerify opens it.
    openSecurity() { return Boolean(this.manager('CommonPrefabsManager').showPopupUserInfo(1)); },
    // What the security tab holds: the QR sprite's texture, which face is shown, the switches the client keeps.
    tab() {
      const l = this.live('LayerUserSecurityEAuthen');
      const texture = l && l.sprQR && l.sprQR.spriteFrame ? l.sprQR.spriteFrame.getTexture() : null;
      const info = this.manager('GameConfigManager').OTPInfo;
      return {
        layer: Boolean(l),
        qr: texture ? { width: texture.width, height: texture.height } : null,
        on: Boolean(this.cls('UserInfo') && this.cls('UserInfo').isActiveEAuthenOTP),
        onFace: Boolean(l && l.nodeOTPActive && l.nodeOTPActive.node.active),
        offFace: Boolean(l && l.nodeOTPInActive && l.nodeOTPInActive.active),
        info: info ? { ...info } : null,
      };
    },
    activate(code) {
      const l = this.live('LayerUserSecurityEAuthen');
      l.edbOTP.string = code;
      l.onBtnKichHoatClicked();
    },
    // The three radio buttons and the two withdraw switches, through the very methods the prefab's buttons call.
    askEveryLogin() {
      const a = this.live('UserSecurityOTPActive');
      if (!a) return null;
      if (!this.press('onCheckOTPAlways')) a.onCheckOTPAlways();
      if (!a.checkOTPRutVi.active && !this.press('onCheckOTPRut')) a.onCheckOTPRut();
      if (!a.checkOTPRutKet.active && !this.press('onCheckOTPKetSat')) a.onCheckOTPKetSat();
      return { always: a.checkLuonYeuCau.active, off: a.checkTatOTPDangNhap.active, other: a.checkThietBiKhac.active, wallet: a.checkOTPRutVi.active, safe: a.checkOTPRutKet.active };
    },
    closeAccountPopup() {
      const p = this.cls('PopupUserInfo').getInstance();
      if (!p) return false;
      p.hide();
      return true;
    },
    // The six-digit popup the client shows for a code — at the security tab and at the login alike.
    sixDigits(code) {
      const p = this.live('PopupVerifyEAuthenticator');
      if (!p) return false;
      p.edbOTP.string = code;
      p.allowClickOK = true;
      p.onOKClicked();
      return true;
    },
    sixDigitsShown() { return Boolean(this.live('PopupVerifyEAuthenticator')); },
    logOut() {
      const p = this.cls('PopupUserInfo').getInstance();
      if (!p) return 'no account popup';
      return p.onBtnLogoutClicked ? (p.onBtnLogoutClicked(), 'logout pressed') : 'no logout on the popup';
    },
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
  if (asked.startsWith('/api/user/totp') || asked === '/api/user/otp/setting' || asked === '/api/user/login') rest.push({ asked, status: r.status() });
});
await page.addInitScript(installHelpers);
const inPage = (fn, arg) => page.evaluate(fn, arg);
const shot = (name) => page.screenshot({ path: path.join(cfg.artifacts, `totp-${cfg.portal}-${name}.png`) }).catch(() => {});
const csp = () => inPage(() => window.__csp).catch(() => []);
// Waits for the portal's own words on the page — the whole sentence, not a prefix a tab's title could also start with.
const sawWords = async (sentence, timeoutMs = 15_000) => until(async () => {
  const words = await inPage(() => window.__tp.words()).catch(() => []);
  return words.includes(sentence) ? sentence : null;
}, timeoutMs);

// The client loaded, logged in through its own popup; the captcha answer read from the database. With a code owed the login takes more
// than one call, so the login is driven step by step by the caller: this one only brings the page to the login popup.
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
// just replaced (the popup fetches another whenever the one it holds has expired, PopupDangNhap:178-181) — and the caller tries again.
async function signIn() {
  await sleep(1_500); // PopupDangNhap.checkTimeLogin drops a press within 1 s of the one before
  const token = await inPage(() => window.__tp.captchaToken());
  const answer = token ? answerOf(token) : '';
  if (!answer) return null;
  await inPage(([u, p, c]) => window.__tp.logIn(u, p, c), [cfg.username, cfg.password, answer]);
  return token;
}
const inLobby = (ms = 40_000) => until(() => inPage(() => window.__tp.inLobby()).catch(() => false), ms);

async function main() {
  // 1.
  if (await toLogin() === 'login') {
    let entered = false;
    for (let tries = 0; tries < 3 && !entered; tries += 1) {
      await signIn();
      entered = Boolean(await inLobby());
    }
    if (!entered) throw new Error('not logged in');
  }
  await sleep(7_000);
  // This phase runs ALONE, never in the same run as phone-flow (the lead met it on 27/12): phone-flow opens the account popup, whose
  // security tab asks for the QR, and GET /api/user/totp stores a pending secret (SimmsJsonRest.Totp.cs:70-88) — so the player already
  // has a row here and the check below goes red. Two runs, one phase each; the phases share a player and a database.
  check('no row of the player\'s authenticator yet', row('count(*)')[0] === '0', row('count(*)'));
  check('the account popup opens on its security tab', await inPage(() => window.__tp.openSecurity()));

  // 2.
  const drawn = await until(async () => {
    const tab = await inPage(() => window.__tp.tab());
    return tab.qr ? tab : null;
  }, 20_000);
  await shot('qr');
  if (!check('the client draws the QR of /api/user/totp into sprQR', Boolean(drawn && drawn.qr.width > 0 && drawn.qr.height > 0), drawn)) return;
  // The browser hands a finished answer over a little after the picture is drawn: waited for, not read once.
  check('the QR came as one data: PNG, answered 200',
    Boolean(await until(() => rest.some((r) => r.asked === '/api/user/totp' && r.status === 200), 10_000)), rest);
  check('the door\'s CSP let the data: picture through (img-src \'self\' data:)', (await csp()).length === 0, await csp());
  check('the tab shows its "off" face while the secret waits', drawn.offFace && !drawn.onFace && !drawn.on, drawn);
  check('the row is there, not confirmed', row('t.confirmed_at IS NULL, t.login_action')[0] === 't', row('t.confirmed_at IS NULL, t.login_action'));

  // 3.
  const uri = secretOfTheRow();
  await inPage((code) => window.__tp.activate(code), await freshCode(uri));
  check('the portal\'s words on activation are shown', await sawWords('Kích hoạt Authenticator OTP thành công.'));
  const on = await until(async () => {
    const tab = await inPage(() => window.__tp.tab());
    return tab.on && tab.onFace ? tab : null;
  }, 10_000);
  await shot('activated');
  if (!check('the tab flips to its "on" face, with the five switches off', Boolean(on) && on.info && Object.values(on.info).every((v) => v === false), on)) return;
  check('confirmed_at is set, every switch off', row('t.confirmed_at IS NOT NULL, t.login_action, t.withdraw, t.withdraw_safe').join('|') === 't|0|f|f',
    row('t.confirmed_at IS NOT NULL, t.login_action, t.withdraw, t.withdraw_safe'));

  // 4.
  const asked = await inPage(() => window.__tp.askEveryLogin());
  if (!check('"Luôn yêu cầu" and both withdraw switches are on in the tab', asked && asked.always && !asked.off && !asked.other && asked.wallet && asked.safe, asked)) return;
  check('closing the account popup asks the player to confirm', await inPage(() => window.__tp.closeAccountPopup())
    && Boolean(await until(() => inPage(() => Boolean(window.__tp.live('Popup2Button'))), 8_000)));
  check('the confirmation asks for six digits', await inPage(() => window.__tp.pressOk())
    && Boolean(await until(() => inPage(() => window.__tp.sixDigitsShown()), 8_000)));
  await inPage((code) => window.__tp.sixDigits(code), await freshCode(uri));
  check('the portal\'s words on saving are shown', await sawWords('Đã lưu thiết lập bảo mật.'));
  check('the three radio buttons and two switches are stored', await until(() => row('t.login_action, t.withdraw, t.withdraw_safe').join('|') === '1|t|t', 8_000),
    row('t.login_action, t.withdraw, t.withdraw_safe'));
  check('/api/user/otp/setting answered 200',
    Boolean(await until(() => rest.some((r) => r.asked === '/api/user/otp/setting' && r.status === 200), 10_000)), rest);

  // 5.
  await sleep(1_500);
  await inPage(() => window.__tp.openSecurity());
  await until(() => inPage(() => Boolean(window.__tp.cls('PopupUserInfo').getInstance())), 8_000);
  check('the player logs out', await inPage(() => window.__tp.logOut()) === 'logout pressed');
  await until(() => inPage(() => Boolean(window.__tp.live('Popup2Button'))), 8_000);
  await inPage(() => window.__tp.pressOk());
  // The lobby goes first (the client tears it down, and on some builds reloads the page), then its login popup comes back.
  check('the lobby is gone', Boolean(await until(async () => !await inPage(() => window.__tp.inLobby()).catch(() => false), 60_000)));
  check('the login popup is back', await toLogin(false) === 'login');
  let spentBefore = 0;
  let token = null;
  let owed = null;
  for (let tries = 0; tries < 3 && !owed; tries += 1) {
    spentBefore = Number(query('SELECT count(*) FROM identity.captcha WHERE used_at IS NOT NULL'));
    token = await signIn();
    if (token) owed = await until(() => inPage(() => window.__tp.sixDigitsShown()), 25_000);
  }
  await shot('owes-a-code');
  if (!check('the login owes a code: 271 and the client\'s six-digit popup', Boolean(owed))) return;
  check('the portal\'s words on the owed code are shown', Boolean(await sawWords('Vui lòng nhập mã Authenticator OTP.')));
  check('no lobby while the code is owed', !await inPage(() => window.__tp.inLobby()));
  // A code of a step long past: refused, and the popup comes back for another.
  await inPage((code) => window.__tp.sixDigits(code), totp(uri, Date.now() - 600_000));
  check('a wrong code is refused in the portal\'s words', Boolean(await sawWords('Mã OTP không đúng.')));
  check('the client asks again', Boolean(await until(() => inPage(() => window.__tp.sixDigitsShown()), 20_000)));
  // On 271 the client throws its image away, fetches another and clears the answer typed (PopupDangNhap:516-523), so from here on it
  // carries an image nobody answered: only the challenge lets those calls through.
  check('the client holds another image, which it never answers', await inPage(() => window.__tp.captchaToken()) !== token);
  await inPage((code) => window.__tp.sixDigits(code), await freshCode(uri));
  check('the right code opens the lobby', Boolean(await inLobby(60_000)));
  await shot('in');
  // The first call of that login answered an image and spent it; every call after it carried an image nobody answered, and the login
  // opened all the same — one image for the whole login, as for a login with no code (§2.11).
  const spentImage = query(`SELECT used_at IS NOT NULL FROM identity.captcha WHERE token_hash = '\\x${crypto.createHash('sha256').update(token, 'utf8').digest('hex')}'::bytea`);
  check('the image of the first call was spent', spentImage === 't', spentImage);
  const spentAfter = Number(query('SELECT count(*) FROM identity.captcha WHERE used_at IS NOT NULL'));
  check('one image answered for the whole login, codes and all', spentAfter - spentBefore === 1, { spentBefore, spentAfter });
}

try {
  await main();
} catch (error) {
  ok = false;
  await shot('failed');
  console.log(`FAIL the flow stopped: ${String(error?.stack ?? error).slice(0, 800)}`);
} finally {
  check('no CSP violation on the page', (await csp()).length === 0, await csp());
  const left = pageErrors.filter((e) => !ofTheLoyaltyCard(e));
  check('no uncaught error on the page', left.length === 0, left.slice(0, 5));
  if (left.length !== pageErrors.length) {
    console.log(`note: ${pageErrors.length - left.length} error(s) of the account popup's loyalty card (LY1), excused on this build alone`);
  }
  await browser.close();
}
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-totp-flow`);
process.exit(ok ? 0 : 1);
