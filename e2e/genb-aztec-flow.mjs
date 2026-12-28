#!/usr/bin/env node
// Kho Báu Aztec (the lobby's tile gp-slot-aztec, the game 635 in the books; docs/cong/go88/HOP-DONG-AZTEC.md) through a gen B
// portal's client: the patched web build, on the site e2e/genb-local.mjs makes (phase aztec-flow), in a phone's Chromium held
// landscape, driven through the client's own components (a button pressed by emitting its node's TOUCH_START and TOUCH_END, which
// is the only way the client's own gate on a press is walked: C6_AZTEC_ButtonController.onTouchStart drops a press while the
// button is not interactable). The ONE phase that walks the C6 door: plain REST under /c6/slots/* and a Centrifuge socket at
// /c6/connection/ws, neither of which any other game of the dòng speaks.
//   1. 635's switch opened on this run's database (the worker's game-switch), and the books hold NO pool row for it; logged in
//      through the login popup (the captcha's answer read from the test database); the lobby's balance = the ledger's
//   2. the tile gp-slot-aztec: the bundle c6_aztec and the scene C6_AZTEC_Game; the socket up ON THE SITE with connect (uid,
//      avatar, main_balance) and subscribe to the player's own channel; GET /c6/slots/game-info answered with the ladder of ten,
//      base_bet 10,000 and a WHOLE last_state (the client throws on one without reel_layout); the wallet label = the ledger
//   3. a paid spin that pays nothing, as an operator orders it: POST /c6/slots/spin {spin_id, bet_type:0, feature_buy:0,
//      bet_amount:10000} answered with spin_type 1 and total_win 0, the session in the books, the ledger = before − 10,000
//   4. a spin that CASCADES: the server's next_spin_type 4, the client asking for the step with next_spin_id, every step's
//      current_balance its own, and the money of every step in the books
//   5. the free round, ordered: the spin opens it (free_spin_state.total_spins 10) and the player LEAVES in the middle - back to
//      the lobby, in through the tile again, and game-info's last_state carries the open session so the client plays the rest out
//   6. the feature buy: the popup prices the round at 50 × the bet, the request is feature_buy 1, and the books take 50 × the bet
//   7. a lost answer said again under the SAME spin_id (the client's own retry, 10 times 2 s apart - AC:311, :430): the answer is
//      the step already written, no second session, no second charge
//   8. an empty wallet: the gold moved to safe (the worker's e2e-transfer), the spin refused 1002, nothing written
//   9. the bet history popup (/c6/slots/tickets): its rows are the books' sessions, the free round's row carrying its free dot; a
//      row opened (/c6/slots/tickets/<id>) with every step of it
//  10. out through the back button: the lobby again, the balance label = the ledger
//  11. the money: every transaction of the family (reference kind 25) sums to zero, and the ledger = the grant − every total bet
//      + every win
// 🔴 Every step demands NO "[C6_AZTEC] Skip" line: that is the client saying a frame did not reconcile against the board it
// holds (AD reconcileGridWithPreviousSpin), which is a server that sent the wrong positions_to_be_replaced or extra_box_before,
// and the player sees symbols jump. No CSP violation, no uncaught error, no request to another origin, no HTTP 5xx, every socket
// on the site.
// The SECOND phase of this script, aztec-soak (E2E_AZTEC_SOAK=1), is the long play at the foot of the file: the same door and
// the same helpers, sixty rounds in a row with no order of an operator's anywhere.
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
  console.error('genb-aztec-flow.mjs is run by e2e/genb-local.mjs');
  process.exit(2);
}
cfg.host = new URL(cfg.base).host;
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
cfg.clientCommit = env.E2E_CLIENT_COMMIT ?? '';

const GAME = 635;
const TILE = 'gp-slot-aztec';
const SERVICE = 'gps_aztec';
const SCENE = 'C6_AZTEC_Game';
const BUNDLE = 'c6-aztec';

// AztecGame: the ladder of ten plain bets (coins × 20), the fourth of them the default, and the buy at fifty.
const LADDER = [1_000, 2_000, 5_000, 10_000, 20_000, 50_000, 100_000, 200_000, 500_000, 1_000_000];
const BET = 10_000;
const BUY_PRICE = 50;
const BUY = BET * BUY_PRICE;
const FREE_SPINS = 10;          // AztecOdds.FreeSpins

// AztecSpinTypes, as the client reads them (AD fromAbbrev).
const SPIN = { normal: 1, cascade: 4, free: 21, freeCascade: 22 };
const ORDER = { freeGame: 1, nothing: 2 };

const REST = { info: '/c6/slots/game-info', spin: '/c6/slots/spin', tickets: '/c6/slots/tickets' };
const WS = '/c6/connection/ws';

