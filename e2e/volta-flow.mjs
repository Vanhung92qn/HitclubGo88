#!/usr/bin/env node
// Volta (gid 313, the bundle volta_game) on the REAL client, on this machine (docs/THIET-KE-VOLTA.md §B.6 G4): run by e2e/volta-local.mjs.
// The flow lays the matches as the feed writes them — the provider's match into game.volta_match (teams, start = the Dealer round's
// close, the clip's link, the hash; its finish and result code once decided) and the Dealer round by the worker's live-fake-round 313
// (result "<home>\t<away>\t1\t0" or "…\t0\t1": the golden goal) — and keeps the feed's row fresh. A first match is laid and decided before
// the page comes. Then one player boots the client, signs up through the lobby's RegisterPopup and opens Volta from the lobby:
//   * patch #54: no id?command=loginAccessToken at all; the first get-token is answered status 500 (as a dead access token is): the page
//     renews the lobby's access token with its refresh token and asks again — and the game opens;
//   * the page's REST (/volta/sbconfig, /volta/setting?agentId=32, /volta?…, /volta/statistics, /volta/history …) and its socket /ws/volta
//     ({t:"current"} once a second) show the match: both teams, "#<match>", 1.98 on both sides, a countdown;
//   * a 50,000 chip on the home side through the page's own chip panel and button: POST /volta/place-bet, the success popup's stake, the
//     side's own label, the side's total and people (field 24); the ledger takes it, the balance label follows (the page asks getBalanceUser);
//   * a chat line on /ws/sport (room "volta") comes back under the player's name;
//   * the match starts: betting stops ("watch"), the video is asked (get-live-link ⇒ the clip's link) and plays in the page's iframe —
//     /volta/player/?link=… goes on (302) to the provider's player page (here a stand-in on another https origin, answered by
//     page.route) — under the player site's CSP, with no violation;
//   * the golden goal for the home side: "+99,000" on the board, the ledger +49,000 net, the balance label follows;
//   * the ranking popup (REST, no token) ranks the player's day, +49,000; the bet history popup lists the ticket "#<match>", 50,000, +99,000;
//   * a second match: 20,000 on the away side, the page loaded again in the middle of it and Volta opened again: the side still shows the
//     stake; its Dealer never decides (the fake round is stopped): the core voids it after its void-after (one minute here) and the ledger
//     gives the 20,000 back;
//   * every frame of both sockets JSON, no page error, no request off the site but the player page's stand-in.
// With E2E_VIRTUAL=1 the side totals hold the virtual guests' chips: the flow checks our money in the database alone.
//
// Environment:
//   BASE_URL, E2E_PG, E2E_PSQL, E2E_WORKER_DLL, E2E_WORKER_ENV, E2E_VIRTUAL   set by e2e/volta-local.mjs
//   E2E_ARTIFACTS_DIR   where to write the artifacts
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawn, spawnSync } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const SIGNUP_GRANT = Number(process.env.E2E_SIGNUP_GRANT ?? 10_000_000);
const VOLTA = 313;                          // base Define.ts
const BOOT_TIMEOUT_MS = 90_000;
const STEP_TIMEOUT_MS = 20_000;
const JOIN_TIMEOUT_MS = 90_000;
const RESULT_TIMEOUT_MS = 60_000;
const VOID_TIMEOUT_MS = 150_000;            // the host's void-after for 313 is one minute here (e2e/volta-local.mjs)
const VIRTUAL = process.env.E2E_VIRTUAL === '1';
// The provider's player page's stand-in: a server of e2e/volta-local.mjs on another https origin (the feed's video base; a route cannot
// answer it — the iframe reaches it by our 302, and Chromium routes no redirected request).
const PLAYER_ORIGIN = process.env.E2E_PLAYER_ORIGIN;

const baseUrl = process.env.BASE_URL;
const artifacts = process.env.E2E_ARTIFACTS_DIR;
if (!baseUrl || !artifacts || !process.env.E2E_PG || !process.env.E2E_WORKER_DLL || !process.env.E2E_WORKER_ENV || !PLAYER_ORIGIN) {
  console.error('BASE_URL, E2E_ARTIFACTS_DIR, E2E_PG, E2E_WORKER_DLL, E2E_WORKER_ENV and E2E_PLAYER_ORIGIN are required (run e2e/volta-local.mjs)');
  process.exit(2);
}

