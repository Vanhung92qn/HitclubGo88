#!/usr/bin/env node
// The two C5 Xóc Đĩa pages on the REAL client, on this machine (docs/THIET-KE-XOC-DIA-C5.md §9, G4): run by e2e/xocdiac5-local.mjs, one game a
// run — Xóc Đĩa Techplay (gid 321, bundle c5-xocdialivestream) or Xóc Đĩa Jackpot (gid 329, bundle c5-xocdiajackpot), E2E_GAME. A first fake
// Dealer round ("2": two red faces) is laid and revealed before the page comes (its history is not empty). Then one player boots the client,
// signs up through the lobby's RegisterPopup, opens the game from the lobby (LobbyViewController.playGame, patches #43/#44: the lobby's own
// session is the page's login), and plays a second fake round (live-fake-round <gid> --result 3: three red faces, Lẻ and 3 Đỏ win):
//   * the page's sockets are /ws/c5-live (its 100 opening names the table and the chat room, its history the first round) and /ws/c5-chat;
//   * bets through the page's own chips and gates: 10 000 on Lẻ, 20 000 on 3 Đỏ (two 10 000 chips); each gate shows the player's money,
//     the balance label what the ledger holds;
//   * a line in the chat comes back to the page; a tip of 10 000 through its gift popup moves the coins (ledger) and the room is told
//     DEALER_TIPS naming the round's dealer ("10000-<dealer>", Live polish #1); the chat box shows the line, then the tip, each once (patches #43/#44); the tip ranking (114) lists the player;
//   * 329 only: the round's two jackpot meters (written into the Dealer's round as the feed writes them) reach the page's meter labels, the
//     round's slot never while betting, and with the result (the reels stop, no pop); the jackpot history (219) is answered (117);
//   * "Ngưng cược" comes no later than our close (game.live_bet_round.closes_at, read from the database);
//   * the Dealer's three red faces: 101 "result" "3"; 104 tells the page {odd, 3_red} at the version's own gross rates (321: 1.96, 3.7 —
//     329: 1.95, 3.9), the page shows what came back, lights Lẻ and 3 Đỏ, and its balance label is the ledger's;
//   * the bet history (106) has the round's two gates; the win ranking (REST, the game host's) lists the player's day net;
//   * the video page (a stand-in, below) shows the round's number and its betting countdown, a second at a time, and "00" once the
//     betting is over (patch #43 for 321; 329's own);
//   * no page error but the video's, every frame of both sockets JSON, no request off the site.
// With E2E_VIRTUAL=1 the page's table totals hold the virtual guests' chips: the flow then checks our money in the database alone, and that
// guests stand at the table (101's players above ours).
// The database is read as its owner over E2E_PG with psql (E2E_PSQL).
//
// Environment:
//   BASE_URL, E2E_PG, E2E_PSQL, E2E_WORKER_DLL, E2E_WORKER_ENV, E2E_VIRTUAL, E2E_GAME   set by e2e/xocdiac5-local.mjs
//   E2E_ARTIFACTS_DIR   where to write the artifacts
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawn } from 'node:child_process';
import { spawnSync } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const SIGNUP_GRANT = Number(process.env.E2E_SIGNUP_GRANT ?? 10_000_000);
const GAME = Number(process.env.E2E_GAME ?? 321);
// Each version as the page and our host name it (XocDiaC5LiveHosting, XocDiaC5JackpotHosting; Define.ts:415 of the lobby), and its rates
// (XocDiaC5LiveRules, XocDiaC5JackpotRules: 10 000 on Lẻ and 20 000 on 3 Đỏ back).
const VERSIONS = {
  321: { prefix: 'C5XDL', table: '77786', room: 'xocdia_77786', odd: 19_600, threeRed: 74_000, jackpot: false },
  329: { prefix: 'C5XDLJP', table: '77785', room: 'xocdia_77785', odd: 19_500, threeRed: 78_000, jackpot: true },
};
const V = VERSIONS[GAME];
const GATES = ['even', 'odd', '0_red', '1_red', '2_red', '3_red', '4_red'];
const BOOT_TIMEOUT_MS = 90_000;
const STEP_TIMEOUT_MS = 20_000;
const JOIN_TIMEOUT_MS = 90_000;
const BET_SECONDS = 45;                     // the fake Dealer round's betting time: ours closes 3 s before it
const RESULT_TIMEOUT_MS = 90_000;
const VIRTUAL = process.env.E2E_VIRTUAL === '1';
// 329: the meters and the slot written into the Dealer's round while it is open, as the feed writes them (LiveRoundStore.RecordJackpotAsync).
const GRAND = 625_005_250;
const MINOR = 11_743_270;
const SLOT = 'minorJP,2,5,1_red';
// The video: no ticket is minted on this machine, so the stream token's answer is the test's, and its page a stand-in on the site holding
// what the operator's page says to the client, word for word: the overlay and its hooks of c5_xdlivejp_withautoplay_0_s.html as served on
// 2026-11-17 (lines 274-277, 319-328, 481-488) — the page both versions play on (321's own, c5_xocdialive_withautoplay_03w.html, is gone:
// 404; C5GameOptions.All). What it shows is what the client told it.
const VIDEO_PAGE = '/__e2e/video/c5_xdlivejp_withautoplay_0_s.html';
const VIDEO_STAND_IN = `<!doctype html><html><head><meta charset="utf-8"></head><body style="background:#000;color:#F9D3A4">
  <div onmousedown="return false" draggable="false" id="bgCountDown">
    <span id="countDown">00</span>
    <span id="sessionId">99999</span>
  </div>
<script>
  var messageToGameScheme = "messagetogame://";
  window.addEventListener("message", function (e) {
    var text = e.data;
    if (typeof text !== "string" || !messageToGameScheme) return;
    if (text.indexOf(messageToGameScheme) === 0) {
      const func = text.substring(messageToGameScheme.length);
      try { eval(func); } catch (e) { console.log(e); }
    }
  });
  function setSessionId(sessionID) {
    var sessionIdEl = document.getElementById("sessionId");
    sessionIdEl.innerHTML = sessionID;
  }
  function setCountDown(countDown) {
    var countDownEl = document.getElementById("countDown");
    countDownEl.innerHTML = countDown;
  }
  function setDealerName(name) {}
  function dark() {}
  function light() {}
</script></body></html>`;

