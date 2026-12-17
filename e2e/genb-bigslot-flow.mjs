#!/usr/bin/env node
// Thần Tài (gid 204, game 2204) through a gen B portal's client (docs/cong/go88/THIET-KE-SLOT-LON.md step 5; HOP-DONG-SLOT-LON.md §3): the
// patched web build, on the site e2e/genb-local.mjs makes (phase bigslot-flow), in a phone's Chromium held landscape, driven through the
// client's own components (a button pressed by running its prefab clickEvents and emitting its click, as e2e/genb-flow.mjs presses one).
//   1. 2204's switch opened on this run's database (the worker's game-switch); logged in through the login popup (the captcha's answer read
//      from the test database); the lobby's balance = the ledger's
//   2. the lobby's tile vgs_204: the bundle thantai and its scene; 1300 sent to slotMachinePlugin with gid 204 (TTC:286), answered by 1300
//      and 1304, both gid 204; the jackpot label = the ledger's pool of 100, the stake the scene opens at (TTC:88-89)
//   3. a spin of five Aces as an operator orders it: 1302 sent {aid:1, b:100, gid:204, ls:0..24} (SRH:34-46), answered with mX = what the
//      spin paid in the books; the machine stops; the win label = mX, the balance label = the ledger
//   4. X2 on that win (X2C): the X2 button, a lì xì picked (1306 answered), then "Dừng" — or the client's own stop 2 s after a loss —:
//      1309 sent and answered (THIET-KE D5), the X2 screen closed, no escrow left, the balance label = the ledger
//   5. an operator's order of a pop: 1310 then 1302, in that order (D4); the pop screen shows the J of 1310 = the books' jackpot_won;
//      the ledger = before − 2,500 + paid
//   6. the settings' bet history (vgs_204): rows, as many as the books hold on its page; the pop's row's detail pressed, the detail shown;
//      the jackpot history (204): the pop's row, its detail pressed and shown
// E2E_BIGSLOT_STEPS=3 stops after step 3 (Hitclub's run, THIET-KE step 5). Every step demands no CSP violation, no uncaught error (the
// client's own throws, through cc._throw, among them), no request to another origin, no HTTP 5xx, every socket on the site.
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
  console.error('genb-bigslot-flow.mjs is run by e2e/genb-local.mjs');
  process.exit(2);
}
cfg.host = new URL(cfg.base).host;
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
// The build the site serves, as genb-local.mjs read it (build-info.json's commit, its table of sha256): LD1 is excused on it alone.
cfg.clientCommit = env.E2E_CLIENT_COMMIT ?? '';
cfg.clientTable = env.E2E_CLIENT_TABLE ?? '';
// LD1, the login's defect of these Go88 builds (Go88 VA-CLIENT, "Vá LD1"; not this game's): after each USER_INFO the client asks
// logDeviceURL + "?fg=…" with the key "", the page asks itself, and GameHTTPManager's onreadystatechange throws on JSON.parse of the
// release's index.html. The same table and the same narrow excuse as e2e/genb-flow.mjs's LOG_DEVICE_DEFECT (the portal lead reviewed
// each build there): excused only whole — one page error of that signature per HTML answer under "/?fg=", at most one per cmd 100 — and
// only on the build and table named. Kept in step with genb-flow.mjs; with the fix built, both go.
const LOG_DEVICE_DEFECT = new Map([
  ['go88 b29a73f31fbf124d78cd22af43915d9f635fc294', 'd4af0dba0b878947939b195ca92960286efe2c7cf164ba9ec2894fc4977bfc23'],
  ['go88 6c6370ff743a35dac7c4a40afffb798a3c06b984', 'cab7c1177d72e13667e86792be807c147ff132b0dfe90cd9de70a218c4bc289e'],
]);
const GAME = 2204;
const GID = 204;
const STAKE = 100;
const LINES = 25;
const STEPS = Number(env.E2E_BIGSLOT_STEPS ?? '6');
// Five Aces on the middle row (row 0 the bottom one): lid 0 pays 150 line stakes, a big win, and X2 is offered (SocketGatewayTests' ThanTaiAces).
const ACES = [7, 6, 8, 8, 8, 5, 5, 5, 5, 5, 7, 6, 8, 8, 8];
const NAME = /^[a-z0-9]{6,20}$/;
if (!NAME.test(cfg.username)) throw new Error('the player\'s name is not one the server makes');

