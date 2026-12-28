#!/usr/bin/env node
// Plinko (the client's gid 270, game 608; docs/cong/go88/HOP-DONG-PLINKO.md) through a gen B portal's own client: the web build, on the
// site e2e/genb-local.mjs makes (phase plinko-flow), in a phone's Chromium, driven through the client's own components (a button pressed
// by running its prefab clickEvents and emitting its click, as e2e/genb-flow.mjs presses one).
//   1. 608's switch opened on this run's database (the worker's game-switch); logged in through the login popup (the captcha's answer read
//      from the test database); the lobby's balance = the ledger's
//   2. the player's "Thử Vận May" meter at 100 filled in the database before the scene opens, so the try of step 4 is certain to win
//   3. the lobby's tile vgs_270: the bundle plinko and its scene; 1902 sent to plinkoPlugin, answered with aBn (the board's eight
//      multipliers), bs (five meters, the one at 100 full) and Js (five jackpots); the jackpot label = the ledger's pool of 100
//   4. the try: 1903 sent {cmd:1903, b:100, gid:270}, answered {w:true}, then the 1908 that opens the mini game with a 1907 for every one
//      of its levels in the same breath. The mini game runs to its end on screen — every level's balls counted, its free-ball wheel and
//      its level wheel stopped — and the main game comes back with its buttons free: the client hangs for good if a ball carries a
//      multiplier outside aBn, or a level's ball count the free-ball wheel has no animation for (contract §11). The balance = the ledger,
//      and the books hold one spin of kind 2 that paid what the frame said
//   5. a spin of ten balls at 100, every ball in the 0.2× pair as an operator orders it (game.plinko_force): 1901 sent
//      {cmd:1901, b:100, nB:10, aid:1, gid:270}, answered with rs of ten balls, no wheel and no mini game; every ball lands and the round
//      ends (the drop button free again); the balance label = the ledger, and the books = what the frame said
//   6. a spin whose Spin Bonus bar fills: five balls in the middle bin and five in the 0.2× pair, the bar's threshold at ten balls
//      (LuckyWheel.BarThresholds). 1901 comes with iLw true and mLw a multiplier the wheel can stop on; the wheel runs, the round ends,
//      the balance = the ledger
//   7. the owner's three complaints of 2026-12-29, each from where a player meets it: the lobby tile's three money labels are the pools of
//      its three largest bet levels (read before step 3); the scene's own menu opens the ranking, twenty people; the same menu opens the bet
//      history, this run's three spins newest first as the books hold them, and the detail of a spin and of a won try; the jackpot's button
//      opens the pops, each at least its bet level's seed. A board opened from the lobby proves nothing of the scene's own menu
//   8. 608's switch closed again, read back closed
// Every step demands no CSP violation, no uncaught error (the client's own throws, through cc._throw, among them), no request to another
// origin, no HTTP 5xx, every socket on the site.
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
  console.error('genb-plinko-flow.mjs is run by e2e/genb-local.mjs (E2E_PHASES=plinko-flow)');
  process.exit(2);
}
cfg.host = new URL(cfg.base).host;
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
cfg.clientCommit = env.E2E_CLIENT_COMMIT ?? '';
cfg.clientTable = env.E2E_CLIENT_TABLE ?? '';
// LD1, the login's defect of these Go88 builds: the same table and the same narrow excuse as e2e/genb-bigslot-flow.mjs's (kept in step
// with it and with genb-flow.mjs; with the fix built, all three go).
const LOG_DEVICE_DEFECT = new Map([
  ['go88 b29a73f31fbf124d78cd22af43915d9f635fc294', 'd4af0dba0b878947939b195ca92960286efe2c7cf164ba9ec2894fc4977bfc23'],
  ['go88 6c6370ff743a35dac7c4a40afffb798a3c06b984', 'cab7c1177d72e13667e86792be807c147ff132b0dfe90cd9de70a218c4bc289e'],
]);
const GAME = 608;
const GID = 270;
const STAKE = 100;
const BALLS = 10;
// The board's multipliers by step out of the middle bin (Games.Plinko.Board): what aBn must hold, sorted as the client sorts it.
const MULTIPLIERS = [0, 0.2, 0.5, 2, 6, 25, 150, 1000];
// What one ball of the 0.2x pair pays at the bet level below, as whole coin: 0.2 * 100 is 20.000000000000004 in JavaScript, so
// nothing here is worked out by multiplying a multiplier.
const SMALL_PAY = 20;
// What the mini game's wheel and the main game's can stop on (Games.Plinko.LuckyWheel; PlinkoWheel.ts:59-100, 143-177). 0 is BONUS.
const WHEEL = [0, 0.5, 1, 2, 5, 10, 20, 100];
// The "Thử Vận May" ring at a bet level (Games.Plinko.Meter.Total): filled, the try wins for certain.
const METER_TOTAL = 35_000;
const NAME = /^[a-z0-9]{6,20}$/;
if (!NAME.test(cfg.username)) throw new Error('the player\'s name is not one the server makes');

