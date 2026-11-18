#!/usr/bin/env node
// Tài Xỉu Jackpot (gid 327, the C5 page c5_taixiujackpot) on the REAL client, on this machine (docs/THIET-KE-TAI-XIU-JACKPOT.md §9, G4): run by
// e2e/c5taixiujackpot-local.mjs. A first fake Dealer round is laid and revealed before the page comes (its road is not empty). Then one player
// boots the client, signs up through the lobby's RegisterPopup, opens Tài Xỉu Jackpot from the lobby (LobbyViewController.playGame, patch #45:
// the lobby's own session is the page's login, its CONFIG from /gw/live/c5/config/c5_taixiujackpot) and plays:
//   * the page's sockets are /ws/c5-live (its 100 names the player, its history the first round) and /ws/c5-chat;
//   * the video: the page asks stream-token (answered here by a fake player page, as e2e/baucualive-tab.mjs) and plays it in its iframe;
//   * bets through the page's own gates: Tài 10 000, Lẻ twice 10 000, then Xỉu 10 000 — both sides of a pair (the owner's Q3); each gate shows
//     the player's money, the balance label what the ledger holds;
//   * a chat line comes back; a tip of 10 000 through its gift popup moves the coins (ledger), 108, and the room is told DEALER_TIPS naming
//     the round's dealer ("10000-<dealer>", Live polish #1); the tip ranking (114) lists the player;
//   * the game socket dropped mid-round: the page comes back on its own and its 100 shows its bets;
//   * "Ngưng cược" comes no later than our close (game.live_bet_round.closes_at, read from the database);
//   * the Dealer's 2-5-6 (Tài, Lẻ): 101 "starting" with it, 104 {big: 19 500, odd: 39 000} (1.95, the stake included), "+58,500", the
//     balance label is the ledger's, the road's first bead is the round;
//   * the bet history (106) has the round's three gates; the win ranking (REST, the game host's) lists the player's day, +18 500; the jackpot
//     history (117) is empty;
//   * patch #45 K4: the tab hidden 2 s and shown keeps the same iframe, its page, no new ticket and no loading screen; hidden past 2 minutes
//     (the page's clock moved on), it reloads as the original;
//   * a round the operator voids (live-void) refunds the bet, and its result tells nothing won;
//   * no page error but the video's, every frame of both sockets JSON, no request off the site.
// With E2E_VIRTUAL=1 the page's table totals hold the virtual guests' chips: the flow then checks our money in the database alone.
//
// Environment:
//   BASE_URL, E2E_PG, E2E_PSQL, E2E_WORKER_DLL, E2E_WORKER_ENV, E2E_VIRTUAL   set by e2e/c5taixiujackpot-local.mjs
//   E2E_ARTIFACTS_DIR   where to write the artifacts
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawn, spawnSync } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const SIGNUP_GRANT = Number(process.env.E2E_SIGNUP_GRANT ?? 10_000_000);
const TAIXIU_JACKPOT = 327;                 // Define.ts:422
const BOOT_TIMEOUT_MS = 90_000;
const STEP_TIMEOUT_MS = 20_000;
const JOIN_TIMEOUT_MS = 90_000;
const BET_SECONDS = 50;                     // the fake Dealer round's betting time: ours closes 3 s before it
const RESULT_TIMEOUT_MS = 90_000;
const STREAM_TOKEN_PATH = '/gw/live/c5/stream-token';
const VIRTUAL = process.env.E2E_VIRTUAL === '1';

const baseUrl = process.env.BASE_URL;
const artifacts = process.env.E2E_ARTIFACTS_DIR;
if (!baseUrl || !artifacts || !process.env.E2E_PG || !process.env.E2E_WORKER_DLL || !process.env.E2E_WORKER_ENV) {
  console.error('BASE_URL, E2E_ARTIFACTS_DIR, E2E_PG, E2E_WORKER_DLL and E2E_WORKER_ENV are required (run e2e/c5taixiujackpot-local.mjs)');
  process.exit(2);
}

