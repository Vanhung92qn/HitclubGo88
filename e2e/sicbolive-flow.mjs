#!/usr/bin/env node
// Sicbo Live (gid 322, the C5 page c5-sicbo-livestream) on the REAL client, on this machine (docs/THIET-KE-SICBO-LIVE.md §9, G4): run by
// e2e/sicbolive-local.mjs. Sixty past Dealer rounds are laid in the mirror first (the page's small road needs a full history:
// C5SBL_SmallSessionHistory.ts:101-107), and a video ticket whose player page is this site's own (no upstream here). Then one player boots the
// client, signs up through the lobby, opens Sicbo Live from the lobby (patch #46: the lobby's session is the page's login) and plays:
//   * CONFIG from /gw/live/c5/config/c5-sicbo-livestream; the game socket /ws/c5-live tells 100 (the table, the chat room, the history);
//     216 ⇒ 114 opens the chat; stream-token gives the video;
//   * chips through the page's own panel and gates on big, s_pair:4, points:12, dice:4; Xỉu refused (Tài–Xỉu, Q6); each 103 answered, the
//     balance label read from refresh-money at the CONFIG's URL (patch #46) is the ledger's;
//   * a chat line drawn although the room had no history (patch #46); a tip of 10 000 moves the coins and the room is told, naming the
//     round's dealer ("10000-<dealer>", Live polish #1);
//   * the tab hidden and shown mid-round (patch #47): no new stream ticket, the video's page kept, the reconnect's 100 gives the page its own
//     bets back (mid-round re-entry); the chat's history replaces the box, each line once (patch #46);
//   * "Ngưng Đặt Cược!" no later than our close; the Dealer's 444: 104 wins s_pair:4 180 000, dice:4 40 000, points:12 70 000, Tài lost; the page
//     shows +290,000, lights exactly the winning gates, then "starting";
//   * the bet history (116), the win ranking at the CONFIG's URL (patch #46) lists the player's day;
//   * a tab hidden over two minutes: the video is freed and loaded anew; a round refunded by the operator is said so, the balance back;
//   * no page error, every frame JSON, no request off the site.
//
// Environment:
//   BASE_URL, E2E_PG, E2E_PSQL, E2E_WORKER_DLL, E2E_WORKER_ENV, E2E_VIRTUAL   set by e2e/sicbolive-local.mjs
//   E2E_ARTIFACTS_DIR   where to write the artifacts
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawn } from 'node:child_process';
import { spawnSync } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const SIGNUP_GRANT = Number(process.env.E2E_SIGNUP_GRANT ?? 10_000_000);
const SICBO_LIVE = 322;
const BOOT_TIMEOUT_MS = 90_000;
const STEP_TIMEOUT_MS = 20_000;
const JOIN_TIMEOUT_MS = 90_000;
const BET_SECONDS = 50;                     // the fake Dealer round's betting time: ours closes 3 s before it
const RESULT_TIMEOUT_MS = 90_000;
const PAST_ROUNDS = 60;
const VIRTUAL = process.env.E2E_VIRTUAL === '1';
const BETTING = 1;                          // C5SBL_GameState (r000/C5SBL_Define.ts:117-125)
const LOCKED = 2;

const baseUrl = process.env.BASE_URL;
const artifacts = process.env.E2E_ARTIFACTS_DIR;
if (!baseUrl || !artifacts || !process.env.E2E_PG || !process.env.E2E_WORKER_DLL || !process.env.E2E_WORKER_ENV) {
  console.error('BASE_URL, E2E_ARTIFACTS_DIR, E2E_PG, E2E_WORKER_DLL and E2E_WORKER_ENV are required (run e2e/sicbolive-local.mjs)');
  process.exit(2);
}

const started = Date.now();
const rec = {
  steps: [],
  frames: [],          // every frame of /ws/c5-live and /ws/c5-chat: { atMs, socket, direction, frame }
  requests: [],        // every request to the site: { atMs, method, pathname }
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
  asked(pathname) { return this.requests.filter((r) => r.pathname === pathname); },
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
  const child = spawn('dotnet', [dll, ...args], { cwd: path.dirname(dll), env: { ...process.env, ...JSON.parse(process.env.E2E_WORKER_ENV) }, stdio: ['ignore', 'pipe', 'pipe'] });
  const run = { args, out: '', err: '', code: null };
  child.stdout.on('data', (data) => { run.out += data; });
  child.stderr.on('data', (data) => { run.err += data; });
  run.done = new Promise((resolve) => child.on('exit', (code) => { run.code = code; resolve(code); }));
  rec.fakes.push(run);
  return run;
}