const baseUrl = process.env.BASE_URL;
const artifacts = process.env.E2E_ARTIFACTS_DIR;
if (!V || !baseUrl || !artifacts || !process.env.E2E_PG || !process.env.E2E_WORKER_DLL || !process.env.E2E_WORKER_ENV) {
  console.error('E2E_GAME (321 or 329), BASE_URL, E2E_ARTIFACTS_DIR, E2E_PG, E2E_WORKER_DLL and E2E_WORKER_ENV are required (run e2e/xocdiac5-local.mjs)');
  process.exit(2);
}

const started = Date.now();
const rec = {
  game: GAME,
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
  gameIn(code) { return this.frames.filter((f) => f.socket === 'game' && f.direction === 'in' && f.frame?.code === code); },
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

// The video page's overlay as it shows now: { session, countDown }, or null while there is no such page.
async function videoOverlay(page) {
  const frame = page.frames().find((f) => f.url().includes(VIDEO_PAGE));
  if (!frame) return null;
  return frame.evaluate(() => ({ session: document.getElementById('sessionId').textContent, countDown: document.getElementById('countDown').textContent }))
    .catch(() => null);
}

async function waitForOverlay(page, test, timeoutMs) {
  const until = Date.now() + timeoutMs;
  let last = null;
  for (;;) {
    last = await videoOverlay(page);
    if (last && test(last)) return { ok: true, last };
    if (Date.now() >= until) return { ok: false, last };
    await sleep(200);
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
  // 329's results carry its slot's lightning (live-core-15: never recorded without one); this slot names no multiplier: an empty one.
  const lightning = GAME === 329 ? ['--lightning', ''] : [];
  const child = spawn('dotnet', [dll, 'live-fake-round', String(GAME), '--result', result, '--bet-seconds', String(betSeconds), '--reveal-after', String(revealAfter), ...lightning],
    { cwd: path.dirname(dll), env: { ...process.env, ...JSON.parse(process.env.E2E_WORKER_ENV) }, stdio: ['ignore', 'pipe', 'pipe'] });
  const fake = { result, out: '', err: '', code: null };
  child.stdout.on('data', (data) => { fake.out += data; });
  child.stderr.on('data', (data) => { fake.err += data; });
  fake.done = new Promise((resolve) => child.on('exit', (code) => { fake.code = code; resolve(code); }));
  rec.fakes.push(fake);
  return fake;
}

// Runs in the page before any of its scripts: the client's own objects, found by their registered class names (the version's prefix).
function pageHelpers(prefix) {
  window.__xd = {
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
    data() { const c = this.cls(`${prefix}DataManager`); return c && c.getInstance ? c.getInstance() : null; },
    tables() { const m = this.component(`${prefix}TableManager`); return m ? m._tableBets : []; },
    table() {
      const data = this.data();
      const state = this.component(`${prefix}GameStateInfo`);
      const user = this.component(`${prefix}UserInfo`);
      const win = this.any(`${prefix}MoneyWinNoti`);
      const chat = this.any(`${prefix}ChatController`);
      const meters = this.any(`${prefix}JackpotViewController`);   // registered as C5XDLJPJackpotViewController (its file has an underscore)
      return {
        open: Boolean(this.component(`${prefix}TableManager`)),
        state: data ? data.getGameState() : null,
        balance: data && data.getUserInfo() ? data.getUserInfo().balance : null,
        session: state ? this.text(state._labelSession) : null,
        countdown: state ? this.text(state._labelCountDown) : null,
        notice: state ? this.text(state._labelNotiPhrase) : null,
        players: state ? this.text(state._labelUserInRoom) : null,
        money: user ? this.digits(this.text(user._labelMoney)) : null,
        won: win ? this.text(win._labelMoneyWin) : null,
        chat: chat ? chat.chatArray.map((line) => ({ name: line.displayName, message: line.message })) : [],
        grand: meters && meters.grandJP ? this.digits(meters.grandJP.string) : null,
        minor: meters && meters.minorJP ? this.digits(meters.minorJP.string) : null,
        gates: this.tables().map((t) => ({
          name: t.resultType,
          mine: this.digits(this.text(t.tableBet._labelBetValue)),
          all: this.digits(this.text(t.tableBet._labelAllBetValue)),
          glowing: Boolean(t.tableBet.isShowingHighlight && t.tableBet.isShowingHighlight()),
        })),
      };
    },
    chooseChip(value) {
      const chips = this.component(`${prefix}ChipController`);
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
      const chat = this.any(`${prefix}ChatController`);
      chat._chatEditBox.string = text;
      chat.onChatBtnClick();
      return true;
    },
    // What the chat box shows, top to bottom ON SCREEN (its layout puts its first item at the bottom): each shown item's labels, joined.
    shownChat() {
      const view = this.any(`${prefix}ChatView`);
      if (!view) return [];
      return view._chatItems.filter((item) => item.node.active)
        .sort((a, b) => b.node.worldPosition.y - a.node.worldPosition.y)
        .map((item) => item.node.getComponentsInChildren(cc.Label).filter((l) => l.node.activeInHierarchy && l.string).map((l) => l.string).join(' '));
    },
    tip(value) { this.any(`${prefix}GiftPopup`).onButtonTipClicked(value); return true; },
    askTopTip() { this.any(`${prefix}RankPopup`).requestTipRanking(); return true; },
    askHistory() { this.any(`${prefix}HistoryBetPopup`).requestBetHistory(); return true; },
    askRanking() { const p = this.any(`${prefix}RankPopup`); p._data = []; p.requestRanking(); return true; },
    ranking() { const p = this.any(`${prefix}RankPopup`); return p ? p._data.map((row) => ({ name: row.playerName, total: row.moneyWin })) : []; },
    askJackpotHistory() { this.cls(`${prefix}NetWorkHandler`).getInstance().getJackpotHistory(1); return true; },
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
  await context.addInitScript(pageHelpers, V.prefix);
  await context.route('**/gw/live/c5/stream-token*', (route) => route.fulfill({
    status: 200, contentType: 'application/json', body: JSON.stringify({ success: true, data: { token: 'e2e', url: `${origin}${VIDEO_PAGE}` } }),
  }));
  await context.route(`**${VIDEO_PAGE}*`, (route) => route.fulfill({ status: 200, contentType: 'text/html; charset=utf-8', body: VIDEO_STAND_IN }));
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
  const player = { username: `xdc${stamp.slice(-7)}`, password: 'secret123', displayName: `xdc5${stamp.slice(-4)}` };
  let ok = true;
  const shot = async (name) => page.screenshot({ path: path.join(artifacts, `${GAME}-${name}.png`) }).catch(() => {});
  const table = () => page.evaluate(() => window.__xd.table());
  const back = V.odd + V.threeRed;

  try {
    // A first Dealer round, revealed before the page comes: the page's history is never empty.
    const first = layFakeRound('2', 3, 1);
    ok = rec.step('a first fake Dealer round is laid and revealed', await first.done === 0, first) && ok;
    if (!ok) return 1;
    const past = Number(psql(`SELECT session_id FROM game.live_round WHERE game_id = ${GAME} ORDER BY session_id DESC LIMIT 1`));

    await page.goto(baseUrl, { waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
    ok = rec.step('the lobby is ready, logged out', await waitFor(page, () => {
      const s = window.__xd && window.__xd.lobbyState();
      const popups = window.__xd && window.__xd.cls('PopupController');
      return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
    }, null, BOOT_TIMEOUT_MS)) && ok;
    if (!ok) return 1;

    await page.evaluate(() => { const lobby = window.__xd.lobby(); lobby.btn_register.node.emit('click', lobby.btn_register); });
    ok = rec.step('the register popup opens', await waitFor(page, () => Boolean(window.__xd.component('RegisterPopup')), null, STEP_TIMEOUT_MS)) && ok;
    if (!ok) return 1;
    await page.evaluate((p) => {
      const r = window.__xd.component('RegisterPopup');
      r.edtBox_username.string = p.username;
      r.edtBox_password.string = p.password;
      r.edtBox_retype_password.string = p.password;
      r.edtBox_displayname.string = p.displayName;
      r.registerAcc();
    }, player);
    ok = rec.step('signed up: the lobby shows the name and the grant', await waitFor(page, ({ name, grant }) => {
      const s = window.__xd.lobbyState();
      return s.loggedIn && s.name === name && s.gold === grant;
    }, { name: player.displayName, grant: SIGNUP_GRANT }, STEP_TIMEOUT_MS), await page.evaluate(() => ({ ...window.__xd.lobbyState(), toast: window.__xd.toast() }))) && ok;
    if (!ok) return 1;

    await page.evaluate((gid) => window.__xd.playGame(gid), GAME);
    const opening = await waitUntil(() => rec.gameIn(100)[0], JOIN_TIMEOUT_MS);
    ok = rec.step(`the game ${GAME} opens from the lobby on the lobby's session: /ws/c5-live tells 100`, Boolean(opening),
      { frames: rec.frames.slice(0, 4).map((f) => f.frame), toast: await page.evaluate(() => window.__xd.toast()) }) && ok;
    if (!ok) return 1;
    const initial = opening.frame;
    ok = rec.step('100 names the table, the chat room, the player and its balance, and the first round in the history',
      initial.tableId === V.table && initial.chatRoomId === V.room && initial.user === player.displayName && initial.balance === SIGNUP_GRANT
      && initial.history?.[0]?.roundNumber === past && initial.history?.[0]?.result === '2',
      { ...initial, history: initial.history?.slice(0, 2) }) && ok;
    ok = rec.step('the chat socket opens on the room 100 named', Boolean(await waitUntil(() => rec.frames.find((f) => f.socket === 'chat'), STEP_TIMEOUT_MS))) && ok;
    ok = rec.step('the game is on screen with its seven gates and the player\'s balance', await waitFor(page, ({ grant, gates }) => {
      const t = window.__xd.table();
      return t.open && t.gates.map((g) => g.name).sort().join() === [...gates].sort().join() && t.money === grant;
    }, { grant: SIGNUP_GRANT, gates: GATES }, STEP_TIMEOUT_MS), await table()) && ok;
    await shot('1-table');

    // The round to play.
    const fake = layFakeRound('3', BET_SECONDS, 3);
    const betting = await waitUntil(() => rec.gameIn(101).find((f) => f.frame.state === 'betting' && f.frame.roundNumber > past), JOIN_TIMEOUT_MS);
    ok = rec.step('the fake Dealer round opens ours: 101 betting with its seconds', Boolean(betting) && betting.frame.timer > 20, { betting: betting?.frame, fake }) && ok;
    if (!ok) return 1;
    const session = betting.frame.roundNumber;
    ok = rec.step('the page shows the round: "#session", a countdown, "Xin mời đặt cược"', await waitFor(page, (s) => {
      const t = window.__xd.table();
      return t.state === 'betting' && t.session === `#${s}` && Number(t.countdown) > 15 && t.notice === 'Xin mời đặt cược';
    }, session, STEP_TIMEOUT_MS), await table()) && ok;
    // The video page: the round's number, and a countdown a second at a time (the page's defaults are "99999" and "00").
    const counting = await waitForOverlay(page, (o) => o.session === `#${session}` && /^\d\d$/.test(o.countDown)
      && Number(o.countDown) > 5 && Number(o.countDown) <= BET_SECONDS, STEP_TIMEOUT_MS);
    await sleep(2_500);
    const later = await videoOverlay(page);
    ok = rec.step('the video page shows the round\'s number and its countdown, going down', counting.ok && later?.session === `#${session}`
      && Number(later?.countDown) < Number(counting.last.countDown) && Number(later?.countDown) > 0, { counting, later }) && ok;
    const closesAt = Date.parse(psql(`SELECT to_char(closes_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.MS"Z"') FROM game.live_bet_round WHERE game_id = ${GAME} AND session_id = ${session}`));

    if (V.jackpot) {
      // The feed's jackpot sighting of the open round (two meters, the slot), as the owner's database role writes it here.
      psql(`UPDATE game.live_round SET jackpot_amount = ${GRAND}, jackpot_amount_minor = ${MINOR}, jackpot_raw = '${SLOT}'
             WHERE game_id = ${GAME} AND session_id = ${session} AND phase = 1`);
      const meters = await waitUntil(() => rec.gameIn(101).find((f) => f.frame.roundNumber === session && f.frame.jackpotAmounts), STEP_TIMEOUT_MS);
      ok = rec.step('329: the two meters reach 101 (jackpotAmounts), and the page\'s meter labels show them', meters?.frame.jackpotAmounts?.grandJP === GRAND
        && meters?.frame.jackpotAmounts?.minorJP === MINOR && await waitFor(page, ({ grand, minor }) => {
        const t = window.__xd.table();
        return t.grand === grand && t.minor === minor;
      }, { grand: GRAND, minor: MINOR }, STEP_TIMEOUT_MS), { meters: meters?.frame, table: await table() }) && ok;
    }

    // 10 000 on Lẻ, then two 10 000 chips on 3 Đỏ, through the chip panel and the gates.
    await page.evaluate(() => window.__xd.chooseChip(10_000) && window.__xd.tap('odd'));
    ok = rec.step('a chip on Lẻ: 103, the gate shows 10,000, the balance label the ledger', await waitFor(page, (grant) => {
      const t = window.__xd.table();
      return t.gates.find((g) => g.name === 'odd')?.mine === 10_000 && t.money === grant - 10_000;
    }, SIGNUP_GRANT, STEP_TIMEOUT_MS) && balanceOf(player.username) === SIGNUP_GRANT - 10_000, { table: await table(), ledger: balanceOf(player.username) }) && ok;
    await page.evaluate(() => window.__xd.tap('3_red'));
    await waitUntil(() => rec.gameIn(103).find((f) => f.frame.bets?.['3_red'] === 10_000), STEP_TIMEOUT_MS);
    await page.evaluate(() => window.__xd.tap('3_red'));
    ok = rec.step('two chips on 3 Đỏ: 103 tells its total, 20,000, the balance label the ledger', await waitFor(page, (grant) => {
      const t = window.__xd.table();
      return t.gates.find((g) => g.name === '3_red')?.mine === 20_000 && t.money === grant - 30_000;
    }, SIGNUP_GRANT, STEP_TIMEOUT_MS) && balanceOf(player.username) === SIGNUP_GRANT - 30_000
      && Boolean(rec.gameIn(103).find((f) => f.frame.bets?.['3_red'] === 20_000 && f.frame.bets?.odd === 10_000)), { table: await table(), bets: rec.gameIn(103).map((f) => f.frame) }) && ok;
    if (!VIRTUAL) {
      ok = rec.step('the table\'s money (101) is our player\'s, one player', Boolean(await waitUntil(() => rec.gameIn(101).find((f) => f.frame.roundNumber === session
        && f.frame.tableBets?.odd === 10_000 && f.frame.tableBets?.['3_red'] === 20_000 && f.frame.players === 1), STEP_TIMEOUT_MS)), rec.gameIn(101).slice(-2).map((f) => f.frame)) && ok;
    } else {
      ok = rec.step('guests stand at the table: 101 counts players beyond ours and money beyond ours', Boolean(await waitUntil(() => rec.gameIn(101).find((f) => f.frame.roundNumber === session
        && f.frame.players > 1 && Object.values(f.frame.tableBets ?? {}).reduce((a, b) => a + b, 0) > 30_000), STEP_TIMEOUT_MS)), rec.gameIn(101).slice(-2).map((f) => f.frame)) && ok;
    }
    if (V.jackpot) {
      ok = rec.step('329: no slot while betting (101 betting never carries jackpot)',
        rec.gameIn(101).filter((f) => f.frame.state === 'betting').every((f) => !('jackpot' in f.frame) && !('isJackpot' in f.frame)), rec.gameIn(101).slice(-1).map((f) => f.frame)) && ok;
    }
    await shot('2-bets');

    // Our chat: a line comes back to the page that said it.
    await page.evaluate(() => window.__xd.say('Lẻ đi ae'));
    const said = await waitUntil(() => rec.chat('BACK_MESSAGE').find((f) => f.frame.body?.message === 'Lẻ đi ae'), STEP_TIMEOUT_MS);
    ok = rec.step('a chat line comes back from the room, the page shows it', Boolean(said) && said.frame.body.senderFullName === player.displayName
      && await waitFor(page, (name) => window.__xd.table().chat.some((line) => line.message === 'Lẻ đi ae' && line.name.endsWith(name)), player.displayName, STEP_TIMEOUT_MS),
    { said: said?.frame, chat: (await table()).chat.slice(-3) }) && ok;

    // A tip of 10 000 through the gift popup: real coins, the room told.
    await page.evaluate(() => window.__xd.tip(10_000));
    // Live polish #1 (538f4704): the tip names the round's dealer, "<amount>-<dealer>"; the page's chat item shows "đã tip <dealer>".
    const dealer = betting.frame.dealerName;
    const tipped = await waitUntil(() => rec.chat('BACK_USER_EVENT').find((f) => f.frame.body?.type === 'DEALER_TIPS' && f.frame.body?.message === `10000-${dealer}`), STEP_TIMEOUT_MS);
    ok = rec.step('a tip of 10,000: the ledger moved it, the room is told DEALER_TIPS, the balance label follows', Boolean(tipped)
      && tipped.frame.body.senderFullName === player.displayName && balanceOf(player.username) === SIGNUP_GRANT - 40_000
      && await waitFor(page, (want) => window.__xd.table().money === want, SIGNUP_GRANT - 40_000, STEP_TIMEOUT_MS),
    { tipped: tipped?.frame, ledger: balanceOf(player.username), table: await table() }) && ok;
    if (!VIRTUAL) {
      // Patches #43/#44: each line once, in order — the line above, the tip at the bottom (the original box drew "line, tip, line").
      ok = rec.step('the chat box shows the line, then the tip, each once', await waitFor(page, (dealer) => {
        const shown = window.__xd.shownChat();
        return shown.length === 2 && shown[0].includes('Lẻ đi ae') && !shown[1].includes('Lẻ đi ae') && shown[1].includes(`tip ${dealer}`);
      }, dealer, STEP_TIMEOUT_MS), await page.evaluate(() => window.__xd.shownChat())) && ok;
    }
    await page.evaluate(() => window.__xd.askTopTip());
    ok = rec.step('the tip ranking (114) lists the player with 10,000', Boolean(await waitUntil(() => rec.gameIn(114).find((f) => f.frame.data?.some((row) => row.displayName === player.displayName && row.amount === 10_000)), STEP_TIMEOUT_MS)),
      rec.gameIn(114).map((f) => f.frame)) && ok;
    await shot('3-chat-tip');

    const stopped = await waitFor(page, () => window.__xd.table().notice === 'Ngưng cược', null, (BET_SECONDS + 10) * 1_000);
    const stoppedAt = Date.now();
    ok = rec.step('the page stops betting no later than our close (and less than two seconds before)', stopped && stoppedAt <= closesAt + 500 && closesAt - stoppedAt < 2_000,
      { stoppedAt: new Date(stoppedAt).toISOString(), closesAt: new Date(closesAt).toISOString(), aheadMs: closesAt - stoppedAt }) && ok;

    const shown = await waitUntil(() => rec.gameIn(101).find((f) => f.frame.roundNumber === session && f.frame.state === 'result'), RESULT_TIMEOUT_MS);
    ok = rec.step('the Dealer\'s result shows: 101 "result" with its three red faces, "3"', shown?.frame.result === '3',
      { shown: shown?.frame, fakes: rec.fakes.map(({ done, ...f }) => f) }) && ok;
    const over = await waitForOverlay(page, (o) => o.session === `#${session}` && o.countDown === '00', STEP_TIMEOUT_MS);
    ok = rec.step('the video page\'s countdown is "00" once the betting is over, the round\'s number stays', over.ok, over) && ok;
    if (V.jackpot) {
      ok = rec.step('329: the round\'s slot comes with the result, no pop', JSON.stringify(shown?.frame.jackpot) === JSON.stringify(SLOT.split(','))
        && shown?.frame.isJackpot === false, shown?.frame) && ok;
    }
    const won = await waitUntil(() => rec.gameIn(104).find((f) => f.frame.result === '3'), RESULT_TIMEOUT_MS);
    ok = rec.step(`104 tells the page what each gate brought back: Lẻ ${V.odd}, 3 Đỏ ${V.threeRed}`, won?.frame.win?.odd === V.odd && won?.frame.win?.['3_red'] === V.threeRed
      && Object.keys(won?.frame.win ?? {}).length === 2, won?.frame) && ok;
    const expected = SIGNUP_GRANT - 40_000 + back;
    ok = rec.step(`the page shows +${back}, lights Lẻ and 3 Đỏ, and its balance label is the ledger's`, await waitFor(page, ({ want, back }) => {
      const t = window.__xd.table();
      const lit = t.gates.filter((g) => g.glowing).map((g) => g.name).sort().join(',');
      return window.__xd.digits(t.won) === back && t.money === want && lit === '3_red,odd';
    }, { want: expected, back }, STEP_TIMEOUT_MS) && balanceOf(player.username) === expected, { table: await table(), ledger: balanceOf(player.username) }) && ok;
    await shot('4-result');

    // The page asked for its history once at its opening: the answer wanted is the one after this ask.
    const asked = rec.gameIn(106).length;
    await page.evaluate(() => window.__xd.askHistory());
    const history = await waitUntil(() => rec.gameIn(106)[asked], STEP_TIMEOUT_MS);
    const lines = (history?.frame.bets ?? []).filter((bet) => bet.roundNumber === session)
      .map((bet) => `${bet.betOption}:${bet.status}:${bet.betAmount}:${bet.winAmount}`).sort();
    ok = rec.step('the bet history (106) has the round\'s two gates, won', lines.join(' ') === `3_red:WIN:20000:${V.threeRed} odd:WIN:10000:${V.odd}`, { lines, history: history?.frame }) && ok;
    await sleep(1_000);
    await shot('5-history');

    // The win ranking: the day's real winners (the player's net of the day) — and the virtual top's racers when it is on.
    const net = back - 30_000;
    await page.evaluate(() => window.__xd.askRanking());
    ok = rec.step(`the win ranking lists the player with its net of the day, ${net}`, await waitFor(page, ({ name, net }) => window.__xd.ranking()
      .some((row) => row.name === name && row.total === net), { name: player.displayName, net }, STEP_TIMEOUT_MS), await page.evaluate(() => window.__xd.ranking())) && ok;

    if (V.jackpot) {
      const before = rec.gameIn(117).length;
      await page.evaluate(() => window.__xd.askJackpotHistory());
      const pops = await waitUntil(() => rec.gameIn(117)[before], STEP_TIMEOUT_MS);
      ok = rec.step('329: the jackpot history (219) is answered: 117, no pop of the Dealer yet', pops?.frame.history?.count === 0 && Array.isArray(pops?.frame.history?.docs), pops?.frame) && ok;
    }
    await fake.done;

    const notJson = rec.frames.filter((f) => f.frame?.notJson);
    ok = rec.step('every frame of both sockets is JSON', notJson.length === 0 && rec.frames.length > 20, { frames: rec.frames.length, notJson: notJson.length }) && ok;
    const errors = rec.pageErrors.filter((e) => !/livestream|video|stream-token|webview|player/i.test(e.text));
    ok = rec.step('no page error (the video\'s aside: no ticket here)', errors.length === 0, rec.pageErrors.slice(0, 10)) && ok;
    ok = rec.step('no request off the site', rec.foreign.length === 0, rec.foreign.slice(0, 10)) && ok;
    return ok ? 0 : 1;
  } catch (error) {
    rec.step('the flow ran to its end', false, { error: `${error.name}: ${error.message}`.slice(0, 500) });
    return 1;
  } finally {
    await fs.writeFile(path.join(artifacts, `xocdiac5-flow-${GAME}.json`), JSON.stringify({ ...rec, fakes: rec.fakes.map(({ done, ...f }) => f) }, null, 1));
    await browser.close();
  }
}

process.exit(await main());
