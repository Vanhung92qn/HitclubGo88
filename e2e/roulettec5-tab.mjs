#!/usr/bin/env node
// Roulette C5 (gid 435) on the REAL client: client patch #53 (docs/VA-CLIENT.md) — the tab return (#41's for Bầu Cua Live), the chat's
// lines once each after a return (#51's), and the 9-minute renewal keeping the video (owner's RL7) — run by e2e/roulettec5-local.mjs with
// E2E_FLOW=roulettec5-tab.mjs; e2e/baucualive-tab.mjs's flow, the bundle being its clone. No
// video ticket is minted here, so the flow answers the page's stream-token ask itself (POST /gw/live/c5/stream-token,
// LiveEndpoints.StreamTokenPath) with a fake player page of its own, which tells the page "video_played_signal" as the real one does. The
// page says a line in the chat and tips 10 000 first (the tip names the round's dealer, "10000-<dealer>", as 101 told it: Live polish #1).
// Then, through the page's own visibility handler (document "visibilitychange"):
//   * a short hide and show: the video's iframe is the SAME element with the SAME src, no new stream ticket is asked, the black loading
//     screen never shows, and the game socket reconnects behind it (a new /ws/c5-live tells 100);
//   * that show reconnects the chat too, and the room sends its whole history again (BACK_ROOM_DATA: the line and the tip): the box shows
//     each once, in order, and its controller holds just the two (patch #51 — the original pushed the history onto the lines it held: the
//     line and the tip twice after one return, three times after two);
//   * a hide longer than VIDEO_KEPT_HIDDEN_MS (the page's clock moved on 3 minutes — the check on show, as a phone that suspends timers):
//     the video is freed and loads anew (a second ticket, a new iframe src), still no black screen; the chat's lines still once each;
//   * the same while hidden (the 2-minute timer, made 1.5 s): the video is freed while hidden and loads anew on show;
//   * the 9-minute renewal (RoulletIdleDetector, its last renewal moved 9 minutes back): a fresh agent ticket and new sockets (a new
//     /ws/c5-live tells 100), the SAME iframe and src, no new stream ticket, no black screen, the chat's lines once each;
//   * the original renewal put back (closeAllConnect without keepVideo, the sockets' init showing the loading view at once): the black
//     screen shows and the video is reloaded — the bug RL7 removes, which the check above therefore sees;
//   * the original handlers put back in the page (closeAllConnect without keepVideo, the loading view shown at once): the black screen
//     shows and the video is reloaded — the owner's bug, which the checks above therefore see.
// Environment: BASE_URL, E2E_PG, E2E_PSQL, E2E_WORKER_DLL, E2E_WORKER_ENV, E2E_ARTIFACTS_DIR — set by e2e/roulettec5-local.mjs.
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawn } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const SIGNUP_GRANT = Number(process.env.E2E_SIGNUP_GRANT ?? 10_000_000);
const ROULETTE_C5 = 435;                    // Define.ts:423
const BOOT_TIMEOUT_MS = 90_000;
const STEP_TIMEOUT_MS = 20_000;
const JOIN_TIMEOUT_MS = 90_000;
const STREAM_TOKEN_PATH = '/gw/live/c5/stream-token';

const baseUrl = process.env.BASE_URL;
const artifacts = process.env.E2E_ARTIFACTS_DIR;
if (!baseUrl || !artifacts || !process.env.E2E_WORKER_DLL || !process.env.E2E_WORKER_ENV) {
  console.error('BASE_URL, E2E_ARTIFACTS_DIR, E2E_WORKER_DLL and E2E_WORKER_ENV are required (run e2e/roulettec5-local.mjs)');
  process.exit(2);
}

