#!/usr/bin/env node
// Mèo Tài Lộc (the client's gid 224, game 605) through a gen B portal's client (docs/cong/go88/HOP-DONG-SLOT-LON.md §6): the portal's web
// build, on the site e2e/genb-local.mjs makes (phase meotailoc-flow), in a phone's Chromium held landscape, driven through the client's own
// components — a button pressed by running its prefab clickEvents and emitting its click, as e2e/genb-bigslot-flow.mjs presses one.
//   1. 605's switch opened on this run's database (the worker's game-switch); logged in through the login popup (the captcha's answer read
//      from the test database); the lobby's balance = the ledger's
//   2. the lobby's tile vgmn_224: the bundle slotcandy and its scene; 1300 sent to slotMachinePlugin with gid 224 (SCC:222), answered by a
//      1300 whose Js holds all five stakes — this client reads Js[indexBet].J the moment it arrives (SCC:558, :666-671), it waits for no
//      1304 — and the jackpot label runs up to the pool of 100, the stake the scene opens at
//   3. a winning round as an operator orders it (eight Jacks): 1302 sent {aid:1, b:100, gid:224, ls:[0]} (SRH:34-46), answered with two
//      grids and one tier, mX = what the books paid; the machine stops, the win label = mX, the balance label and the ledger agree
//   4. a losing round, ordered likewise: one grid, no tier, mX = 0; the client's own losing animation (RC2:81: both of its win lists empty),
//      the balance down by the whole bet and nothing paid
//   5. the back button to the lobby, then the tile again: the scene a second time, 1300 asked and answered again, the jackpot label right —
//      a player who leaves and comes back is where they were
// Every step demands no CSP violation, no uncaught error (the client's own throws, through cc._throw, among them), no request to another
// origin, no HTTP 5xx, every socket on the site. Two errors of the client itself are excused by name, on the builds named: LD1 and JP1,
// as e2e/genb-tayduky-flow.mjs excuses them.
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
  console.error('genb-meotailoc-flow.mjs is run by e2e/genb-local.mjs');
  process.exit(2);
}
cfg.host = new URL(cfg.base).host;
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
// The build the site serves, as genb-local.mjs read it (build-info.json's commit, its table of sha256): LD1 is excused on it alone.
cfg.clientCommit = env.E2E_CLIENT_COMMIT ?? '';
cfg.clientTable = env.E2E_CLIENT_TABLE ?? '';
// LD1, the login's defect of these Go88 builds (Go88 VA-CLIENT, "Vá LD1"; not this game's): after each USER_INFO the client asks
// logDeviceURL + "?fg=…" with the key "", the page asks itself, and GameHTTPManager's onreadystatechange throws on JSON.parse of the
// release's index.html. The same table and the same narrow excuse as e2e/genb-tayduky-flow.mjs's: excused only whole — one page error of
// that signature per HTML answer under "/?fg=", at most one per cmd 100 — and only on the build and table named. Kept in step with it;
// with the fix built, both go.
const LOG_DEVICE_DEFECT = new Map([
  ['go88 b29a73f31fbf124d78cd22af43915d9f635fc294', 'd4af0dba0b878947939b195ca92960286efe2c7cf164ba9ec2894fc4977bfc23'],
  ['go88 6c6370ff743a35dac7c4a40afffb798a3c06b984', 'cab7c1177d72e13667e86792be807c147ff132b0dfe90cd9de70a218c4bc289e'],
]);
// JP1, the lobby's defect of the builds that do not carry "Vá JP" yet (Go88 VA-CLIENT "Vá JP — hũ sảnh không ném lỗi khi khung hũ thiếu
// Thần Tài", commit 7aa7b1547, Hitclub 6121d0047; not this game's): logged in, LobbyViewController.onUpdateJackPot (LVC:1086-1088) calls
// JackpotsNode.onUpdateJackPotMini, which reads t[204].length unguarded, so a jackpot frame carrying no Thần Tài row throws and the
// lobby's labels never run. The patch is in the client sources and in no release yet. Excused only whole — one error of that signature
// per jackpot frame, and no frame of the run carried a 204 row — and only on the build and table named. With the fix built, this goes.
const LOBBY_JACKPOT_DEFECT = new Map([
  ['go88 b29a73f31fbf124d78cd22af43915d9f635fc294', 'd4af0dba0b878947939b195ca92960286efe2c7cf164ba9ec2894fc4977bfc23'],
  ['hitclub d92db989d23bd4e17460c962812fc1b98b264a9a', '241d60eefef3c916596352bd9ee6c8015ea740249a3d21aff90e5138962227e1'],
]);
const GAME = 605;
const GID = 224;
const STAKE = 100;
const CELLS = 30;
const TOTAL_BET = STAKE * CELLS;
// Eight Jacks on the bottom row and two cells over it, then the refill those eight cells take: columns 0 and 1 lose two each and the other
// four lose one, so the refill carries six cells at its i = 0 and two at its i = 1, the rest −1; its eight are eight different symbols, so
// the tumble comes to rest on one tier. The last cell is the multiplier (×1: a paid round). SocketGatewayTests.MeoTaiLoc's own grid.
const EIGHT_JACKS = [
  10, 10, 10, 10, 10, 10, 10, 10, 2, 3, 4, 5, 6, 7, 8, 9, 2, 3, 4, 5, 6, 7, 8, 9, 2, 3, 4, 5, 6, 7,
  2, 3, 4, 5, 6, 7, 8, 9, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1,
  1,
];
const JACK_PAY = 1_500; // J at eight pays 5% of the whole bet (MeoTaiLocMachine.Rates)
// Nine symbols around the grid, no symbol eight times anywhere: nothing pays, so the round is one grid and no tier.
const BLANK = [
  2, 3, 4, 5, 6, 7, 8, 9, 10, 2, 3, 4, 5, 6, 7, 8, 9, 10, 2, 3, 4, 5, 6, 7, 8, 9, 10, 2, 3, 4,
  1,
];
const NAME = /^[a-z0-9]{6,20}$/;
if (!NAME.test(cfg.username)) throw new Error('the player\'s name is not one the server makes');

