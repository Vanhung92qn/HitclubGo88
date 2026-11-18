#!/usr/bin/env node
// Baccarat Long Bảo (gid 328, the C5 page c5_baccaratlongbao) on the REAL client, on this machine (docs/THIET-KE-BACCARAT-LONG-BAO.md §9, G4):
// run by e2e/baccaratlongbao-local.mjs. Sixty past Dealer rounds are laid in the mirror first (real results of table 77779), and a video ticket
// whose player page is this site's own (no upstream here). Then one player boots the client, signs up through the lobby, opens Baccarat Long
// Bảo from the lobby (patch #52: the lobby's session is the page's login) and plays:
//   * CONFIG from /gw/live/c5/config/c5_baccaratlongbao (its own keys, the ratios paid); the game socket /ws/c5-live tells 100 (the table, the
//     chat room, the fifty newest results); 216 ⇒ 114 opens the chat; stream-token gives the video, played on the page it names (patch #52);
//   * chips through the page's own panel on Cái, Cái Long Bảo, Đôi Hoàn Hảo and Hoà; each 103 answered, the balance label read from
//     refresh-money at the CONFIG's sub_api_domain is the ledger's; no lightning shown;
//   * a chat line drawn although the room had no history (patch #52); a tip of 10 000 names the round's dealer;
//   * the tab hidden and shown mid-round (patch #52): no new stream ticket, the video kept, the reconnect's 100 gives the page its bets back,
//     the chat's history replaces the box (each line once);
//   * "Ngưng Đặt Cược!" no later than our close; the Dealer's Banker by six on a perfect pair: 104 lists the upstream's entries, wins Cái
//     39 000, Cái Long Bảo 50 000, Đôi Hoàn Hảo 250 000, Hoà lost; the page shows +339,000 and its balance label is the ledger's;
//   * the bet history (106), the win ranking at the CONFIG's sub_api_domain lists the player's day (+289,000);
//   * a tab hidden over two minutes: the video is freed and loaded anew; a round refunded by the operator, bet with the page's X2 (the last
//     result's bets doubled in one command): 104 win {}, the balance back;
//   * a Dealer result whose cards contradict it, bet with the page's rebet: refunded by the core, never shown, and the next round opens on a
//     cleared table;
//   * a tie (not natural) bet on the five gates left — Con, Con Đôi, Cái Đôi, Đôi Bất Kỳ, Con Long Bảo — and Cái: Con and Cái refunded, the
//     rest lost, the balance label the ledger's (every gate of the nine bet through the page's chips once);
//   * no page error, every frame JSON, no request off the site.
//
// Environment:
//   BASE_URL, E2E_PG, E2E_PSQL, E2E_WORKER_DLL, E2E_WORKER_ENV, E2E_VIRTUAL   set by e2e/baccaratlongbao-local.mjs
//   E2E_ARTIFACTS_DIR   where to write the artifacts
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawn } from 'node:child_process';
import { spawnSync } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const SIGNUP_GRANT = Number(process.env.E2E_SIGNUP_GRANT ?? 10_000_000);
const LONG_BAO = 328;
const BOOT_TIMEOUT_MS = 90_000;
const STEP_TIMEOUT_MS = 20_000;
const JOIN_TIMEOUT_MS = 90_000;
// The fake Dealer round's betting time, the real table's (its 101 'betting' counts 30 → 1, docs/HOP-DONG-BACCARAT-LONG-BAO.md §4): ours closes
// 3 s before it, so the page's timer never reaches 30 — where the page clears its board (resetUI), and with it the bets its rebet keeps.
const BET_SECONDS = 30;
const RESULT_TIMEOUT_MS = 90_000;
const PAST_ROUNDS = 60;
const VIRTUAL = process.env.E2E_VIRTUAL === '1';
const BETTING = 1;                          // C5BCRLLB_GameState (r001/C5BCRLLB_Define.ts:65-72)
const LOCKED = 2;
const SHOW_RESULTS = 3;
const GROUP = '7d6aab0a-8306-4449-9b81-276d8ed046dd';
// The Dealer's round to play: Player 10-K draws a 10 (0); the Banker's 3-3 of hearts (6) stands: the Banker by six on a perfect pair.
const BANKER_BY_SIX = 's1v10-s4v13-s3v10|s2v3-s2v3|banker::1.95-banker_dragon:dragon_6:5-banker_pair::12-either_pair::6-perfect_pair:1_pair:25';
// The round the operator refunds: a Player natural win.
const PLAYER_WINS = 's2v13-s3v8|s1v6-s1v8|player::2-player_dragon:natural_win:2';
// The Dealer's result whose cards say the Banker won while it says the Player: no result of this game.
const CONTRADICTION = 's4v12-s3v5-s1v12|s4v8-s2v8|player::2-banker_pair::12-either_pair::6';
// A tie of table 77779 (the capture of 2026-11-17), not natural: Player 5-7 (2) draws a J, Banker 2-10 (2) draws a Q — two all, no pair.
const TIE = 's1v5-s1v7-s1v11|s3v2-s4v10-s4v12|tie::9';
// The bets the round's result showed (Cái 20 000, Cái Long Bảo, Đôi Hoàn Hảo, Hoà 10 000 each), doubled by X2 and laid again by the rebet.
const DOUBLED = { banker: 40_000, banker_dragon: 20_000, perfect_pair: 20_000, tie: 20_000 };
const sameBets = (bets, want) => Boolean(bets) && Object.keys(want).every((gate) => bets[gate] === want[gate])
  && Object.entries(bets).every(([gate, amount]) => amount === 0 || want[gate] === amount);

