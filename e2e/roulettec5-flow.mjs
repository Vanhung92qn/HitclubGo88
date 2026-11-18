#!/usr/bin/env node
// Roulette C5 (gid 435, the C5 page c5-roullet) on the REAL client, on this machine (docs/THIET-KE-ROULETTE-C5.md §9, G4): run by
// e2e/roulettec5-local.mjs — e2e/baucualive-flow.mjs's flow for the Lightning roulette. A first fake Dealer round is laid and revealed
// before the page comes (ball on 26, a lucky 26 ×100: the history's first row and its "X"). Then one player boots the client, signs up
// through the lobby's RegisterPopup, opens Roulette C5 from the lobby (LobbyViewController.playGame, patch #53: the lobby's own session is
// the page's login), and plays a second fake round (live-fake-round 435 --result 17 --lightning straight:17=200,straight:23=50 — the core
// records '17|straight:17=200,straight:23=50', live-core-11):
//   * the page's sockets are /ws/c5-live (its 100 names the table and the chat room, its history the first round with its lucky number) and
//     /ws/c5-chat;
//   * bets through the page's own chips and cells, tapped back to back: 10 000 on each of 32 numbers (0 … 31), every one answered in the
//     order sent on one socket — the 33rd number (32) is refused by the server's
//     "Bet limit reached" (owner's RL3) and the page says "Bạn chỉ được cược tối đa 32 số", nothing taken —, then 20 000 on Đen (two chips)
//     and 10 000 on Tá 1; each cell shows the player's money, the balance label what the ledger holds;
//   * a chat line comes back to the page; a tip of 10 000 through its gift popup moves the coins (ledger) and the room is told DEALER_TIPS
//     naming the round's dealer; the tip ranking (114) lists the player;
//   * "Ngưng cược" comes no later than our close (game.live_bet_round.closes_at);
//   * the Dealer locks 3 s later and names its lucky numbers: 101 'waiting' with them, the page draws "X200" on 17 and "X50" on 23 before
//     any result;
//   * the Dealer's 17 (black, lucky ×200): 101 result carries the number and the lucky numbers; 104 tells the page
//     {straight:17: 2 000 000, black: 40 000} (owner's RL1 = B: a lucky straight pays its multiplier, the stake included); the page shows
//     "+2,040,000", lights 17, black, odd, low, dozen_2 and column_2, and its balance label is the ledger's;
//   * once the round is over the page draws the lucky numbers' badges, "X200" on 17 and "X50" on 23 (101 starting);
//   * the bet history (106) has the round's 34 bets, the straight on 17 and Đen won, Tá 1 and the other numbers lost;
//   * the win ranking (REST, the game host's C5Ranking; its popup) lists the player with its net of the day, +1 690 000;
//   * a second round: split, street, corner, six-line, trio and red through their cells; the Dealer names ×2000, which the page's guide
//     does not print — the core refunds the round (every coin back, no 104) and the game host logs live-core-12's diagnosis;
//   * a third round: "Đặt lại" sends those six gates in one 200; the ball on 1 pays each its multiple, +590 000;
//   * a fourth round: 80 chips on Đen back to back, past the page's message budget (live-core-13): every one answered, in order, on the
//     same socket (held back, never closed), the ledger took them all;
//   * no page error but the video's, every frame of both sockets JSON, no request off the site.
// With E2E_VIRTUAL=1 the page's table totals hold the virtual guests' chips: the flow then checks our money in the database alone.
// The database is read as its owner over E2E_PG with psql (E2E_PSQL).
//
// Environment:
//   BASE_URL, E2E_PG, E2E_PSQL, E2E_WORKER_DLL, E2E_WORKER_ENV, E2E_VIRTUAL   set by e2e/roulettec5-local.mjs
//   E2E_ARTIFACTS_DIR   where to write the artifacts
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawn } from 'node:child_process';
import { spawnSync } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const SIGNUP_GRANT = Number(process.env.E2E_SIGNUP_GRANT ?? 10_000_000);
const ROULETTE_C5 = 435;                    // Define.ts:423
const BOOT_TIMEOUT_MS = 90_000;
const STEP_TIMEOUT_MS = 20_000;
const JOIN_TIMEOUT_MS = 90_000;
const BET_SECONDS = 60;                     // the fake Dealer round's betting time: ours closes 3 s before it
const RESULT_TIMEOUT_MS = 90_000;
const VIRTUAL = process.env.E2E_VIRTUAL === '1';
// The Dealer's rounds as the core's fake feed lays a lightning table's (live-core-11): the number, and the lucky numbers it names as
// betting ends (--lightning); the result is recorded as '<number>|<lightning>'.
const FIRST = { result: '26', lightning: 'straight:26=100' };
const PLAYED = { result: '17', lightning: 'straight:17=200,straight:23=50' };
const REVEAL_AFTER = 6;                    // the Dealer's lock to its result: the page reads 'waiting' with the badges meanwhile
const NUMBERS = Array.from({ length: 32 }, (_, n) => n);       // 0 … 31: the 32 numbers a round allows
const CHIP = 10_000;
const CHIP_GAP_MS = 0;                     // chips tapped back to back: past the page's message budget (see the bets below)
const LATER_BET_SECONDS = 30;              // the second and third rounds' betting
// One chip each on the inside gates and red (the page's wire names, docs/HOP-DONG-ROULETTE-C5.md §4): all cover 1.
const INSIDE = ['split:1_2', 'street:1_2_3', 'corner:1_2_4_5', 'six_line:1_2_3_4_5_6', 'trio:0_1_2', 'red'];

const baseUrl = process.env.BASE_URL;
const artifacts = process.env.E2E_ARTIFACTS_DIR;
if (!baseUrl || !artifacts || !process.env.E2E_PG || !process.env.E2E_WORKER_DLL || !process.env.E2E_WORKER_ENV) {
  console.error('BASE_URL, E2E_ARTIFACTS_DIR, E2E_PG, E2E_WORKER_DLL and E2E_WORKER_ENV are required (run e2e/roulettec5-local.mjs)');
  process.exit(2);
}