// ------------------------------------------------------------------------------------------------ the books
function query(statement) {
  const run = spawnSync(cfg.psql, [cfg.pg, '-At', '-c', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql (${run.status}): ${run.stderr}`);
  return run.stdout.trim();
}
const playerId = query(`SELECT id FROM identity.player WHERE username = '${cfg.username}'`);
if (!/^[0-9]+$/.test(playerId)) throw new Error(`no player ${cfg.username}`);

const gold = () => Number(query(`SELECT balance FROM ledger.account WHERE owner_id = ${playerId} AND kind = 1`));
// 🔴 The wallet AND one session's winnings in ONE statement. A bought round opens already paying -- the client asks for its free
// spins the moment the round is up, and each spin credits its win and raises the row's won in the SAME ledger transaction
// (Cc30SlotSessionStore MoveSessionAsync runs inside PostWithinLockedAsync). Two reads of that moving pair are a race no wait
// settles; e2e/genb-khunglong-flow.mjs failed on exactly that.
const goldWith = (publicId) => {
  const [balance, won] = query(
    `SELECT (SELECT balance FROM ledger.account WHERE owner_id = ${playerId} AND kind = 1),
            coalesce((SELECT won FROM game.cc30_slot_session WHERE public_id = '${publicId}'), 0)`).split('|').map(Number);
  return { balance, won };
};
// This version keeps no pool at all (V1105 writes none on purpose): nought is what every reader of them must see.
const poolCount = () => Number(query(`SELECT count(*) FROM game.cc30_slot_pool WHERE game_id = ${GAME}`));
// An order of this player still waiting (status 1).
const ordersWaiting = () => Number(query(
  `SELECT count(*) FROM game.cc30_slot_force WHERE game_id = ${GAME} AND player_id = ${playerId} AND status = 1`));
// Every order ever laid for this player, whatever became of it: the long play demands nought of them.
const ordersLaid = () => Number(query(
  `SELECT count(*) FROM game.cc30_slot_force WHERE game_id = ${GAME} AND player_id = ${playerId}`));
// An operator's order for the player's next paid spin (game.cc30_slot_force, as the admin's page writes it).
const order = (kind) => query(
  `INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by)`
  + ` VALUES (${GAME}, ${playerId}, ${kind}, NULL, 'e2e-aztec')`);
// The session the client is playing, as the books hold it.
const sessionOf = (publicId) => {
  const row = query(
    `SELECT id, total_bet, won, status, version, coalesce(next_command::text, ''), extra_level`
    + ` FROM game.cc30_slot_session WHERE public_id = '${publicId}'`);
  if (!row) return null;
  const [id, totalBet, won, status, version, next, extra] = row.split('|');
  return {
    id: Number(id), totalBet: Number(totalBet), won: Number(won), status: Number(status),
    version: Number(version), next, extraLevel: Number(extra),
  };
};
// The id of the player's newest session of the game: what the opening spin_id of the next one is built from (AztecIds.Open).
const lastSessionId = () => Number(query(
  `SELECT coalesce(max(id), 0) FROM game.cc30_slot_session WHERE player_id = ${playerId} AND game_id = ${GAME}`));
const sessionsPlayed = () => Number(query(
  `SELECT count(*) FROM game.cc30_slot_session WHERE player_id = ${playerId} AND game_id = ${GAME}`));
const stepsOf = (publicId) => Number(query(
  `SELECT count(*) FROM game.cc30_slot_step s JOIN game.cc30_slot_session n ON n.id = s.session_id`
  + ` WHERE n.public_id = '${publicId}'`));
// The newest sessions of this player, newest first: what the history's first page must list.
const newestSessions = (count) => query(
  `SELECT string_agg(public_id::text, ',' ORDER BY id DESC) FROM
     (SELECT id, public_id FROM game.cc30_slot_session WHERE player_id = ${playerId} AND game_id = ${GAME} ORDER BY id DESC LIMIT ${count}) AS newest`);
// The whole run's money, from the books alone.
const books = () => {
  const [bet, won] = query(
    `SELECT coalesce(sum(total_bet), 0)::bigint, coalesce(sum(won), 0)::bigint`
    + ` FROM game.cc30_slot_session WHERE player_id = ${playerId} AND game_id = ${GAME}`).split('|').map(Number);
  return { bet, won };
};
// 🔴 Every transaction of the family sums to zero (CLAUDE.md §3.2 rule 7). A version with no pool still has a house account on
// the other side of every coin.
const unbalanced = () => Number(query(
  `SELECT count(*) FROM (SELECT t.id FROM ledger.transaction AS t JOIN ledger.entry AS e ON e.transaction_id = t.id
     WHERE t.reference_kind = 25 GROUP BY t.id HAVING sum(e.amount) <> 0) AS x`));
const answerOf = (token) => query(
  `SELECT answer FROM identity.captcha WHERE token_hash = '\\x${crypto.createHash('sha256').update(token, 'utf8').digest('hex')}'::bytea AND used_at IS NULL`);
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
    const got = await check();
    if (got) return got;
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
      let n = node;
      for (; n && n !== s; n = n.parent) if (n.opacity === 0 || n.scaleX === 0 || n.scaleY === 0) return false;
      return n === s; // a node left over from a scene already unloaded never reaches the live one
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
    labelAt(path) {
      const n = this.nodeAt(path);
      const l = n && n.getComponent(cc.Label);
      return l ? l.string : null;
    },
    shownAt(path) { return this.seen(this.nodeAt(path)); },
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
    // What cc.Button does when a tap ends on it: its prefab's clickEvents, then 'click' on its node. The lobby's buttons.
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
    openGame(id) {
      const tile = this.buttonWith('onClickIConGame', id);
      if (tile) return this.press(tile) ? 'tile pressed' : 'the tile cannot be pressed';
      const gp = this.manager('GamePlayManager');
      if (gp && gp.dataLobby && typeof gp.dataLobby.onClickIConGame === 'function') {
        gp.dataLobby.onClickIConGame(null, id);
        return 'opened as a banner opens it (no tile on screen)';
      }
      return 'no tile';
    },
    state() {
      const gp = this.manager('GamePlayManager');
      const headers = this.all('HeaderUi').filter((x) => x.enabledInHierarchy && x.moneyUserLb && this.seen(x.moneyUserLb.node));
      const login = this.all('PopupDangNhap').find((x) => x.enabledInHierarchy && this.seen(x.node));
      return {
        loggedIn: Boolean(gp && gp.token), labels: headers.map((x) => x.moneyUserLb.string),
        loginSeen: Boolean(login), lobby: Boolean(this.live('LobbyViewController')),
      };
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

    // ---- Kho Báu Aztec's own scene. Nothing here is found by a node path: every component of this game carries its @ccclass
    // name, so the board, the hud and each button are found by class and the scene's tree may be rearranged without this going
    // blind. The buttons are NOT cc.Buttons with clickEvents: C6_AZTEC_ButtonController listens on its node's TOUCH_START and
    // TOUCH_END (BC:26-32) and drops a press that arrives while the button is not interactable (BC:68-82), so a press here is
    // those two events on that node - the client's own gate walked, not gone round.
    game() { const c = this.cls('C6_AZTEC_GameManager'); return (c && c.instance) || null; },
    tap(controller) {
      if (!controller || !controller.isValid || !controller.enabledInHierarchy) return 'no button';
      const node = controller.button ? controller.button.node : controller.node;
      if (!this.seen(node)) return 'not shown';
      if (!controller.interactable) return 'not interactable';
      // 🔴 The node carries a cc.Button of its own as well (BC.onLoad adds one if the prefab has none), and cc.Button's
      // _onTouchBegan / _onTouchEnded call stopPropagation on what they are given: a bare emit with no event throws.
      const touch = { stopPropagation() {}, stopPropagationImmediate() {}, target: node, currentTarget: node, bubbles: false };
      node.emit(cc.Node.EventType.TOUCH_START, touch);
      node.emit(cc.Node.EventType.TOUCH_END, touch);
      return 'pressed';
    },
    tapClass(name) { return this.tap(this.live(name)); },
    // Whether a button of the game would take a press, WITHOUT pressing it: a probe in a wait must press nothing.
    // How a player leaves a popup: its own close button (PB:17-27). A popup the minifier left without a class name is closed
    // through the manager instead -- the very path that button takes anyway (PB:159-166).
    closePopup(name) {
      const popup = this.live(name);
      if (popup && popup.closeButton && this.press(popup.closeButton)) return 'pressed';
      const game = this.game();
      if (game && game.popups && typeof game.popups.closeTop === 'function') {
        game.popups.closeTop();
        return 'closed through the manager';
      }
      return popup ? 'no button' : 'no popup';
    },
    pressable(name) {
      const c = this.live(name);
      if (!c || !c.isValid || !c.enabledInHierarchy || !c.interactable) return false;
      return this.seen(c.button ? c.button.node : c.node);
    },
    // The buy popup's own start button, which prices the round itself at 50 × the bet (SR startFeature).
    buy() {
      const popup = this.live('C6_AZTEC_PopupFeatureBuy');
      if (!popup) return { open: false };
      return {
        open: true,
        price: popup.amountLabel && popup.amountLabel.label ? popup.amountLabel.label.string : null,
        startable: Boolean(popup.startButton && popup.startButton.interactable),
      };
    },
    // The same call again, under the SAME spin_id, sent with the client's own token and headers. 🔴 The token is read inside the
    // page and never comes out of it: what comes back is the step alone.
    replaySpin(spinId, betAmount, featureBuy) {
      const game = this.game();
      const settings = game && game.sessionSettings ? game.sessionSettings : null;
      if (!settings || !settings.token) return Promise.resolve({ error: 'no token' });
      return fetch(`${settings.baseUrl}/slots/spin`, {
        method: 'POST',
        headers: {
          'content-type': 'application/json',
          'x-token': settings.token,
          'x-game-id': 'gps_aztec',
          'x-currency': settings.currency || 'VND',
        },
        body: JSON.stringify({ spin_id: spinId, bet_type: 0, feature_buy: featureBuy, bet_amount: betAmount }),
      }).then((answer) => answer.json().then((body) => ({
        http: answer.status,
        info: body && body.data ? body.data.spin_info : null,
        failure: body && body.error ? body.error : null,
      })), (error) => ({ error: String(error && error.message ? error.message : error) }));
    },
    pressBuyStart() {
      const popup = this.live('C6_AZTEC_PopupFeatureBuy');
      return popup ? this.tap(popup.startButton) : 'no popup';
    },
    // Every toast the game pushed. 🔴 gameManager.toasts is the toast MANAGER, not a list: what a player was told is only
    // knowable by watching its push, which is wrapped here the first time the game is read.
    watchToasts(game) {
      const toasts = game ? game.toasts : null;
      if (!toasts || typeof toasts.push !== 'function' || toasts.__watched) return;
      const was = toasts.push.bind(toasts);
      window.__aztecToasts = window.__aztecToasts || [];
      toasts.push = function watched(item) {
        try { window.__aztecToasts.push(String(item && item.message)); } catch (e) { /* a toast is never worth a throw */ }
        return was(item);
      };
      toasts.__watched = true;
    },
    aztec() {
      const game = this.game();
      if (!game) return null;
      this.watchToasts(game);
      const balance = this.live('C6_AZTEC_BalancePanel');
      const bet = this.live('C6_AZTEC_BetPanel');
      const win = this.live('C6_AZTEC_WinPanel');
      const multiplier = this.live('C6_AZTEC_MultiplierController');
      const spin = this.live('C6_AZTEC_SpinButtonController');
      const feature = this.live('C6_AZTEC_FeatureButtonController');
      const reels = this.live('C6_AZTEC_ReelGroupController');
      return {
        scene: game.currentScene ?? null,
        // The client's own account of itself: INIT until the first frame lands, IDLE when it has nothing left to play out.
        state: game.stateMachine ? game.stateMachine.state : null,
        mode: game.mode ?? null,
        balance: game.balance ?? null,
        bet: game.bet ?? null,
        betAmounts: Array.isArray(game.betAmounts) ? game.betAmounts.slice() : null,
        featureBuy: game.featureBuy ?? null,
        spinId: game.spinId ?? null,
        bundle: game.selectedBundleId ?? null,
        // The labels a player reads. The wallet's counter writes its label with no tween (CC:28-37), so what it holds now is
        // what the player sees now.
        walletLabel: balance && balance.balanceCounter && balance.balanceCounter.label ? balance.balanceCounter.label.string : null,
        winLabel: balance && balance.winCounter && balance.winCounter.label ? balance.winCounter.label.string : null,
        betLabel: bet && bet.betLabel ? bet.betLabel.string : null,
        multiplierLabel: multiplier && multiplier.amountLabel ? multiplier.amountLabel.string : null,
        winPanel: Boolean(win && win.isValid),
        reelsUp: Boolean(reels && reels.isValid),
        // Pressable means the client is ready for another spin: the controller's own gate, and nothing else.
        spinnable: Boolean(spin && spin.isValid && spin.interactable && this.seen(spin.button ? spin.button.node : spin.node)),
        buyable: Boolean(feature && feature.isValid && feature.interactable),
        toasts: (window.__aztecToasts || []).length,
        toastsSaid: (window.__aztecToasts || []).slice(-3),
      };
    },
  };
  window.__aztec = h;
  // A CSP violation never shows in the network log, and this client loads from data: and blob: besides.
  window.addEventListener('securitypolicyviolation', (e) => {
    if (window.__slotCsp) window.__slotCsp({ directive: e.effectiveDirective, blocked: String(e.blockedURI).slice(0, 200), line: e.lineNumber });
  });
  // The client's own throws: slotlib and the C6 core both catch and log rather than raise.
  const was = window.cc && cc._throw;
  if (was) {
    cc._throw = function caught(error) {
      if (window.__slotThrown) window.__slotThrown(String((error && error.stack) || error).slice(0, 400));
      return was.apply(this, arguments);
    };
  }
}

// ------------------------------------------------------------------------------------------------ the recorder
class StepFailed extends Error {}
const rec = {
  startedAt: Date.now(), steps: [], csp: [], pageErrors: [], thrown: [], foreign: [], httpErrors: [],
  calls: [], centrifuge: [], sockets: [], console: [], dropped: [],
  now() { return Date.now() - this.startedAt; },
  step(name, ok, detail) {
    this.steps.push({ name, ok, atMs: this.now(), detail: detail ?? null });
    console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail === undefined ? '' : ` — ${JSON.stringify(detail)}`}`);
    if (!ok) throw new StepFailed(name);
  },
};
// The token never kept, whatever carries it.
const redact = (value) => {
  if (Array.isArray(value)) return value.map(redact);
  if (value && typeof value === 'object') {
    return Object.fromEntries(Object.entries(value).map(([k, v]) => [k, k === 'token' || k === 'x-token' ? '…' : redact(v)]));
  }
  return value;
};
// A C6 frame is big (a board of 34 cells, its boxes and its wins): the board is kept, the rest of the step trimmed to what a
// check reads, so an artifact of a hundred steps stays readable.
const spinInfoOf = (body) => {
  const info = body && body.data && body.data.spin_info ? body.data.spin_info
    : (body && body.data && body.data.game && body.data.game.last_state ? body.data.game.last_state.spin_info : null);
  return info ?? null;
};
async function attach(context, page) {
  context.on('request', (request) => {
    const url = new URL(request.url());
    if (['http:', 'https:', 'ws:', 'wss:'].includes(url.protocol) && url.host !== cfg.host) {
      rec.foreign.push({ atMs: rec.now(), url: `${url.origin}${url.pathname}` });
    }
  });
  context.on('response', async (response) => {
    const url = new URL(response.url());
    if (url.host !== cfg.host) return;
    if (response.status() >= 500) rec.httpErrors.push({ atMs: rec.now(), path: url.pathname, status: response.status() });
    if (!url.pathname.startsWith('/c6/')) return;
    const request = response.request();
    let sent = null;
    try { sent = request.postData() ? JSON.parse(request.postData()) : null; } catch { sent = { raw: String(request.postData()).slice(0, 200) }; }
    let body = null;
    try { body = await response.json(); } catch { body = null; }
    rec.calls.push({
      atMs: rec.now(), path: url.pathname, query: url.search.slice(0, 160), method: request.method(), http: response.status(),
      gameId: request.headers()['x-game-id'] ?? null, currency: request.headers()['x-currency'] ?? null,
      hadToken: Boolean(request.headers()['x-token']),
      sent: redact(sent), error: body && body.error ? body.error : null, info: spinInfoOf(body),
      config: body && body.data && body.data.game && body.data.game.config ? body.data.game.config : null,
      user: body && body.data && body.data.user ? body.data.user : null,
      tickets: body && body.data && Array.isArray(body.data.items) ? body.data : null,
      ticket: body && body.data && Array.isArray(body.data.spins) ? body.data : null,
    });
  });
  context.on('weberror', (e) => {
    const stack = String(e.error().stack ?? `${e.error().name}: ${e.error().message}`);
    rec.pageErrors.push({ atMs: rec.now(), text: stack.split('\n').slice(0, 3).join(' | ').slice(0, 400) });
  });
  await context.exposeBinding('__slotThrown', (_, text) => rec.thrown.push({ atMs: rec.now(), text }));
  await context.exposeBinding('__slotCsp', (_, v) => rec.csp.push({ atMs: rec.now(), ...v }));
  await context.addInitScript(installHelpers);
  page.on('websocket', (ws) => {
    const url = new URL(ws.url());
    rec.sockets.push({ atMs: rec.now(), path: url.pathname, host: url.host });
    if (url.pathname !== WS) return;
    // 🔴 The Centrifuge JSON codec: several commands in ONE text frame, joined with "\n" in both directions (CF:2484-2496).
    const hear = (direction) => (frame) => {
      if (typeof frame.payload !== 'string') { rec.centrifuge.push({ atMs: rec.now(), direction, binary: true }); return; }
      for (const line of frame.payload.split('\n').map((l) => l.trim()).filter(Boolean)) {
        try {
          rec.centrifuge.push({ atMs: rec.now(), direction, frame: redact(JSON.parse(line)) });
        } catch {
          rec.centrifuge.push({ atMs: rec.now(), direction, text: line.slice(0, 200) });
        }
      }
    };
    ws.on('framesent', hear('out'));
    ws.on('framereceived', hear('in'));
  });
  page.on('dialog', (d) => d.dismiss().catch(() => {}));
  page.on('console', (message) => {
    if (rec.console.length >= 40_000) return;
    const text = message.text().replace(/%c/g, '').replace(/\s+/g, ' ').trim();
    if (text === '') return;
    rec.console.push({ atMs: rec.now(), type: message.type(), text: text.slice(0, 1_000) });
  });
}
const said = (from = 0, many = 60) => rec.console.filter((m, i) => i >= from).slice(-many).map((m) => `${m.atMs} ${m.type} ${m.text}`);
// 🔴 The one line that must never appear: the client saying a frame did not reconcile against the board it holds. Every one of
// the three (AD reconcileGridWithPreviousSpin) starts with this.
const skipped = () => rec.console.filter((m) => m.text.includes('[C6_AZTEC] Skip'));
const calls = (path, from = 0) => rec.calls.filter((c, i) => i >= from && c.path === path);
const spins = (from = 0) => calls(REST.spin, from);
const ev = (page, fn, arg) => page.evaluate(fn, arg);
const look = (page) => ev(page, () => window.__aztec.aztec());
// The client settled: it has drawn everything the last frame told it to and will take another press.
const settled = (page, timeoutMs = 90_000) => until(async () => {
  const s = await look(page).catch(() => null);
  return s && s.state === 'IDLE' && s.spinnable ? s : null;
}, timeoutMs, 250);

