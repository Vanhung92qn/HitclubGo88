#!/usr/bin/env node
// Rồng Hổ Live (gid 320, the C5 page c5-rongho-livestream) on the REAL client, on this machine (docs/THIET-KE-RONG-HO-LIVE.md §9, G4): run by
// e2e/rongholive-local.mjs. A first fake Dealer round ("dragon") is laid and revealed before the page comes. Then one player boots the client,
// signs up through the lobby's RegisterPopup, opens Rồng Hổ Live from the lobby (patch #50: the lobby's own session is the page's login; its
// CONFIG is the core's, /gw/live/c5/config/c5-rongho-livestream), and plays a second fake round (live-fake-round 320 --result suited_tie):
//   * the page's sockets are /ws/c5-live (100 names the table, the player, the first round in the road — no balance) and /ws/c5-chat on
//     dragontiger_314; its balance label reads REST refresh-money;
//   * bets through the page's own chips and gates: 100 000 on Rồng, 10 000 on Hoà; each gate shows the player's money (103 totals), the
//     balance label what the ledger holds;
//   * a chat line comes back; a tip of 10 000 through the gift popup moves the coins (108, ledger) and the room is told DEALER_TIPS naming
//     the round's dealer ("10000-<dealer>", Live polish #1; the page shows "đã tip <DEALER>"); 114 ranks it;
//   * patch #50 K2: one refresh-money is answered status 500 (as an expired access token is): the page renews its ACCESS token with the lobby's
//     refresh token and asks again with the new one — the balance keeps following the ledger (the original froze it);
//   * "Ngưng cược" no later than our close, ONE locked frame for the round;
//   * the Dealer's suited tie: 101 result, then 104 {dragon: 50 000, tie: 110 000}; the page shows "+160,000", lights Hoà, its balance label is
//     the ledger's, its road counts the tie;
//   * the bet history (106) prices both gates; the win ranking (REST, the game host's) lists the player's day, +50 000;
//   * patch #50 R9: the video (a fake ticket and player: no broker runs here) is kept when the tab is hidden and shown within two minutes — the
//     same iframe, no new ticket, no new game socket; hidden longer, it is loaded again as the original — and the chat's history, sent
//     again on the new chat socket, shows our line and tip once each (patch #50, items the history does not fill are emptied);
//   * every frame of both sockets JSON, no page error, no request off the site.
// With E2E_VIRTUAL=1 the table totals hold the virtual guests' chips: the flow checks our money in the database alone.
//
// Environment:
//   BASE_URL, E2E_PG, E2E_PSQL, E2E_WORKER_DLL, E2E_WORKER_ENV, E2E_VIRTUAL   set by e2e/rongholive-local.mjs
//   E2E_ARTIFACTS_DIR   where to write the artifacts
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawn } from 'node:child_process';
import { spawnSync } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const SIGNUP_GRANT = Number(process.env.E2E_SIGNUP_GRANT ?? 10_000_000);
const RONGHO_LIVE = 320;                    // base Define.ts:416
const BOOT_TIMEOUT_MS = 90_000;
const STEP_TIMEOUT_MS = 20_000;
const JOIN_TIMEOUT_MS = 90_000;
const BET_SECONDS = 50;                     // the fake Dealer round's betting time: ours closes 3 s before it
const RESULT_TIMEOUT_MS = 90_000;
const VIRTUAL = process.env.E2E_VIRTUAL === '1';
const FAKE_PLAYER = '/fake-live-player.html';

const baseUrl = process.env.BASE_URL;
const artifacts = process.env.E2E_ARTIFACTS_DIR;
if (!baseUrl || !artifacts || !process.env.E2E_PG || !process.env.E2E_WORKER_DLL || !process.env.E2E_WORKER_ENV) {
  console.error('BASE_URL, E2E_ARTIFACTS_DIR, E2E_PG, E2E_WORKER_DLL and E2E_WORKER_ENV are required (run e2e/rongholive-local.mjs)');
  process.exit(2);
}

