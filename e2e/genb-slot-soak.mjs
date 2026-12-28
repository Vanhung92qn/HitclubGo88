// The cc30 slots played for a long time and fast: the phase slot-soak of e2e/genb-local.mjs, a build of either portal, in a browser.
// A slot's own flow plays each part of the game once, some thirty spins; a state the drawing reaches once in eighty spins is one it never
// sees. Khủng Long 633 stood still in exactly such a state (2026-12-28: a volcano blown after a step in which somebody ate, once in 80
// paid spins and once in 5 bought rounds), with its flow green on both portals. This one asks a single question of every slot: does the
// client ever stop asking while the server still waits for it?
// For each game, on a login of its own:
//   1. in from the tile, the engine's clock run E2E_SOAK_SPEED times as fast (cc.director's own delta time, so tweens, spines and
//      schedules all keep their order);
//   2. E2E_SOAK_SPINS paid spins, pressed on the game's own spin button the moment it may be pressed: most of them the server's own
//      draw, the rest ordered into the game's features (free rounds, jackpots, mini games) or bought, where the game sells them;
//   3. whatever the game puts up to be tapped is tapped, as an impatient player does;
//   4. nothing moved for E2E_SOAK_STALL seconds - neither the books nor the button - is a STALL: the last frames, the client's own errors
//      and a picture are kept, the page is loaded again, and the round has to go on from the join's resume;
//   5. every E2E_SOAK_RELOAD-th paid spin (0: none) the page is loaded again in the MIDDLE of its round - by turns one to six steps in,
//      and inside the next free round, up to eight steps after it opened - and the round has to go on without an error of the client's:
//      the resume frame has a shape of its own for every state a round can be left in, and a flow leaves one of them (633 left inside a
//      cascade of its free round threw on every bite, 2026-12-28);
//   6. a page that lost its connection is back in the lobby (the client closes its own main socket after ten seconds without an answer,
//      WSHandlerBase.update; those ten seconds are left at the real speed): the machine's doing, not the game's. It is counted apart (lost),
//      and the player walks in again. Back in the lobby with no socket lost, the game threw him out: that is a stall.
// E2E_SOAK: the games to play, comma separated (default: all of GAMES). The run is red if any game stalled.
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
  console.error('genb-slot-soak.mjs is run by e2e/genb-local.mjs');
  process.exit(2);
}
cfg.host = new URL(cfg.base).host;
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
const SPINS = Number(env.E2E_SOAK_SPINS ?? 120);
const SPEED = Number(env.E2E_SOAK_SPEED ?? 8);
const STALL_MS = Number(env.E2E_SOAK_STALL ?? 45) * 1_000;
const GAME_CAP_MS = Number(env.E2E_SOAK_CAP_MIN ?? 20) * 60_000;
const RELOAD_EVERY = Number(env.E2E_SOAK_RELOAD ?? 0);

// The game in the books, the client's id of its lobby tile, its spin button's node, and what an operator may order into its next spin
// (each version's own Orders class: the kinds differ from game to game). buys: the game sells its free round. grows: the cells of a board
// that grows inside the round.
const GAMES = [
  { game: 620, tile: 'kts_9985', spin: 'Canvas/g9985/GUI/NormalSpinButtonGroup/SlotButtonPrefab/SpinBtn', free: 2, jackpot: 1 },
  { game: 621, tile: 'kts_9831', spin: 'Canvas/g9831/MainGamePrefab/SlotButtonV2/Buttons/SpinBtn', free: 2, jackpot: 1 },
  { game: 622, tile: 'kts_9906', spin: 'Canvas/g9906/GUI/BottomElements/NormalButton/SlotButtonV2/Buttons/SpinBtn', free: 2, jackpot: 1 },
  { game: 623, tile: 'kts_9848', spin: 'Canvas/g9848/MainGamePrefab/SlotButtonV2/Buttons/SpinBtn', free: 2, jackpot: 1 },
  { game: 624, tile: 'kts_9998', spin: 'Canvas/g9998/MainGamePrefab/SlotButtonPrefab/SpinBtn', free: 2, jackpot: 1, extra: 3 },
  { game: 625, tile: 'kts_9999', spin: 'Canvas/g9999/MainGamePrefab/SlotButtonPrefab/SpinBtn', free: 2, jackpot: 1, extra: 3 },
  { game: 627, tile: 'kts_9987', spin: 'Canvas/g9987/MainGamePrefab/NormalSpinButtonGroup/SlotButtonPrefab/SpinBtn', free: 2, jackpot: 1 },
  { game: 628, tile: 'kts_9991', spin: 'Canvas/g9991/MainGamePrefab/SlotButtonPrefab/SpinBtn', free: 2, jackpot: 1 },
  { game: 629, tile: 'kts_9968', spin: 'Canvas/g9968/MainGamePrefab/SlotButtonNormal/Buttons/SpinBtn', free: 2, jackpot: 1, extra: 3 },
  { game: 630, tile: 'kts_9988', spin: 'Canvas/g9988/MainGamePrefab/SlotButtonPrefab/SpinBtn', free: 2, jackpot: 1, extra: 3 },
  { game: 631, tile: 'kts_9710', spin: 'Canvas/Director/ShakeNode/UIManager/NormalSpinButton/ButtonTouchArea', free: 2, jackpot: 1 },
  { game: 632, tile: 'kts_9697', spin: 'Canvas/Director/CameraHolder/UIManager/FG_1_9697/NormalSpinButton9697', free: 2, jackpot: 1 },
  { game: 633, tile: 'kts_9809', spin: 'Canvas/Director/UIManager/SlotButtonHolder/NormalSpinButton/ButtonTouchArea', free: 1, buys: true, grows: 25 },
  { game: 634, tile: 'kts_9775', spin: 'Canvas/Director/UIManager/NormalSpinButton', free: 2, jackpot: 1, buys: true },
];
const asked = (env.E2E_SOAK ?? '').split(',').map((id) => Number(id.trim())).filter(Boolean);
const games = asked.length ? GAMES.filter((g) => asked.includes(g.game)) : GAMES;
if (games.length === 0 || games.length < asked.length) {
  console.error(`E2E_SOAK names games of ${GAMES.map((g) => g.game).join(', ')}`);
  process.exit(2);
}