function query(statement) {
  const run = spawnSync(cfg.psql, [cfg.pg, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}
const playerId = query(`SELECT id FROM identity.player WHERE username = '${cfg.username}'`);
const gold = () => Number(query(`SELECT balance FROM ledger.account WHERE owner_id = ${playerId} AND kind = 1`));
// The pool of a stake as a player is shown it — its SlotJackpot account (kind 28, owned by the pool), its seed at the least: what a pop
// pays (SlotPoolReader.cs:25).
const pool = (stake) => Number(query(`SELECT greatest(coalesce(a.balance, 0), p.seed) FROM game.slot_pool AS p LEFT JOIN ledger.account AS a ON a.kind = 28 AND a.owner_id = p.id WHERE p.game_id = ${GAME} AND p.stake = ${stake}`));
// What the player's X2 escrows hold (SlotGambleEscrow, kind 62, owned by the gamble).
const escrow = () => Number(query(`SELECT coalesce(sum(a.balance), 0) FROM game.slot_gamble AS g JOIN ledger.account AS a ON a.kind = 62 AND a.owner_id = g.id WHERE g.player_id = ${playerId}`));
const spinOf = (sid) => {
  const [paid, jackpot, totalBet] = query(`SELECT won + bonus_won + jackpot_won, jackpot_won, total_bet FROM game.slot_spin WHERE id = ${Number(sid)}`).split('|').map(Number);
  return { paid, jackpot, totalBet };
};
// An operator's order (game.slot_force, as the admin's page writes it): these symbols, or a pop.
const order = (symbols) => query(`INSERT INTO game.slot_force (game_id, player_id, symbols, created_by) VALUES (${GAME}, ${playerId}, ${symbols ? `ARRAY[${symbols.join(',')}]::smallint[]` : 'NULL'}, 'e2e-bigslot')`);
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
const digits = (text) => (text == null ? null : Number(String(text).replace(/[^0-9]/g, '') || 'NaN'));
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
    all(name) { const s = this.scene(); const c = this.cls(name); return s && c ? s.getComponentsInChildren(c) : []; },
    live(name) { return this.all(name).find((x) => x.isValid && x.enabledInHierarchy) || null; },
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
    // A button shown with this handler (and this customEventData, when given), under root when given.
    buttonWith(handler, data, root) {
      const r = root || this.scene();
      return (r && r.getComponentsInChildren(cc.Button).find((b) => this.seen(b.node) && b.enabledInHierarchy && b.interactable
        && b.clickEvents.some((e) => e.handler === handler && (data === undefined || e.customEventData === data)))) || null;
    },
    pressHandler(handler, data, root) { return this.press(this.buttonWith(handler, data, root)); },
    // A lobby tile (LobbyViewController builds each with clickEvents onClickIConGame and the game's id); one off screen is opened as the
    // lobby's own banners open a game (BannerController.ts:56: dataLobby.onClickIConGame(null, id)) — e2e/genb-flow.mjs's openGame.
    openGame(id) {
      const tile = this.buttonWith('onClickIConGame', id);
      if (tile) return this.press(tile) ? 'tile pressed' : 'the tile cannot be pressed';
      const gp = this.manager('GamePlayManager');
      if (gp && gp.dataLobby && typeof gp.dataLobby.onClickIConGame === 'function') {
        gp.dataLobby.onClickIConGame(null, id);
        return 'opened as a banner opens it (no tile on screen)';
      }
      const lobby = this.cls('LobbyViewController');
      const lvc = lobby && lobby.Instance;
      if (lvc && lvc.mapClickLobby && lvc.mapClickLobby.get(id) && typeof lvc.onClickIConGame === 'function') {
        lvc.onClickIConGame(null, id);
        return 'opened as a banner opens it (the lobby\'s own tile)';
      }
      return 'no tile';
    },
    state() {
      const gp = this.manager('GamePlayManager');
      const headers = this.all('HeaderUi').filter((x) => x.enabledInHierarchy && x.moneyUserLb && this.seen(x.moneyUserLb.node));
      const login = this.all('PopupDangNhap').find((x) => x.enabledInHierarchy && this.seen(x.node));
      return { loggedIn: Boolean(gp && gp.token), labels: headers.map((x) => x.moneyUserLb.string), loginSeen: Boolean(login) };
    },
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
    // ---- Thần Tài: its scene's controller (T750/ThanTaiController.ts), never ThanTaiController.getInstance() — that makes one when none is.
    tt() { return this.live('ThanTaiController'); },
    thanTai() {
      const t = this.tt();
      if (!t) return null;
      const x2 = t.miniGameX2Controller;
      return {
        inGame: Boolean(t.isInGameThanTai), rolling: Boolean(t.rollerCtrl && t.rollerCtrl.rolling), bet: t.currentBet, line: t.currentLine,
        rows: t.jackpotInfor ? t.jackpotInfor.length : 0, jackpot: t.jackpotLabel ? t.jackpotLabel.string : null,
        win: t.winLabel ? t.winLabel.string : null, money: t.lblUserMoney ? t.lblUserMoney.string : null,
        spinnable: Boolean(t.spinNode && t.spinNode.getComponent(cc.Button).interactable) && !t.hasBigWin && !t.hasJackPot && !t.hasMiniGame,
        bigWin: Boolean(t.bigWinAminNode && t.bigWinAminNode.active), hasBigWin: Boolean(t.hasBigWin),
        popShown: Boolean(t.jackPot && t.jackPot.active), popWon: t.lblJackPotWin ? t.lblJackPotWin.string : null, jackpotWonMoney: t.jackpotWonMoney,
        x2Button: Boolean(t.x2Button && t.x2Button.interactable), x2Playing: Boolean(t.isMiniGameX2),
        x2Shown: Boolean(x2 && x2.popup && x2.popup.active), x2Stop: Boolean(x2 && x2.btnDung && x2.btnDung.activeInHierarchy),
        x2Next: Boolean(x2 && x2.btnTiepTuc && x2.btnTiepTuc.activeInHierarchy), x2Picks: x2 ? x2._countGame : null,
        x2Crd: x2 && x2.data ? x2.data.crd : null, x2Iid: x2 && x2.data ? x2.data.iid : null,
      };
    },
    spin() { const t = this.tt(); return t ? this.press(t.spinNode.getComponent(cc.Button)) : false; },
    x2Open() { const t = this.tt(); return t ? this.press(t.x2Button) : false; },
    x2Pick() { const t = this.tt(); const x2 = t && t.miniGameX2Controller; return x2 ? this.press(x2.btnItems[0]) : false; },
    x2StopPress() { const t = this.tt(); const x2 = t && t.miniGameX2Controller; return x2 ? this.pressHandler('btnDungClick', undefined, x2.node) : false; },
    // ---- the histories: the settings popup (PopUpSettingThanTai) and its two buttons; the cells (TableCellLSC_Slot, TableCellLSH).
    settings() { return this.pressHandler('onClickSetting'); },
    betHistoryOpen() { return this.pressHandler('onClickLSC'); },
    popHistoryOpen() { return this.pressHandler('onClickRank') || this.pressHandler('onBtnLSH'); },
    cells(name) {
      return this.all(name).filter((c) => c.isValid && this.seen(c.node)).map((c) => ({
        id: name === 'TableCellLSH' ? c.sessionID : (c.lbPhienId ? c.lbPhienId.string : null), detail: c.lbChiTiet ? c.lbChiTiet.string : null,
        lines: c.lines ? [...c.lines] : null, jpWL: c.jpWL ? [...c.jpWL] : null, wls: c.wls ? [...c.wls] : null,
        detailButton: Boolean(c.btnChiTiet && c.btnChiTiet.activeInHierarchy),
      }));
    },
    // The detail of the row whose session is id: its own button (handler clickButtonDetail).
    pressDetail(name, id) {
      const cell = this.all(name).find((c) => c.isValid && this.seen(c.node) && String(name === 'TableCellLSH' ? c.sessionID : c.lbPhienId.string) === String(id));
      if (!cell) return 'no row';
      return this.pressHandler('clickButtonDetail', undefined, cell.node) ? 'pressed' : 'no detail button';
    },
    detailShown(view) {
      const c = this.cls(view);
      const v = c && c.Instance;
      return v && v.isValid ? { shown: Boolean(v.nodeRollerDetail && v.nodeRollerDetail.active), lines: v.lines ? [...v.lines] : null, text: v.lblChiTiet ? v.lblChiTiet.string : null } : null;
    },
    closeView(view) {
      const c = this.cls(view);
      const v = c && c.Instance;
      if (!v || !v.isValid) return 'none';
      if (typeof v.onClickClose === 'function') { v.onClickClose(); return 'closed'; }
      v.node.destroy();
      return 'destroyed';
    },
  };
  window.__slot = h;
  const hook = () => {
    // The client's own toasts (T622/PopupMessageUtil.ts), and what it throws through cc._throw (an error in a scheduled callback).
    const util = h.cls('PopupMessageUtil');
    if (!util || typeof util.prototype.showMessage !== 'function') {
      setTimeout(hook, 50);
      return;
    }
    const shown = util.prototype.showMessage;
    util.prototype.showMessage = function slotMessage(message) {
      try { if (typeof window.__slotToast === 'function') window.__slotToast(String(message).slice(0, 200)); } catch (e) { /* closing */ }
      return shown.apply(this, arguments);
    };
    if (typeof cc._throw === 'function') {
      const thrown = cc._throw;
      cc._throw = function slotThrown(error) {
        try { if (typeof window.__slotThrown === 'function') window.__slotThrown(String((error && error.stack) || error).split('\n').slice(0, 3).join(' | ')); } catch (e) { /* closing */ }
        return thrown.apply(this, arguments);
      };
    }
  };
  hook();
  window.addEventListener('securitypolicyviolation', (e) => {
    if (typeof window.__slotCsp === 'function') window.__slotCsp({ directive: e.effectiveDirective, blockedURI: e.blockedURI });
  }, true);
}