const started = Date.now();
const rec = {
  steps: [],
  frames: [],          // every frame of /ws/c5-live and /ws/c5-chat: { atMs, socket, direction, frame }
  sockets: [],         // every socket opened: { atMs, socket, url (no query) , room }
  refreshMoney: [],    // every refresh-money asked: { atMs, authorization, answered }
  renewals: [],        // every id?command=refreshToken: { atMs, refreshToken }
  tickets: [],         // every stream-token asked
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

// One fake Dealer round by the worker's own command: it opens, waits its betting time and the reveal, then reveals.
function layFakeRound(result, betSeconds, revealAfter) {
  const dll = process.env.E2E_WORKER_DLL;
  const child = spawn('dotnet', [dll, 'live-fake-round', String(RONGHO_LIVE), '--result', result, '--bet-seconds', String(betSeconds), '--reveal-after', String(revealAfter)],
    { cwd: path.dirname(dll), env: { ...process.env, ...JSON.parse(process.env.E2E_WORKER_ENV) }, stdio: ['ignore', 'pipe', 'pipe'] });
  const fake = { result, out: '', err: '', code: null };
  child.stdout.on('data', (data) => { fake.out += data; });
  child.stderr.on('data', (data) => { fake.err += data; });
  fake.done = new Promise((resolve) => child.on('exit', (code) => { fake.code = code; resolve(code); }));
  rec.fakes.push(fake);
  return fake;
}

// Runs in the page before any of its scripts: the client's own objects, found by their registered class names.
function pageHelpers() {
  window.__rhl = {
    cls(name) { return window.cc && cc.js.getClassByName(name); },
    component(name) {
      const cls = this.cls(name);
      const scene = window.cc && cc.director.getScene();
      return cls && scene ? scene.getComponentsInChildren(cls).find((c) => c.node && c.node.activeInHierarchy) || null : null;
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
    vc() { const c = this.cls('C5_RHLViewController'); return c ? c.instance : null; },
    table() {
      const vc = this.vc();
      if (!vc) return { open: false };
      const gate = (label) => this.digits(label ? label.string : null);
      return {
        open: Boolean(vc.node && vc.node.activeInHierarchy),
        canBet: vc.canBet,
        refreshing: vc.isRefreshingMoney,
        money: this.digits(vc.lblUserMoney.string),
        user: vc.lblUserName.string,
        dealer: vc.lblDealerName.string,
        session: vc.lblPhienId.string,
        countdown: vc.lblTimeCountDown.string,
        players: vc.lblUserCount.string,
        notice: vc.notifyViewController.lblMessage.string,
        won: vc.notifyWinMoneyViewController.lblWinMoney.string,
        road: { dragon: vc.lblThongKeRongCount.string, tiger: vc.lblThongKeHoCount.string, tie: vc.lblThongKeHoaCount.string },
        mine: { dragon: gate(vc.lblRongAmountBetted), tiger: gate(vc.lblHoAmountBetted), tie: gate(vc.lblHoaAmountBetted), suited_tie: gate(vc.lblHoaDongHoaAmountBetted) },
        all: { dragon: gate(vc.lblRongTotalAmountBet), tiger: gate(vc.lblHoTotalAmountBet), tie: gate(vc.lblHoaTotalAmountBet), suited_tie: gate(vc.lblHoaDongHoaTotalAmountBet) },
        loading: vc.c5LoadingViewController.isOpening(),
      };
    },
    chip(value) { const c = this.cls('C5RHLBetController'); const bets = c.getInstance(); bets.setCurrentBetChipAmount(value); return bets.getCurrentBetChipAmount() === value; },
    tap(gate) {
      const vc = this.vc();
      ({ dragon: () => vc.onButtonBetRongClicked(), tiger: () => vc.onButtonBetHoClicked(), tie: () => vc.onButtonBetHoaClicked(), suited_tie: () => vc.onButtonBetHoaDongHoaClicked() })[gate]();
      return true;
    },
    say(text) { const chat = this.vc().chatViewController; chat.edbChat.string = text; chat.onEditingEnded(); return true; },
    // What the chat box shows, top to bottom ON SCREEN: each shown item's text (a line "name: words", a tip "name đã tip <DEALER>").
    shownChat() {
      const chat = this.vc().chatViewController;
      return chat.chatItemViews.filter((item) => item.node.activeInHierarchy && (item.lblChatMessage.string || item.lblChatMessageNotify.string))
        .sort((a, b) => b.node.worldPosition.y - a.node.worldPosition.y)
        .map((item) => (item.lblChatMessageNotify.string ? `${item.lblChatUsernameNotify.string}${item.lblChatMessageNotify.string}`.trim() : item.lblChatMessage.string));
    },
    tip(value) { this.vc().giftPopupViewController.onButtonTipClicked(value); return true; },
    askTopTip() { this.vc().rankViewController.showTipRanking(); return true; },
    askHistory() { this.vc().historyBetViewController.show(); return true; },
    history() {
      const view = this.vc().historyBetViewController;
      const item = this.cls('C5RHLHistoryBetItemViewController');
      return view.contentScrollView.children.map((node) => node.getComponent(item)).filter(Boolean)
        .map((row) => ({ session: row.lbSessionId.string, total: row.lblTongCuoc.string, paid: row.lblThanhToan.string }));
    },
    askRanking() { const vc = this.vc(); vc.btnRanking.node.emit('click', vc.btnRanking); return true; },
    ranking() {
      return this.vc().rankViewController.itemViewControllers.filter((row) => row.node.active)
        .map((row) => ({ name: row.lblUsername.string, amount: this.digits(row.lblTienThang.string) }));
    },
    video() {
      const live = this.vc().liveStreamViewController;
      const impl = live.webView && live.webView._impl;
      const frame = impl && (impl.webview || impl._iframe);
      return { loaded: live.isWebViewLoaded, src: frame ? frame.src : live.webView.url };
    },
    hide() { cc.game.emit(cc.Game.EVENT_HIDE); return true; },
    show() { cc.game.emit(cc.Game.EVENT_SHOW); return true; },
    hiddenLongAgo(ms) { const vc = this.vc(); vc.hiddenAt -= ms; return vc.hiddenAt; },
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
    if (url.pathname === '/id' && url.searchParams.get('command') === 'refreshToken') rec.renewals.push({ atMs: rec.now(), refreshToken: url.searchParams.get('refreshToken') });
  });
  context.on('weberror', (e) => rec.pageErrors.push({ atMs: rec.now(), text: `${e.error().name}: ${e.error().message}`.slice(0, 500) }));
  await context.addInitScript(pageHelpers);

  // No video broker runs here: the core's stream-token is answered with a fake ticket on a fake player of this site (patch #38 builds the
  // iframe from data.url), so the page has a video to keep or to load again.
  await context.route('**/gw/live/c5/stream-token**', (route) => {
    rec.tickets.push({ atMs: rec.now() });
    route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ success: true, data: { token: `fake-${rec.tickets.length}`, url: `${origin}${FAKE_PLAYER}` } }) });
  });
  await context.route(`**${FAKE_PLAYER}**`, (route) => route.fulfill({ status: 200, contentType: 'text/html', body: '<!doctype html><title>fake player</title><p>fake player</p>' }));

  // Patch #50 K2: refresh-money passes through, its Authorization noted; when armed, ONE is answered status 500, as an expired access token is.
  let refuseOnce = false;
  await context.route('**/api100/gameapi/public/user/refresh-money**', async (route) => {
    const authorization = route.request().headers().authorization ?? null;
    if (refuseOnce) {
      refuseOnce = false;
      rec.refreshMoney.push({ atMs: rec.now(), authorization, answered: 500 });
      await route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ status: 500, message: 'expired' }) });
      return;
    }

    rec.refreshMoney.push({ atMs: rec.now(), authorization, answered: 'server' });
    await route.continue();
  });

  const page = await context.newPage();
  page.on('websocket', (ws) => {
    const url = new URL(ws.url());
    const socket = { '/ws/c5-live': 'game', '/ws/c5-chat': 'chat' }[url.pathname];
    if (!socket) return;
    rec.sockets.push({ atMs: rec.now(), socket, room: url.searchParams.get('room_id'), gameId: url.searchParams.get('gameId'), tableId: url.searchParams.get('tableId') });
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
  const player = { username: `rhl${stamp.slice(-7)}`, password: 'secret123', displayName: `rhlive${stamp.slice(-4)}` };
  let ok = true;
  const shot = async (name) => page.screenshot({ path: path.join(artifacts, `${name}.png`) }).catch(() => {});
  const table = () => page.evaluate(() => window.__rhl.table());

  try {
    const first = layFakeRound('dragon', 3, 1);
    ok = rec.step('a first fake Dealer round is laid and revealed', await first.done === 0, first) && ok;
    if (!ok) return 1;
    const past = Number(psql(`SELECT session_id FROM game.live_round WHERE game_id = ${RONGHO_LIVE} ORDER BY session_id DESC LIMIT 1`));

    await page.goto(baseUrl, { waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
    ok = rec.step('the lobby is ready, logged out', await waitFor(page, () => {
      const s = window.__rhl && window.__rhl.lobbyState();
      const popups = window.__rhl && window.__rhl.cls('PopupController');
      return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
    }, null, BOOT_TIMEOUT_MS)) && ok;
    if (!ok) return 1;

    await page.evaluate(() => { const lobby = window.__rhl.lobby(); lobby.btn_register.node.emit('click', lobby.btn_register); });
    ok = rec.step('the register popup opens', await waitFor(page, () => Boolean(window.__rhl.component('RegisterPopup')), null, STEP_TIMEOUT_MS)) && ok;
    if (!ok) return 1;
    await page.evaluate((p) => {
      const r = window.__rhl.component('RegisterPopup');
      r.edtBox_username.string = p.username;
      r.edtBox_password.string = p.password;
      r.edtBox_retype_password.string = p.password;
      r.edtBox_displayname.string = p.displayName;
      r.registerAcc();
    }, player);
    ok = rec.step('signed up: the lobby shows the name and the grant', await waitFor(page, ({ name, grant }) => {
      const s = window.__rhl.lobbyState();
      return s.loggedIn && s.name === name && s.gold === grant;
    }, { name: player.displayName, grant: SIGNUP_GRANT }, STEP_TIMEOUT_MS), await page.evaluate(() => ({ ...window.__rhl.lobbyState(), toast: window.__rhl.toast() }))) && ok;
    if (!ok) return 1;

    await page.evaluate((gid) => window.__rhl.playGame(gid), RONGHO_LIVE);
    const opening = await waitUntil(() => rec.game(100)[0], JOIN_TIMEOUT_MS);
    ok = rec.step('Rồng Hổ Live opens from the lobby on the lobby\'s session (its CONFIG the core\'s): /ws/c5-live tells 100', Boolean(opening),
      { frames: rec.frames.slice(0, 4).map((f) => f.frame), toast: await page.evaluate(() => window.__rhl.toast()) }) && ok;
    if (!ok) return 1;
    const initial = opening.frame;
    ok = rec.step('100 names the table and the player, the first round in the road — and no balance', initial.tableId === '314' && initial.user === player.displayName
      && !('balance' in initial) && initial.history?.[0]?.roundNumber === past && initial.history?.[0]?.result === 'dragon', { ...initial, history: initial.history?.slice(0, 2) }) && ok;
    ok = rec.step('the sockets: the game on dt_314 / 314, the chat on the room dragontiger_314', Boolean(await waitUntil(() => rec.sockets.find((s) => s.socket === 'chat'), STEP_TIMEOUT_MS))
      && rec.sockets.find((s) => s.socket === 'game')?.gameId === 'dt_314' && rec.sockets.find((s) => s.socket === 'game')?.tableId === '314'
      && rec.sockets.find((s) => s.socket === 'chat')?.room === 'dragontiger_314', rec.sockets) && ok;
    ok = rec.step('the table is on screen: the player\'s name, its balance (REST), the road\'s one Rồng', await waitFor(page, ({ grant, name }) => {
      const t = window.__rhl.table();
      return t.open && t.money === grant && t.user === name && t.road.dragon === '1';
    }, { grant: SIGNUP_GRANT, name: player.displayName }, STEP_TIMEOUT_MS), await table()) && ok;
    await shot('1-table');

    // The round to play.
    const fake = layFakeRound('suited_tie', BET_SECONDS, 3);
    const betting = await waitUntil(() => rec.game(101).find((f) => f.frame.state === 'betting' && f.frame.roundNumber > past), JOIN_TIMEOUT_MS);
    ok = rec.step('the fake Dealer round opens ours: 101 betting with its seconds', Boolean(betting) && betting.frame.timer > 20, { betting: betting?.frame, fake }) && ok;
    if (!ok) return 1;
    const session = betting.frame.roundNumber;
    ok = rec.step('a starting came before the round\'s first betting (the page clears last round\'s bets only then)',
      rec.game(101).filter((f) => f.atMs < betting.atMs).at(-1)?.frame.state === 'starting', rec.game(101).filter((f) => f.atMs <= betting.atMs).slice(-3).map((f) => f.frame)) && ok;
    ok = rec.step('the page shows the round: "#session", a countdown, "Xin mời đặt cược"', await waitFor(page, (s) => {
      const t = window.__rhl.table();
      return t.canBet && t.session === `#${s}` && Number(t.countdown) > 15 && t.notice === 'Xin mời đặt cược';
    }, session, STEP_TIMEOUT_MS), await table()) && ok;
    const closesAt = Date.parse(psql(`SELECT to_char(closes_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.MS"Z"') FROM game.live_bet_round WHERE game_id = ${RONGHO_LIVE} AND session_id = ${session}`));

    // 100 000 on Rồng, 10 000 on Hoà, through the page's chips and gates.
    await page.evaluate(() => window.__rhl.chip(100_000) && window.__rhl.tap('dragon'));
    ok = rec.step('a 100K chip on Rồng: 103, the gate shows 100,000, the balance label the ledger', await waitFor(page, (grant) => {
      const t = window.__rhl.table();
      return t.mine.dragon === 100_000 && t.money === grant - 100_000;
    }, SIGNUP_GRANT, STEP_TIMEOUT_MS) && balanceOf(player.username) === SIGNUP_GRANT - 100_000, { table: await table(), ledger: balanceOf(player.username) }) && ok;
    await page.evaluate(() => window.__rhl.chip(10_000) && window.__rhl.tap('tie'));
    ok = rec.step('a 10K chip on Hoà: 103 tells both totals, the balance label the ledger', await waitFor(page, (grant) => {
      const t = window.__rhl.table();
      return t.mine.tie === 10_000 && t.mine.dragon === 100_000 && t.money === grant - 110_000;
    }, SIGNUP_GRANT, STEP_TIMEOUT_MS) && balanceOf(player.username) === SIGNUP_GRANT - 110_000
      && Boolean(rec.game(103).find((f) => f.frame.bets?.dragon === 100_000 && f.frame.bets?.tie === 10_000)), { table: await table(), bets: rec.game(103).map((f) => f.frame) }) && ok;
    if (!VIRTUAL) {
      ok = rec.step('the table\'s money (101) is our player\'s, one player', Boolean(await waitUntil(() => rec.game(101).find((f) => f.frame.roundNumber === session
        && f.frame.tableBets?.dragon === 100_000 && f.frame.tableBets?.tie === 10_000 && f.frame.players === 1), STEP_TIMEOUT_MS)), rec.game(101).slice(-2).map((f) => f.frame)) && ok;
    } else {
      // The virtual table (THIET-KE §4.3): the guests' chips are in the table's money and its players, over ours — and never a bet of theirs.
      const crowded = await waitUntil(() => rec.game(101).find((f) => f.frame.roundNumber === session && f.frame.players > 1
        && f.frame.tableBets?.dragon >= 100_000 && f.frame.tableBets?.tie >= 10_000
        && Object.values(f.frame.tableBets ?? {}).reduce((sum, amount) => sum + amount, 0) > 110_000), STEP_TIMEOUT_MS);
      ok = rec.step("the virtual table: the guests' chips in the table's money (101) and its players, the page shows them over ours, no bet of theirs",
        Boolean(crowded) && await waitFor(page, () => {
          const t = window.__rhl.table();
          return Number(t.players) > 1 && t.all.dragon + t.all.tiger + t.all.tie + t.all.suited_tie > 110_000;
        }, null, STEP_TIMEOUT_MS)
        && psql(`SELECT count(DISTINCT b.player_id) FROM game.live_bet AS b JOIN game.live_bet_round AS r ON r.id = b.round_id WHERE r.game_id = ${RONGHO_LIVE}`) === '1',
      { crowded: crowded?.frame, last: rec.game(101).slice(-1).map((f) => f.frame), table: await table() }) && ok;
    }
    await shot('2-bets');

    // Our chat: a line comes back to the page that said it.
    await page.evaluate(() => window.__rhl.say('Rồng đi ae'));
    const said = await waitUntil(() => rec.chat('BACK_MESSAGE').find((f) => f.frame.body?.message === 'Rồng đi ae' && f.frame.body?.senderFullName === player.displayName), STEP_TIMEOUT_MS);
    ok = rec.step('a chat line comes back from the room, the page shows it', Boolean(said) && said.frame.body.senderFullName === player.displayName
      && await waitFor(page, (name) => window.__rhl.shownChat().some((line) => line.includes(name) && line.endsWith('Rồng đi ae')), player.displayName, STEP_TIMEOUT_MS),
    { said: said?.frame, shown: await page.evaluate(() => window.__rhl.shownChat()) }) && ok;

    // A tip of 10 000 through the gift popup: real coins (108), the room told. Live polish #1 (538f4704): the tip names the round's dealer,
    // "<amount>-<dealer>" (the fake feed's "Fake"); the page's chat item shows "đã tip <DEALER>", upper case (C5_RHLChatItemViewController.ts:137).
    const dealer = betting.frame.dealerName;
    const tipWord = `đã tip ${String(dealer).toUpperCase()}`;
    await page.evaluate(() => window.__rhl.tip(10_000));
    const tipped = await waitUntil(() => rec.chat('BACK_USER_EVENT').find((f) => f.frame.body?.type === 'DEALER_TIPS' && f.frame.body?.message === `10000-${dealer}` && f.frame.body?.senderFullName === player.displayName), STEP_TIMEOUT_MS);
    ok = rec.step('a tip of 10,000: 108, the ledger moved it, the room is told DEALER_TIPS naming the dealer, the balance label follows', Boolean(dealer) && Boolean(tipped) && rec.game(108).length === 1
      && tipped.frame.body.senderFullName === player.displayName && balanceOf(player.username) === SIGNUP_GRANT - 120_000
      && await waitFor(page, (want) => window.__rhl.table().money === want, SIGNUP_GRANT - 120_000, STEP_TIMEOUT_MS),
    { dealer, tipped: tipped?.frame, ledger: balanceOf(player.username), table: await table() }) && ok;
    ok = rec.step('the chat box shows the line and the tip (naming the dealer), each once', await waitFor(page, ({ name, word }) => {
      const shown = window.__rhl.shownChat();
      return shown.filter((line) => line.includes(name) && line.endsWith('Rồng đi ae')).length === 1 && shown.filter((line) => line.includes(name) && line.includes(word)).length === 1;
    }, { name: player.displayName, word: tipWord }, STEP_TIMEOUT_MS), await page.evaluate(() => window.__rhl.shownChat())) && ok;
    await page.evaluate(() => window.__rhl.askTopTip());
    ok = rec.step('the tip ranking (114) lists the player with 10,000', Boolean(await waitUntil(() => rec.game(114).find((f) => f.frame.data?.some((row) => row.displayName === player.displayName && row.amount === 10_000)), STEP_TIMEOUT_MS)),
      rec.game(114).map((f) => f.frame)) && ok;
    await shot('3-chat-tip');

    // Patch #50 K2: one refresh-money answered as an expired token is. The page renews its access token with the lobby's refresh token and asks
    // again with the NEW one; the balance keeps following (the original wrote the new token over the refresh token and froze the balance).
    const before = rec.refreshMoney.filter((r) => r.answered === 'server').at(-1)?.authorization;
    const lobbyRefresh = await page.evaluate(() => localStorage.getItem('refresh_token'));
    refuseOnce = true;
    const refused = await waitUntil(() => rec.refreshMoney.find((r) => r.answered === 500), STEP_TIMEOUT_MS);
    const renewed = await waitUntil(() => rec.renewals.find((r) => r.atMs > (refused?.atMs ?? 0)), STEP_TIMEOUT_MS);
    const after = await waitUntil(() => rec.refreshMoney.find((r) => r.answered === 'server' && r.atMs > (renewed?.atMs ?? Infinity)), STEP_TIMEOUT_MS);
    ok = rec.step('K2: a refused refresh-money renews the ACCESS token with the lobby\'s refresh token, asks again with the new one, the balance not stuck',
      Boolean(refused && renewed && after) && renewed.refreshToken === lobbyRefresh && after.authorization !== before && Boolean(after.authorization)
      && await waitFor(page, () => window.__rhl.table().refreshing === false, null, STEP_TIMEOUT_MS),
    { refused, renewed, after: after && { ...after, authorization: after.authorization?.slice(0, 8) }, changed: after?.authorization !== before }) && ok;

    const stopped = await waitFor(page, () => window.__rhl.table().notice === 'Ngưng cược', null, (BET_SECONDS + 10) * 1_000);
    const stoppedAt = Date.now();
    ok = rec.step('the page stops betting no later than our close (and less than two seconds before)', stopped && stoppedAt <= closesAt + 500 && closesAt - stoppedAt < 2_000,
      { stoppedAt: new Date(stoppedAt).toISOString(), closesAt: new Date(closesAt).toISOString(), aheadMs: closesAt - stoppedAt }) && ok;

    const result = await waitUntil(() => rec.game(101).find((f) => f.frame.roundNumber === session && f.frame.state === 'result'), RESULT_TIMEOUT_MS);
    ok = rec.step('the Dealer\'s suited tie: ONE locked then waiting, then the result 101', result?.frame.result === 'suited_tie'
      && rec.game(101).filter((f) => f.frame.roundNumber === session && f.frame.state === 'locked').length === 1,
    { result: result?.frame, states: [...new Set(rec.game(101).filter((f) => f.frame.roundNumber === session).map((f) => f.frame.state))], fakes: rec.fakes.map(({ done, ...f }) => f) }) && ok;
    const won = await waitUntil(() => rec.game(104).find((f) => f.frame.result === 'suited_tie'), RESULT_TIMEOUT_MS);
    ok = rec.step('104 tells the page each gate it won: Rồng half back 50,000, Hoà 11 times 110,000', won?.frame.win?.dragon === 50_000 && won?.frame.win?.tie === 110_000
      && Object.keys(won?.frame.win ?? {}).length === 2, won?.frame) && ok;
    const expected = SIGNUP_GRANT - 120_000 + 160_000;
    ok = rec.step('the page shows +160,000, its road counts the tie, its balance label is the ledger\'s', await waitFor(page, (want) => {
      const t = window.__rhl.table();
      return window.__rhl.digits(t.won) === 160_000 && t.money === want && t.road.tie === '1';
    }, expected, STEP_TIMEOUT_MS) && balanceOf(player.username) === expected, { table: await table(), ledger: balanceOf(player.username) }) && ok;
    await shot('4-result');

    const asked = rec.game(106).length;
    await page.evaluate(() => window.__rhl.askHistory());
    const history = await waitUntil(() => rec.game(106)[asked], STEP_TIMEOUT_MS);
    const lines = (history?.frame.bets ?? []).filter((bet) => bet.roundNumber === session)
      .map((bet) => `${bet.betOption}:${bet.status}:${bet.betAmount}:${bet.winAmount}`).sort();
    ok = rec.step('the bet history (106) prices both gates, the stake included', lines.join(' ') === 'dragon:WIN:100000:50000 tie:WIN:10000:110000', { lines, history: history?.frame }) && ok;
    ok = rec.step('the history popup shows the round: "#session", 110K bet, +50,000', await waitFor(page, (s) => window.__rhl.history()
      .some((row) => row.session === `#${s}` && row.total === '110K' && row.paid === '+50,000'), session, STEP_TIMEOUT_MS), await page.evaluate(() => window.__rhl.history())) && ok;
    await shot('5-history');

    await page.evaluate(() => window.__rhl.askRanking());
    ok = rec.step('the win ranking lists the player with its net of the day, 50,000', await waitFor(page, (name) => window.__rhl.ranking()
      .some((row) => row.name === name && row.amount === 50_000), player.displayName, STEP_TIMEOUT_MS), await page.evaluate(() => window.__rhl.ranking())) && ok;
    await fake.done;

    // Patch #50 R9: the tab hidden then shown within two minutes keeps the video; hidden longer, it is loaded again as the original.
    ok = rec.step('the video (a fake ticket and player) is on', await waitFor(page, () => window.__rhl.video().loaded, null, STEP_TIMEOUT_MS), await page.evaluate(() => window.__rhl.video())) && ok;
    const video = await page.evaluate(() => window.__rhl.video());
    const ticketsBefore = rec.tickets.length;
    const gamesBefore = rec.sockets.filter((s) => s.socket === 'game').length;
    await page.evaluate(() => window.__rhl.hide());
    await sleep(2_000);
    await page.evaluate(() => window.__rhl.show());
    await sleep(3_000);
    const kept = await page.evaluate(() => window.__rhl.video());
    ok = rec.step('R9: hidden 2 s and shown — the same iframe and source, no new ticket, no new game socket, no loading screen', kept.loaded && kept.src === video.src
      && rec.tickets.length === ticketsBefore && rec.sockets.filter((s) => s.socket === 'game').length === gamesBefore && !(await table()).loading,
    { video, kept, tickets: rec.tickets.length - ticketsBefore, sockets: rec.sockets.length }) && ok;
    await page.evaluate(() => window.__rhl.hide());
    await page.evaluate(() => window.__rhl.hiddenLongAgo(3 * 60_000));
    await page.evaluate(() => window.__rhl.show());
    ok = rec.step('R9: hidden over two minutes — as the original: a new ticket, the sockets again, the video loaded again', Boolean(await waitUntil(() => rec.tickets.length > ticketsBefore
      && rec.sockets.filter((s) => s.socket === 'game').length > gamesBefore, STEP_TIMEOUT_MS)) && await waitFor(page, () => window.__rhl.video().loaded, null, STEP_TIMEOUT_MS),
    { tickets: rec.tickets.length - ticketsBefore, games: rec.sockets.filter((s) => s.socket === 'game').length - gamesBefore }) && ok;
    // The chat socket opened again: the room's history (BACK_ROOM_DATA) comes again and is written over the box. The items it does not fill
    // must not keep the lines they showed, the history holds them too (patch #50, the same bug as #48 of Baccarat Live). A room with the
    // guests on can push ours out of the last 20: then at most once.
    const historyAgain = await waitUntil(() => rec.chat('BACK_ROOM_DATA').length >= 2, STEP_TIMEOUT_MS);
    await sleep(1_500);
    const shownAgain = await page.evaluate(() => window.__rhl.shownChat());
    const ourLine = shownAgain.filter((line) => line.includes(player.displayName) && line.endsWith('Rồng đi ae')).length;
    const ourTip = shownAgain.filter((line) => line.includes(player.displayName) && line.includes(tipWord)).length;
    ok = rec.step('the chat history again after the sockets came back: the line and the tip each shown once, not twice', Boolean(historyAgain)
      && (VIRTUAL ? ourLine <= 1 && ourTip <= 1 : ourLine === 1 && ourTip === 1),
    { rooms: rec.chat('BACK_ROOM_DATA').map((f) => f.frame.body?.messages?.length), ourLine, ourTip, shown: shownAgain }) && ok;

    const notJson = rec.frames.filter((f) => f.frame?.notJson);
    if (VIRTUAL) {
      // The guests talk and tip like people (THIET-KE §4.5): lines and DEALER_TIPS from names not ours reach the page, never the word
      // "dealer"; not one chat, tip or bet row of theirs (ours: one line, one tip).
      const others = (type) => rec.chat(type).filter((f) => f.frame.body?.senderFullName && f.frame.body.senderFullName !== player.displayName);
      const talked = await waitUntil(() => others('BACK_MESSAGE').length > 0 && others('BACK_USER_EVENT').some((f) => f.frame.body.type === 'DEALER_TIPS'), 120_000);
      const words = others('BACK_MESSAGE').map((f) => f.frame.body.message);
      ok = rec.step("the guests' lines and tips reach the page (never the word 'dealer'), not one row of theirs",
        Boolean(talked) && words.every((line) => !/dealer/i.test(line))
        && await waitFor(page, (name) => window.__rhl.shownChat().some((line) => !line.includes(name)), player.displayName, STEP_TIMEOUT_MS)
        && psql(`SELECT count(*) FILTER (WHERE kind = 1) || ':' || count(*) FILTER (WHERE kind = 2) || ':' || count(DISTINCT player_id) FROM game.live_chat WHERE game_id = ${RONGHO_LIVE}`) === '1:1:1'
        && psql(`SELECT count(*) FROM game.live_tip WHERE game_id = ${RONGHO_LIVE}`) === '1',
      { words: words.slice(0, 12), tips: others('BACK_USER_EVENT').slice(0, 6).map((f) => f.frame.body), shown: await page.evaluate(() => window.__rhl.shownChat()) }) && ok;
      await shot('6-guests');
    }
    ok = rec.step('every frame of both sockets is JSON', notJson.length === 0 && rec.frames.length > 20, { frames: rec.frames.length, notJson: notJson.length }) && ok;
    ok = rec.step('no page error', rec.pageErrors.length === 0, rec.pageErrors.slice(0, 10)) && ok;
    ok = rec.step('no request off the site', rec.foreign.length === 0, rec.foreign.slice(0, 10)) && ok;
    return ok ? 0 : 1;
  } catch (error) {
    rec.step('the flow ran to its end', false, { error: `${error.name}: ${error.message}`.slice(0, 500) });
    return 1;
  } finally {
    await fs.writeFile(path.join(artifacts, 'rongholive-flow.json'), JSON.stringify({ ...rec, fakes: rec.fakes.map(({ done, ...f }) => f) }, null, 1));
    await browser.close();
  }
}

process.exit(await main());