// ------------------------------------------------------------------------------------------------ the steps
async function logIn(page) {
  await page.goto(cfg.base);
  let lastPress = 0;
  const presses = [];
  const popup = await until(async () => {
    const s = await ev(page, () => (window.__aztec ? { ...window.__aztec.state(), token: window.__aztec.captchaToken() } : null)).catch(() => null);
    if (s?.loginSeen && s.token) return s;
    if (s && Date.now() - lastPress > 5_000) {
      const tried = await ev(page, () => window.__aztec.pressLogin()).catch(() => null);
      if (tried?.pressed) { presses.push({ auth: tried.auth }); lastPress = Date.now(); }
    }
    return null;
  }, 150_000, 250);
  rec.step('boot: the login popup with a captcha', Boolean(popup), { presses });
  await page.waitForTimeout(1_200); // PopupDangNhap.checkTimeLogin drops a press within 1 s of the one before
  const token = await ev(page, () => window.__aztec.captchaToken());
  const pressed = await ev(page, ([u, p, c]) => window.__aztec.logIn(u, p, c), [cfg.username, cfg.password, answerOf(token)]);
  const before = gold();
  const lobby = await until(async () => {
    const s = await ev(page, () => window.__aztec.state()).catch(() => null);
    return s?.loggedIn && s.labels.some((l) => digits(l) === before) ? s : null;
  }, 60_000);
  rec.step('logged in: the lobby, its label the ledger\'s balance', pressed === 'pressed' && Boolean(lobby),
    { labels: lobby?.labels ?? null, ledger: before });
  const closed = await until(() => ev(page,
    () => window.__aztec.pressAt('Canvas/MiniGameNode/PopupNode/PopupWarningPhishing/popup/full/btnClose')).then((r) => r === 'pressed'), 10_000, 500);
  console.log(`NOTE the phishing warning ${closed ? 'closed' : 'did not show'}`);
  await page.waitForTimeout(1_000);
  return before;
}

// 🔴 The tile stays in the profile's listMaintenance (SimmsJsonProfile.TilesUnderMaintenance) until the client build carrying
// AZ1 is released, because the build the portals serve today would go looking for the old operator. A press is then answered
// with "Game đang bảo trì" and opens nothing (LobbyGameLaunchHandler.ts:120-123). The build under test IS the one with AZ1, so
// the id is taken off the CLIENT's own copy of that list for this run — nothing on the server is touched. Once the server
// drops the id as well, there is nothing to take off and this says so.
async function offMaintenance(page) {
  const list = await ev(page, (tile) => {
    const config = window.__aztec.manager('GameConfigManager');
    const held = config && config.listMaintenance;
    if (!Array.isArray(held)) return { read: false };
    const at = held.indexOf(tile);
    if (at >= 0) held.splice(at, 1);
    return {
      read: true, was: at >= 0, holds: held.indexOf(tile) >= 0, left: held.length, list: held.slice(0, 8),
      // 🔴 What the SERVER sent, beside what the client made of it: measured 28/12, the client's own list holds only the two
      // Live tiles it adds itself when the upstream answers 10005 (LobbyViewController.addMaintenance, :1693-1700), not the
      // five of the profile - so this says plainly whether the profile's listMaintenance reached the client at all.
      sent: config && config._serverConfig ? config._serverConfig.listMaintenance ?? null : null,
    };
  }, TILE);
  rec.step("the tile taken off the client's maintenance list: this build is not released yet",
    list.read === true && list.holds === false, list);
}