// ------------------------------------------------------------------------------------------------ the recorder
class StepFailed extends Error {}
const rec = {
  startedAt: Date.now(), steps: [], frames: [], toasts: [], csp: [], pageErrors: [], thrown: [], foreign: [], httpErrors: [], rest: [], htmlAnswers: [],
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
    // HTML answered to a request that is not the page's own navigation (LD1's: an XHR read as JSON gets index.html).
    if (/text\/html/.test(response.headers()['content-type'] ?? '') && response.request().resourceType() !== 'document') {
      rec.htmlAnswers.push({ atMs: rec.now(), path: url.pathname, query: url.search.slice(0, 80), type: response.request().resourceType(), status: response.status() });
    }
    if (response.status() >= 500) rec.httpErrors.push({ atMs: rec.now(), path: url.pathname, status: response.status() });
    if (url.pathname.startsWith('/api/')) rec.rest.push({ atMs: rec.now(), path: url.pathname, query: url.search, http: response.status() });
  });
  // where: the stack's own frames, past a message that may run over lines (a JSON.parse of HTML) — an error is known by where it was thrown.
  context.on('weberror', (e) => {
    const stack = String(e.error().stack ?? `${e.error().name}: ${e.error().message}`);
    rec.pageErrors.push({ atMs: rec.now(), text: stack.split('\n').slice(0, 3).join(' | ').slice(0, 400), where: stack.split('\n').filter((l) => /^\s+at /.test(l)).slice(0, 4).join(' | ').slice(0, 600) });
  });
  await context.exposeBinding('__slotToast', (_, message) => rec.toasts.push({ atMs: rec.now(), at: Date.now(), message }));
  await context.exposeBinding('__slotThrown', (_, text) => rec.thrown.push({ atMs: rec.now(), text }));
  await context.exposeBinding('__slotCsp', (_, v) => rec.csp.push({ atMs: rec.now(), ...v }));
  await context.addInitScript(installHelpers);
  page.on('websocket', (ws) => {
    const socket = new URL(ws.url()).pathname;
    const host = new URL(ws.url()).host;
    ws.on('framesent', (f) => rec.frames.push({ at: Date.now(), socket, host, direction: 'sent', ...parseFrame(f.payload) }));
    ws.on('framereceived', (f) => rec.frames.push({ at: Date.now(), socket, host, direction: 'received', ...parseFrame(f.payload) }));
  });
  page.on('dialog', (d) => d.dismiss().catch(() => {}));
}
// The slot's frames on the mini socket: what the client sent to slotMachinePlugin, and what it was told for gid 204.
const slotFrames = (direction, cmd, from = 0) => rec.frames.slice(from).filter((f) => f.socket === '/ws/mini' && f.direction === direction && f.cmd === cmd
  && (direction === 'sent' ? f.plugin === 'slotMachinePlugin' && f.body?.gid === GID : f.body?.gid === GID));