// One fake Dealer round by the worker's own command: it opens, waits its betting time and the reveal, then reveals.
const layFakeRound = (result, betSeconds, revealAfter) =>
  worker(['live-fake-round', String(SICBO_LIVE), '--result', result, '--bet-seconds', String(betSeconds), '--reveal-after', String(revealAfter)]);

// Runs in the page before any of its scripts: the client's own objects, found by their registered class names.
function pageHelpers() {
  window.__sbl = {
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
    gc() { const c = this.cls('C5SBL_GameController'); return c && c.getInstance ? c.getInstance() : null; },
    loading() { const c = this.cls('LoadingView'); const l = c && c.getInstance && c.getInstance(); return Boolean(l && l.IsShowing && l.IsShowing()); },
    table() {
      const g = this.gc();
      if (!g || !g.betButtons || g.betButtons.length === 0) return { open: false };
      return {
        open: true,
        state: g.gameState,
        session: g.lbl_sessionID,
        countdown: g.current_count_down,
        name: g.lbl_displayname ? g.lbl_displayname.string : null,
        money: g.lbl_money ? this.digits(g.lbl_money.string) : null,
        players: g.lbl_user_amount ? g.lbl_user_amount.string : null,
        notice: g.notiView_node && g.notiView_node.node.active ? g.lbl_notiView.string : null,
        won: g.result_node && g.result_node.node.active ? g.refundMoney.string : null,
        video: g.webView ? g.webView.url : null,
        videoLoaded: g.isLoadedWebView,
        loading: this.loading(),
        gates: g.betButtons.map((b) => ({ name: b.getName(), mine: b.getCurrentBet(), all: b.getTotalBet(), lit: Boolean(b.isHighlight()) })),
      };
    },
    chooseChip(value) {
      const panel = this.gc().chipPanel;
      const index = panel.values.indexOf(value);
      if (index < 0) return false;
      panel.currentIndex = index;
      panel.selectedChip();
      return panel.getSelectedBetValue() === value;
    },
    tap(name) {
      const button = this.gc().betButtons.find((b) => b.getName() === name);
      if (!button) return false;
      button.sendBet();
      return true;
    },
    say(text) {
      const chat = this.cls('C5SBL_ChatController').getInstance();
      chat.chatEditBox.string = text;
      chat.onChatBtnClick();
      return true;
    },
    // What the chat box shows, top to bottom on screen: a line's "name: words", a notice's pieces joined.
    shownChat() {
      const view = this.any('C5SBL_ChatView');
      if (!view) return [];
      return view.loaded_chat_items.filter((item) => item.node.active)
        .sort((a, b) => b.node.worldPosition.y - a.node.worldPosition.y)
        .map((item) => (item.txt_display && item.txt_display.node.active ? item.txt_message.string : (item.txt_message_notify || []).map((l) => l.string).join('|')));
    },
    tip(value) { this.gc().sendTip(value); return true; },
    askHistory() { this.gc().fetchBetHistory(); return true; },
    askRanking() { const g = this.gc(); g.btn_rank.node.emit('click', g.btn_rank); return true; },
    hide() { cc.game.emit(cc.Game.EVENT_HIDE); return true; },
    show(hiddenMs) {
      const g = this.gc();
      // A tab hidden this long: as if the hide had come hiddenMs ago (the page's timers may be suspended, as on a phone).
      if (hiddenMs) g._hiddenAt = Date.now() - hiddenMs;
      cc.game.emit(cc.Game.EVENT_SHOW);
      return true;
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
    if (!['http:', 'https:'].includes(url.protocol)) return;
    if (url.origin !== origin) rec.foreign.push({ atMs: rec.now(), url: `${url.origin}${url.pathname}` });
    else rec.requests.push({ atMs: rec.now(), method: request.method(), pathname: url.pathname, search: url.search });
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
  const player = { username: `sbl${stamp.slice(-7)}`, password: 'secret123', displayName: `sblive${stamp.slice(-4)}` };
  let ok = true;
  const shot = async (name) => page.screenshot({ path: path.join(artifacts, `${name}.png`) }).catch(() => {});
  const table = () => page.evaluate(() => window.__sbl.table());

  try {
    // Sixty past Dealer rounds in the mirror, the newest a Tài (2-5-6), and a video ticket whose page is this site's own.
    const results = ['256', '123', '345', '111', '456', '134', '226', '145', '335', '624'];
    psql(`INSERT INTO game.live_round (game_id, session_id, phase, bet_open_at, bet_close_at, time_bet, result_raw, result, result_at, result_recorded_at, dealer_name)
          SELECT ${SICBO_LIVE}, 9000000000000000 + (extract(epoch FROM now()) * 1000)::bigint - 4000000 + g * 60000, 2,
                 now() - interval '70 minutes' + g * interval '1 minute', now() - interval '69 minutes' + g * interval '1 minute', 30,
                 r, jsonb_build_object('result', r), now() - interval '68 minutes' + g * interval '1 minute', now() - interval '68 minutes' + g * interval '1 minute', 'Gol'
            FROM generate_series(0, ${PAST_ROUNDS - 1}) AS g, LATERAL (SELECT (ARRAY['${results.join("','")}'])[1 + ((${PAST_ROUNDS - 1} - g) % ${results.length})] AS r) AS x`);
    const past = Number(psql(`SELECT max(session_id) FROM game.live_round WHERE game_id = ${SICBO_LIVE}`));
    psql(`INSERT INTO game.live_video_token (game_id, provider, stream_name, token, obtained_at, renew_at, expires_at, player_page, player_page_nosound)
          VALUES (${SICBO_LIVE}, 'Nanocosmos', 'XpjSI-gzDej', 'e2e-ticket', now(), now() + interval '1 hour', now() + interval '1 hour', '${origin}/e2e-player.html', NULL)
          ON CONFLICT (game_id) DO UPDATE SET expires_at = EXCLUDED.expires_at, player_page = EXCLUDED.player_page`);
    ok = rec.step('sixty past Dealer rounds and a video ticket are laid', Number(psql(`SELECT count(*) FROM game.live_round WHERE game_id = ${SICBO_LIVE}`)) === PAST_ROUNDS) && ok;

    await page.goto(baseUrl, { waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
    ok = rec.step('the lobby is ready, logged out', await waitFor(page, () => {
      const s = window.__sbl && window.__sbl.lobbyState();
      const popups = window.__sbl && window.__sbl.cls('PopupController');
      return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
    }, null, BOOT_TIMEOUT_MS)) && ok;
    if (!ok) return 1;

    await page.evaluate(() => { const lobby = window.__sbl.lobby(); lobby.btn_register.node.emit('click', lobby.btn_register); });
    ok = rec.step('the register popup opens', await waitFor(page, () => Boolean(window.__sbl.any('RegisterPopup')), null, STEP_TIMEOUT_MS)) && ok;
    if (!ok) return 1;
    await page.evaluate((p) => {
      const r = window.__sbl.any('RegisterPopup');
      r.edtBox_username.string = p.username;
      r.edtBox_password.string = p.password;
      r.edtBox_retype_password.string = p.password;
      r.edtBox_displayname.string = p.displayName;
      r.registerAcc();
    }, player);
    ok = rec.step('signed up: the lobby shows the name and the grant', await waitFor(page, ({ name, grant }) => {
      const s = window.__sbl.lobbyState();
      return s.loggedIn && s.name === name && s.gold === grant;
    }, { name: player.displayName, grant: SIGNUP_GRANT }, STEP_TIMEOUT_MS), await page.evaluate(() => ({ ...window.__sbl.lobbyState(), toast: window.__sbl.toast() }))) && ok;
    if (!ok) return 1;

    await page.evaluate((gid) => window.__sbl.playGame(gid), SICBO_LIVE);
    const opening = await waitUntil(() => rec.game(100)[0], JOIN_TIMEOUT_MS);
    ok = rec.step('Sicbo Live opens from the lobby on the lobby\'s session (patch #46): CONFIG, get-token, then /ws/c5-live tells 100', Boolean(opening)
      && rec.asked('/gw/live/c5/config/c5-sicbo-livestream').length > 0 && rec.asked('/gw/live/sport/').length > 0
      && !rec.requests.some((r) => r.search.includes('loginAccessToken')),
    { frames: rec.frames.slice(0, 4).map((f) => f.frame), asked: rec.requests.filter((r) => !r.pathname.startsWith('/rs/')).slice(0, 20) }) && ok;
    if (!ok) return 1;
    const initial = opening.frame;
    ok = rec.step('100 names the table, the chat room and the player; its history is the sixty rounds, newest first', initial.tableId === '77783'
      && initial.chatRoomId === 'sicbo_77783' && initial.user === player.displayName && initial.history?.length === PAST_ROUNDS
      && initial.history[0].roundNumber === past && initial.history[0].result === '256', { ...initial, history: initial.history?.slice(0, 2) }) && ok;
    ok = rec.step('216 ⇒ 114 (an array) and the chat socket opens on the room 100 named', Boolean(await waitUntil(() => rec.game(114)[0] && rec.chat('BACK_ROOM_DATA')[0], STEP_TIMEOUT_MS)),
      { topTip: rec.game(114).map((f) => f.frame) }) && ok;
    ok = rec.step('the game is on screen: 52 gates, the player\'s name, the balance read from refresh-money at the CONFIG\'s URL (patch #46)', await waitFor(page, ({ name, grant }) => {
      const t = window.__sbl.table();
      return t.open && t.gates.length === 52 && t.name === name && t.money === grant;
    }, { name: player.displayName, grant: SIGNUP_GRANT }, STEP_TIMEOUT_MS) && rec.asked('/api100/gameapi/public/user/refresh-money').length > 0, await table()) && ok;
    ok = rec.step('the video: stream-token gives the ticket, the page plays this site\'s player page', await waitFor(page, () => {
      const t = window.__sbl.table();
      return t.videoLoaded && String(t.video).includes('/e2e-player.html?stream-name=XpjSI-gzDej&jwtoken=e2e-ticket');
    }, null, STEP_TIMEOUT_MS) && rec.asked('/gw/live/c5/stream-token').length === 1, { table: await table(), asked: rec.asked('/gw/live/c5/stream-token') }) && ok;
    await shot('1-table');

    // The round to play: the Dealer's triple of fours.
    const fake = layFakeRound('444', BET_SECONDS, 3);
    const betting = await waitUntil(() => rec.game(101).find((f) => f.frame.state === 'betting' && f.frame.roundNumber > past), JOIN_TIMEOUT_MS);
    ok = rec.step('the fake Dealer round opens ours: 101 betting with its seconds', Boolean(betting) && betting.frame.timer > 20, { betting: betting?.frame, fake }) && ok;
    if (!ok) return 1;
    const session = betting.frame.roundNumber;
    ok = rec.step('the page bets on the round: "#session", betting', await waitFor(page, ({ s, state }) => {
      const t = window.__sbl.table();
      return t.state === state && t.session === `#${s}`;
    }, { s: session, state: BETTING }, STEP_TIMEOUT_MS), await table()) && ok;
    const closesAt = Date.parse(psql(`SELECT to_char(closes_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.MS"Z"') FROM game.live_bet_round WHERE game_id = ${SICBO_LIVE} AND session_id = ${session}`));

    // Through the page's chip panel and gates: 10 000 on Tài, 20 000 on Đôi 4, 10 000 on Tổng 12 and on Mặt 4.
    for (const [chip, gate, total] of [[10_000, 'big', 10_000], [20_000, 's_pair:4', 20_000], [10_000, 'points:12', 10_000], [10_000, 'dice:4', 10_000]]) {
      await page.evaluate(({ chip, gate }) => window.__sbl.chooseChip(chip) && window.__sbl.tap(gate), { chip, gate });
      await waitUntil(() => rec.game(103).find((f) => f.frame.bets?.[gate] === total), STEP_TIMEOUT_MS);
    }

    ok = rec.step('four gates: 103 tells the totals, the gates show them, the balance label is the ledger\'s', await waitFor(page, (grant) => {
      const t = window.__sbl.table();
      // In the gates' order on the board, whatever it is: by name.
      const mine = t.gates.filter((g) => g.mine > 0).map((g) => `${g.name}=${g.mine}`).sort().join(' ');
      return mine === 'big=10000 dice:4=10000 points:12=10000 s_pair:4=20000' && t.money === grant - 50_000;
    }, SIGNUP_GRANT, STEP_TIMEOUT_MS) && balanceOf(player.username) === SIGNUP_GRANT - 50_000, { table: await table(), ledger: balanceOf(player.username) }) && ok;
    await page.evaluate(() => window.__sbl.chooseChip(10_000) && window.__sbl.tap('small'));
    ok = rec.step('Xỉu beside Tài is refused (Q6): the page says so, nothing moves', await waitFor(page, () => window.__sbl.table().notice === 'Không thể cược hai cửa đối nhau trong một ván!', null, STEP_TIMEOUT_MS)
      && balanceOf(player.username) === SIGNUP_GRANT - 50_000, await table()) && ok;
    if (!VIRTUAL) {
      ok = rec.step('the table\'s money (101) is our player\'s, one player', Boolean(await waitUntil(() => rec.game(101).find((f) => f.frame.roundNumber === session
        && f.frame.tableBets?.big === 10_000 && f.frame.tableBets?.['s_pair:4'] === 20_000 && f.frame.qbPlayerCount === 1), STEP_TIMEOUT_MS)), rec.game(101).slice(-2).map((f) => f.frame)) && ok;
    }
    await shot('2-bets');

    // Our chat: the room had no line yet — the first one is drawn (patch #46).
    await page.evaluate(() => window.__sbl.say('Bão đi ae'));
    ok = rec.step('a chat line in a room with no history is drawn (patch #46)', Boolean(await waitUntil(() => rec.chat('BACK_MESSAGE').find((f) => f.frame.body?.message === 'Bão đi ae'), STEP_TIMEOUT_MS))
      && await waitFor(page, (name) => window.__sbl.shownChat().some((line) => line.endsWith(`${name}: Bão đi ae`)), player.displayName, STEP_TIMEOUT_MS),
    await page.evaluate(() => window.__sbl.shownChat())) && ok;

    // A tip of 10 000: real coins, the room told, the label follows. Live polish #1 (538f4704): the tip names the round's dealer,
    // "<amount>-<dealer>" (the fake Dealer's "Fake"); the page's chat item shows "đã tip <dealer>".
    const dealer = betting.frame.dealerName;
    await page.evaluate(() => window.__sbl.tip(10_000));
    const tipped = await waitUntil(() => rec.chat('BACK_USER_EVENT').find((f) => f.frame.body?.type === 'DEALER_TIPS' && f.frame.body?.message === `10000-${dealer}`), STEP_TIMEOUT_MS);
    ok = rec.step('a tip of 10,000: the ledger moved it, the room is told DEALER_TIPS naming the round\'s dealer, the balance label follows', Boolean(dealer) && Boolean(tipped)
      && tipped.frame.body.senderFullName === player.displayName && balanceOf(player.username) === SIGNUP_GRANT - 60_000
      && await waitFor(page, (want) => window.__sbl.table().money === want, SIGNUP_GRANT - 60_000, STEP_TIMEOUT_MS),
    { tipped: tipped?.frame, ledger: balanceOf(player.username), table: await table() }) && ok;
    await shot('3-chat-tip');

    // The tab hidden and shown mid-round (patch #47): the video kept, no new ticket, no black screen; the reconnect's 100 gives the bets back.
    const videoBefore = (await table()).video;
    const openings = rec.game(100).length;
    await page.evaluate(() => window.__sbl.hide());
    await sleep(1_500);
    await page.evaluate(() => window.__sbl.show());
    const back = await waitUntil(() => rec.game(100)[openings], STEP_TIMEOUT_MS);
    ok = rec.step('back to the tab mid-round: a new 100 with the player\'s own bets, the same video, no new ticket, no loading view', Boolean(back)
      && back.frame.userBets?.big === 10_000 && back.frame.userBets?.['s_pair:4'] === 20_000
      && await waitFor(page, ({ video }) => {
        const t = window.__sbl.table();
        return t.video === video && t.videoLoaded && !t.loading && t.gates.find((g) => g.name === 's_pair:4')?.mine === 20_000;
      }, { video: videoBefore }, STEP_TIMEOUT_MS) && rec.asked('/gw/live/c5/stream-token').length === 1,
    { back: back?.frame?.userBets, table: await table(), tickets: rec.asked('/gw/live/c5/stream-token').length }) && ok;
    // The reconnect opens the chat anew and the room sends its whole history: it replaces the box (patch #46) — the player's line and tip once
    // each, not drawn again over what the box showed.
    // Still so 1.5 s later: the history may be drawn a frame after its frame is seen here.
    const shownOnce = ({ name, dealer }) => {
      const lines = window.__sbl.shownChat();
      return lines.filter((line) => line.endsWith(`${name}: Bão đi ae`)).length === 1
        && lines.filter((line) => line.includes(name) && line.includes(`đã tip ${dealer}`)).length === 1;
    };
    const who = { name: player.displayName, dealer };
    const historyOnce = Boolean(await waitUntil(() => rec.chat('BACK_ROOM_DATA').length >= 2, STEP_TIMEOUT_MS))
      && await waitFor(page, shownOnce, who, STEP_TIMEOUT_MS)
      && (await page.waitForTimeout(1_500), await page.evaluate(shownOnce, who));
    ok = rec.step("the chat after the reconnect: the room's history replaces the box, the player's line and tip shown once each (patch #46)",
      historyOnce, await page.evaluate(() => window.__sbl.shownChat())) && ok;

    const stopped = await waitFor(page, (locked) => window.__sbl.table().state === locked, LOCKED, (BET_SECONDS + 10) * 1_000);
    const stoppedAt = Date.now();
    ok = rec.step('the page stops betting no later than our close (and less than two seconds before)', stopped && stoppedAt <= closesAt + 500 && closesAt - stoppedAt < 2_000,
      { stoppedAt: new Date(stoppedAt).toISOString(), closesAt: new Date(closesAt).toISOString(), aheadMs: closesAt - stoppedAt, notice: (await table()).notice }) && ok;

    const finished = await waitUntil(() => rec.game(104).find((f) => f.frame.result === '444'), RESULT_TIMEOUT_MS);
    ok = rec.step('104: the triple wins Đôi 4, Mặt 4, Tổng 12 (and the triples), Tài lost — the player\'s wins with their stakes', finished
      && JSON.stringify([...finished.frame.win_options].sort()) === JSON.stringify(['dice:4', 'points:12', 's_pair:4', 's_triple:4', 'triple'])
      && finished.frame.win?.['s_pair:4'] === 180_000 && finished.frame.win?.['dice:4'] === 40_000 && finished.frame.win?.['points:12'] === 70_000
      && Object.keys(finished.frame.win).length === 3, { finished: finished?.frame, fakes: rec.fakes.map(({ done, ...f }) => f) }) && ok;
    const expected = SIGNUP_GRANT - 60_000 + 290_000;
    ok = rec.step('the page shows +290,000, lights exactly the winning gates, and its balance label is the ledger\'s', await waitFor(page, (want) => {
      const t = window.__sbl.table();
      const lit = t.gates.filter((g) => g.lit).map((g) => g.name).sort().join(',');
      return window.__sbl.digits(t.won) === 290_000 && t.money === want && lit === 'dice:4,points:12,s_pair:4,s_triple:4,triple';
    }, expected, STEP_TIMEOUT_MS) && balanceOf(player.username) === expected, { table: await table(), ledger: balanceOf(player.username) }) && ok;
    ok = rec.step('then "starting", as the Dealer\'s table does', Boolean(await waitUntil(() => {
      const at = rec.frames.findIndex((f) => f === finished);
      return rec.frames.slice(at).find((f) => f.socket === 'game' && f.frame?.code === 101 && f.frame.state === 'starting');
    }, STEP_TIMEOUT_MS))) && ok;
    await shot('4-result');

    await page.evaluate(() => window.__sbl.askHistory());
    const history = await waitUntil(() => rec.game(116).at(-1), STEP_TIMEOUT_MS);
    const played = history?.frame.rounds?.data?.find((r) => r.roundNumber === session);
    const lines = (played?.bets ?? []).map((bet) => `${bet.betOption}:${bet.betAmount}:${bet.winAmount}`).sort();
    ok = rec.step('the bet history (116): the round CONCLUDED on 444, each gate with what it brought back', played?.roundStatus === 'CONCLUDED' && played?.roundResult === '444'
      && lines.join(' ') === 'big:10000:0 dice:4:10000:40000 points:12:10000:70000 s_pair:4:20000:180000', { played, lines }) && ok;

    const rankingAsked = rec.asked('/api100/gameapi/public/ranking').length;
    const rankingAnswer = page.waitForResponse((r) => r.url().includes('/api100/gameapi/public/ranking?gameId=322'), { timeout: STEP_TIMEOUT_MS }).catch(() => null);
    await page.evaluate(() => window.__sbl.askRanking());
    const ranking = await rankingAnswer;
    const rows = ranking ? (await ranking.json()).data : null;
    ok = rec.step('the win ranking at the CONFIG\'s URL (patch #46) lists the player\'s day, +240,000', rec.asked('/api100/gameapi/public/ranking').length === rankingAsked + 1
      && Array.isArray(rows) && rows.some((row) => row.displayName === player.displayName && row.total === 240_000), rows) && ok;
    await fake.done;

    // A tab hidden over two minutes (patch #47): the video is freed, and a new ticket loads it anew.
    await page.evaluate(() => window.__sbl.hide());
    await sleep(500);
    await page.evaluate(() => window.__sbl.show(121_000));
    ok = rec.step('back after more than two minutes: the video is loaded anew (a second ticket)', Boolean(await waitUntil(() => rec.asked('/gw/live/c5/stream-token').length === 2, STEP_TIMEOUT_MS))
      && await waitFor(page, () => window.__sbl.table().videoLoaded, null, STEP_TIMEOUT_MS), { tickets: rec.asked('/gw/live/c5/stream-token').length, table: await table() }) && ok;

    // A round refunded by the operator: the page says so and reads the refunded balance (Q9).
    const refundRound = layFakeRound('123', 25, 20);
    const third = await waitUntil(() => rec.game(101).find((f) => f.frame.state === 'betting' && f.frame.roundNumber > session), JOIN_TIMEOUT_MS);
    if (third) {
      await waitFor(page, ({ s, state }) => { const t = window.__sbl.table(); return t.state === state && t.session === `#${s}`; }, { s: third.frame.roundNumber, state: BETTING }, STEP_TIMEOUT_MS);
      await page.evaluate(() => window.__sbl.chooseChip(10_000) && window.__sbl.tap('odd'));
      await waitUntil(() => rec.game(103).find((f) => f.frame.bets?.odd === 10_000), STEP_TIMEOUT_MS);
      await waitFor(page, (locked) => window.__sbl.table().state === locked, LOCKED, 40_000);
      await waitUntil(() => psql(`SELECT status FROM game.live_bet_round WHERE game_id = ${SICBO_LIVE} AND session_id = ${third.frame.roundNumber}`) === '2', STEP_TIMEOUT_MS, 500);
      const roundId = psql(`SELECT id FROM game.live_bet_round WHERE game_id = ${SICBO_LIVE} AND session_id = ${third.frame.roundNumber}`);
      const voided = worker(['live-void', '--round', roundId, '--by', 'e2e', '--note', 'the e2e refunds a round']);
      await voided.done;
    }

    ok = rec.step('a refunded round: "Ván #N đã bị huỷ, tiền cược đã được hoàn", the balance back', Boolean(third)
      && Boolean(await waitUntil(() => rec.game(406).find((f) => f.frame.message === `Ván #${third.frame.roundNumber} đã bị huỷ, tiền cược đã được hoàn`), STEP_TIMEOUT_MS))
      && await waitFor(page, (want) => window.__sbl.table().money === want, expected, STEP_TIMEOUT_MS) && balanceOf(player.username) === expected,
    { third: third?.frame, ledger: balanceOf(player.username), table: await table(), fakes: rec.fakes.map(({ done, ...f }) => f).slice(-2) }) && ok;
    await shot('5-refunded');
    await refundRound.done;
    ok = rec.step('its result, when it comes, wins nothing (104 win {})', Boolean(third)
      && Boolean(await waitUntil(() => rec.game(104).find((f) => f.frame.result === '123' && Object.keys(f.frame.win ?? {}).length === 0), STEP_TIMEOUT_MS))) && ok;

    const notJson = rec.frames.filter((f) => f.frame?.notJson);
    ok = rec.step('every frame of both sockets is JSON', notJson.length === 0 && rec.frames.length > 20, { frames: rec.frames.length, notJson: notJson.length }) && ok;
    ok = rec.step('no page error', rec.pageErrors.length === 0, rec.pageErrors.slice(0, 10)) && ok;
    ok = rec.step('no request off the site', rec.foreign.length === 0, rec.foreign.slice(0, 10)) && ok;
    return ok ? 0 : 1;
  } catch (error) {
    rec.step('the flow ran to its end', false, { error: `${error.name}: ${error.message}`.slice(0, 500) });
    return 1;
  } finally {
    await fs.writeFile(path.join(artifacts, 'sicbolive-flow.json'), JSON.stringify({ ...rec, fakes: rec.fakes.map(({ done, ...f }) => f) }, null, 1));
    await browser.close();
  }
}

process.exit(await main());