// In through the lobby's tile and up to a board the client will take a press on. Returns what the game-info said.
async function enterGame(page, why) {
  const from = rec.calls.length;
  await offMaintenance(page);
  const opened = await ev(page, (id) => window.__aztec.openGame(id), TILE);
  const ready = await settled(page, 180_000);
  const info = calls(REST.info, from).at(-1) ?? null;
  rec.step(`the tile ${TILE}: the scene ${SCENE}, the board up and settled (${why})`,
    opened.includes('pressed') || opened.includes('opened'), { opened });
  rec.step(`the game's own state, read from the client (${why})`, Boolean(ready && ready.reelsUp && ready.scene === SCENE),
    { scene: ready?.scene ?? null, state: ready?.state ?? null, bundle: ready?.bundle ?? null, spinnable: ready?.spinnable ?? null });
  return { info, ready };
}

// Back to the lobby through the game's own quit button and its popup.
async function backToLobby(page, why) {
  // 🔴 The quit button lives INSIDE the menu (it emits MENU_CLOSE on its way out), so the menu is opened first and the panel
  // given its 0.16 s to come in (MenuPopupController.showDuration) before the button is there to be pressed.
  const menu = await ev(page, () => window.__aztec.tapClass('C6_AZTEC_MenuButtonController'));
  await until(() => ev(page, () => window.__aztec.pressable('C6_AZTEC_QuitButtonController')), 10_000, 250);
  const asked = await ev(page, () => window.__aztec.tapClass('C6_AZTEC_QuitButtonController'));
  const popup = await until(() => ev(page, () => Boolean(window.__aztec.live('C6_AZTEC_PopupExitGame'))), 15_000, 250);
  const left = popup
    ? await ev(page, () => {
      const p = window.__aztec.live('C6_AZTEC_PopupExitGame');
      return p && p.quitButton ? (window.__aztec.press(p.quitButton) ? 'pressed' : 'not pressable') : 'no button';
    })
    : 'no popup';
  const lobby = await until(async () => {
    const s = await ev(page, () => window.__aztec.state()).catch(() => null);
    return s?.lobby ? s : null;
  }, 120_000, 500);
  rec.step(`out through the menu's quit button: the lobby again (${why})`,
    menu === 'pressed' && asked === 'pressed' && left === 'pressed' && Boolean(lobby),
    { menu, asked, left, labels: lobby?.labels ?? null });
  await page.waitForTimeout(1_500);
  return lobby;
}

// One press of the spin button, and the frames it drew: the step the server answered with, and every step the client then asked
// for by itself (a cascade, and the free spins of a round).
async function spinAndWatch(page, what, { expect } = {}) {
  const from = rec.calls.length;
  const pressed = await ev(page, () => window.__aztec.tapClass('C6_AZTEC_SpinButtonController'));
  if (pressed !== 'pressed') return { pressed, frames: [] };
  const got = await until(() => spins(from).length > 0, 60_000, 150);
  if (!got) return { pressed, frames: [] };
  const settledNow = await settled(page, 180_000);
  // Every spin call of this press, in order: the paid spin, then the steps the client asked for.
  const frames = spins(from);
  if (expect) rec.step(what, expect(frames, settledNow), { steps: frames.length, state: settledNow?.state ?? null });
  return { pressed, frames, after: settledNow };
}

// 🔴 The throws this client makes by itself, both defects of its own and both of ONE shape: a player who leaves a round
// destroys the game manager while a handler or a scheduled callback of its own still runs (the event bus hands out a frame or
// two: ReelEvents.LANDED, STATE_CHANGED), and Cocos's _destruct has by then emptied the destroyed component - so a read off it
// is undefined, and a read off what it held is null:
//   · speedMode of the destroyed manager (C6_AZTEC_ReelMotorBase.ts:294-296; ReelGroupController.ts:363 guards the very same
//     read and the motor does not). The client lane's patch AZ2 cures it, and the AZ1 builds measured here on 2026-12-28 do
//     NOT carry AZ2 (chat 04 read both mirrors: still the unguarded read), so a run that ends with none of these says only
//     that the player left at another moment - it is no measurement of the patch.
//   · gameManager.audio, which the guards do not reach: they ask for `this.gameManager` and then read `.audio.playSfx` off it.
//     The 28 throws of the go88 run were ONE site, read off the built file at the column the stack names
//     (index…js:1:2016291): the vanish sound in a scheduleOnce, C6_AZTEC_ReelGroupController.ts:329 (T783 at go88, T784 at
//     hitclub). Every file that plays a sound is written the same way (ReelGroupController :351, :365, :380, :627, :731;
//     ReelMotorBase :242, :434, :439, :444; WinEffectsController :175, :189; SpinController :91, :128). Reported to the
//     client lane as AZ3 on 2026-12-28; a build WITHOUT AZ2 already throws it, so it is no consequence of that patch.
// Both cost the player nothing - the scene is already on its way out, no request and no money is touched - so both phases
// count them apart and NAME them rather than hide them. Every other uncaught error still fails the run.
// 🔴 A count of none proves nothing by itself: leave the round at a quiet moment and no motor gets another frame. To make a
// zero mean the patch and not the timing, count the reel frames that run AFTER the manager is destroyed beside it - the client
// lane does exactly that in Client/_lan-client-x-1712/e2e/run-az-d.sh (113 such frames at hitclub, 85 at go88, 2026-12-28).
const TEARDOWN = ["reading 'blurThreshold'", "reading 'playSfx'"];
const teardownThrow = (text) => TEARDOWN.some((mark) => text.includes(mark));