const started = Date.now();
const rec = {
  steps: [],
  frames: [],          // every frame of /ws/volta and /ws/sport: { atMs, socket, direction, frame }
  sockets: [],         // every socket opened: { atMs, socket }
  identity: [],        // every /id command asked: { atMs, command }
  tokens: [],          // every get-token: { atMs, answered }
  bets: [],            // every place-bet: { atMs, body }
  players: [],         // every request of the player page's stand-in: { atMs, url }
  csp: [],             // every CSP violation the page saw
  liveLinks: [],       // every get-live-link answer: { atMs, status, body }
  allSockets: [],      // every socket of the page: { atMs, path, received }
  pageErrors: [],
  foreign: [],
  fakes: [],
  now: () => Date.now() - started,
  step(name, ok, detail) {
    this.steps.push({ atMs: this.now(), name, ok: Boolean(ok), detail: detail ?? null });
    console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${ok || detail === undefined ? '' : ` — ${JSON.stringify(detail).slice(0, 700)}`}`);
    return Boolean(ok);
  },
  match(id) { return this.frames.filter((f) => f.socket === 'match' && f.direction === 'in' && f.event?.['8'] === id); },
  chat(command) { return this.frames.filter((f) => f.socket === 'chat' && f.direction === 'in' && f.frame?.command === command); },
};

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

async function waitFor(page, predicate, arg, timeoutMs) {
  try {
    await page.waitForFunction(predicate, arg, { timeout: timeoutMs, polling: 100 });
    return true;
  } catch {
    return false;
  }
}

async function waitUntil(test, timeoutMs, everyMs = 100) {
  const until = Date.now() + timeoutMs;
  for (;;) {
    const value = test();
    if (value) return value;
    if (Date.now() >= until) return null;
    await sleep(everyMs);
  }
}

function psql(statement) {
  const run = spawnSync(process.env.E2E_PSQL ?? 'C:/pg-test/pgsql/bin/psql.exe', [process.env.E2E_PG, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${(run.stderr ?? '').slice(0, 400)}`);
  return run.stdout.trim();
}

const balanceOf = (username) => Number(psql(`SELECT a.balance FROM ledger.account AS a JOIN identity.player AS p ON p.id = a.owner_id
                                              WHERE a.kind = 1 AND p.username = '${username.replace(/[^a-z0-9]/g, '')}'`));

// The feed's row: the provider's player page (the video base) and its last frame — three silent minutes put the game in maintenance.
const keepFeed = () => psql(`INSERT INTO game.volta_feed (game_id, video_base, last_frame_at) VALUES (${VOLTA}, '${PLAYER_ORIGIN}', now())
                               ON CONFLICT (game_id) DO UPDATE SET video_base = EXCLUDED.video_base, last_frame_at = EXCLUDED.last_frame_at`);

// One match as the feed writes it: the Dealer round by the worker's own command (it opens, waits its betting time and the reveal, then
// reveals), the provider's match on it — its start the round's close —, and once decided its finish and result code.
async function layMatch(home, away, homeWins, betSeconds, revealAfter) {
  const before = Number(psql(`SELECT COALESCE(max(session_id), 0) FROM game.live_round WHERE game_id = ${VOLTA}`));
  const raw = `${home}\t${away}\t${homeWins ? 1 : 0}\t${homeWins ? 0 : 1}`;
  const dll = process.env.E2E_WORKER_DLL;
  const child = spawn('dotnet', [dll, 'live-fake-round', String(VOLTA), '--result', raw, '--bet-seconds', String(betSeconds), '--reveal-after', String(revealAfter)],
    { cwd: path.dirname(dll), env: { ...process.env, ...JSON.parse(process.env.E2E_WORKER_ENV) }, stdio: ['ignore', 'pipe', 'pipe'] });
  const fake = { home, away, homeWins, out: '', err: '', code: null, child };
  child.stdout.on('data', (data) => { fake.out += data; });
  child.stderr.on('data', (data) => { fake.err += data; });
  fake.done = new Promise((resolve) => child.on('exit', (code) => { fake.code = code; resolve(code); }));
  rec.fakes.push(fake);

  const opened = await waitUntil(() => psql(`SELECT session_id || '|' || to_char(bet_close_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.MS"Z"')
                                               FROM game.live_round WHERE game_id = ${VOLTA} AND session_id > ${before} ORDER BY session_id DESC LIMIT 1`) || null, 60_000, 200);
  if (!opened) return fake;
  const [session, closesAt] = opened.split('|');
  fake.session = Number(session);
  fake.closesAt = Date.parse(closesAt);
  psql(`INSERT INTO game.volta_match (game_id, event_id, home, away, starts_at, video_link, hash)
        VALUES (${VOLTA}, ${session}, '${home}', '${away}', '${closesAt}', 'https://clip.volta.test/${session}.m3u8', 'e2e-hash-${session}')`);
  fake.decided = fake.done.then((code) => {
    if (code === 0) {
      psql(`UPDATE game.volta_match SET finishes_at = now(), result_code = 'e2e_{${homeWins ? 1 : 0},${homeWins ? 0 : 1}}_e2e', updated_at = now()
             WHERE game_id = ${VOLTA} AND event_id = ${session}`);
    }
    return code;
  });
  return fake;
}

