#!/usr/bin/env node
// Bầu Cua Live (gid 323, the C5 page c5-baucua-livestream) on the REAL client, on this machine (docs/THIET-KE-BAU-CUA-LIVE.md §9, G4): run by
// e2e/baucualive-local.mjs. A first fake Dealer round is laid and revealed before the page comes (its history must not be empty:
// C5BCLRoundHistoryPanel.ts:243). Then one player boots the client, signs up through the lobby's RegisterPopup, opens Bầu Cua Live from the
// lobby (LobbyViewController.playGame, patch #35: the lobby's own session is the page's login), and plays a second fake round
// (live-fake-round 323 --result chicken-chicken-crab):
//   * the page's sockets are /ws/c5-live (its 100 opening names the table and the chat room, its history the first round) and /ws/c5-chat;
//   * bets through the page's own chips and gates: 10 000 on Gà, 20 000 on Cua (two 10 000 chips); each gate shows the player's money,
//     the balance label what the ledger holds;
//   * a line in the chat comes back to the page; a tip of 10 000 through its gift popup moves the coins (ledger) and the room is told
//     DEALER_TIPS naming the round's dealer ("10000-<dealer>", Live polish #1: the box shows "<name> đã tip <dealer>"); the tip ranking
//     (114) lists the player;
//   * "Ngưng cược" comes no later than our close (game.live_bet_round.closes_at, read from the database);
//   * the Dealer's two chickens and a crab: 104 tells the page {chicken: 30 000, crab: 40 000}, the page shows "+70,000" and its balance
//     label is the ledger's;
//   * the bet history (106) has the round's two gates; the win ranking (REST, the game host's) lists the player's day, +40 000;
//   * no page error but the video's (no ticket yet: the core's C3a.2), every frame of both sockets JSON, no request off the site.
// With E2E_VIRTUAL=1 the page's table totals hold the virtual guests' chips: the flow then checks our money in the database alone.
// The database is read as its owner over E2E_PG with psql (E2E_PSQL).
//
// Environment:
//   BASE_URL, E2E_PG, E2E_PSQL, E2E_WORKER_DLL, E2E_WORKER_ENV, E2E_VIRTUAL   set by e2e/baucualive-local.mjs
//   E2E_ARTIFACTS_DIR   where to write the artifacts
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawn } from 'node:child_process';
import { spawnSync } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const SIGNUP_GRANT = Number(process.env.E2E_SIGNUP_GRANT ?? 10_000_000);
const BAUCUA_LIVE = 323;                    // Define.ts:415
const BOOT_TIMEOUT_MS = 90_000;
const STEP_TIMEOUT_MS = 20_000;
const JOIN_TIMEOUT_MS = 90_000;
const BET_SECONDS = 45;                     // the fake Dealer round's betting time: ours closes 3 s before it
const RESULT_TIMEOUT_MS = 90_000;
const VIRTUAL = process.env.E2E_VIRTUAL === '1';

const baseUrl = process.env.BASE_URL;
const artifacts = process.env.E2E_ARTIFACTS_DIR;
if (!baseUrl || !artifacts || !process.env.E2E_PG || !process.env.E2E_WORKER_DLL || !process.env.E2E_WORKER_ENV) {
  console.error('BASE_URL, E2E_ARTIFACTS_DIR, E2E_PG, E2E_WORKER_DLL and E2E_WORKER_ENV are required (run e2e/baucualive-local.mjs)');
  process.exit(2);
}

