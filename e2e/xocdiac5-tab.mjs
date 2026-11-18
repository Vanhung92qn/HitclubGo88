#!/usr/bin/env node
// The two C5 Xóc Đĩa pages (gid 321, 329) on the REAL client: client patches #43/#44 (docs/VA-CLIENT.md; #41 of Bầu Cua Live, the owner's
// 2026-11-16 "chuyển tab quay lại nó load cả game, video mất") — run by e2e/xocdiac5-local.mjs with E2E_FLOW=xocdiac5-tab.mjs, one game a run
// (E2E_GAME). No video ticket is minted here, so the flow answers the page's stream-token ask itself (POST /gw/live/c5/stream-token,
// LiveEndpoints.StreamTokenPath) with a fake player page of its own, which tells the page "video_played_signal" as the real one does. Then,
// through the page's own visibility handler (document "visibilitychange"):
//   * a short hide and show: the video's iframe is the SAME element with the SAME src, no new stream ticket is asked, the black loading
//     screen never shows, and the game socket reconnects behind it (a new /ws/c5-live tells 100);
//   * a hide longer than VIDEO_KEPT_HIDDEN_MS (the page's clock moved on 3 minutes — the check on show, as a phone that suspends timers):
//     the video is freed and loads anew (a second ticket, a new iframe src), still no black screen;
//   * the same while hidden (the 2-minute timer, made 1.5 s): the video is freed while hidden and loads anew on show;
//   * the original handlers put back in the page (closeAllConnect without keepVideo, the loading view shown at once): the black screen
//     shows and the video is reloaded — the bug, which the checks above therefore see.
// These pages have no "video_paused_signal" (Bầu Cua's has): the 2-minute limit is their way back, checked in the two middle cases.
// The chat box across those returns: each show opens a new chat socket and the room sends its whole history again (BACK_ROOM_DATA); the
// player's own line and tip, said before the first hide, must still show once each after the first and the second return.
// Environment: BASE_URL, E2E_PG, E2E_PSQL, E2E_WORKER_DLL, E2E_WORKER_ENV, E2E_ARTIFACTS_DIR, E2E_GAME — set by e2e/xocdiac5-local.mjs.
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawn } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const SIGNUP_GRANT = Number(process.env.E2E_SIGNUP_GRANT ?? 10_000_000);
const GAME = Number(process.env.E2E_GAME ?? 321);
// The version's class prefix, and its loading view: 321 wraps the lobby's LoadingView (black_screen), 329 draws its own (_blackScreen).
const VERSIONS = { 321: { prefix: 'C5XDL', ownLoading: false }, 329: { prefix: 'C5XDLJP', ownLoading: true } };
const V = VERSIONS[GAME];
const BOOT_TIMEOUT_MS = 90_000;
const STEP_TIMEOUT_MS = 20_000;
const JOIN_TIMEOUT_MS = 90_000;
const STREAM_TOKEN_PATH = '/gw/live/c5/stream-token';

const baseUrl = process.env.BASE_URL;
const artifacts = process.env.E2E_ARTIFACTS_DIR;
if (!V || !baseUrl || !artifacts || !process.env.E2E_WORKER_DLL || !process.env.E2E_WORKER_ENV) {
  console.error('E2E_GAME (321 or 329), BASE_URL, E2E_ARTIFACTS_DIR, E2E_WORKER_DLL and E2E_WORKER_ENV are required (run e2e/xocdiac5-local.mjs)');
  process.exit(2);
}

const started = Date.now();
const rec = {
  game: GAME,
  steps: [],
  sockets: [],         // every /ws/c5-live and /ws/c5-chat opened: { atMs, socket, closedAtMs }
  frames: [],          // the game socket's frames in: { atMs, code }
  chatFrames: [],      // the chat socket's frames in: { atMs, type, body }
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

// One fake Dealer round by the worker's own command, as xocdiac5-flow.mjs lays it: the page's history must not be empty.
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
  return fake;
}