const started = Date.now();
const rec = {
  steps: [],
  frames: [],          // every frame of /ws/c5-live and /ws/c5-chat: { atMs, socket, direction, frame }
  sockets: [],         // every game / chat socket opened: { atMs, socket, closedAtMs }
  tickets: [],         // the stream-token asks answered: { atMs, n, body }
  pageErrors: [],
  foreign: [],
  fakes: [],
  now: () => Date.now() - started,
  step(name, ok, detail) {
    this.steps.push({ atMs: this.now(), name, ok: Boolean(ok), detail: detail ?? null });
    console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${ok || detail === undefined ? '' : ` — ${JSON.stringify(detail).slice(0, 600)}`}`);
    return Boolean(ok);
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

function worker(args) {
  const dll = process.env.E2E_WORKER_DLL;
  return spawn('dotnet', [dll, ...args], { cwd: path.dirname(dll), env: { ...process.env, ...JSON.parse(process.env.E2E_WORKER_ENV) }, stdio: ['ignore', 'pipe', 'pipe'] });
}

// One fake Dealer round by the worker's own command: it opens, waits its betting time and the reveal, then reveals.
function layFakeRound(result, betSeconds, revealAfter) {
  const child = worker(['live-fake-round', String(TAIXIU_JACKPOT), '--result', result, '--bet-seconds', String(betSeconds), '--reveal-after', String(revealAfter)]);
  const fake = { result, out: '', err: '', code: null };
  child.stdout.on('data', (data) => { fake.out += data; });
  child.stderr.on('data', (data) => { fake.err += data; });
  fake.done = new Promise((resolve) => child.on('exit', (code) => { fake.code = code; resolve(code); }));
  rec.fakes.push(fake);
  return fake;
}

// The operator's refund of one of our rounds (live-void): its exit code.
async function voidRound(roundId) {
  const child = worker(['live-void', '--round', String(roundId), '--by', 'e2e', '--note', 'the e2e flow']);
  let out = '';
  child.stdout.on('data', (data) => { out += data; });
  child.stderr.on('data', (data) => { out += data; });
  const code = await new Promise((resolve) => child.on('exit', resolve));
  return { code, out: out.slice(-400) };
}

// Runs in the page before any of its scripts: the client's own objects, found by their registered class names; the tab's visibility as the
// page's handler reads it (document.hidden), switched by the flow; the page's clock, moved on by the flow.
function pageHelpers() {
  let hidden = false;
  Object.defineProperty(document, 'hidden', { configurable: true, get: () => hidden });
  Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => (hidden ? 'hidden' : 'visible') });
  const realNow = Date.now.bind(Date);
  let ahead = 0;
  Date.now = () => realNow() + ahead;
  window.__txj = {
    cls(name) { return window.cc && cc.js.getClassByName(name); },
    any(name) {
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
    view() { const c = this.cls('C5TXJP_ViewController'); return c ? c.getInstance() : null; },
    table() {
      const v = this.view();
      if (!v) return { open: false };
      const notify = this.any('C5TXJP_NotifyViewController');
      const win = this.any('C5TXJP_NotifyWinMoneyViewController');
      const chat = this.any('C5TXJP_ChatViewController');
      return {
        open: true,
        user: v.lblUserName.string,
        money: this.digits(v.lblUserMoney.string),
        session: v.lblPhienId.string,
        countdown: v.lblTimeCountDown.string,
        notice: notify && notify.lblMessage ? notify.lblMessage.string : null,
        won: win && win.lblWinMoney ? win.lblWinMoney.string : null,
        canBet: v.canBet,
        mine: { big: this.digits(v.lblBigAmountBetted.string), small: this.digits(v.lblSmallAmountBetted.string), even: this.digits(v.lblEvenAmountBetted.string), odd: this.digits(v.lblOddAmountBetted.string) },
        road: (v.historyRoundInfos || []).slice(0, 3).map((round) => round.result),
        chat: chat && chat.chatItemViews ? chat.chatItemViews.filter((item) => item.node.active).map((item) => `${item.lblChatUsername ? item.lblChatUsername.string : ''}|${item.lblChatMessage ? item.lblChatMessage.string : ''}`) : [],
      };
    },
    chooseChip(value) { const b = this.cls('C5TXJPBetController').getInstance(); b.setCurrentBetChipAmount(value); return b.getCurrentBetChipAmount() === value; },
    tap(gate) {
      const v = this.view();
      ({ big: () => v.onButtonBetBigClicked(), small: () => v.onButtonBetSmallClicked(), even: () => v.onButtonBetEvenClicked(), odd: () => v.onButtonBetOddClicked() })[gate]();
      return true;
    },
    // Every chat row the page shows, in the order on screen (the pool's order is its rows' order, C5TXJP_ChatViewController.ts:121-127):
    // a line's "name: text", a tip's "name đã tip LABEL" (its labels are its own, C5TXJP_ChatItemViewController.ts:118-127).
    chatShown() {
      const chat = this.any('C5TXJP_ChatViewController');
      return chat && chat.chatItemViews ? chat.chatItemViews.map((item) => (item.lblChatMessage.string
        || `${item.lblChatUsernameOnDealerTip.string}${item.lblChatMessageOnDealerTip.string}`).trim()).filter((row) => row) : [];
    },
    say(text) { const chat = this.any('C5TXJP_ChatViewController'); chat.edbChat.string = text; chat.onEditingEnded(); return true; },
    tip(value) { this.any('C5TXJP_GiftPopupViewController').onButtonTipClicked(value); return true; },
    askTopTip() { this.any('C5TXJP_RankViewController').showTipRanking(); return true; },
    askHistory() { this.any('C5TXJP_HistoryBetViewController').show(); return true; },
    askRanking() { this.view().btnRanking.node.emit('click'); return true; },
    askJackpotHistory() { this.any('C5TXJP_JackpotHistoryViewController').show(); return true; },
    jackpotHistoryEmpty() { const j = this.any('C5TXJP_JackpotHistoryViewController'); return Boolean(j && j.nodeNoData && j.nodeNoData.active); },
    dropGameSocket() { this.cls('C5TXJP_NetworkController').getInstance().wsGame.close(); return true; },
    loading() { const l = this.any('C5TXJP_LoadingViewController'); return Boolean(l && l.isOpening()); },
    setHidden(value) { hidden = value; document.dispatchEvent(new Event('visibilitychange')); },
    moveClockOn(ms) { ahead += ms; },
    // The video's iframe as the page holds it: its src, a mark this flow puts on it (the same element keeps it), whether the page counts it loaded.
    video() {
      const v = this.view();
      const live = v && v.liveStreamViewController;
      const wv = live && live.webView;
      const frame = wv && wv._impl && (wv._impl._iframe || wv._impl.webview);
      return { src: frame ? frame.getAttribute('src') : null, mark: frame && frame.dataset ? frame.dataset.e2e || null : null, loaded: Boolean(live && live.isWebViewLoaded) };
    },
    markVideo(mark) {
      const wv = this.view().liveStreamViewController.webView;
      const frame = wv._impl && (wv._impl._iframe || wv._impl.webview);
      if (frame) frame.dataset.e2e = mark;
      return Boolean(frame);
    },
  };
}

// The fake player page: the real one is the operator's, on its own domain (patch #38).
const FAKE_PLAYER = '<!doctype html><meta charset="utf-8"><title>e2e player</title><body style="background:#123">e2e player</body>';

async function main() {
  await fs.mkdir(artifacts, { recursive: true });
  const browser = await chromium.launch({ headless: process.env.E2E_HEADED !== '1' });
  const context = await browser.newContext({ viewport: { width: 1280, height: 720 }, serviceWorkers: 'block', ignoreHTTPSErrors: true });
  const origin = new URL(baseUrl).origin;
  await context.route(`**${STREAM_TOKEN_PATH}*`, (route) => {
    const n = rec.tickets.length + 1;
    rec.tickets.push({ atMs: rec.now(), n, body: route.request().postData() });
    route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ success: 1, data: { token: `e2e${n}`, url: `${origin}/e2e-player/${n}.html` } }) });
  });
  await context.route('**/e2e-player/*', (route) => route.fulfill({ status: 200, contentType: 'text/html', body: FAKE_PLAYER }));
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
  const player = { username: `txj${stamp.slice(-7)}`, password: 'secret123', displayName: `txjp${stamp.slice(-4)}` };
  let ok = true;
  const shot = async (name) => page.screenshot({ path: path.join(artifacts, `${name}.png`) }).catch(() => {});
  const table = () => page.evaluate(() => window.__txj.table());
  const video = () => page.evaluate(() => window.__txj.video());
  const openGames = () => rec.sockets.filter((s) => s.socket === 'game' && s.closedAtMs === null);
  // Patch #45 K5: the chat socket opened again is told the room's history again (BACK_ROOM_DATA); a room of fewer than 20 lines leaves rows of
  // the pool unfilled — they must not keep what they showed. The player's line and tip show once each; the history seen proves it was read.
  // Live polish #1 (538f4704): a tip names the round's dealer, "<amount>-<dealer>"; the page shows "đã tip " and the label cut to 6 characters,
  // upper-cased (C5TXJP_ChatItemViewController.ts:121-124, C5TXJP_StringHelper.ts:19) — the fake feed's "Fake" reads "FAKE".
  // Each line told after the history takes the pool's oldest row, even while rows the history left empty remain (bindingNewMessage,
  // C5TXJP_ChatViewController.ts:127-132, as the original): the history's first lines go first. A history line is shown once when the lines told
  // since are fewer than its place in the history the page kept (its last 20), else not at all — never twice. With the guests' chat (E2E_VIRTUAL,
  // 20 lines a minute and tip bursts) a guest's line often comes within the second; without guests nothing comes and both must show.
  let dealer = null;
  const chatShownOnce = async (name, roomsBefore) => {
    const room = await waitUntil(() => rec.chat('BACK_ROOM_DATA')[roomsBefore], 20_000);
    await sleep(1_000);
    const toldSince = () => ['BACK_MESSAGE', 'BACK_USER_EVENT'].reduce((n, type) => n + rec.chat(type).filter((f) => f.atMs > room.atMs && f.frame.body?.message).length, 0);
    let rows = [];
    let told = -1;
    for (let tries = 0; tries < 10; tries++) {
      const before = toldSince();
      rows = await page.evaluate(() => window.__txj.chatShown());
      if (toldSince() === before) { told = before; break; }
      await sleep(200);
    }
    const kept = room?.frame.body?.messages?.slice(-20) ?? [];
    const lineAt = kept.findIndex((m) => m.senderFullName === player.displayName && m.type === 'MESSAGE' && m.message === 'Tài đi ae');
    const tipAt = kept.findIndex((m) => m.senderFullName === player.displayName && m.type === 'DEALER_TIPS' && m.message === `10000-${dealer}`);
    const wantLine = lineAt >= told ? 1 : 0;
    const wantTip = tipAt >= told ? 1 : 0;
    const line = rows.filter((row) => row === `${player.displayName}: Tài đi ae`).length;
    const tipRow = dealer ? `${player.displayName} đã tip ${dealer.slice(0, 6).toUpperCase()}` : null;
    const tip = rows.filter((row) => row === tipRow).length;
    return rec.step(name, Boolean(room) && Boolean(dealer) && told >= 0 && lineAt >= 0 && tipAt >= 0 && line === wantLine && tip === wantTip
      && (VIRTUAL || (wantLine === 1 && wantTip === 1)),
    { line, tip, wantLine, wantTip, lineAt, tipAt, told, tipRow, history: room?.frame.body?.messages?.length ?? null, rows });
  };

  try {
    // A first Dealer round, revealed before the page comes: the page's road is never empty.
    const first = layFakeRound('1,1,5', 3, 1);
    ok = rec.step('a first fake Dealer round is laid and revealed', await first.done === 0, first) && ok;
    if (!ok) return 1;
    const past = Number(psql(`SELECT session_id FROM game.live_round WHERE game_id = ${TAIXIU_JACKPOT} ORDER BY session_id DESC LIMIT 1`));

    await page.goto(baseUrl, { waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
    ok = rec.step('the lobby is ready, logged out', await waitFor(page, () => {
      const s = window.__txj && window.__txj.lobbyState();
      const popups = window.__txj && window.__txj.cls('PopupController');
      return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
    }, null, BOOT_TIMEOUT_MS)) && ok;
    if (!ok) return 1;

    await page.evaluate(() => { const lobby = window.__txj.lobby(); lobby.btn_register.node.emit('click', lobby.btn_register); });
    ok = rec.step('the register popup opens', await waitFor(page, () => Boolean(window.__txj.any('RegisterPopup')), null, STEP_TIMEOUT_MS)) && ok;
    if (!ok) return 1;
    await page.evaluate((p) => {
      const r = window.__txj.any('RegisterPopup');
      r.edtBox_username.string = p.username;
      r.edtBox_password.string = p.password;
      r.edtBox_retype_password.string = p.password;
      r.edtBox_displayname.string = p.displayName;
      r.registerAcc();
    }, player);
    ok = rec.step('signed up: the lobby shows the name and the grant', await waitFor(page, ({ name, grant }) => {
      const s = window.__txj.lobbyState();
      return s.loggedIn && s.name === name && s.gold === grant;
    }, { name: player.displayName, grant: SIGNUP_GRANT }, STEP_TIMEOUT_MS), await page.evaluate(() => ({ ...window.__txj.lobbyState(), toast: window.__txj.toast() }))) && ok;
    if (!ok) return 1;

    await page.evaluate((gid) => window.__txj.playGame(gid), TAIXIU_JACKPOT);
    const opening = await waitUntil(() => rec.game(100)[0], JOIN_TIMEOUT_MS);
    ok = rec.step('Tài Xỉu Jackpot opens from the lobby on the lobby\'s session (patch #45): /ws/c5-live tells 100', Boolean(opening),
      { frames: rec.frames.slice(0, 4).map((f) => f.frame), toast: await page.evaluate(() => window.__txj.toast()) }) && ok;
    if (!ok) return 1;
    const initial = opening.frame;
    ok = rec.step('100 names the player and has the first round on the road', initial.user === player.displayName
      && initial.history?.[0]?.roundNumber === past && initial.history?.[0]?.result === '1,1,5', { ...initial, history: initial.history?.slice(0, 2) }) && ok;
    ok = rec.step('the chat socket opens on the page\'s room', Boolean(await waitUntil(() => rec.frames.find((f) => f.socket === 'chat'), STEP_TIMEOUT_MS))) && ok;
    ok = rec.step('the game is on screen: the player\'s name and balance (refresh-money), the road\'s first bead', await waitFor(page, ({ grant, name }) => {
      const t = window.__txj.table();
      return t.open && t.money === grant && t.user === name && t.road[0] === '1,1,5';
    }, { grant: SIGNUP_GRANT, name: player.displayName }, STEP_TIMEOUT_MS), await table()) && ok;
    // The expireIn of patch #45: no ticket dropped two seconds after the 100 (the original's 0 did).
    await sleep(3_000);
    ok = rec.step('the page keeps its socket past the expireIn check (patch #45 K1)', openGames().length === 1 && rec.sockets.filter((s) => s.socket === 'game').length === 1,
      rec.sockets) && ok;
    const ticket = await waitUntil(() => rec.tickets[0], STEP_TIMEOUT_MS);
    ok = rec.step('the video: one stream-token ask (its stream and group), its page in the iframe', Boolean(ticket)
      && /"streamId":"XpjSI-yZJhd"/.test(ticket.body ?? '') && await waitFor(page, () => /\/e2e-player\/1\.html\?jwtoken=e2e1/.test(window.__txj.video().src || '') && window.__txj.video().loaded, null, STEP_TIMEOUT_MS),
    { ticket, video: await video() }) && ok;
    await shot('1-table');

    // The round to play.
    const fake = layFakeRound('2,5,6', BET_SECONDS, 3);
    const betting = await waitUntil(() => rec.game(101).find((f) => f.frame.state === 'betting' && f.frame.roundNumber > past), JOIN_TIMEOUT_MS);
    ok = rec.step('the fake Dealer round opens ours: 101 betting with its seconds, after a starting', Boolean(betting) && betting.frame.timer > 20
      && rec.game(101).filter((f) => f.atMs < betting.atMs).slice(-1)[0]?.frame.state === 'starting', { betting: betting?.frame, fake }) && ok;
    if (!ok) return 1;
    const session = betting.frame.roundNumber;
    ok = rec.step('the page shows the round: "#session", a countdown, "Xin mời đặt cược"', await waitFor(page, (s) => {
      const t = window.__txj.table();
      return t.canBet && t.session === `#${s}` && Number(t.countdown) > 15 && t.notice === 'Xin mời đặt cược';
    }, session, STEP_TIMEOUT_MS), await table()) && ok;
    const closesAt = Date.parse(psql(`SELECT to_char(closes_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.MS"Z"') FROM game.live_bet_round WHERE game_id = ${TAIXIU_JACKPOT} AND session_id = ${session}`));

    // Tài 10 000, Lẻ twice 10 000, then Xỉu 10 000: both sides of a pair, through the chip and the gates.
    await page.evaluate(() => window.__txj.chooseChip(10_000) && window.__txj.tap('big'));
    ok = rec.step('a chip on Tài: 103, the gate shows 10,000, the ledger moved it', await waitFor(page, () => window.__txj.table().mine.big === 10_000, null, STEP_TIMEOUT_MS)
      && balanceOf(player.username) === SIGNUP_GRANT - 10_000, { table: await table(), ledger: balanceOf(player.username) }) && ok;
    await page.evaluate(() => window.__txj.tap('odd'));
    await waitUntil(() => rec.game(103).find((f) => f.frame.bets?.odd === 10_000), STEP_TIMEOUT_MS);
    await page.evaluate(() => window.__txj.tap('odd'));
    await waitUntil(() => rec.game(103).find((f) => f.frame.bets?.odd === 20_000), STEP_TIMEOUT_MS);
    await page.evaluate(() => window.__txj.tap('small'));
    ok = rec.step('Lẻ twice and Xỉu beside Tài: 103 tells the totals, the gates show them, the balance label is the ledger\'s', await waitFor(page, (grant) => {
      const t = window.__txj.table();
      return t.mine.big === 10_000 && t.mine.odd === 20_000 && t.mine.small === 10_000 && t.money === grant - 40_000;
    }, SIGNUP_GRANT, STEP_TIMEOUT_MS) && balanceOf(player.username) === SIGNUP_GRANT - 40_000
      && Boolean(rec.game(103).find((f) => f.frame.bets?.big === 10_000 && f.frame.bets?.small === 10_000 && f.frame.bets?.odd === 20_000)),
    { table: await table(), bets: rec.game(103).map((f) => f.frame) }) && ok;
    if (!VIRTUAL) {
      ok = rec.step('the table\'s money and players (101) are our player\'s', Boolean(await waitUntil(() => rec.game(101).find((f) => f.frame.roundNumber === session
        && f.frame.tableBets?.big === 10_000 && f.frame.tableBets?.small === 10_000 && f.frame.tableBets?.odd === 20_000
        && f.frame.tableBetsPlayers?.big === 1 && f.frame.tableBetsPlayers?.odd === 1), STEP_TIMEOUT_MS)), rec.game(101).slice(-2).map((f) => f.frame)) && ok;
    }
    await shot('2-bets');

    // Our chat: a line comes back to the page that said it.
    await page.evaluate(() => window.__txj.say('Tài đi ae'));
    const said = await waitUntil(() => rec.chat('BACK_MESSAGE').find((f) => f.frame.body?.message === 'Tài đi ae'), STEP_TIMEOUT_MS);
    ok = rec.step('a chat line comes back from the room, the page shows it', Boolean(said) && said.frame.body.senderFullName === player.displayName
      && await waitFor(page, () => window.__txj.table().chat.some((line) => line.includes('Tài đi ae')), null, STEP_TIMEOUT_MS),
    { said: said?.frame, chat: (await table()).chat.slice(-3) }) && ok;

    // A tip of 10 000 through the gift popup: real coins, 108, the room told — naming the round's dealer (Live polish #1, 538f4704).
    dealer = betting.frame.dealerName || null;
    await page.evaluate(() => window.__txj.tip(10_000));
    const tipped = await waitUntil(() => rec.chat('BACK_USER_EVENT').find((f) => f.frame.body?.type === 'DEALER_TIPS' && f.frame.body?.message === `10000-${dealer}`
      && f.frame.body?.senderFullName === player.displayName), STEP_TIMEOUT_MS);
    ok = rec.step('a tip of 10,000: 108, the ledger moved it, the room is told DEALER_TIPS "10000-<dealer>", the balance label follows', Boolean(dealer) && Boolean(tipped)
      && rec.game(108).length === 1 && balanceOf(player.username) === SIGNUP_GRANT - 50_000
      && await waitFor(page, (want) => window.__txj.table().money === want, SIGNUP_GRANT - 50_000, STEP_TIMEOUT_MS),
    { tipped: tipped?.frame, ledger: balanceOf(player.username), table: await table() }) && ok;
    await page.evaluate(() => window.__txj.askTopTip());
    ok = rec.step('the tip ranking (114) lists the player with 10,000', Boolean(await waitUntil(() => rec.game(114).find((f) => f.frame.data?.some((row) => row.displayName === player.displayName && row.amount === 10_000)), STEP_TIMEOUT_MS)),
      rec.game(114).map((f) => f.frame)) && ok;
    await shot('3-chat-tip');

    // The game socket dropped mid-round: the page's tracker (every 5 s) opens it again; its 100 shows the player's bets.
    const openings = rec.game(100).length;
    const roomsBeforeDrop = rec.chat('BACK_ROOM_DATA').length;
    await page.evaluate(() => window.__txj.dropGameSocket());
    const back = await waitUntil(() => rec.game(100)[openings], 20_000);
    ok = rec.step('back mid-round: a new 100 with the player\'s bets, the gates show them again', back?.frame.userBets?.big === 10_000 && back?.frame.userBets?.small === 10_000
      && back?.frame.userBets?.odd === 20_000 && await waitFor(page, () => {
      const t = window.__txj.table();
      return t.mine.big === 10_000 && t.mine.odd === 20_000 && t.mine.small === 10_000;
    }, null, STEP_TIMEOUT_MS), { back: back?.frame, table: await table() }) && ok;
    ok = await chatShownOnce('the chat opened again with the page: the room\'s history again, the line and the tip shown once each (patch #45 K5)', roomsBeforeDrop) && ok;

    const stopped = await waitFor(page, () => window.__txj.table().notice === 'Ngưng cược', null, (BET_SECONDS + 10) * 1_000);
    const stoppedAt = Date.now();
    ok = rec.step('the page stops betting no later than our close (and less than two seconds before)', stopped && stoppedAt <= closesAt + 500 && closesAt - stoppedAt < 2_000,
      { stoppedAt: new Date(stoppedAt).toISOString(), closesAt: new Date(closesAt).toISOString(), aheadMs: closesAt - stoppedAt }) && ok;

    const shown = await waitUntil(() => rec.game(101).find((f) => f.frame.roundNumber === session && f.frame.state === 'starting' && f.frame.result === '2,5,6'), RESULT_TIMEOUT_MS);
    ok = rec.step('the Dealer\'s result shows: 101 starting with "2,5,6"', Boolean(shown), { fakes: rec.fakes.map(({ done, ...f }) => f) }) && ok;
    const won = await waitUntil(() => rec.game(104).find((f) => f.frame.result === '2,5,6'), RESULT_TIMEOUT_MS);
    ok = rec.step('104: Tài and Lẻ won, each gate\'s 1.95 back (19,500, 39,000), no jackpot', won?.frame.win?.big === 19_500 && won?.frame.win?.odd === 39_000
      && Object.keys(won?.frame.win ?? {}).length === 2 && won?.frame.win_options?.join(',') === 'big,odd' && won?.frame.isJackpot === false, won?.frame) && ok;
    const expected = SIGNUP_GRANT - 50_000 + 58_500;
    ok = rec.step('the page shows +58,500, the road\'s first bead is the round, its balance label is the ledger\'s', await waitFor(page, (want) => {
      const t = window.__txj.table();
      return window.__txj.digits(t.won) === 58_500 && t.money === want && t.road[0] === '2,5,6';
    }, expected, STEP_TIMEOUT_MS) && balanceOf(player.username) === expected, { table: await table(), ledger: balanceOf(player.username) }) && ok;
    await shot('4-result');

    const asked = rec.game(106).length;
    await page.evaluate(() => window.__txj.askHistory());
    const history = await waitUntil(() => rec.game(106)[asked], STEP_TIMEOUT_MS);
    const lines = (history?.frame.bets ?? []).filter((bet) => bet.roundNumber === session)
      .map((bet) => `${bet.betOption}:${bet.status}:${bet.betAmount}:${bet.winAmount}`).sort();
    ok = rec.step('the bet history (106) has the round\'s three gates', lines.join(' ') === 'big:WIN:10000:19500 odd:WIN:20000:39000 small:LOSE:10000:0', { lines, history: history?.frame }) && ok;
    await sleep(1_000);
    await shot('5-history');
    await page.evaluate(() => window.__txj.any('C5TXJP_HistoryBetViewController').hide());

    const ranking = page.waitForResponse((response) => response.url().includes('/api100/gameapi/public/ranking?gameId=327'), { timeout: STEP_TIMEOUT_MS }).catch(() => null);
    await page.evaluate(() => window.__txj.askRanking());
    const answered = await ranking;
    const board = answered ? await answered.json().catch(() => null) : null;
    // Ten rows: with the virtual top on, the racers' hundreds of millions come first.
    ok = rec.step('the win ranking (the game host\'s) lists the player with its net of the day, 18,500', board?.code === 0 && (VIRTUAL
      ? board.data.length > 0 : board.data.some((row) => row.displayName === player.displayName && row.total === 18_500)), board) && ok;
    await page.evaluate(() => window.__txj.any('C5TXJP_RankViewController').hide());

    await page.evaluate(() => window.__txj.askJackpotHistory());
    ok = rec.step('the jackpot history (117) answers, empty: no pop of ours yet', Boolean(await waitUntil(() => rec.game(117)[0], STEP_TIMEOUT_MS))
      && rec.game(117)[0].frame.history?.count === 0 && await waitFor(page, () => window.__txj.jackpotHistoryEmpty(), null, STEP_TIMEOUT_MS), rec.game(117).map((f) => f.frame)) && ok;
    await page.evaluate(() => window.__txj.any('C5TXJP_JackpotHistoryViewController').hide());
    await fake.done;

    // Patch #45 K4: the tab hidden 2 s and shown keeps its video; no new ticket, no loading screen.
    await waitFor(page, () => window.__txj.video().loaded, null, STEP_TIMEOUT_MS);
    await page.evaluate(() => window.__txj.markVideo('kept'));
    const before = await video();
    const ticketsBefore = rec.tickets.length;
    await page.evaluate(() => window.__txj.setHidden(true));
    await sleep(2_000);
    await page.evaluate(() => window.__txj.setHidden(false));
    let loadingSeen = false;
    for (let i = 0; i < 60; i++) {
      loadingSeen = loadingSeen || await page.evaluate(() => window.__txj.loading());
      await sleep(50);
    }
    const after = await video();
    ok = rec.step('the tab back within 2 minutes: the same iframe and page, no new ticket, no loading screen, the game socket open (patch #45 K4)',
      after.mark === 'kept' && after.src === before.src && rec.tickets.length === ticketsBefore && !loadingSeen && openGames().length === 1,
      { before, after, tickets: rec.tickets.length - ticketsBefore, loadingSeen, open: openGames().length }) && ok;

    // Hidden past the 2 minutes (the page's clock moved on): as the original — the video loads anew on a new ticket.
    const roomsBeforeLongHide = rec.chat('BACK_ROOM_DATA').length;
    await page.evaluate(() => window.__txj.setHidden(true));
    await page.evaluate(() => window.__txj.moveClockOn(3 * 60_000));
    await page.evaluate(() => window.__txj.setHidden(false));
    ok = rec.step('the tab back after 2 minutes: as the original, a new ticket and the video loads anew', await waitFor(page, (n) => {
      const v = window.__txj.video();
      return v.loaded && new RegExp(`/e2e-player/${n}\\.html`).test(v.src || '');
    }, ticketsBefore + 1, STEP_TIMEOUT_MS) && rec.tickets.length === ticketsBefore + 1, { video: await video(), tickets: rec.tickets.length }) && ok;
    ok = await chatShownOnce('the tab back after 2 minutes: the room\'s history again, the line and the tip shown once each (patch #45 K5)', roomsBeforeLongHide) && ok;
    await shot('6-tab');

    // A round the operator voids: the bet comes back, and the Dealer's result tells nothing won.
    const voided = layFakeRound('3,3,3', 30, 15);
    const third = await waitUntil(() => rec.game(101).find((f) => f.frame.state === 'betting' && f.frame.roundNumber > session), JOIN_TIMEOUT_MS);
    await waitFor(page, () => window.__txj.table().canBet, null, STEP_TIMEOUT_MS);
    await page.evaluate(() => window.__txj.tap('small'));
    ok = rec.step('a bet on the next round, Xỉu 10,000', Boolean(third) && await waitFor(page, () => window.__txj.table().mine.small === 10_000, null, STEP_TIMEOUT_MS)
      && balanceOf(player.username) === expected - 10_000, { third: third?.frame, table: await table() }) && ok;
    const roundId = Number(psql(`SELECT id FROM game.live_bet_round WHERE game_id = ${TAIXIU_JACKPOT} AND session_id = ${third?.frame.roundNumber}`));
    const refund = await voidRound(roundId);
    ok = rec.step('the operator voids it (live-void): the stake is back in the ledger', refund.code === 0 && balanceOf(player.username) === expected, refund) && ok;
    const nothing = await waitUntil(() => rec.game(104).find((f) => f.frame.result === '3,3,3'), RESULT_TIMEOUT_MS);
    ok = rec.step('its result: 104 with nothing won; the balance label is the ledger\'s', nothing?.frame.win && Object.keys(nothing.frame.win).length === 0
      && await waitFor(page, (want) => window.__txj.table().money === want, expected, STEP_TIMEOUT_MS), { nothing: nothing?.frame, table: await table() }) && ok;
    await voided.done;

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
    await fs.writeFile(path.join(artifacts, 'c5taixiujackpot-flow.json'), JSON.stringify({ ...rec, fakes: rec.fakes.map(({ done, ...f }) => f) }, null, 1));
    await browser.close();
  }
}

process.exit(await main());