const ev = (page, fn, arg) => page.evaluate(fn, arg);
const slot = (page) => ev(page, () => window.__slot.thanTai());

// ------------------------------------------------------------------------------------------------ the steps
async function logIn(page) {
  await page.goto(cfg.base);
  // The login popup: the client's own after boot, or the loading scene's login button pressed once the client holds the captcha check's
  // answer (pressLogin), again every 5 s while none shows. Each press is logged with the client's auth at that moment.
  let lastPress = 0;
  const presses = [];
  const popup = await until(async () => {
    const s = await ev(page, () => (window.__slot ? { ...window.__slot.state(), token: window.__slot.captchaToken() } : null)).catch(() => null);
    if (s?.loginSeen && s.token) return s;
    if (s && Date.now() - lastPress > 5_000) {
      const tried = await ev(page, () => window.__slot.pressLogin()).catch(() => null);
      if (tried?.pressed) {
        presses.push({ auth: tried.auth });
        lastPress = Date.now();
      }
    }
    return null;
  }, 150_000, 250);
  rec.step('boot: the login popup with a captcha', Boolean(popup), { presses });
  await page.waitForTimeout(1_200); // PopupDangNhap.checkTimeLogin drops a press within 1 s of the one before
  const token = await ev(page, () => window.__slot.captchaToken());
  const pressed = await ev(page, ([u, p, c]) => window.__slot.logIn(u, p, c), [cfg.username, cfg.password, answerOf(token)]);
  const before = gold();
  const lobby = await until(async () => {
    const s = await ev(page, () => window.__slot.state()).catch(() => null);
    return s?.loggedIn && s.labels.some((l) => digits(l) === before) ? s : null;
  }, 60_000);
  rec.step('logged in: the lobby, its label the ledger\'s balance', pressed === 'pressed' && Boolean(lobby), { labels: lobby?.labels ?? null, ledger: before });
  const closed = await until(() => ev(page, () => window.__slot.pressAt('MiniGameNode/PopupNode/PopupWarningPhishing/popup/full/btnClose')).then((r) => r === 'pressed'), 10_000, 500);
  console.log(`NOTE the phishing warning ${closed ? 'closed' : 'did not show'}`);
  await page.waitForTimeout(1_000);
}