const baseUrl = process.env.BASE_URL;
const artifacts = process.env.E2E_ARTIFACTS_DIR;
if (!baseUrl || !artifacts || !process.env.E2E_PG || !process.env.E2E_WORKER_DLL || !process.env.E2E_WORKER_ENV) {
  console.error('BASE_URL, E2E_ARTIFACTS_DIR, E2E_PG, E2E_WORKER_DLL and E2E_WORKER_ENV are required (run e2e/baccaratlongbao-local.mjs)');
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
  worker(['live-fake-round', String(LONG_BAO), '--result', result, '--bet-seconds', String(betSeconds), '--reveal-after', String(revealAfter)]);

// Runs in the page before any of its scripts: the client's own objects, found by their registered class names.
function pageHelpers() {
  window.__lgb = {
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
    gc() { const c = this.cls('C5BaccaratLiveLongBaoController'); return c && c.getInstance ? c.getInstance() : null; },
    table() {
      const g = this.gc();
      if (!g || !g.betButtons || g.betButtons.length === 0) return { open: false };
      return {
        open: true,
        state: g.gameState,
        session: g.lbl_sessionID ? g.lbl_sessionID.string : null,
        name: g.lbl_displayname ? g.lbl_displayname.string : null,
        money: g.lbl_money ? this.digits(g.lbl_money.string) : null,
        players: g.lbl_user_amount ? g.lbl_user_amount.string : null,
        notice: g.notiView_node && g.notiView_node.node.active ? g.lbl_notiView.string : null,
        won: g.result_node && g.result_node.node.active ? g.refundMoney.string : null,
        video: g.webView ? g.webView.url : null,
        videoLoaded: g.isLoadedWebView,
        multiplied: g.isMul,
        ratios: (g.lbl_ratios_tie || []).map((l) => l.string).concat((g.lbl_ratios_banker_pair || []).map((l) => l.string)),
        gates: g.betButtons.map((b) => ({ name: b.getName(), mine: b.getCurrentBet(), all: b.getTotalBet() })),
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
    // The page's rebet (times 1) or X2 (times 2) button, as a tap does: only while the page has it on.
    rebet(times) {
      const g = this.gc();
      const button = times === 2 ? g.btn_rebetX2 : g.btn_rebet;
      if (!button || !button.interactable) return false;
      button.node.emit('click', button);
      return true;
    },
    rebetOn() { const g = this.gc(); return Boolean(g.btn_rebet && g.btn_rebet.interactable && g.btn_rebetX2 && g.btn_rebetX2.interactable); },
    say(text) {
      const chat = this.cls('C5BCLLBChatController').getInstance();
      chat.chatEditBox.string = text;
      chat.onChatBtnClick();
      return true;
    },
    // What the chat box shows, top to bottom on screen: a line's "name: words", a notice's pieces joined.
    shownChat() {
      const view = this.any('C5BCLLBChatView');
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
  const player = { username: `lgb${stamp.slice(-7)}`, password: 'secret123', displayName: `lgbshow${stamp.slice(-4)}` };
  let ok = true;
  const shot = async (name) => page.screenshot({ path: path.join(artifacts, `${name}.png`) }).catch(() => {});
  const table = () => page.evaluate(() => window.__lgb.table());

  try {
    // Sixty past Dealer rounds in the mirror (real results of table 77779, the capture of 2026-11-17, two with their lightning), the newest a
    // Banker win, and a video ticket whose page is this site's own.
    const results = [
      's4v12-s3v5-s1v12|s4v8-s2v8|banker::1.95-banker_pair::12-either_pair::6',
      's1v11-s3v11-s4v11|s1v13-s3v3-s4v6|banker::1.95-banker_dragon:dragon_9:31-player_pair::12-either_pair::6',
      's4v13-s4v2-s2v2|s2v7-s4v4-s4v5|banker::1.95',
      's1v5-s1v7-s1v11|s3v2-s4v10-s4v12|tie::9',
      's2v8-s2v6-s2v5|s2v13-s2v11-s4v10|player::2-player_dragon:dragon_9:31',
      's2v9-s1v7|s3v10-s3v9|banker::1.95-banker_dragon:natural_win:2',
      's2v13-s3v8|s1v6-s1v8|player::2-player_dragon:natural_win:2',
      's1v12-s3v12-s1v1|s2v12-s2v2-s4v12|banker::1.95-player_pair::12-either_pair::15',
    ];
    psql(`INSERT INTO game.live_round (game_id, session_id, phase, bet_open_at, bet_close_at, time_bet, result_raw, result, result_at, result_recorded_at, dealer_name)
          SELECT ${LONG_BAO}, 9000000000000000 + (extract(epoch FROM now()) * 1000)::bigint - 4000000 + g * 60000, 2,
                 now() - interval '70 minutes' + g * interval '1 minute', now() - interval '69 minutes' + g * interval '1 minute', 30,
                 r, jsonb_build_object('result', r), now() - interval '68 minutes' + g * interval '1 minute', now() - interval '68 minutes' + g * interval '1 minute', 'JUJUBE'
            FROM generate_series(0, ${PAST_ROUNDS - 1}) AS g, LATERAL (SELECT (ARRAY['${results.join("','")}'])[1 + ((${PAST_ROUNDS - 1} - g) % ${results.length})] AS r) AS x`);
    const past = Number(psql(`SELECT max(session_id) FROM game.live_round WHERE game_id = ${LONG_BAO}`));
    psql(`INSERT INTO game.live_video_token (game_id, provider, stream_name, token, obtained_at, renew_at, expires_at, player_page, player_page_nosound)
          VALUES (${LONG_BAO}, 'Nanocosmos', 'XpjSI-Tct8l', 'e2e-ticket', now(), now() + interval '1 hour', now() + interval '1 hour', '${origin}/e2e-player.html', NULL)
          ON CONFLICT (game_id) DO UPDATE SET expires_at = EXCLUDED.expires_at, player_page = EXCLUDED.player_page`);
    ok = rec.step('sixty past Dealer rounds and a video ticket are laid', Number(psql(`SELECT count(*) FROM game.live_round WHERE game_id = ${LONG_BAO}`)) === PAST_ROUNDS) && ok;

    await page.goto(baseUrl, { waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
    ok = rec.step('the lobby is ready, logged out', await waitFor(page, () => {
      const s = window.__lgb && window.__lgb.lobbyState();
      const popups = window.__lgb && window.__lgb.cls('PopupController');
      return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
    }, null, BOOT_TIMEOUT_MS)) && ok;
    if (!ok) return 1;

    await page.evaluate(() => { const lobby = window.__lgb.lobby(); lobby.btn_register.node.emit('click', lobby.btn_register); });
    ok = rec.step('the register popup opens', await waitFor(page, () => Boolean(window.__lgb.any('RegisterPopup')), null, STEP_TIMEOUT_MS)) && ok;
    if (!ok) return 1;
    await page.evaluate((p) => {
      const r = window.__lgb.any('RegisterPopup');
      r.edtBox_username.string = p.username;
      r.edtBox_password.string = p.password;
      r.edtBox_retype_password.string = p.password;
      r.edtBox_displayname.string = p.displayName;
      r.registerAcc();
    }, player);
    ok = rec.step('signed up: the lobby shows the name and the grant', await waitFor(page, ({ name, grant }) => {
      const s = window.__lgb.lobbyState();
      return s.loggedIn && s.name === name && s.gold === grant;
    }, { name: player.displayName, grant: SIGNUP_GRANT }, STEP_TIMEOUT_MS), await page.evaluate(() => ({ ...window.__lgb.lobbyState(), toast: window.__lgb.toast() }))) && ok;
    if (!ok) return 1;

    await page.evaluate((gid) => window.__lgb.playGame(gid), LONG_BAO);
    const opening = await waitUntil(() => rec.game(100)[0], JOIN_TIMEOUT_MS);
    ok = rec.step('Baccarat Long Bảo opens from the lobby on the lobby\'s session (patch #52): CONFIG, get-token, then /ws/c5-live tells 100', Boolean(opening)
      && rec.asked('/gw/live/c5/config/c5_baccaratlongbao').length > 0 && rec.asked('/gw/live/sport/').length > 0
      && !rec.requests.some((r) => r.search.includes('loginAccessToken')),
    { frames: rec.frames.slice(0, 4).map((f) => f.frame), asked: rec.requests.filter((r) => !r.pathname.startsWith('/rs/')).slice(0, 20) }) && ok;
    if (!ok) return 1;
    const initial = opening.frame;
    ok = rec.step('100 names the table, the chat room and the player; its history is the fifty newest results, newest first', initial.tableId === '77779'
      && initial.chatRoomId === 'baccarat_77779' && initial.user === player.displayName && initial.history?.length === 50
      && initial.history[0].roundNumber === past && initial.history[0].result === results[0],
    { ...initial, history: initial.history?.slice(0, 2) }) && ok;
    ok = rec.step('216 ⇒ 114 (an array) and the chat socket opens on the room 100 named', Boolean(await waitUntil(() => rec.game(114)[0] && rec.chat('BACK_ROOM_DATA')[0], STEP_TIMEOUT_MS)),
      { topTip: rec.game(114).map((f) => f.frame) }) && ok;
    ok = rec.step('the game is on screen: 9 gates, the player\'s name, the balance from refresh-money, the ratios paid (Hoà 1:9, đôi 1:12 — not the bundle\'s 10/13)', await waitFor(page, ({ name, grant }) => {
      const t = window.__lgb.table();
      return t.open && t.gates.length === 9 && t.name === name && t.money === grant && t.ratios.includes('1:9') && t.ratios.includes('1:12') && !t.ratios.includes('1:10');
    }, { name: player.displayName, grant: SIGNUP_GRANT }, STEP_TIMEOUT_MS) && rec.asked('/api100/gameapi/public/user/refresh-money').length > 0, await table()) && ok;
    ok = rec.step('the video (patch #52): stream-token gives the ticket, the page plays the page it names with its groupID', await waitFor(page, (group) => {
      const t = window.__lgb.table();
      return t.videoLoaded && String(t.video).includes(`/e2e-player.html?stream-name=XpjSI-Tct8l&jwtoken=e2e-ticket&groupID=${group}`);
    }, GROUP, STEP_TIMEOUT_MS) && rec.asked('/gw/live/c5/stream-token').length === 1, { table: await table(), asked: rec.asked('/gw/live/c5/stream-token') }) && ok;
    await shot('1-table');

    // The round to play: the Banker by six on a perfect pair.
    const fake = layFakeRound(BANKER_BY_SIX, BET_SECONDS, 3);
    const betting = await waitUntil(() => rec.game(101).find((f) => f.frame.state === 'betting' && f.frame.roundNumber > past), JOIN_TIMEOUT_MS);
    ok = rec.step('the fake Dealer round opens ours: 101 betting with its seconds, no lightning, empty card strings', Boolean(betting) && betting.frame.timer > 20
      && JSON.stringify(betting.frame.multipliers) === '{}' && betting.frame.playerCards === '' && betting.frame.bankerCards === '', { betting: betting?.frame, fake }) && ok;
    if (!ok) return 1;
    const session = betting.frame.roundNumber;
    ok = rec.step('the page bets on the round: "#session", betting', await waitFor(page, ({ s, state }) => {
      const t = window.__lgb.table();
      return t.state === state && t.session === `#${s}`;
    }, { s: session, state: BETTING }, STEP_TIMEOUT_MS), await table()) && ok;
    const closesAt = Date.parse(psql(`SELECT to_char(closes_at AT TIME ZONE 'UTC', 'YYYY-MM-DD"T"HH24:MI:SS.MS"Z"') FROM game.live_bet_round WHERE game_id = ${LONG_BAO} AND session_id = ${session}`));

    // Through the page's chip panel and gates: 20 000 on Cái, 10 000 on Cái Long Bảo, on Đôi Hoàn Hảo and on Hoà.
    for (const [chip, gate, total] of [[20_000, 'banker', 20_000], [10_000, 'banker_dragon', 10_000], [10_000, 'perfect_pair', 10_000], [10_000, 'tie', 10_000]]) {
      await page.evaluate(({ chip, gate }) => window.__lgb.chooseChip(chip) && window.__lgb.tap(gate), { chip, gate });
      await waitUntil(() => rec.game(103).find((f) => f.frame.bets?.[gate] === total), STEP_TIMEOUT_MS);
    }

    ok = rec.step('four gates: 103 tells the totals, the gates show them, the balance label is the ledger\'s', await waitFor(page, (grant) => {
      const t = window.__lgb.table();
      const mine = t.gates.filter((g) => g.mine > 0).map((g) => `${g.name}=${g.mine}`).sort().join(' ');
      return mine === 'banker=20000 banker_dragon=10000 perfect_pair=10000 tie=10000' && t.money === grant - 50_000;
    }, SIGNUP_GRANT, STEP_TIMEOUT_MS) && balanceOf(player.username) === SIGNUP_GRANT - 50_000, { table: await table(), ledger: balanceOf(player.username) }) && ok;
    if (!VIRTUAL) {
      ok = rec.step('the table\'s money (101) is our player\'s, one player', Boolean(await waitUntil(() => rec.game(101).find((f) => f.frame.roundNumber === session
        && f.frame.tableBets?.banker === 20_000 && f.frame.tableBets?.banker_dragon === 10_000 && f.frame.tableBets?.perfect_pair === 10_000 && f.frame.players === 1), STEP_TIMEOUT_MS)),
      rec.game(101).slice(-2).map((f) => f.frame)) && ok;
    } else {
      ok = rec.step('the guests stand at the table: our round shows other players and money beyond ours (display only)', Boolean(await waitUntil(() => rec.game(101).find((f) => f.frame.roundNumber === session
        && f.frame.players > 1 && Object.entries(f.frame.tableBets ?? {}).some(([gate, amount]) => amount > ({ banker: 20_000, banker_dragon: 10_000, perfect_pair: 10_000, tie: 10_000 }[gate] ?? 0))), STEP_TIMEOUT_MS)),
      rec.game(101).slice(-2).map((f) => f.frame)) && ok;
    }
    await shot('2-bets');

    // Our chat: the room had no line yet — the first one is drawn (patch #52); a line of 50 characters the page itself refuses.
    await page.evaluate(() => window.__lgb.say('Long Bảo Cái về'));
    ok = rec.step('a chat line in a room with no history is drawn (patch #52)', Boolean(await waitUntil(() => rec.chat('BACK_MESSAGE').find((f) => f.frame.body?.message === 'Long Bảo Cái về'), STEP_TIMEOUT_MS))
      && await waitFor(page, (name) => window.__lgb.shownChat().some((line) => line.endsWith(`${name}: Long Bảo Cái về`)), player.displayName, STEP_TIMEOUT_MS),
    await page.evaluate(() => window.__lgb.shownChat())) && ok;

    // A tip of 10 000: real coins, the room told naming the round's dealer ("<amount>-<dealer>"), the label follows.
    const dealer = betting.frame.dealerName;
    await page.evaluate(() => window.__lgb.tip(10_000));
    const tipped = await waitUntil(() => rec.chat('BACK_USER_EVENT').find((f) => f.frame.body?.type === 'DEALER_TIPS' && f.frame.body?.message === `10000-${dealer}`
      && f.frame.body?.senderFullName === player.displayName), STEP_TIMEOUT_MS);
    ok = rec.step('a tip of 10,000: the ledger moved it, the room is told DEALER_TIPS naming the dealer, the balance label follows', Boolean(dealer) && Boolean(tipped)
      && balanceOf(player.username) === SIGNUP_GRANT - 60_000
      && await waitFor(page, (want) => window.__lgb.table().money === want, SIGNUP_GRANT - 60_000, STEP_TIMEOUT_MS),
    { dealer, tipped: tipped?.frame, ledger: balanceOf(player.username), table: await table() }) && ok;
    await shot('3-chat-tip');

    // The tab hidden and shown mid-round (patch #52): the video kept, no new ticket; the reconnect's 100 gives the bets back.
    const videoBefore = (await table()).video;
    const openings = rec.game(100).length;
    await page.evaluate(() => window.__lgb.hide());
    await sleep(1_500);
    await page.evaluate(() => window.__lgb.show());
    const back = await waitUntil(() => rec.game(100)[openings], STEP_TIMEOUT_MS);
    ok = rec.step('back to the tab mid-round: a new 100 with the player\'s own bets, the same video, no new ticket', Boolean(back)
      && back.frame.userBets?.banker === 20_000 && back.frame.userBets?.banker_dragon === 10_000 && back.frame.userBets?.perfect_pair === 10_000
      && await waitFor(page, ({ video }) => {
        const t = window.__lgb.table();
        return t.video === video && t.videoLoaded && t.gates.find((g) => g.name === 'banker')?.mine === 20_000;
      }, { video: videoBefore }, STEP_TIMEOUT_MS) && rec.asked('/gw/live/c5/stream-token').length === 1,
    { back: back?.frame?.userBets, table: await table(), tickets: rec.asked('/gw/live/c5/stream-token').length }) && ok;
    ok = rec.step("the chat after the reconnect: the room's history replaces the box, the player's line and tip shown once each (patch #52)",
      Boolean(await waitUntil(() => rec.chat('BACK_ROOM_DATA').length >= 2, STEP_TIMEOUT_MS)) && await waitFor(page, ({ name, dealer }) => {
        const lines = window.__lgb.shownChat();
        // A tip's line shortens the name as the page does (C5BCLLB_ChatItemView.ts:86): with a rank symbol (the day's top tippers) past 7
        // characters to 3 + "..." + 3, without one past 10 to 5 + "..." + 3.
        const shown = [name, `${name.slice(0, 3)}...${name.slice(-3)}`, `${name.slice(0, 5)}...${name.slice(-3)}`];
        return lines.filter((line) => line.endsWith(`${name}: Long Bảo Cái về`)).length === 1
          && lines.filter((line) => shown.some((n) => line.includes(`|${n}|`) || line.includes(name)) && line.includes(`đã tip ${dealer}`)).length === 1;
      }, { name: player.displayName, dealer }, STEP_TIMEOUT_MS), await page.evaluate(() => window.__lgb.shownChat())) && ok;

    const stopped = await waitFor(page, (locked) => window.__lgb.table().state === locked, LOCKED, (BET_SECONDS + 10) * 1_000);
    const stoppedAt = Date.now();
    ok = rec.step('the page stops betting no later than our close (and less than two seconds before)', stopped && stoppedAt <= closesAt + 500 && closesAt - stoppedAt < 2_000,
      { stoppedAt: new Date(stoppedAt).toISOString(), closesAt: new Date(closesAt).toISOString(), aheadMs: closesAt - stoppedAt, notice: (await table()).notice }) && ok;

    const finished = await waitUntil(() => rec.game(104).find((f) => f.frame.result === BANKER_BY_SIX), RESULT_TIMEOUT_MS);
    ok = rec.step('104: the upstream\'s entries, Cái, Cái Long Bảo by six and Đôi Hoàn Hảo win with their stakes, Hoà lost', finished
      && JSON.stringify(finished.frame.win_options) === JSON.stringify(['banker', 'banker_dragon:dragon_6', 'banker_pair', 'either_pair', 'perfect_pair:1_pair'])
      && finished.frame.win?.banker === 39_000 && finished.frame.win?.banker_dragon === 50_000 && finished.frame.win?.perfect_pair === 250_000
      && Object.keys(finished.frame.win).length === 3, { finished: finished?.frame, fakes: rec.fakes.map(({ done, ...f }) => f) }) && ok;
    const expected = SIGNUP_GRANT - 60_000 + 339_000;
    ok = rec.step('the page shows +339,000, the result state, its balance label the ledger\'s; no lightning was ever shown', await waitFor(page, ({ want, shown }) => {
      const t = window.__lgb.table();
      return window.__lgb.digits(t.won) === 339_000 && t.money === want && t.state === shown && !t.multiplied;
    }, { want: expected, shown: SHOW_RESULTS }, STEP_TIMEOUT_MS) && balanceOf(player.username) === expected, { table: await table(), ledger: balanceOf(player.username) }) && ok;
    await shot('4-result');

    await page.evaluate(() => window.__lgb.askHistory());
    const history = await waitUntil(() => rec.game(106).at(-1), STEP_TIMEOUT_MS);
    const lines = (history?.frame.bets ?? []).filter((bet) => bet.roundNumber === session).map((bet) => `${bet.betOption}:${bet.status}:${bet.betAmount}:${bet.winAmount}`).sort();
    ok = rec.step('the bet history (106): the round on its result, each gate with what it brought back',
      lines.join(' ') === 'banker:WIN:20000:39000 banker_dragon:WIN:10000:50000 perfect_pair:WIN:10000:250000 tie:LOSE:10000:0'
      && (history?.frame.bets ?? []).filter((bet) => bet.roundNumber === session).every((bet) => bet.roundResult === BANKER_BY_SIX), { lines, history: history?.frame }) && ok;

    const rankingAsked = rec.asked('/api100/gameapi/public/ranking').length;
    const rankingAnswer = page.waitForResponse((r) => r.url().includes('/api100/gameapi/public/ranking?gameId=328'), { timeout: STEP_TIMEOUT_MS }).catch(() => null);
    await page.evaluate(() => window.__lgb.askRanking());
    const ranking = await rankingAnswer;
    const rows = ranking ? (await ranking.json()).data : null;
    ok = rec.step('the win ranking at the CONFIG\'s sub_api_domain lists the player\'s day, +289,000', rec.asked('/api100/gameapi/public/ranking').length === rankingAsked + 1
      && Array.isArray(rows) && rows.some((row) => row.displayName === player.displayName && row.total === 289_000), rows) && ok;
    await fake.done;

    // A tab hidden over two minutes (patch #52): the video is freed, and a new ticket loads it anew.
    await page.evaluate(() => window.__lgb.hide());
    await sleep(500);
    await page.evaluate(() => window.__lgb.show(121_000));
    ok = rec.step('back after more than two minutes: the video is loaded anew (a second ticket)', Boolean(await waitUntil(() => rec.asked('/gw/live/c5/stream-token').length === 2, STEP_TIMEOUT_MS))
      && await waitFor(page, () => window.__lgb.table().videoLoaded, null, STEP_TIMEOUT_MS), { tickets: rec.asked('/gw/live/c5/stream-token').length, table: await table() }) && ok;

    // A round refunded by the operator: its result, when it comes, wins nothing, and the page reads the refunded balance.
    const refundRound = layFakeRound(PLAYER_WINS, 25, 20);
    const third = await waitUntil(() => rec.game(101).find((f) => f.frame.state === 'betting' && f.frame.roundNumber > session), JOIN_TIMEOUT_MS);
    if (third) {
      await waitFor(page, ({ s, state }) => { const t = window.__lgb.table(); return t.state === state && t.session === `#${s}`; }, { s: third.frame.roundNumber, state: BETTING }, STEP_TIMEOUT_MS);
      // The page's X2: the bets its last result showed, doubled, in one command.
      const rebetState = () => page.evaluate(() => { const g = window.__lgb.gc(); return { cache: g.my_bet, rebet: g.btn_rebet.interactable, x2: g.btn_rebetX2.interactable, state: g.gameState }; });
      const atOpen = await rebetState();
      const offered = await waitFor(page, () => window.__lgb.rebetOn(), null, STEP_TIMEOUT_MS);
      const atWait = await rebetState();
      const tapped = await page.evaluate(() => window.__lgb.rebet(2));
      const doubled = await waitUntil(() => rec.game(103).find((f) => f.atMs > third.atMs && sameBets(f.frame.bets, DOUBLED)), STEP_TIMEOUT_MS);
      ok = rec.step('X2: the last result\'s bets doubled in one command (Cái 40 000, Cái Long Bảo, Đôi Hoàn Hảo, Hoà 20 000), the ledger took 100 000', offered && tapped
        && Boolean(doubled) && rec.frames.filter((f) => f.socket === 'game' && f.direction === 'out' && f.atMs > third.atMs && f.frame?.code === 200).length === 1
        && balanceOf(player.username) === expected - 100_000, { atOpen, atWait, doubled: doubled?.frame, ledger: balanceOf(player.username), out:rec.frames.filter((f) => f.socket === 'game' && f.direction === 'out' && f.atMs > third.atMs).map((f) => f.frame) }) && ok;
      await waitFor(page, (locked) => window.__lgb.table().state === locked, LOCKED, 40_000);
      await waitUntil(() => psql(`SELECT status FROM game.live_bet_round WHERE game_id = ${LONG_BAO} AND session_id = ${third.frame.roundNumber}`) === '2', STEP_TIMEOUT_MS, 500);
      const roundId = psql(`SELECT id FROM game.live_bet_round WHERE game_id = ${LONG_BAO} AND session_id = ${third.frame.roundNumber}`);
      const voided = worker(['live-void', '--round', roundId, '--by', 'e2e', '--note', 'the e2e refunds a round']);
      await voided.done;
    }

    ok = rec.step('a refunded round: its result wins nothing (104 win {}), the balance back', Boolean(third)
      && Boolean(await waitUntil(() => rec.game(104).find((f) => f.frame.result === PLAYER_WINS && Object.keys(f.frame.win ?? {}).length === 0), RESULT_TIMEOUT_MS))
      && await waitFor(page, (want) => window.__lgb.table().money === want, expected, STEP_TIMEOUT_MS) && balanceOf(player.username) === expected,
    { third: third?.frame, ledger: balanceOf(player.username), table: await table(), fakes: rec.fakes.map(({ done, ...f }) => f).slice(-2) }) && ok;
    await shot('5-refunded');
    await refundRound.done;

    // A Dealer result whose cards contradict it: the core refunds our round (its rules cannot read it), the page is never shown it, and when
    // the next round opens the page is told the refunded one ended (showResults) — the table is cleared, the player's chip gone from it.
    const badRound = layFakeRound(CONTRADICTION, 25, 3);
    const fourth = await waitUntil(() => rec.game(101).find((f) => f.frame.state === 'betting' && f.frame.roundNumber > (third?.frame.roundNumber ?? session)), JOIN_TIMEOUT_MS);
    if (fourth) {
      await waitFor(page, ({ s, state }) => { const t = window.__lgb.table(); return t.state === state && t.session === `#${s}`; }, { s: fourth.frame.roundNumber, state: BETTING }, STEP_TIMEOUT_MS);
      // The page's rebet: the refunded round's result (104 win {}) showed the X2 bets, laid again as they were.
      const offered = await waitFor(page, () => window.__lgb.rebetOn(), null, STEP_TIMEOUT_MS);
      const tapped = await page.evaluate(() => window.__lgb.rebet(1));
      const again = await waitUntil(() => rec.game(103).find((f) => f.atMs > fourth.atMs && sameBets(f.frame.bets, DOUBLED)), STEP_TIMEOUT_MS);
      ok = rec.step('rebet: the bets the last result showed, laid again in one command, the ledger took 100 000', offered && tapped && Boolean(again)
        && balanceOf(player.username) === expected - 100_000, { again: again?.frame, ledger: balanceOf(player.username) }) && ok;
    }

    await badRound.done;
    const refundedBad = fourth && await waitUntil(() => psql(`SELECT status FROM game.live_bet_round WHERE game_id = ${LONG_BAO} AND session_id = ${fourth.frame.roundNumber}`) === '4', RESULT_TIMEOUT_MS, 500);
    ok = rec.step('a result whose cards contradict it: our round refunded by the core (unreadable), never shown, the balance back', Boolean(fourth) && Boolean(refundedBad)
      && psql(`SELECT void_reason FROM game.live_bet_round WHERE game_id = ${LONG_BAO} AND session_id = ${fourth.frame.roundNumber}`) === '3'
      && !rec.game(104).some((f) => f.frame.result === CONTRADICTION) && !rec.game(101).some((f) => f.frame.result === CONTRADICTION)
      && balanceOf(player.username) === expected, { fourth: fourth?.frame, ledger: balanceOf(player.username) }) && ok;

    const nextRound = layFakeRound(TIE, 30, 3);
    const ended = await waitUntil(() => rec.game(101).find((f) => f.frame.state === 'showResults' && f.frame.roundNumber === fourth?.frame.roundNumber), JOIN_TIMEOUT_MS);
    const fifth = await waitUntil(() => rec.game(101).find((f) => f.frame.state === 'betting' && f.frame.roundNumber > (fourth?.frame.roundNumber ?? session)), JOIN_TIMEOUT_MS);
    ok = rec.step('the next round opens on a cleared table: the refunded one ended (showResults), "Bắt Đầu Đặt Cược!", no chip of it left', Boolean(ended) && Boolean(fifth)
      && rec.frames.indexOf(ended) < rec.frames.indexOf(fifth) && await waitFor(page, ({ s, state }) => {
        const t = window.__lgb.table();
        return t.state === state && t.session === `#${s}` && t.gates.every((g) => g.mine === 0);
      }, { s: fifth?.frame.roundNumber, state: BETTING }, STEP_TIMEOUT_MS), { ended: ended?.frame, fifth: fifth?.frame, table: await table() }) && ok;
    await shot('6-cleared');

    // The tie: the five gates not bet yet through the page's chips, and Cái — Con and Cái come back, the rest is lost (a tie that is not natural
    // takes the Long Bảo too).
    const tieBets = [['player', 10_000], ['player_pair', 10_000], ['banker_pair', 10_000], ['either_pair', 10_000], ['player_dragon', 10_000], ['banker', 10_000]];
    for (const [gate] of tieBets) {
      await page.evaluate((name) => window.__lgb.chooseChip(10_000) && window.__lgb.tap(name), gate);
      await waitUntil(() => rec.game(103).find((f) => f.atMs > (fifth?.atMs ?? 0) && f.frame.bets?.[gate] === 10_000), STEP_TIMEOUT_MS);
    }
    const tieTaken = rec.game(103).filter((f) => f.atMs > (fifth?.atMs ?? 0)).at(-1);
    ok = rec.step('the five gates left and Cái through the chips: 103 tells the six, the ledger took 60 000', Boolean(fifth)
      && sameBets(tieTaken?.frame.bets, Object.fromEntries(tieBets)) && balanceOf(player.username) === expected - 60_000,
    { bets: tieTaken?.frame.bets, ledger: balanceOf(player.username) }) && ok;
    const tied = await waitUntil(() => rec.game(104).find((f) => f.frame.result === TIE), RESULT_TIMEOUT_MS);
    const afterTie = expected - 60_000 + 20_000;
    ok = rec.step('the tie (not natural): 104 gives Con and Cái back, Con Đôi, Cái Đôi, Đôi Bất Kỳ and Con Long Bảo lost; the balance label is the ledger\'s', Boolean(tied)
      && JSON.stringify(tied.frame.win_options) === JSON.stringify(['tie']) && tied.frame.win?.player === 10_000 && tied.frame.win?.banker === 10_000
      && Object.keys(tied.frame.win).length === 2 && balanceOf(player.username) === afterTie
      && await waitFor(page, (want) => window.__lgb.table().money === want, afterTie, STEP_TIMEOUT_MS),
    { tied: tied?.frame, ledger: balanceOf(player.username), table: await table() }) && ok;
    await shot('7-tie');
    await nextRound.done;

    if (VIRTUAL) {
      // The guests talk and tip in our room — shown only: every chat and tip row of the game is the player's own; a guest's line fits the box.
      const guestsSaid = rec.chat('BACK_MESSAGE').filter((f) => f.frame.body?.senderFullName !== player.displayName);
      const guestsTipped = rec.chat('BACK_USER_EVENT').filter((f) => f.frame.body?.type === 'DEALER_TIPS' && f.frame.body?.senderFullName !== player.displayName);
      const ofTheGame = (table) => (table === 'live_bet'
        ? `t.round_id IN (SELECT id FROM game.live_bet_round WHERE game_id = ${LONG_BAO})` : `t.game_id = ${LONG_BAO}`);
      const others = (table) => Number(psql(`SELECT count(*) FROM game.${table} AS t JOIN identity.player AS p ON p.id = t.player_id
                                             WHERE ${ofTheGame(table)} AND p.username <> '${player.username}'`));
      // The same reading sees the player's own rows: a query that reads nothing would say "none of theirs" too.
      const own = (table) => Number(psql(`SELECT count(*) FROM game.${table} AS t JOIN identity.player AS p ON p.id = t.player_id
                                          WHERE ${ofTheGame(table)} AND p.username = '${player.username}'`));
      ok = rec.step('the guests talk (lines under 50 characters, no "dealer") and tip in the room, and no chat, tip or bet row is theirs', guestsSaid.length > 0 && guestsTipped.length > 0
        && guestsSaid.every((f) => [...f.frame.body.message].length <= 49 && !/dealer/i.test(f.frame.body.message))
        && others('live_chat') === 0 && others('live_tip') === 0 && others('live_bet') === 0
        && own('live_chat') > 0 && own('live_tip') > 0 && own('live_bet') > 0,
      { said: guestsSaid.slice(0, 8).map((f) => `${f.frame.body.senderFullName}: ${f.frame.body.message}`), tipped: guestsTipped.slice(0, 3).map((f) => f.frame.body.message),
        rows: { chat: others('live_chat'), tip: others('live_tip'), bet: others('live_bet') },
        own: { chat: own('live_chat'), tip: own('live_tip'), bet: own('live_bet') } }) && ok;
    }

    const notJson = rec.frames.filter((f) => f.frame?.notJson);
    ok = rec.step('every frame of both sockets is JSON', notJson.length === 0 && rec.frames.length > 20, { frames: rec.frames.length, notJson: notJson.length }) && ok;
    ok = rec.step('no page error', rec.pageErrors.length === 0, rec.pageErrors.slice(0, 10)) && ok;
    ok = rec.step('no request off the site', rec.foreign.length === 0, rec.foreign.slice(0, 10)) && ok;
    return ok ? 0 : 1;
  } catch (error) {
    rec.step('the flow ran to its end', false, { error: `${error.name}: ${error.message}`.slice(0, 500) });
    return 1;
  } finally {
    await fs.writeFile(path.join(artifacts, 'baccaratlongbao-flow.json'), JSON.stringify({ ...rec, fakes: rec.fakes.map(({ done, ...f }) => f) }, null, 1));
    await browser.close();
  }
}

process.exit(await main());