function query(statement) {
  const run = spawnSync(cfg.psql, [cfg.pg, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}
const playerId = query(`SELECT id FROM identity.player WHERE username = '${cfg.username}'`);
const gold = () => Number(query(`SELECT balance FROM ledger.account WHERE owner_id = ${playerId} AND kind = 1`));
// The pool of a stake as a player is shown it — its SlotJackpot account (kind 28, owned by the pool), its seed at the least (SlotPoolReader.cs:25).
const pool = (stake) => Number(query(`SELECT greatest(coalesce(a.balance, 0), p.seed) FROM game.slot_pool AS p LEFT JOIN ledger.account AS a ON a.kind = 28 AND a.owner_id = p.id WHERE p.game_id = ${GAME} AND p.stake = ${stake}`));
// The player's newest round of 605. The Mèo frame carries no sid — SlotCandyController never reads one (HOP-DONG-SLOT-LON.md §6.3) — so
// the row is found by the books, and the step demands it be a row the round itself wrote (its id past the one before it).
const spinOf = () => {
  const row = query(`SELECT id, won + bonus_won + jackpot_won, jackpot_won, total_bet, symbols FROM game.slot_spin WHERE player_id = ${playerId} AND game_id = ${GAME} ORDER BY id DESC LIMIT 1`);
  if (!row) return null;
  const [id, paid, jackpot, totalBet, symbols] = row.split('|');
  return { id: Number(id), paid: Number(paid), jackpot: Number(jackpot), totalBet: Number(totalBet), cells: symbols.replace(/[{}]/g, '').split(',').length };
};
// An operator's order (game.slot_force, as the admin's page writes it).
const order = (symbols) => query(`INSERT INTO game.slot_force (game_id, player_id, symbols, created_by) VALUES (${GAME}, ${playerId}, ARRAY[${symbols.join(',')}]::smallint[], 'e2e-meotailoc')`);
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
    buttonWith(handler, data, root) {
      const r = root || this.scene();
      return (r && r.getComponentsInChildren(cc.Button).find((b) => this.seen(b.node) && b.enabledInHierarchy && b.interactable
        && b.clickEvents.some((e) => e.handler === handler && (data === undefined || e.customEventData === data)))) || null;
    },
    pressHandler(handler, data, root) { return this.press(this.buttonWith(handler, data, root)); },
    // A lobby tile (LobbyViewController builds each with clickEvents onClickIConGame and the game's id); one off screen is opened as the
    // lobby's own banners open a game (BannerController.ts:56) — e2e/genb-flow.mjs's openGame.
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
    // ---- Mèo Tài Lộc: its scene's controller (SlotCandyController), never its getInstance() — that makes one when none is.
    mtl() { return this.live('SlotCandyController'); },
    meo() {
      const t = this.mtl();
      if (!t) return null;
      const r = t.rollerCtrl;
      const spin = t.btnQuay ? t.btnQuay.getComponent(cc.Button) : null;
      return {
        inGame: Boolean(t.isInGameSlotCandy), rolling: Boolean(r && r.isRolling), showing: Boolean(t.isShowingChuong),
        rows: t.jackpotInfor ? t.jackpotInfor.length : 0, bet: t.jackpotInfor && t.jackpotInfor[t.indexBet] ? t.jackpotInfor[t.indexBet].b : null,
        jackpot: t.lbJackpot ? t.lbJackpot.string : null, win: t.lbWinMoney ? t.lbWinMoney.string : null,
        money: t.lbUserMoney ? t.lbUserMoney.string : null, stakeLabel: t.lbMucCuoc ? t.lbMucCuoc.string : null,
        totalLabel: t.lbTongCuoc ? t.lbTongCuoc.string : null, freeSpins: t.freeSpins, rate: t.rateFreeSpin,
        winTotal: t.winMoneyTotal, winItems: t.winMoneyItems,
        popped: Boolean(t.isJackPot), bigWin: Boolean(t.isBigWin), freeSpin: Boolean(t.isFreeSpin),
        spinnable: Boolean(spin && spin.interactable) && !t.isShowingChuong && !(r && r.isRolling),
        // What the roller was told to draw: one list of symbol ids a tier, one sum of money a paying tier (RC2:50-66).
        tiers: r && r.idsItemWin ? r.idsItemWin.map((x) => [...x]) : null, paid: r && r.moneyItemWin ? [...r.moneyItemWin] : null,
        grids: r && r.rssbs ? r.rssbs.length : null,
      };
    },
    spin() { const t = this.mtl(); const b = t && t.btnQuay ? t.btnQuay.getComponent(cc.Button) : null; return b ? this.press(b) : false; },
    back() { return this.pressHandler('onClickBack'); },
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
// The slot's frames on the mini socket: what the client sent to slotMachinePlugin, and what it was told for gid 224.
const slotFrames = (direction, cmd, from = 0) => rec.frames.slice(from).filter((f) => f.socket === '/ws/mini' && f.direction === direction && f.cmd === cmd
  && (direction === 'sent' ? f.plugin === 'slotMachinePlugin' && f.body?.gid === GID : f.body?.gid === GID));
const ev = (page, fn, arg) => page.evaluate(fn, arg);
const meo = (page) => ev(page, () => window.__slot.meo());

// ------------------------------------------------------------------------------------------------ the steps
async function logIn(page) {
  await page.goto(cfg.base);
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

// The tile, the scene, and the 1300 it asks for: what the client was told, and the label it ran its jackpot up to.
async function openMeoTaiLoc(page, step) {
  const from = rec.frames.length;
  const tile = await until(() => ev(page, () => { const o = window.__slot.openGame('vgmn_224'); return o === 'no tile' ? null : o; }), 30_000, 1_000);
  const shown = await until(async () => { const s = await meo(page).catch(() => null); return s?.inGame && s.rows === 5 ? s : null; }, 180_000, 500);
  const asked = slotFrames('sent', 1300, from)[0];
  const answered = slotFrames('received', 1300, from)[0];
  const expected = pool(STAKE);
  // The label runs up to the pool (runAnimationMoneyWithColom, SCC:669): read it once it holds it.
  const label = await until(async () => { const s = await meo(page); return digits(s.jackpot) === expected ? s : null; }, 15_000);
  await page.screenshot({ path: path.join(cfg.artifacts, `meotailoc-${cfg.portal}-${step}.png`) });
  rec.step(`the tile vgmn_224 (${step}): the scene; 1300 sent to slotMachinePlugin with gid 224, answered with five stakes in Js and five in fss; the jackpot label = the pool of 100`,
    Boolean(tile) && Boolean(shown) && Boolean(asked) && answered?.body?.Js?.length === 5 && answered?.body?.fss?.length === 5
    && answered.body.Js[0].b === STAKE && Boolean(label),
    { tile, sent: asked?.body ?? null, answered: answered?.body ?? null, label: (label ?? await meo(page))?.jackpot, pool: expected,
      bet: shown?.bet, stakeLabel: shown?.stakeLabel, totalLabel: shown?.totalLabel });
  return shown;
}

// The newest row of 605 before a round: a round's own row is the one past it.
let lastSpinId = 0;

// A round through the spin button, its 1302 answered and the tumble come to rest; what the books hold of it.
async function spinThrough(page, label) {
  const ready = await until(async () => { const s = await meo(page); return s.spinnable ? s : null; }, 40_000);
  const from = rec.frames.length;
  const before = gold();
  const pressed = await ev(page, () => window.__slot.spin());
  const sent = await until(() => slotFrames('sent', 1302, from)[0], 10_000);
  const told = await until(() => slotFrames('received', 1302, from)[0], 15_000);
  const stopped = await until(async () => { const s = await meo(page); return !s.rolling ? s : null; }, 30_000);
  const books = await until(() => { const row = spinOf(); return row && row.id !== lastSpinId ? row : null; }, 10_000, 250);
  if (books) lastSpinId = books.id;
  return { ready: Boolean(ready), pressed, from, before, sent: sent?.body ?? null, told: told?.body ?? null, stopped, books, label };
}

async function main() {
  const switched = worker(['game-switch', String(GAME), 'open', '--by', 'e2e-meotailoc', '--note', 'genb-meotailoc-flow']);
  rec.step('605\'s switch opened on this run\'s database', switched.length > 0);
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
    await openMeoTaiLoc(page, 'open');
    lastSpinId = spinOf()?.id ?? 0;

    // 3. A winning round: eight Jacks, ordered. One tier, the whole grid's Jacks cleared at once, the refill its own grid.
    order(EIGHT_JACKS);
    const won = await spinThrough(page, 'eight Jacks');
    const winLabel = await until(async () => { const s = await meo(page); return digits(s.win) === JACK_PAY ? s : null; }, 25_000);
    const moneyLabel = await until(async () => { const s = await meo(page); return digits(s.money) === gold() ? s : null; }, 25_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `meotailoc-${cfg.portal}-won.png`) });
    rec.step('a winning round of eight Jacks: 1302 sent {aid:1, b:100, gid:224, ls:[0]}, answered with two grids and one tier of 1,500; the win label = mX, the balance label = the ledger, the books = 30 cells a grid and the multiplier',
      won.ready && won.pressed && won.sent?.aid === 1 && won.sent?.b === STAKE && JSON.stringify(won.sent?.ls) === JSON.stringify([0])
      && won.told && !('mgs' in won.told) && won.told.mX === JACK_PAY && won.told.rssbs?.length === 2 && won.told.rwls?.length === 1
      && won.told.rwls[0].length === 1 && won.told.rwls[0][0].sbId === 10 && won.told.rwls[0][0].sbC === 8 && won.told.rwls[0][0].crd === JACK_PAY
      && won.told.iJ === false && won.told.hFS === false && won.books?.paid === JACK_PAY && won.books.totalBet === TOTAL_BET
      && won.books.cells === EIGHT_JACKS.length && Boolean(won.stopped) && Boolean(winLabel) && Boolean(moneyLabel)
      && gold() === won.before - TOTAL_BET + JACK_PAY,
      { sent: won.sent, told: won.told ? { mX: won.told.mX, grids: won.told.rssbs.length, rwls: won.told.rwls, bw: won.told.bw, fss: won.told.fss } : null,
        books: won.books, screen: { tiers: won.stopped?.tiers, paid: won.stopped?.paid, grids: won.stopped?.grids },
        labels: { win: (winLabel ?? await meo(page)).win, money: (moneyLabel ?? await meo(page)).money }, ledger: gold() });

    // 4. A losing round: nine symbols round the grid, nothing eight times. The client's own losing animation is the one it plays when
    // both of its win lists are empty (RC2:81), which is what the frame leaves it.
    order(BLANK);
    const lost = await spinThrough(page, 'blank');
    const lostMoney = await until(async () => { const s = await meo(page); return digits(s.money) === gold() ? s : null; }, 25_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `meotailoc-${cfg.portal}-lost.png`) });
    rec.step('a losing round: one grid, no tier, mX = 0; the roller holds no win of any kind (its losing animation), the balance down by the whole bet and nothing paid',
      lost.ready && lost.pressed && lost.told?.mX === 0 && lost.told.rssbs?.length === 1 && lost.told.rwls?.length === 0
      && lost.told.iJ === false && lost.told.bw === false && lost.told.hFS === false
      && lost.books?.paid === 0 && lost.books.totalBet === TOTAL_BET && lost.books.cells === BLANK.length
      && Boolean(lost.stopped) && lost.stopped.tiers?.length === 0 && lost.stopped.paid?.length === 0 && lost.stopped.winTotal === 0
      && Boolean(lostMoney) && gold() === lost.before - TOTAL_BET,
      { told: lost.told ? { mX: lost.told.mX, grids: lost.told.rssbs.length, rwls: lost.told.rwls } : null, books: lost.books,
        screen: { tiers: lost.stopped?.tiers, paid: lost.stopped?.paid, grids: lost.stopped?.grids, winTotal: lost.stopped?.winTotal },
        label: (lostMoney ?? await meo(page)).money, ledger: gold() });

    // 5. Out to the lobby and in again: the scene is built afresh and asks its 1300 once more.
    const left = await until(() => ev(page, () => window.__slot.back()), 20_000, 500);
    // The lobby is built afresh: its scene first, then its header's label (HeaderUi is made as the scene loads, a moment after).
    const ledger = gold();
    const lobby = await until(async () => {
      const s = await ev(page, () => ({ ...window.__slot.state(), inGame: Boolean(window.__slot.mtl()) })).catch(() => null);
      return s && s.loggedIn && !s.inGame && s.labels.some((l) => digits(l) === ledger) ? s : null;
    }, 60_000);
    rec.step('the back button: the lobby again, its label the ledger\'s balance', Boolean(left) && Boolean(lobby),
      { left, labels: lobby?.labels ?? await ev(page, () => window.__slot.state()).then((s) => s.labels), ledger });
    await openMeoTaiLoc(page, 'again');
  } finally {
    await browser.close();
  }
}