function query(statement) {
  // A connection the machine would not open ("Address already in use": its ports are everybody's, and a soak asks thousands of times) has
  // asked nothing yet, so it is asked again; what the database itself refuses is not.
  for (let left = 10; ; left--) {
    const run = spawnSync(cfg.psql, [cfg.pg, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
    if (run.status === 0) return run.stdout.trim();
    if (left === 0 || !/connection to server .* failed/s.test(run.stderr ?? '')) throw new Error(`psql: ${run.stderr}`);
    Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 500);
  }
}
const playerId = query(`SELECT id FROM identity.player WHERE username = '${cfg.username}'`);
const answerOf = (token) => query(`SELECT answer FROM identity.captcha WHERE token_hash = '\\x${crypto.createHash('sha256').update(token, 'utf8').digest('hex')}'::bytea AND used_at IS NULL`);
// The player's newest session of the game, as the books hold it: how many there are, and where the newest stands.
const booksOf = (game) => {
  const [count, id, version, status, next, won, bet] = query(
    `SELECT (SELECT count(*) FROM game.cc30_slot_session WHERE player_id = ${playerId} AND game_id = ${game}),
            s.public_id, s.version, s.status, coalesce(s.next_command::text, ''), s.won, s.total_bet
       FROM (SELECT 1) AS one LEFT JOIN LATERAL (SELECT * FROM game.cc30_slot_session
             WHERE player_id = ${playerId} AND game_id = ${game} ORDER BY id DESC LIMIT 1) AS s ON true`).split('|');
  return { count: Number(count), id: id || null, version: Number(version || 0), status: Number(status || 0), next, won: Number(won || 0), bet: Number(bet || 0) };
};
// What the books hold of the open round when the page is thrown away: whether its free round has begun, and how many cells the board has
// (633's grows from 25 to 64, and every size resumes on a board of its own).
const stoodOn = (game) => {
  const [free, state] = query(
    `SELECT EXISTS (SELECT 1 FROM game.cc30_slot_step WHERE session_id = s.id AND command = 3), s.state
       FROM game.cc30_slot_session AS s WHERE s.player_id = ${playerId} AND s.game_id = ${game} ORDER BY s.id DESC LIMIT 1`).split(/\|(.*)/s);
  const cells = /"[Cc]ells":\s*\[([^\]]*)\]/.exec(state ?? '');
  return { free: free === 't', cells: cells ? cells[1].split(',').length : null };
};
// The game's jackpots, the highest first: every version lets an order pop that one.
const tiersOf = (game) => query(`SELECT coalesce(string_agg(DISTINCT tier::text, ','), '') FROM game.cc30_slot_pool WHERE game_id = ${game}`)
  .split(',').filter(Boolean).map(Number).sort((a, b) => b - a);
// An operator's order for the next paid spin.
const order = (game, kind, tier = null) => query(
  `INSERT INTO game.cc30_slot_force (game_id, player_id, kind, tier, created_by) VALUES (${game}, ${playerId}, ${kind}, ${tier ?? 'NULL'}, 'e2e-soak')`);
