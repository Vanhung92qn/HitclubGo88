#!/usr/bin/env node
// Tài Xỉu MD5 (gid 101, game 2100) through a gen B portal's client (the lane's M3d; docs/cong/go88/HOP-DONG-TAI-XIU-MD5.md): the patched web
// build, on the site e2e/genb-local.mjs makes (phase txmd5-flow), in a phone's Chromium held landscape, driven through the client's own
// components as e2e/genb-flow.mjs drives them (a button pressed by running its prefab clickEvents and emitting its click).
//   1. the game's switch opened (the worker's game-switch); logged in through the login popup (the captcha's answer read from the test
//      database); the lobby's balance = the ledger's; the client's phishing warning closed when it shows
//   1b. the lobby's icon of MD5 (M3e, HOP-DONG-TAI-XIU-MD5.md §3.10): the 10001 the client sends after its minigame LogIn answered with
//      MD5's row (gid 101, J 0) and a 2011; the lobby bubble's clock (T103/TXMd5MinigameNode lbTime) counts down; the tile vgmn_101's two
//      labels (LobbyViewController.mapSingleJackPotLobby vgmn_1010, vgmn_1011) show the money TaiXiuMD5Data holds
//   2. the mini game menu, then its MD5 button: 2000 sent to taixiuKCBPlugin and answered; the window shown; its jackpot frame
//      (Main/borderTabble/nodeSkeleton/NodeJackpot) off — the prefab's own (§3.8)
//   3. a round taking bets, 15 s or more left: a bet of 10,000 on Tài through the window, the md5 it shows = the round's: 2002, "Đặt cược
//      thành công!", the ledger down by it and the lobby's label with it (cmd 317) — no fund to refuse it since V770 (the house pays out of
//      its capital, 17/12)
//   4. Xỉu, the 10K chip, "Đặt cược" in the same round: 2002 sent, refused (c:2001), the window shows the words for the other side (§3.9);
//      the ledger unchanged
//   5. the bet button's lock (§2: isWaitingBetReponse is let go only by an accepted 2002): a press 1 s after sends nothing; a press past 3 s
//      sends the bet again
//   6. (gone since V770: the fund filled by a move)
//   7. the round's result (2006, or the fresh snapshot gS 3 of a narrator that saw the close late), then its settlement: the ledger =
//      before − 10,000 + wm, the label with it
//   7b. Hitclub alone (its soi cầu, configLobby.json soiCauData 101; Go88's lobby has none): a 10000 whose row 101 ends with the round's
//      total, and the client's LobbySoiCauManager holding it last (LobbySoiCauManager.ts:49-74, 104-118)
//   8. the phone turned portrait and the mini games with it, as the client's sportsbook does (SbFootballBettingController:111-112:
//      cc.view.setOrientation(ORIENTATION_PORTRAIT), then CHANGE_ORIENTATION_MINI_GAME_NODE Portrait = 0; nothing else turns them), MD5
//      opened again: the portrait prefab (MiniG/TaiXiuMD5_portrait), its jackpot frame off too
// Every step demands no CSP violation, no uncaught error, no request to another origin, no HTTP 5xx, every socket on the site.
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { chromium, devices } from 'playwright';

const env = process.env;
const cfg = {
  base: env.BASE_URL,
  portal: env.E2E_PORTAL,
  pg: env.E2E_PG,
  psql: env.E2E_PSQL ?? 'C:/pg-test/pgsql/bin/psql.exe',
  username: env.E2E_USERNAME,
  password: env.E2E_PASSWORD,
  artifacts: env.E2E_ARTIFACTS_DIR,
  workerDll: env.E2E_WORKER_DLL,
  appConnection: env.E2E_APP_CONNECTION,
};
if (Object.values(cfg).some((v) => !v)) {
  console.error('genb-txmd5-flow.mjs is run by e2e/genb-local.mjs');
  process.exit(2);
}
cfg.host = new URL(cfg.base).host;
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
const GAME = 2100;
const STAKE = 10_000;
// The words for a bet on the side the player did not bet this round (TaiXiuMessages.OtherSide, HOP-DONG-TAI-XIU-MD5.md §3.9).
const OTHER_SIDE = 'Mỗi phiên chỉ được đặt một cửa.';
const WINDOW = 'MiniGameNode/TopUI/TaiXiuMD5';
const JACKPOT = 'Main/borderTabble/nodeSkeleton/NodeJackpot';
const NAME = /^[a-z0-9]{6,20}$/;
if (!NAME.test(cfg.username)) throw new Error('the player\'s name is not one the server makes');