const started = Date.now();
const rec = {
  steps: [],
  frames: [],          // every frame of /ws/c5-live and /ws/c5-chat: { atMs, socket, direction, frame }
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
  const child = spawn('dotnet', [dll, 'live-fake-round', String(BAUCUA_LIVE), '--result', result, '--bet-seconds', String(betSeconds), '--reveal-after', String(revealAfter)],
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
  window.__bcl = {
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
    text(item) { return item ? (item._label ? item._label.string : item.string) : null; },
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
    data() { const c = this.cls('C5BCLDataManager'); return c && c.getInstance ? c.getInstance() : null; },
    tables() { const m = this.component('C5BCLTableManager'); return m ? m._tableBets : []; },
    table() {
      const data = this.data();
      const state = this.component('C5BCLGameStateInfo');
      const user = this.component('C5BCLUserInfo');
      const win = this.any('C5BCLMoneyWinNoti');
      const chat = this.any('C5BCLChatController');
      return {
        open: Boolean(this.component('C5BCLTableManager')),
        state: data ? data.getGameState() : null,
        balance: data && data.getUserInfo() ? data.getUserInfo().balance : null,
        user: data && data.getUserInfo() ? data.getUserInfo().userName : null,
        session: state ? this.text(state._labelSession) : null,
        countdown: state ? this.text(state._labelCountDown) : null,
        notice: state ? this.text(state._labelNotiPhrase) : null,
        players: state ? this.text(state._labelUserInRoom) : null,
        money: user ? this.digits(this.text(user._labelMoney)) : null,
        won: win ? this.text(win._labelMoneyWin) : null,
        chat: chat ? chat.chatArray.map((line) => ({ name: line.displayName, message: line.message })) : [],
        topTip: data ? data._topTipData.map((row) => ({ name: row.playerName, amount: row.moneyWin })) : [],
        gates: this.tables().map((t) => ({
          name: t.resultType,
          mine: this.digits(this.text(t.tableBet._labelBetValue)),
          all: this.digits(this.text(t.tableBet._labelAllBetValue)),
          glowing: Boolean(t.tableBet.isShowingHighlight && t.tableBet.isShowingHighlight()),
        })),
      };
    },
    chooseChip(value) {
      const chips = this.component('C5BCLChipController');
      const button = chips ? chips._chipButtons.find((b) => b.getChipData()._chipValue === value) : null;
      if (!button) return false;
      chips.onChipClicked(button);
      return chips.getCurrentSelectedChipData()._chipValue === value;
    },
    tap(name) {
      const gate = this.tables().find((t) => t.resultType === name);
      if (!gate) return false;
      gate.tableBet.onButtonMeClicked();
      return true;
    },
    say(text) {
      const chat = this.any('C5BCLChatController');
      chat._chatEditBox.string = text;
      chat.onChatBtnClick();
      return true;
    },
    // What the chat box shows, top to bottom ON SCREEN (its layout puts its first item at the bottom): each shown item's text (a line
    // "name: words", a tip "name đã tip <dealer>").
    shownChat() {
      const view = this.any('C5BCLChatView');
      if (!view) return [];
      return view._chatItems.filter((item) => item.node.active)
        .sort((a, b) => b.node.worldPosition.y - a.node.worldPosition.y)
        .map((item) => (item._nodeNotify && item._nodeNotify.active
          ? `${item._labelMessageNotify[1].string}${item._labelMessageNotify[2].string}`
          : item._labelMessage.string));
    },
    tip(value) { this.any('C5BCLGiftPopup').onButtonTipClicked(value); return true; },
    askTopTip() { this.any('C5BCLRankPopup').requestTipRanking(); return true; },
    askHistory() { this.any('C5BCLHistoryBetPopup').requestBetHistory(); return true; },
    // The win ranking as its popup holds it (r002/C5BCLRankPopup.ts:141-154: REST ranking, the game host's since live-core-7).
    askRanking() { const p = this.any('C5BCLRankPopup'); p._data = []; p.requestRanking(); return true; },
    ranking() { const p = this.any('C5BCLRankPopup'); return p ? p._data.map((row) => ({ name: row.playerName, total: row.moneyWin })) : []; },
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
  const player = { username: `bcl${stamp.slice(-7)}`, password: 'secret123', displayName: `bclive${stamp.slice(-4)}` };
  let ok = true;
  const shot = async (name) => page.screenshot({ path: path.join(artifacts, `${name}.png`) }).catch(() => {});
  const table = () => page.evaluate(() => window.__bcl.table());

  try {
    // A first Dealer round, revealed before the page comes: the page's history is never empty.
    const first = layFakeRound('gourd-gourd-chicken', 3, 1);
    ok = rec.step('a first fake Dealer round is laid and revealed', await first.done === 0, first) && ok;
    if (!ok) return 1;
    const past = Number(psql(`SELECT session_id FROM game.live_round WHERE game_id = ${BAUCUA_LIVE} ORDER BY session_id DESC LIMIT 1`));

    await page.goto(baseUrl, { waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
    ok = rec.step('the lobby is ready, logged out', await waitFor(page, () => {
      const s = window.__bcl && window.__bcl.lobbyState();
      const popups = window.__bcl && window.__bcl.cls('PopupController');
      return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
    }, null, BOOT_TIMEOUT_MS)) && ok;
    if (!ok) return 1;

    await page.evaluate(() => { const lobby = window.__bcl.lobby(); lobby.btn_register.node.emit('click', lobby.btn_register); });
    ok = rec.step('the register popup opens', await waitFor(page, () => Boolean(window.__bcl.component('RegisterPopup')), null, STEP_TIMEOUT_MS)) && ok;
    if (!ok) return 1;
    await page.evaluate((p) => {
      const r = window.__bcl.component('RegisterPopup');
      r.edtBox_username.string = p.username;
      r.edtBox_password.string = p.password;
      r.edtBox_retype_password.string = p.password;
      r.edtBox_displayname.string = p.displayName;
      r.registerAcc();
    }, player);
    ok = rec.step('signed up: the lobby shows the name and the grant', await waitFor(page, ({ name, grant }) => {
      const s = window.__bcl.lobbyState();
      return s.loggedIn && s.name === name && s.gold === grant;
    }, { name: player.displayName, grant: SIGNUP_GRANT }, STEP_TIMEOUT_MS), await page.evaluate(() => ({ ...window.__bcl.lobbyState(), toast: window.__bcl.toast() }))) && ok;
    if (!ok) return 1;

    await page.evaluate((gid) => window.__bcl.playGame(gid), BAUCUA_LIVE);
    const opening = await waitUntil(() => rec.game(100)[0], JOIN_TIMEOUT_MS);
    ok = rec.step('Bầu Cua Live opens from the lobby on the lobby\'s session: /ws/c5-live tells 100', Boolean(opening),
      { frames: rec.frames.slice(0, 4).map((f) => f.frame), toast: await page.evaluate(() => window.__bcl.toast()) }) && ok;
    if (!ok) return 1;
    const initial = opening.frame;
    ok = rec.step('100 names the table, the chat room, the player and its balance, and the first round in the history',
      initial.tableId === '77784' && initial.chatRoomId === 'bau_cua_77784' && initial.user === player.displayName && initial.balance === SIGNUP_GRANT
      && initial.history?.[0]?.roundNumber === past && initial.history?.[0]?.result === 'gourd-gourd-chicken',
      { ...initial, history: initial.history?.slice(0, 2) }) && ok;
    ok = rec.step('the chat socket opens on the room 100 named', Boolean(await waitUntil(() => rec.frames.find((f) => f.socket === 'chat'), STEP_TIMEOUT_MS))) && ok;
    ok = rec.step('the game is on screen with its six gates and the player\'s balance', await waitFor(page, (grant) => {
      const t = window.__bcl.table();
      return t.open && t.gates.length === 6 && t.money === grant;
    }, SIGNUP_GRANT, STEP_TIMEOUT_MS), await table()) && ok;
    await shot('1-table');

    // The round to play.
    const fake = layFakeRound('chicken-chicken-crab', BET_SECONDS, 3);
    const betting = await waitUntil(() => rec.game(101).find((f) => f.frame.state === 'betting' && f.frame.roundNumber > past), JOIN_TIMEOUT_MS);
    ok = rec.step('the fake Dealer round opens ours: 101 betting with its seconds', Boolean(betting) && betting.frame.timer > 20, { betting: betting?.frame, fake }) && ok;
    if (!ok) return 1;
    const session = betting.frame.roundNumber;
    ok = rec.step('the page shows the round: "#session", a countdown, "Xin mời đặt cược"', await waitFor(page, (s) => {
      const t = window.__bcl.table();
      return t.state === 'betting' && t.session === `#${s}` && Number(t.countdown) > 15 && t.notice === 'Xin mời đặt cược';
    }, session, STEP_TIMEOUT_MS), await table()) && ok;
    const closesAt = Date.parse(psql(`SELECT to_char(closes_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.MS"Z"') FROM game.live_bet_round WHERE game_id = ${BAUCUA_LIVE} AND session_id = ${session}`));

    // 10 000 on Gà, then two 10 000 chips on Cua, through the chip panel and the gates.
    await page.evaluate(() => window.__bcl.chooseChip(10_000) && window.__bcl.tap('chicken'));
    ok = rec.step('a chip on Gà: 103, the gate shows 10,000, the balance label the ledger', await waitFor(page, (grant) => {
      const t = window.__bcl.table();
      return t.gates.find((g) => g.name === 'chicken')?.mine === 10_000 && t.money === grant - 10_000;
    }, SIGNUP_GRANT, STEP_TIMEOUT_MS) && balanceOf(player.username) === SIGNUP_GRANT - 10_000, { table: await table(), ledger: balanceOf(player.username) }) && ok;
    await page.evaluate(() => window.__bcl.tap('crab'));
    await waitUntil(() => rec.game(103).find((f) => f.frame.bets?.crab === 10_000), STEP_TIMEOUT_MS);
    await page.evaluate(() => window.__bcl.tap('crab'));
    ok = rec.step('two chips on Cua: 103 tells its total, 20,000, the balance label the ledger', await waitFor(page, (grant) => {
      const t = window.__bcl.table();
      return t.gates.find((g) => g.name === 'crab')?.mine === 20_000 && t.money === grant - 30_000;
    }, SIGNUP_GRANT, STEP_TIMEOUT_MS) && balanceOf(player.username) === SIGNUP_GRANT - 30_000
      && Boolean(rec.game(103).find((f) => f.frame.bets?.crab === 20_000 && f.frame.bets?.chicken === 10_000)), { table: await table(), bets: rec.game(103).map((f) => f.frame) }) && ok;
    if (!VIRTUAL) {
      ok = rec.step('the table\'s money (101) is our player\'s, one player', Boolean(await waitUntil(() => rec.game(101).find((f) => f.frame.roundNumber === session
        && f.frame.tableBets?.chicken === 10_000 && f.frame.tableBets?.crab === 20_000 && f.frame.players === 1), STEP_TIMEOUT_MS)), rec.game(101).slice(-2).map((f) => f.frame)) && ok;
    }
    await shot('2-bets');

    // Our chat: a line comes back to the page that said it.
    await page.evaluate(() => window.__bcl.say('Cua đi ae'));
    const said = await waitUntil(() => rec.chat('BACK_MESSAGE').find((f) => f.frame.body?.message === 'Cua đi ae'), STEP_TIMEOUT_MS);
    ok = rec.step('a chat line comes back from the room, the page shows it', Boolean(said) && said.frame.body.senderFullName === player.displayName
      && await waitFor(page, (name) => window.__bcl.table().chat.some((line) => line.message === 'Cua đi ae' && line.name.endsWith(name)), player.displayName, STEP_TIMEOUT_MS),
    { said: said?.frame, chat: (await table()).chat.slice(-3) }) && ok;

    // A tip of 10 000 through the gift popup: real coins, the room told. Live polish #1 (538f4704): the tip names the round's dealer,
    // "<amount>-<dealer>" (the fake rounds' "Fake", LiveFakeFeed), and the page's chat item shows "<name> đã tip <dealer>"
    // (C5BCLChatController.ts:193-198).
    const dealer = betting.frame.dealerName;
    await page.evaluate(() => window.__bcl.tip(10_000));
    const tipped = await waitUntil(() => rec.chat('BACK_USER_EVENT').find((f) => f.frame.body?.type === 'DEALER_TIPS' && f.frame.body?.message === `10000-${dealer}`), STEP_TIMEOUT_MS);
    ok = rec.step('a tip of 10,000: the ledger moved it, the room is told DEALER_TIPS naming the round\'s dealer, the balance label follows', Boolean(dealer) && Boolean(tipped)
      && tipped.frame.body.senderFullName === player.displayName && balanceOf(player.username) === SIGNUP_GRANT - 40_000
      && await waitFor(page, (want) => window.__bcl.table().money === want, SIGNUP_GRANT - 40_000, STEP_TIMEOUT_MS),
    { dealer, tipped: tipped?.frame, told: rec.chat('BACK_USER_EVENT').map((f) => f.frame.body), ledger: balanceOf(player.username), table: await table() }) && ok;
    // Patch #35: each line once, in order (the original box drew "line, tip, line").
    ok = rec.step('the chat box shows the line, then the tip, each once', await waitFor(page, ({ name, dealer }) => {
      const shown = window.__bcl.shownChat();
      return shown.length === 2 && shown[0] === `${name}: Cua đi ae` && shown[1] === `${name} đã tip ${dealer}`;
    }, { name: player.displayName, dealer }, STEP_TIMEOUT_MS), await page.evaluate(() => window.__bcl.shownChat())) && ok;
    await page.evaluate(() => window.__bcl.askTopTip());
    ok = rec.step('the tip ranking (114) lists the player with 10,000', Boolean(await waitUntil(() => rec.game(114).find((f) => f.frame.data?.some((row) => row.displayName === player.displayName && row.amount === 10_000)), STEP_TIMEOUT_MS)),
      rec.game(114).map((f) => f.frame)) && ok;
    await shot('3-chat-tip');

    const stopped = await waitFor(page, () => window.__bcl.table().notice === 'Ngưng cược', null, (BET_SECONDS + 10) * 1_000);
    const stoppedAt = Date.now();
    ok = rec.step('the page stops betting no later than our close (and less than two seconds before)', stopped && stoppedAt <= closesAt + 500 && closesAt - stoppedAt < 2_000,
      { stoppedAt: new Date(stoppedAt).toISOString(), closesAt: new Date(closesAt).toISOString(), aheadMs: closesAt - stoppedAt }) && ok;

    const shown = await waitUntil(() => rec.game(101).find((f) => f.frame.roundNumber === session && f.frame.state === 'showResults'), RESULT_TIMEOUT_MS);
    ok = rec.step('the Dealer\'s result shows: 101 showResults with its three animals', Array.isArray(shown?.frame.result) && shown.frame.result.join('-') === 'chicken-chicken-crab',
      { shown: shown?.frame, fakes: rec.fakes.map(({ done, ...f }) => f) }) && ok;
    const won = await waitUntil(() => rec.game(104).find((f) => f.frame.result === 'chicken-chicken-crab'), RESULT_TIMEOUT_MS);
    ok = rec.step('104 tells the page what each gate brought back: Gà 30,000, Cua 40,000', won?.frame.win?.chicken === 30_000 && won?.frame.win?.crab === 40_000
      && Object.keys(won?.frame.win ?? {}).length === 2, won?.frame) && ok;
    const expected = SIGNUP_GRANT - 40_000 + 70_000;
    ok = rec.step('the page shows +70,000, lights Gà and Cua, and its balance label is the ledger\'s', await waitFor(page, (want) => {
      const t = window.__bcl.table();
      const lit = t.gates.filter((g) => g.glowing).map((g) => g.name).sort().join(',');
      return window.__bcl.digits(t.won) === 70_000 && t.money === want && lit === 'chicken,crab';
    }, expected, STEP_TIMEOUT_MS) && balanceOf(player.username) === expected, { table: await table(), ledger: balanceOf(player.username) }) && ok;
    await shot('4-result');

    // The page asked for its history once at its opening (r006/C5BCLNetWorkHandler.ts:114-119): the answer wanted is the one after this ask.
    const asked = rec.game(106).length;
    await page.evaluate(() => window.__bcl.askHistory());
    const history = await waitUntil(() => rec.game(106)[asked], STEP_TIMEOUT_MS);
    const lines = (history?.frame.bets ?? []).filter((bet) => bet.roundNumber === session)
      .map((bet) => `${bet.betOption}:${bet.status}:${bet.betAmount}:${bet.winAmount}`).sort();
    ok = rec.step('the bet history (106) has the round\'s two gates, won', lines.join(' ') === 'chicken:WIN:10000:30000 crab:WIN:20000:40000', { lines, history: history?.frame }) && ok;
    await sleep(1_000);
    await shot('5-history');

    // The win ranking: the day's real winners (the player won 40 000 net) — and the virtual top's racers when it is on.
    await page.evaluate(() => window.__bcl.askRanking());
    ok = rec.step('the win ranking lists the player with its net of the day, 40,000', await waitFor(page, (name) => window.__bcl.ranking()
      .some((row) => row.name === name && row.total === 40_000), player.displayName, STEP_TIMEOUT_MS), await page.evaluate(() => window.__bcl.ranking())) && ok;
    await fake.done;

    const notJson = rec.frames.filter((f) => f.frame?.notJson);
    ok = rec.step('every frame of both sockets is JSON', notJson.length === 0 && rec.frames.length > 20, { frames: rec.frames.length, notJson: notJson.length }) && ok;
    const errors = rec.pageErrors.filter((e) => !/livestream|video|stream-token|webview|player/i.test(e.text));
    ok = rec.step('no page error (the video\'s aside: no ticket yet, the core\'s C3a.2)', errors.length === 0, rec.pageErrors.slice(0, 10)) && ok;
    ok = rec.step('no request off the site', rec.foreign.length === 0, rec.foreign.slice(0, 10)) && ok;
    return ok ? 0 : 1;
  } catch (error) {
    rec.step('the flow ran to its end', false, { error: `${error.name}: ${error.message}`.slice(0, 500) });
    return 1;
  } finally {
    await fs.writeFile(path.join(artifacts, 'baucualive-flow.json'), JSON.stringify({ ...rec, fakes: rec.fakes.map(({ done, ...f }) => f) }, null, 1));
    await browser.close();
  }
}

process.exit(await main());