// Whether the spin just played took it. One it did not fit goes on waiting (ICc30Slot.Fits), and stands in the way of every order after
// it (uq_cc30_slot_force_waiting): it is cancelled as the admin page cancels one. 🔴 Until this was here the soak counted the orders it
// PLACED as features it had played: seven jackpots and twenty free rounds of a game that had played two.
// (Counted by a SELECT over the UPDATE: psql prints an UPDATE's own tag after what it returns, so its text is never empty.)
const orderTaken = (game) => query(
  `WITH gone AS (UPDATE game.cc30_slot_force SET status = 3 WHERE game_id = ${game} AND player_id = ${playerId} AND status = 1 RETURNING id)
   SELECT count(*) FROM gone`) === '0';
// What was really played, by the client's own command, from the books: ng paid spins, fo choices, fg free spins, mg openings, rg respins,
// gg gambles.
const COMMANDS = { 1: 'ng', 2: 'fo', 3: 'fg', 4: 'mg', 5: 'rg', 6: 'gg' };
const playedOf = (game) => Object.fromEntries(query(
  `SELECT t.command, count(*) FROM game.cc30_slot_step AS t JOIN game.cc30_slot_session AS s ON s.id = t.session_id
    WHERE s.player_id = ${playerId} AND s.game_id = ${game} GROUP BY t.command ORDER BY t.command`)
  .split('\n').filter(Boolean).map((line) => line.split('|')).map(([command, count]) => [COMMANDS[command] ?? command, Number(count)]));
const unbalanced = () => Number(query(
  `SELECT count(*) FROM (SELECT t.id FROM ledger.transaction AS t JOIN ledger.entry AS e ON e.transaction_id = t.id
     WHERE t.reference_kind = 25 GROUP BY t.id HAVING sum(e.amount) <> 0) AS x`));