const started = Date.now();
const rec = {
  steps: [],
  frames: [],          // every frame of /ws/c5-live and /ws/c5-chat: { atMs, socket, direction, frame }
  sockets: [],         // every /ws/c5-live and /ws/c5-chat opened: { atMs, socket, closedAtMs }
  pageErrors: [],
  foreign: [],
  fakes: [],
  now: () => Date.now() - started,
  step(name, ok, detail) {
    this.steps.push({ atMs: this.now(), name, ok: Boolean(ok), detail: detail ?? null });
    console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${ok || detail === undefined ? '' : ` — ${JSON.stringify(detail).slice(0, 600)}`}`);
    return Boolean(ok);
  },
  skip(name, why, detail) {
    this.steps.push({ atMs: this.now(), name, ok: null, skipped: why, detail: detail ?? null });
    console.log(`SKIP ${name} — ${why}`);
  },
  game(code) { return this.frames.filter((f) => f.socket === 'game' && f.direction === 'in' && f.frame?.code === code); },
  chat(type) { return this.frames.filter((f) => f.socket === 'chat' && f.direction === 'in' && f.frame?.type === type); },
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

// One fake Dealer round by the worker's own command: it opens, waits its betting time and the reveal, then reveals.
function layFakeRound({ result, lightning }, betSeconds, revealAfter) {
  const dll = process.env.E2E_WORKER_DLL;
  const child = spawn('dotnet', [dll, 'live-fake-round', String(ROULETTE_C5), '--result', result, '--lightning', lightning, '--bet-seconds', String(betSeconds), '--reveal-after', String(revealAfter)],
    { cwd: path.dirname(dll), env: { ...process.env, ...JSON.parse(process.env.E2E_WORKER_ENV) }, stdio: ['ignore', 'pipe', 'pipe'] });
  const fake = { result, lightning, out: '', err: '', code: null };
  child.stdout.on('data', (data) => { fake.out += data; });
  child.stderr.on('data', (data) => { fake.err += data; });
  fake.done = new Promise((resolve) => child.on('exit', (code) => { fake.code = code; resolve(code); }));
  rec.fakes.push(fake);
  return fake;
}

// Runs in the page before any of its scripts: the client's own objects, found by their registered class names.
function pageHelpers() {
  // r000/C5RoulletBetItem.ts:24-43: a cell's betType is an index into these; its wire name is the type, then ":" and its betID when it has one.
  const BET_TYPES = ['red', 'black', 'even', 'odd', 'low', 'high', 'dozen_1', 'dozen_2', 'dozen_3', 'column_1', 'column_2', 'column_3',
    'straight', 'split', 'street', 'corner', 'six_line', 'trio'];
  window.__rlc = {
    cls(name) { return window.cc && cc.js.getClassByName(name); },
    component(name) {
      const cls = this.cls(name);
      const scene = window.cc && cc.director.getScene();
      return cls && scene ? scene.getComponentsInChildren(cls).find((c) => c.node && c.node.activeInHierarchy) || null : null;
    },
    any(name) {
      const cls = this.cls(name);
      const scene = window.cc && cc.director.getScene();
      return cls && scene ? scene.getComponentsInChildren(cls)[0] || null : null;
    },
    all(name) {
      const cls = this.cls(name);
      const scene = window.cc && cc.director.getScene();
      return cls && scene ? scene.getComponentsInChildren(cls) : [];
    },
    text(item) { return item ? (item._label ? item._label.string : item.string) : null; },
    digits(text) { const d = String(text ?? '').replace(/\D/g, ''); return d === '' ? null : Number(d); },
    // A chip label as the page writes it (r007/C5RoulletStringUtils.ts formatMoneyNumber): "10K", "1.5M", "2B".
    money(text) {
      const m = /^([0-9]+(?:\.[0-9]+)?)([KMB]?)$/.exec(String(text ?? '').trim());
      return m ? Math.round(Number(m[1]) * ({ '': 1, K: 1e3, M: 1e6, B: 1e9 })[m[2]]) : null;
    },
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
    data() { const c = this.cls('C5RoulletDataManager'); return c && c.getInstance ? c.getInstance() : null; },
    wireName(item) { return BET_TYPES[item.betType] + (item.betID ? `:${item.betID}` : ''); },
    // The cells a player taps (C5RoulletBetItem), by wire name: those in the scene that are active (the hidden 0_1_2_3 is not).
    cells() { return this.all('C5RoulletBetItem').filter((c) => c.node.activeInHierarchy).map((c) => this.wireName(c)); },
    // The player's own money on each cell as the page draws it (BetView.selfBetItems, node named by wire name; r000/C5RoulletSelfBetItem.ts).
    mine() {
      const view = this.component('C5RoulletBetView');
      const out = {};
      for (const item of view ? view.selfBetItems : []) {
        if (item && item.nodeBet && item.nodeBet.active) out[item.node.name] = this.money(item.lbl_bet.string);
      }
      return out;
    },
    // The lit cells and the lucky numbers' badges (r000/C5RoulletWinlightItem.ts: win_node; bonus_node with "X" + multiplier).
    lights() {
      const items = this.all('C5RoulletWinlightItem');
      return {
        lit: [...new Set(items.filter((i) => i.win_node && i.win_node.active).map((i) => i.node.name))].sort(),
        badges: Object.fromEntries(items.filter((i) => i.bonus_node && i.bonus_node.active).map((i) => [i.node.name, i.bonus_label.string])),
      };
    },
    table() {
      const data = this.data();
      const state = this.component('C5RoulletGameStateInfo');
      const user = this.component('C5RoulletUserInfo');
      // The active one: the scene also holds an inactive "MoneyWinNoti copy" whose label is of another type.
      const win = this.component('C5RoulletMoneyWinNoti');
      const chat = this.any('C5RoulletChatController');
      const view = this.component('C5RoulletBetView');
      return {
        open: Boolean(view),
        selfBetItems: view ? view.selfBetItems.length : 0,
        state: data ? data.getGameState() : null,
        balance: data && data.getUserInfo() ? data.getUserInfo().balance : null,
        user: data && data.getUserInfo() ? data.getUserInfo().userName : null,
        session: state ? this.text(state._labelSession) : null,
        countdown: state ? this.text(state._labelCountDown) : null,
        notice: state ? this.text(state._labelNotiPhrase) : null,
        money: user ? this.digits(this.text(user._labelMoney)) : null,
        won: win ? this.text(win._labelMoneyWin) : null,
        chat: chat ? chat.chatArray.map((line) => ({ name: line.displayName, message: line.message })) : [],
      };
    },
    chooseChip(value) {
      const chips = this.component('C5RoulletChipController');
      const button = chips ? chips._chipButtons.find((b) => b.getChipData()._chipValue === value) : null;
      if (!button) return false;
      chips.onChipClicked(button);
      return chips.getCurrentSelectedChipData()._chipValue === value;
    },
    // A tap on a cell, as its button's click does (r000/C5RoulletBetItem.ts:78-85).
    tap(name) {
      const cell = this.all('C5RoulletBetItem').find((c) => c.node.activeInHierarchy && this.wireName(c) === name);
      if (!cell) return false;
      cell.onClickBet();
      return true;
    },
    say(text) {
      const chat = this.any('C5RoulletChatController');
      chat._chatEditBox.string = text;
      chat.onChatBtnClick();
      return true;
    },
    // What the chat box shows, top to bottom ON SCREEN (its layout puts its first item at the bottom): each shown item's text.
    shownChat() {
      const view = this.any('C5RoulletChatView');
      if (!view) return [];
      return view._chatItems.filter((item) => item.node.active)
        .sort((a, b) => b.node.worldPosition.y - a.node.worldPosition.y)
        .map((item) => (item._nodeNotify && item._nodeNotify.active
          ? `${item._labelMessageNotify[1].string}${item._labelMessageNotify[2].string}`
          : item._labelMessage.string));
    },
    tip(value) { this.any('C5RoulletGiftPopup').onButtonTipClicked(value); return true; },
    askTopTip() { this.any('C5RoulletRankPopup').requestTipRanking(); return true; },
    askHistory() { this.any('C5RoulletHistoryBetPopup').requestBetHistory(); return true; },
    // "Đặt lại", as its button's click does (r000/C5RoulletBetView.ts:501-506).
    rebet() { this.component('C5RoulletBetView').onButtonRebetClicked(); return true; },
    // The win ranking as its popup holds it (r002/C5RoulletRankPopup.ts:175-200: REST RANKING_URL + "435", the game host's C5Ranking).
    askRanking() { const p = this.any('C5RoulletRankPopup'); p._data = []; p.requestRanking(); return true; },
    ranking() { const p = this.any('C5RoulletRankPopup'); return p ? p._data.map((row) => ({ name: row.playerName, total: row.moneyWin })) : []; },
  };
}

async function main() {
  await fs.mkdir(artifacts, { recursive: true });
  const browser = await chromium.launch({ headless: process.env.E2E_HEADED !== '1' });
  const context = await browser.newContext({ viewport: { width: 1280, height: 720 }, serviceWorkers: 'block', ignoreHTTPSErrors: true });
  const origin = new URL(baseUrl).origin;
  context.on('request', (request) => {
    const url = new URL(request.url());
    if (['http:', 'https:'].includes(url.protocol) && url.origin !== origin) rec.foreign.push({ atMs: rec.now(), url: `${url.origin}${url.pathname}` });
  });
  context.on('weberror', (e) => rec.pageErrors.push({ atMs: rec.now(), text: `${e.error().name}: ${e.error().message}`.slice(0, 500) }));
  await context.addInitScript(pageHelpers);
  const page = await context.newPage();
  page.on('websocket', (ws) => {
    const socket = { '/ws/c5-live': 'game', '/ws/c5-chat': 'chat' }[new URL(ws.url()).pathname];
    if (!socket) return;
    const opened = { atMs: rec.now(), socket, closedAtMs: null };
    rec.sockets.push(opened);
    ws.on('close', () => { opened.closedAtMs = rec.now(); });
    const hear = (direction) => (event) => {
      let frame = null;
      try {
        frame = JSON.parse(typeof event.payload === 'string' ? event.payload : Buffer.from(event.payload).toString('utf8'));
      } catch {
        frame = { notJson: true, length: event.payload.length };
      }
      rec.frames.push({ atMs: rec.now(), socket, direction, frame });
    };
    ws.on('framesent', hear('out'));
    ws.on('framereceived', hear('in'));
  });
  page.on('dialog', (d) => d.dismiss().catch(() => {}));

  const stamp = String(Date.now());
  const player = { username: `rlc${stamp.slice(-7)}`, password: 'secret123', displayName: `rlcplay${stamp.slice(-4)}` };
  let ok = true;
  const shot = async (name) => page.screenshot({ path: path.join(artifacts, `${name}.png`) }).catch(() => {});
  const table = () => page.evaluate(() => window.__rlc.table());
  const mine = () => page.evaluate(() => window.__rlc.mine());

  try {
    // A first Dealer round, revealed before the page comes: the page's history has its row.
    const first = layFakeRound(FIRST, 3, 1);
    ok = rec.step('a first fake Dealer round is laid and revealed', await first.done === 0, first) && ok;
    if (!ok) return 1;
    const past = Number(psql(`SELECT session_id FROM game.live_round WHERE game_id = ${ROULETTE_C5} ORDER BY session_id DESC LIMIT 1`));

    await page.goto(baseUrl, { waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
    ok = rec.step('the lobby is ready, logged out', await waitFor(page, () => {
      const s = window.__rlc && window.__rlc.lobbyState();
      const popups = window.__rlc && window.__rlc.cls('PopupController');
      return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
    }, null, BOOT_TIMEOUT_MS)) && ok;
    if (!ok) return 1;

    await page.evaluate(() => { const lobby = window.__rlc.lobby(); lobby.btn_register.node.emit('click', lobby.btn_register); });
    ok = rec.step('the register popup opens', await waitFor(page, () => Boolean(window.__rlc.component('RegisterPopup')), null, STEP_TIMEOUT_MS)) && ok;
    if (!ok) return 1;
    await page.evaluate((p) => {
      const r = window.__rlc.component('RegisterPopup');
      r.edtBox_username.string = p.username;
      r.edtBox_password.string = p.password;
      r.edtBox_retype_password.string = p.password;
      r.edtBox_displayname.string = p.displayName;
      r.registerAcc();
    }, player);
    ok = rec.step('signed up: the lobby shows the name and the grant', await waitFor(page, ({ name, grant }) => {
      const s = window.__rlc.lobbyState();
      return s.loggedIn && s.name === name && s.gold === grant;
    }, { name: player.displayName, grant: SIGNUP_GRANT }, STEP_TIMEOUT_MS), await page.evaluate(() => ({ ...window.__rlc.lobbyState(), toast: window.__rlc.toast() }))) && ok;
    if (!ok) return 1;

    await page.evaluate((gid) => window.__rlc.playGame(gid), ROULETTE_C5);
    const opening = await waitUntil(() => rec.game(100)[0], JOIN_TIMEOUT_MS);
    ok = rec.step('Roulette C5 opens from the lobby on the lobby\'s session: /ws/c5-live tells 100', Boolean(opening),
      { frames: rec.frames.slice(0, 4).map((f) => f.frame), toast: await page.evaluate(() => window.__rlc.toast()) }) && ok;
    if (!ok) return 1;
    const initial = opening.frame;
    const row = initial.history?.[0];
    ok = rec.step('100 names the table, the chat room, the player and its balance, and the first round in the history with its lucky number',
      initial.tableId === '77886' && initial.chatRoomId === 'roulette_77886' && initial.user === player.displayName && initial.balance === SIGNUP_GRANT
      && row?.roundNumber === past && row?.result === '26' && row?.multipliers?.['straight:26'] === 100,
      { ...initial, history: initial.history?.slice(0, 2) }) && ok;
    ok = rec.step('the chat socket opens on the room 100 named', Boolean(await waitUntil(() => rec.frames.find((f) => f.socket === 'chat'), STEP_TIMEOUT_MS))) && ok;
    ok = rec.step('the game is on screen: 156 cells to tap, 157 places for the player\'s chips, the player\'s balance', await waitFor(page, (grant) => {
      const t = window.__rlc.table();
      return t.open && t.selfBetItems === 157 && window.__rlc.cells().length === 156 && t.money === grant;
    }, SIGNUP_GRANT, STEP_TIMEOUT_MS), { table: await table(), cells: await page.evaluate(() => window.__rlc.cells().length) }) && ok;
    await shot('1-table');

    // The round to play.
    const fake = layFakeRound(PLAYED, BET_SECONDS, REVEAL_AFTER);
    const betting = await waitUntil(() => rec.game(101).find((f) => f.frame.state === 'betting' && f.frame.roundNumber > past), JOIN_TIMEOUT_MS);
    ok = rec.step('the fake Dealer round opens ours: 101 betting with its seconds', Boolean(betting) && betting.frame.timer > 20, { betting: betting?.frame, fake }) && ok;
    if (!ok) return 1;
    const session = betting.frame.roundNumber;
    ok = rec.step('the page shows the round: "#session", a countdown, "Xin mời đặt cược"', await waitFor(page, (s) => {
      const t = window.__rlc.table();
      return t.state === 'betting' && t.session === `#${s}` && Number(t.countdown) > 15 && t.notice === 'Xin mời đặt cược';
    }, session, STEP_TIMEOUT_MS), await table()) && ok;
    const closesAt = Date.parse(psql(`SELECT to_char(closes_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.MS"Z"') FROM game.live_bet_round WHERE game_id = ${ROULETTE_C5} AND session_id = ${session}`));

    // 10 000 on each of the 32 numbers 0 … 31, through the chip panel and the cells (the socket runs a player's commands one at a time).
    ok = rec.step('the 10,000 chip is chosen', await page.evaluate((chip) => window.__rlc.chooseChip(chip), CHIP)) && ok;
    // As fast as the page can be tapped (CHIP_GAP_MS): each chip costs two messages — its 200 and the 216 the page sends after the 101 the
    // bet brings (DM:291) — so this runs past the page's budget (RouletteLiveGame.MessageBudget, live-core-13: 60 at once, one every 100 ms).
    // The core's default (20, then one every 250 ms, closed past it) cut the first real-client run off at the 31st message.
    const tappedFrom = rec.frames.length;
    for (const number of NUMBERS) {
      await page.evaluate((name) => window.__rlc.tap(name), `straight:${number}`);
      await sleep(CHIP_GAP_MS);
    }
    const thirtyTwo = await waitUntil(() => rec.game(103).find((f) => Object.keys(f.frame.bets ?? {}).filter((k) => k.startsWith('straight:')).length === 32), STEP_TIMEOUT_MS);
    const window32 = rec.frames.slice(tappedFrom).filter((f) => f.socket === 'game');
    const sent = window32.filter((f) => f.direction === 'out' && f.frame?.code === 200).map((f) => f.frame.bets.map((b) => b.type).join(','));
    const told = window32.filter((f) => f.direction === 'in' && f.frame?.code === 103).map((f) => Object.keys(f.frame.bets).filter((k) => k.startsWith('straight:')));
    ok = rec.step('tapped as fast as the page goes: every chip sent is answered, in the order sent, on the same socket (never closed, no second 100)',
      sent.length === 32 && sent.every((type, i) => type === `straight:${i}`)
      && told.length === 32 && told.every((keys, i) => keys.length === i + 1 && keys.includes(`straight:${i}`))
      && rec.game(100).length === 1 && rec.sockets.filter((s) => s.socket === 'game').length === 1,
    { sent: sent.length, told: told.map((keys) => keys.length), opened: rec.game(100).length, sockets: rec.sockets, spanMs: window32.length ? window32.at(-1).atMs - window32[0].atMs : null }) && ok;
    ok = rec.step('32 numbers: 103 tells each at 10,000, the cells show it, the balance label the ledger', Boolean(thirtyTwo)
      && NUMBERS.every((n) => thirtyTwo.frame.bets[`straight:${n}`] === CHIP)
      && await waitFor(page, ({ grant, spent, numbers }) => {
        const m = window.__rlc.mine();
        return numbers.every((n) => m[`straight:${n}`] === 10_000) && window.__rlc.table().money === grant - spent;
      }, { grant: SIGNUP_GRANT, spent: 32 * CHIP, numbers: NUMBERS }, STEP_TIMEOUT_MS) && balanceOf(player.username) === SIGNUP_GRANT - 32 * CHIP,
    { bets: thirtyTwo?.frame, mine: await mine(), table: await table(), ledger: balanceOf(player.username) }) && ok;

    // The 33rd number: the server refuses it (RL3), the page says so, nothing is taken.
    const refusedBefore = rec.game(407).length;
    await page.evaluate(() => window.__rlc.tap('straight:32'));
    const limit = await waitUntil(() => rec.game(407)[refusedBefore], STEP_TIMEOUT_MS);
    ok = rec.step('a 33rd number is refused: 407 "Bet limit reached", the page says "Bạn chỉ được cược tối đa 32 số", the ledger untouched',
      limit?.frame.message === 'Bet limit reached'
      && await waitFor(page, () => window.__rlc.table().notice === 'Bạn chỉ được cược tối đa 32 số', null, STEP_TIMEOUT_MS)
      && !(await mine())['straight:32'] && balanceOf(player.username) === SIGNUP_GRANT - 32 * CHIP,
    { limit: limit?.frame, table: await table(), mine: await mine(), ledger: balanceOf(player.username) }) && ok;

    // Two chips on Đen and one on Tá 1: outside bets are not numbers, the limit lets them through.
    await page.evaluate(() => window.__rlc.tap('black'));
    await waitUntil(() => rec.game(103).find((f) => f.frame.bets?.black === CHIP), STEP_TIMEOUT_MS);
    await sleep(CHIP_GAP_MS);
    await page.evaluate(() => window.__rlc.tap('black'));
    await sleep(CHIP_GAP_MS);
    await page.evaluate(() => window.__rlc.tap('dozen_1'));
    const spent = 35 * CHIP;
    ok = rec.step('Đen 20,000 and Tá 1 10,000: 103 tells the totals, the cells show them, the balance label the ledger', Boolean(await waitUntil(() => rec.game(103)
      .find((f) => f.frame.bets?.black === 2 * CHIP && f.frame.bets?.dozen_1 === CHIP && f.frame.bets?.['straight:17'] === CHIP), STEP_TIMEOUT_MS))
      && await waitFor(page, ({ grant, spent }) => {
        const m = window.__rlc.mine();
        return m.black === 20_000 && m.dozen_1 === 10_000 && window.__rlc.table().money === grant - spent;
      }, { grant: SIGNUP_GRANT, spent }, STEP_TIMEOUT_MS) && balanceOf(player.username) === SIGNUP_GRANT - spent,
    { mine: await mine(), table: await table(), ledger: balanceOf(player.username) }) && ok;
    if (!VIRTUAL) {
      ok = rec.step('the table\'s money (101) is our player\'s, one player', Boolean(await waitUntil(() => rec.game(101).find((f) => f.frame.roundNumber === session
        && f.frame.tableBets?.black === 2 * CHIP && f.frame.tableBets?.dozen_1 === CHIP && f.frame.tableBets?.['straight:31'] === CHIP
        && Object.keys(f.frame.tableBets).length === 34 && f.frame.players === 1), STEP_TIMEOUT_MS)), rec.game(101).slice(-2).map((f) => f.frame)) && ok;
    }
    await shot('2-bets');

    // Our chat: a line comes back to the page that said it.
    await page.evaluate(() => window.__rlc.say('Đen đi ae'));
    const said = await waitUntil(() => rec.chat('BACK_MESSAGE').find((f) => f.frame.body?.message === 'Đen đi ae'), STEP_TIMEOUT_MS);
    ok = rec.step('a chat line comes back from the room, the page shows it', Boolean(said) && said.frame.body.senderFullName === player.displayName
      && await waitFor(page, (name) => window.__rlc.table().chat.some((line) => line.message === 'Đen đi ae' && line.name.endsWith(name)), player.displayName, STEP_TIMEOUT_MS),
    { said: said?.frame, chat: (await table()).chat.slice(-3) }) && ok;

    // A tip of 10 000 through the gift popup: real coins, the room told DEALER_TIPS naming the round's dealer.
    const dealer = betting.frame.dealerName;
    await page.evaluate(() => window.__rlc.tip(10_000));
    const tipped = await waitUntil(() => rec.chat('BACK_USER_EVENT').find((f) => f.frame.body?.type === 'DEALER_TIPS' && f.frame.body?.message === `10000-${dealer}`), STEP_TIMEOUT_MS);
    const afterTip = SIGNUP_GRANT - spent - 10_000;
    ok = rec.step('a tip of 10,000: the ledger moved it, the room is told DEALER_TIPS naming the round\'s dealer, the balance label follows', Boolean(dealer) && Boolean(tipped)
      && tipped.frame.body.senderFullName === player.displayName && balanceOf(player.username) === afterTip
      && await waitFor(page, (want) => window.__rlc.table().money === want, afterTip, STEP_TIMEOUT_MS),
    { dealer, tipped: tipped?.frame, told: rec.chat('BACK_USER_EVENT').map((f) => f.frame.body), ledger: balanceOf(player.username), table: await table() }) && ok;
    // Patch #53 (#35's): each line once, in order.
    ok = rec.step('the chat box shows the line, then the tip, each once', await waitFor(page, ({ name, dealer }) => {
      const shown = window.__rlc.shownChat();
      return shown.length === 2 && shown[0] === `${name}: Đen đi ae` && shown[1] === `${name} đã tip ${dealer}`;
    }, { name: player.displayName, dealer }, STEP_TIMEOUT_MS), await page.evaluate(() => window.__rlc.shownChat())) && ok;
    await page.evaluate(() => window.__rlc.askTopTip());
    ok = rec.step('the tip ranking (114) lists the player with 10,000', Boolean(await waitUntil(() => rec.game(114).find((f) => f.frame.data?.some((r) => r.displayName === player.displayName && r.amount === 10_000)), STEP_TIMEOUT_MS)),
      rec.game(114).slice(-1).map((f) => f.frame)) && ok;
    await shot('3-chat-tip');

    const stopped = await waitFor(page, () => window.__rlc.table().notice === 'Ngưng cược', null, (BET_SECONDS + 10) * 1_000);
    const stoppedAt = Date.now();
    ok = rec.step('the page stops betting no later than our close (and less than two seconds before)', stopped && stoppedAt <= closesAt + 500 && closesAt - stoppedAt < 2_000,
      { stoppedAt: new Date(stoppedAt).toISOString(), closesAt: new Date(closesAt).toISOString(), aheadMs: closesAt - stoppedAt }) && ok;

    // The Dealer's lock, 3 s after ours (live-core-11): its lucky numbers are named before the ball falls — 101 'waiting' with them, the page
    // draws "X200" on 17 and "X50" on 23 while no result is in.
    const lit = await waitUntil(() => rec.game(101).find((f) => f.frame.roundNumber === session && f.frame.state === 'waiting'), RESULT_TIMEOUT_MS);
    ok = rec.step('the Dealer locks and names its lucky numbers: 101 waiting with them, the page draws X200 on 17 and X50 on 23 before the result',
      JSON.stringify(lit?.frame.multipliers) === JSON.stringify({ 'straight:17': 200, 'straight:23': 50 }) && lit?.frame.result === undefined
      && await waitFor(page, () => {
        const b = window.__rlc.lights().badges;
        return b['17'] === 'X200' && b['23'] === 'X50' && Object.keys(b).length === 2;
      }, null, STEP_TIMEOUT_MS) && !rec.game(101).some((f) => f.frame.roundNumber === session && f.frame.state === 'result' && f.atMs < lit.atMs),
    { lit: lit?.frame, lights: await page.evaluate(() => window.__rlc.lights()) }) && ok;
    await shot('4-waiting');

    const shown = await waitUntil(() => rec.game(101).find((f) => f.frame.roundNumber === session && f.frame.state === 'result'), RESULT_TIMEOUT_MS);
    ok = rec.step('the Dealer\'s result shows: 101 result with "17" and the round\'s lucky numbers', shown?.frame.result === '17'
      && shown?.frame.multipliers?.['straight:17'] === 200 && shown?.frame.multipliers?.['straight:23'] === 50 && Object.keys(shown?.frame.multipliers ?? {}).length === 2,
    { shown: shown?.frame, fakes: rec.fakes.map(({ done, ...f }) => f) }) && ok;
    const won = await waitUntil(() => rec.game(104).find((f) => f.frame.result === '17'), RESULT_TIMEOUT_MS);
    ok = rec.step('104 tells the page what came back: the lucky straight ×200 2,000,000, Đen 40,000; the six winning names', won?.frame.win?.['straight:17'] === 2_000_000
      && won?.frame.win?.black === 40_000 && Object.keys(won?.frame.win ?? {}).length === 2
      && JSON.stringify(won?.frame.win_options) === JSON.stringify(['straight:17', 'black', 'odd', 'low', 'dozen_2', 'column_2']), won?.frame) && ok;
    const expected = afterTip + 2_040_000;
    ok = rec.step('the page shows +2,040,000, lights 17 and its five outside cells, and its balance label is the ledger\'s', await waitFor(page, (want) => {
      const t = window.__rlc.table();
      const lit = window.__rlc.lights().lit.join(',');
      return window.__rlc.digits(t.won) === 2_040_000 && t.money === want && lit === ['17', 'black', 'column_2', 'dozen_2', 'low', 'odd'].sort().join(',');
    }, expected, STEP_TIMEOUT_MS) && balanceOf(player.username) === expected,
    { table: await table(), lights: await page.evaluate(() => window.__rlc.lights()), ledger: balanceOf(player.username) }) && ok;
    await shot('5-result');

    const starting = await waitUntil(() => rec.game(101).find((f) => f.frame.roundNumber === session && f.frame.state === 'starting'), STEP_TIMEOUT_MS);
    ok = rec.step('once over (101 starting) the page draws the lucky badges: X200 on 17, X50 on 23', Boolean(starting) && await waitFor(page, () => {
      const b = window.__rlc.lights().badges;
      return b['17'] === 'X200' && b['23'] === 'X50' && Object.keys(b).length === 2;
    }, null, STEP_TIMEOUT_MS), { starting: starting?.frame, lights: await page.evaluate(() => window.__rlc.lights()) }) && ok;
    await shot('6-lucky');

    // The page asked for its history once at its opening: the answer wanted is the one after this ask.
    const asked = rec.game(106).length;
    await page.evaluate(() => window.__rlc.askHistory());
    const history = await waitUntil(() => rec.game(106)[asked], STEP_TIMEOUT_MS);
    const lines = (history?.frame.bets ?? []).filter((bet) => bet.roundNumber === session);
    const line = (option) => lines.find((bet) => bet.betOption === option);
    const said17 = line('straight:17');
    ok = rec.step('the bet history (106) has the round\'s 34 bets: the lucky 17 and Đen won, Tá 1 and the other numbers lost', lines.length === 34
      && `${said17?.status}:${said17?.betAmount}:${said17?.winAmount}` === 'WIN:10000:2000000'
      && `${line('black')?.status}:${line('black')?.betAmount}:${line('black')?.winAmount}` === 'WIN:20000:40000'
      && `${line('dozen_1')?.status}:${line('dozen_1')?.betAmount}:${line('dozen_1')?.winAmount}` === 'LOSE:10000:0'
      && lines.filter((bet) => bet.status === 'LOSE').length === 32 && lines.every((bet) => typeof bet.roundResult === 'string' && bet.roundResult.split('-')[0] === '17'),
    { lines: lines.map((bet) => `${bet.betOption}:${bet.status}:${bet.betAmount}:${bet.winAmount}:${bet.roundResult}`) }) && ok;
    await sleep(1_000);
    await shot('7-history');

    // The win ranking: the day's real winners by net — 2 040 000 back on 350 000 bet — and the virtual top's racers when it is on.
    // Read as the REST answer the popup draws its rows from (its _data is shared with the tip list, which every 114 refills: RP:215-232).
    const rankingAnswer = page.waitForResponse((r) => r.url().includes('/api100/gameapi/public/ranking?gameId=435'), { timeout: STEP_TIMEOUT_MS })
      .then((r) => r.json()).catch(() => null);
    await page.evaluate(() => window.__rlc.askRanking());
    const ranking = await rankingAnswer;
    ok = rec.step('the win ranking (REST, as its popup draws it) lists the player with its net of the day, +1,690,000', ranking?.status === 0
      && ranking.data.some((row) => row.displayName === player.displayName && row.total === 1_690_000), ranking) && ok;
    await fake.done;

    // Round 2 — the inside gates, on a round the core refunds: the Dealer names a ×2000 the page's guide does not print, so the rules price
    // nothing (null), every coin comes back, no 104 tells it — and live-core-12's diagnosis names why in the game host's log.
    const beforeRefund = balanceOf(player.username);
    const refundFake = layFakeRound({ result: '5', lightning: 'straight:5=2000' }, LATER_BET_SECONDS, 4);
    const second = await waitUntil(() => rec.game(101).find((f) => f.frame.state === 'betting' && f.frame.roundNumber > session), JOIN_TIMEOUT_MS);
    ok = rec.step('a second round opens ours', Boolean(second), { second: second?.frame, refundFake }) && ok;
    if (!ok) return 1;
    const refunded = second.frame.roundNumber;
    await waitFor(page, (s) => window.__rlc.table().state === 'betting' && window.__rlc.table().session === `#${s}`, refunded, STEP_TIMEOUT_MS);
    for (const name of INSIDE) {
      await page.evaluate((n) => window.__rlc.tap(n), name);
      await sleep(CHIP_GAP_MS);
    }
    const insideTold = await waitUntil(() => rec.game(103).find((f) => INSIDE.every((n) => f.frame.bets?.[n] === CHIP) && Object.keys(f.frame.bets).length === INSIDE.length), STEP_TIMEOUT_MS);
    ok = rec.step('split, street, corner, six-line, trio and red through their cells: 103 tells each at 10,000, the cells show it, the ledger took 60,000', Boolean(insideTold)
      && await waitFor(page, (names) => { const m = window.__rlc.mine(); return names.every((n) => m[n] === 10_000); }, INSIDE, STEP_TIMEOUT_MS)
      && balanceOf(player.username) === beforeRefund - INSIDE.length * CHIP, { told: insideTold?.frame, mine: await mine(), ledger: balanceOf(player.username) }) && ok;
    await shot('8-inside');
    const restored = await waitUntil(() => balanceOf(player.username) === beforeRefund, (LATER_BET_SECONDS + 30) * 1_000, 500);
    await refundFake.done;
    ok = rec.step('a ×2000 the page does not print: the core refunds the round — every coin back, no 104 for it, the balance label the ledger', Boolean(restored)
      && !rec.game(104).some((f) => f.frame.roundId === `77886-${refunded}`)
      && await waitFor(page, (want) => window.__rlc.table().money === want, beforeRefund, STEP_TIMEOUT_MS),
    { ledger: balanceOf(player.username), table: await table(), fake: { out: refundFake.out, code: refundFake.code } }) && ok;
    const hostLog = await fs.readFile(path.join(artifacts, 'Platform.GameHost.log'), 'utf8').catch(() => '');
    // The log is JSON: its encoder may write '=' as =.
    const diagnosed = hostLog.split('\n').find((line) => line.includes('multiplier-out-of-range')
      && (line.includes('straight:5=2000') || line.includes('straight:5\\u003D2000')));
    ok = rec.step('the game host logged why it does not read: multiplier-out-of-range (straight:5=2000)', Boolean(diagnosed), diagnosed?.slice(0, 400) ?? `${hostLog.length} bytes of log`) && ok;

    // Round 3 — "Đặt lại": the last round's six gates in one 200; the ball on 1 pays every inside gate its multiple.
    const rebetFake = layFakeRound({ result: '1', lightning: 'straight:1=50' }, LATER_BET_SECONDS, 4);
    const third = await waitUntil(() => rec.game(101).find((f) => f.frame.state === 'betting' && f.frame.roundNumber > refunded), JOIN_TIMEOUT_MS);
    ok = rec.step('a third round opens ours', Boolean(third), { third: third?.frame, rebetFake }) && ok;
    if (!ok) return 1;
    const rebetRound = third.frame.roundNumber;
    await waitFor(page, (s) => window.__rlc.table().state === 'betting' && window.__rlc.table().session === `#${s}`, rebetRound, STEP_TIMEOUT_MS);
    const rebetFrom = rec.frames.length;
    await page.evaluate(() => window.__rlc.rebet());
    const rebet = await waitUntil(() => rec.frames.slice(rebetFrom).find((f) => f.socket === 'game' && f.direction === 'out' && f.frame?.code === 200), STEP_TIMEOUT_MS);
    const rebetTold = await waitUntil(() => rec.game(103).find((f) => f.atMs > (rebet?.atMs ?? Infinity) && INSIDE.every((n) => f.frame.bets?.[n] === CHIP)), STEP_TIMEOUT_MS);
    ok = rec.step('"Đặt lại" sends the last round\'s six gates in one 200: 103 tells them, the ledger took 60,000', rebet?.frame.bets?.length === INSIDE.length
      && INSIDE.every((n) => rebet.frame.bets.some((bet) => bet.type === n && bet.amount === CHIP)) && Boolean(rebetTold)
      && balanceOf(player.username) === beforeRefund - INSIDE.length * CHIP, { rebet: rebet?.frame, told: rebetTold?.frame, ledger: balanceOf(player.username) }) && ok;
    const won3 = await waitUntil(() => rec.game(104).find((f) => f.frame.roundId === `77886-${rebetRound}`), RESULT_TIMEOUT_MS);
    const insideWins = { 'split:1_2': 180_000, 'street:1_2_3': 120_000, 'corner:1_2_4_5': 90_000, 'six_line:1_2_3_4_5_6': 60_000, 'trio:0_1_2': 120_000, red: 20_000 };
    ok = rec.step('the ball on 1 pays each inside gate its multiple — split 18×, street and trio 12×, corner 9×, six-line 6×, red 2× —: 590,000, the page shows +590,000, the ledger',
      JSON.stringify(Object.fromEntries(Object.entries(won3?.frame.win ?? {}).sort())) === JSON.stringify(Object.fromEntries(Object.entries(insideWins).sort()))
      && await waitFor(page, (want) => window.__rlc.digits(window.__rlc.table().won) === 590_000 && window.__rlc.table().money === want, beforeRefund + 530_000, STEP_TIMEOUT_MS)
      && balanceOf(player.username) === beforeRefund + 530_000, { won: won3?.frame, table: await table(), ledger: balanceOf(player.username) }) && ok;
    await shot('9-rebet');
    await rebetFake.done;

    // Round 4 — past the page's budget (live-core-13): 80 chips on Đen back to back (an outside gate: no 32-number cap). The socket holds
    // the page back past 60 messages at once (then one every 100 ms) — it never closes, never drops: every chip is answered, in order, on
    // the same socket, and the ledger took every one. The flow replays the budget over what the page sent: it must have run past it.
    const SPAM = 80;
    const beforeSpam = balanceOf(player.username);
    const spamFake = layFakeRound({ result: '2', lightning: 'straight:2=50' }, LATER_BET_SECONDS, 2);
    const fourth = await waitUntil(() => rec.game(101).find((f) => f.frame.state === 'betting' && f.frame.roundNumber > rebetRound), JOIN_TIMEOUT_MS);
    ok = rec.step('a fourth round opens ours', Boolean(fourth), { fourth: fourth?.frame, spamFake }) && ok;
    if (!ok) return 1;
    await waitFor(page, (s) => window.__rlc.table().state === 'betting' && window.__rlc.table().session === `#${s}`, fourth.frame.roundNumber, STEP_TIMEOUT_MS);
    const socketsBefore = rec.sockets.filter((s) => s.socket === 'game').length;
    const spamFrom = rec.frames.length;
    for (let i = 0; i < SPAM; i++) {
      await page.evaluate(() => window.__rlc.tap('black'));
    }
    const allTold = await waitUntil(() => rec.frames.slice(spamFrom).find((f) => f.socket === 'game' && f.direction === 'in' && f.frame?.code === 103 && f.frame.bets?.black === SPAM * CHIP), STEP_TIMEOUT_MS);
    const spamFrames = rec.frames.slice(spamFrom).filter((f) => f.socket === 'game');
    const spamSent = spamFrames.filter((f) => f.direction === 'out' && f.frame?.code === 200).length;
    const spamTold = spamFrames.filter((f) => f.direction === 'in' && f.frame?.code === 103).map((f) => f.frame.bets?.black);
    // The budget replayed over every message the page sent on this socket (RouletteLiveGame.MessageBudget: 60, then one per 100 ms).
    const sentOnSocket = rec.frames.filter((f) => f.socket === 'game' && f.direction === 'out' && f.atMs >= rec.sockets.filter((s) => s.socket === 'game').at(-1).atMs);
    let tokens = 60;
    let held = 0;
    let last = sentOnSocket[0]?.atMs ?? 0;
    for (const f of sentOnSocket) {
      tokens = Math.min(60, tokens + (f.atMs - last) / 100);
      last = f.atMs;
      if (tokens < 1) { held++; tokens = 0; } else tokens -= 1;
    }
    ok = rec.step(`${SPAM} chips back to back, past the page's budget: every one answered in order on the same socket, the ledger took ${SPAM * CHIP}`,
      Boolean(allTold) && spamSent === SPAM && spamTold.length === SPAM && spamTold.every((amount, i) => amount === (i + 1) * CHIP)
      && held > 0 && rec.sockets.filter((s) => s.socket === 'game').length === socketsBefore && rec.sockets.filter((s) => s.socket === 'game').at(-1).closedAtMs === null
      && balanceOf(player.username) === beforeSpam - SPAM * CHIP,
    { sent: spamSent, told: spamTold.length, last: spamTold.at(-1), heldMessages: held, sockets: rec.sockets.filter((s) => s.socket === 'game').length, ledger: balanceOf(player.username),
      spanMs: spamFrames.length ? spamFrames.at(-1).atMs - spamFrames[0].atMs : null }) && ok;
    await spamFake.done;

    const notJson = rec.frames.filter((f) => f.frame?.notJson);
    ok = rec.step('every frame of both sockets is JSON', notJson.length === 0 && rec.frames.length > 20, { frames: rec.frames.length, notJson: notJson.length }) && ok;
    const errors = rec.pageErrors.filter((e) => !/livestream|video|stream-token|webview|player/i.test(e.text));
    ok = rec.step('no page error (the video\'s aside)', errors.length === 0, rec.pageErrors.slice(0, 10)) && ok;
    ok = rec.step('no request off the site', rec.foreign.length === 0, rec.foreign.slice(0, 10)) && ok;
    return ok ? 0 : 1;
  } catch (error) {
    rec.step('the flow ran to its end', false, { error: `${error.name}: ${error.message}`.slice(0, 500) });
    return 1;
  } finally {
    await fs.writeFile(path.join(artifacts, 'roulettec5-flow.json'), JSON.stringify({ ...rec, fakes: rec.fakes.map(({ done, ...f }) => f) }, null, 1));
    await browser.close();
  }
}

process.exit(await main());
