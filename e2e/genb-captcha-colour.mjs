#!/usr/bin/env node
// The colour captcha (docs/cong/go88/HOP-DONG-DANG-NHAP.md §2.7, package 3a) through a gen B portal's own client: the released web build,
// on the site e2e/genb-local.mjs makes (phase captcha-colour), with the api set to draw the colour kind every time
// (Identity__CaptchaColourShare=100). What is proved here is the one thing a unit test cannot: that the player can READ which symbols are
// wanted — the label is the server's own text, and the client puts it above the image.
//   1. the login popup: its Captcha component has the label node, the label carries the portal's sentence, and the sentence is the one
//      CaptchaManager was sent (c.message)
//   2. the image is the 200 × 50 PNG the painter makes, drawn into the popup's sprite
//   3. the row behind that token holds two or three symbols, not four: the colour kind asks for its colour alone
//   4. six images in a row, each asked for by the client's own refresh: every one names a colour, every answer is two or three symbols
//   5. the sign-up popup shows its own label the same way
//   6. a wrong answer is refused in the portal's words, and the right one — the symbols of the named colour, read from the test database —
//      opens the lobby
// Every step demands no CSP violation and no uncaught page error. Nothing here is the VPS's; no answer, token or password is printed.
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import path from 'node:path';
import { chromium } from 'playwright';

const env = process.env;
const cfg = {
  base: env.BASE_URL, portal: env.E2E_PORTAL, pg: env.E2E_PG, psql: env.E2E_PSQL, username: env.E2E_USERNAME,
  password: env.E2E_PASSWORD, artifacts: env.E2E_ARTIFACTS_DIR,
};
if (Object.values(cfg).some((v) => !v)) {
  console.error('genb-captcha-colour.mjs is run by e2e/genb-local.mjs (E2E_PHASES=captcha-colour)');
  process.exit(2);
}