// Runs in the page before any of its scripts: the client's own objects, found by their registered class names; the tab's visibility as
// the page's handler reads it (document.hidden), switched by the flow; the page's clock, moved on by the flow.
function pageHelpers({ prefix, ownLoading }) {
  let hidden = false;
  Object.defineProperty(document, 'hidden', { configurable: true, get: () => hidden });
  Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => (hidden ? 'hidden' : 'visible') });
  const realNow = Date.now.bind(Date);
  let ahead = 0;
  Date.now = () => realNow() + ahead;
  const realSetTimeout = window.setTimeout.bind(window);
  let shortenFreeTimer = false;
  window.setTimeout = (handler, delay, ...rest) => realSetTimeout(handler, shortenFreeTimer && delay === 120000 ? 1500 : delay, ...rest);
  window.__xd = {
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
      const view = this.any(`${prefix}Webview`);
      const impl = view && view._webView && view._webView._impl;
      return impl ? impl.webview || impl._iframe || null : null;
    },
    video() {
      const view = this.any(`${prefix}Webview`);
      const frame = this.iframe();
      return {
        has: view ? Boolean(view._hasVideo) : null,
        showing: view ? Boolean(view._isShowingWebview) : null,
        url: view && view._webView ? view._webView.url : null,
        src: frame ? frame.getAttribute('src') : null,
        mark: frame ? frame.dataset.e2eMark || null : null,
      };
    },
    markIframe(mark) { const frame = this.iframe(); if (frame) frame.dataset.e2eMark = mark; return Boolean(frame); },
    loading() {
      if (ownLoading) {
        const c = this.cls(`${prefix}LoadingView`);
        const view = c && c.getInstance ? c.getInstance() : null;
        return view ? { black: view._blackScreen.active, spinner: view._loadingNode.active } : null;
      }
      const c = this.cls('LoadingView');
      const view = c && c.getInstance ? c.getInstance() : null;
      return view ? { black: view.black_screen.active, spinner: view.loading_node.active } : null;
    },
    gates() { const m = this.any(`${prefix}TableManager`); return m ? m._tableBets.length : 0; },
    say(text) {
      const chat = this.any(`${prefix}ChatController`);
      chat._chatEditBox.string = text;
      chat.onChatBtnClick();
      return true;
    },
    tip(value) { this.any(`${prefix}GiftPopup`).onButtonTipClicked(value); return true; },
    // What the chat box holds (the controller's lines) and shows, top to bottom ON SCREEN (its layout puts its first item at the bottom).
    chat() {
      const controller = this.any(`${prefix}ChatController`);
      const view = this.any(`${prefix}ChatView`);
      return {
        held: controller ? controller.chatArray.length : null,
        shown: view ? view._chatItems.filter((item) => item.node.active)
          .sort((a, b) => b.node.worldPosition.y - a.node.worldPosition.y)
          .map((item) => item.node.getComponentsInChildren(cc.Label).filter((l) => l.node.activeInHierarchy && l.string).map((l) => l.string).join(' ')) : [],
      };
    },
    // The original C5 handlers (before patches #43/#44), put back on the page's controller: a hide frees the video, a show puts up the
    // black loading screen at once and the reconnect rebuilds the video.
    original() {
      const controller = this.cls(`${prefix}GameController`).getInstance();
      const loading = this.cls(`${prefix}LoadingView`);
      const network = this.cls(`${prefix}NetWorkHandler`);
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
  await context.addInitScript(pageHelpers, V);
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
          rec.frames.push({ atMs: rec.now(), code: JSON.parse(typeof event.payload === 'string' ? event.payload : Buffer.from(event.payload).toString('utf8')).code });
        } catch {
          rec.frames.push({ atMs: rec.now(), code: null });
        }
      });
    } else {
      ws.on('framereceived', (event) => {
        try {
          const frame = JSON.parse(typeof event.payload === 'string' ? event.payload : Buffer.from(event.payload).toString('utf8'));
          rec.chatFrames.push({ atMs: rec.now(), type: frame.type ?? null, body: frame.body ?? null });
        } catch {
          rec.chatFrames.push({ atMs: rec.now(), type: null, body: null });
        }
      });
    }
  });
  page.on('dialog', (d) => d.dismiss().catch(() => {}));

  const stamp = String(Date.now());
  const player = { username: `xdt${stamp.slice(-7)}`, password: 'secret123', displayName: `xdtab${stamp.slice(-4)}` };
  let ok = true;
  const shot = async (name) => page.screenshot({ path: path.join(artifacts, `${GAME}-tab-${name}.png`) }).catch(() => {});
  const video = () => page.evaluate(() => window.__xd.video());
  const games = () => rec.sockets.filter((s) => s.socket === 'game');

  // Samples the loading view every 50 ms for `ms`: whether its black screen ever showed.
  const watchLoading = async (ms) => {
    const seen = [];
    const until = Date.now() + ms;
    while (Date.now() < until) {
      seen.push(await page.evaluate(() => window.__xd.loading()));
      await sleep(50);
    }
    return { black: seen.some((s) => s && s.black), samples: seen.length };
  };

  // A hide and a show through the page's own handler; returns what the show did over the next `watchMs`.
  const hideAndShow = async (hiddenMs, beforeShow, watchMs = 6_000) => {
    const gamesBefore = games().length;
    const ticketsBefore = rec.tickets.length;
    const framesBefore = rec.frames.length;
    await page.evaluate(() => window.__xd.setHidden(true));
    await sleep(hiddenMs);
    const whileHidden = await video();
    const gameClosed = games().slice(0, gamesBefore).every((s) => s.closedAtMs !== null);
    if (beforeShow) await beforeShow();
    await page.evaluate(() => window.__xd.setHidden(false));
    const loading = await watchLoading(watchMs);
    const reconnected = games().length > gamesBefore && rec.frames.slice(framesBefore).some((f) => f.code === 100);
    return { whileHidden, gameClosed, loading, reconnected, tickets: rec.tickets.length - ticketsBefore, after: await video() };
  };

  try {
    const first = layFakeRound('2', 3, 1);
    ok = rec.step('a first fake Dealer round is laid and revealed', await first.done === 0, first) && ok;
    if (!ok) return 1;

    await page.goto(baseUrl, { waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
    ok = rec.step('the lobby is ready, logged out', await waitFor(page, () => {
      const s = window.__xd && window.__xd.lobbyState();
      const popups = window.__xd && window.__xd.cls('PopupController');
      return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
    }, null, BOOT_TIMEOUT_MS)) && ok;
    if (!ok) return 1;
    await page.evaluate(() => { const lobby = window.__xd.lobby(); lobby.btn_register.node.emit('click', lobby.btn_register); });
    ok = rec.step('the register popup opens', await waitFor(page, () => Boolean(window.__xd.any('RegisterPopup')), null, STEP_TIMEOUT_MS)) && ok;
    if (!ok) return 1;
    await page.evaluate((p) => {
      const r = window.__xd.any('RegisterPopup');
      r.edtBox_username.string = p.username;
      r.edtBox_password.string = p.password;
      r.edtBox_retype_password.string = p.password;
      r.edtBox_displayname.string = p.displayName;
      r.registerAcc();
    }, player);
    ok = rec.step('signed up', await waitFor(page, () => window.__xd.lobbyState().loggedIn, null, STEP_TIMEOUT_MS)) && ok;
    if (!ok) return 1;

    await page.evaluate((gid) => window.__xd.playGame(gid), GAME);
    ok = rec.step(`the game ${GAME} opens: /ws/c5-live tells 100`, Boolean(await waitUntil(() => rec.frames.find((f) => f.code === 100), JOIN_TIMEOUT_MS))) && ok;
    if (!ok) return 1;
    ok = rec.step('the video loads on its ticket and plays: the iframe on screen, one ticket asked', await waitFor(page, () => {
      const v = window.__xd.video();
      return v.has && v.showing && /\/e2e-player\/1\.html\?stream-name=/.test(v.src || '');
    }, null, STEP_TIMEOUT_MS) && rec.tickets.length === 1, { video: await video(), tickets: rec.tickets }) && ok;
    ok = rec.step('the game is on screen with its seven gates, the loading view gone', await waitFor(page, () => window.__xd.gates() === 7 && !window.__xd.loading().black, null, STEP_TIMEOUT_MS)) && ok;
    if (!ok) return 1;
    await page.evaluate(() => window.__xd.markIframe('first'));

    // A line and a tip of the player's own in the chat box, each once (patches #43/#44: the box draws each line once).
    const histories = () => rec.chatFrames.filter((f) => f.type === 'BACK_ROOM_DATA');
    // Live polish #1 (538f4704): the tip names the dealer, "<amount>-<dealer>"; the page's chat item shows "đã tip <dealer>".
    let tipWord = null;
    const boxOnce = (c) => c.held === 2 && c.shown.length === 2 && c.shown[0].includes('Lẻ đi ae') && !c.shown[1].includes('Lẻ đi ae')
      && Boolean(tipWord) && c.shown[1].includes(tipWord);
    await page.evaluate(() => window.__xd.say('Lẻ đi ae'));
    const said = await waitUntil(() => rec.chatFrames.find((f) => f.type === 'BACK_MESSAGE' && f.body?.message === 'Lẻ đi ae'), STEP_TIMEOUT_MS);
    await page.evaluate(() => window.__xd.tip(10_000));
    const tipped = await waitUntil(() => rec.chatFrames.find((f) => f.type === 'BACK_USER_EVENT' && f.body?.type === 'DEALER_TIPS'), STEP_TIMEOUT_MS);
    const tipDealer = tipped?.body?.message?.split('-').slice(1).join('-');
    tipWord = tipDealer ? `tip ${tipDealer}` : null;
    ok = rec.step('a chat line and a tip of 10,000: the box shows the line, then the tip, each once', Boolean(said) && Boolean(tipped)
      && tipped.body.message.startsWith('10000-') && Boolean(tipWord) && await waitFor(page, (word) => {
        const c = window.__xd.chat();
        return c.held === 2 && c.shown.length === 2 && c.shown[0].includes('Lẻ đi ae') && !c.shown[1].includes('Lẻ đi ae') && c.shown[1].includes(word);
      }, tipWord, STEP_TIMEOUT_MS), { tipped, chat: await page.evaluate(() => window.__xd.chat()), histories: histories().length }) && ok;
    await shot('1-playing');

    // After a reconnect the chat socket is new and the room sends its whole history again (BACK_ROOM_DATA): the box must draw it in place of
    // what it showed — the line and the tip still once each. The original pushed the history onto the lines it held (both shown twice).
    const chatAfterReconnect = async (loads) => {
      const loaded = await waitUntil(() => histories().length >= loads, STEP_TIMEOUT_MS);
      await sleep(1_000);
      const last = histories().at(-1);
      const messages = last?.body?.messages ?? [];
      return {
        loaded: Boolean(loaded),
        histories: histories().length,
        history: messages.map((m) => `${m.type}:${m.message}`),
        historyHasBoth: messages.some((m) => m.type === 'MESSAGE' && m.message === 'Lẻ đi ae') && messages.some((m) => m.type === 'DEALER_TIPS'),
        chat: await page.evaluate(() => window.__xd.chat()),
      };
    };

    // 1. A short hide and show: the video kept, no black screen, the sockets resynced behind it.
    const loadsBeforeShort = histories().length;
    const short = await hideAndShow(3_000);
    ok = rec.step('a hide closes the game socket and keeps the video (the same iframe, its src, _hasVideo)',
      short.gameClosed && short.whileHidden.has && short.whileHidden.mark === 'first' && /\/e2e-player\/1\.html/.test(short.whileHidden.src || ''), short) && ok;
    ok = rec.step('the show: no black screen, the game socket reconnects behind it (a new /ws/c5-live tells 100)',
      !short.loading.black && short.loading.samples > 50 && short.reconnected, short) && ok;
    ok = rec.step('the show: the same video plays on — the same iframe and src, no new ticket',
      short.tickets === 0 && short.after.has && short.after.showing && short.after.mark === 'first' && /\/e2e-player\/1\.html/.test(short.after.src || ''), short) && ok;
    ok = rec.step('the table is back: seven gates', await waitFor(page, () => window.__xd.gates() === 7, null, STEP_TIMEOUT_MS)) && ok;
    const chatShort = await chatAfterReconnect(loadsBeforeShort + 1);
    ok = rec.step('back on the tab, the room sends its history again (line and tip in it): the box still shows the line and the tip once each',
      chatShort.loaded && chatShort.historyHasBoth && boxOnce(chatShort.chat), chatShort) && ok;
    await shot('2-short');

    // 2. Hidden longer than the 2 minutes, the page's timers not run (as a phone does): the show frees the video and loads it anew.
    const loadsBeforeLong = histories().length;
    const long = await hideAndShow(1_000, () => page.evaluate(() => window.__xd.moveClockOn(180_000)));
    ok = rec.step('back after 3 minutes (the check on show): the video loads anew on a second ticket, still no black screen',
      !long.loading.black && long.reconnected && long.tickets === 1 && long.after.has && /\/e2e-player\/2\.html/.test(long.after.src || '')
      && await waitFor(page, () => window.__xd.video().showing, null, STEP_TIMEOUT_MS), long) && ok;
    const chatLong = await chatAfterReconnect(loadsBeforeLong + 1);
    ok = rec.step('a second return, the history sent a third time: the line and the tip still once each',
      chatLong.loaded && chatLong.historyHasBoth && boxOnce(chatLong.chat), chatLong) && ok;

    // 3. The 2-minute timer while hidden (made 1.5 s): the video is freed while hidden, and loads anew on show.
    await page.evaluate(() => window.__xd.shortenFreeTimer(true));
    const timed = await hideAndShow(3_000);
    await page.evaluate(() => window.__xd.shortenFreeTimer(false));
    ok = rec.step('hidden past the timer: the video is freed while hidden (no url, _hasVideo off), loads anew on show, no black screen',
      !timed.whileHidden.has && !timed.whileHidden.url && !timed.loading.black && timed.reconnected && timed.tickets === 1
      && /\/e2e-player\/3\.html/.test(timed.after.src || ''), timed) && ok;
    await shot('3-timed');

    // 4. The original handlers: the owner's bug — the black screen and the video reloaded — which the checks above would have seen.
    await waitFor(page, () => window.__xd.video().has && window.__xd.video().showing, null, STEP_TIMEOUT_MS);
    await page.evaluate(() => window.__xd.markIframe('before-original'));
    await page.evaluate(() => window.__xd.original());
    const original = await hideAndShow(2_000);
    ok = rec.step('with the original handlers back, a hide and show puts up the black screen and reloads the video (the bug the checks see)',
      original.loading.black && !original.whileHidden.has && original.tickets >= 1, original) && ok;
    await shot('4-original');

    const errors = rec.pageErrors.filter((e) => !/livestream|video|stream-token|webview|player/i.test(e.text));
    ok = rec.step('no page error', errors.length === 0, rec.pageErrors.slice(0, 10)) && ok;
    return ok ? 0 : 1;
  } catch (error) {
    rec.step('the flow ran to its end', false, { error: `${error.name}: ${error.message}`.slice(0, 500) });
    return 1;
  } finally {
    await fs.writeFile(path.join(artifacts, `xocdiac5-tab-${GAME}.json`), JSON.stringify(rec, null, 1));
    await browser.close();
  }
}

process.exit(await main());