let ok = true;
try {
  await main();
} catch (error) {
  ok = false;
  await rec.page?.screenshot({ path: path.join(cfg.artifacts, `meotailoc-${cfg.portal}-failed.png`) }).catch(() => {});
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
// JP1 taken out of what LD1 left, on the build and table reviewed alone, and only when it came whole.
function lobbyDefectSeen(pageErrors) {
  const table = LOBBY_JACKPOT_DEFECT.get(`${cfg.portal} ${cfg.clientCommit}`);
  if (table === undefined) return { pageErrors, lobbyJackpotTable: null };
  const reviewed = { expected: table, served: cfg.clientTable || null, same: cfg.clientTable === table };
  if (!reviewed.same) {
    console.log(`NOTE JP1 not excused: build ${cfg.clientCommit.slice(0, 9)} serves table ${cfg.clientTable || 'none'}, not ${table}, the one reviewed`);
    return { pageErrors, lobbyJackpotTable: reviewed };
  }
  const isJ1 = (v) => v.text.startsWith("TypeError: Cannot read properties of undefined (reading 'length')")
    && /^\s*at \S*onUpdateJackPotMini \(/.test(v.where ?? '');
  // The lobby's jackpot frames (FETCH_TOP_JACKPOTS, 10000) and how many carried a Thần Tài row: with one, the client would not throw.
  const lobbyJackpots = rec.frames.filter((f) => f.direction === 'received' && f.cmd === 10_000);
  const withThanTai = lobbyJackpots.filter((f) => (f.body?.Js ?? []).some((row) => row.gid === 204)).length;
  const errors = pageErrors.filter(isJ1).length;
  const whole = errors > 0 && withThanTai === 0 && errors <= lobbyJackpots.length;
  console.log(`NOTE JP1 of build ${cfg.clientCommit.slice(0, 9)} (JackpotsNode reads t[204].length unguarded): ${errors} errors, ${lobbyJackpots.length} jackpot frames, ${withThanTai} of them with a 204 row — ${whole ? 'excused' : 'NOT whole, kept'}`);
  rec.excusedJ1 = { table, errors, lobbyJackpots: lobbyJackpots.length, withThanTai, whole };
  return { pageErrors: whole ? pageErrors.filter((v) => !isJ1(v)) : pageErrors, lobbyJackpotTable: reviewed };
}
const seen = pageErrorsSeen();
const lobbySeen = lobbyDefectSeen(seen.pageErrors);
const checks = [
  ['no CSP violation', rec.csp.length === 0, rec.csp.slice(0, 5)],
  ['no uncaught error', lobbySeen.pageErrors.length === 0 && rec.thrown.length === 0, [...lobbySeen.pageErrors, ...rec.thrown].slice(0, 5)],
  ['no request to another origin', rec.foreign.length === 0, rec.foreign.slice(0, 5)],
  ['no HTTP 5xx', rec.httpErrors.length === 0, rec.httpErrors.slice(0, 5)],
  ['every REST answer HTTP 200', rec.rest.every((r) => r.http === 200), rec.rest.filter((r) => r.http !== 200).slice(0, 5)],
  ['every socket on the site', sockets.every((h) => h === cfg.host), sockets],
];
// The build of each excuse serves the table reviewed: one file changed and it is another build.
if (seen.logDeviceTable) checks.push(['the build of the LD1 excuse serves the table reviewed', seen.logDeviceTable.same, seen.logDeviceTable]);
if (lobbySeen.lobbyJackpotTable) checks.push(['the build of the JP1 excuse serves the table reviewed', lobbySeen.lobbyJackpotTable.same, lobbySeen.lobbyJackpotTable]);
for (const [name, passed, detail] of checks) {
  console.log(`${passed ? 'PASS' : 'FAIL'} ${name}${passed ? '' : ` — ${JSON.stringify(detail)}`}`);
  rec.steps.push({ name, ok: passed, detail: passed ? null : detail });
  ok = ok && passed;
}
const { page: _page, frames, ...kept } = rec;
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-meotailoc-flow.json`), JSON.stringify({
  portal: cfg.portal, ok, ...kept,
  slotFrames: frames.filter((f) => f.socket === '/ws/mini' && f.cmd >= 1300 && f.cmd <= 1311).map(({ body, ...f }) => ({ ...f, body })),
}, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-meotailoc-flow`);
process.exit(ok ? 0 : 1);
