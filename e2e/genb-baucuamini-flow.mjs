#!/usr/bin/env node
// Bầu Cua Mini (the lobby's tile ktmn_5998, the game 4012 in the books; docs/cong/go88/HOP-DONG-BAU-CUA-MINI.md) through a gen B portal's
// client: the released web build, on the site e2e/genb-local.mjs makes (phase baucuamini-flow), in a phone's Chromium, driven through the
// client's own components. The first Ktek TABLE game of this repository — the cc30 door with rounds, bets and a settlement — so this phase
// is what proves the door, the five phases, the money and the jackpot of 5998 against a real browser.
//   1. 4012's switch opened on this run's database (the worker's game-switch); logged in through the login popup (the captcha's answer
//      read from the test database); the lobby's balance = the ledger's
//   2. the tile ktmn_5998: Bầu Cua Mini is a MINI GAME, opened over the lobby (LobbyGameLaunchHandler → MiniGameNode), not a scene of its
//      own; the cc30 socket on the site (socket.io 2, /socket.io/), client-join-game-request answered with the chip ladder the SERVER
//      sends (rob) and the player's wallet
//   3. a round an operator set to three Bầu: 10,000 on Bầu (cell 1) through the client's own bet, the frames telling it back as mine, the
//      books holding the bet, and the settlement paying 4 × 10,000 — the ledger agrees
//   4. a round an operator set to three Nai: the same 10,000 on Bầu loses it all, and the ledger agrees
//   5. out of the mini game and back in mid-round: the table's snapshot carries the running round, and the cells the player holds in it
//   6. the game's own top, by its own button: ten people, the most first, drawn as the server sent them (the owner found it empty,
//      2026-12-29; it is no board of the shared popup, so genb-look-flow's run of the boards never opens it)
//   7. the money: the books' rounds of this player = the ledger, and every Bầu Cua transaction sums to zero
// Every step demands no CSP violation, no uncaught error (the client's own throws, through cc._throw, among them), no request to another
// origin, no HTTP 5xx, every socket on the site.
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';
import { chromium, devices } from 'playwright';
import { createCc30Decoder } from './sicbo-frames.mjs';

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
  console.error('genb-baucuamini-flow.mjs is run by e2e/genb-local.mjs (E2E_PHASES=baucuamini-flow)');
  process.exit(2);
}
cfg.host = new URL(cfg.base).host;
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
cfg.clientCommit = env.E2E_CLIENT_COMMIT ?? '';
cfg.clientTable = env.E2E_CLIENT_TABLE ?? '';

const GAME = 4012;
const TILE = 'ktmn_5998';
const SERVICE = '5998';
const STAKE = 10_000;
// The client's cell 1..6 (§5) and the family's gate, which is what an operator's set result is written in (BauCuaMiniGates): Bầu is
// cell 1 / gate 1, Nai cell 6 / gate 0.
const GOURD = { cell: 1, index: 0, gate: 1, name: 'BAU' };
const DEER = { cell: 6, index: 5, gate: 0, name: 'NAI' };
// The wire's own names (§3, §4) and the phases the table frame carries (§4.3).
const JOIN_REQUEST = 'client-join-game-request';
const BET_REQUEST = 'client-betting-request';
const JOIN_RESULT = 'client-join-game-result';
const STATE_UPDATED = 'state-updated';
const PHASE = { betting: 'bt', endBetting: 'ebt', result: 'sr', finish: 'f' };
// The REST routes of this game, as the door passes them (§7).
const CC30_REST = ['/history/getLastResult', '/history/getUserHistory', '/action/5998/getTopWinnersInfo', '/jackpothistory/rng'];
const NAME = /^[a-z0-9]{6,20}$/;
if (!NAME.test(cfg.username)) throw new Error('the player\'s name is not one the server makes');