// ------------------------------------------------------------------------------------------------ the run
async function main() {
  fs.mkdirSync(cfg.artifacts, { recursive: true });
  // 1. The switch, and the books' silence about a pool.
  const opened = worker(['game-switch', String(GAME), 'open', '--by', 'e2e-aztec', '--note', 'genb-aztec-flow']);
  rec.step(`635's switch opened on this run's database, and no pool row for it`, poolCount() === 0, { opened, pools: poolCount() });

  const browser = await chromium.launch({
    headless: env.E2E_HEADED !== '1',
    executablePath: env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    args: cfg.siteAddress.hostname === new URL(cfg.base).hostname ? [] : [`--host-resolver-rules=MAP ${new URL(cfg.base).hostname} ${cfg.siteAddress.hostname}`],
  });
  const context = await browser.newContext({ ...devices['Pixel 7 landscape'], ignoreHTTPSErrors: true });
  const page = await context.newPage();
  await attach(context, page);
  try {
    const opening = await logIn(page);

    // 2. In through the tile: the socket, the game-info and the ladder.
    const { info, ready } = await enterGame(page, 'first time in');
    const connects = rec.centrifuge.filter((m) => m.direction === 'in' && m.frame && m.frame.connect);
    const subscribes = rec.centrifuge.filter((m) => m.direction === 'out' && m.frame && m.frame.subscribe);
    const subscribed = rec.centrifuge.filter((m) => m.direction === 'in' && m.frame && m.frame.subscribe);
    const connected = connects.at(-1)?.frame?.connect ?? null;
    rec.step('the Centrifuge socket, on the site: connect answered with the player, and subscribe to their own channel',
      rec.sockets.every((s) => s.host === cfg.host)
      && rec.sockets.some((s) => s.path === WS)
      && Boolean(connected && connected.data && typeof connected.data.uid !== 'undefined')
      && connected?.ping === 25 && connected?.pong === true
      && subscribes.length > 0 && String(subscribes[0].frame.subscribe.channel) === String(connected.data.uid)
      && subscribed.length > 0,
      {
        sockets: rec.sockets.map((s) => s.path),
        uid: connected?.data?.uid ?? null, avatar: connected?.data?.avatar ?? null,
        mainBalance: connected?.data?.main_balance ?? null, ping: connected?.ping ?? null,
        channel: subscribes[0]?.frame?.subscribe?.channel ?? null,
      });
    rec.step('GET /c6/slots/game-info: the ladder of ten, base_bet 10,000, and a WHOLE last_state',
      Boolean(info) && info.http === 200 && info.gameId === SERVICE && info.hadToken
      && JSON.stringify(info.config?.bet_amounts ?? []) === JSON.stringify(LADDER)
      && info.config?.base_bet === BET
      && Array.isArray(info.info?.reel_layout) && info.info.reel_layout.length === 30
      && Array.isArray(info.info?.top_reel_layout) && info.info.top_reel_layout.length === 4
      && info.user?.main_balance === opening,
      {
        http: info?.http ?? null, gameId: info?.gameId ?? null, betAmounts: info?.config?.bet_amounts ?? null,
        baseBet: info?.config?.base_bet ?? null, cells: info?.info?.reel_layout?.length ?? null,
        top: info?.info?.top_reel_layout?.length ?? null, mainBalance: info?.user?.main_balance ?? null, ledger: opening,
      });
    rec.step('the wallet label is the ledger, and the bet label the default bet',
      digits(ready.walletLabel) === opening && ready.bet === BET && digits(ready.betLabel) === BET
      && JSON.stringify(ready.betAmounts) === JSON.stringify(LADDER),
      { wallet: ready.walletLabel, ledger: opening, bet: ready.bet, betLabel: ready.betLabel });

    // 3. A paid spin that pays nothing, as an operator orders it.
    order(ORDER.nothing);
    const sessionsBefore = sessionsPlayed();
    const flat = await spinAndWatch(page, 'a paid spin that pays nothing, ordered: one step, spin_type 1, total_win 0', {
      expect: (frames) => frames.length === 1
        && frames[0].http === 200
        && frames[0].sent?.bet_amount === BET && frames[0].sent?.bet_type === 0 && frames[0].sent?.feature_buy === 0
        && frames[0].info?.spin_type === SPIN.normal && frames[0].info?.next_spin_type === SPIN.normal
        && frames[0].info?.total_win === 0 && frames[0].info?.bet_amount === BET,
    });
    const afterFlat = gold();
    rec.step('the flat spin in the books and in the ledger', sessionsPlayed() === sessionsBefore + 1
      && afterFlat === opening - BET && ordersWaiting() === 0 && flat.frames[0]?.info?.current_balance === afterFlat,
      { sessions: sessionsPlayed(), ledger: afterFlat, was: opening, currentBalance: flat.frames[0]?.info?.current_balance ?? null });
    rec.step('and the wallet label followed it', digits(flat.after?.walletLabel) === afterFlat,
      { label: flat.after?.walletLabel ?? null, ledger: afterFlat });

    // 4. Spins the server draws by itself, until one cascades.
    let cascaded = null;
    let tries = 0;
    for (; tries < 40 && !cascaded; tries++) {
      const round = await spinAndWatch(page, '', {});
      if (round.pressed !== 'pressed' || round.frames.length === 0) break;
      if (round.frames.length > 1 && round.frames[0].info?.next_spin_type === SPIN.cascade) cascaded = round;
    }
    rec.step('a spin that CASCADES: the client asked for every step with the next_spin_id it was given',
      Boolean(cascaded) && cascaded.frames.slice(1).every((f, i) => f.sent?.spin_id === cascaded.frames[i].info?.next_spin_id),
      {
        tries,
        steps: cascaded?.frames.length ?? null,
        types: cascaded?.frames.map((f) => f.info?.spin_type ?? null) ?? null,
        ids: cascaded?.frames.map((f) => f.info?.spin_id ?? null) ?? null,
      });
    rec.step('every step carried a current_balance of its own, and the last one is the ledger',
      Boolean(cascaded) && cascaded.frames.every((f) => typeof f.info?.current_balance === 'number')
      && cascaded.frames.at(-1).info.current_balance === gold(),
      { balances: cascaded?.frames.map((f) => f.info?.current_balance ?? null) ?? null, ledger: gold() });

    // 5. The free round, ordered - and the player leaves in the middle of it.
    order(ORDER.freeGame);
    const freeFrom = rec.calls.length;
    const freePressed = await ev(page, () => window.__aztec.tapClass('C6_AZTEC_SpinButtonController'));
    const opening10 = await until(() => {
      const first = spins(freeFrom)[0];
      return first && first.info?.free_spin_state ? first : null;
    }, 90_000, 150);
    // 🔴 next_spin_type is 4 when the opening board PAYS as well: the cascade is played out first and the free spins follow it.
    // A free round that opens on a board that paid nothing goes straight to 21.
    rec.step('the free round, ordered: the spin opens ten free spins', freePressed === 'pressed' && Boolean(opening10)
      && opening10.info.free_spin_state.total_spins === FREE_SPINS
      && opening10.info.free_spin_state.current_spin === FREE_SPINS
      && [SPIN.cascade, SPIN.free].includes(opening10.info.next_spin_type),
      {
        pressed: freePressed, free: opening10?.info?.free_spin_state ?? null,
        nextType: opening10?.info?.next_spin_type ?? null, spinId: opening10?.info?.spin_id ?? null,
      });
    const roundId = opening10.info.spin_id;
    // The session the round opened, in the books, with its free spins still to come.
    const roundPublicId = await until(() => {
      const newest = newestSessions(1);
      const row = newest ? sessionOf(newest) : null;
      return row && row.status === 1 ? newest : null;
    }, 30_000, 250);
    rec.step('the round is OPEN in the books while the client plays it', Boolean(roundPublicId),
      { session: roundPublicId ? sessionOf(roundPublicId) : null, roundId });

    // 🔴 Out in the middle of the round, before the client has played its ten spins.
    const leftMid = sessionOf(roundPublicId);
    await backToLobby(page, 'in the middle of the free round');
    rec.step('the player left with the round still open in the books', leftMid !== null && leftMid.status === 1,
      { session: leftMid });

    // 6. In again: game-info's last_state carries the open session, and the client plays the rest of the round out.
    const backFrom = rec.calls.length;
    const { info: resumed, ready: back } = await enterGame(page, 'back into the open round');
    // 🔴 What makes it a RESUME and not a fresh board is the id the client is told to ask next: a step of the open session
    // (AztecIds.Step, s<session>v<version+1>), never an opening id (p<player>o<last session>). The type it waits for may be any
    // of the three - the cascade of the spin that opened the round, a free spin, or a free spin's own cascade.
    // Its VERSION is not pinned: the client plays on for a step or two while the quit popup is being answered, so the session
    // the player comes back to may stand a step further than the books said when they left.
    const waitsFor = new RegExp(`^s${leftMid.id}v([2-9]|[0-9]{2,})$`);
    rec.step('game-info\'s last_state is the open round, not a fresh board',
      Boolean(resumed) && Boolean(resumed.info?.free_spin_state)
      && resumed.info.free_spin_state.total_spins === FREE_SPINS
      && waitsFor.test(String(resumed.info.next_spin_id))
      && [SPIN.cascade, SPIN.free, SPIN.freeCascade].includes(resumed.info.next_spin_type),
      {
        nextType: resumed?.info?.next_spin_type ?? null, free: resumed?.info?.free_spin_state ?? null,
        nextSpinId: resumed?.info?.next_spin_id ?? null, waitsFor: String(waitsFor), session: leftMid.id,
      });
    const finished = await until(() => {
      const row = sessionOf(roundPublicId);
      return row && row.status === 2 ? row : null;
    }, 240_000, 500);
    rec.step('the client played the rest of the round out, and the session is finished in the books', Boolean(finished),
      { session: finished, stepsAsked: spins(backFrom).length, ledger: gold() });
    rec.step('the ledger is the books for that round, and ten free spins are its steps',
      Boolean(finished) && goldWith(roundPublicId).balance === gold() && stepsOf(roundPublicId) > FREE_SPINS,
      { ledger: gold(), won: finished?.won ?? null, totalBet: finished?.totalBet ?? null, steps: stepsOf(roundPublicId) });

    // 7. The feature buy, pressed as a player presses it.
    const settledForBuy = await settled(page, 120_000);
    const beforeBuy = gold();
    const askedBuy = await ev(page, () => window.__aztec.tapClass('C6_AZTEC_FeatureButtonController'));
    const priced = await until(async () => {
      const p = await ev(page, () => window.__aztec.buy());
      return p.open ? p : null;
    }, 30_000, 250);
    rec.step('the buy popup prices the round at fifty times the bet', askedBuy === 'pressed' && Boolean(priced)
      && digits(priced.price) === BUY, { asked: askedBuy, price: priced?.price ?? null, want: BUY, bet: settledForBuy?.bet ?? null });
    const buyFrom = rec.calls.length;
    const startedBuy = await ev(page, () => window.__aztec.pressBuyStart());
    const bought = await until(() => {
      const first = spins(buyFrom)[0];
      return first ? first : null;
    }, 90_000, 150);
    rec.step('the bought round: the request carries feature_buy 1 and the bet, and the round opens',
      startedBuy === 'pressed' && Boolean(bought) && bought.http === 200
      && bought.sent?.feature_buy === 1 && bought.sent?.bet_amount === BET
      && bought.info?.bet_amount === BUY && bought.info?.free_spin_state?.total_spins === FREE_SPINS,
      {
        started: startedBuy, sent: bought?.sent ?? null, betAmount: bought?.info?.bet_amount ?? null,
        free: bought?.info?.free_spin_state ?? null,
      });
    const boughtPublicId = await until(() => {
      const newest = newestSessions(1);
      const row = newest ? sessionOf(newest) : null;
      return row && row.status === 2 && row.totalBet === BUY ? newest : null;
    }, 240_000, 500);
    const boughtRound = boughtPublicId ? sessionOf(boughtPublicId) : null;
    rec.step('the books took fifty times the bet for it, and the ledger is the books',
      Boolean(boughtRound) && boughtRound.extraLevel === 2
      && goldWith(boughtPublicId).balance === gold()
      && gold() === beforeBuy - BUY + boughtRound.won,
      { session: boughtRound, ledger: gold(), was: beforeBuy });

    // 8. 🔴 An answer LOST. The request is let through to the server and its answer dropped, which is what a lost answer is.
    // What the client does then is NOT the retry of trap 1 (that is for an answer slow in coming): a connection that broke takes
    // it down recoverGameplay, which asks game-info again -- and last_state IS the step whose answer was lost, so the player is
    // given it back whole. The server plays nothing twice either way, which is what the step after this measures.
    await settled(page, 120_000);
    const beforeLost = gold();
    const sessionsBeforeLost = sessionsPlayed();
    let droppedBody = null;
    await page.route(`**${REST.spin}`, async (route) => {
      if (droppedBody !== null) { await route.continue(); return; }
      // 🔴 Node cannot resolve the site's name: only Chrome was given the resolver rule (--host-resolver-rules). The request is
      // fetched at the address the site actually listens on, which is what the browser reaches too.
      const answer = await route.fetch({ url: route.request().url().replace(cfg.host, cfg.siteAddress.host) });
      droppedBody = await answer.text();                        // the server played it; the client never hears it
      rec.dropped.push({ atMs: rec.now(), bytes: droppedBody.length });
      await route.abort('connectionreset');
    });
    const lostFrom = rec.calls.length;
    const lostPressed = await ev(page, () => window.__aztec.tapClass('C6_AZTEC_SpinButtonController'));
    const recovered = await until(() => calls(REST.info, lostFrom).find((c) => c.http === 200) ?? null, 90_000, 200);
    await page.unroute(`**${REST.spin}`);
    const droppedInfo = droppedBody ? spinInfoOf(JSON.parse(droppedBody)) : null;
    rec.step('the step whose answer was lost comes back to the client WHOLE, through game-info\'s last_state',
      lostPressed === 'pressed' && Boolean(droppedInfo) && Boolean(recovered)
      && recovered.info?.spin_id === droppedInfo.spin_id
      && JSON.stringify(recovered.info?.reel_layout) === JSON.stringify(droppedInfo.reel_layout)
      && recovered.info?.total_win === droppedInfo.total_win,
      {
        spinId: droppedInfo?.spin_id ?? null, backAs: recovered?.info?.spin_id ?? null,
        totalWin: droppedInfo?.total_win ?? null, backWin: recovered?.info?.total_win ?? null, dropped: rec.dropped.length,
      });
    const afterLost = await settled(page, 180_000);
    const lostPublicId = newestSessions(1);
    const lostRound = sessionOf(lostPublicId);
    rec.step('it was played ONCE: one session more, and the wallet moved once',
      sessionsPlayed() === sessionsBeforeLost + 1 && goldWith(lostPublicId).balance === beforeLost - BET + (lostRound?.won ?? 0),
      { sessions: sessionsPlayed(), was: sessionsBeforeLost, ledger: gold(), before: beforeLost, session: lostRound });

    // 🔴 And the door's own guard, measured straight: the SAME spin_id sent again is answered from the step already written -
    // the same board, the same win - and nothing more is charged. This is the client's retry of trap 1, made by hand because
    // the client's own retry only fires on an answer that is slow, never on one that never came.
    const beforeAgain = gold();
    const stepsBeforeAgain = stepsOf(lostPublicId);
    const again = await ev(page, ([id, bet]) => window.__aztec.replaySpin(id, bet, 0), [droppedInfo.spin_id, BET]);
    rec.step('🔴 the same spin_id again is answered from the step already written, and charges nothing',
      again.http === 200
      && again.info?.spin_id === droppedInfo.spin_id
      && JSON.stringify(again.info?.reel_layout) === JSON.stringify(droppedInfo.reel_layout)
      && again.info?.total_win === droppedInfo.total_win
      && gold() === beforeAgain && stepsOf(lostPublicId) === stepsBeforeAgain
      && sessionsPlayed() === sessionsBeforeLost + 1,
      {
        http: again.http ?? null, spinId: again.info?.spin_id ?? null, win: again.info?.total_win ?? null,
        ledger: gold(), before: beforeAgain, steps: stepsOf(lostPublicId), sessions: sessionsPlayed(),
      });
    // The same key with ANOTHER bet is another spin, and answering the first one would hide it: refused, not answered.
    const wrongBet = await ev(page, ([id, bet]) => window.__aztec.replaySpin(id, bet, 0), [droppedInfo.spin_id, LADDER[0]]);
    rec.step('🔴 the same spin_id at ANOTHER bet is refused, not answered from the step',
      wrongBet.http >= 400 && gold() === beforeAgain,
      { http: wrongBet.http ?? null, error: wrongBet.failure ?? null, ledger: gold() });

    // 9. An empty wallet. The worker's own transfer moves at most 1,000 a call (HarnessTransfer.MaxAmount), so the wallet is
    // emptied the way a player empties one: the bet taken to the top of the ladder and spun off against an operator's order, so
    // every spin loses exactly its bet and nothing is won back.
    await settled(page, 120_000);
    const top = LADDER[LADDER.length - 1];
    let presses = 0;
    const refused = [];
    const climbed = await until(async () => {
      const now = await look(page);
      if (!now) return null;
      if (now.bet === top) return now;
      const tried = await ev(page, () => {
        const panel = window.__aztec.live('C6_AZTEC_BetPanel');
        return panel ? window.__aztec.tap(panel.plusButton) : 'no panel';
      });
      // 🔴 A press the button did not take is not a rung: the plus button comes back interactable up to half a second after
      // the board is IDLE again, so the first try or two answer "not interactable" - and counting those as presses failed the
      // step with the bet and the label both right (8 presses for 6 rungs, measured on both portals by the client lane,
      // 2026-12-28). It is the client's own gate (C6_AZTEC_ButtonController.onTouchStart), which a player meets as well.
      if (tried === 'pressed') presses += 1;
      else refused.push(`${now.bet}: ${tried}`);
      return null;
    }, 60_000, 250);
    rec.step('the bet panel climbs the ladder a rung a press, up to its top',
      Boolean(climbed) && climbed.bet === top && digits(climbed.betLabel) === top && presses === LADDER.length - 4,
      { presses, refused: refused.slice(0, 6), bet: climbed?.bet ?? null, label: climbed?.betLabel ?? null, want: top });
    let spent = 0;
    for (let left = gold(); left >= top && spent < 12; left = gold()) {
      order(ORDER.nothing);
      await spinAndWatch(page, '', {});
      spent += 1;
    }
    rec.step('the wallet spun down below one bet', gold() < top && gold() > 0,
      { ledger: gold(), bet: top, spins: spent });
    const emptyFrom = rec.calls.length;
    const sessionsBeforeEmpty = sessionsPlayed();
    const emptyLedger = gold();
    const toastsBefore = (await look(page))?.toasts ?? 0;
    await ev(page, () => window.__aztec.tapClass('C6_AZTEC_SpinButtonController'));
    await page.waitForTimeout(3_000);
    const afterPress = await look(page);
    // The client's own guard first: handleSpinRequested refuses before it sends anything when the wallet is under the bet, and
    // pushes the insufficientBalance toast instead (SC:157-168). So the press reaches no server at all.
    rec.step('the client refuses the press itself: nothing sent, a toast instead',
      spins(emptyFrom).length === 0 && (afterPress?.toasts ?? 0) > toastsBefore
      && sessionsPlayed() === sessionsBeforeEmpty && gold() === emptyLedger,
      {
        sent: spins(emptyFrom).length, toasts: afterPress?.toasts ?? null, were: toastsBefore,
        said: afterPress?.toastsSaid ?? null, ledger: gold(),
      });
    // And the door's own: the very call the client would have sent, made by hand, is refused 1002 and writes nothing.
    const wouldBe = `p${playerId}o${lastSessionId()}`;
    const byHand = await ev(page, ([id, bet]) => window.__aztec.replaySpin(id, bet, 0), [wouldBe, top]);
    rec.step('🔴 the same call made by hand is refused 1002, and nothing is written',
      String(byHand.failure?.code) === '1002' && byHand.http >= 400
      && sessionsPlayed() === sessionsBeforeEmpty && gold() === emptyLedger,
      { spinId: wouldBe, http: byHand.http ?? null, error: byHand.failure ?? null, sessions: sessionsPlayed(), ledger: gold() });

    // 10. The bet history popup. 🔴 Its button lives INSIDE the menu too (HBC:16 emits MENU_CLOSE on its way out), so the menu
    // is opened first and the panel given its moment to come in before the button is there at all.
    const historyFrom = rec.calls.length;
    const historyMenu = await ev(page, () => window.__aztec.tapClass('C6_AZTEC_MenuButtonController'));
    await until(() => ev(page, () => window.__aztec.pressable('C6_AZTEC_HistoryButtonController')), 10_000, 250);
    const askedHistory = await ev(page, () => window.__aztec.tapClass('C6_AZTEC_HistoryButtonController'));
    const listed = await until(() => calls(REST.tickets, historyFrom).find((c) => c.tickets) ?? null, 60_000, 250);
    const booked = newestSessions(10).split(',').filter(Boolean);
    rec.step('the history popup: /c6/slots/tickets listed the books\' own sessions, newest first',
      historyMenu === 'pressed' && askedHistory === 'pressed' && Boolean(listed) && listed.http === 200
      && listed.tickets.items.length > 0
      && listed.tickets.items.every((item) => typeof item.ticket_id === 'string' && item.ticket_id.includes('_'))
      && listed.tickets.total >= booked.length,
      {
        menu: historyMenu, asked: askedHistory,
        rows: listed?.tickets?.items?.length ?? null, total: listed?.tickets?.total ?? null,
        booked: booked.length, first: listed?.tickets?.items?.[0] ?? null,
      });
    const hasFree = (listed?.tickets?.items ?? []).filter((item) => item.has_free_spin);
    rec.step('the rounds with free spins carry their own dot', hasFree.length >= 2,
      { withFree: hasFree.length, rows: listed?.tickets?.items?.length ?? null });
    await ev(page, () => window.__aztec.closePopup('C6_AZTEC_PopupHistory'));
    await page.waitForTimeout(600);

    // 11. Out, and the money.
    await backToLobby(page, 'the run is done');
    const closing = gold();
    const lobbyLabels = await ev(page, () => window.__aztec.state());
    rec.step('the lobby\'s balance label is the ledger again',
      lobbyLabels.labels.some((l) => digits(l) === closing), { labels: lobbyLabels.labels, ledger: closing });
    const money = books();
    rec.step('🔴 every transaction of the family sums to zero', unbalanced() === 0, { unbalanced: unbalanced() });
    rec.step('🔴 the ledger is the grant less every total bet plus every win',
      closing === opening - money.bet + money.won,
      { ledger: closing, opening, bet: money.bet, won: money.won, want: opening - money.bet + money.won });

    // The standing checks, over the whole run.
    rec.step('🔴 no "[C6_AZTEC] Skip" line: every frame reconciled against the board the client held',
      skipped().length === 0, { skipped: skipped().slice(0, 6) });
    // 🔴 The one throw this client makes by itself, and a defect of its own: leaving a round destroys the game manager while the
    // reel motors still get a frame or two, and ReelMotorBase:294-296 reads speedMode off the destroyed component (its
    // 'this.gameManager ?' guard is still truthy), so SpinSpeedProfiles[undefined] is undefined. ReelGroupController:363 guards
    // the very same read ('null != A ? A : "NORMAL"'); the motor does not. It costs the player nothing -- the scene is already
    // on its way out, no request and no money is touched -- but it IS an uncaught TypeError, so it is counted and named here
    // rather than hidden, and reported to the client lane. Every OTHER uncaught error still fails the run.
    const teardown = rec.pageErrors.filter((e) => teardownThrow(e.text));
    const uncaught = rec.pageErrors.filter((e) => !teardownThrow(e.text));
    console.log(`NOTE the client's own teardown throws (AZ2's speedMode, AZ3's gameManager.audio): ${teardown.length}`);
    rec.step('no CSP violation, no uncaught error but those two of the client\'s own, nothing thrown',
      rec.csp.length === 0 && uncaught.length === 0 && rec.thrown.length === 0,
      {
        csp: rec.csp.slice(0, 4), errors: uncaught.slice(0, 4), thrown: rec.thrown.slice(0, 4),
        teardownThrows: teardown.length,
      });
    rec.step('no request to another origin, no HTTP 5xx, every socket on the site',
      rec.foreign.length === 0 && rec.httpErrors.length === 0 && rec.sockets.every((s) => s.host === cfg.host),
      { foreign: rec.foreign.slice(0, 4), http: rec.httpErrors.slice(0, 4), sockets: rec.sockets.map((s) => `${s.host}${s.path}`) });
  } finally {
    const failed = rec.steps.filter((s) => !s.ok);
    fs.writeFileSync(path.join(cfg.artifacts, `aztec-${cfg.portal}.json`), JSON.stringify({
      portal: cfg.portal, clientCommit: cfg.clientCommit, playerId, steps: rec.steps,
      calls: rec.calls, centrifuge: rec.centrifuge, sockets: rec.sockets, dropped: rec.dropped,
      csp: rec.csp, pageErrors: rec.pageErrors, thrown: rec.thrown, foreign: rec.foreign, httpErrors: rec.httpErrors,
      teardownThrows: rec.pageErrors.filter((e) => teardownThrow(e.text)).length,
      skipped: skipped(), console: rec.console,
    }, null, 1));
    if (failed.length > 0) console.log(`---- the client last said ----\n${said(0, 80).join('\n')}`);
    await page.screenshot({ path: path.join(cfg.artifacts, `aztec-${cfg.portal}.png`) }).catch(() => {});
    await context.close().catch(() => {});
    await browser.close().catch(() => {});
  }
}