function openSwitch(game) {
  const run = spawnSync('dotnet', [cfg.workerDll, 'game-switch', String(game), 'open', '--by', 'e2e-soak', '--note', 'genb-slot-soak'], {
    encoding: 'utf8',
    cwd: path.dirname(cfg.workerDll),
    env: { ...env, ConnectionStrings__Platform: cfg.appConnection, Platform__Portal: cfg.portal, BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh' },
  });
  if (run.status !== 0) throw new Error(`game-switch ${game} (${run.status}): ${run.stdout} ${run.stderr}`);
}
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
async function until(check, timeoutMs, everyMs = 250) {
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
  // What belongs to the game's own bars and is never tapped to get past something.
  // (A trial button least of all: the next press would play for nothing, and the books would never hear of it.)
  const BARS = /LoadingScreen|trial|demo|spin|bet|buy|auto|turbo|setting|menu|back|home|info|help|history|rule|sound|music|minus|plus|max|promotion|denom|credit|line|TopElements|JackpotPrefab/i;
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
    pathOf(node) { const a = []; for (let n = node; n && n !== this.scene(); n = n.parent) a.unshift(n.name); return a.join('/'); },
    nodeAt(at) { let n = this.scene(); for (const name of at.split('/')) n = n && n.getChildByName(name); return n || null; },
    manager(name) {
      let c = this.cls(name);
      if (!c && typeof window.__require === 'function') {
        try { const m = window.__require(name); c = (m && m.default) || m; } catch (e) { c = null; }
      }
      if (!c) return null;
      return typeof c.getInstance === 'function' ? c.getInstance() : c.instance || null;
    },
    all(name) { const s = this.scene(); const c = this.cls(name); return s && c ? s.getComponentsInChildren(c) : []; },
    buttons() { const s = this.scene(); return s ? s.getComponentsInChildren(cc.Button).filter((b) => this.seen(b.node) && b.enabledInHierarchy && b.interactable) : []; },
    press(button) {
      if (!button || !this.seen(button.node) || !button.enabledInHierarchy || !button.interactable) return false;
      cc.Component.EventHandler.emitEvents(button.clickEvents, new cc.Event.EventCustom('touchend', true));
      button.node.emit('click', button);
      return true;
    },
    buttonWith(handler, data) { return this.buttons().find((b) => b.clickEvents.some((e) => e.handler === handler && (data === undefined || e.customEventData === data))) || null; },
    openGame(id) {
      const tile = this.buttonWith('onClickIConGame', id);
      if (tile) return this.press(tile) ? 'tile pressed' : null;
      const lobby = this.cls('LobbyViewController');
      const lvc = lobby && lobby.Instance;
      if (lvc && lvc.mapClickLobby && lvc.mapClickLobby.get(id) && typeof lvc.onClickIConGame === 'function') {
        lvc.onClickIConGame(null, id);
        return 'opened as a banner opens it';
      }
      return null;
    },
    state() {
      const gp = this.manager('GamePlayManager');
      const s = this.scene();
      const lobby = this.all('LobbyViewController').some((x) => x.isValid && x.enabledInHierarchy);
      return { scene: s ? s.name : null, loggedIn: Boolean(gp && gp.token), lobby, loginSeen: this.all('PopupDangNhap').some((x) => x.enabledInHierarchy && this.seen(x.node)) };
    },
    captchaToken() { const m = this.manager('CaptchaManager'); return m ? m.getToken() : null; },
    pressLogin() {
      const m = this.manager('CaptchaManager');
      return Boolean(m && m.data && m.data.auth > 0) && this.press(this.buttonWith('onClickDangNhap'));
    },
    logIn(username, password, captcha) {
      const p = this.all('PopupDangNhap').find((x) => x.enabledInHierarchy && this.seen(x.node));
      if (!p) return false;
      p.username.string = username;
      p.password.string = password;
      if (p.textBoxcaptcha) p.textBoxcaptcha.string = captcha;
      if (p.tgAutoLogin) p.tgAutoLogin.isChecked = false;
      return this.press(p.btnDangNhap);
    },
    // The engine's clock run faster: every tween, spine and schedule is fed the same longer step, so their order is the game's own.
    faster(times) {
      if (!window.cc || !cc.director || typeof cc.director.calculateDeltaTime !== 'function') return false;
      window.__soakSpeed = times;
      if (cc.director.__soaked) return true;
      const real = cc.director.calculateDeltaTime;
      cc.director.calculateDeltaTime = function soaked(now) { real.call(this, now); this._deltaTime *= window.__soakSpeed; };
      cc.director.__soaked = true;
      // 🔴 The client measures its own network patience on that clock: ten seconds without a pong and it closes its main socket and goes
      // back to the lobby (WSHandlerBase.update, timeAutoReconnect). Eight times as fast that is a second and a quarter, which any busy
      // machine takes now and then. Its socket handlers keep the real time.
      let handler = null;
      try { const m = window.__require('WSHandlerBase'); handler = (m && m.default) || m; } catch (e) { handler = null; }
      if (handler && handler.prototype && typeof handler.prototype.update === 'function') {
        const update = handler.prototype.update;
        handler.prototype.update = function patient(dt) { return update.call(this, dt / window.__soakSpeed); };
        return true;
      }
      return 'the network too';
    },
    spinButton(at) {
      const n = this.nodeAt(at);
      const own = n && n.getComponent(cc.Button);
      if (own && own.clickEvents.length) return own;
      // A prefab that puts the button a level down, or the handler on the touch area (the v3 scenes).
      return this.buttons().find((b) => b.clickEvents.some((e) => e.handler === 'onSpinClick')) || own || null;
    },
    look(at) {
      const n = this.nodeAt(at);
      const button = this.spinButton(at);
      const v3 = this.all('SlotButtonNormal').find((c) => c.isValid && c.node && c.node.activeInHierarchy) || null;
      const store = this.all('GameDataStore').find((c) => c.isValid) || null;
      const free = !v3 || v3.state === undefined || v3.state === null || v3.state === 0 || v3.state === 1;
      return {
        there: Boolean(n), shown: Boolean(n && this.seen(n)),
        spinnable: Boolean(n && this.seen(n) && button && button.interactable && button.enabledInHierarchy && free && !(store && store.isTrialMode)),
        v3: v3 ? v3.state : null,
      };
    },
    spin(at) { return this.press(this.spinButton(at)); },
    buyOpen() { return this.press(this.buttonWith('onBtnBuyFeature')); },
    buyConfirm() { return this.press(this.buttonWith('onBtnConfirm')); },
    // What stands in the way of the game: its own scene's buttons (Canvas/g9998…, Canvas/Director…: the lobby's floating mini-game wheel
    // stands over every scene) that are not the bars', and no tick box: an opening page's "do not show again" opens nothing.
    inTheWay() {
      return this.buttons().filter((b) => {
        const at = this.pathOf(b.node);
        return /^Canvas\/(g\d{4}|Director)/.test(at) && !BARS.test(at) && !(b instanceof cc.Toggle);
      });
    },
    // The player's tap on it: the free round's own button, else any of those.
    nudge() {
      const did = [];
      for (const c of this.all('SlotButtonFree')) {
        if (c.isValid && c.node && c.node.activeInHierarchy && typeof c.onTouchStart === 'function') { c.onTouchStart(); did.push('free spin'); }
      }
      const open = this.inTheWay();
      if (open.length) {
        const b = open[Math.floor(Math.random() * open.length)];
        if (this.press(b)) did.push(this.pathOf(b.node));
      }
      return did;
    },
  };
  window.__soak = h;
  const hook = () => {
    if (!window.cc || typeof cc._throw !== 'function') { setTimeout(hook, 50); return; }
    const thrown = cc._throw;
    cc._throw = function soakThrown(error) {
      try { window.__soakThrown(String((error && error.stack) || error).split('\n').slice(0, 4).join(' | ')); } catch (e) { /* closing */ }
      return thrown.apply(this, arguments);
    };
  };
  hook();
  // An error in a promise nobody waits for: it reaches neither cc._throw nor the console, and it is what stood 633 still.
  window.addEventListener('unhandledrejection', (e) => {
    try { window.__soakThrown(`rejected: ${String((e.reason && e.reason.stack) || e.reason).split('\n').slice(0, 4).join(' | ')}`); } catch (x) { /* closing */ }
  });
}