// Runs in the page before any of its scripts: the client's own objects, found by their registered class names.
function pageHelpers() {
  window.__csp = [];
  document.addEventListener('securitypolicyviolation', (e) => window.__csp.push({ directive: e.effectiveDirective, blocked: String(e.blockedURI).slice(0, 200) }));
  window.__vt = {
    cls(name) { return window.cc && cc.js.getClassByName(name); },
    component(name) {
      const cls = this.cls(name);
      const scene = window.cc && cc.director.getScene();
      return cls && scene ? scene.getComponentsInChildren(cls).find((c) => c.node && c.node.activeInHierarchy) || null : null;
    },
    anyComponent(name) {
      const cls = this.cls(name);
      const scene = window.cc && cc.director.getScene();
      return cls && scene ? scene.getComponentsInChildren(cls)[0] || null : null;
    },
    digits(text) { const d = String(text ?? '').replace(/\D/g, ''); return d === '' ? null : Number(d); },
    lobby() { const c = this.cls('LobbyViewController'); return c ? c.instance : null; },
    toast() { const c = this.cls('NotiView'); const n = c && (c.instance || (c.getInstance && c.getInstance())); return n && n.message ? n.message.string : null; },
    lobbyState() {
      const lobby = this.lobby();
      return {
        ready: Boolean(lobby),
        loggedIn: Boolean(lobby && lobby.loggedin_node && lobby.loggedin_node.active),
        name: lobby && lobby.lb_name ? lobby.lb_name.string : null,
        gold: lobby && lobby.lb_tien ? this.digits(lobby.lb_tien.string) : null,
      };
    },
    playGame(gid) { this.lobby().playGame(gid); },
    popup() { return this.anyComponent('VoltaPopup'); },
    notice() { const c = this.cls('VoltaNotiPopup'); const n = c && c.getInstance && c.getInstance(); return n && n.mess ? n.mess.string : null; },
    board() {
      const p = this.popup();
      const login = this.cls('VoltaLogin') && this.cls('VoltaLogin').getInstance();
      if (!p || !p.infoList) return { open: false, initOk: Boolean(login && login._initOk) };
      const info = p.infoList[1];
      const tv = p.infoList[0];
      const menu = this.anyComponent('VoltaMenuPopup');
      const http = this.cls('VoltaHttpManager').getInstance();
      const winLabel = p.win && p.win.getComponentInChildren && p.win.getComponentInChildren(cc.Label);
      return {
        open: Boolean(p.isShowing),
        initOk: Boolean(login && login._initOk),
        state: p._state,
        eventId: p._eventCurrent ? p._eventCurrent.eventId : null,
        home: info.home.string,
        away: info.away.string,
        id: info.eventId.string,
        countdown: tv.countdown.string,
        homeOdds: p.homeOdds.string,
        awayOdds: p.awayOdds.string,
        homeMoney: this.digits(info.homeMoney.string),
        awayMoney: this.digits(info.awayMoney.string),
        homeUser: this.digits(info.homeUser.string),
        awayUser: this.digits(info.awayUser.string),
        homeSuccess: this.digits(p.homeSuccess.string),
        awaySuccess: this.digits(p.awaySuccess.string),
        canBet: Boolean(p._isVoltaBettingEnable),
        balance: menu ? this.digits(menu.moneyLabel.string) : null,
        balanceK: http ? http.user_balance_x1k : null,
        win: p.win && p.win.active && winLabel ? winLabel.string : null,
        notice: this.notice(),
        video: p.tv ? p.tv.url : null,
        md5: p.md5 ? p.md5.string : null,
      };
    },
    chip(value) {
      const panel = this.popup().chipPanel;
      const index = panel.chip_items.findIndex((item) => item.value === value);
      if (index < 0) return false;
      panel.currentIndex = index;
      panel.selectedChip();
      return panel.getSelectedBetValue() === value;
    },
    tap(side) { const p = this.popup(); const button = side === 'home' ? p.homeBet : p.awayBet; button.node.emit('click', button); return true; },
    // The success popup's labels the scene wires (some of its labels are not, r005/VoltaSuccessPopup.ts:193-277): stake and winnings
    // read from the place-bet answer's selections[0].
    success() {
      const cls = this.cls('VoltaSuccessPopup');
      const scene = window.cc && cc.director.getScene();
      const text = (label) => (label && typeof label.string === 'string' ? label.string : null);
      const shown = cls && scene ? scene.getComponentsInChildren(cls).filter((c) => c.node.activeInHierarchy && c.money) : [];
      const s = shown[0];
      return s ? { team: text(s.team), odds: text(s.odds), money: text(s.money), refund: text(s.refund), shown: shown.length } : null;
    },
    say(text) {
      const c = this.cls('VoltaChatController');
      const ctrl = c && c._instance;
      ctrl.chatEditBox.string = text;
      ctrl.chatEditBox.node.emit('editing-did-ended', ctrl.chatEditBox);
      return true;
    },
    shownChat() {
      const view = this.cls('VoltaChatView').getInstance();
      const item = this.cls('VoltaChatItemView');
      return view.loaded_chat_items.filter((node) => node.active).map((node) => node.getComponent(item)).filter(Boolean).map((row) => row.lbl_txt_message.string);
    },
    click(member) { const p = this.popup(); const b = p[member]; (b.node || b).emit('click', b); return true; },
    rows(popup) {
      const list = this.popup()[popup];
      return list && list.node.activeInHierarchy ? list.histortItemList.filter((row) => row.node.activeInHierarchy).map((row) => ({
        one: row.text1Label ? row.text1Label.string : null, two: row.text2Label ? row.text2Label.string : null, three: row.text3Label ? row.text3Label.string : null,
        home: row.homeLabel ? row.homeLabel.string : null, away: row.awayLabel ? row.awayLabel.string : null,
      })) : null;
    },
    // What the TV is doing (r006/VoltaPopup.ts requestTiviVideo / updateTV).
    tvState() {
      const p = this.popup();
      return p ? { state: p._state, link: p.requestVideoLink, h5: p.h5Link, watching: p.flagWatchingTv, retries: p.requestRetryCount,
        url: p.tv && p.tv.url, active: Boolean(p.tv && p.tv.node.active), stopped: p.stopCheckingMiniGame, focus: p.onApplicationFocus } : null;
    },
    // Every update-money the page hears (the menu sets its balance from it, r005/VoltaMenuPopup.ts:93-95).
    watchMoney() {
      if (window.__moneyWatched) return true;
      window.__moneyWatched = true;
      window.__money = [];
      cc.systemEvent.on('update-money', (t) => window.__money.push(Array.isArray(t) ? { array: true, type: t[0], cmd: t[1] && t[1].cmd } : t));
      return true;
    },
    // When the page's betting went off for each match (sampled every 100 ms, wall clock): the lock is measured where it happens.
    watchBetting() {
      if (window.__bettingWatched) return true;
      window.__bettingWatched = true;
      window.__betOn = {};
      window.__betOff = {};
      setInterval(() => {
        const p = this.popup();
        const id = p && p._eventCurrent && p._eventCurrent.eventId;
        if (!id) return;
        if (p._isVoltaBettingEnable) window.__betOn[id] = true;
        else if (window.__betOn[id] && !window.__betOff[id]) window.__betOff[id] = Date.now();
      }, 100);
      return true;
    },
    hideRows(popup) { const list = this.popup()[popup]; list.hide && list.hide(0); return true; },
    // The success popup as the page shows it: what show() is given (r006/VoltaBetting.ts:122-136 — the place-bet answer, the bet's odds and
    // teams). This scene wires none of its money labels (r005/VoltaSuccessPopup.ts:222-224 sets them only when wired), so its show is the
    // page's own word that the bet was taken.
    watchSuccess() {
      const cls = this.cls('VoltaSuccessPopup');
      if (!cls) return false;
      if (cls.prototype.__watched) return true;
      cls.prototype.__watched = true;
      window.__success = [];
      const show = cls.prototype.show;
      cls.prototype.show = function (...args) {
        const answer = show.apply(this, args);
        const text = (label) => (label && typeof label.string === 'string' ? label.string : null);
        const given = args[0] || {};
        const selection = given.data && given.data.selections && given.data.selections[0];
        window.__success.push({ ticketId: given.data ? given.data.ticketId : null, stake: selection ? selection.stake : null, winnings: selection ? selection.winnings : null,
          odds: given.odds ?? null, money: text(this.money) });
        return answer;
      };
      return true;
    },
    // The chat box's own state (r002/VoltaChatView.ts isUpdatable, loadChatHistory; r002/VoltaChatController.ts chatArray).
    chatState() {
      const ctrlCls = this.cls('VoltaChatController');
      const ctrl = ctrlCls && ctrlCls._instance;
      const viewCls = this.cls('VoltaChatView');
      const view = ctrl && ctrl.chatView && ctrl.chatView.getComponent(viewCls);
      return {
        controller: Boolean(ctrl), view: Boolean(view), same: Boolean(view) && view === viewCls.getInstance(),
        shown: Boolean(view && view.node.activeInHierarchy), loaded: view ? view.is_loaded_history : null, dirty: view ? view.is_chat_layout_dirty : null,
        scrolling: view ? view.isScrolling : null, held: ctrl ? ctrl.chatArray.length : null, items: view ? view.loaded_chat_items.length : null,
        active: view ? view.loaded_chat_items.filter((node) => node.active).length : null,
      };
    },
  };
}

