#!/usr/bin/env node
// Đào Vàng (607, the client's vgmn_230 and its scene DaoVang, whose body is T091/MineSweeperController; docs/cong/go88/HOP-DONG-DAO-VANG.md)
// through a gen B portal's client, on the site e2e/genb-local.mjs makes (phase daovang-flow), in a phone's Chromium held landscape, driven
// through the client's own components — the ticket's step 4 and the lead's word on package 1 (2026-12-27):
//   1. 607's switch opened on this run's database; logged in through the login popup (the captcha's answer read from the test database)
//   2. the lobby's tile vgmn_230 opens the scene: the paytable of the subscribe frame is the server's, the board is clean
//   3. a win: one bomb, a rock broken, the money taken — the balance, the session's row and its escrow say the same
//   4. a loss: fifteen bombs, rocks broken until one explodes — the stake is the house's, the escrow empty
//   5. the socket dropped mid-session: the client comes back on its own and the session is there, its rock still broken
//   6. the player leaves for the lobby and walks in again: the same session again, and taking the money ends it
// Every step demands no uncaught error (the client's own throws, through cc._throw, among them), no request to another origin, no HTTP 5xx.
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { chromium, devices } from 'playwright';

const env = process.env;
const cfg = {
  base: env.BASE_URL, portal: env.E2E_PORTAL, pg: env.E2E_PG, psql: env.E2E_PSQL ?? 'C:/pg-test/pgsql/bin/psql.exe', username: env.E2E_USERNAME,
  password: env.E2E_PASSWORD, artifacts: env.E2E_ARTIFACTS_DIR, workerDll: env.E2E_WORKER_DLL, appConnection: env.E2E_APP_CONNECTION,
};
if (Object.values(cfg).some((v) => !v)) {
  console.error('genb-daovang-flow.mjs is run by e2e/genb-local.mjs (E2E_PHASES=daovang-flow)');
  process.exit(2);
}
const siteHost = new URL(cfg.base).host;
const siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
const GAME = 607;
const TILE = 'vgmn_230';
const STAKE = 10_000;
const MAIN = 1; // ledger.account_kind: a player's main purse
const ESCROW = 79; // AccountKind.DaoVangSessionEscrow (V880)
const OPEN = 1;
const TAKEN = 2;
const BLOWN = 3;