// ------------------------------------------------------------------------------------------------ a game
const ev = (page, fn, arg) => page.evaluate(fn, arg);
const state = (page) => ev(page, () => window.__soak?.state() ?? null).catch(() => null);

async function logIn(page) {
  // Only the answer is waited for, and for long: what the page still loads is what until() below looks at, and a machine opening two editors
  // kept both lanes from their pages for more than half a minute (28/12) - which says nothing about the game.
  await page.goto(cfg.base, { waitUntil: 'commit', timeout: 180_000 });
  let pressedAt = 0;
  const popup = await until(async () => {
    const s = await state(page);
    if (s?.loggedIn && s.lobby) return s; // loaded again while the login lives: the client comes up signed in
    if (s?.loginSeen && await ev(page, () => window.__soak.captchaToken()).catch(() => null)) return s;
    if (s && Date.now() - pressedAt > 5_000 && await ev(page, () => window.__soak.pressLogin()).catch(() => false)) pressedAt = Date.now();
    return null;
  }, 150_000);
  if (!popup) return false;
  if (popup.loggedIn && popup.lobby) return true;
  await page.waitForTimeout(1_200); // PopupDangNhap.checkTimeLogin drops a press within 1 s of the one before
  const captcha = answerOf(await ev(page, () => window.__soak.captchaToken()));
  await ev(page, ([u, p, c]) => window.__soak.logIn(u, p, c), [cfg.username, cfg.password, captcha]);
  return Boolean(await until(async () => { const s = await state(page); return s?.loggedIn && s.lobby; }, 90_000));
}

// In from the lobby until the server has answered the join and the game's spin button is there: the splash some versions open on asks for
// nothing until it is tapped (633), with the spin button already drawn behind it. A round left open comes back playing: a version that hides
// its spin button inside the free round (633) never shows it then, and the books going on (goesOn) say as much.
async function enter(page, entry, joins, goesOn = () => false) {
  const from = joins.count;
  const opened = await until(() => ev(page, (id) => window.__soak.openGame(id), entry.tile).catch(() => null), 30_000, 1_000);
  if (!opened) return { opened: null, there: false };
  let last = null;
  let nudgedAt = Date.now();
  const there = await until(async () => {
    last = await ev(page, (at) => window.__soak.look(at), entry.spin).catch(() => null);
    if (joins.count > from && ((last?.there && last.shown) || goesOn())) return last ?? {};
    if (Date.now() - nudgedAt > 3_000) { nudgedAt = Date.now(); await ev(page, () => window.__soak.nudge()).catch(() => null); }
    return null;
  }, 150_000, 500);
  // The opening page of some versions (622: "VÀO GAME") lies over a spin button that is already drawn. A spin pressed from under it is one
  // no player can press: the reels turn, and the free round waits for the page to be closed.
  const closed = [];
  if (there) {
    for (let quiet = 0; quiet < 3 && closed.length < 12;) {
      await sleep(700);
      const tapped = await ev(page, () => (window.__soak.inTheWay().length ? window.__soak.nudge() : [])).catch(() => []);
      if (tapped.length) { closed.push(...tapped); quiet = 0; } else quiet += 1;
    }
  }
  return { opened, there: Boolean(there), joined: joins.count > from, last, closed };
}

