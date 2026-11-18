#!/usr/bin/env node
// Volta S (gid 325, the bundle volta_balance) on the REAL client, on this machine (docs/THIET-KE-VOLTA.md §B.6 G4 of 325): run by
// E2E_GAME=325 node e2e/volta-local.mjs. The flow lays the matches as the feed writes them — the provider's match into game.volta_match (teams,
// start = the Dealer round's close, the clip's link, the hash; its finish once decided) and the Dealer round by the worker's
// live-fake-round 325 (result "<home>\t<away>\t1\t0" or "…\t0\t1": the golden goal) — and keeps the feed's row fresh (its player page and the
// provider's jackpot: an amount and five reels, display only). A first match is laid and decided before the page comes. Then one player boots
// the client, signs up through the lobby's RegisterPopup and opens Volta S from the lobby:
//   * patch #55: no id?command=loginAccessToken at all; the first get-token is answered status 500 (as a dead access token is): the page
//     renews the lobby's access token with its refresh token and asks again — and the game opens;
//   * the page's REST (/volta-s/agents/123/settings, /volta-s/user/?token=, /volta-s/statistics …) and its home socket /ws/volta-s (type 1
//     once a second while "Active") show the match: both teams, its number, "Active", a countdown, the buttons on; the jackpot box shows the
//     provider's amount and reels (type 4, display only);
//   * a 50,000 chip on the home side through the page's own chip panel and button: the bet socket /ws/volta-s-bet ({cmd:1,d:{o:"h",a,m}}),
//     answered c 200 "Active" (stake 50,000, winning 98,000); the success popup plays "active"; the side's own label; the side's total and
//     people (field 24); the ledger takes it, the balance label follows;
//   * 10,000 on the away side of the same match: "Declined" (a match is one side's), the ledger untouched;
//   * a chat line on /ws/sport (room "volta_balanced") comes back under the player's name;
//   * the page's own countdown locks its buttons — "Đã hết thời gian đặt cược!" — on an "Active" frame BEFORE our round's close
//     (VoltaBalanceMatches.ShownStartOf: told our close + 4 s, the page never locked until the match started);
//   * the match starts: the video is asked (field 22 while playing) and plays in the page's iframe — /volta-s/player/?link=… goes on (302) to
//     the provider's player page (here a stand-in on another https origin) — under the player site's CSP, with no violation;
//   * the golden goal for the home side: type 99 PAYOUT, "+98,000" on the board, the home side's win animation; the ledger +48,000 net, the
//     balance label follows;
//   * the ranking popup (REST, no token) ranks the player's day, 48,000; the bet history popup lists the ticket: the match, 50,000, 98,000,
//     "Thắng", Portugal – England;
//   * a third match: 20,000 on the away side (two 10,000 chips), the page loaded again in the middle of it and Volta S opened again: the side
//     still shows the stake; its Dealer never decides (the fake round is stopped): the core voids it after its void-after (one minute here),
//     the ledger gives the 20,000 back and the balance label follows;
//   * every frame of the three sockets JSON, no page error, no request off the site but the player page's stand-in.
// With E2E_VIRTUAL=1 the side totals hold the virtual guests' chips and a guest talks in the room: the flow checks our money in the database.
//
// Environment:
//   BASE_URL, E2E_PG, E2E_PSQL, E2E_WORKER_DLL, E2E_WORKER_ENV, E2E_VIRTUAL, E2E_PLAYER_ORIGIN   set by e2e/volta-local.mjs
//   E2E_ARTIFACTS_DIR   where to write the artifacts
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawn, spawnSync } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const SIGNUP_GRANT = Number(process.env.E2E_SIGNUP_GRANT ?? 10_000_000);
const VOLTA_S = 325;                        // deploy/client/available-games.json ico_volta-balance
const BOOT_TIMEOUT_MS = 90_000;
const STEP_TIMEOUT_MS = 20_000;
const JOIN_TIMEOUT_MS = 90_000;
const RESULT_TIMEOUT_MS = 60_000;
const VOID_TIMEOUT_MS = 150_000;            // the host's void-after for 325 is one minute here (e2e/volta-local.mjs)
const VIRTUAL = process.env.E2E_VIRTUAL === '1';
// The provider's jackpot as the feed keeps it (game.volta_feed): display only, nobody is paid on 325 (Q-V7).
const JACKPOT = 1_234_567_890;
const REELS = '3,1,4,2,5';                  // L V T O A
const PLAYER_ORIGIN = process.env.E2E_PLAYER_ORIGIN;

const baseUrl = process.env.BASE_URL;
const artifacts = process.env.E2E_ARTIFACTS_DIR;
if (!baseUrl || !artifacts || !process.env.E2E_PG || !process.env.E2E_WORKER_DLL || !process.env.E2E_WORKER_ENV || !PLAYER_ORIGIN) {
  console.error('BASE_URL, E2E_ARTIFACTS_DIR, E2E_PG, E2E_WORKER_DLL, E2E_WORKER_ENV and E2E_PLAYER_ORIGIN are required (run E2E_GAME=325 e2e/volta-local.mjs)');
  process.exit(2);
}