// ------------------------------------------------------------------------------------------------ the long play
// The phase aztec-soak (E2E_AZTEC_SOAK=1). The flow above walks each part of the game once, some fifty spins, so a board the
// drawing reaches once in eighty is one it never sees - and 633 stood still in exactly such a board with its flow green on both
// portals. This phase plays SIXTY rounds in a row with NO order of an operator's anywhere in the books (whatever the server
// draws is what is played), buys three of the rounds at fifty times the bet, and loads the page again in the MIDDLE of two of
// them. Of every single round it asks the same four questions:
//   · did the client say "[C6_AZTEC] Skip" - a frame that did not reconcile against the board it holds;
//   · did anything throw, or land in the console as an error (the client's own teardown throw apart, see TEARDOWN);
//   · did any call of the door come back 400 or worse;
//   · do the three numbers agree - the wallet on the screen, the round in the books, the player's ledger account.
const SOAK_ROUNDS = Number(env.E2E_SOAK_ROUNDS ?? 60);
const soakAt = (name, fallback) => String(env[name] ?? fallback).split(',').map((n) => Number(n.trim())).filter(Boolean);
const SOAK_BUY_AT = soakAt('E2E_SOAK_BUY_AT', '8,30,52');       // the rounds bought, which open ten free spins each
const SOAK_RELOAD_AT = soakAt('E2E_SOAK_RELOAD_AT', '8,52');    // and those whose middle the page is loaded again in