// The jackpot channel's own beat, every second or so: never what a round waits for.
const JACKPOTS = new Set(['jud', 'jackpot-updated']);
const redact = (text) => text.replace(/("(?:token|tkn|access_token|signature)"\s*:\s*")[^"]+/g, '$1…').replace(/(token=)[^&"\s]+/g, '$1…').slice(0, 6_000);

async function play(entry) {
  const { game } = entry;
  const told = { game, spins: 0, kinds: {}, played: {}, unfit: [], stalls: [], lost: [], refused: [], openWhileReady: [], reloads: [], errors: {}, resumed: 0, minutes: 0 };
  results.push(told);
  const errors = [];
  const frames = [];
  const joins = { count: 0 };
  const dropped = []; // when the client's main sockets closed
  const began = Date.now();
  const browser = await chromium.launch({
    headless: env.E2E_HEADED !== '1',
    executablePath: env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    args: cfg.siteAddress.hostname === new URL(cfg.base).hostname ? [] : [`--host-resolver-rules=MAP ${new URL(cfg.base).hostname} ${cfg.siteAddress.hostname}`],
  });
  const say = (line) => console.log(`     ${game} ${Math.round((Date.now() - began) / 1_000)} s: ${line}`);
  try {
    const context = await browser.newContext({ ...devices['Pixel 7 landscape'], ignoreHTTPSErrors: true });
    const caught = (text) => { errors.push({ at: Date.now() - began, text: String(text).slice(0, 700) }); };
    context.on('weberror', (e) => caught(String(e.error().stack ?? e.error().message).split('\n').slice(0, 4).join(' | ')));
    await context.exposeBinding('__soakThrown', (_, text) => caught(text));
    await context.addInitScript(installHelpers);
    const page = await context.newPage();
    page.on('websocket', (ws) => {
      if (!ws.url().includes('/socket.io/')) {
        ws.on('close', () => dropped.push(Date.now() - began));
        return;
      }
      // The cc30 door's own frames, decoded as the client decodes them; one decoder a connection.
      const decoder = createCc30Decoder();
      const keep = (direction) => ({ payload }) => {
        for (const m of decoder.push(direction, payload)) {
          if (m.kind !== 'message' || JACKPOTS.has(m.ev)) continue;
          if (direction === 'in' && String(m.ev).includes('join-game-result')) joins.count += 1;
          frames.push({ at: Date.now() - began, direction, ev: m.ev, data: redact(JSON.stringify(m.data ?? null)) });
          if (frames.length > 80) frames.shift();
        }
      };
      ws.on('framesent', keep('out'));
      ws.on('framereceived', keep('in'));
    });
    if (!await logIn(page)) { told.stopped = 'no login'; return; }
    const first = await enter(page, entry, joins);
    if (!first.there) {
      told.stopped = `the spin button never came: ${JSON.stringify(first)}`;
      await page.screenshot({ path: path.join(cfg.artifacts, `soak-${game}-never.png`) }).catch(() => {});
      return;
    }
    if (first.closed.length) say(`closed on the way in: ${JSON.stringify(first.closed)}`);
    const faster = await ev(page, (times) => window.__soak.faster(times), SPEED);
    if (faster !== true) say(`NOTE ${faster ? 'the client counts its network patience on the fast clock' : 'the clock could not be run faster'}`);
    const tiers = entry.jackpot ? tiersOf(game) : [];
    let jackpots = 0;
    let books = booksOf(game);
    let stamp = '';
    let movedAt = Date.now();
    let nudgedAt = Date.now();
    let readyAt = 0;
    let leaveAt = 0; // the version of the open session at which the page is loaded again; 0: not asked for
    let leaveFree = false; // the page is to be loaded again inside the next free round, wherever that opens
    let leaves = 0;
    // The page loaded again, and the round the books hold goes on: a step taken, the session closed or the button free.
    const comeBack = async () => {
      if (!await logIn(page)) return false;
      const stood = booksOf(game);
      const goesOn = () => { const b = booksOf(game); return b.version !== stood.version || b.status === 2; };
      await enter(page, entry, joins, goesOn);
      dropped.length = 0; // the sockets of the page just thrown away
      await ev(page, (times) => window.__soak.faster(times), SPEED).catch(() => null);
      return Boolean(await until(async () => {
        const seen = await ev(page, (p) => window.__soak.look(p), entry.spin).catch(() => null);
        if (goesOn() || seen?.spinnable) return true;
        await ev(page, () => window.__soak.nudge()).catch(() => null);
        return null;
      }, STALL_MS, 1_000));
    };
    while (told.spins < SPINS && Date.now() - began < GAME_CAP_MS) {
      const look = await ev(page, (at) => window.__soak.look(at), entry.spin).catch(() => null);
      books = booksOf(game);
      const now = `${books.count}:${books.version}:${books.status}:${look?.spinnable}`;
      if (now !== stamp) {
        stamp = now;
        movedAt = Date.now();
        readyAt = look?.spinnable ? Date.now() : 0;
      }
      if (look && !look.there && dropped.some((at) => Date.now() - began - at < 90_000) && (await state(page))?.lobby) {
        const lost = { at: Date.now() - began, afterSpins: told.spins, version: books.version, next: books.next, sockets: dropped.slice(-4) };
        told.lost.push(lost);
        lost.on = await comeBack();
        say(`the page lost its connection and went back to the lobby at command ${lost.next || 'none'}, step ${lost.version}; walked in again: ${lost.on ? 'the round goes on' : 'STILL standing'}`);
        if (!lost.on || told.lost.length >= 6) { told.stopped = lost.on ? 'the connection lost six times' : 'a round left by a lost connection does not go on'; break; }
        movedAt = Date.now();
        stamp = '';
        continue;
      }
      if (leaveFree && books.status === 1) {
        // A board that grows (633) is left grown and in the middle of a cascade: the resume with the most to get right, and by chance alone
        // nine loadings of fifty spins met it not once.
        const stood = stoodOn(game);
        if (stood.free && (!entry.grows || (stood.cells > entry.grows && books.next === '5'))) {
          leaveFree = false;
          leaveAt = entry.grows ? books.version : books.version + Math.floor(Math.random() * 9);
        }
      }
      if (leaveAt > 0 && books.status === 1 && books.version >= leaveAt) {
        const before = errors.length;
        const left = { at: Date.now() - began, afterSpins: told.spins, version: books.version, next: books.next, ...stoodOn(game) };
        told.reloads.push(left);
        leaveAt = 0;
        left.on = await comeBack();
        left.errors = errors.slice(before).map((e) => e.text).slice(0, 3);
        if (!left.on) {
          await page.screenshot({ path: path.join(cfg.artifacts, `soak-${game}-reload-${told.reloads.length}.png`) }).catch(() => {});
          say(`STILL standing after the page was loaded again at command ${left.next}, step ${left.version}: ${JSON.stringify(left.errors)}`);
          told.stopped = 'a round left in the middle does not go on';
          break;
        }
        movedAt = Date.now();
        stamp = '';
        continue;
      }
      if (look?.spinnable) {
        if (books.status === 1) {
          // The button is free while the books still wait for a step: a moment's overlap is the client's own, three seconds of it is not.
          if (Date.now() - readyAt > 3_000) {
            told.openWhileReady.push({ at: Date.now() - began, id: books.id, version: books.version, next: books.next, frames: frames.slice(-6) });
            say(`the spin button is free while the books wait for command ${books.next} of ${books.id}`);
          } else {
            await sleep(200);
            continue;
          }
        }
        const turn = told.spins;
        let kind = 'drawn';
        if (entry.buys && turn % 5 === 2) kind = 'bought';
        else if (turn % 4 === 1) kind = 'free';
        else if (tiers.length > 0 && turn % 12 === 7) kind = 'jackpot';
        else if (entry.extra && turn % 8 === 3) kind = 'extra';
        const tier = kind === 'jackpot' ? tiers[jackpots++ % tiers.length] : null;
        if (kind === 'free' || kind === 'jackpot' || kind === 'extra') order(game, entry[kind], tier);
        const before = books.count;
        let pressed;
        if (kind === 'bought') {
          pressed = await ev(page, () => window.__soak.buyOpen()).catch(() => false);
          if (pressed) pressed = Boolean(await until(() => ev(page, () => window.__soak.buyConfirm()).catch(() => false), 8_000, 200));
          if (!pressed) { kind = 'drawn'; pressed = await ev(page, (at) => window.__soak.spin(at), entry.spin).catch(() => false); }
        } else {
          pressed = await ev(page, (at) => window.__soak.spin(at), entry.spin).catch(() => false);
        }
        const taken = await until(() => { const b = booksOf(game); return b.count > before ? b : null; }, 12_000, 150);
        if (!orderTaken(game) && taken) {
          // The spin was played, the order was not for it: a tier this bet does not reach is not asked for again.
          told.unfit.push(tier === null ? kind : `${kind} ${tier}`);
          if (tier !== null) tiers.splice(tiers.indexOf(tier), 1);
          kind = 'drawn';
        }
        if (!taken) {
          await page.screenshot({ path: path.join(cfg.artifacts, `soak-${game}-refused-${told.refused.length + 1}.png`) }).catch(() => {});
          told.refused.push({ at: Date.now() - began, kind, pressed, errors: errors.slice(-3), frames: frames.slice(-6) });
          say(`a ${kind} spin the books never took (pressed: ${pressed}); last heard: ${frames.slice(-3).map((f) => `${f.direction} ${f.ev} ${f.data.slice(0, 160)}`).join(' // ')}`);
          if (told.refused.length >= 5) { told.stopped = 'five spins refused'; break; }
          say(`tapped ${JSON.stringify(await ev(page, () => window.__soak.nudge()).catch(() => null))}`);
          await sleep(1_500);
          continue;
        }
        told.spins += 1;
        told.kinds[kind] = (told.kinds[kind] ?? 0) + 1;
        leaveAt = 0;
        if (RELOAD_EVERY > 0 && told.spins % RELOAD_EVERY === 0) {
          if (leaves++ % 2 === 0) leaveAt = 1 + Math.floor(Math.random() * 6);
          else leaveFree = true;
        }
        if (told.spins % 30 === 0) say(`${told.spins} spins, ${JSON.stringify(playedOf(game))}, ${told.stalls.length} stalls, ${errors.length} errors`);
        movedAt = Date.now();
        nudgedAt = Date.now();
        continue;
      }
      // Not pressable: the round is being played. After two quiet seconds a tap, as a player gives it; after STALL_MS of nothing, a stall.
      if (Date.now() - Math.max(movedAt, nudgedAt) > 2_000) {
        nudgedAt = Date.now();
        await ev(page, () => window.__soak.nudge()).catch(() => null);
        const size = page.viewportSize();
        if (size) await page.mouse.click(size.width * (0.35 + Math.random() * 0.3), size.height * (0.35 + Math.random() * 0.3)).catch(() => {});
      }
      if (Date.now() - movedAt > STALL_MS) {
        const at = told.stalls.length + 1;
        await page.screenshot({ path: path.join(cfg.artifacts, `soak-${game}-stall-${at}.png`) }).catch(() => {});
        const stall = { at: Date.now() - began, afterSpins: told.spins, books, look, errors: errors.slice(-3), frames: frames.slice(-10) };
        told.stalls.push(stall);
        say(`STALL ${at}: ${JSON.stringify({ books, look, error: errors[errors.length - 1]?.text?.slice(0, 200) ?? null })}`);
        // The player's way out: the page loaded again, and the round goes on from the join's resume.
        const on = await comeBack();
        stall.resumed = on;
        if (on) told.resumed += 1;
        say(`after loading the page again: ${on ? 'the round goes on' : 'STILL standing'}`);
        if (!on || told.stalls.length >= 6) { told.stopped = on ? 'six stalls' : 'stands still even after the page is loaded again'; break; }
        movedAt = Date.now();
        stamp = '';
      }
      await sleep(250);
    }
  } catch (error) {
    told.stopped = `the soak stopped: ${String(error?.stack ?? error).slice(0, 400)}`;
  } finally {
    told.minutes = Math.round((Date.now() - began) / 6_000) / 10;
    told.played = playedOf(game);
    // Errors by their text, digits apart: how many of each, and the first one whole.
    for (const e of errors) {
      const key = e.text.replace(/\d+/g, '#').slice(0, 160);
      (told.errors[key] ??= { count: 0, first: e.text, at: e.at }).count += 1;
    }
    await browser.close().catch(() => {});
    const bad = told.stalls.length > 0 || Boolean(told.stopped) || told.openWhileReady.length > 0;
    console.log(`${bad ? 'FAIL' : 'PASS'} ${game} ${JSON.stringify({ spins: told.spins, kinds: told.kinds, played: told.played, unfit: told.unfit, stalls: told.stalls.length, resumed: told.resumed, lost: told.lost.length,
      reloads: told.reloads.map((r) => `${r.next}@${r.version}${r.free ? ' free' : ''}${r.cells ? ` ${r.cells}` : ''}${r.on ? '' : ' STOOD'}${r.errors?.length ? ' threw' : ''}`),
      openWhileReady: told.openWhileReady.length, refused: told.refused.length, errors: Object.values(told.errors).map((e) => `${e.count}× ${e.first.slice(0, 120)}`), stopped: told.stopped ?? null, minutes: told.minutes })}`);
    fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-slot-soak.json`), JSON.stringify({ portal: cfg.portal, spins: SPINS, speed: SPEED, results }, null, 1));
  }
}

const results = [];
for (const entry of games) {
  openSwitch(entry.game);
  await play(entry);
}
const loose = unbalanced();
console.log(`${loose === 0 ? 'PASS' : 'FAIL'} the family's transactions all sum to zero: ${loose} do not`);
const ok = loose === 0 && results.every((r) => r.stalls.length === 0 && !r.stopped && r.openWhileReady.length === 0);
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-slot-soak: ${results.filter((r) => r.stalls.length === 0 && !r.stopped).length} of ${games.length} games never stood still`);
process.exit(ok ? 0 : 1);