async function openThanTai(page) {
  const from = rec.frames.length;
  const tile = await until(() => ev(page, () => { const o = window.__slot.openGame('vgs_204'); return o === 'no tile' ? null : o; }), 30_000, 1_000);
  const shown = await until(async () => { const s = await slot(page).catch(() => null); return s?.inGame && s.rows === 3 ? s : null; }, 180_000, 500);
  const asked = slotFrames('sent', 1300, from)[0];
  const answered = slotFrames('received', 1300, from)[0];
  const pools = slotFrames('received', 1304, from)[0];
  const expected = pool(STAKE);
  // The label runs up to the pool (runAnimationMoneyWithColom, 0.7 s): read once it holds it.
  const label = await until(async () => { const s = await slot(page); return digits(s.jackpot) === expected ? s : null; }, 10_000);
  await page.screenshot({ path: path.join(cfg.artifacts, `bigslot-${cfg.portal}-open.png`) });
  rec.step('the tile vgs_204: the scene; 1300 sent to slotMachinePlugin with gid 204, answered by 1300 and 1304 (gid 204, three stakes); the jackpot label = the pool of 100',
    Boolean(tile) && Boolean(shown) && Boolean(asked) && Boolean(answered) && pools?.body?.Js?.length === 3 && Boolean(label),
    { tile, sent: asked?.body ?? null, answered: answered?.body ?? null, pools: pools?.body ?? null, label: (label ?? await slot(page))?.jackpot, pool: expected, bet: shown?.bet, line: shown?.line });
}

// A spin through the spin button, its 1302 answered and the machine stopped; what the books hold of it.
async function spinThrough(page, label) {
  const ready = await until(async () => { const s = await slot(page); return s.spinnable && !s.rolling ? s : null; }, 30_000);
  const from = rec.frames.length;
  const before = gold();
  const pressed = await ev(page, () => window.__slot.spin());
  const sent = await until(() => slotFrames('sent', 1302, from)[0], 10_000);
  const told = await until(() => slotFrames('received', 1302, from)[0], 15_000);
  const stopped = await until(async () => { const s = await slot(page); return !s.rolling ? s : null; }, 20_000);
  const books = told?.body?.sid ? spinOf(told.body.sid) : null;
  return { ready: Boolean(ready), pressed, from, before, sent: sent?.body ?? null, told: told?.body ?? null, stopped, books, label };
}