// 🔴 The page loaded again in the MIDDLE of a round: the client may come up already SIGNED IN - its token outlives the page,
// and then there is no login popup to press and no captcha to answer - or it may ask to be logged in again. The flow's logIn
// above only ever meets the first boot, where the popup is certain; here both are waited for. (A soak that used logIn alone
// stood 150 s at a lobby it was already in, and called it "no login popup": measured 28/12.)
async function soakLogIn(page) {
  await page.goto(cfg.base);
  let lastPress = 0;
  const seen = await until(async () => {
    const now = await ev(page, () => (window.__aztec ? { ...window.__aztec.state(), token: window.__aztec.captchaToken() } : null)).catch(() => null);
    if (now?.loggedIn && now.lobby) return { already: true };
    if (now?.loginSeen && now.token) return { already: false };
    if (now && Date.now() - lastPress > 5_000) {
      await ev(page, () => window.__aztec.pressLogin()).catch(() => null);
      lastPress = Date.now();
    }
    return null;
  }, 150_000, 250);
  if (!seen) return 'neither a lobby nor a login popup';
  if (seen.already) return 'the client came up signed in';
  await page.waitForTimeout(1_200); // PopupDangNhap.checkTimeLogin drops a press within 1 s of the one before
  const token = await ev(page, () => window.__aztec.captchaToken());
  await ev(page, ([u, p, c]) => window.__aztec.logIn(u, p, c), [cfg.username, cfg.password, answerOf(token)]);
  const lobby = await until(async () => {
    const now = await ev(page, () => window.__aztec.state()).catch(() => null);
    return now?.loggedIn && now.lobby ? now : null;
  }, 90_000);
  return lobby ? 'logged in again' : 'the login was not taken';
}

// One press: a plain spin, or the feature buy pressed as a player presses it (its popup, then its start button).
async function soakPress(page, bought) {
  if (!bought) return ev(page, () => window.__aztec.tapClass('C6_AZTEC_SpinButtonController'));
  const asked = await ev(page, () => window.__aztec.tapClass('C6_AZTEC_FeatureButtonController'));
  const priced = await until(async () => {
    const popup = await ev(page, () => window.__aztec.buy());
    return popup.open ? popup : null;
  }, 30_000, 250);
  if (!priced) return `no buy popup (${asked})`;
  return ev(page, () => window.__aztec.pressBuyStart());
}