const started = Date.now();
const rec = {
  steps: [],
  sockets: [],         // every /ws/c5-live and /ws/c5-chat opened: { atMs, socket, closedAtMs }
  frames: [],          // the game socket's frames in: { atMs, code }
  chats: [],           // the chat socket's frames in: { atMs, type, history } — history: a BACK_ROOM_DATA's lines, "name|type|message"
  tickets: [],         // the stream-token asks answered: { atMs, n }
  pageErrors: [],
  now: () => Date.now() - started,
  step(name, ok, detail) {
    this.steps.push({ atMs: this.now(), name, ok: Boolean(ok), detail: detail ?? null });
    console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${ok || detail === undefined ? '' : ` — ${JSON.stringify(detail).slice(0, 600)}`}`);
    return Boolean(ok);
  },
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

// One fake Dealer round by the worker's own command, as roulettec5-flow.mjs lays it: the page's history must not be empty.
function layFakeRound({ result, lightning }, betSeconds, revealAfter) {
  const dll = process.env.E2E_WORKER_DLL;
  const child = spawn('dotnet', [dll, 'live-fake-round', String(ROULETTE_C5), '--result', result, '--lightning', lightning, '--bet-seconds', String(betSeconds), '--reveal-after', String(revealAfter)],
    { cwd: path.dirname(dll), env: { ...process.env, ...JSON.parse(process.env.E2E_WORKER_ENV) }, stdio: ['ignore', 'pipe', 'pipe'] });
  const fake = { result, out: '', err: '', code: null };
  child.stdout.on('data', (data) => { fake.out += data; });
  child.stderr.on('data', (data) => { fake.err += data; });
  fake.done = new Promise((resolve) => child.on('exit', (code) => { fake.code = code; resolve(code); }));
  return fake;
}

// Runs in the page before any of its scripts: the client's own objects, found by their registered class names; the tab's visibility as
// the page's handler reads it (document.hidden), switched by the flow; the page's clock, moved on by the flow.
function pageHelpers() {
  let hidden = false;
  Object.defineProperty(document, 'hidden', { configurable: true, get: () => hidden });
  Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => (hidden ? 'hidden' : 'visible') });
  const realNow = Date.now.bind(Date);
  let ahead = 0;
  Date.now = () => realNow() + ahead;
  const realSetTimeout = window.setTimeout.bind(window);
  let shortenFreeTimer = false;
  window.setTimeout = (handler, delay, ...rest) => realSetTimeout(handler, shortenFreeTimer && delay === 120000 ? 1500 : delay, ...rest);
  window.__rlc = {
    cls(name) { return window.cc && cc.js.getClassByName(name); },
    any(name) {
      const cls = this.cls(name);
      const scene = window.cc && cc.director.getScene();
      return cls && scene ? scene.getComponentsInChildren(cls)[0] || null : null;
    },
    lobby() { const c = this.cls('LobbyViewController'); return c ? c.instance : null; },
    lobbyState() {
      const lobby = this.lobby();
      return { ready: Boolean(lobby), loggedIn: Boolean(lobby && lobby.loggedin_node && lobby.loggedin_node.active) };
    },
    playGame(gid) { this.lobby().playGame(gid); },
    setHidden(value) { hidden = value; document.dispatchEvent(new Event('visibilitychange')); },
    moveClockOn(ms) { ahead += ms; },
    shortenFreeTimer(value) { shortenFreeTimer = value; },
    iframe() {
      const view = this.any('C5RoulletWebview');
      const impl = view && view._webView && view._webView._impl;
      return impl ? impl.webview || impl._iframe || null : null;
    },
    video() {
      const view = this.any('C5RoulletWebview');
      const frame = this.iframe();
      return {
        has: view ? Boolean(view._hasVideo) : null,
        showing: view ? Boolean(view._isShowingWebview) : null,
        url: view && view._webView ? view._webView.url : null,
        src: frame ? frame.getAttribute('src') : null,
        mark: frame ? frame.dataset.e2eMark || null : null,
        dots: view && view._nodeDotContainer ? view._nodeDotContainer.active : null,
      };
    },
    markIframe(mark) { const frame = this.iframe(); if (frame) frame.dataset.e2eMark = mark; return Boolean(frame); },
    loading() {
      const c = this.cls('C5RoulletLoadingView');
      const view = c && c.getInstance ? c.getInstance() : null;
      return view ? { black: view._blackScreen.active, spinner: view._loadingNode.active } : null;
    },
    // The cells a player can tap (r000/C5RoulletBetItem.ts, the hidden 0_1_2_3 aside): 156 once the table is on screen.
    gates() {
      const cls = this.cls('C5RoulletBetItem');
      const scene = window.cc && cc.director.getScene();
      return cls && scene ? scene.getComponentsInChildren(cls).filter((c) => c.node.activeInHierarchy).length : 0;
    },
    // How many times the loading view's show() has put up its black screen (counted, not sampled: on this machine the sockets open in a
    // few milliseconds, a black flash between two 50 ms samples would be missed). A deferred show (patch #53's showAfter window) counts only
    // when its window ends and it shows.
    blackShown: 0,
    watchBlack() {
      const c = this.cls('C5RoulletLoadingView');
      const view = c && c.getInstance ? c.getInstance() : null;
      if (!view) return false;
      if (view.__e2eWatched) return true;
      const show = view.show;
      const self = this;
      view.show = function (...args) {
        const done = show.apply(this, args);
        if (this._blackScreen.active) self.blackShown++;
        return done;
      };
      view.__e2eWatched = true;
      return true;
    },
    // The 9-minute renewal now: the detector's last renewal moved back past its interval (its next update renews).
    renewNow() { const d = this.any('RoulletIdleDetector'); if (!d) return false; d.lastReconnectTime = Date.now() - d.RECONNECT_INTERVAL - 1; return true; },
    // The original renewal (before patch #53): every connection closed, the video freed, the sockets' init showing the loading view at once.
    originalRenewal() {
      const controller = this.cls('C5RoulletGameController').getInstance();
      controller.renewQuietly = function () { this.closeAllConnect(false); this.getLoginInfo(); };
      return true;
    },
    // Patch #51: the chat — a line said by the page, a tip through its gift popup, the box as shown and the lines its controller holds.
    say(text) {
      const chat = this.any('C5RoulletChatController');
      chat._chatEditBox.string = text;
      chat.onChatBtnClick();
      return true;
    },
    tip(value) { this.any('C5RoulletGiftPopup').onButtonTipClicked(value); return true; },
    // What the chat box shows, top to bottom ON SCREEN (its layout puts its first item at the bottom), as roulettec5-flow.mjs reads it.
    shownChat() {
      const view = this.any('C5RoulletChatView');
      if (!view) return [];
      return view._chatItems.filter((item) => item.node.active)
        .sort((a, b) => b.node.worldPosition.y - a.node.worldPosition.y)
        .map((item) => (item._nodeNotify && item._nodeNotify.active
          ? `${item._labelMessageNotify[1].string}${item._labelMessageNotify[2].string}`
          : item._labelMessage.string));
    },
    // The lines the chat's controller holds (its chatArray), oldest first: a line "name: words", a tip "name đã tip <dealer>".
    heldChat() {
      const chat = this.any('C5RoulletChatController');
      return chat ? chat.chatArray.map((line) => (line.isNoti ? `${line.message[0]} ${line.message[1]}` : `${line.displayName}: ${line.message}`)) : [];
    },
    // Whether the box shows the page's line, then its tip (naming the dealer), each once — and the controller holds just those two. A
    // name may carry the tip ranking's "[TIP n]" before it.
    chatOnce(name, dealer) {
      const line = (text) => text.includes(name) && text.endsWith(': Đen đi ae');
      const tip = (text) => text.includes(name) && text.endsWith(` đã tip ${dealer}`);
      const shown = this.shownChat();
      const held = this.heldChat();
      return shown.length === 2 && line(shown[0]) && tip(shown[1]) && held.length === 2 && line(held[0]) && tip(held[1]);
    },
    // The original C5 handlers (before patch #41), put back on the page's controller: a hide frees the video, a show puts up the
    // black loading screen at once and the reconnect rebuilds the video.
    original() {
      const controller = this.cls('C5RoulletGameController').getInstance();
      const loading = this.cls('C5RoulletLoadingView');
      const network = this.cls('C5RoulletNetWorkHandler');
      controller.onHideGame = function () { this.closeAllConnect(false); };
      controller.onShowGame = function () {
        this.closeAllConnect(false);
        loading.getInstance() && loading.getInstance().show();
        network.getInstance() && network.getInstance().reduceCountdownReconnect();
      };
      return true;
    },
  };
}

// The fake player page: tells the page its video plays, as the real player does (window "message" "video_played_signal").
const FAKE_PLAYER = '<!doctype html><meta charset="utf-8"><title>e2e player</title><body style="background:#123">e2e player'
  + '<script>setTimeout(function () { parent.postMessage("video_played_signal", "*"); }, 300);</script></body>';

async function main() {
  await fs.mkdir(artifacts, { recursive: true });
  const browser = await chromium.launch({ headless: process.env.E2E_HEADED !== '1' });
  const context = await browser.newContext({ viewport: { width: 1280, height: 720 }, serviceWorkers: 'block', ignoreHTTPSErrors: true });
  const origin = new URL(baseUrl).origin;
  await context.route(`**${STREAM_TOKEN_PATH}*`, (route) => {
    const n = rec.tickets.length + 1;
    rec.tickets.push({ atMs: rec.now(), n });
    route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ success: 1, data: { token: `e2e${n}`, url: `${origin}/e2e-player/${n}.html` } }) });
  });
  await context.route('**/e2e-player/*', (route) => route.fulfill({ status: 200, contentType: 'text/html', body: FAKE_PLAYER }));
  context.on('weberror', (e) => rec.pageErrors.push({ atMs: rec.now(), text: `${e.error().name}: ${e.error().message}`.slice(0, 500) }));
  await context.addInitScript(pageHelpers);
  const page = await context.newPage();
  page.on('websocket', (ws) => {
    const socket = { '/ws/c5-live': 'game', '/ws/c5-chat': 'chat' }[new URL(ws.url()).pathname];
    if (!socket) return;
    const opened = { atMs: rec.now(), socket, closedAtMs: null };
    rec.sockets.push(opened);
    ws.on('close', () => { opened.closedAtMs = rec.now(); });
    if (socket === 'game') {
      ws.on('framereceived', (event) => {
        try {
          const frame = JSON.parse(typeof event.payload === 'string' ? event.payload : Buffer.from(event.payload).toString('utf8'));
          rec.frames.push({ atMs: rec.now(), code: frame.code, dealerName: frame.dealerName });
        } catch {
          rec.frames.push({ atMs: rec.now(), code: null });
        }
      });
    }
    if (socket === 'chat') {
      ws.on('framereceived', (event) => {
        try {
          const frame = JSON.parse(typeof event.payload === 'string' ? event.payload : Buffer.from(event.payload).toString('utf8'));
          const history = frame.type === 'BACK_ROOM_DATA' ? (frame.body?.messages ?? []).map((m) => `${m.senderFullName}|${m.type}|${m.message}`) : undefined;
          rec.chats.push({ atMs: rec.now(), type: frame.type ?? null, history });
        } catch {
          rec.chats.push({ atMs: rec.now(), type: null });
        }
      });
    }
  });
  page.on('dialog', (d) => d.dismiss().catch(() => {}));

  const stamp = String(Date.now());
  const player = { username: `rlt${stamp.slice(-7)}`, password: 'secret123', displayName: `rltab${stamp.slice(-4)}` };
  let ok = true;
  // The round's dealer as 101 tells the page (the fake rounds' "Fake"): the tip names it (Live polish #1, 538f4704).
  let dealer = null;
  const shot = async (name) => page.screenshot({ path: path.join(artifacts, `tab-${name}.png`) }).catch(() => {});
  const video = () => page.evaluate(() => window.__rlc.video());
  const games = () => rec.sockets.filter((s) => s.socket === 'game');
  const roomDatas = () => rec.chats.filter((f) => f.type === 'BACK_ROOM_DATA');

  // Patch #51: after a show the reconnected chat's history comes again (BACK_ROOM_DATA, holding the page's line and tip); the box is read
  // once it has come, and a beat after — not waited on: until the history comes the box still shows the two lines it had, and a wait would
  // pass on them.
  const chatAfterShow = async (roomDatasBefore) => {
    const came = await waitUntil(() => roomDatas().slice(roomDatasBefore).find((f) =>
      f.history.some((line) => line.endsWith('|MESSAGE|Đen đi ae')) && f.history.some((line) => line.endsWith(`|DEALER_TIPS|10000-${dealer}`))), STEP_TIMEOUT_MS);
    await sleep(1_000);
    const state = await page.evaluate(({ name, dealer }) => ({ once: window.__rlc.chatOnce(name, dealer), shown: window.__rlc.shownChat(), held: window.__rlc.heldChat() }),
      { name: player.displayName, dealer });
    return { history: came ? came.history : null, ...state };
  };

  // Samples the loading view every 50 ms for `ms`: whether its black screen ever showed.
  const watchLoading = async (ms) => {
    const seen = [];
    const until = Date.now() + ms;
    while (Date.now() < until) {
      seen.push(await page.evaluate(() => window.__rlc.loading()));
      await sleep(50);
    }
    return { black: seen.some((s) => s && s.black), samples: seen.length };
  };

  // A hide and a show through the page's own handler; returns what the show did over the next `watchMs`.
  const hideAndShow = async (hiddenMs, beforeShow, watchMs = 6_000) => {
    const gamesBefore = games().length;
    const ticketsBefore = rec.tickets.length;
    const framesBefore = rec.frames.length;
    await page.evaluate(() => window.__rlc.setHidden(true));
    await sleep(hiddenMs);
    const whileHidden = await video();
    const gameClosed = games().slice(0, gamesBefore).every((s) => s.closedAtMs !== null);
    if (beforeShow) await beforeShow();
    await page.evaluate(() => window.__rlc.setHidden(false));
    const loading = await watchLoading(watchMs);
    const reconnected = games().length > gamesBefore && rec.frames.slice(framesBefore).some((f) => f.code === 100);
    return { whileHidden, gameClosed, loading, reconnected, tickets: rec.tickets.length - ticketsBefore, after: await video() };
  };

  try {
    const first = layFakeRound({ result: '26', lightning: 'straight:26=100' }, 3, 1);
    ok = rec.step('a first fake Dealer round is laid and revealed', await first.done === 0, first) && ok;
    if (!ok) return 1;

    await page.goto(baseUrl, { waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
    ok = rec.step('the lobby is ready, logged out', await waitFor(page, () => {
      const s = window.__rlc && window.__rlc.lobbyState();
      const popups = window.__rlc && window.__rlc.cls('PopupController');
      return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
    }, null, BOOT_TIMEOUT_MS)) && ok;
    if (!ok) return 1;
    await page.evaluate(() => { const lobby = window.__rlc.lobby(); lobby.btn_register.node.emit('click', lobby.btn_register); });
    ok = rec.step('the register popup opens', await waitFor(page, () => Boolean(window.__rlc.any('RegisterPopup')), null, STEP_TIMEOUT_MS)) && ok;
    if (!ok) return 1;
    await page.evaluate((p) => {
      const r = window.__rlc.any('RegisterPopup');
      r.edtBox_username.string = p.username;
      r.edtBox_password.string = p.password;
      r.edtBox_retype_password.string = p.password;
      r.edtBox_displayname.string = p.displayName;
      r.registerAcc();
    }, player);
    ok = rec.step('signed up', await waitFor(page, () => window.__rlc.lobbyState().loggedIn, null, STEP_TIMEOUT_MS)) && ok;
    if (!ok) return 1;

    await page.evaluate((gid) => window.__rlc.playGame(gid), ROULETTE_C5);
    ok = rec.step('Roulette C5 opens: /ws/c5-live tells 100', Boolean(await waitUntil(() => rec.frames.find((f) => f.code === 100), JOIN_TIMEOUT_MS))) && ok;
    if (!ok) return 1;
    ok = rec.step('the video loads on its ticket and plays: the iframe on screen, the loading dots gone, one ticket asked', await waitFor(page, () => {
      const v = window.__rlc.video();
      return v.has && v.showing && v.dots === false && /\/e2e-player\/1\.html\?stream-name=/.test(v.src || '');
    }, null, STEP_TIMEOUT_MS) && rec.tickets.length === 1, { video: await video(), tickets: rec.tickets }) && ok;
    ok = rec.step('the game is on screen with its 156 cells, the loading view gone', await waitFor(page, () => window.__rlc.gates() === 156 && !window.__rlc.loading().black, null, STEP_TIMEOUT_MS)) && ok;
    if (!ok) return 1;
    await page.evaluate(() => window.__rlc.markIframe('first'));

    // Patch #51: a line and a tip before the first hide — the room's history from now on (no guests here: no other line).
    ok = rec.step('the chat socket opens and the room sends its history', Boolean(await waitUntil(() => roomDatas()[0], STEP_TIMEOUT_MS)), rec.chats.slice(0, 3)) && ok;
    await page.evaluate(() => window.__rlc.say('Đen đi ae'));
    ok = rec.step('a chat line comes back from the room, the box shows it',
      await waitFor(page, () => window.__rlc.shownChat().some((text) => text.endsWith(': Đen đi ae')), null, STEP_TIMEOUT_MS), await page.evaluate(() => window.__rlc.shownChat())) && ok;
    dealer = rec.frames.filter((f) => f.code === 101 && f.dealerName).at(-1)?.dealerName ?? null;
    await page.evaluate(() => window.__rlc.tip(10_000));
    ok = rec.step('a tip of 10,000 naming the round\'s dealer: the box shows the line, then the tip, each once', Boolean(dealer)
      && await waitFor(page, ({ name, dealer }) => window.__rlc.chatOnce(name, dealer), { name: player.displayName, dealer }, STEP_TIMEOUT_MS),
    { dealer, ...await page.evaluate(() => ({ shown: window.__rlc.shownChat(), held: window.__rlc.heldChat() })) }) && ok;
    if (!ok) return 1;
    await shot('1-playing');

    // 1. A short hide and show: the video kept, no black screen, the sockets resynced behind it.
    const chatShortFrom = roomDatas().length;
    const short = await hideAndShow(3_000);
    ok = rec.step('a hide closes the game socket and keeps the video (the same iframe, its src, _hasVideo)',
      short.gameClosed && short.whileHidden.has && short.whileHidden.mark === 'first' && /\/e2e-player\/1\.html/.test(short.whileHidden.src || ''), short) && ok;
    ok = rec.step('the show: no black screen, the game socket reconnects behind it (a new /ws/c5-live tells 100)',
      !short.loading.black && short.loading.samples > 50 && short.reconnected, short) && ok;
    ok = rec.step('the show: the same video plays on — the same iframe and src, no new ticket',
      short.tickets === 0 && short.after.has && short.after.showing && short.after.mark === 'first' && /\/e2e-player\/1\.html/.test(short.after.src || ''), short) && ok;
    ok = rec.step('the table is back: 156 cells', await waitFor(page, () => window.__rlc.gates() === 156, null, STEP_TIMEOUT_MS)) && ok;
    const chatShort = await chatAfterShow(chatShortFrom);
    ok = rec.step('the show reconnects the chat, the room sends its history again (the line, the tip): the box shows each once, in order (patch #51)',
      chatShort.history && chatShort.once, chatShort) && ok;
    await shot('2-short');

    // 2. Hidden longer than the 2 minutes, the page's timers not run (as a phone does): the show frees the video and loads it anew.
    const chatLongFrom = roomDatas().length;
    const long = await hideAndShow(1_000, () => page.evaluate(() => window.__rlc.moveClockOn(180_000)));
    ok = rec.step('back after 3 minutes (the check on show): the video loads anew on a second ticket, still no black screen',
      !long.loading.black && long.reconnected && long.tickets === 1 && long.after.has && /\/e2e-player\/2\.html/.test(long.after.src || '')
      && await waitFor(page, () => window.__rlc.video().dots === false, null, STEP_TIMEOUT_MS), long) && ok;
    const chatLong = await chatAfterShow(chatLongFrom);
    ok = rec.step('a second return: the line and the tip still once each (the original showed them three times)', chatLong.history && chatLong.once, chatLong) && ok;

    // 3. The 2-minute timer while hidden (made 1.5 s): the video is freed while hidden, and loads anew on show.
    await page.evaluate(() => window.__rlc.shortenFreeTimer(true));
    const timed = await hideAndShow(3_000);
    await page.evaluate(() => window.__rlc.shortenFreeTimer(false));
    ok = rec.step('hidden past the timer: the video is freed while hidden (no url, _hasVideo off), loads anew on show, no black screen',
      !timed.whileHidden.has && !timed.whileHidden.url && !timed.loading.black && timed.reconnected && timed.tickets === 1
      && /\/e2e-player\/3\.html/.test(timed.after.src || ''), timed) && ok;
    await shot('3-timed');

    // 4. The 9-minute renewal (RL7): new sockets on a fresh agent ticket, behind the screen; the video plays on.
    const renewal = async () => {
      const gamesBefore = games().length;
      const ticketsBefore = rec.tickets.length;
      const framesBefore = rec.frames.length;
      const blackBefore = await page.evaluate(() => window.__rlc.blackShown);
      const renewed = await page.evaluate(() => window.__rlc.renewNow());
      const loading = await watchLoading(4_000);
      return {
        renewed,
        loading,
        black: (await page.evaluate(() => window.__rlc.blackShown)) - blackBefore,
        reconnected: games().length > gamesBefore && rec.frames.slice(framesBefore).some((f) => f.code === 100),
        tickets: rec.tickets.length - ticketsBefore,
        after: await video(),
      };
    };
    await waitFor(page, () => window.__rlc.video().has && window.__rlc.video().dots === false, null, STEP_TIMEOUT_MS);
    ok = rec.step('the loading view is watched (each black screen counted)', await page.evaluate(() => window.__rlc.watchBlack())) && ok;
    await page.evaluate(() => window.__rlc.markIframe('renewal'));
    const chatRenewFrom = roomDatas().length;
    const renewed = await renewal();
    ok = rec.step('the 9-minute renewal: new sockets (a new /ws/c5-live tells 100), the same iframe and src, no stream ticket, no black screen',
      renewed.renewed && renewed.reconnected && renewed.tickets === 0 && renewed.black === 0 && !renewed.loading.black
      && renewed.after.has && renewed.after.showing && renewed.after.mark === 'renewal' && /\/e2e-player\/3\.html/.test(renewed.after.src || ''), renewed) && ok;
    ok = rec.step('the table is back after the renewal: 156 cells', await waitFor(page, () => window.__rlc.gates() === 156, null, STEP_TIMEOUT_MS)) && ok;
    const chatRenew = await chatAfterShow(chatRenewFrom);
    ok = rec.step('the renewal reconnects the chat: the line and the tip still once each', chatRenew.history && chatRenew.once, chatRenew) && ok;
    await shot('4-renewal');

    // 5. The original renewal: the black screen and the video reloaded — the bug RL7 removes, which the check above therefore sees.
    await page.evaluate(() => window.__rlc.originalRenewal());
    const renewedOriginal = await renewal();
    ok = rec.step('with the original renewal back, the black screen shows and the video is reloaded (the bug the check sees)',
      renewedOriginal.renewed && renewedOriginal.black > 0 && renewedOriginal.tickets >= 1
      && await waitFor(page, () => /\/e2e-player\/4\.html/.test(window.__rlc.video().src || ''), null, STEP_TIMEOUT_MS), renewedOriginal) && ok;
    await shot('5-original-renewal');

    // 6. The original handlers: the owner's bug — the black screen and the video reloaded — which the checks above would have seen.
    await waitFor(page, () => window.__rlc.video().has && window.__rlc.video().dots === false, null, STEP_TIMEOUT_MS);
    await page.evaluate(() => window.__rlc.markIframe('before-original'));
    await page.evaluate(() => window.__rlc.original());
    const original = await hideAndShow(2_000);
    ok = rec.step('with the original handlers back, a hide and show puts up the black screen and reloads the video (the bug the checks see)',
      original.loading.black && !original.whileHidden.has && original.tickets >= 1, original) && ok;
    await shot('6-original');

    const errors = rec.pageErrors.filter((e) => !/livestream|video|stream-token|webview|player/i.test(e.text));
    ok = rec.step('no page error', errors.length === 0, rec.pageErrors.slice(0, 10)) && ok;
    return ok ? 0 : 1;
  } catch (error) {
    rec.step('the flow ran to its end', false, { error: `${error.name}: ${error.message}`.slice(0, 500) });
    return 1;
  } finally {
    await fs.writeFile(path.join(artifacts, 'roulettec5-tab.json'), JSON.stringify(rec, null, 1));
    await browser.close();
  }
}

process.exit(await main());