function query(statement) {
  const run = spawnSync(cfg.psql, [cfg.pg, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}
function worker(args) {
  const run = spawnSync('dotnet', [cfg.workerDll, ...args], {
    encoding: 'utf8',
    cwd: path.dirname(cfg.workerDll),
    env: { ...env, ConnectionStrings__Platform: cfg.appConnection, Platform__Portal: cfg.portal, BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh', Identity__RegistrationOpen: 'false' },
  });
  if (run.status !== 0) throw new Error(`worker ${args[0]} (${run.status}): ${run.stdout} ${run.stderr}`);
}
const answerOf = (token) => query(`SELECT answer FROM identity.captcha WHERE token_hash = '\\x${crypto.createHash('sha256').update(token, 'utf8').digest('hex')}'::bytea AND used_at IS NULL`);
async function until(check, timeoutMs, everyMs = 250) {
  const deadline = Date.now() + timeoutMs;
  for (;;) {
    const found = await check();
    if (found) return found;
    if (Date.now() > deadline) return null;
    await new Promise((r) => setTimeout(r, everyMs));
  }
}

// ---- in the page
function installHelpers() {
  const h = {
    cls(name) {
      try {
        const named = window.cc && cc.js ? cc.js.getClassByName(name) : null;
        if (named) return named;
        const m = typeof window.__require === 'function' ? window.__require(name) : null;
        return (m && (m.default || m[name])) || null;
      } catch (e) { return null; }
    },
    all(name) { const s = window.cc && cc.director ? cc.director.getScene() : null; const c = this.cls(name); return s && c ? s.getComponentsInChildren(c) : []; },
    live(name) { return this.all(name).find((x) => x.isValid && x.enabledInHierarchy) || null; },
    manager(name) { const c = this.cls(name); return !c ? null : typeof c.getInstance === 'function' ? c.getInstance() : c.instance || null; },
    press(button) {
      if (!button || !button.enabledInHierarchy || !button.interactable) return false;
      cc.Component.EventHandler.emitEvents(button.clickEvents, new cc.Event.EventCustom('touchend', true));
      button.node.emit('click', button);
      return true;
    },
    pressHandler(handler) {
      const s = cc.director.getScene();
      return this.press(s.getComponentsInChildren(cc.Button).find((b) => b.enabledInHierarchy && b.interactable && b.clickEvents.some((e) => e.handler === handler)));
    },
    login() { return this.live('PopupDangNhap'); },
    logIn(username, password, captcha) {
      const p = this.login();
      p.username.string = username;
      p.password.string = password;
      if (p.textBoxcaptcha) p.textBoxcaptcha.string = captcha;
      if (p.tgAutoLogin) p.tgAutoLogin.isChecked = false;
      return this.press(p.btnDangNhap);
    },
    lobby() {
      const c = this.cls('LobbyViewController');
      const l = c && c.Instance;
      return l && l.isValid && l.mapSingleJackPotLobby ? l : null;
    },
    gold() { const g = this.manager('GamePlayManager'); return g ? g.gold : null; },
    // The label the client would draw for a sum of money (StringUtil.formatMoneyNumber: 10,200 is "10.2K").
    money(amount) { const u = this.cls('StringUtil'); return u ? u.formatMoneyNumber(amount) : null; },
    // The game as the player sees it: the controller's own state, the two boards and the labels on screen.
    mines() {
      const c = this.live('MineSweeperController');
      if (!c) return null;
      const panel = this.manager('DaoVangRewardPanel');
      return {
        state: c.gameState, clicking: c.isClickBet, bet: c.boardBet.bet, bombs: c.boardMines.countMine,
        cashout: c.lblMoneyCashout.string, claimable: c.btnClaimActive.active && c.btnClaimActive.getComponent(cc.Button).interactable,
        auto: c.tglTuDong.isChecked, table: c.lsOddData && typeof c.lsOddData === 'object' ? Object.keys(c.lsOddData).length : 0,
        firstOdds: c.lsOddData && c.lsOddData['1'] ? c.lsOddData['1'].slice(0, 3) : null,
        panelOdds: panel && panel.lsOddData && panel.lsOddData['10'] ? panel.lsOddData['10'].length : null,
        online: c.lbPlayerOnline ? c.lbPlayerOnline.string : null,
        // The "who is playing" list as the popup holds it (PopupInfoUserBetMines.data): the rows of tPI, newest first.
        played: (() => {
          const p = c.popupInfoUserBet && c.popupInfoUserBet.getComponent('PopupInfoUserBetMines');
          return p && Array.isArray(p.data) ? p.data.slice(0, 3).map((r) => ({ uid: r.uid, dn: r.dn, b: r.b, mX: r.mX, v: r.v })) : null;
        })(),
        playedCount: (() => {
          const p = c.popupInfoUserBet && c.popupInfoUserBet.getComponent('PopupInfoUserBetMines');
          return p && Array.isArray(p.data) ? p.data.length : null;
        })(),
        broken: c.countOpennedGold,
        socket: Boolean(this.manager('WSMiniGamesHandle') && this.manager('WSMiniGamesHandle').isSocketOpen),
      };
    },
    // The bomb count, set by the board's own two buttons (BoardMines.onClickedPlusBoomBtn, onClickedMinusBoomBtn): one to fifteen.
    bombs(count) {
      const c = this.live('MineSweeperController');
      while (c.boardMines.countMine < count) c.boardMines.onClickedPlusBoomBtn();
      while (c.boardMines.countMine > count) c.boardMines.onClickedMinusBoomBtn();
      return c.boardMines.countMine;
    },
    breakRock(cell) { const c = this.live('MineSweeperController'); c.clickChooseItem(null, String(cell)); return true; },
    take() { const c = this.live('MineSweeperController'); c.clickCashOut(); return true; },
    leave() { const c = this.manager('DaoVangController'); c.onClickBack(null, 1); return true; },
    dropSocket() { const w = this.manager('WSMiniGamesHandle'); if (!w || !w.ws || !w.ws.ws) return false; w.ws.ws.close(); return true; },
  };
  window.__dv = h;
  const hook = () => {
    if (!window.cc || typeof cc._throw !== 'function') { setTimeout(hook, 50); return; }
    const thrown = cc._throw;
    cc._throw = function dvThrown(error) {
      try { window.__dvThrown(String((error && error.stack) || error).split('\n').slice(0, 4).join(' | ')); } catch (e) { /* closing */ }
      return thrown.apply(this, arguments);
    };
  };
  hook();
}

class StepFailed extends Error {}
// Two defects of the client the flow does not hold the server to:
//  - onUpdateJackPotMini: the lobby's jackpot frame read unguarded (patched in the client's source, T588/JackpotsNode.ts:88);
//  - _updateColorTransition on a cc.Button whose node is gone: Đào Vàng's reward panel writes interactable from a callback left
//    over after the scene is closed (T046/DaoVangRewardPanel.ts:118-133 winNextItem, :152-160 moveToScrollAnim; the engine's own
//    setter then throws, measured on both portals). Nothing of the money path is in it; it waits for a client patch.
const KNOWN = /onUpdateJackPotMini|_updateColorTransition/;
const rec = { startedAt: Date.now(), steps: [], errors: [], foreign: [], httpErrors: [], frames: [], page: null };
function step(name, ok, detail) {
  rec.steps.push({ name, ok: Boolean(ok), atMs: Date.now() - rec.startedAt, detail: detail ?? null });
  console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail === undefined ? '' : ` — ${JSON.stringify(detail)}`}`);
  if (!ok) throw new StepFailed(name);
}
const shot = (name) => rec.page.screenshot({ path: path.join(cfg.artifacts, `daovang-${cfg.portal}-${name}.png`) });
const ev = (fn, arg) => rec.page.evaluate(fn, arg);

const playerId = () => query(`SELECT id FROM identity.player WHERE username = '${cfg.username}'`);
const session = (id) => {
  const row = query(`SELECT stake || '|' || mines || '|' || status || '|' || gold || '|' || held || '|' || cardinality(opened) FROM game.daovang_session WHERE id = ${id}`);
  const [stake, mines, status, gold, held, opened] = row.split('|').map(Number);
  return { stake, mines, status, gold, held, opened };
};
const latestSession = (who) => Number(query(`SELECT coalesce(max(id), 0) FROM game.daovang_session WHERE player_id = ${who}`));
const escrowOf = (id) => Number(query(`SELECT coalesce((SELECT balance FROM ledger.account WHERE kind = ${ESCROW} AND owner_id = ${id}), 0)`));
const purse = (who) => Number(query(`SELECT balance FROM ledger.account WHERE owner_id = ${who} AND kind = ${MAIN}`));

// One session played to a win: the bombs set, rocks broken one at a time until the money stands, then taken. A rock that explodes on the
// way (the board is the server's: nothing here knows where the bombs are) ends that session, and the next one is tried — at one bomb in
// twenty rocks, three tries miss the gold once in eight thousand runs.
async function winOnce(who, tries = 4) {
  for (let attempt = 1; attempt <= tries; attempt++) {
    const before = purse(who);
    const was = latestSession(who);
    await ev((cell) => window.__dv.breakRock(cell), attempt - 1);
    const id = await until(() => { const now = latestSession(who); return now > was ? now : null; }, 30_000);
    if (!id) return null;
    const row = session(id);
    if (row.status === BLOWN) { // the rock was the bomb: the board is the server's, so play the next session
      await until(async () => { const m = await ev(() => window.__dv.mines()); return m && m.state === 0 ? m : null; }, 30_000);
      continue;
    }
    // The money stands on screen once the gold is out of the rock (BoardGridMines.onItemResponse, then activeCountDown half a second on).
    const playing = await until(async () => {
      const m = await ev(() => window.__dv.mines());
      return m && !m.clicking && m.state === 1 && m.claimable ? m : null;
    }, 30_000);
    return { id, row, playing, before, attempt };
  }
  return null;
}

async function main(browser) {
  worker(['game-switch', String(GAME), 'open', '--by', 'e2e-daovang', '--note', 'genb-daovang-flow']);
  const context = await browser.newContext({ ...devices['Pixel 7 landscape'], ignoreHTTPSErrors: true });
  const page = await context.newPage();
  rec.page = page;
  context.on('request', (request) => {
    const url = new URL(request.url());
    if (['http:', 'https:', 'ws:', 'wss:'].includes(url.protocol) && url.host !== siteHost) rec.foreign.push(`${url.origin}${url.pathname}`);
  });
  context.on('response', (response) => {
    if (response.status() >= 500) rec.httpErrors.push(`${new URL(response.url()).pathname} ${response.status()}`);
  });
  const login = { sent: null, got: null };
  context.on('response', async (response) => {
    if (new URL(response.url()).pathname !== '/api/user/login') return;
    const body = await response.json().catch(() => null);
    login.sent = Object.keys(JSON.parse(response.request().postData() ?? '{}'));
    login.got = { http: response.status(), status: body?.status, code: body?.code, message: body?.message };
  });
  context.on('weberror', (e) => rec.errors.push(String(e.error().stack ?? e.error()).split('\n').slice(0, 4).join(' | ').slice(0, 500)));
  await context.exposeBinding('__dvThrown', (_, text) => rec.errors.push(text));
  await context.addInitScript(installHelpers);
  // The game's own frames, to show what the server sent at each step (1501, 1502 and the error frame 1500).
  page.on('websocket', (ws) => ws.on('framereceived', (f) => {
    if (typeof f.payload !== 'string') return;
    try {
      const frame = JSON.parse(f.payload);
      const body = Array.isArray(frame) ? frame.find((part, i) => i > 0 && part && typeof part === 'object' && !Array.isArray(part)) : null;
      if (body && [1500, 1501, 1502].includes(body.cmd)) rec.frames.push({ atMs: Date.now() - rec.startedAt, ...body, al: Array.isArray(body.al) ? body.al.length : undefined });
    } catch { /* not JSON: no frame of this game */ }
  }));

  // 1.
  await page.goto(cfg.base);
  let lastPress = 0;
  const token = await until(async () => {
    const s = await ev(() => (window.__dv && window.__dv.login() ? window.__dv.manager('CaptchaManager')?.getToken() : null)).catch(() => null);
    if (s) return s;
    if (Date.now() - lastPress > 5_000 && await ev(() => window.__dv.pressHandler('onClickDangNhap')).catch(() => false)) lastPress = Date.now();
    return null;
  }, 150_000);
  step('the login popup with a captcha', token);
  let inLobby = false;
  for (let press = 0; press < 3 && !inLobby; press++) {
    await page.waitForTimeout(1_200); // PopupDangNhap.checkTimeLogin drops a press within 1 s of the one before
    login.got = null;
    const latest = await ev(() => window.__dv.manager('CaptchaManager').getToken());
    await ev(([u, p, c]) => window.__dv.logIn(u, p, c), [cfg.username, cfg.password, answerOf(latest)]);
    await until(() => Promise.resolve(login.got), 30_000);
    if (login.got?.status === 'OK') inLobby = await until(() => ev(() => Boolean(window.__dv.manager('GamePlayManager')?.token && window.__dv.lobby())).catch(() => false), 60_000);
  }
  step('logged in: the lobby', inLobby, login);
  const who = playerId();

  // 2. The tile: the scene, and the paytable the subscribe frame brought.
  await shot('lobby');
  const opened = await ev((tile) => { const l = window.__dv.lobby(); l.onClickIConGame(null, tile); return true; }, TILE);
  const shown = await until(async () => {
    const m = await ev(() => window.__dv.mines()).catch(() => null);
    return m && m.table === 15 && m.state === 0 ? m : null;
  }, 150_000);
  await shot('scene');
  // 97% × C(20,1) / C(19,1) = 1.02 at one bomb and one rock; ten bombs leave ten rocks of gold to find.
  step('the tile opens the scene: the paytable of the subscribe is the server\'s, the board clean',
    opened && shown && shown.firstOdds?.[0] === 1.02 && shown.panelOdds === 10 && shown.bet === STAKE && shown.bombs === 1,
    shown ?? await ev(() => window.__dv.mines()).catch(() => null));

  // 2b. The virtual people: the count on screen and the list of who has just taken money - names of the crowd (kind 3), never the player's
  // own, and every row's factor one of the server's own paytable. Display only: no session row of theirs, and no ledger entry.
  const crowd = await until(async () => {
    const m = await ev(() => window.__dv.mines()).catch(() => null);
    return m && m.playedCount > 0 && m.online && m.online !== '0' ? m : null;
  }, 60_000);
  const crowdRows = query('SELECT count(*) FROM game.daovang_session');
  step('the virtual people: a count of players on screen, a list of turns just taken, and not one row of theirs in the database',
    crowd !== null && Number(crowd.online) > 0 && crowd.played.every((r) => Number(r.uid) !== Number(who) && r.v >= 1.02 && r.mX > 0 && r.b >= 1000)
    && crowdRows === '0',
    crowd && { online: crowd.online, kept: crowd.playedCount, first: crowd.played[0], sessions: crowdRows });

  // 3. A win: one bomb, a rock broken, the money taken.
  const won = await winOnce(who);
  step('a rock of gold: the session stands, its escrow holds the stake',
    won && won.playing && won.row.status === OPEN && won.row.stake === STAKE && won.row.mines === 1 && won.row.gold === 1
    && won.row.held === Math.floor(STAKE * 1.02) && escrowOf(won.id) === STAKE && purse(who) === won.before - STAKE
    && won.playing.cashout === await ev((amount) => window.__dv.money(amount), won.row.held),
    won && { id: won.id, ...won.row, escrow: escrowOf(won.id), cashout: won.playing?.cashout, tries: won.attempt });
  await shot('gold');
  await ev(() => window.__dv.take());
  const paid = await until(async () => {
    const row = session(won.id);
    return row.status === TAKEN ? row : null;
  }, 30_000);
  const afterWin = await until(async () => { const m = await ev(() => window.__dv.mines()); return m && m.state === 0 ? m : null; }, 30_000);
  await shot('taken');
  step('the money taken: the row says taken, the escrow is empty, the purse holds what the table says',
    paid && escrowOf(won.id) === 0 && purse(who) === won.before - STAKE + paid.held && afterWin,
    { held: paid?.held, purse: purse(who), escrow: escrowOf(won.id), was: won.before });

  // 4. A loss: fifteen bombs, rocks broken until one explodes.
  const bombs = await ev(() => window.__dv.bombs(15));
  const beforeLoss = purse(who);
  let blown = null;
  let lossId = latestSession(who);
  for (let cell = 0; cell < 6 && !blown; cell++) {
    const opened = cell === 0 ? null : session(lossId).opened;
    await ev((at) => window.__dv.breakRock(at), cell);
    const row = await until(() => {
      const id = cell === 0 ? latestSession(who) : lossId;
      if (cell === 0 && id === lossId) return null;
      const now = session(id);
      if (cell === 0) lossId = id;
      return cell === 0 || now.opened > opened ? now : null;
    }, 30_000);
    if (!row) break;
    if (row.status === BLOWN) blown = { id: lossId, row };
    else if (row.status === TAKEN) break; // the board was cleared: not this run's business
    else await until(async () => { const m = await ev(() => window.__dv.mines()); return m && !m.clicking ? m : null; }, 30_000);
  }
  await shot('bomb');
  step('a bomb: the row says blown, the escrow is empty, the stake is the house\'s',
    blown && blown.row.mines === 15 && escrowOf(blown.id) === 0 && purse(who) === beforeLoss - STAKE,
    { bombs, blown: blown && { id: blown.id, ...blown.row }, purse: purse(who), was: beforeLoss });

  // 5. The socket dropped in the middle of a session: the client comes back on its own, the session with it.
  await until(async () => { const m = await ev(() => window.__dv.mines()); return m && m.state === 0 ? m : null; }, 30_000);
  await ev(() => window.__dv.bombs(1));
  const standing = await winOnce(who);
  step('a session stands again, one rock of gold broken', standing && standing.row.status === OPEN && standing.row.gold === 1, standing && { id: standing.id, ...standing.row });
  const held = await ev((amount) => window.__dv.money(amount), standing.row.held);
  const dropped = await ev(() => window.__dv.dropSocket());
  const away = await until(async () => { const m = await ev(() => window.__dv.mines()); return m && !m.socket ? m : null; }, 20_000, 100);
  const back = await until(async () => {
    const m = await ev(() => window.__dv.mines());
    return m && m.socket && m.state === 1 && m.cashout === held ? m : null;
  }, 90_000, 500);
  await shot('reconnected');
  step('the socket dropped: the client comes back and the session is there, its rock still broken',
    dropped && back && session(standing.id).status === OPEN && escrowOf(standing.id) === STAKE,
    { dropped, saw: Boolean(away), cashout: back?.cashout, broken: back?.broken, held, holds: standing.row.held });

  // 6. Out to the lobby and in again: the same session, then taken.
  await ev(() => window.__dv.leave());
  const lobbyAgain = await until(() => ev(() => Boolean(window.__dv.lobby())).catch(() => false), 60_000);
  const again = await ev((tile) => { const l = window.__dv.lobby(); l.onClickIConGame(null, tile); return true; }, TILE);
  const restored = await until(async () => {
    const m = await ev(() => window.__dv.mines()).catch(() => null);
    return m && m.state === 1 && m.cashout === held && m.claimable ? m : null;
  }, 150_000);
  await shot('walked-in-again');
  step('out to the lobby and in again: the same session, the money it holds on screen',
    lobbyAgain && again && restored && restored.bombs === standing.row.mines && restored.bet === STAKE,
    restored ?? await ev(() => window.__dv.mines()).catch(() => null));
  const beforeLast = purse(who);
  await ev(() => window.__dv.take());
  const ended = await until(() => { const row = session(standing.id); return row.status === TAKEN ? row : null; }, 30_000);
  step('taken after the walk back in: the session ends once and the purse grows by what it held',
    ended && escrowOf(standing.id) === 0 && purse(who) === beforeLast + ended.held
    && Number(query(`SELECT count(*) FROM game.daovang_session WHERE player_id = ${who} AND status = ${OPEN}`)) === 0,
    { held: ended?.held, purse: purse(who), was: beforeLast });
}

let ok = true;
const browser = await chromium.launch({
  headless: env.E2E_HEADED !== '1',
  executablePath: env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
  args: siteAddress.hostname === new URL(cfg.base).hostname ? [] : [`--host-resolver-rules=MAP ${new URL(cfg.base).hostname} ${siteAddress.hostname}`],
});
try {
  await main(browser);
} catch (error) {
  ok = false;
  await shot('failed').catch(() => {});
  if (!(error instanceof StepFailed)) console.log(`FAIL the flow stopped: ${String(error?.stack ?? error).slice(0, 800)}`);
} finally {
  await browser.close();
}
for (const [name, seen] of [['no uncaught error', rec.errors.filter((e) => !KNOWN.test(e))], ['no request to another origin', rec.foreign], ['no HTTP 5xx', rec.httpErrors]]) {
  console.log(`${seen.length === 0 ? 'PASS' : 'FAIL'} ${name}${seen.length === 0 ? '' : ` — ${JSON.stringify(seen.slice(0, 5))}`}`);
  ok = ok && seen.length === 0;
}
const { page: _page, ...kept } = rec;
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-daovang-flow.json`), JSON.stringify({ portal: cfg.portal, ok, ...kept }, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-daovang-flow`);
process.exit(ok ? 0 : 1);