async function main() {
  await fs.mkdir(artifacts, { recursive: true });
  const browser = await chromium.launch({ headless: process.env.E2E_HEADED !== '1' });
  const context = await browser.newContext({ viewport: { width: 1280, height: 720 }, serviceWorkers: 'block', ignoreHTTPSErrors: true });
  const origin = new URL(baseUrl).origin;
  context.on('request', (request) => {
    const url = new URL(request.url());
    if (url.origin === PLAYER_ORIGIN) {
      rec.players.push({ atMs: rec.now(), url: request.url() });
      return;
    }
    if (['http:', 'https:'].includes(url.protocol) && url.origin !== origin) rec.foreign.push({ atMs: rec.now(), url: `${url.origin}${url.pathname}` });
    if (url.pathname === '/id' && url.searchParams.get('command')) rec.identity.push({ atMs: rec.now(), command: url.searchParams.get('command') });
    if (url.pathname.endsWith('/volta/place-bet')) rec.bets.push({ atMs: rec.now(), body: request.postData() });
  });
  context.on('weberror', (e) => rec.pageErrors.push({ atMs: rec.now(), text: `${e.error().name}: ${e.error().message}`.slice(0, 500) }));
  await context.addInitScript(pageHelpers);

  // Patch #54: get-token passes through, but when armed ONE is answered status 500, as a dead access token is.
  let refuseToken = false;
  await context.route((url) => url.pathname.startsWith('/gw/live/sport') && url.searchParams.get('command') === 'get-token', async (route) => {
    if (refuseToken) {
      refuseToken = false;
      rec.tokens.push({ atMs: rec.now(), answered: 500 });
      await route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ status: 500, data: { message: 'Phiên đăng nhập đã hết' } }) });
      return;
    }

    rec.tokens.push({ atMs: rec.now(), answered: 'server' });
    await route.continue();
  });

  const page = await context.newPage();
  page.on('response', async (response) => {
    if (!response.url().includes('/volta/streaming/get-live-link/')) return;
    rec.liveLinks.push({ atMs: rec.now(), status: response.status(), body: await response.text().catch(() => null) });
  });
  page.on('websocket', (ws) => {
    const url = new URL(ws.url());
    const any = { atMs: rec.now(), path: url.pathname, received: 0 };
    rec.allSockets.push(any);
    ws.on('framereceived', () => { any.received += 1; });
    const socket = { '/ws/volta': 'match', '/ws/sport': 'chat' }[url.pathname];
    if (!socket) return;
    rec.sockets.push({ atMs: rec.now(), socket });
    const hear = (direction) => (event) => {
      const text = typeof event.payload === 'string' ? event.payload : Buffer.from(event.payload).toString('utf8');
      if (socket === 'chat' && /^\[7,/.test(text)) return;   // the page's ping [7,"Simms",N,0]: no answer is asked for
      if (socket === 'match' && /^ping_\d+$/.test(text)) return;
      let frame = null;
      let event_ = null;
      try {
        frame = JSON.parse(text);
        if (socket === 'match' && frame.t === 'current') event_ = JSON.parse(frame.d)?.[0]?.['2']?.[0] ?? null;
      } catch {
        frame = { notJson: true, length: text.length };
      }
      rec.frames.push({ atMs: rec.now(), socket, direction, frame, event: event_ });
    };
    ws.on('framesent', hear('out'));
    ws.on('framereceived', hear('in'));
  });
  page.on('dialog', (d) => d.dismiss().catch(() => {}));

  const stamp = String(Date.now());
  const player = { username: `vt${stamp.slice(-8)}`, password: 'secret123', displayName: `volta${stamp.slice(-5)}` };
  let ok = true;
  const shot = async (name) => page.screenshot({ path: path.join(artifacts, `${name}.png`) }).catch(() => {});
  const board = () => page.evaluate(() => window.__vt.board());
  keepFeed();
  const feedTimer = setInterval(() => { try { keepFeed(); } catch { /* the next one */ } }, 20_000);

  try {
    // A first match, decided before the page comes: Napoli – Tottenham, the away side's golden goal.
    const first = await layMatch('Napoli', 'Tottenham', false, 3, 1);
    ok = rec.step('a first match is laid and decided', await first.decided === 0 && first.session > 0, { code: first.code, err: first.err.slice(-300) }) && ok;
    if (!ok) return 1;

    await page.goto(baseUrl, { waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
    ok = rec.step('the lobby is ready, logged out', await waitFor(page, () => {
      const s = window.__vt && window.__vt.lobbyState();
      const popups = window.__vt && window.__vt.cls('PopupController');
      return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
    }, null, BOOT_TIMEOUT_MS)) && ok;
    if (!ok) return 1;

    await page.evaluate(() => { const lobby = window.__vt.lobby(); lobby.btn_register.node.emit('click', lobby.btn_register); });
    ok = rec.step('the register popup opens', await waitFor(page, () => Boolean(window.__vt.component('RegisterPopup')), null, STEP_TIMEOUT_MS)) && ok;
    if (!ok) return 1;
    await page.evaluate((p) => {
      const r = window.__vt.component('RegisterPopup');
      r.edtBox_username.string = p.username;
      r.edtBox_password.string = p.password;
      r.edtBox_retype_password.string = p.password;
      r.edtBox_displayname.string = p.displayName;
      r.registerAcc();
    }, player);
    ok = rec.step('signed up: the lobby shows the name and the grant', await waitFor(page, ({ name, grant }) => {
      const s = window.__vt.lobbyState();
      return s.loggedIn && s.name === name && s.gold === grant;
    }, { name: player.displayName, grant: SIGNUP_GRANT }, STEP_TIMEOUT_MS), await page.evaluate(() => ({ ...window.__vt.lobbyState(), toast: window.__vt.toast() }))) && ok;
    if (!ok) return 1;

    // The match to play: Portugal – England, the home side's golden goal. Its betting outlasts the game's opening.
    const second = await layMatch('Portugal', 'England', true, 110, 40);
    ok = rec.step('the second match is laid: the Dealer round and the provider\'s match on it', second.session > first.session, { err: second.err.slice(-300) }) && ok;
    if (!ok) return 1;

    refuseToken = true;
    const identityBefore = rec.identity.length;
    await page.evaluate((gid) => window.__vt.playGame(gid), VOLTA);
    ok = rec.step('Volta opens from the lobby on the lobby\'s session and shows the match: its teams, "#<match>", 1.98 both sides, a countdown',
      await waitFor(page, ({ id }) => {
        const b = window.__vt.board();
        return b.open && b.initOk && b.state === 'bet' && b.eventId === id && b.home === 'Portugal' && b.away === 'England' && b.id === `#${id}`
          && b.homeOdds === '1.98' && b.awayOdds === '1.98' && Number(b.countdown) > 20 && b.canBet;
      }, { id: second.session }, JOIN_TIMEOUT_MS), { board: await board(), notice: await page.evaluate(() => window.__vt.notice()), tokens: rec.tokens }) && ok;
    if (!ok) return 1;
    await shot('1-match');
    await page.evaluate(() => window.__vt.watchMoney() && window.__vt.watchSuccess() && window.__vt.watchBetting());

    const asked = rec.identity.slice(identityBefore).map((i) => i.command);
    ok = rec.step('patch #54: no loginAccessToken; the dead token (get-token 500) renewed once with the lobby\'s refresh token, get-token asked again',
      !rec.identity.some((i) => i.command === 'loginAccessToken') && asked.filter((c) => c === 'refreshToken').length === 1
      && rec.tokens.length >= 2 && rec.tokens[0].answered === 500 && rec.tokens[1].answered === 'server', { asked, tokens: rec.tokens }) && ok;
    ok = rec.step('the match socket /ws/volta tells the match, {t:"current"}, and the chat socket /ws/sport logs in', rec.match(second.session).length > 0
      && Boolean(await waitUntil(() => rec.chat('login')[0], STEP_TIMEOUT_MS)), { sockets: rec.sockets, chat: rec.frames.filter((f) => f.socket === 'chat').slice(0, 3) }) && ok;

    // 50,000 on the home side, through the page's own chip panel and button.
    await page.evaluate(() => window.__vt.chip(50_000) && window.__vt.tap('home'));
    const sawSuccess = await waitFor(page, () => (window.__success || []).length > 0 && window.__vt.board().homeSuccess === 50_000, null, STEP_TIMEOUT_MS);
    const shownSuccess = await page.evaluate(() => window.__success || []);
    ok = rec.step('a 50,000 chip on the home side: place-bet, the success popup shown with the ticket (stake 50,000, to win 99,000), the side\'s own label', sawSuccess
      && String(shownSuccess[0]?.ticketId ?? '').startsWith(`${psql(`SELECT id FROM game.live_bet_round WHERE game_id = ${VOLTA} AND session_id = ${second.session}`)}-`)
      && shownSuccess[0]?.stake === 50_000 && shownSuccess[0]?.winnings === 99_000
      && Number(shownSuccess[0]?.odds) === 1.98,
      { board: await board(), success: shownSuccess[0], bets: rec.bets }) && ok;
    const placed = rec.bets.at(-1) ? JSON.parse(rec.bets.at(-1).body) : null;
    ok = rec.step('the bet\'s body: 50,000 at 1.98 on the match\'s home selection', placed && placed.stake === 50_000 && Number(placed.displayOdds) === 1.98
      && placed.winnings === 99_000 && placed.selectionId === `${second.session}h`, placed) && ok;
    ok = rec.step('the ledger takes it; the balance label follows (the page asks /volta/user/getBalanceUser)', await waitFor(page, (left) => window.__vt.board().balance === left,
      SIGNUP_GRANT - 50_000, STEP_TIMEOUT_MS) && balanceOf(player.username) === SIGNUP_GRANT - 50_000,
      { board: await board(), ledger: balanceOf(player.username), money: await page.evaluate(() => window.__money), sockets: rec.allSockets }) && ok;
    ok = rec.step(VIRTUAL ? 'the sides\' totals and people (field 24) hold the virtual guests beside our 50,000 (display only)'
      : 'the side\'s total and people (field 24): 50,000 and 1 on the home side', await waitFor(page, (virtual) => {
      const b = window.__vt.board();
      return virtual ? b.homeMoney > 50_000 && b.homeUser > 1 && b.awayMoney > 0 && b.awayUser > 0
        : b.homeMoney === 50_000 && b.homeUser === 1 && !b.awayMoney;
    }, VIRTUAL, VIRTUAL ? 30_000 : STEP_TIMEOUT_MS), await board()) && ok;
    await shot('2-bet');

    // A chat line comes back under the player's name.
    await page.evaluate(() => window.__vt.say('Nhà về đi ae'));
    ok = rec.step('a chat line comes back on /ws/sport and the chat box shows it under the player\'s name', await waitFor(page, (name) =>
      window.__vt.shownChat().some((line) => line.includes(name) && line.includes('Nhà về đi ae')), player.displayName, STEP_TIMEOUT_MS)
      && rec.chat('chat').some((f) => f.frame.roomName === 'volta' && f.frame.fromUser === player.displayName), { shown: await page.evaluate(() => window.__vt.shownChat()), state: await page.evaluate(() => window.__vt.chatState()), chat: rec.chat('chat').slice(-3) }) && ok;
    if (VIRTUAL) {
      ok = rec.step('a virtual guest talks in the room too, and the box shows it', await waitFor(page, (name) =>
        window.__vt.shownChat().some((line) => !line.startsWith(`${name}:`)), player.displayName, 60_000), { shown: await page.evaluate(() => window.__vt.shownChat()) }) && ok;
    }

    // The match starts: betting stops, the video plays in the page's iframe.
    ok = rec.step('the match starts: the page stops betting ("watch") no later than our round\'s close', await waitFor(page, () => {
      const b = window.__vt.board();
      return b.state === 'watch' && !b.canBet;
    }, null, second.closesAt - Date.now() + 20_000), await board()) && ok;
    const closesAt = Date.parse(psql(`SELECT to_char(closes_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.MS"Z"') FROM game.live_bet_round WHERE game_id = ${VOLTA} AND session_id = ${second.session}`));
    const stopped = await page.evaluate((id) => window.__betOff[id] ?? null, second.session);
    ok = rec.step('the page\'s betting went off by our close (the start it is told: our close less one frame second + its 2 s lock, VoltaMatches.ShownStart)', stopped !== null && stopped <= closesAt + 300,
      { stopped: stopped && new Date(stopped).toISOString(), closesAt: new Date(closesAt).toISOString() }) && ok;
    ok = rec.step('the video: get-live-link gives the clip, /volta/player/?link=… goes on to the provider\'s page in the iframe', await waitFor(page, () =>
      String(window.__vt.board().video || '').includes('/volta/player/?link='), null, STEP_TIMEOUT_MS)
      && Boolean(await waitUntil(() => rec.players.find((p) => p.url.includes(`link=${encodeURIComponent(`https://clip.volta.test/${second.session}.m3u8`)}`)), STEP_TIMEOUT_MS))
      && Boolean(await waitUntil(() => page.frames().find((f) => f.url().startsWith(`${PLAYER_ORIGIN}/?link=`)), STEP_TIMEOUT_MS)),
      { tv: await page.evaluate(() => window.__vt.tvState()), liveLinks: rec.liveLinks, players: rec.players, frames: page.frames().map((f) => f.url().slice(0, 120)) }) && ok;
    ok = rec.step('the player page is framed under the player site\'s CSP: no violation', (await page.evaluate(() => window.__csp)).length === 0, await page.evaluate(() => window.__csp)) && ok;
    await shot('3-watch');

    // The home side's golden goal.
    ok = rec.step('the Dealer decides for the home side: the core settles our round at 1.98', await second.decided === 0
      && Boolean(await waitUntil(() => psql(`SELECT status FROM game.live_bet_round WHERE game_id = ${VOLTA} AND session_id = ${second.session}`) === '3', RESULT_TIMEOUT_MS, 250)),
      { code: second.code, err: second.err.slice(-300) }) && ok;
    ok = rec.step('the page shows the result: "+99,000" on the board', await waitFor(page, () => {
      const b = window.__vt.board();
      return b.state === 'result' && b.win === '+99,000';
    }, null, RESULT_TIMEOUT_MS), await board()) && ok;
    ok = rec.step('the ledger pays 99,000 (net +49,000); the balance label follows', await waitFor(page, (sum) => window.__vt.board().balance === sum,
      SIGNUP_GRANT + 49_000, STEP_TIMEOUT_MS) && balanceOf(player.username) === SIGNUP_GRANT + 49_000, { board: await board(), ledger: balanceOf(player.username) }) && ok;
    await shot('4-result');

    // The ranking and the bet history.
    await page.evaluate(() => window.__vt.click('rankBtn'));
    // With the virtual top on, the day's racers (hundreds of millions) stand above the player's 49,000: the page's ten rows are theirs.
    ok = rec.step(VIRTUAL ? 'the ranking popup (no token) shows its ten rows, the virtual top\'s racers among them' : 'the ranking popup (no token) ranks the player\'s day: +49,000',
      await waitFor(page, ({ name, virtual }) => {
        const rows = window.__vt.rows('voltalRankPopup');
        return rows && (virtual ? rows.length === 10 && rows.every((row) => row.two && window.__vt.digits(row.three) > 0)
          : rows.some((row) => row.two === name && window.__vt.digits(row.three) === 49_000));
      }, { name: player.displayName, virtual: VIRTUAL }, STEP_TIMEOUT_MS), await page.evaluate(() => window.__vt.rows('voltalRankPopup'))) && ok;
    await shot('5-ranking');
    await page.evaluate(() => window.__vt.hideRows('voltalRankPopup'));
    await page.evaluate(() => window.__vt.click('historyBtn'));
    ok = rec.step('the bet history popup lists the ticket: "#<match>", 50,000, +99,000, Portugal vs England', await waitFor(page, (id) => {
      const rows = window.__vt.rows('historyPopup');
      return rows && rows.some((row) => row.one === `#${id}` && window.__vt.digits(row.two) === 50_000 && String(row.three).startsWith('+')
        && window.__vt.digits(row.three) === 99_000 && row.home.includes('Portugal') && row.away.includes('England'));
    }, second.session, STEP_TIMEOUT_MS), await page.evaluate(() => window.__vt.rows('historyPopup'))) && ok;
    await shot('6-history');
    await page.evaluate(() => window.__vt.hideRows('historyPopup'));

    // A second match, never decided: a bet, the page loaded again in its middle, the core's void.
    const third = await layMatch('Barcelona', 'Chelsea', true, 90, 600);
    ok = rec.step('a third match is laid', third.session > second.session, { err: third.err.slice(-300) }) && ok;
    if (!(third.session > second.session)) return 1;
    ok = rec.step('the page shows the third match, betting open', await waitFor(page, (id) => {
      const b = window.__vt.board();
      return b.state === 'bet' && b.eventId === id && b.canBet && b.home === 'Barcelona';
    }, third.session, JOIN_TIMEOUT_MS), await board()) && ok;
    await page.evaluate(() => window.__vt.chip(10_000) && window.__vt.tap('away') && true);
    await waitFor(page, () => window.__vt.board().awaySuccess === 10_000, null, STEP_TIMEOUT_MS);
    await page.evaluate(() => window.__vt.chip(10_000) && window.__vt.tap('away'));
    ok = rec.step('20,000 on the away side (two 10,000 chips): the side shows 20,000, the ledger takes it', await waitFor(page, () =>
      window.__vt.board().awaySuccess === 20_000, null, STEP_TIMEOUT_MS) && Boolean(await waitUntil(() => balanceOf(player.username) === SIGNUP_GRANT + 29_000, STEP_TIMEOUT_MS, 250)),
      { board: await board(), ledger: balanceOf(player.username) }) && ok;

    await page.reload({ waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
    ok = rec.step('the page loaded again: the lobby logs in by itself', await waitFor(page, (name) => {
      const s = window.__vt && window.__vt.lobbyState();
      return s && s.loggedIn && s.name === name;
    }, player.displayName, BOOT_TIMEOUT_MS), await page.evaluate(() => window.__vt && window.__vt.lobbyState())) && ok;
    await page.evaluate((gid) => window.__vt.playGame(gid), VOLTA);
    ok = rec.step('Volta opened again in the middle of the match: the away side still shows our 20,000', await waitFor(page, (id) => {
      const b = window.__vt.board();
      return b.open && b.eventId === id && b.awaySuccess === 20_000;
    }, third.session, JOIN_TIMEOUT_MS), await board()) && ok;
    await shot('7-again');

    // The Dealer never decides: the fake round is stopped once our round closed; the core voids ours after its void-after.
    await waitUntil(() => psql(`SELECT status FROM game.live_bet_round WHERE game_id = ${VOLTA} AND session_id = ${third.session}`) === '2', third.closesAt - Date.now() + 30_000, 250);
    third.child.kill();
    ok = rec.step('no result in time: the core voids the round and the ledger gives the 20,000 back; the balance label follows', Boolean(await waitUntil(() =>
      psql(`SELECT status FROM game.live_bet_round WHERE game_id = ${VOLTA} AND session_id = ${third.session}`) === '4', VOID_TIMEOUT_MS, 500))
      && balanceOf(player.username) === SIGNUP_GRANT + 49_000
      && await waitFor(page, (sum) => window.__vt.board().balance === sum, SIGNUP_GRANT + 49_000, STEP_TIMEOUT_MS),
      { status: psql(`SELECT status FROM game.live_bet_round WHERE game_id = ${VOLTA} AND session_id = ${third.session}`), ledger: balanceOf(player.username), board: await board() }) && ok;
    await shot('8-void');

    // The run as a whole.
    ok = rec.step('every frame of both sockets is JSON', rec.frames.every((f) => !f.frame?.notJson), rec.frames.filter((f) => f.frame?.notJson).slice(0, 3)) && ok;
    ok = rec.step('no CSP violation all along', (await page.evaluate(() => window.__csp)).length === 0, await page.evaluate(() => window.__csp)) && ok;
    ok = rec.step('no page error', rec.pageErrors.length === 0, rec.pageErrors.slice(0, 5)) && ok;
    ok = rec.step('no request off the site (but the player page\'s stand-in)', rec.foreign.length === 0, rec.foreign.slice(0, 5)) && ok;
    return ok ? 0 : 1;
  } catch (error) {
    rec.step('the flow ran to its end', false, { error: String(error?.stack ?? error).slice(0, 800) });
    return 1;
  } finally {
    clearInterval(feedTimer);
    rec.fakes.forEach((fake) => fake.child.kill());
    await fs.writeFile(path.join(artifacts, 'volta-flow.json'), JSON.stringify({ ...rec, fakes: rec.fakes.map(({ child, done, decided, ...fake }) => fake) }, null, 2)).catch(() => {});
    await browser.close().catch(() => {});
  }
}

const code = await main();
const failed = rec.steps.filter((s) => !s.ok).length;
console.log(`${failed === 0 && code === 0 ? 'PASS' : 'FAIL'} ${rec.steps.length - failed}/${rec.steps.length}`);
process.exit(code);