async function main() {
  const switched = worker(['game-switch', String(GAME), 'open', '--by', 'e2e-bigslot', '--note', 'genb-bigslot-flow']);
  rec.step('2204\'s switch opened on this run\'s database', switched.length > 0);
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
    await openThanTai(page);

    // 3. Five Aces, ordered.
    order(ACES);
    const aces = await spinThrough(page, 'aces');
    const winLabel = await until(async () => { const s = await slot(page); return digits(s.win) === aces.told?.mX ? s : null; }, 10_000);
    const moneyLabel = await until(async () => { const s = await slot(page); return digits(s.money) === gold() ? s : null; }, 15_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `bigslot-${cfg.portal}-aces.png`) });
    const wanted = Array.from({ length: LINES }, (_, i) => i);
    rec.step('a spin of five Aces: 1302 sent {aid:1, b:100, gid:204, ls:0..24}, answered with mX = the books\' paid; the machine stopped, the win label = mX, the balance label = the ledger',
      aces.ready && aces.pressed && aces.sent?.aid === 1 && aces.sent?.b === STAKE && JSON.stringify(aces.sent?.ls) === JSON.stringify(wanted)
      && aces.told && !('mgs' in aces.told) && aces.books?.paid > 0 && aces.told.mX === aces.books.paid && aces.books.totalBet === STAKE * LINES
      && Boolean(aces.stopped) && Boolean(winLabel) && Boolean(moneyLabel) && gold() === aces.before - STAKE * LINES + aces.books.paid,
      { sent: aces.sent, told: aces.told ? { mX: aces.told.mX, sid: aces.told.sid, bw: aces.told.bw, lsp: aces.told.lsp ?? null } : null, books: aces.books,
        labels: { win: (winLabel ?? await slot(page)).win, money: (moneyLabel ?? await slot(page)).money }, ledger: gold() });
    if (STEPS <= 3) return;

    // 4. X2 on that win: the big win's show over, the X2 button, a pick, then the stop.
    const x2Ready = await until(async () => { const s = await slot(page); return s.x2Button && !s.bigWin && !s.hasBigWin ? s : null; }, 20_000);
    const x2From = rec.frames.length;
    const opened = await ev(page, () => window.__slot.x2Open());
    const x2Shown = await until(async () => { const s = await slot(page); return s.x2Shown ? s : null; }, 5_000);
    await page.waitForTimeout(600);
    const picked = await ev(page, () => window.__slot.x2Pick());
    const pick = await until(() => slotFrames('received', 1306, x2From)[0], 10_000);
    const won = pick?.body?.iid === 0;
    await page.waitForTimeout(800);
    // A win: the player's "Dừng". A loss: the client stops by itself 2 s on (X2C:104-106).
    const stopPressed = won ? await ev(page, () => window.__slot.x2StopPress()) : 'the client\'s own stop';
    const stopSent = await until(() => slotFrames('sent', 1309, x2From)[0], 8_000);
    const stopTold = await until(() => slotFrames('received', 1309, x2From)[0], 10_000);
    const x2Closed = await until(async () => { const s = await slot(page); return !s.x2Shown && !s.x2Playing ? s : null; }, 10_000);
    const x2Money = await until(async () => { const s = await slot(page); return digits(s.money) === gold() ? s : null; }, 15_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `bigslot-${cfg.portal}-x2.png`) });
    rec.step('X2: the button, a pick answered (1306), then the stop: 1309 sent and answered {cmd:1309, gid:204}, the X2 screen closed, no escrow left, the balance label = the ledger',
      Boolean(x2Ready) && opened && Boolean(x2Shown) && picked && Boolean(pick) && Boolean(stopSent) && JSON.stringify(stopTold?.body) === JSON.stringify({ cmd: 1309, gid: GID })
      && Boolean(x2Closed) && escrow() === 0 && Boolean(x2Money),
      { pick: pick?.body ?? null, won, stopPressed, sent: stopSent?.body ?? null, told: stopTold?.body ?? null, escrow: escrow(), ledger: gold(), screen: x2Closed ?? await slot(page) });

    // 5. A pop, ordered.
    await until(async () => { const s = await slot(page); return s.spinnable && !s.popShown ? s : null; }, 20_000);
    order(null);
    const popped = await spinThrough(page, 'pop');
    const told1310 = slotFrames('received', 1310, popped.from)[0];
    const at1310 = rec.frames.indexOf(told1310);
    const at1302 = rec.frames.findIndex((f, i) => i >= popped.from && f.socket === '/ws/mini' && f.direction === 'received' && f.cmd === 1302 && f.body?.gid === GID);
    const popScreen = await until(async () => { const s = await slot(page); return s.popShown && digits(s.popWon) === popped.books?.jackpot ? s : null; }, 15_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `bigslot-${cfg.portal}-pop.png`) });
    rec.step('a pop: 1310 then 1302; the pop screen shows the J of 1310 = the books\' jackpot_won; the ledger = before − 2,500 + paid',
      popped.ready && popped.pressed && Boolean(told1310) && at1310 >= 0 && at1302 > at1310 && popped.told?.iJ === true && popped.books?.jackpot > 0
      && told1310.body.J === popped.books.jackpot && popped.told.mX === popped.books.paid && Boolean(popScreen) && gold() === popped.before - STAKE * LINES + popped.books.paid,
      { told1310: told1310?.body ?? null, order: { at1310, at1302 }, told: popped.told ? { iJ: popped.told.iJ, mX: popped.told.mX, sid: popped.told.sid } : null, books: popped.books,
        screen: popScreen ?? await slot(page), ledger: gold() });
    // The pop screen closes itself once its animation ends (TTC:203-207 → onJackPotClick).
    await until(async () => { const s = await slot(page); return !s.popShown ? s : null; }, 20_000);

    // 6. The histories.
    const betTotal = Number(query(`SELECT count(*) FROM game.slot_spin WHERE player_id = ${playerId} AND game_id = ${GAME}`));
    const settings = await ev(page, () => window.__slot.settings());
    await page.waitForTimeout(1_500);
    const lsc = await ev(page, () => window.__slot.betHistoryOpen());
    const betRows = await until(async () => { const c = await ev(page, () => window.__slot.cells('TableCellLSC_Slot')); return c.length === Math.min(betTotal, 6) ? c : null; }, 15_000);
    const popRow = betRows?.find((c) => String(c.id) === String(popped.told?.sid));
    const betDetail = popRow ? await ev(page, (id) => window.__slot.pressDetail('TableCellLSC_Slot', id), popRow.id) : 'no row';
    const betShown = await until(() => ev(page, () => { const d = window.__slot.detailShown('LSCView_ThanTai'); return d?.shown ? d : null; }), 5_000);
    await page.waitForTimeout(2_500); // the detail draws its lines a line at a time (LSCT:68-110)
    await page.screenshot({ path: path.join(cfg.artifacts, `bigslot-${cfg.portal}-lsc.png`) });
    const betRest = rec.rest.find((r) => r.path.startsWith('/api/history/bets') && r.query.includes('game_id=vgs_204'));
    rec.step('the bet history (vgs_204): its rows, the pop\'s row "Nổ Hũ" with its jpWL; its detail pressed and shown',
      settings && lsc && Boolean(betRows) && popRow?.detail === 'Nổ Hũ' && popRow.jpWL?.length === 1 && betDetail === 'pressed' && Boolean(betShown) && betRest?.http === 200,
      { settings, lsc, rows: betRows ?? await ev(page, () => window.__slot.cells('TableCellLSC_Slot')), total: betTotal, popRow, betDetail, shown: betShown, rest: betRest ?? null });
    await ev(page, () => window.__slot.closeView('LSCView_ThanTai'));
    await page.waitForTimeout(800);

    const popTotal = Number(query(`SELECT count(*) FROM game.slot_spin WHERE game_id = ${GAME} AND jackpot_won > 0`));
    const lsh = await ev(page, () => window.__slot.popHistoryOpen());
    const popRows = await until(async () => { const c = await ev(page, () => window.__slot.cells('TableCellLSH')); return c.length === Math.min(popTotal, 6) ? c : null; }, 15_000);
    const lshRow = popRows?.find((c) => String(c.id) === String(popped.told?.sid));
    const popDetail = lshRow ? await ev(page, (id) => window.__slot.pressDetail('TableCellLSH', id), lshRow.id) : 'no row';
    const popShown = await until(() => ev(page, () => { const d = window.__slot.detailShown('LSHView_ThanTai'); return d?.shown ? d : null; }), 5_000);
    await page.waitForTimeout(2_500);
    await page.screenshot({ path: path.join(cfg.artifacts, `bigslot-${cfg.portal}-lsh.png`) });
    const popRest = rec.rest.find((r) => r.path.startsWith('/api/history/jackpots') && r.query.includes('game_id=204'));
    rec.step('the jackpot history (204): the pop\'s row, its line; its detail pressed and shown',
      lsh && Boolean(popRows) && lshRow?.lines?.length === 1 && popDetail === 'pressed' && popShown?.lines?.length === 1 && popRest?.http === 200,
      { lsh, rows: popRows ?? await ev(page, () => window.__slot.cells('TableCellLSH')), total: popTotal, lshRow, popDetail, shown: popShown, rest: popRest ?? null });
  } finally {
    await browser.close();
  }
}