function query(statement) {
  const run = spawnSync(cfg.psql, [cfg.pg, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}
const playerId = query(`SELECT id FROM identity.player WHERE username = '${cfg.username}'`);
const gold = () => Number(query(`SELECT balance FROM ledger.account WHERE owner_id = ${playerId} AND kind = 1`));
// The pool of a bet level as a player is shown it: its PlinkoJackpot account (kind 80, owned by the pool), its seed at the least.
const pool = (stake) => Number(query(`SELECT greatest(coalesce(a.balance, 0), p.seed) FROM game.plinko_pool AS p LEFT JOIN ledger.account AS a ON a.kind = 80 AND a.owner_id = p.id WHERE p.game_id = ${GAME} AND p.stake = ${stake}`));
const meter = (stake) => Number(query(`SELECT coalesce(max(points), 0) FROM game.plinko_meter WHERE player_id = ${playerId} AND game_id = ${GAME} AND stake = ${stake}`));
const fillMeter = (stake) => query(`INSERT INTO game.plinko_meter (player_id, game_id, stake, points) VALUES (${playerId}, ${GAME}, ${stake}, ${METER_TOTAL}) ON CONFLICT (player_id, game_id, stake) DO UPDATE SET points = ${METER_TOTAL}`);
// A spin as the books hold it: what it paid all told, and what it took.
const spinOf = (sid) => {
  const row = query(`SELECT kind, total_bet, bins_won + wheel_won + mini_won + jackpot_won, jackpot_won, balls, coalesce(cardinality(steps), 0) FROM game.plinko_spin WHERE id = ${Number(sid)}`);
  if (!row) return null;
  const [kind, totalBet, paid, jackpot, balls, steps] = row.split('|').map(Number);
  return { kind, totalBet, paid, jackpot, balls, steps };
};
// The player's spins newest first, as the history is to show them: a won try is a spin that took nothing.
const spinsOfHis = () => query(`SELECT id, stake, total_bet, bins_won + wheel_won + mini_won + jackpot_won, balls, jackpot_won, coalesce(jsonb_array_length(mini->'r'->0->'l'), 0), coalesce(jsonb_array_length(mini->'r'->1->'l'), 0) FROM game.plinko_spin WHERE player_id = ${playerId} AND game_id = ${GAME} ORDER BY id DESC`)
  .split('\n').filter(Boolean).map((line) => { const [sid, stake, totalBet, paid, balls, jackpot, first, second] = line.split('|').map(Number); return { sid, stake, totalBet, paid, balls, jackpot, first, second }; });
const spinsOfKind = (kind) => Number(query(`SELECT count(*) FROM game.plinko_spin WHERE player_id = ${playerId} AND game_id = ${GAME} AND kind = ${kind}`));
// An operator's order for where the player's next spin's balls fall, as the admin page will write it: steps out of the middle bin.
const order = (steps) => query(`INSERT INTO game.plinko_force (game_id, player_id, steps, created_by) VALUES (${GAME}, ${playerId}, ARRAY[${steps.join(',')}]::smallint[], 'e2e-plinko')`);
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
const same = (a, b) => JSON.stringify(a) === JSON.stringify(b);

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
    // lobby's own banners open a game — e2e/genb-flow.mjs's openGame.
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
    // ---- Plinko: its scene's own components (T649/T650), never a getInstance() — that makes one where none is.
    pk() { return this.live('PlinkoController'); },
    plinko() {
      const t = this.pk();
      if (!t) return null;
      const common = this.live('PlinkoCommon');
      const mini = this.live('PlinkoMiniGameController');
      const level = mini && mini.currentMiniGame && mini.currentMiniGame.lsLevels ? mini.currentMiniGame.lsLevels[mini.currentLevel] : null;
      return {
        inGame: Boolean(t.isInGamePlinko),
        bet: t.CurrentBetValue, balls: t.CurrentTotalBallDrop, totalBet: t.TotalBet,
        multipliers: common && common.lsHeSoConfig ? [...common.lsHeSoConfig] : null,
        jackpot: t.lbJackpot ? t.lbJackpot.string : null,
        money: t.lbMoneyUser ? t.lbMoneyUser.string : null,
        won: t.lbMoneyWon ? t.lbMoneyWon.string : null,
        totalBetLabel: t.lbTotalBet ? t.lbTotalBet.string : null,
        ballsLabel: t.lbBallDropsPerSpin ? t.lbBallDropsPerSpin.string : null,
        dropEnabled: Boolean(t.btnStartDrop && t.btnStartDrop.interactable),
        tryEnabled: Boolean(t.btnTestLucky && t.btnTestLucky.interactable),
        inPlay: t.lsBalls ? t.lsBalls.length : null,
        playingMini: Boolean(t.isPlayingMiniGame),
        miniLevel: mini ? mini.currentLevel : null,
        miniBalls: level ? level.numberBall : null,
        miniLeft: mini ? mini.remainBallCount : null,
        bar: common && common.bonusSpinBarProgress ? common.bonusSpinBarProgress.progress : null,
        meter: t.CurrentMiniGameWheelData ? { points: t.CurrentMiniGameWheelData.currentPoint, total: t.CurrentMiniGameWheelData.totalPoint } : null,
      };
    },
    // ---- What a player reads outside the board. The lobby tile's labels (T589/NewMiniGameJackPot.ts): what it was told, and what it draws.
    tileMoney(key) {
      const lobby = this.cls('LobbyViewController');
      const tiles = lobby && lobby.Instance && lobby.Instance.mapMiniGameJackPotLobby;
      const tile = tiles ? tiles.get(key) : null;
      return tile && tile.isValid ? { told: [...tile.listMoney], drawn: tile.labels.map((l) => l.string) } : null;
    },
    // The scene's menu slides in over 0.3 s and answers no press while it moves (PopupBackPlinko.ts).
    menuOpen() { const m = this.live('PopupBackPlinko'); return Boolean(m && m.content.active && m.btnClose.active && m.content.getNumberOfRunningActions() === 0); },
    ranking() {
      const p = this.live('PopupXepHangGame');
      if (!p) return null;
      return {
        gid: p.gameId, date: p.lbTimeRequest ? p.lbTimeRequest.string : null, empty: p.txtEmpty && this.seen(p.txtEmpty.node) ? p.txtEmpty.string : null,
        rows: p.listCachePoint.filter((r) => r.node.active).map((r) => ({ name: r.txtTenHienThi.string, won: r.txtTongPoint.string })),
      };
    },
    cells(name) { return this.all(name).filter((x) => x.isValid && x.node.activeInHierarchy && x.data).sort((a, b) => b.node.convertToWorldSpaceAR(cc.v2(0, 0)).y - a.node.convertToWorldSpaceAR(cc.v2(0, 0)).y); },
    bets() {
      return this.live('PopupLSCPlinko') ? this.cells('LSCPlinkoItem').map((x) => ({ sid: x.lbPhienId.string, level: x.lbMucCuoc.string, bet: x.lbTongCuoc.string, won: x.lbTienThang.string, detail: x.btnDetail.interactable })) : null;
    },
    openDetail(row) { const x = this.cells('LSCPlinkoItem')[row]; return x ? this.press(x.btnDetail) : false; },
    betDetail() {
      const d = this.live('LSCPlinkoDetail');
      return d ? { sid: d.lbSession.string, level: d.lbBetAmount.string, balls: d.lbBallAmount.string, jackpot: d.lbWinJackpot.string, won: d.lbTotalWin.string, rows: d.lsDetailRow.filter((r) => r.node.active).length } : null;
    },
    pops() {
      return this.live('LSHPlinko') ? this.cells('LSHPlinkoItem').map((x) => ({ name: x.lbUserName.string, sid: x.lbSessionID.string, level: x.lbMucCuoc.string, bet: x.lbTongCuoc.string, won: x.lbTienThang.string })) : null;
    },
    closePopup(name) { const p = this.live(name); return p ? this.pressHandler('onClickClose', undefined, p.node) : false; },
    drop() { const t = this.pk(); return t ? this.press(t.btnStartDrop) : false; },
    tryLuck() { const t = this.pk(); return t ? this.press(t.btnTestLucky) : false; },
  };
  window.__pk = h;
  const hook = () => {
    const util = h.cls('PopupMessageUtil');
    if (!util || typeof util.prototype.showMessage !== 'function') {
      setTimeout(hook, 50);
      return;
    }
    const shown = util.prototype.showMessage;
    util.prototype.showMessage = function pkMessage(message) {
      try { if (typeof window.__pkToast === 'function') window.__pkToast(String(message).slice(0, 200)); } catch (e) { /* closing */ }
      return shown.apply(this, arguments);
    };
    if (typeof cc._throw === 'function') {
      const thrown = cc._throw;
      cc._throw = function pkThrown(error) {
        try { if (typeof window.__pkThrown === 'function') window.__pkThrown(String((error && error.stack) || error).split('\n').slice(0, 3).join(' | ')); } catch (e) { /* closing */ }
        return thrown.apply(this, arguments);
      };
    }
  };
  hook();
  window.addEventListener('securitypolicyviolation', (e) => {
    if (typeof window.__pkCsp === 'function') window.__pkCsp({ directive: e.effectiveDirective, blockedURI: e.blockedURI });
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
  await context.exposeBinding('__pkToast', (_, message) => rec.toasts.push({ atMs: rec.now(), at: Date.now(), message }));
  await context.exposeBinding('__pkThrown', (_, text) => rec.thrown.push({ atMs: rec.now(), text }));
  await context.exposeBinding('__pkCsp', (_, v) => rec.csp.push({ atMs: rec.now(), ...v }));
  await context.addInitScript(installHelpers);
  page.on('websocket', (ws) => {
    const socket = new URL(ws.url()).pathname;
    const host = new URL(ws.url()).host;
    ws.on('framesent', (f) => rec.frames.push({ at: Date.now(), socket, host, direction: 'sent', ...parseFrame(f.payload) }));
    ws.on('framereceived', (f) => rec.frames.push({ at: Date.now(), socket, host, direction: 'received', ...parseFrame(f.payload) }));
  });
  page.on('dialog', (d) => d.dismiss().catch(() => {}));
}
// Plinko's frames on the mini socket: what the client sent to plinkoPlugin, and what it was told. Only 1304 carries a gid
// (PlinkoController.ts:281), so a frame told is known by its command alone.
const pkFrames = (direction, cmd, from = 0) => rec.frames.slice(from).filter((f) => f.socket === '/ws/mini' && f.direction === direction && f.cmd === cmd
  && (direction === 'sent' ? f.plugin === 'plinkoPlugin' && f.body?.gid === GID : cmd !== 1304 || f.body?.gid === GID));
const ev = (page, fn, arg) => page.evaluate(fn, arg);
const pk = (page) => ev(page, () => window.__pk.plinko());

// ------------------------------------------------------------------------------------------------ the steps
async function logIn(page) {
  await page.goto(cfg.base);
  let lastPress = 0;
  const presses = [];
  const popup = await until(async () => {
    const s = await ev(page, () => (window.__pk ? { ...window.__pk.state(), token: window.__pk.captchaToken() } : null)).catch(() => null);
    if (s?.loginSeen && s.token) return s;
    if (s && Date.now() - lastPress > 5_000) {
      const tried = await ev(page, () => window.__pk.pressLogin()).catch(() => null);
      if (tried?.pressed) {
        presses.push({ auth: tried.auth });
        lastPress = Date.now();
      }
    }
    return null;
  }, 150_000, 250);
  rec.step('boot: the login popup with a captcha', Boolean(popup), { presses });
  await page.waitForTimeout(1_200); // PopupDangNhap.checkTimeLogin drops a press within 1 s of the one before
  const token = await ev(page, () => window.__pk.captchaToken());
  const pressed = await ev(page, ([u, p, c]) => window.__pk.logIn(u, p, c), [cfg.username, cfg.password, answerOf(token)]);
  const before = gold();
  const lobby = await until(async () => {
    const s = await ev(page, () => window.__pk.state()).catch(() => null);
    return s?.loggedIn && s.labels.some((l) => digits(l) === before) ? s : null;
  }, 60_000);
  rec.step('logged in: the lobby, its label the ledger\'s balance', pressed === 'pressed' && Boolean(lobby), { labels: lobby?.labels ?? null, ledger: before });
  const closed = await until(() => ev(page, () => window.__pk.pressAt('MiniGameNode/PopupNode/PopupWarningPhishing/popup/full/btnClose')).then((r) => r === 'pressed'), 10_000, 500);
  console.log(`NOTE the phishing warning ${closed ? 'closed' : 'did not show'}`);
  await page.waitForTimeout(1_000);
}

// What the lobby tile's three labels are to say: the pools of Plinko's three largest bet levels, the smallest first
// (T589/LobbyViewController.ts:1177-1213 sorts them by bet level and gives a tile of three the last three).
const TILE = 'vgs_2700';
const TILE_STAKES = [1_000, 5_000, 10_000];
async function tileOfLobby(page) {
  const want = TILE_STAKES.map(pool);
  const drawn = await until(async () => {
    const t = await ev(page, (key) => window.__pk.tileMoney(key), TILE).catch(() => null);
    return t && same(t.told, want) && t.drawn.every((l, i) => digits(l) === want[i]) ? t : null;
  }, 60_000, 500);
  await page.screenshot({ path: path.join(cfg.artifacts, `plinko-${cfg.portal}-lobby.png`) });
  rec.step('the lobby tile\'s three money labels are the pools of 1,000, 5,000 and 10,000', Boolean(drawn), { want, tile: drawn ?? await ev(page, (key) => window.__pk.tileMoney(key), TILE) });
}

// The scene's own menu, then one of its lines, as a finger does it.
async function fromMenu(page, line) {
  const menu = await until(() => ev(page, () => (window.__pk.menuOpen() ? 'open' : window.__pk.pressAt('Canvas/MainGame/btnSetting') && null)), 15_000, 700);
  return menu === 'open' && await until(() => ev(page, (at) => window.__pk.pressAt(at), `Canvas/PopupBack/content/${line}`).then((r) => r === 'pressed'), 5_000, 200);
}
async function popups(page) {
  const shot = (name) => page.screenshot({ path: path.join(cfg.artifacts, `plinko-${cfg.portal}-${name}.png`) });
  const gone = (read) => until(async () => await ev(page, (name) => window.__pk[name](), read) === null, 10_000, 200);
  // The people of a board go by the bot settings the migrations wrote, in force a minute and a half after them.
  const inForce = await until(() => query('SELECT now() >= max(effective_at) FROM game.bot_settings_version') === 't', 150_000, 2_000);

  const rankOpened = await fromMenu(page, 'iconBXH');
  const ranking = await until(async () => { const b = await ev(page, () => window.__pk.ranking()); return b?.rows.length ? b : null; }, 20_000);
  await page.waitForTimeout(800);
  await shot('ranking');
  const won = ranking?.rows.map((r) => digits(r.won)) ?? [];
  const rankClosed = await ev(page, () => window.__pk.closePopup('PopupXepHangGame')) && await gone('ranking');
  rec.step('the scene\'s own menu opens the ranking: twenty people, none twice, the most first',
    Boolean(inForce) && Boolean(rankOpened) && ranking?.gid === 'vgs_270' && ranking.rows.length === 20 && new Set(ranking.rows.map((r) => r.name)).size === 20
    && won.every((amount, i) => amount > 0 && (i === 0 || amount <= won[i - 1])) && Boolean(rankClosed),
    { inForce: Boolean(inForce), opened: rankOpened, closed: Boolean(rankClosed), ranking: ranking ? { ...ranking, rows: ranking.rows.length, first: ranking.rows[0], last: ranking.rows.at(-1) } : await ev(page, () => window.__pk.ranking()) });

  const his = spinsOfHis();
  const betsOpened = await fromMenu(page, 'btnLSC');
  const bets = await until(async () => { const b = await ev(page, () => window.__pk.bets()); return b?.length ? b : null; }, 20_000);
  await page.waitForTimeout(800);
  await shot('history');
  // T648/LSCPlinkoItem.ts: the net with its sign, "Hoà" for none; a spin that took nothing is "Thử vận may".
  const comma = (amount) => String(amount).replace(/\B(?=(\d{3})+(?!\d))/g, ',');
  const netOf = (s) => { const net = s.paid - s.totalBet; return net === 0 ? 'Hoà' : `${net > 0 ? '+' : '-'}${comma(Math.abs(net))}`; };
  const wanted = his.map((s) => ({ sid: ` #${s.sid}`, level: comma(s.stake), bet: s.totalBet === 0 ? 'Thử vận may' : comma(s.totalBet), won: netOf(s), detail: true }));
  rec.step('the scene\'s own menu opens the bet history: this run\'s three spins newest first, each as the books hold it',
    betsOpened && his.length === 3 && same(bets, wanted), { opened: betsOpened, drawn: bets ?? await ev(page, () => window.__pk.bets()), wanted });

  const details = [];
  for (const row of [0, his.length - 1]) {
    const pressed = await ev(page, (i) => window.__pk.openDetail(i), row);
    const drawn = await until(() => ev(page, () => window.__pk.betDetail()), 10_000);
    await page.waitForTimeout(500);
    await shot(`history-${row === 0 ? 'spin' : 'try'}`);
    const s = his[row];
    const want = { sid: `#${s.sid}`, level: comma(s.stake), balls: s.totalBet === 0 ? '0' : String(s.balls), jackpot: comma(s.jackpot), won: comma(s.paid), rows: (s.totalBet === 0 ? 0 : 1) + s.first + s.second };
    const closed = await ev(page, () => window.__pk.pressHandler('onCloseDetailLSCPlinko')) && await gone('betDetail');
    details.push({ pressed, drawn, want, ok: pressed && same(drawn, want) && Boolean(closed) });
  }
  const betsClosed = await ev(page, () => window.__pk.closePopup('PopupLSCPlinko')) && await gone('bets');
  rec.step('the detail of the newest spin and of the won try: the session, the bet level, the balls, the jackpot and the win of the books, a line a game',
    details.every((d) => d.ok) && Boolean(betsClosed), { details, closed: Boolean(betsClosed) });

  const popsOpened = await ev(page, () => window.__pk.pressAt('Canvas/MainGame/BUTTON_LSH'));
  const pops = await until(async () => { const p = await ev(page, () => window.__pk.pops()); return p?.length ? p : null; }, 20_000);
  await page.waitForTimeout(800);
  await shot('pops');
  const popsClosed = await ev(page, () => window.__pk.closePopup('LSHPlinko')) && await gone('pops');
  rec.step('the jackpot\'s own button opens its pops: at least five, each a name, a session, a bet level of the game and no less than its seed',
    popsOpened === 'pressed' && pops?.length >= 5
    && pops.every((p) => p.name.trim() !== '' && /^#\d+$/.test(p.sid) && [100, 500, 1_000, 5_000, 10_000].includes(digits(p.level)) && digits(p.won) >= 5_000 * digits(p.level))
    && Boolean(popsClosed), { opened: popsOpened, closed: Boolean(popsClosed), rows: pops?.length, first: pops?.slice(0, 3) ?? await ev(page, () => window.__pk.pops()) });
}

// A spin through the drop button: the frame sent, the frame told, every ball landed and the round over.
async function dropThrough(page, label, forMs = 180_000) {
  const ready = await until(async () => { const s = await pk(page); return s?.dropEnabled && s.inPlay === 0 ? s : null; }, 60_000);
  const from = rec.frames.length;
  const before = gold();
  const pressed = await ev(page, () => window.__pk.drop());
  const sent = await until(() => pkFrames('sent', 1901, from)[0], 10_000);
  const told = await until(() => pkFrames('received', 1901, from)[0], 20_000);
  // The round is over when the client frees its buttons again (PlinkoController.resetSessionData, through ballFallInBin): a ball it
  // could not place would never be counted and this would never come.
  const over = await until(async () => { const s = await pk(page); return s?.dropEnabled && s.inPlay === 0 && !s.playingMini ? s : null; }, forMs, 500);
  const books = told?.body?.sid ? spinOf(told.body.sid) : null;
  return { ready: Boolean(ready), pressed, from, before, sent: sent?.body ?? null, told: told?.body ?? null, over, books, label };
}

async function main() {
  const switched = worker(['game-switch', String(GAME), 'open', '--by', 'e2e-plinko', '--note', 'genb-plinko-flow']);
  rec.step('608\'s switch opened on this run\'s database', switched.length > 0);
  fillMeter(STAKE);
  rec.step('the "Thử Vận May" meter at 100 filled in the database, so the try is certain to win', meter(STAKE) === METER_TOTAL, { points: meter(STAKE), total: METER_TOTAL });

  const browser = await chromium.launch({
    headless: env.E2E_HEADED !== '1',
    executablePath: env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    args: cfg.siteAddress.hostname === new URL(cfg.base).hostname ? [] : [`--host-resolver-rules=MAP ${new URL(cfg.base).hostname} ${cfg.siteAddress.hostname}`],
  });
  const context = await browser.newContext({ ...devices['Pixel 7'], ignoreHTTPSErrors: true });
  const page = await context.newPage();
  rec.page = page;
  await attach(context, page);
  try {
    // 1, 2.
    await logIn(page);
    await tileOfLobby(page);

    // 3. The tile and the first frame.
    const from = rec.frames.length;
    const tile = await until(() => ev(page, () => { const o = window.__pk.openGame('vgs_270'); return o === 'no tile' ? null : o; }), 30_000, 1_000);
    const opened = await until(async () => { const s = await pk(page).catch(() => null); return s?.inGame ? s : null; }, 180_000, 500);
    const asked = await until(() => pkFrames('sent', 1902, from)[0], 30_000);
    const answered = await until(() => pkFrames('received', 1902, from)[0], 30_000);
    // The scene holds the board once the answer is in it: the multipliers it will match every ball against.
    const shown = await until(async () => { const s = await pk(page); return s?.multipliers?.length === MULTIPLIERS.length ? s : null; }, 30_000);
    const pool100 = pool(STAKE);
    const label = await until(async () => { const s = await pk(page); return digits(s?.jackpot) === pool100 ? s : null; }, 15_000);
    const bs = answered?.body?.bs ?? null;
    const atStake = bs?.find((row) => row.b === STAKE) ?? null;
    await page.screenshot({ path: path.join(cfg.artifacts, `plinko-${cfg.portal}-open.png`) });
    rec.step('the tile vgs_270: the scene; 1902 sent to plinkoPlugin with gid 270, answered with aBn (eight multipliers), bs (five meters) and Js (five jackpots); the jackpot label = the pool of 100',
      Boolean(tile) && Boolean(opened) && Boolean(shown) && Boolean(asked) && Boolean(answered)
      && same([...(answered.body.aBn ?? [])].sort((a, b) => a - b), MULTIPLIERS)
      && bs?.length === 5 && atStake?.cP === METER_TOTAL && atStake?.tP === METER_TOTAL
      && answered.body.Js?.length === 5 && Boolean(label)
      && same(shown.multipliers, MULTIPLIERS) && shown.bet === STAKE && shown.balls === BALLS
      && shown.meter?.points === METER_TOTAL && shown.tryEnabled,
      { tile, sent: asked?.body ?? null, told: answered?.body ?? null, pool: pool100, label: (label ?? await pk(page))?.jackpot, screen: shown ?? opened });

    // 4. The try, certain to win: the mini game opened, run and over.
    const tryFrom = rec.frames.length;
    const beforeTry = gold();
    const tryReady = await until(async () => { const s = await pk(page); return s?.tryEnabled ? s : null; }, 20_000);
    const tryPressed = await ev(page, () => window.__pk.tryLuck());
    const trySent = await until(() => pkFrames('sent', 1903, tryFrom)[0], 10_000);
    const tryTold = await until(() => pkFrames('received', 1903, tryFrom)[0], 20_000);
    const miniTold = await until(() => pkFrames('received', 1908, tryFrom)[0], 20_000);
    const ballFrames = pkFrames('received', 1907, tryFrom);
    const levels = miniTold?.body?.['1'] ?? [];
    const second = miniTold?.body?.['2'] ?? [];
    const wanted = levels.length + second.length;
    // Every 1907 came with the 1908, before the client began the mini game: the client drops what it holds and asks for nothing.
    const at1908 = rec.frames.indexOf(miniTold);
    const ballsFirst = ballFrames.length === wanted && ballFrames.every((f) => rec.frames.indexOf(f) > at1908);
    // The scene is in the mini game from openMiniGame to closeMiniGame (PlinkoController.ts:798, 824): the whole run of its balls, tens
    // of seconds of them, so one look every tenth of a second cannot miss it. Without this, a mini game the client never entered would
    // read as one already over.
    const miniBegan = await until(async () => { const s = await pk(page); return s?.playingMini ? s : null; }, 60_000, 100);
    const miniOver = await until(async () => { const s = await pk(page); return s?.inGame && !s.playingMini && s.dropEnabled ? s : null; }, 600_000, 1_000);
    const trySpin = tryTold ? Number(query(`SELECT coalesce(max(spin_id), 0) FROM game.plinko_try WHERE player_id = ${playerId} AND game_id = ${GAME} AND won`)) : 0;
    const books = trySpin ? spinOf(trySpin) : null;
    const money = await until(async () => { const s = await pk(page); return digits(s?.money) === gold() ? s : null; }, 20_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `plinko-${cfg.portal}-mini.png`) });
    const drawable = levels.concat(second).every((l) => WHEEL.includes(l.mLw ?? 0) || !l.iLw);
    // Clause by clause, so a failure names the one that broke instead of leaving it to be guessed from the rest.
    const went = {
      ready: Boolean(tryReady), pressed: tryPressed === true, asked: trySent?.body?.b === STAKE && trySent?.body?.gid === GID,
      won: tryTold?.body?.w === true, opened: Boolean(miniTold) && levels.length >= 1, ballsFirst, drawable,
      began: Boolean(miniBegan), over: Boolean(miniOver), meterWiped: meter(STAKE) === 0,
      books: books?.kind === 2 && books.totalBet === 0, paid: gold() === beforeTry + (books?.paid ?? -1),
      label: Boolean(money), one: spinsOfKind(2) === 1,
    };
    rec.step('the try: 1903 sent {b:100, gid:270} answered {w:true}, the 1908 with a 1907 for every level in the same breath; the mini game ran to its end and the main game came back; the meter wiped, the balance = the ledger, the books = one spin of kind 2',
      Object.values(went).every(Boolean),
      { went, sent: trySent?.body ?? null, told: tryTold?.body ?? null, levels: levels.map((l) => ({ cLv: l.cLv, nB: l.nB, iLw: l.iLw, mLw: l.mLw, iJ: l.iJ, tWA: l.tWA })),
        second: second.length, ballFrames: ballFrames.map((f) => ({ id: f.body.id, cLv: f.body.cLv, balls: f.body.rs.length })), books,
        meter: meter(STAKE), ledger: gold(), before: beforeTry, screen: miniOver ?? await pk(page) });

    // 5. A spin of ten small balls, ordered.
    order(Array.from({ length: BALLS }, () => 1));
    const small = await dropThrough(page, 'ten in the 0.2× pair');
    const smallMoney = await until(async () => { const s = await pk(page); return digits(s?.money) === gold() ? s : null; }, 20_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `plinko-${cfg.portal}-spin.png`) });
    rec.step('a spin of ten balls at 100, every one in the 0.2× pair as the operator ordered: 1901 sent {b:100, nB:10, aid:1, gid:270}, told ten balls of 0.2× with no wheel and no mini game; the round ended, the balance = the ledger',
      small.ready && small.pressed && small.sent?.b === STAKE && small.sent?.nB === BALLS && small.sent?.aid === 1 && small.sent?.gid === GID
      && small.told?.rs?.length === BALLS && small.told.rs.every((b) => b.bn === 0.2 && b.wA === SMALL_PAY && b.sP === 0)
      && small.told.iLw === false && small.told.wMn1 === false && small.told.wMn2 === false && small.told.tWA === BALLS * SMALL_PAY
      && Boolean(small.over) && small.books?.kind === 1 && small.books.totalBet === STAKE * BALLS && small.books.steps === BALLS
      && gold() === small.before - STAKE * BALLS + small.books.paid && Boolean(smallMoney),
      { sent: small.sent, told: small.told ? { iLw: small.told.iLw, mLw: small.told.mLw, tWA: small.told.tWA, rs: small.told.rs.slice(0, 3) } : null,
        books: small.books, ledger: gold(), before: small.before, screen: small.over ?? await pk(page) });

    // 6. A spin whose bar fills: five in the middle bin, five in the 0.2× pair.
    order([0, 0, 0, 0, 0, 1, 1, 1, 1, 1]);
    const wheel = await dropThrough(page, 'the bar filled');
    const wheelMoney = await until(async () => { const s = await pk(page); return digits(s?.money) === gold() ? s : null; }, 20_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `plinko-${cfg.portal}-wheel.png`) });
    const middles = wheel.told?.rs?.filter((b) => b.bn === 0) ?? [];
    const charge = middles.reduce((sum, b) => sum + b.sP, 0);
    rec.step('a spin of five balls in the middle bin: the Spin Bonus bar full (the charges add to one), iLw true, mLw one the wheel can stop on; the wheel ran, the round ended, the balance = the ledger',
      wheel.ready && wheel.pressed && wheel.told?.rs?.length === BALLS && middles.length === 5 && Math.abs(charge - 1) < 1e-9
      && wheel.told.iLw === true && WHEEL.includes(wheel.told.mLw) && wheel.told.wALw === (wheel.told.mLw === 0 ? 0 : wheel.told.mLw * STAKE)
      && Boolean(wheel.over) && wheel.books?.kind === 1 && gold() === wheel.before - STAKE * BALLS + wheel.books.paid && Boolean(wheelMoney),
      { told: wheel.told ? { iLw: wheel.told.iLw, mLw: wheel.told.mLw, wALw: wheel.told.wALw, wMn1: wheel.told.wMn1, wMn2: wheel.told.wMn2, tWA: wheel.told.tWA } : null,
        charges: middles.map((b) => b.sP), books: wheel.books, ledger: gold(), before: wheel.before, screen: wheel.over ?? await pk(page) });

    // 7. The ranking, the bet history and the jackpot's pops, by the scene's own buttons.
    await popups(page);
  } finally {
    await browser.close();
  }
}