async function soakRun() {
  fs.mkdirSync(cfg.artifacts, { recursive: true });
  const opened = worker(['game-switch', String(GAME), 'open', '--by', 'e2e-aztec', '--note', 'genb-aztec-soak']);
  rec.step(`635's switch opened on this run's database, and no pool row for it`, poolCount() === 0, { opened, pools: poolCount() });

  const browser = await chromium.launch({
    headless: env.E2E_HEADED !== '1',
    executablePath: env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    args: cfg.siteAddress.hostname === new URL(cfg.base).hostname ? [] : [`--host-resolver-rules=MAP ${new URL(cfg.base).hostname} ${cfg.siteAddress.hostname}`],
  });
  const context = await browser.newContext({ ...devices['Pixel 7 landscape'], ignoreHTTPSErrors: true });
  const page = await context.newPage();
  await attach(context, page);
  const rounds = [];
  let opening = 0;
  try {
    opening = await logIn(page);
    // 🔴 In a run of its OWN: the flow phase empties the wallet on purpose (its step 9 spins the ladder's top bet off against
    // an order), so a soak after it in the same database would stand still for want of money and look like a defect of the
    // game's. What it needs is every bet it is about to make, and it says so here rather than half way through.
    const needs = SOAK_ROUNDS * BET + SOAK_BUY_AT.length * BUY;
    rec.step('the wallet covers every bet of the long play', opening >= needs,
      { ledger: opening, needs, rounds: SOAK_ROUNDS, bet: BET, buys: SOAK_BUY_AT.length, buy: BUY });
    await enterGame(page, 'the long play begins');
    for (let n = 1; n <= SOAK_ROUNDS; n += 1) {
      const round = { n, bought: SOAK_BUY_AT.includes(n), reload: SOAK_RELOAD_AT.includes(n) };
      rounds.push(round);
      const ready = await settled(page, 180_000);
      if (!ready) { round.stopped = 'the client never took another press'; break; }
      const was = gold();
      const idWas = lastSessionId();
      const mark = {
        console: rec.console.length, errors: rec.pageErrors.length, thrown: rec.thrown.length,
        calls: rec.calls.length, skipped: skipped().length,
      };
      round.bet = ready.bet;
      round.pressed = await soakPress(page, round.bought);
      // The round the press opened, in the books: a session of this player newer than every one before it.
      const publicId = await until(() => (lastSessionId() > idWas ? newestSessions(1) : null), 90_000, 200);
      round.session = publicId;
      if (!publicId) { round.stopped = `the books never took the press (${round.pressed})`; break; }
      if (round.reload) {
        // 🔴 In the MIDDLE of it: the books still hold the round open (status 1) and a step of it is already played, so what the
        // client comes back to is a resume - game-info's last_state carrying the open session - and not a fresh board.
        const mid = await until(() => {
          const row = sessionOf(publicId);
          return row && row.status === 1 && row.version >= 2 ? row : null;
        }, 90_000, 250);
        round.leftAt = mid;
        if (mid) {
          round.cameBack = await soakLogIn(page);
          await enterGame(page, `round ${n} left in the middle, and walked back into`);
        } else {
          round.leftAt = 'the round was over before the page could be loaded again';
        }
      }
      const row = await until(() => {
        const settledRow = sessionOf(publicId);
        return settledRow && settledRow.status === 2 ? settledRow : null;
      }, 300_000, 400);
      round.row = row;
      const after = await settled(page, 180_000);
      round.ledger = gold();
      round.steps = stepsOf(publicId);
      round.walletLabel = after?.walletLabel ?? null;
      // The door's own answers for this round: a free round is one whose answers carry a free_spin_state, whatever opened it.
      const answers = rec.calls.slice(mark.calls).filter((c) => c.path === REST.spin);
      round.asked = answers.length;
      round.free = answers.some((c) => c.info && c.info.free_spin_state);
      // The three numbers. goldWith reads the wallet AND the round's winnings in ONE statement, because a round still paying
      // moves both at once (the flow's own note above it).
      const paid = Boolean(row) && round.ledger === was - row.totalBet + row.won && goldWith(publicId).balance === round.ledger;
      round.money = paid;
      round.screen = digits(round.walletLabel) === round.ledger;
      round.skipped = skipped().length - mark.skipped;
      round.threw = rec.pageErrors.slice(mark.errors).filter((e) => !teardownThrow(e.text)).length
        + (rec.thrown.length - mark.thrown);
      round.saidError = rec.console.slice(mark.console).filter((m) => m.type === 'error').map((m) => m.text.slice(0, 160));
      round.refused = rec.calls.slice(mark.calls).filter((c) => c.http >= 400).map((c) => `${c.http} ${c.method} ${c.path}`);
      if (n % 10 === 0 || round.bought) {
        console.log(`     round ${n}/${SOAK_ROUNDS}: ${JSON.stringify({
          bought: round.bought, steps: round.steps, free: round.free, bet: row?.totalBet ?? null, won: row?.won ?? null,
          ledger: round.ledger, label: round.walletLabel,
        })}`);
      }
    }

    // What the rounds said, read together.
    const played = rounds.filter((r) => r.row);
    const stopped = rounds.filter((r) => r.stopped);
    const bought = played.filter((r) => r.bought);
    const freeRounds = played.filter((r) => r.free);
    const steps = played.reduce((sum, r) => sum + r.steps, 0);
    rec.step(`${SOAK_ROUNDS} rounds played with no order of an operator's`,
      played.length === SOAK_ROUNDS && stopped.length === 0 && ordersLaid() === 0,
      {
        played: played.length, wanted: SOAK_ROUNDS, bought: bought.length, freeRounds: freeRounds.length,
        steps, ordersEverLaid: ordersLaid(), stopped: stopped.map((r) => `${r.n}: ${r.stopped}`),
      });
    // 🔴 Bought and PLAYED: the books took the fifty, the answers carried a free round, and the steps written are more than its
    // ten spins (the opening board is a step of its own), so a buy that opened nothing could not pass as one that did.
    const buysTaken = bought.filter((r) => r.row && r.row.totalBet === BUY && r.free && r.steps > FREE_SPINS);
    rec.step(`the ${SOAK_BUY_AT.length} bought rounds each took fifty times the bet and played their free spins out`,
      buysTaken.length === bought.length && bought.length === SOAK_BUY_AT.length,
      { want: SOAK_BUY_AT, bought: bought.map((r) => ({ n: r.n, totalBet: r.row?.totalBet ?? null, steps: r.steps, free: r.free, asked: r.asked })) });
    const resumed = rounds.filter((r) => r.reload && r.row);
    const CAME_BACK = ['the client came up signed in', 'logged in again'];
    rec.step('the rounds left in the middle came back and played out',
      resumed.length === SOAK_RELOAD_AT.length
      && resumed.every((r) => r.leftAt && typeof r.leftAt === 'object' && CAME_BACK.includes(r.cameBack)),
      { reloaded: resumed.map((r) => ({ n: r.n, leftAt: r.leftAt, cameBack: r.cameBack, steps: r.steps, won: r.row?.won ?? null })) });
    const offBooks = played.filter((r) => !r.money);
    rec.step('🔴 every round: the ledger moved by that round\'s own bet and win, and by nothing else',
      offBooks.length === 0,
      { rounds: played.length, off: offBooks.slice(0, 4).map((r) => ({ n: r.n, row: r.row, ledger: r.ledger })) });
    const offScreen = played.filter((r) => !r.screen);
    rec.step('🔴 every round: the wallet the player reads on the screen is the ledger',
      offScreen.length === 0,
      { rounds: played.length, off: offScreen.slice(0, 4).map((r) => ({ n: r.n, label: r.walletLabel, ledger: r.ledger })) });
    rec.step('🔴 no "[C6_AZTEC] Skip" line in any round: every frame reconciled against the board the client held',
      skipped().length === 0, { skipped: skipped().slice(0, 6) });
    const threw = rounds.filter((r) => r.threw > 0);
    const spoke = rounds.filter((r) => (r.saidError ?? []).length > 0);
    const teardown = rec.pageErrors.filter((e) => teardownThrow(e.text));
    console.log(`NOTE the client's own teardown throws (AZ2's speedMode, AZ3's gameManager.audio): ${teardown.length}`);
    rec.step('no round threw, and none put an error in the console',
      threw.length === 0 && spoke.length === 0 && rec.csp.length === 0,
      {
        threw: threw.slice(0, 3).map((r) => r.n), said: spoke.slice(0, 3).map((r) => ({ n: r.n, said: r.saidError })),
        csp: rec.csp.slice(0, 3), teardownThrows: teardown.length,
      });
    const refused = rounds.filter((r) => (r.refused ?? []).length > 0);
    rec.step('no call of the door came back 400 or worse, and every socket stayed on the site',
      refused.length === 0 && rec.foreign.length === 0 && rec.sockets.every((sock) => sock.host === cfg.host),
      {
        refused: refused.slice(0, 4).map((r) => ({ n: r.n, calls: r.refused })),
        foreign: rec.foreign.slice(0, 3), sockets: [...new Set(rec.sockets.map((sock) => `${sock.host}${sock.path}`))],
      });

    // The money, over the whole long play.
    const closing = gold();
    const money = books();
    rec.step('🔴 every transaction of the family sums to zero', unbalanced() === 0, { unbalanced: unbalanced() });
    rec.step('🔴 the ledger is the grant less every total bet plus every win',
      closing === opening - money.bet + money.won,
      { ledger: closing, opening, bet: money.bet, won: money.won, want: opening - money.bet + money.won });
  } finally {
    const failed = rec.steps.filter((step) => !step.ok);
    fs.writeFileSync(path.join(cfg.artifacts, `aztec-soak-${cfg.portal}.json`), JSON.stringify({
      portal: cfg.portal, clientCommit: cfg.clientCommit, playerId, wanted: SOAK_ROUNDS,
      buyAt: SOAK_BUY_AT, reloadAt: SOAK_RELOAD_AT, steps: rec.steps, rounds,
      csp: rec.csp, pageErrors: rec.pageErrors, thrown: rec.thrown, foreign: rec.foreign, httpErrors: rec.httpErrors,
      teardownThrows: rec.pageErrors.filter((e) => teardownThrow(e.text)).length,
      skipped: skipped(), sockets: rec.sockets,
      // A round is thirty cells of board a step: the calls are kept only when something went wrong with them.
      calls: failed.length > 0 ? rec.calls : rec.calls.slice(-20), console: failed.length > 0 ? rec.console : rec.console.slice(-40),
    }, null, 1));
    if (failed.length > 0) console.log(`---- the client last said ----\n${said(0, 80).join('\n')}`);
    await page.screenshot({ path: path.join(cfg.artifacts, `aztec-soak-${cfg.portal}.png`) }).catch(() => {});
    await context.close().catch(() => {});
    await browser.close().catch(() => {});
  }
}

const SOAK = env.E2E_AZTEC_SOAK === '1';
const phase = SOAK ? 'aztec-soak' : 'aztec-flow';
(SOAK ? soakRun : main)().then(() => {
  const failed = rec.steps.filter((s) => !s.ok).length;
  console.log(failed === 0 ? `PASS ${phase} ${cfg.portal}: ${rec.steps.length} steps` : `FAIL ${phase} ${cfg.portal}`);
  process.exit(failed === 0 ? 0 : 1);
}, (error) => {
  if (!(error instanceof StepFailed)) console.error(error);
  console.log(`FAIL ${phase} ${cfg.portal}: ${error.message}`);
  process.exit(1);
});