function query(statement) {
  const run = spawnSync(cfg.psql, [cfg.pg, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}
const playerId = query(`SELECT id FROM identity.player WHERE username = '${cfg.username}'`);
const gold = () => Number(query(`SELECT balance FROM ledger.account WHERE owner_id = ${playerId} AND kind = 1`));
// A round that paid out: BauCuaRoundStatus.Settled (Platform.Infrastructure/Games/BauCua/BauCuaRecords.cs:8-15 — Open 1, Closed 2,
// Settled 3, Voided 4, Voiding 5; 4 is a round voided and refunded, which this run never makes).
const SETTLED = 3;
// What the books hold of this player on one round of this game: its stake, what it was paid back, and the round's status.
// The round's number as the client holds it is the frame's text, "#" and all (BGL:21-24): the books want the digits, taken the way
// the client itself takes them (T360/StaticPopupController5998.js:107, Number(matchId.replace("#", ""))).
const digitsOfGn = (gn) => Number(String(gn).replace('#', ''));
const roundOf = (gn) => {
  const row = query(
    `SELECT r.status, coalesce(p.stake, 0), coalesce(p.returned, -1), r.die1, r.die2, r.die3, coalesce(r.jp_ticket, -1)
       FROM game.baucua_round AS r
       LEFT JOIN game.baucua_round_player AS p ON p.round_id = r.id AND p.player_id = ${playerId}
      WHERE r.game_id = ${GAME} AND r.gn = ${gn}`);
  if (!row) return null;
  const [status, stake, returned, d1, d2, d3, ticket] = row.split('|').map(Number);
  return { status, stake, returned, dice: [d1, d2, d3], ticket };
};
const staked = (gn) => Number(query(
  `SELECT coalesce(sum(b.amount), 0)::bigint FROM game.baucua_bet AS b JOIN game.baucua_round AS r ON r.id = b.round_id
    WHERE r.game_id = ${GAME} AND r.gn = ${gn} AND b.player_id = ${playerId}`));
// Every transaction of Bầu Cua sums to zero (CLAUDE.md §3.2 rule 7); the reference kind is the family's (LedgerReferenceKind.BauCuaRound).
const unbalanced = () => Number(query(
  `SELECT count(*) FROM (SELECT t.id FROM ledger.transaction AS t JOIN ledger.entry AS e ON e.transaction_id = t.id
     WHERE t.reference_kind = 10 GROUP BY t.id HAVING sum(e.amount) <> 0) AS x`));
// What this player staked and was paid over the whole run, from the books alone.
const books = () => {
  const [stake, returned] = query(
    `SELECT coalesce(sum(p.stake), 0)::bigint, coalesce(sum(p.returned), 0)::bigint
       FROM game.baucua_round_player AS p JOIN game.baucua_round AS r ON r.id = p.round_id
      WHERE r.game_id = ${GAME} AND p.player_id = ${playerId} AND r.status = ${SETTLED}`).split('|').map(Number);
  return { stake, returned };
};
// An operator's set result for the game's next round (game.baucua_result_override, as the admin's page writes it, V047): one pending
// at a time, taken by the next close.
const setResult = (gate) => query(
  `INSERT INTO game.baucua_result_override (game_id, die1, die2, die3, created_by, note)
   VALUES (${GAME}, ${gate}, ${gate}, ${gate}, 'admin:e2e', 'genb-baucuamini-flow') RETURNING id`);
const pendingResults = () => Number(query(`SELECT count(*) FROM game.baucua_result_override WHERE game_id = ${GAME} AND status = 1`));
// Whether the round <gn> is the one an operator's set result was applied to (V047: status 2 carries applied_round_id).
const appliedTo = (gn) => Number(query(
  `SELECT count(*) FROM game.baucua_result_override AS o JOIN game.baucua_round AS r ON r.id = o.applied_round_id
    WHERE o.game_id = ${GAME} AND o.status = 2 AND r.gn = ${gn}`)) > 0;
const answerOf = (token) => query(`SELECT answer FROM identity.captcha WHERE token_hash = '\\x${crypto.createHash('sha256').update(token, 'utf8').digest('hex')}'::bytea AND used_at IS NULL`);
function worker(args) {
  const run = spawnSync('dotnet', [cfg.workerDll, ...args], {
    encoding: 'utf8',
    cwd: path.dirname(cfg.workerDll),
    env: { ...env, ConnectionStrings__Platform: cfg.appConnection, Platform__Portal: cfg.portal, BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh', Identity__RegistrationOpen: 'false' },
  });
  if (run.status !== 0) throw new Error(`worker ${args[0]} (${run.status}): ${run.stdout} ${run.stderr}`);
  return run.stdout.trim();
}
async function until(check, timeoutMs, everyMs = 200) {
  const deadline = Date.now() + timeoutMs;
  for (;;) {
    const found = await check();
    if (found) return found;
    if (Date.now() > deadline) return null;
    await new Promise((r) => setTimeout(r, everyMs));
  }
}
const digits = (label) => Number(String(label ?? '').replace(/[^0-9]/g, ''));

// ------------------------------------------------------------------------------------------------ in the page
function installHelpers() {
  const h = {
    scene() { return window.cc && cc.director ? cc.director.getScene() : null; },
    cls(name) { try { return window.cc && cc.js ? cc.js.getClassByName(name) || null : null; } catch (e) { return null; } },
    seen(node) {
      const s = this.scene();
      if (!node || !node.activeInHierarchy) return false;
      let n = node;
      for (; n && n !== s; n = n.parent) if (n.opacity === 0 || n.scaleX === 0 || n.scaleY === 0) return false;
      return n === s;
    },
    nodeAt(path) {
      const s = this.scene();
      if (!s) return null;
      let n = s;
      for (const step of path.split('/')) {
        n = n.getChildByName(step);
        if (!n) return null;
      }
      return n;
    },
    labelAt(path) { const n = this.nodeAt(path); const l = n && n.getComponent(cc.Label); return l ? l.string : null; },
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
    press(button) {
      if (!button || !this.seen(button.node) || !button.enabledInHierarchy || !button.interactable) return false;
      cc.Component.EventHandler.emitEvents(button.clickEvents, new cc.Event.EventCustom('touchend', true));
      button.node.emit('click', button);
      return true;
    },
    pressAt(path) {
      const n = this.nodeAt(path);
      const b = n && n.getComponent(cc.Button);
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no button';
    },
    buttonWith(handler, data, root) {
      const r = root || this.scene();
      return (r && r.getComponentsInChildren(cc.Button).find((b) => this.seen(b.node) && b.enabledInHierarchy && b.interactable
        && b.clickEvents.some((e) => e.handler === handler && (data === undefined || e.customEventData === data)))) || null;
    },
    pressHandler(handler, data, root) { return this.press(this.buttonWith(handler, data, root)); },
    state() {
      const gp = this.manager('GamePlayManager');
      const headers = this.all('HeaderUi').filter((x) => x.enabledInHierarchy && x.moneyUserLb && this.seen(x.moneyUserLb.node));
      const login = this.all('PopupDangNhap').find((x) => x.enabledInHierarchy && this.seen(x.node));
      return { loggedIn: Boolean(gp && gp.token), labels: headers.map((x) => x.moneyUserLb.string), loginSeen: Boolean(login), lobby: Boolean(this.live('LobbyViewController')) };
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
    // ---- the lobby's tile. Bầu Cua Mini is one of the lobby's MINI games (T589/LobbyConstants.ts:143): its tile does not change the
    // scene, it opens a node over the lobby through MiniGameNode (T589/LobbyGameLaunchHandler.ts:211).
    openGame(id) {
      const tile = this.buttonWith('onClickIConGame', id);
      if (tile) return this.press(tile) ? 'tile pressed' : 'the tile cannot be pressed';
      const node = this.manager('MiniGameNode');
      if (node && typeof node.onClickBaseMiniGameNode === 'function') {
        node.onClickBaseMiniGameNode(id, null);
        return 'opened through MiniGameNode (no tile on screen)';
      }
      const lobby = this.cls('LobbyViewController');
      const lvc = lobby && lobby.Instance;
      if (lvc && typeof lvc.onClickIConGame === 'function') {
        lvc.onClickIConGame(null, id);
        return 'opened as a banner opens it (the lobby\'s own tile)';
      }
      return 'no tile';
    },
    // ---- the game itself: its main component (T357/BauCuaMain5998.js), its director (T357/Director5998.js, which keeps the phase and
    // the round number) and the layer that bets (T358/UserBetBtnLayerController5998.js).
    main() { return this.live('BauCuaMain5998'); },
    table() {
      const m = this.main();
      if (!m) return null;
      const d = m.director || null;
      return {
        joined: Boolean(d && d.isJoinGameSucccess),
        phase: d ? d._currentState : null,
        gn: d ? d._curGameNum : null,
        mine: typeof m.getTotalCoinBetted === 'function' ? m.getTotalCoinBetted() : null,
        chips: m.coinLayerController && m.coinLayerController.listCoin ? m.coinLayerController.listCoin.length : null,
        shown: this.seen(m.node),
        // The reveal ran to its end: showNanResult sets this (T358/ResultLayerController5998.js:103-117), and it is reached from
        // BauCuaMain5998.resetResult AFTER showResult - the call that throws when `gn` is a number, which also leaves the clock
        // running (T357/BauCuaMain5998.js:355-375, T360/StaticPopupController5998.js:107).
        revealed: m.resultLayerController ? Boolean(m.resultLayerController.isShowNanResult) : null,
        // What the client wrote under the bowl: the very text the frame's `gn` carried (BGL:21-24; its own default is "#1333").
        matchId: m.backGroundLayerController && m.backGroundLayerController.gameNumber
          ? m.backGroundLayerController.gameNumber.getComponent(cc.Label).string : null,
      };
    },
    // One cell bet as the client bets it: the value waiting on the cell, then the confirm the touch would send
    // (UserBetBtnLayerController5998.bettingFn: setBettingValue then confirmBetting).
    bet(index, amount) {
      const b = this.live('UserBetBtnLayerController5998');
      if (!b) return 'no bet layer';
      if (!b.isCanBet) return 'the layer refuses bets just now';
      b.setBettingValue(index, amount);
      return b.confirmBetting() ? 'sent' : 'the client refused it';
    },
    // The game's own top (T360/TopPopupController5998.js), by the button that opens it: a node with touch handlers, no cc.Button
    // (T358/FunctionLayerController5998.js:23-31). Pressed again it closes.
    pressTop() {
      const f = this.live('FunctionLayerController5998');
      const button = f && f.node.getChildByName('TopBtn');
      if (!button || !this.seen(button)) return false;
      f._onclickBet({ currentTarget: button });
      return true;
    },
    top() {
      const t = this.live('TopPopupController5998');
      if (!t || !this.seen(t.node)) return null;
      const text = (row, name) => { const n = row.getChildByName(name); const l = n && n.active && n.getComponent(cc.Label); return l ? l.string : ''; };
      return t.node.getChildByName('TopScrollView').getChildByName('view').getChildByName('content').children
        .map((row) => ({ rank: text(row, 'RankTxt'), name: text(row, 'NickNameTxt'), won: text(row, 'CoinTxt') }));
    },
    // The mini game's own close: FunctionLayerController5998's exit calls hideMiniGame() when the lobby holds it.
    leave() {
      const m = this.main();
      if (!m) return 'no game';
      if (typeof window.hideMiniGame === 'function') { window.hideMiniGame(); return 'hidden'; }
      m.leaveGame();
      return 'left';
    },
  };
  window.__bcm = h;
  const warn = (hook, payload) => { try { window[hook](payload); } catch (e) { /* the page is closing */ } };
  document.addEventListener('securitypolicyviolation', (e) => warn('__bcmCsp', { directive: e.effectiveDirective, blocked: String(e.blockedURI).slice(0, 200) }));
  const fail = (window.cc && cc._throw) || null;
  if (fail) cc._throw = function (error) { warn('__bcmThrown', String(error && error.stack ? error.stack : error).slice(0, 400)); return fail.apply(this, arguments); };
}

// ------------------------------------------------------------------------------------------------ the recorder
class StepFailed extends Error {}
const rec = {
  startedAt: Date.now(), steps: [], frames: [], cc30: [], decodeErrors: [], csp: [], pageErrors: [], thrown: [],
  foreign: [], httpErrors: [], rest: [], sockets: [],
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
    return { type: Array.isArray(frame) ? frame[0] : null, cmd: body && typeof body.cmd === 'number' ? body.cmd : null, body };
  } catch {
    return { text: '(not JSON)' };
  }
}
const redact = (value) => {
  if (Array.isArray(value)) return value.map(redact);
  if (value && typeof value === 'object') {
    return Object.fromEntries(Object.entries(value).map(([k, v]) => [k, k === 'token' || k === 'tkn' ? '…' : redact(v)]));
  }
  return value;
};
async function attach(context, page) {
  context.on('request', (request) => {
    const url = new URL(request.url());
    if (['http:', 'https:', 'ws:', 'wss:'].includes(url.protocol) && url.host !== cfg.host) rec.foreign.push({ atMs: rec.now(), url: `${url.origin}${url.pathname}` });
  });
  context.on('response', (response) => {
    const url = new URL(response.url());
    if (url.host !== cfg.host) return;
    if (response.status() >= 500) rec.httpErrors.push({ atMs: rec.now(), path: url.pathname, status: response.status() });
    if (url.pathname.startsWith('/api/') || CC30_REST.some((p) => url.pathname === p)) {
      rec.rest.push({ atMs: rec.now(), path: url.pathname, query: url.search.slice(0, 160), http: response.status() });
    }
  });
  context.on('weberror', (e) => {
    const stack = String(e.error().stack ?? `${e.error().name}: ${e.error().message}`);
    rec.pageErrors.push({ atMs: rec.now(), text: stack.split('\n').slice(0, 3).join(' | ').slice(0, 400), where: stack.split('\n').filter((l) => /^\s+at /.test(l)).slice(0, 4).join(' | ').slice(0, 600) });
  });
  await context.exposeBinding('__bcmThrown', (_, text) => rec.thrown.push({ atMs: rec.now(), text }));
  await context.exposeBinding('__bcmCsp', (_, v) => rec.csp.push({ atMs: rec.now(), ...v }));
  await context.addInitScript(installHelpers);
  page.on('websocket', (ws) => {
    const url = new URL(ws.url());
    rec.sockets.push({ atMs: rec.now(), path: url.pathname, host: url.host });
    if (url.pathname === '/socket.io/') {
      const decoder = createCc30Decoder();
      const hear = (direction) => (frame) => {
        for (const decoded of decoder.push(direction, frame.payload)) {
          if (decoded.kind === 'error') { rec.decodeErrors.push({ atMs: rec.now(), ...decoded }); continue; }
          if (decoded.kind !== 'message') continue;
          rec.cc30.push({ atMs: rec.now(), direction, ev: decoded.ev, ch: decoded.ch ?? null, namespace: decoded.namespace, data: redact(decoded.data) });
        }
      };
      ws.on('framesent', hear('out'));
      ws.on('framereceived', hear('in'));
      return;
    }
    ws.on('framesent', (f) => rec.frames.push({ atMs: rec.now(), socket: url.pathname, direction: 'sent', ...parseFrame(f.payload) }));
    ws.on('framereceived', (f) => rec.frames.push({ atMs: rec.now(), socket: url.pathname, direction: 'received', ...parseFrame(f.payload) }));
  });
  page.on('dialog', (d) => d.dismiss().catch(() => {}));
}
const cc30 = (direction, ev, from = 0) => rec.cc30.filter((m, i) => i >= from && m.direction === direction && m.ev === ev);
const ev = (page, fn, arg) => page.evaluate(fn, arg);
const table = (page) => ev(page, () => window.__bcm.table());
// The body of a table frame of the presence channel (§4.2: the body is nested twice under the service id).
const bodyOf = (message) => (message && message.data && message.data[SERVICE] ? message.data[SERVICE].data ?? message.data[SERVICE] : null);

// ------------------------------------------------------------------------------------------------ the steps
async function logIn(page) {
  await page.goto(cfg.base);
  let lastPress = 0;
  const presses = [];
  const popup = await until(async () => {
    const s = await ev(page, () => (window.__bcm ? { ...window.__bcm.state(), token: window.__bcm.captchaToken() } : null)).catch(() => null);
    if (s?.loginSeen && s.token) return s;
    if (s && Date.now() - lastPress > 5_000) {
      const tried = await ev(page, () => window.__bcm.pressLogin()).catch(() => null);
      if (tried?.pressed) { presses.push({ auth: tried.auth }); lastPress = Date.now(); }
    }
    return null;
  }, 150_000, 250);
  rec.step('boot: the login popup with a captcha', Boolean(popup), { presses });
  await page.waitForTimeout(1_200);
  const token = await ev(page, () => window.__bcm.captchaToken());
  const pressed = await ev(page, ([u, p, c]) => window.__bcm.logIn(u, p, c), [cfg.username, cfg.password, answerOf(token)]);
  const before = gold();
  const lobby = await until(async () => {
    const s = await ev(page, () => window.__bcm.state()).catch(() => null);
    return s?.loggedIn && s.labels.some((l) => digits(l) === before) ? s : null;
  }, 60_000);
  rec.step('logged in: the lobby, its label the ledger\'s balance', pressed === 'pressed' && Boolean(lobby), { labels: lobby?.labels ?? null, ledger: before });
  const closed = await until(() => ev(page, () => window.__bcm.pressAt('Canvas/MiniGameNode/PopupNode/PopupWarningPhishing/popup/full/btnClose')).then((r) => r === 'pressed'), 10_000, 500);
  console.log(`NOTE the phishing warning ${closed ? 'closed' : 'did not show'}`);
  await page.waitForTimeout(1_000);
  return before;
}

// One round played whole: an operator's set result, a bet on Bầu while it takes bets, and the settlement.
// `expectedMultiple` is what one coin on Bầu comes back as (§5: three alike pay 4, none pays 0).
//
// The set result is read at the CLOSE of the round that is open when it is written (BauCuaRoundStore.cs:402-420, "finalised HERE
// at the close"), so the bet has to go into that very round — genb-baucuabonus-flow writes it the same way. A round that closes
// in the moment between the write and the bet takes the result with it and leaves the bet in the next, natural round; that is a
// race of the clock, not a fault, so the whole round is played again, up to three times.
async function playRound(page, setGate, expectedMultiple, label) {
  let last = { label, inserted: null, betting: null };
  for (let attempt = 1; attempt <= 3; attempt++) {
    const round = await until(async () => { const t = await table(page); return t?.phase === PHASE.betting ? t : null; }, 90_000);
    if (!round) return { ...last, attempt };
    const inserted = setResult(setGate);
    const from = rec.cc30.length;
    const ledgerBefore = gold();
    const sent = await ev(page, ([i, a]) => window.__bcm.bet(i, a), [GOURD.index, STAKE]);
    const request = await until(() => cc30('out', BET_REQUEST, from)[0], 20_000);
    const mine = await until(async () => { const t = await table(page); return t && t.mine >= STAKE ? t : null; }, 20_000);
    const gn = digitsOfGn(round.gn);
    const inTheBooks = await until(() => (staked(gn) === STAKE ? true : null), 20_000);
    const finished = await until(() => (roundOf(gn)?.status === SETTLED ? roundOf(gn) : null), 120_000, 500);
    // The reveal of THIS round, watched on the client: `revealed` turns true only once showNanResult ran, so a frame the client
    // threw on (a numeric `gn`) leaves it false and the clock running. The thrown errors are read with it, below.
    const revealed = await until(async () => { const t = await table(page); return t?.revealed ? t : null; }, 30_000, 250);
    last = {
      label, attempt, inserted, gn: round.gn, digits: gn, matchId: round.matchId, sent, request: request?.data ?? null,
      mine: mine?.mine ?? null, revealed: Boolean(revealed), thrown: rec.thrown.length, tookTheResult: appliedTo(gn),
      inTheBooks: Boolean(inTheBooks), round: finished, ledgerBefore, ledgerAfter: gold(),
      due: STAKE * expectedMultiple,
    };
    if (last.tookTheResult) return last;
    console.log(`NOTE ${label}: round ${round.gn} closed before the bet, so an earlier round took the set result; playing it again`);
  }
  return last;
}

async function main() {
  const switched = worker(['game-switch', String(GAME), 'open', '--by', 'e2e-baucuamini', '--note', 'genb-baucuamini-flow']);
  rec.step('4012\'s switch opened on this run\'s database', switched.length > 0, { switched: switched.slice(0, 200) });

  // The site's name is the portal's, the address the run's own edge: the browser is told to map one to the other, as every gen B flow
  // does (e2e/genb-witcher-flow.mjs).
  const browser = await chromium.launch({
    headless: env.E2E_HEADED !== '1',
    executablePath: env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    args: cfg.siteAddress.hostname === new URL(cfg.base).hostname ? [] : [`--host-resolver-rules=MAP ${new URL(cfg.base).hostname} ${cfg.siteAddress.hostname}`],
  });
  try {
    const context = await browser.newContext({ ...devices['Pixel 7 landscape'], ignoreHTTPSErrors: true });
    const page = await context.newPage();
    rec.page = page;
    await attach(context, page);
    const startedWith = await logIn(page);

    // 2. The tile.
    const from = rec.cc30.length;
    const opened = await ev(page, (id) => window.__bcm.openGame(id), TILE);
    // The client's own flag first, then the frame behind it: `isJoinGameSucccess` turns true only once client-join-game-result
    // arrived, so reading the recorded frame after it needs no race. The budget is for the bundle, not the server - a cold
    // ktek_rng_5998 took 95 s to load on go88 while hitclub's run shared the machine, where the answer itself came in 136 ms.
    const shown = await until(async () => { const t = await table(page); return t?.joined ? t : null; }, 240_000, 500);
    const joined = await until(() => cc30('in', JOIN_RESULT, from)[0], 20_000);
    const body = joined ? (joined.data?.[SERVICE] ?? joined.data) : null;
    await page.screenshot({ path: path.join(cfg.artifacts, `baucuamini-${cfg.portal}-table.png`) });
    rec.step(`the tile ${TILE}: the mini game over the lobby, ${JOIN_REQUEST} answered with the server's chip ladder and the player's wallet`,
      Boolean(joined) && Boolean(shown) && typeof body?.rob === 'string' && body.rob.split(',').length > 0,
      { opened, rob: body?.rob ?? null, jackpot: joined?.data?.jackpot ?? null, table: shown });

    // 3. A round the operator set to three Bầu: 10,000 on Bầu comes back fourfold.
    const won = await playRound(page, GOURD.gate, 4, 'three Bầu');
    rec.step(`a round set to three ${GOURD.name}: ${STAKE} on ${GOURD.name} through the client's own bet, the books holding it, and the settlement paying it back fourfold`,
      won.sent === 'sent' && Boolean(won.request) && won.mine >= STAKE && won.inTheBooks && won.tookTheResult
      && won.round?.stake === STAKE && won.round?.returned === won.due
      && won.round?.dice.every((d) => d === GOURD.gate) && won.ledgerAfter === won.ledgerBefore - STAKE + won.due,
      won);

    // 4. A round the operator set to three Nai: the same bet loses it all.
    const lost = await playRound(page, DEER.gate, 0, 'three Nai');
    rec.step(`a round set to three ${DEER.name}: the same ${STAKE} on ${GOURD.name} comes back with nothing, and the ledger agrees`,
      lost.sent === 'sent' && lost.tookTheResult && lost.round?.stake === STAKE && lost.round?.returned === 0
      && lost.round?.dice.every((d) => d === DEER.gate) && lost.ledgerAfter === lost.ledgerBefore - STAKE,
      lost);

    // Every round of this game carries a lucky number (V910): the two the run played do.
    rec.step('every round the run played carries its lucky number (V910)',
      won.round?.ticket >= 0 && won.round?.ticket <= 999_999 && lost.round?.ticket >= 0 && lost.round?.ticket <= 999_999,
      { won: won.round?.ticket ?? null, lost: lost.round?.ticket ?? null });

    // The reveal itself ran, and nothing threw while it did. The round's number goes on the wire as TEXT, "#" and all: the client
    // puts `gn` straight into InfoMyResultMatch.matchId (T358/BackGroundLayerController5998.js:21-24) and the statistics popup
    // calls matchId.replace("#", "") on it (T360/StaticPopupController5998.js:107), so a bare number throws inside showResult -
    // and then stopClock, the next timer and showNanResult never run (T357/BauCuaMain5998.js:355-375). The run of 2026-12-27
    // missed this because it stopped before the first reveal, on the set result the check constraint refused.
    rec.step('the reveal of both rounds ran whole, nothing thrown, and the round\'s number reached the client as text',
      won.revealed && lost.revealed && won.thrown === 0 && lost.thrown === 0
      && /^#[0-9]+$/.test(String(won.gn)) && /^#[0-9]+$/.test(String(lost.gn))
      && won.matchId === won.gn && lost.matchId === lost.gn,
      {
        revealed: { won: won.revealed, lost: lost.revealed }, thrown: rec.thrown.slice(0, 3),
        gn: { won: won.gn, lost: lost.gn }, matchId: { won: won.matchId, lost: lost.matchId },
      });

    // 5. Out of the mini game and back in: the table's snapshot carries the running round and the cells held in it.
    const betting = await until(async () => { const t = await table(page); return t?.phase === PHASE.betting ? t : null; }, 90_000);
    const betAgain = await ev(page, ([i, a]) => window.__bcm.bet(i, a), [GOURD.index, STAKE]);
    const held = await until(async () => { const t = await table(page); return t && t.mine >= STAKE ? t : null; }, 20_000);
    const left = await ev(page, () => window.__bcm.leave());
    await page.waitForTimeout(1_500);
    const back = rec.cc30.length;
    const again = await ev(page, (id) => window.__bcm.openGame(id), TILE);
    const rejoined = await until(() => cc30('in', JOIN_RESULT, back)[0], 60_000);
    const mineAgain = await until(async () => { const t = await table(page); return t?.joined && t.mine >= STAKE ? t : null; }, 30_000);
    await page.screenshot({ path: path.join(cfg.artifacts, `baucuamini-${cfg.portal}-again.png`) });
    rec.step('out of the mini game and in again mid-round: the snapshot carries the running round and the cells the player holds in it',
      betAgain === 'sent' && Boolean(held) && Boolean(rejoined) && Boolean(mineAgain)
      && mineAgain.gn === betting.gn,
      { betAgain, left, again, gn: betting?.gn ?? null, back: mineAgain });

    // That third round's own stake left the wallet the moment it was laid, but comes back only at its settlement: the books below
    // read settled rounds alone, so wait for it before counting them.
    const third = betting ? digitsOfGn(betting.gn) : null;
    const settled = third ? await until(() => (roundOf(third)?.status === SETTLED ? roundOf(third) : null), 150_000, 500) : null;
    rec.step('the round the player came back into settles too', Boolean(settled), { gn: betting?.gn ?? null, round: settled });

    // 6. The game's own top. Its people go by the bot settings the migrations wrote, in force a minute and a half after them.
    const inForce = await until(() => query('SELECT now() >= max(effective_at) FROM game.bot_settings_version') === 't', 150_000, 2_000);
    const answering = page.waitForResponse((r) => new URL(r.url()).pathname === '/action/5998/getTopWinnersInfo', { timeout: 20_000 }).catch(() => null);
    const pressedTop = await ev(page, () => window.__bcm.pressTop());
    const winners = (await (await answering)?.json().catch(() => null))?.data?.winners ?? [];
    // The client cuts a name at 15 letters to its first 11 and three dots, and draws no number for the first three (their icon says it).
    const drawnTop = await until(async () => { const rows = await ev(page, () => window.__bcm.top()); return rows?.length ? rows : null; }, 15_000);
    await page.waitForTimeout(800);
    await page.screenshot({ path: path.join(cfg.artifacts, `baucuamini-${cfg.portal}-top.png`) });
    const amounts = winners.map((w) => Number(w.winAmount));
    rec.step('the game\'s own top, by its own button: ten people, none twice, the most first, drawn as sent',
      Boolean(inForce) && pressedTop === true && winners.length === 10 && new Set(winners.map((w) => w.displayName)).size === 10
      && amounts.every((amount, i) => amount > 0 && (i === 0 || amount <= amounts[i - 1]))
      && drawnTop?.length === 10 && drawnTop.every((row, i) => row.name !== '' && row.won !== '' && winners[i].displayName.trim().startsWith(row.name.slice(0, 8))
        && row.rank === (i < 3 ? '' : String(i + 1))),
      { inForce: Boolean(inForce), pressed: pressedTop, sent: winners.length, first: winners[0] ?? null, last: winners.at(-1) ?? null, drawn: drawnTop?.length ?? null, rows: drawnTop?.slice(0, 4) ?? null });
    await ev(page, () => window.__bcm.pressTop());

    // 7. The money.
    const { stake, returned } = books();
    const pending = pendingResults();
    rec.step('the money: every Bầu Cua transaction sums to zero, the books\' settled rounds of this player = the ledger, and no set result is left over',
      unbalanced() === 0 && pending === 0 && gold() === startedWith - stake + returned,
      { unbalanced: unbalanced(), pendingResults: pending, startedWith, stake, returned, ledger: gold() });
  } finally {
    await browser.close();
  }
}

let ok = true;
try {
  await main();
} catch (error) {
  ok = false;
  await rec.page?.screenshot({ path: path.join(cfg.artifacts, `baucuamini-${cfg.portal}-failed.png`) }).catch(() => {});
  if (!(error instanceof StepFailed)) console.log(`FAIL the flow stopped: ${String(error?.stack ?? error).slice(0, 800)}`);
}
const sockets = [...new Set(rec.sockets.map((s) => s.host))];
const checks = [
  ['no CSP violation', rec.csp.length === 0, rec.csp.slice(0, 5)],
  ['no uncaught error', rec.pageErrors.length === 0 && rec.thrown.length === 0, [...rec.pageErrors, ...rec.thrown].slice(0, 5)],
  ['no request to another origin', rec.foreign.length === 0, rec.foreign.slice(0, 5)],
  ['no HTTP 5xx', rec.httpErrors.length === 0, rec.httpErrors.slice(0, 5)],
  ['every REST answer HTTP 200', rec.rest.every((r) => r.http === 200), rec.rest.filter((r) => r.http !== 200).slice(0, 5)],
  ['every socket on the site', sockets.every((h) => h === cfg.host), sockets],
  ['every cc30 frame read', rec.decodeErrors.length === 0, rec.decodeErrors.slice(0, 5)],
];
for (const [name, passed, detail] of checks) {
  console.log(`${passed ? 'PASS' : 'FAIL'} ${name}${passed ? '' : ` — ${JSON.stringify(detail)}`}`);
  rec.steps.push({ name, ok: passed, detail: passed ? null : detail });
  ok = ok && passed;
}
const { page: _page, frames, cc30: messages, ...kept } = rec;
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-baucuamini-flow.json`), JSON.stringify({
  portal: cfg.portal, ok, clientCommit: cfg.clientCommit, ...kept, cc30: messages,
}, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-baucuamini-flow`);
process.exit(ok ? 0 : 1);