const started = Date.now();
const rec = {
  steps: [],
  frames: [],          // every frame of /ws/volta-s, /ws/volta-s-bet and /ws/sport: { atMs, socket, direction, frame, match }
  sockets: [],         // every socket opened: { atMs, socket }
  identity: [],        // every /id command asked: { atMs, command }
  tokens: [],          // every get-token: { atMs, answered }
  players: [],         // every request of the player page's stand-in: { atMs, url }
  stats: [],           // every /volta-s/statistics/player answer: { atMs, status, body }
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
  home(type) { return this.frames.filter((f) => f.socket === 'home' && f.direction === 'in' && f.frame?.['1'] === type); },
  match(id) { return this.home(1).filter((f) => f.match?.[8] === id); },
  bet(direction) { return this.frames.filter((f) => f.socket === 'bet' && f.direction === direction && f.frame?.cmd === 1); },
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
const roundStatus = (session) => psql(`SELECT status FROM game.live_bet_round WHERE game_id = ${VOLTA_S} AND session_id = ${session}`);

// The feed's row: the provider's player page (the video base), its last frame — three silent minutes put the game in maintenance — and the
// provider's jackpot as the feed last saw it.
const keepFeed = () => psql(`INSERT INTO game.volta_feed (game_id, video_base, last_frame_at, jackpot_amount, jackpot_slots, jackpot_won, jackpot_seen_at)
                               VALUES (${VOLTA_S}, '${PLAYER_ORIGIN}', now(), ${JACKPOT}, '${REELS}', false, now())
                               ON CONFLICT (game_id) DO UPDATE SET video_base = EXCLUDED.video_base, last_frame_at = EXCLUDED.last_frame_at,
                                 jackpot_amount = EXCLUDED.jackpot_amount, jackpot_slots = EXCLUDED.jackpot_slots, jackpot_seen_at = EXCLUDED.jackpot_seen_at`);

// One match as the feed writes it: the Dealer round by the worker's own command (it opens, waits its betting time and the reveal, then
// reveals), the provider's match on it — its start the round's close —, and once decided its finish.
async function layMatch(home, away, homeWins, betSeconds, revealAfter) {
  const before = Number(psql(`SELECT COALESCE(max(session_id), 0) FROM game.live_round WHERE game_id = ${VOLTA_S}`));
  const raw = `${home}\t${away}\t${homeWins ? 1 : 0}\t${homeWins ? 0 : 1}`;
  const dll = process.env.E2E_WORKER_DLL;
  const child = spawn('dotnet', [dll, 'live-fake-round', String(VOLTA_S), '--result', raw, '--bet-seconds', String(betSeconds), '--reveal-after', String(revealAfter)],
    { cwd: path.dirname(dll), env: { ...process.env, ...JSON.parse(process.env.E2E_WORKER_ENV) }, stdio: ['ignore', 'pipe', 'pipe'] });
  const fake = { home, away, homeWins, out: '', err: '', code: null, child };
  child.stdout.on('data', (data) => { fake.out += data; });
  child.stderr.on('data', (data) => { fake.err += data; });
  fake.done = new Promise((resolve) => child.on('exit', (code) => { fake.code = code; resolve(code); }));
  rec.fakes.push(fake);

  const opened = await waitUntil(() => psql(`SELECT session_id || '|' || to_char(bet_close_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.MS"Z"')
                                               FROM game.live_round WHERE game_id = ${VOLTA_S} AND session_id > ${before} ORDER BY session_id DESC LIMIT 1`) || null, 60_000, 200);
  if (!opened) return fake;
  const [session, closesAt] = opened.split('|');
  fake.session = Number(session);
  fake.closesAt = Date.parse(closesAt);
  psql(`INSERT INTO game.volta_match (game_id, event_id, home, away, starts_at, video_link, hash)
        VALUES (${VOLTA_S}, ${session}, '${home}', '${away}', '${closesAt}', 'https://clip.volta.test/${session}.m3u8', 'e2e-hash-${session}')`);
  fake.decided = fake.done.then((code) => {
    if (code === 0) {
      psql(`UPDATE game.volta_match SET finishes_at = now(), updated_at = now() WHERE game_id = ${VOLTA_S} AND event_id = ${session}`);
    }
    return code;
  });
  return fake;
}

// Runs in the page before any of its scripts: the client's own objects, found by their registered class names (the bundle's _RF names:
// JVoltaChatItemView, JVoltaChipPanel, JVoltaBetSuccess are not their files' names).
function pageHelpers() {
  window.__csp = [];
  document.addEventListener('securitypolicyviolation', (e) => window.__csp.push({ directive: e.effectiveDirective, blocked: String(e.blockedURI).slice(0, 200) }));
  // What set a side's own stake, and when, from the bundle's first moment (r008/JVoltaTeamView.ts reset, updateCurrentBet): the page's own
  // word on its stake labels, for a step that fails.
  window.__stakes = [];
  const stakeWatch = setInterval(() => {
    const cls = window.cc && cc.js.getClassByName('JVoltaTeamView');
    if (!cls) return;
    clearInterval(stakeWatch);
    const wrap = (name) => {
      const original = cls.prototype[name];
      cls.prototype[name] = function (...args) {
        window.__stakes.push({ at: Date.now(), side: this.teamName, call: name, args: args.slice(0, 1), stack: String(new Error().stack).split(String.fromCharCode(10)).slice(2, 6).join(' | ').slice(0, 400) });
        return original.apply(this, args);
      };
    };
    wrap('reset');
    wrap('updateCurrentBet');
  }, 20);
  window.__vs = {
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
    // The game's controller (Canvas/controller; no static instance, r001/JVoltaController.ts).
    controller() { return this.anyComponent('JVoltaController'); },
    sides() {
      const c = this.controller();
      const view = c && c.voltaViewManager && c.voltaViewManager.bettingView;
      return view ? { view, home: view.homeView, away: view.awayView } : null;
    },
    board() {
      const c = this.controller();
      const sides = this.sides();
      const loginCls = this.cls('JVoltaLogin');
      const login = loginCls && loginCls.getInstance();
      const loadingCls = this.cls('JVoltaLoading');
      const loading = loadingCls && loadingCls.instance;
      if (!c || !sides || !sides.home) return { open: false, initOk: Boolean(login && login._initOk) };
      const { view, home, away } = sides;
      const text = (label) => (label && typeof label.string === 'string' ? label.string : null);
      // "My stake" sits in a box the side hides while it is 0 (r008/JVoltaTeamView.ts:157-160).
      const mine = (team) => (team.currentBetLabel && team.currentBetLabel.node.activeInHierarchy ? this.digits(team.currentBetLabel.string) : null);
      const live = c.liveStreamView;
      const jackpot = c.jackpotController;
      const info = c.userInfoView;
      return {
        open: true,
        initOk: Boolean(login && login._initOk),
        loading: Boolean(loading && loading.loadingNode && loading.loadingNode.active),
        status: c.currentStatus,
        session: c.currentSessionId,
        eventId: home.eventId,
        home: text(home.teamNameLabel),
        away: text(away.teamNameLabel),
        homeMoney: this.digits(text(home.totalBetLabel)),
        awayMoney: this.digits(text(away.totalBetLabel)),
        homeUser: this.digits(text(home.totalUserLabel)),
        awayUser: this.digits(text(away.totalUserLabel)),
        homeStake: home.stake,
        awayStake: away.stake,
        homeMine: mine(home),
        awayMine: mine(away),
        homeLocked: Boolean(home.isLocked),
        awayLocked: Boolean(away.isLocked),
        countdown: live ? text(live.countDownLabel) : null,
        remain: c.remainTime,
        name: info ? text(info.userNameLabel) : null,
        balance: info ? this.digits(text(info.userBalanceLabel)) : null,
        reward: text(view.rewardLabel),
        animation: view.currentBetAnimationState,
        jackpot: jackpot ? this.digits(text(jackpot.jackpotLabel)) : null,
        letters: c.lastJackpotLetter,
        video: live && live.webViewTv ? live.webViewTv.url : null,
      };
    },
    chip(value) {
      const panel = this.sides().view.voltaChipPanel;
      const index = panel.values.indexOf(value);
      if (index < 0) return false;
      panel.currentIndex = index;
      panel.selectedChip();
      return panel.getSelectedBetValue() === value;
    },
    // A side's own bet button, as a click (r008/JVoltaTeamView.ts:81-83: the selected chip).
    tap(side) { const team = this.sides()[side]; team.betBtn.node.emit('click', team.betBtn); return true; },
    // Every status the success popup is given (r007/JVoltaBetSuccess.ts:49-79: "waiting", "active", "declined"); no field keeps the last one.
    watchSuccess() {
      const cls = this.cls('JVoltaBetSuccess');
      if (!cls) return false;
      if (cls.prototype.__watched) return true;
      cls.prototype.__watched = true;
      window.__success = [];
      const update = cls.prototype.updateStatus;
      cls.prototype.updateStatus = function (status) {
        window.__success.push({ at: Date.now(), status });
        return update.call(this, status);
      };
      return true;
    },
    // Every notice the page shows (r004/JVoltaNotiPopup.ts:94-96).
    watchNotices() {
      const cls = this.cls('JVoltaNotiPopup');
      if (!cls) return false;
      if (cls.__watched) return true;
      cls.__watched = true;
      window.__notices = [];
      const show = cls.show;
      cls.show = function (text, ...rest) {
        window.__notices.push({ at: Date.now(), text });
        return show.call(this, text, ...rest);
      };
      return true;
    },
    // When the page's buttons went off for each match (sampled every 100 ms, wall clock): the lock is measured where it happens.
    watchLock() {
      if (window.__lockWatched) return true;
      window.__lockWatched = true;
      window.__betOn = {};
      window.__betOff = {};
      window.__lockLog = [];
      let last = null;
      setInterval(() => {
        const sides = this.sides();
        const id = sides && sides.home && sides.home.eventId;
        if (!id) return;
        const locked = Boolean(sides.home.isLocked);
        if (!last || last.id !== id || last.locked !== locked) {
          const c = this.controller();
          window.__lockLog.push({ at: Date.now(), id, locked, status: c && c.currentStatus, remain: c && c.remainTime });
          last = { id, locked };
        }
        if (!locked) window.__betOn[id] = true;
        else if (window.__betOn[id] && !window.__betOff[id]) window.__betOff[id] = Date.now();
      }, 100);
      return true;
    },
    say(text) {
      const c = this.cls('JVoltaChatController');
      const ctrl = c && c._instance;
      ctrl.chatEditBox.string = text;
      ctrl.chatEditBox.node.emit('editing-did-ended', ctrl.chatEditBox);
      return true;
    },
    shownChat() {
      const view = this.cls('JVoltaChatView').getInstance();
      const item = this.cls('JVoltaChatItemView');
      return view.loaded_chat_items.filter((node) => node.active).map((node) => node.getComponent(item)).filter(Boolean).map((row) => row.lbl_txt_message.string);
    },
    chatState() {
      const ctrlCls = this.cls('JVoltaChatController');
      const ctrl = ctrlCls && ctrlCls._instance;
      const viewCls = this.cls('JVoltaChatView');
      const view = ctrl && ctrl.chatView && ctrl.chatView.getComponent(viewCls);
      return {
        controller: Boolean(ctrl), view: Boolean(view), shown: Boolean(view && view.node.activeInHierarchy), loaded: view ? view.is_loaded_history : null,
        held: ctrl ? ctrl.chatArray.length : null, items: view ? view.loaded_chat_items.length : null,
        active: view ? view.loaded_chat_items.filter((node) => node.active).length : null,
      };
    },
    // The ranking popup (r008/JVoltaRankPopup.ts: rankBtn ⇒ showOnly ⇒ getTopWinning) and its rows.
    openRanking() { const popup = this.anyComponent('JVoltaRankPopup'); popup.rankBtn.node.emit('click', popup.rankBtn); return true; },
    ranking() {
      const popup = this.anyComponent('JVoltaRankPopup');
      return popup && popup.isShowing ? popup.rankItems.filter((row) => row.node.activeInHierarchy)
        .map((row) => ({ name: row.nameLabel ? row.nameLabel.string : null, total: row.totalWinLabel ? row.totalWinLabel.string : null })) : null;
    },
    hideRanking() { const popup = this.anyComponent('JVoltaRankPopup'); popup.hide(0); return true; },
    // The bet history popup (r007/JVoltaHistoryPopup.ts: betHistoryBtn ⇒ getBetHistories) and its rows (r007/JVoltaHistoryItem.ts:77-93).
    openHistory() { const popup = this.controller().historyPopup; popup.betHistoryBtn.node.emit('click', popup.betHistoryBtn); return true; },
    history() {
      const popup = this.controller().historyPopup;
      const text = (label) => (label && typeof label.string === 'string' ? label.string : null);
      return popup && popup.isShowing ? popup.voltaHistoryItem.filter((row) => row.node.activeInHierarchy).map((row) => ({
        match: text(row.seasonLabel), stake: text(row.totalBetLabel), payout: text(row.totalWinLabel), status: text(row.statusLabel),
        home: text(row.homeLabel), away: text(row.awayLabel),
      })) : null;
    },
    hideHistory() { this.controller().historyPopup.hide(0); return true; },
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
  });
  context.on('weberror', (e) => rec.pageErrors.push({ atMs: rec.now(), text: `${e.error().name}: ${e.error().message}`.slice(0, 500) }));
  await context.addInitScript(pageHelpers);

  // Patch #55: get-token passes through, but when armed ONE is answered status 500, as a dead access token is.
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
    if (!new URL(response.url()).pathname.endsWith('/volta-s/statistics/player')) return;
    rec.stats.push({ atMs: rec.now(), status: response.status(), body: await response.text().catch(() => null) });
  });
  page.on('websocket', (ws) => {
    const url = new URL(ws.url());
    const any = { atMs: rec.now(), path: url.pathname, received: 0 };
    rec.allSockets.push(any);
    ws.on('framereceived', () => { any.received += 1; });
    const socket = { '/ws/volta-s/': 'home', '/ws/volta-s': 'home', '/ws/volta-s-bet/': 'bet', '/ws/volta-s-bet': 'bet', '/ws/sport': 'chat' }[url.pathname];
    if (!socket) return;
    rec.sockets.push({ atMs: rec.now(), socket, path: url.pathname });
    const hear = (direction) => (event) => {
      const text = typeof event.payload === 'string' ? event.payload : Buffer.from(event.payload).toString('utf8');
      if (socket === 'chat' && /^\[7,/.test(text)) return;   // the page's ping [7,"Simms",N,0]: no answer is asked for
      let frame = null;
      let match = null;
      try {
        frame = JSON.parse(text);
        if (socket === 'bet' && frame?.cmd === 0) return;    // the bet socket's ping and pong
        if (socket === 'home' && frame?.['1'] === 1) match = frame['3']?.[0] ?? null;
      } catch {
        if (socket === 'home' && /^ping|^pong/.test(text)) return;
        frame = { notJson: true, length: text.length };
      }
      rec.frames.push({ atMs: rec.now(), socket, direction, frame, match });
    };
    ws.on('framesent', hear('out'));
    ws.on('framereceived', hear('in'));
  });
  page.on('dialog', (d) => d.dismiss().catch(() => {}));

  const stamp = String(Date.now());
  const player = { username: `vs${stamp.slice(-8)}`, password: 'secret123', displayName: `voltas${stamp.slice(-5)}` };
  let ok = true;
  const shot = async (name) => page.screenshot({ path: path.join(artifacts, `${name}.png`) }).catch(() => {});
  const board = () => page.evaluate(() => window.__vs.board());
  keepFeed();
  const feedTimer = setInterval(() => { try { keepFeed(); } catch { /* the next one */ } }, 20_000);

  try {
    // A first match, decided before the page comes: Napoli – Tottenham, the away side's golden goal.
    const first = await layMatch('Napoli', 'Tottenham', false, 3, 1);
    ok = rec.step('a first match is laid and decided', await first.decided === 0 && first.session > 0, { code: first.code, err: first.err.slice(-300) }) && ok;
    if (!ok) return 1;

    await page.goto(baseUrl, { waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
    ok = rec.step('the lobby is ready, logged out', await waitFor(page, () => {
      const s = window.__vs && window.__vs.lobbyState();
      const popups = window.__vs && window.__vs.cls('PopupController');
      return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
    }, null, BOOT_TIMEOUT_MS)) && ok;
    if (!ok) return 1;

    await page.evaluate(() => { const lobby = window.__vs.lobby(); lobby.btn_register.node.emit('click', lobby.btn_register); });
    ok = rec.step('the register popup opens', await waitFor(page, () => Boolean(window.__vs.component('RegisterPopup')), null, STEP_TIMEOUT_MS)) && ok;
    if (!ok) return 1;
    await page.evaluate((p) => {
      const r = window.__vs.component('RegisterPopup');
      r.edtBox_username.string = p.username;
      r.edtBox_password.string = p.password;
      r.edtBox_retype_password.string = p.password;
      r.edtBox_displayname.string = p.displayName;
      r.registerAcc();
    }, player);
    ok = rec.step('signed up: the lobby shows the name and the grant', await waitFor(page, ({ name, grant }) => {
      const s = window.__vs.lobbyState();
      return s.loggedIn && s.name === name && s.gold === grant;
    }, { name: player.displayName, grant: SIGNUP_GRANT }, STEP_TIMEOUT_MS), await page.evaluate(() => ({ ...window.__vs.lobbyState(), toast: window.__vs.toast() }))) && ok;
    if (!ok) return 1;

    // The match to play: Portugal – England, the home side's golden goal. Its betting outlasts the game's opening.
    const second = await layMatch('Portugal', 'England', true, 110, 40);
    ok = rec.step('the second match is laid: the Dealer round and the provider\'s match on it', second.session > first.session, { err: second.err.slice(-300) }) && ok;
    if (!ok) return 1;

    refuseToken = true;
    const identityBefore = rec.identity.length;
    await page.evaluate((gid) => window.__vs.playGame(gid), VOLTA_S);
    ok = rec.step('Volta S opens from the lobby on the lobby\'s session and shows the match: its teams, its number, "Active", a countdown, the buttons on',
      await waitFor(page, ({ id }) => {
        const b = window.__vs.board();
        return b.open && b.initOk && !b.loading && b.status === 'Active' && b.eventId === id && b.home === 'Portugal' && b.away === 'England'
          && Number(b.countdown) > 20 && !b.homeLocked && !b.awayLocked;
      }, { id: second.session }, JOIN_TIMEOUT_MS), { board: await board(), tokens: rec.tokens, sockets: rec.allSockets }) && ok;
    if (!ok) return 1;
    await shot('1-match');
    await page.evaluate(() => window.__vs.watchSuccess() && window.__vs.watchNotices() && window.__vs.watchLock());

    const asked = rec.identity.slice(identityBefore).map((i) => i.command);
    ok = rec.step('patch #55: no loginAccessToken; the dead token (get-token 500) renewed once with the lobby\'s refresh token, get-token asked again',
      !rec.identity.some((i) => i.command === 'loginAccessToken') && asked.filter((c) => c === 'refreshToken').length === 1
      && rec.tokens.length >= 2 && rec.tokens[0].answered === 500 && rec.tokens[1].answered === 'server', { asked, tokens: rec.tokens }) && ok;
    ok = rec.step('the home socket /ws/volta-s tells the match (type 1), the bet socket /ws/volta-s-bet is open, the chat socket /ws/sport logs in',
      rec.match(second.session).length > 0 && rec.sockets.some((s) => s.socket === 'bet')
      && Boolean(await waitUntil(() => rec.chat('login')[0], STEP_TIMEOUT_MS)), { sockets: rec.sockets, chat: rec.frames.filter((f) => f.socket === 'chat').slice(0, 3) }) && ok;
    ok = rec.step('the user box shows the player\'s name and balance', await waitFor(page, ({ name, grant }) => {
      const b = window.__vs.board();
      return b.name === name && b.balance === grant;
    }, { name: player.displayName, grant: SIGNUP_GRANT }, STEP_TIMEOUT_MS), await board()) && ok;
    ok = rec.step('the jackpot box shows the provider\'s amount and reels (type 4, display only)', await waitFor(page, ({ amount, letters }) => {
      const b = window.__vs.board();
      return b.jackpot === amount && b.letters === letters;
    }, { amount: JACKPOT, letters: 'LVTOA' }, STEP_TIMEOUT_MS) && rec.home(4).length > 0, { board: await board(), type4: rec.home(4).slice(-1) }) && ok;

    // 50,000 on the home side, through the page's own chip panel and button.
    await page.evaluate(() => window.__vs.chip(50_000) && window.__vs.tap('home'));
    ok = rec.step('a 50,000 chip on the home side: the bet socket takes it ("Active", stake 50,000, winning 98,000), the success popup plays "active", the side\'s own label',
      await waitFor(page, () => (window.__success || []).some((s) => s.status === 'active') && window.__vs.board().homeMine === 50_000 && window.__vs.board().homeStake === 50_000,
        null, STEP_TIMEOUT_MS)
      && rec.bet('out').some((f) => f.frame.d?.o === 'h' && f.frame.d?.a === 50_000 && f.frame.d?.m === second.session)
      && rec.bet('in').some((f) => f.frame.c === 200 && f.frame.d?.outcome === 'h' && f.frame.d?.status === 'Active' && f.frame.d?.stake === 50_000 && f.frame.d?.winning === 98_000),
      { board: await board(), success: await page.evaluate(() => window.__success), out: rec.bet('out'), in: rec.bet('in') }) && ok;
    ok = rec.step('the ledger takes it; the balance label follows', await waitFor(page, (left) => window.__vs.board().balance === left, SIGNUP_GRANT - 50_000, STEP_TIMEOUT_MS)
      && balanceOf(player.username) === SIGNUP_GRANT - 50_000, { board: await board(), ledger: balanceOf(player.username) }) && ok;
    ok = rec.step(VIRTUAL ? 'the sides\' totals and people (field 24) hold the virtual guests beside our 50,000 (display only)'
      : 'the side\'s total and people (field 24): 50,000 and 1 on the home side', await waitFor(page, (virtual) => {
      const b = window.__vs.board();
      return virtual ? b.homeMoney > 50_000 && b.homeUser > 1 && b.awayMoney > 0 && b.awayUser > 0
        : b.homeMoney === 50_000 && b.homeUser === 1 && !b.awayMoney;
    }, VIRTUAL, VIRTUAL ? 30_000 : STEP_TIMEOUT_MS), await board()) && ok;
    await shot('2-bet');

    // The other side of the same match: refused, nothing written.
    await page.waitForTimeout(1_200);  // past the page's own one-second guard between two bets (r008/JVoltaTeamView.ts:121-125)
    await page.evaluate(() => window.__vs.chip(10_000) && window.__vs.tap('away'));
    ok = rec.step('10,000 on the away side of the same match: "Declined", the popup plays "declined", the ledger untouched', await waitFor(page, () =>
      (window.__success || []).some((s) => s.status === 'declined'), null, STEP_TIMEOUT_MS)
      && rec.bet('in').some((f) => f.frame.c === 200 && f.frame.d?.outcome === 'a' && f.frame.d?.status === 'Declined')
      && balanceOf(player.username) === SIGNUP_GRANT - 50_000 && (await board()).awayStake === 0,
      { board: await board(), success: await page.evaluate(() => window.__success), in: rec.bet('in'), ledger: balanceOf(player.username) }) && ok;

    // A chat line comes back under the player's name.
    await page.evaluate(() => window.__vs.say('Nhà lên đi ae'));
    ok = rec.step('a chat line comes back on /ws/sport (room "volta_balanced") and the chat box shows it under the player\'s name', await waitFor(page, (name) =>
      window.__vs.shownChat().some((line) => line.includes(name) && line.includes('Nhà lên đi ae')), player.displayName, STEP_TIMEOUT_MS)
      && rec.chat('chat').some((f) => f.frame.roomName === 'volta_balanced' && f.frame.fromUser === player.displayName),
      { shown: await page.evaluate(() => window.__vs.shownChat()), state: await page.evaluate(() => window.__vs.chatState()), chat: rec.chat('chat').slice(-3) }) && ok;
    if (VIRTUAL) {
      ok = rec.step('a virtual guest talks in the room too, and the box shows it', await waitFor(page, (name) =>
        window.__vs.shownChat().some((line) => !line.startsWith(`${name}:`)), player.displayName, 60_000), { shown: await page.evaluate(() => window.__vs.shownChat()) }) && ok;
    }

    // The page's own countdown locks its buttons before our close.
    const closesAt = Date.parse(psql(`SELECT to_char(closes_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.MS"Z"') FROM game.live_bet_round WHERE game_id = ${VOLTA_S} AND session_id = ${second.session}`));
    ok = rec.step('the page\'s countdown locks both buttons ("Đã hết thời gian đặt cược!")', await waitFor(page, () => {
      const b = window.__vs.board();
      return b.homeLocked && b.awayLocked && (window.__notices || []).some((n) => n.text === 'Đã hết thời gian đặt cược!');
    }, null, closesAt - Date.now() + 20_000), { board: await board(), notices: await page.evaluate(() => window.__notices) }) && ok;
    const stopped = await page.evaluate((id) => window.__betOff[id] ?? null, second.session);
    const lastActive = rec.match(second.session).filter((f) => f.match?.[34] === 'Active').at(-1);
    ok = rec.step('the page\'s buttons went off before our close — on an "Active" frame (VoltaBalanceMatches.ShownStartOf), not 3 s later at the match\'s start',
      stopped !== null && stopped <= closesAt && closesAt - stopped <= 3_500, {
        stopped: stopped && new Date(stopped).toISOString(), closesAt: new Date(closesAt).toISOString(),
        lastActive: lastActive ? { atMs: lastActive.atMs, start: lastActive.match[0], now: lastActive.match[36] } : null,
        lockLog: await page.evaluate(() => (window.__lockLog || []).slice(-10).map((l) => ({ ...l, at: new Date(l.at).toISOString() }))),
      }) && ok;
    ok = rec.step('past our close the match is "Finished"; from its start it plays (field 1) with its clip (field 22)',
      Boolean(await waitUntil(() => rec.match(second.session).some((f) => f.match?.[34] === 'Finished'), 30_000))
      && Boolean(await waitUntil(() => rec.match(second.session).some((f) => f.match?.[1] === true && f.match?.[22] === `https://clip.volta.test/${second.session}.m3u8`), 30_000)),
      { last: rec.match(second.session).slice(-2).map((f) => ({ live: f.match[1], status: f.match[34], video: f.match[22] })) }) && ok;
    ok = rec.step('the video: /volta-s/player/?link=… in the page\'s iframe goes on to the provider\'s page', await waitFor(page, () =>
      String(window.__vs.board().video || '').includes('/volta-s/player/?link='), null, STEP_TIMEOUT_MS)
      && Boolean(await waitUntil(() => rec.players.find((p) => p.url.includes(`link=${encodeURIComponent(`https://clip.volta.test/${second.session}.m3u8`)}`)), STEP_TIMEOUT_MS))
      && Boolean(await waitUntil(() => page.frames().find((f) => f.url().startsWith(`${PLAYER_ORIGIN}/?link=`)), STEP_TIMEOUT_MS)),
      { video: (await board()).video, players: rec.players, frames: page.frames().map((f) => f.url().slice(0, 120)) }) && ok;
    ok = rec.step('the player page is framed under the player site\'s CSP: no violation', (await page.evaluate(() => window.__csp)).length === 0, await page.evaluate(() => window.__csp)) && ok;
    await shot('3-watch');

    // The home side's golden goal.
    ok = rec.step('the Dealer decides for the home side: the core settles our round at 1.96', await second.decided === 0
      && Boolean(await waitUntil(() => roundStatus(second.session) === '3', RESULT_TIMEOUT_MS, 250)), { code: second.code, err: second.err.slice(-300) }) && ok;
    ok = rec.step('type 99 PAYOUT 98,000 to the player; the page shows "+98,000" and the home side\'s win', await waitFor(page, () => {
      const b = window.__vs.board();
      return b.reward === '+98,000' && b.animation === 'home_win' && b.status === 'Settled';
    }, null, RESULT_TIMEOUT_MS) && rec.home(99).some((f) => f.frame['3']?.['0'] === 98_000 && f.frame['3']?.['2'] === second.session),
      { board: await board(), payout: rec.home(99) }) && ok;
    ok = rec.step('the ledger pays 98,000 (net +48,000); the balance label follows', await waitFor(page, (sum) => window.__vs.board().balance === sum,
      SIGNUP_GRANT + 48_000, STEP_TIMEOUT_MS) && balanceOf(player.username) === SIGNUP_GRANT + 48_000, { board: await board(), ledger: balanceOf(player.username) }) && ok;
    await shot('4-result');

    // The ranking and the bet history.
    await page.evaluate(() => window.__vs.openRanking());
    ok = rec.step(VIRTUAL ? 'the ranking popup (no token) shows its rows, the virtual top\'s racers among them' : 'the ranking popup (no token) ranks the player\'s day: 48,000',
      await waitFor(page, ({ name, virtual }) => {
        const rows = window.__vs.ranking();
        return rows && (virtual ? rows.length >= 5 && rows.every((row) => row.name && window.__vs.digits(row.total) > 0)
          : rows.some((row) => row.name === name && window.__vs.digits(row.total) === 48_000));
      }, { name: player.displayName, virtual: VIRTUAL }, STEP_TIMEOUT_MS), await page.evaluate(() => window.__vs.ranking())) && ok;
    await shot('5-ranking');
    await page.evaluate(() => window.__vs.hideRanking());
    await page.evaluate(() => window.__vs.openHistory());
    ok = rec.step('the bet history popup lists the ticket: the match, 50,000, 98,000, "Thắng", Portugal – England', await waitFor(page, (id) => {
      const rows = window.__vs.history();
      return rows && rows.some((row) => row.match === String(id) && window.__vs.digits(row.stake) === 50_000 && window.__vs.digits(row.payout) === 98_000
        && row.status === 'Thắng' && row.home === 'Portugal' && row.away === 'England');
    }, second.session, STEP_TIMEOUT_MS), await page.evaluate(() => window.__vs.history())) && ok;
    await shot('6-history');
    await page.evaluate(() => window.__vs.hideHistory());

    // A third match, never decided: a bet, the page loaded again in its middle, the core's void.
    const third = await layMatch('Barcelona', 'Chelsea', true, 90, 600);
    ok = rec.step('a third match is laid', third.session > second.session, { err: third.err.slice(-300) }) && ok;
    if (!(third.session > second.session)) return 1;
    ok = rec.step('the page shows the third match, "Active", the buttons on', await waitFor(page, (id) => {
      const b = window.__vs.board();
      return b.status === 'Active' && b.eventId === id && !b.awayLocked && b.home === 'Barcelona';
    }, third.session, JOIN_TIMEOUT_MS), await board()) && ok;
    await page.evaluate(() => window.__vs.chip(10_000) && window.__vs.tap('away'));
    await waitFor(page, () => window.__vs.board().awayStake === 10_000, null, STEP_TIMEOUT_MS);
    await page.evaluate(() => window.__vs.tap('away'));
    ok = rec.step('20,000 on the away side (two 10,000 chips): the side shows 20,000, the ledger takes it', await waitFor(page, () =>
      window.__vs.board().awayStake === 20_000 && window.__vs.board().awayMine === 20_000, null, STEP_TIMEOUT_MS)
      && Boolean(await waitUntil(() => balanceOf(player.username) === SIGNUP_GRANT + 28_000, STEP_TIMEOUT_MS, 250)),
      { board: await board(), ledger: balanceOf(player.username) }) && ok;

    await page.reload({ waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
    ok = rec.step('the page loaded again: the lobby logs in by itself', await waitFor(page, (name) => {
      const s = window.__vs && window.__vs.lobbyState();
      return s && s.loggedIn && s.name === name;
    }, player.displayName, BOOT_TIMEOUT_MS), await page.evaluate(() => window.__vs && window.__vs.lobbyState())) && ok;
    await page.evaluate((gid) => window.__vs.playGame(gid), VOLTA_S);
    ok = rec.step('Volta S opened again in the middle of the match: the away side still shows our 20,000', await waitFor(page, (id) => {
      const b = window.__vs.board();
      return b.open && !b.loading && b.eventId === id && b.awayStake === 20_000 && b.awayMine === 20_000;
    }, third.session, JOIN_TIMEOUT_MS), { board: await board(), stats: rec.stats.slice(-2), stakes: await page.evaluate(() => window.__stakes.slice(-8)),
      frames: rec.match(third.session).slice(-3).map((f) => ({ atMs: f.atMs, status: f.match[34], live: f.match[1] })) }) && ok;
    await shot('7-again');

    // The Dealer never decides: the fake round is stopped once our round closed; the core voids ours after its void-after.
    await waitUntil(() => roundStatus(third.session) === '2', third.closesAt - Date.now() + 30_000, 250);
    third.child.kill();
    ok = rec.step('no result in time: the core voids the round, the ledger gives the 20,000 back, the page settles it with no winner and its balance follows',
      Boolean(await waitUntil(() => roundStatus(third.session) === '4', VOID_TIMEOUT_MS, 500))
      && balanceOf(player.username) === SIGNUP_GRANT + 48_000
      && await waitFor(page, (sum) => {
        const b = window.__vs.board();
        return b.balance === sum && b.status === 'Settled';
      }, SIGNUP_GRANT + 48_000, STEP_TIMEOUT_MS)
      && rec.match(third.session).some((f) => f.match?.[34] === 'Settled' && f.match?.[25] === 0),
      { status: roundStatus(third.session), ledger: balanceOf(player.username), board: await board() }) && ok;
    await shot('8-void');

    // The run as a whole.
    ok = rec.step('the home socket never sent type 2 (no balancing)', rec.home(2).length === 0) && ok;
    ok = rec.step('every frame of the three sockets is JSON', rec.frames.every((f) => !f.frame?.notJson), rec.frames.filter((f) => f.frame?.notJson).slice(0, 3)) && ok;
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
    await fs.writeFile(path.join(artifacts, 'volta-s-flow.json'), JSON.stringify({ ...rec, fakes: rec.fakes.map(({ child, done, decided, ...fake }) => fake) }, null, 2)).catch(() => {});
    await browser.close().catch(() => {});
  }
}

const code = await main();
const failed = rec.steps.filter((s) => !s.ok).length;
console.log(`${failed === 0 && code === 0 ? 'PASS' : 'FAIL'} ${rec.steps.length - failed}/${rec.steps.length}`);
process.exit(code);