let ok = true;
try {
  await main();
} catch (error) {
  ok = false;
  await rec.page?.screenshot({ path: path.join(cfg.artifacts, `plinko-${cfg.portal}-failed.png`) }).catch(() => {});
  if (!(error instanceof StepFailed)) console.log(`FAIL the flow stopped: ${String(error?.stack ?? error).slice(0, 800)}`);
}
// The switch closed again, as V890 brings it in: the run leaves the game as it found it.
try {
  worker(['game-switch', String(GAME), 'close', '--by', 'e2e-plinko', '--note', 'genb-plinko-flow over']);
  const open = query(`SELECT open FROM game.game_switch WHERE game_id = ${GAME}`);
  const closed = open === 'f';
  console.log(`${closed ? 'PASS' : 'FAIL'} 608's switch closed again (read back: ${open})`);
  rec.steps.push({ name: '608\'s switch closed again', ok: closed, detail: closed ? null : { open } });
  ok = ok && closed;
} catch (error) {
  console.log(`FAIL 608's switch could not be closed again: ${String(error?.message ?? error).slice(0, 300)}`);
  ok = false;
}
const sockets = [...new Set(rec.frames.map((f) => f.host).filter(Boolean))];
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
if (seen.logDeviceTable) checks.push(['the build of the LD1 excuse serves the table reviewed', seen.logDeviceTable.same, seen.logDeviceTable]);
for (const [name, passed, detail] of checks) {
  console.log(`${passed ? 'PASS' : 'FAIL'} ${name}${passed ? '' : ` — ${JSON.stringify(detail)}`}`);
  rec.steps.push({ name, ok: passed, detail: passed ? null : detail });
  ok = ok && passed;
}
const { page: _page, frames, ...kept } = rec;
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-plinko-flow.json`), JSON.stringify({
  portal: cfg.portal, ok, ...kept,
  plinkoFrames: frames.filter((f) => f.socket === '/ws/mini' && [1901, 1902, 1903, 1304, 1907, 1908, 1302].includes(f.cmd)).map(({ body, ...f }) => ({ ...f, body })),
}, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-plinko-flow`);
process.exit(ok ? 0 : 1);