function query(statement) {
  const run = spawnSync(cfg.psql, [cfg.pg, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}
const playerId = query(`SELECT id FROM identity.player WHERE username = '${cfg.username}'`);
const gold = () => Number(query(`SELECT balance FROM ledger.account WHERE owner_id = ${playerId} AND kind = 1`));
const answerOf = (token) => query(`SELECT answer FROM identity.captcha WHERE token_hash = '\\x${crypto.createHash('sha256').update(token, 'utf8').digest('hex')}'::bytea AND used_at IS NULL`);
function worker(args) {
  const run = spawnSync('dotnet', [cfg.workerDll, ...args], {
    encoding: 'utf8',
    cwd: path.dirname(cfg.workerDll),
    env: { ...env, ConnectionStrings__Platform: cfg.appConnection, Platform__Portal: cfg.portal, BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh' },
  });
  if (run.status !== 0) throw new Error(`worker ${args[0]} (${run.status}): ${run.stdout} ${run.stderr}`);
  return run.stdout.trim();
}
const md5Of = (text) => crypto.createHash('md5').update(text, 'utf8').digest('hex');
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
async function until(check, timeoutMs, everyMs = 200) {
  const deadline = Date.now() + timeoutMs;
  for (;;) {
    const found = await check();
    if (found) return found;
    if (Date.now() > deadline) return null;
    await sleep(everyMs);
  }
}

// ------------------------------------------------------------------------------------------------ in the page
function installHelpers() {
  const h = {
    scene() { return window.cc && cc.director ? cc.director.getScene() : null; },
    cls(name) { try { return window.cc && cc.js ? cc.js.getClassByName(name) || null : null; } catch (e) { return null; } },
    seen(node) {
      const s = this.scene();
      if (!node || !node.activeInHierarchy) return false;
      for (let n = node; n && n !== s; n = n.parent) if (n.opacity === 0 || n.scaleX === 0 || n.scaleY === 0) return false;
      return true;
    },
    pathOf(node, root) { const a = []; for (let n = node; n && n !== (root || this.scene()); n = n.parent) a.unshift(n.name); return a.join('/'); },
    manager(name) {
      let c = this.cls(name);
      if (!c && typeof window.__require === 'function') {
        try { const m = window.__require(name); c = (m && m.default) || m; } catch (e) { c = null; }
      }
      if (!c) return null;
      return typeof c.getInstance === 'function' ? c.getInstance() : c.instance || null;
    },
    // What cc.Button does when a tap ends on it: its prefab's clickEvents, then 'click' on its node.
    press(button) {
      if (!button || !this.seen(button.node) || !button.enabledInHierarchy || !button.interactable) return false;
      cc.Component.EventHandler.emitEvents(button.clickEvents, new cc.Event.EventCustom('touchend', true));
      button.node.emit('click', button);
      return true;
    },
    pressAt(path) {
      const s = this.scene();
      const b = s && s.getComponentsInChildren(cc.Button).find((x) => this.pathOf(x.node) === path);
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no button';
    },
    pressHandler(handler) {
      const s = this.scene();
      const b = s && s.getComponentsInChildren(cc.Button).find((x) => this.seen(x.node) && x.clickEvents.some((e) => e.handler === handler));
      return b ? this.press(b) : false;
    },
    window() {
      const s = this.scene();
      const c = this.cls('TaiXiuMd5Controller');
      return s && c ? s.getComponentsInChildren(c).find((x) => x.isValid) || null : null;
    },
    md5() {
      const w = this.window();
      if (!w) return null;
      const jackpot = cc.find('Main/borderTabble/nodeSkeleton/NodeJackpot', w.node);
      return {
        path: this.pathOf(w.node), seen: this.seen(w.node), orientation: w.orientation, playing: Boolean(w.playing), sid: w.sessionID,
        left: w.gameCountDownLb && typeof w.gameCountDownLb.getTimeCoundown === 'function' ? w.gameCountDownLb.getTimeCoundown() : null,
        // The md5 the window holds (updateMD5New, TXM:1028) and its label, written a character each 20 ms (TXM:1031-1045).
        inputing: w.inputingMoney, md5: w.md5 || null, md5Label: w.lbMD5 ? w.lbMD5.string : null,
        jackpot: jackpot ? { active: jackpot.active, inHierarchy: jackpot.activeInHierarchy } : null,
      };
    },
    // MD5's lobby bubble (T103/TXMd5MinigameNode.ts:28-29, 344-370), the money it keeps (TaiXiuMD5Data, T606/MiniGameData.ts:39-53) and
    // the lobby tile's two labels it drives (LobbyViewController.ts:1028-1037, keyed vgmn_101 + index at :578).
    bubble() {
      const b = this.all('TXMd5MinigameNode').find((x) => x.isValid);
      const lobby = this.all('LobbyViewController').find((x) => x.isValid);
      const label = (k) => { const l = lobby && lobby.mapSingleJackPotLobby && lobby.mapSingleJackPotLobby.get(k); return l ? l.string : null; };
      let data = this.cls('TaiXiuMD5Data');
      if (!data && typeof window.__require === 'function') {
        try { data = window.__require('MiniGameData').TaiXiuMD5Data || null; } catch (e) { data = null; }
      }
      return {
        found: Boolean(b), time: b && b.lbTime ? b.lbTime.string : null, timeShown: Boolean(b && b.lbTime && b.lbTime.node.parent.active),
        tai: data ? data.taiMoney : null, xiu: data ? data.xiuMoney : null, tile: [label('vgmn_1010'), label('vgmn_1011')],
      };
    },
    // The soi cầu of gid 101 (T589/LobbySoiCauManager.ts:20-24): its icon, its marks (1 Tài, 0 Xỉu), or the totals it keeps for later.
    road() {
      const m = this.all('LobbySoiCauManager').find((x) => x.isValid);
      return m ? { drawn: m.mapUI.has(101), marks: m.mapData.get(101) || null, cached: m.mapCacheData.get(101) || null } : null;
    },
    // The window's own buttons, by their path under it.
    pressInWindow(path) {
      const w = this.window();
      const node = w && cc.find(path, w.node);
      const b = node && node.getComponent(cc.Button);
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no button';
    },
    state() {
      const gp = this.manager('GamePlayManager');
      const headers = this.all('HeaderUi').filter((x) => x.enabledInHierarchy && x.moneyUserLb && this.seen(x.moneyUserLb.node));
      const login = this.all('PopupDangNhap').find((x) => x.enabledInHierarchy && this.seen(x.node));
      return { loggedIn: Boolean(gp && gp.token), labels: headers.map((x) => x.moneyUserLb.string), loginSeen: Boolean(login) };
    },
    all(name) { const s = this.scene(); const c = this.cls(name); return s && c ? s.getComponentsInChildren(c) : []; },
    captchaToken() { const m = this.manager('CaptchaManager'); return m ? m.getToken() : null; },
    // The loading scene's "Đăng nhập", pressed as a player who waits for the page: only once the client holds the answer of
    // /api/user/auth asking for a captcha (CaptchaManager.data.auth > 0, its needAuth; -1 before it is asked, 0 after a reset). A popup
    // opened before decides once, at its start(), that it needs no captcha (PopupDangNhap.checkNeedShowCaptcha) and keeps no captcha box —
    // e2e/genb-flow.mjs's pressLogin, the same shape (docs/cong/hitclub/VA-CLIENT.md, package X e2e).
    pressLogin() {
      const m = this.manager('CaptchaManager');
      const auth = m && m.data ? m.data.auth : null;
      if (!(auth > 0)) return { auth, pressed: false };
      return { auth, pressed: this.pressHandler('onClickDangNhap') };
    },
    logIn(username, password, captcha) {
      const p = this.all('PopupDangNhap').find((x) => x.enabledInHierarchy && this.seen(x.node));
      if (!p) return 'no login popup';
      p.username.string = username;
      p.password.string = password;
      if (p.textBoxcaptcha) p.textBoxcaptcha.string = captcha;
      if (p.tgAutoLogin) p.tgAutoLogin.isChecked = false;
      return this.press(p.btnDangNhap) ? 'pressed' : 'the login button cannot be pressed';
    },
  };
  window.__md5 = h;
  const hook = () => {
    // The MD5 window's toasts: its popupMessageUtil (T622/PopupMessageUtil.ts:11), for its own words (TXM:597-611, 1479, 1489) and the
    // server's refusals (MiniGameNode.onErrorMessage, T589:944 → PopupMessageType.TaiXiuMD5 → TXM:287).
    const util = h.cls('PopupMessageUtil');
    if (!util || typeof util.prototype.showMessage !== 'function') {
      setTimeout(hook, 50);
      return;
    }
    const shown = util.prototype.showMessage;
    util.prototype.showMessage = function md5Message(message) {
      try { if (typeof window.__md5Toast === 'function') window.__md5Toast(String(message).slice(0, 200)); } catch (e) { /* closing */ }
      return shown.apply(this, arguments);
    };
    if (typeof cc._throw === 'function') {
      const thrown = cc._throw;
      cc._throw = function md5Thrown(error) {
        try { if (typeof window.__md5Thrown === 'function') window.__md5Thrown(String((error && error.stack) || error).split('\n').slice(0, 3).join(' | ')); } catch (e) { /* closing */ }
        return thrown.apply(this, arguments);
      };
    }
  };
  hook();
  window.addEventListener('securitypolicyviolation', (e) => {
    if (typeof window.__md5Csp === 'function') window.__md5Csp({ directive: e.effectiveDirective, blockedURI: e.blockedURI });
  }, true);
}

// ------------------------------------------------------------------------------------------------ the recorder
class StepFailed extends Error {}
const rec = {
  startedAt: Date.now(), steps: [], frames: [], toasts: [], csp: [], pageErrors: [], thrown: [], foreign: [], httpErrors: [], rest: [],
  now() { return Date.now() - this.startedAt; },
  step(name, ok, detail) {
    this.steps.push({ name, ok, atMs: this.now(), detail: detail ?? null });
    console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail === undefined ? '' : ` — ${JSON.stringify(detail)}`}`);
    if (!ok) throw new StepFailed(name);
  },
};
function parseFrame(payload) {
  if (typeof payload !== 'string') return { binary: true };
  try {
    const frame = JSON.parse(payload);
    const body = Array.isArray(frame) ? frame.find((part, i) => i > 0 && part && typeof part === 'object' && !Array.isArray(part)) : null;
    return { type: Array.isArray(frame) ? frame[0] : null, plugin: Array.isArray(frame) && typeof frame[2] === 'string' ? frame[2] : null, cmd: body && typeof body.cmd === 'number' ? body.cmd : null, body };
  } catch {
    return { text: '(not JSON)' };
  }
}
async function attach(context, page) {
  context.on('request', (request) => {
    const url = new URL(request.url());
    if (['http:', 'https:', 'ws:', 'wss:'].includes(url.protocol) && url.host !== cfg.host) rec.foreign.push({ atMs: rec.now(), url: `${url.origin}${url.pathname}` });
  });
  context.on('response', (response) => {
    const url = new URL(response.url());
    if (url.host !== cfg.host) return;
    if (response.status() >= 500) rec.httpErrors.push({ atMs: rec.now(), path: url.pathname, status: response.status() });
    if (url.pathname.startsWith('/api/')) rec.rest.push({ atMs: rec.now(), path: url.pathname, http: response.status() });
  });
  context.on('weberror', (e) => rec.pageErrors.push({ atMs: rec.now(), text: String(e.error().stack ?? e.error().message).split('\n').slice(0, 3).join(' | ').slice(0, 400) }));
  await context.exposeBinding('__md5Toast', (_, message) => rec.toasts.push({ atMs: rec.now(), at: Date.now(), message }));
  await context.exposeBinding('__md5Thrown', (_, text) => rec.thrown.push({ atMs: rec.now(), text }));
  await context.exposeBinding('__md5Csp', (_, v) => rec.csp.push({ atMs: rec.now(), ...v }));
  await context.addInitScript(installHelpers);
  page.on('websocket', (ws) => {
    const socket = new URL(ws.url()).pathname;
    const host = new URL(ws.url()).host;
    ws.on('framesent', (f) => rec.frames.push({ at: Date.now(), socket, host, direction: 'sent', ...parseFrame(f.payload) }));
    ws.on('framereceived', (f) => rec.frames.push({ at: Date.now(), socket, host, direction: 'received', ...parseFrame(f.payload) }));
  });
  page.on('dialog', (d) => d.dismiss().catch(() => {}));
}
const md5Frames = (direction, cmd, from = 0) => rec.frames.slice(from).filter((f) => f.socket === '/ws/mini' && f.direction === direction && f.cmd === cmd);
const refusals = (from = 0) => rec.frames.slice(from).filter((f) => f.socket === '/ws/mini' && f.direction === 'received' && f.cmd === 1 && f.body?.c === 2001);
const toastAfter = (from, text, timeoutMs = 8_000) => until(() => rec.toasts.slice(from).find((t) => t.message.includes(text)), timeoutMs);
const ev = (page, fn, arg) => page.evaluate(fn, arg);

// ------------------------------------------------------------------------------------------------ the steps
async function logIn(page) {
  await page.goto(cfg.base);
  // The login popup: the client's own after boot, or the loading scene's login button pressed once the client holds the captcha check's
  // answer (pressLogin), again every 5 s while none shows. Each press is logged with the client's auth at that moment.
  let lastPress = 0;
  const presses = [];
  const popup = await until(async () => {
    const s = await ev(page, () => (window.__md5 ? { ...window.__md5.state(), token: window.__md5.captchaToken() } : null)).catch(() => null);
    if (s?.loginSeen && s.token) return s;
    if (s && Date.now() - lastPress > 5_000) {
      const tried = await ev(page, () => window.__md5.pressLogin()).catch(() => null);
      if (tried?.pressed) {
        presses.push({ auth: tried.auth });
        lastPress = Date.now();
      }
    }
    return null;
  }, 150_000, 250);
  rec.step('boot: the login popup with a captcha', Boolean(popup), { presses });
  await page.waitForTimeout(1_200); // PopupDangNhap.checkTimeLogin drops a press within 1 s of the one before
  const token = await ev(page, () => window.__md5.captchaToken());
  const pressed = await ev(page, ([u, p, c]) => window.__md5.logIn(u, p, c), [cfg.username, cfg.password, answerOf(token)]);
  const before = gold();
  const lobby = await until(async () => {
    const s = await ev(page, () => window.__md5.state()).catch(() => null);
    return s?.loggedIn && s.labels.some((l) => l.replace(/[^0-9]/g, '') === String(before)) ? s : null;
  }, 60_000);
  rec.step('logged in: the lobby, its label the ledger\'s balance', pressed === 'pressed' && Boolean(lobby), { labels: lobby?.labels ?? null, ledger: before });
  // The client's phishing warning (PopupWarningPhishing) opens over the lobby: closed by its own button when it shows.
  const closed = await until(() => ev(page, () => window.__md5.pressAt('MiniGameNode/PopupNode/PopupWarningPhishing/popup/full/btnClose')).then((r) => r === 'pressed'), 10_000, 500);
  console.log(`NOTE the phishing warning ${closed ? 'closed' : 'did not show'}`);
  await page.waitForTimeout(1_000);
}

async function openMd5(page, label) {
  const from = rec.frames.length;
  const menu = await ev(page, () => window.__md5.pressAt('MiniGameNode/IconButton'));
  await page.waitForTimeout(1_200);
  const button = await ev(page, () => window.__md5.pressAt('MiniGameNode/MainNode/Background/BtnTaiXiuMD5'));
  const shown = await until(() => ev(page, () => { const m = window.__md5.md5(); return m && m.seen ? m : null; }), 20_000);
  const asked = rec.frames.slice(from).find((f) => f.socket === '/ws/mini' && f.direction === 'sent' && f.cmd === 2000 && f.plugin === 'taixiuKCBPlugin' && f.type === '6');
  const answered = await until(() => md5Frames('received', 2000, from)[0], 10_000);
  await page.waitForTimeout(1_500);
  const state = await ev(page, () => window.__md5.md5());
  await page.screenshot({ path: path.join(cfg.artifacts, `md5-${cfg.portal}-${label}.png`) });
  rec.step(`${label}: the menu, then MD5: 2000 sent to taixiuKCBPlugin and answered; the window shown, its jackpot frame off`, menu === 'pressed' && button === 'pressed'
    && Boolean(shown) && Boolean(asked) && Boolean(answered) && state?.jackpot?.active === false && state.jackpot.inHierarchy === false,
  { menu, button, window: state });
  return state;
}

// A round taking bets with at least `seconds` left, as the window counts.
const bettingRound = (page, seconds) => until(() => ev(page, (s) => { const m = window.__md5.md5(); return m && m.playing && m.left >= s ? m : null; }, seconds), 90_000, 250);

// Tài or Xỉu (TaiXiuMD5.prefab: Main/borderTabble/nodeSkeleton/btnCuocTai, btnCuocXiu — onClickDatCuocTai, onClickDatCuocXiu).
async function selectStake(page, side = 'Tai') {
  await ev(page, () => window.__md5.pressInWindow('Main/borderTabble/menuMoney/btnFunctions/btnHuy'));
  const pressed = await ev(page, (button) => window.__md5.pressInWindow(`Main/borderTabble/nodeSkeleton/btnCuoc${button}`), side);
  const chip = await ev(page, () => window.__md5.pressInWindow('Main/borderTabble/menuMoney/btnPrices/btn10k'));
  const state = await ev(page, () => window.__md5.md5());
  return { side: pressed, chip, inputing: state.inputing };
}
const pressBet = (page) => ev(page, () => window.__md5.pressInWindow('Main/borderTabble/menuMoney/btnFunctions/btnDatCuoc'));

async function main() {
  const switched = worker(['game-switch', String(GAME), 'open', '--by', 'e2e-txmd5', '--note', 'genb-txmd5-flow']);
  rec.step('the switch opened', switched.length > 0);
  const browser = await chromium.launch({
    headless: env.E2E_HEADED !== '1',
    executablePath: env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    args: cfg.siteAddress.hostname === new URL(cfg.base).hostname ? [] : [`--host-resolver-rules=MAP ${new URL(cfg.base).hostname} ${cfg.siteAddress.hostname}`],
  });
  const context = await browser.newContext({ ...devices['Pixel 7 landscape'], ignoreHTTPSErrors: true });
  const page = await context.newPage();
  rec.page = page;
  await attach(context, page);
  try {
    // 1, 2.
    await logIn(page);

    // 1b. MD5's lobby icon.
    const received = (cmd) => (f) => f.socket === '/ws/mini' && f.direction === 'received' && f.cmd === cmd;
    const md5Row = (f) => f?.body?.Js?.find((r) => r.gid === 101) ?? null;
    const lobbyRows = await until(() => rec.frames.find((f) => received(10000)(f) && md5Row(f)), 15_000);
    const iconTold = await until(() => rec.frames.find(received(2011)), 15_000);
    const ticks = await until(async () => {
      const a = await ev(page, () => window.__md5.bubble());
      await page.waitForTimeout(2_200);
      const b = await ev(page, () => window.__md5.bubble());
      return a.timeShown && b.timeShown && /^\d\d$/.test(a.time) && /^\d\d$/.test(b.time) && Number(b.time) < Number(a.time) ? [a.time, b.time] : null;
    }, 60_000);
    const tile = await until(async () => {
      const s = await ev(page, () => window.__md5.bubble());
      return s.tile.every((t) => typeof t === 'string') && s.tile[0].replace(/[^0-9]/g, '') === String(s.tai) && s.tile[1].replace(/[^0-9]/g, '') === String(s.xiu) ? s : null;
    }, 10_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `md5-${cfg.portal}-lobby.png`) });
    const shown = iconTold?.body ?? {};
    rec.step('the lobby: MD5\'s row (gid 101, J 0) and a 2011 — no md5, no rs, dice only at gS 3 —; the bubble counts down; the tile vgmn_101 shows the money it keeps',
      md5Row(lobbyRows)?.J === 0 && Boolean(iconTold) && shown.md5 === undefined && shown.rs === undefined && (shown.gS === 3 || shown.d1 === undefined)
      && Boolean(ticks) && Boolean(tile),
    { row: md5Row(lobbyRows), icon: shown, ticks, tile: tile ?? await ev(page, () => window.__md5.bubble()) });

    await openMd5(page, 'landscape');

    // 3. A bet through the window, a round with time enough for the refusal and the lock after it.
    const before = gold();
    const round = await bettingRound(page, 15);
    rec.step('a round taking bets, 15 s or more left', Boolean(round));
    const announced = rec.frames.filter((f) => f.socket === '/ws/mini' && f.direction === 'received' && (f.cmd === 2005 || f.cmd === 2000)
      && f.body.sid === round.sid && typeof f.body.md5 === 'string').map((f) => f.body.md5).at(-1);
    const labelled = await until(() => ev(page, () => { const m = window.__md5.md5(); return m.md5Label === m.md5 ? m.md5Label : null; }), 3_000);
    const again = await selectStake(page);
    const betFrom = rec.frames.length;
    let from = betFrom;
    let toasts = rec.toasts.length;
    const placed = await pressBet(page);
    const taken = await until(() => md5Frames('received', 2002, from)[0] ?? refusals(from)[0], 8_000);
    const thanked = await toastAfter(toasts, 'Đặt cược thành công!');
    const afterBet = gold();
    const label = await until(async () => {
      const s = await ev(page, () => window.__md5.state());
      return s.labels.some((l) => l.replace(/[^0-9]/g, '') === String(afterBet)) ? s.labels : null;
    }, 15_000);
    rec.step('a bet of 10,000 on Tài through the window, its md5 the round\'s: 2002, "Đặt cược thành công!", the ledger down by it, the label with it',
      again.side === 'pressed' && again.chip === 'pressed' && again.inputing === STAKE && placed === 'pressed' && taken?.cmd === 2002
      && JSON.stringify(taken.body.bs.filter((b) => b.b > 0)) === JSON.stringify([{ eid: 1, b: STAKE }])
      && Boolean(thanked) && afterBet === before - STAKE && Boolean(label) && /^[0-9a-f]{32}$/.test(announced ?? '') && round.md5 === announced
      && labelled === announced,
    { sid: round.sid, md5Held: round.md5, md5Label: labelled, md5Announced: announced ?? null, frame: taken?.body ?? null, gold: afterBet, labels: label });

    // 4. The other side in the same round: refused.
    const other = await selectStake(page, 'Xiu');
    from = rec.frames.length;
    toasts = rec.toasts.length;
    const first = await pressBet(page);
    const sent = await until(() => md5Frames('sent', 2002, from)[0], 3_000);
    const refused = await until(() => refusals(from)[0], 5_000);
    const told = await toastAfter(toasts, OTHER_SIDE);
    rec.step('Xỉu, 10K, "Đặt cược" in the same round: 2002 sent, refused by c:2001, the window shows the words of §3.9; the ledger unchanged',
      other.side === 'pressed' && other.chip === 'pressed' && other.inputing === STAKE && first === 'pressed' && sent?.body?.b === STAKE && sent.body.eid === 2
      && refused?.body?.mgs === OTHER_SIDE && Boolean(told) && gold() === afterBet && !md5Frames('received', 2002, from).length,
    { other, sent: sent?.body ?? null, refused: refused?.body ?? null, toast: told?.message ?? null });

    // 5. The lock: nothing sent for a press 1 s after; the bet again past 3 s.
    await sleep(Math.max(0, sent.at + 1_000 - Date.now()));
    from = rec.frames.length;
    const early = await pressBet(page);
    await page.waitForTimeout(800);
    const sentEarly = md5Frames('sent', 2002, from);
    await sleep(Math.max(0, sent.at + 3_300 - Date.now()));
    from = rec.frames.length;
    const late = await pressBet(page);
    const sentLate = await until(() => md5Frames('sent', 2002, from)[0], 3_000);
    rec.step('the bet button\'s lock: a press 1 s after sends nothing; a press past 3 s sends the bet again', early === 'pressed' && sentEarly.length === 0
      && late === 'pressed' && Boolean(sentLate) && sentLate.at - sent.at >= 3_000, { earlyPressed: early, sentEarly: sentEarly.length, gapMs: sentLate ? sentLate.at - sent.at : null });
    const refusedAgain = await until(() => refusals(from)[0], 5_000);
    rec.step('sent again, refused again: the ledger unchanged', refusedAgain?.body?.mgs === OTHER_SIDE && gold() === afterBet, { refused: refusedAgain?.body ?? null });

    // 7. The result, then the settlement.
    const result = await until(() => rec.frames.slice(betFrom).find((f) => f.socket === '/ws/mini' && f.direction === 'received'
      && (f.cmd === 2006 || (f.cmd === 2000 && f.body.gS === 3 && f.body.sid === round.sid))), 60_000);
    const r = result?.body ?? {};
    const dice = [r.d1, r.d2, r.d3];
    const wm = dice.reduce((a, b) => a + b, 0) >= 11 ? Math.floor((STAKE * 19_800) / 10_000) : 0;
    await until(() => query(`SELECT status FROM game.round WHERE game_id = ${GAME} AND sid = ${round.sid}`) === '3', 40_000);
    const final = gold();
    const settledLabel = await until(async () => {
      const s = await ev(page, () => window.__md5.state());
      return s.labels.some((l) => l.replace(/[^0-9]/g, '') === String(final)) ? s.labels : null;
    }, 20_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `md5-${cfg.portal}-result.png`) });
    rec.step('the result (2006 or a snapshot gS 3): MD5(rs) = the md5 shown; settled, the ledger = before − 10,000 + wm, the label with it', Boolean(result)
      && typeof r.rs === 'string' && r.rs.startsWith(`#${round.sid}{${dice.join('-')}}`) && md5Of(r.rs) === announced && r.wm === wm
      && final === before - STAKE + wm && Boolean(settledLabel), { by: r.cmd, dice, wm: r.wm, expected: wm, final, labels: settledLabel });

    // 7b. The road of the Hitclub tile: the round's total last.
    if (cfg.portal === 'hitclub') {
      const total = dice.reduce((a, b) => a + b, 0);
      const pushed = await until(() => rec.frames.slice(betFrom).find((f) => received(10000)(f) && md5Row(f)?.lRs?.at(-1) === total), 15_000);
      const road = await until(async () => {
        const r = await ev(page, () => window.__md5.road());
        return r && ((r.marks && r.marks.at(-1) === (total > 10 ? 1 : 0)) || (r.cached && r.cached.at(-1) === total)) ? r : null;
      }, 10_000);
      rec.step('the soi cầu of 101: a 10000 whose row ends with the round\'s total, the client\'s LobbySoiCauManager holding it last', Boolean(pushed) && Boolean(road),
        { total, row: md5Row(pushed), road: road ?? await ev(page, () => window.__md5.road()) });
    } else {
      console.log(`NOTE ${cfg.portal}: no soi cầu in its lobby — 7b is Hitclub's`);
    }

    // 8. Portrait: the phone held upright, then what the sportsbook does (SbOrientationHelper.setCCViewport, then the mini games' event).
    await page.setViewportSize(devices['Pixel 7'].viewport);
    await ev(page, () => {
      cc.view.setOrientation(cc.macro.ORIENTATION_PORTRAIT);
      cc.director.emit('CHANGE_ORIENTATION_MINI_GAME_NODE', 0);
    });
    await page.waitForTimeout(1_500);
    const portrait = await openMd5(page, 'portrait');
    rec.step('portrait: the portrait window (its orientation 0), its jackpot frame off', portrait?.orientation === 0, { window: portrait });
  } finally {
    await browser.close();
  }
}

let ok = true;
try {
  await main();
} catch (error) {
  ok = false;
  await rec.page?.screenshot({ path: path.join(cfg.artifacts, `md5-${cfg.portal}-failed.png`) }).catch(() => {});
  if (!(error instanceof StepFailed)) console.log(`FAIL the flow stopped: ${String(error?.stack ?? error).slice(0, 800)}`);
}
const sockets = [...new Set(rec.frames.map((f) => f.host).filter(Boolean))];
const checks = [
  ['no CSP violation', rec.csp.length === 0, rec.csp.slice(0, 5)],
  ['no uncaught error', rec.pageErrors.length === 0 && rec.thrown.length === 0, [...rec.pageErrors, ...rec.thrown].slice(0, 5)],
  ['no request to another origin', rec.foreign.length === 0, rec.foreign.slice(0, 5)],
  ['no HTTP 5xx', rec.httpErrors.length === 0, rec.httpErrors.slice(0, 5)],
  ['every REST answer HTTP 200', rec.rest.every((r) => r.http === 200), rec.rest.filter((r) => r.http !== 200).slice(0, 5)],
  ['every socket on the site', sockets.every((h) => h === cfg.host), sockets],
];
for (const [name, passed, detail] of checks) {
  console.log(`${passed ? 'PASS' : 'FAIL'} ${name}${passed ? '' : ` — ${JSON.stringify(detail)}`}`);
  rec.steps.push({ name, ok: passed, detail: passed ? null : detail });
  ok = ok && passed;
}
const { page: _page, frames, ...kept } = rec;
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-txmd5-flow.json`), JSON.stringify({ portal: cfg.portal, ok, ...kept, md5Frames: frames.filter((f) => f.socket === '/ws/mini' && (f.cmd >= 2000 || f.cmd === 1)).map(({ body, ...f }) => ({ ...f, body })) }, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-txmd5-flow`);
process.exit(ok ? 0 : 1);