let ok = true;
try {
  await main();
} catch (error) {
  ok = false;
  await rec.page?.screenshot({ path: path.join(cfg.artifacts, `bigslot-${cfg.portal}-failed.png`) }).catch(() => {});
  if (!(error instanceof StepFailed)) console.log(`FAIL the flow stopped: ${String(error?.stack ?? error).slice(0, 800)}`);
}
const sockets = [...new Set(rec.frames.map((f) => f.host).filter(Boolean))];
// LD1 taken out of the page errors (LOG_DEVICE_DEFECT), when it comes whole, on the build and table reviewed alone.
function pageErrorsSeen() {
  const table = LOG_DEVICE_DEFECT.get(`${cfg.portal} ${cfg.clientCommit}`);
  if (table === undefined) return { pageErrors: rec.pageErrors, logDeviceTable: null };
  const reviewed = { expected: table, served: cfg.clientTable || null, same: cfg.clientTable === table };
  if (!reviewed.same) {
    console.log(`NOTE LD1 not excused: build ${cfg.clientCommit.slice(0, 9)} serves table ${cfg.clientTable || 'none'}, not ${table}, the one reviewed`);
    return { pageErrors: rec.pageErrors, logDeviceTable: reviewed };
  }
  const isL1 = (v) => v.text.startsWith("SyntaxError: Unexpected token '<'") && /^\s*at JSON\.parse \(<anonymous>\) \| +at \S*onreadystatechange \(/.test(v.where ?? '');
  const asked = rec.htmlAnswers.filter((h) => h.path === '/' && h.query.startsWith('?fg=') && h.type === 'xhr').length;
  const errors = rec.pageErrors.filter(isL1).length;
  const lobbies = rec.frames.filter((f) => f.socket === '/ws/card' && f.direction === 'received' && f.cmd === 100).length;
  const whole = errors === asked && errors <= lobbies;
  console.log(`NOTE LD1 of build ${cfg.clientCommit.slice(0, 9)} (logDeviceURL "" asks the page itself): ${errors} errors, ${asked} answers of HTML, ${lobbies} cmd 100 — ${whole ? 'excused' : 'NOT whole, kept'}`);
  rec.excusedL1 = { table, errors, asked, lobbies, whole };
  return { pageErrors: whole ? rec.pageErrors.filter((v) => !isL1(v)) : rec.pageErrors, logDeviceTable: reviewed };
}
const seen = pageErrorsSeen();
const checks = [
  ['no CSP violation', rec.csp.length === 0, rec.csp.slice(0, 5)],
  ['no uncaught error', seen.pageErrors.length === 0 && rec.thrown.length === 0, [...seen.pageErrors, ...rec.thrown].slice(0, 5)],
  ['no request to another origin', rec.foreign.length === 0, rec.foreign.slice(0, 5)],
  ['no HTTP 5xx', rec.httpErrors.length === 0, rec.httpErrors.slice(0, 5)],
  ['every REST answer HTTP 200', rec.rest.every((r) => r.http === 200), rec.rest.filter((r) => r.http !== 200).slice(0, 5)],
  ['every socket on the site', sockets.every((h) => h === cfg.host), sockets],
];
// The build of the LD1 excuse serves the table reviewed: one file changed and it is another build.
if (seen.logDeviceTable) checks.push(['the build of the LD1 excuse serves the table reviewed', seen.logDeviceTable.same, seen.logDeviceTable]);
for (const [name, passed, detail] of checks) {
  console.log(`${passed ? 'PASS' : 'FAIL'} ${name}${passed ? '' : ` — ${JSON.stringify(detail)}`}`);
  rec.steps.push({ name, ok: passed, detail: passed ? null : detail });
  ok = ok && passed;
}
const { page: _page, frames, ...kept } = rec;
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-bigslot-flow.json`), JSON.stringify({
  portal: cfg.portal, ok, steps: STEPS, ...kept,
  slotFrames: frames.filter((f) => f.socket === '/ws/mini' && f.cmd >= 1300 && f.cmd <= 1311).map(({ body, ...f }) => ({ ...f, body })),
}, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-bigslot-flow`);
process.exit(ok ? 0 : 1);