// The sentence the colour kind sends, and the four colours it may name (CaptchaPuzzle). The plain kind's is "Nhập các ký tự bên dưới".
const COLOUR_LABEL = /^Hãy nhập các ký tự màu (đỏ|xanh lá|xanh dương|tím)$/u;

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
  window.__cp = {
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
    // What a player sees of the captcha in the popup named: the label node as the prefab wires it, the words in it, the words the
    // server sent, and the picture drawn into the sprite.
    captchaOf(popup) {
      const p = this.live(popup);
      const c = p && p.captcha;
      if (!c) return null;
      const label = c.lbMessage;
      const node = label && label.node;
      // The frame's own rect, not getTexture(): the prefab's placeholder comes out of an atlas, whose texture is the whole sheet.
      const frame = c.spriteCaptCha ? c.spriteCaptCha.spriteFrame : null;
      const rect = frame && frame.getRect ? frame.getRect() : null;
      return {
        wired: Boolean(label),
        shown: Boolean(node && node.activeInHierarchy && node.opacity > 0 && node.scaleX !== 0),
        words: label ? label.string : null,
        sent: this.manager('CaptchaManager').getMessage(),
        above: Boolean(node && c.spriteCaptCha && node.convertToWorldSpaceAR(cc.v2(0, 0)).y > c.spriteCaptCha.node.convertToWorldSpaceAR(cc.v2(0, 0)).y),
        picture: rect ? { width: Math.round(rect.width), height: Math.round(rect.height) } : null,
      };
    },
    // Every component of that class in the scene, with the flags live() goes by: what a miss was.
    all(name) {
      const s = this.scene();
      const c = s && this.cls(name);
      return c ? s.getComponentsInChildren(c).map((x) => ({
        valid: x.isValid, enabled: x.enabled, inTree: x.enabledInHierarchy,
        active: x.node ? x.node.activeInHierarchy : null, captcha: Boolean(x.captcha),
      })) : null;
    },
    // The client's own refresh of the image (the round arrow beside it), through the popup's method.
    refresh(popup) {
      const p = this.live(popup);
      if (!p || !p.requestNewCaptcha) return false;
      p.requestNewCaptcha();
      return true;
    },
    // The login scene's own "Đăng ký" button ([H] T592/LoadingScene.ts:559-568): it hands showPopupDangKy the scene's node as the
    // parent, the same node the login popup hangs from. Called with no parent the popup goes under MiniGameNode's popupNode, which is
    // the lobby's and not in this scene — the popup is made and never shows. The method returns nothing, so read the scene for what it did.
    openSignUp() {
      const out = { threw: null, pressed: false };
      try {
        out.pressed = this.press('onClickDangKy');
        if (!out.pressed) {
          const login = this.live('PopupDangNhap');
          const m = this.manager('CommonPrefabsManager');
          out.prefab = Boolean(m.commonPrefabs && m.commonPrefabs.popupDangKy);
          m.showPopupDangKy(() => {}, login ? login.node.parent : null);
        }
      } catch (e) {
        out.threw = String((e && e.message) || e).slice(0, 200);
      }
      out.found = this.all('PopupDangKy');
      return out;
    },
    // The X of the sign-up popup, which hands the captcha back to login ([H] T619/PopupDangKy.ts:281-291).
    closeSignUp() {
      const p = this.live('PopupDangKy');
      if (!p) return false;
      p.onClickButtonClose();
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
let step = 'load';
page.on('pageerror', (e) => pageErrors.push({ step, text: String(e.stack ?? e).split('\n').slice(0, 3).join(' | ').slice(0, 300) }));
await page.addInitScript(installHelpers);
const inPage = (fn, arg) => page.evaluate(fn, arg);
const shot = (name) => page.screenshot({ path: path.join(cfg.artifacts, `captcha-${cfg.portal}-${name}.png`) }).catch(() => {});
const csp = () => inPage(() => window.__csp).catch(() => []);
const sawWords = async (sentence, timeoutMs = 15_000) => until(async () => {
  const words = await inPage(() => window.__cp.words()).catch(() => []);
  return words.includes(sentence) ? sentence : null;
}, timeoutMs);

// The client loaded and standing at its login popup with an image in hand.
async function toLogin() {
  await page.goto(cfg.base);
  let pressed = false;
  const shown = await until(async () => {
    if (await inPage(() => window.__cp.inLobby()).catch(() => false)) return 'lobby';
    if (await inPage(() => Boolean(window.__cp.live('PopupDangNhap') && window.__cp.captchaToken())).catch(() => false)) return 'login';
    // Once only: every press makes another login popup, and the one left behind is destroyed with an image still on its way.
    if (!pressed) pressed = await inPage(() => window.__cp.press('onClickDangNhap')).catch(() => false);
    return null;
  }, 150_000);
  if (!shown) throw new Error('neither the lobby nor the login popup');
  return shown;
}

try {
  step = 'login popup';
  check('the login popup is up with an image', await toLogin() === 'login');
  await shot('login');

  // 1 + 2 — the label is wired, shown, above the image, and carries exactly what the server sent. The token comes with the reply,
  // the picture a moment later (Captcha.showCaptcha loads it as a data URI), so wait for the painter's own 200 × 50 to be in the sprite.
  const drawn = await until(async () => {
    const s = await inPage(() => window.__cp.captchaOf('PopupDangNhap')).catch(() => null);
    return s?.picture?.width === 200 && s?.picture?.height === 50 ? s : null;
  }, 20_000);
  const seen = drawn ?? await inPage(() => window.__cp.captchaOf('PopupDangNhap'));
  check('the login popup wires the captcha label', seen?.wired === true, seen);
  check('the label is on screen, above the image', seen?.shown === true && seen?.above === true, seen);
  check('the label names a colour', COLOUR_LABEL.test(seen?.words ?? ''), seen?.words);
  check('the label is the sentence the server sent', seen?.words === seen?.sent, seen);
  check('the image is the painter\'s 200 × 50', Boolean(drawn), seen?.picture);

  // 3 — the row behind the token: the colour kind stores the symbols of its colour, two or three of the six drawn.
  const token = await inPage(() => window.__cp.captchaToken());
  const answer = answerOf(token);
  check('the stored answer is the two or three of that colour', /^[2-9a-hjkmnp-z]{2,3}$/.test(answer), { length: answer.length });

  // 4 — six images in a row, each asked for by the client itself.
  step = 'six refreshes';
  const labels = [];
  for (let i = 0; i < 6; i++) {
    const before = await inPage(() => window.__cp.captchaToken());
    await sleep(2_500); // CaptchaManager.canRequestCaptcha: two seconds between asks
    if (!await inPage(() => window.__cp.refresh('PopupDangNhap'))) break;
    const next = await until(async () => {
      const now = await inPage(() => window.__cp.captchaToken());
      return now && now !== before ? now : null;
    }, 15_000);
    if (!next) break;
    const shownNow = await inPage(() => window.__cp.captchaOf('PopupDangNhap'));
    labels.push({ words: shownNow?.words, length: answerOf(next).length });
  }
  check('six more images, each one of the colour kind', labels.length === 6
    && labels.every((l) => COLOUR_LABEL.test(l.words ?? '') && l.length >= 2 && l.length <= 3), labels);
  check('the colours are not all the same', new Set(labels.map((l) => l.words)).size > 1, labels.map((l) => l.words));

  // 5 — the sign-up popup shows its own label the same way.
  step = 'sign-up popup';
  await sleep(2_500);
  const opened = await inPage(() => window.__cp.openSignUp());
  check('the sign-up popup opens', opened?.threw === null
    && Boolean(opened?.found?.some((f) => f.valid && f.inTree && f.captcha)), opened);
  const signUp = await until(async () => {
    const s = await inPage(() => window.__cp.captchaOf('PopupDangKy')).catch(() => null);
    return s?.picture?.width === 200 && s?.picture?.height === 50 && s.words ? s : null;
  }, 25_000) ?? await inPage(() => window.__cp.captchaOf('PopupDangKy')).catch(() => null);
  check('the sign-up popup shows the same label', signUp?.wired === true && signUp?.shown === true
    && COLOUR_LABEL.test(signUp?.words ?? '') && signUp.words === signUp.sent
    && signUp.picture?.width === 200 && signUp.picture?.height === 50, signUp);
  await shot('signup');
  check('the sign-up popup closes', await inPage(() => window.__cp.closeSignUp()));

  // 6 — a wrong answer is refused, the right one opens the lobby.
  step = 'the login itself';
  const loginShown = await until(async () => await inPage(() => Boolean(window.__cp.live('PopupDangNhap') && window.__cp.captchaToken())), 20_000);
  check('the login popup is back', Boolean(loginShown));
  await sleep(2_500);
  const wrongToken = await inPage(() => window.__cp.captchaToken());
  const wrong = answerOf(wrongToken);
  if (check('an image to answer wrongly', Boolean(wrong))) {
    const other = wrong[0] === '2' ? `3${wrong.slice(1)}` : `2${wrong.slice(1)}`;
    await inPage(([u, p, c]) => window.__cp.logIn(u, p, c), [cfg.username, cfg.password, other]);
    check('a wrong answer is refused in the portal\'s words', Boolean(await sawWords('Mã xác thực không đúng')));
    const fresh = await until(async () => {
      const now = await inPage(() => window.__cp.captchaToken());
      return now && now !== wrongToken ? now : null;
    }, 20_000);
    check('the client holds another image after the refusal', Boolean(fresh));
  }

  for (let tries = 0; tries < 3 && !await inPage(() => window.__cp.inLobby()); tries++) {
    await sleep(2_500);
    const right = await inPage(() => window.__cp.captchaToken());
    const typed = right ? answerOf(right) : '';
    if (!typed) continue;
    await inPage(([u, p, c]) => window.__cp.logIn(u, p, c), [cfg.username, cfg.password, typed]);
    await until(async () => await inPage(() => window.__cp.inLobby()).catch(() => false), 30_000);
  }
  check('the symbols of the named colour open the lobby', await inPage(() => window.__cp.inLobby()));
  await shot('lobby');

  const violations = await csp();
  check('no CSP violation', violations.length === 0, violations);
  check('no page error', pageErrors.length === 0, pageErrors);
} catch (error) {
  check('the run finished', false, String(error).slice(0, 400));
  await shot('error');
} finally {
  await context.close();
  await browser.close();
}

console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-captcha-colour`);
process.exit(ok ? 0 : 1);
