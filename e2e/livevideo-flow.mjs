#!/usr/bin/env node
// Client patch #39 (the live videos' sound, docs/VA-CLIENT.md) on the REAL client, on this machine: run by e2e/livevideo-local.mjs. Tài Xỉu
// Live (305) as the player opens it from the lobby — signed up, playGame, /ws/tx-live subscribes (1950), the page asks auth-stream for its
// ticket and loads the operator's player page (here the stub, another origin) in the WebView's iframe:
//   * desktop Chrome: the frame loads the ticket's page with stream-name and jwtoken, may autoplay (allow delegated, seen from inside the
//     frame), and is told nothing about its sound — the operator's page turns the sound on by itself (C3a.2's V0 P4; patch (b) and (c));
//   * a WebView made on an INACTIVE node, its URL set before the node turns active — the path where Cocos 3.6.3 makes the iframe late and
//     loads the URL at once (web-view.ts __preload) — still ends up on a page that may autoplay (patch (b): allowLiveVideo through
//     System.import of the base bundle's own module);
//   * an iPhone (its user agent, Cocos then says iOS): the page is told "messagetogame://soundOff('')" — what Xóc Đĩa sends, which makes
//     the operator's page show its "off" icon — never only "soundOff", and asks for the muted page (isMuted=1) (patch (a)).
//
// Environment:
//   BASE_URL, STUB_ORIGIN, E2E_FAKE_TICKET   set by e2e/livevideo-local.mjs
//   E2E_ARTIFACTS_DIR   where to write the artifacts
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const TAIXIU_LIVE = 305;
const BOOT_TIMEOUT_MS = 90_000;
const STEP_TIMEOUT_MS = 20_000;
const JOIN_TIMEOUT_MS = 90_000;
const VIDEO_TIMEOUT_MS = 30_000;
const IPHONE = 'Mozilla/5.0 (iPhone; CPU iPhone OS 17_5 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.5 Mobile/15E148 Safari/604.1';

const baseUrl = process.env.BASE_URL;
const stubOrigin = process.env.STUB_ORIGIN;
const fakeTicket = process.env.E2E_FAKE_TICKET;
const artifacts = process.env.E2E_ARTIFACTS_DIR;
if (!baseUrl || !stubOrigin || !fakeTicket || !artifacts) {
  console.error('BASE_URL, STUB_ORIGIN, E2E_FAKE_TICKET and E2E_ARTIFACTS_DIR are required (run e2e/livevideo-local.mjs)');
  process.exit(2);
}

const started = Date.now();
const rec = {
  steps: [],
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
    const value = await test();
    if (value) return value;
    if (Date.now() >= until) return null;
    await sleep(everyMs);
  }
}

// Runs in the page before any of its scripts: the client's own objects, found by their registered class names (taixiulive-flow.mjs).
function pageHelpers() {
  window.__lv = {
    cls(name) { return window.cc && cc.js.getClassByName(name); },
    component(name) {
      const cls = this.cls(name);
      const scene = window.cc && cc.director.getScene();
      return cls && scene ? scene.getComponentsInChildren(cls).find((c) => c.node && c.node.activeInHierarchy) || null : null;
    },
    digits(text) { const d = String(text ?? '').replace(/\D/g, ''); return d === '' ? null : Number(d); },
    lobby() { const c = this.cls('LobbyViewController'); return c ? c.instance : null; },
    lobbyState() {
      const lobby = this.lobby();
      return { ready: Boolean(lobby), loggedIn: Boolean(lobby && lobby.loggedin_node && lobby.loggedin_node.active), name: lobby && lobby.lb_name ? lobby.lb_name.string : null };
    },
    // The iframes the page holds, as Cocos made them: the src and allow ATTRIBUTES.
    frames() { return [...document.querySelectorAll('iframe')].map((f) => ({ src: f.getAttribute('src'), allow: f.getAttribute('allow') })); },
  };
}

/** The stub's frame whose URL matches, once it is there: what it was told, whether it may autoplay, its query. */
async function stubFrame(page, test, timeoutMs) {
  const frame = await waitUntil(() => page.frames().find((f) => f.url().startsWith(stubOrigin) && test(new URL(f.url()))), timeoutMs);
  if (!frame) return null;
  try {
    await frame.waitForFunction(() => Array.isArray(window.__got), null, { timeout: STEP_TIMEOUT_MS });
  } catch {
    return null;
  }

  return frame;
}

const read = (frame) => frame.evaluate(() => ({ got: window.__got.slice(), allowsAutoplay: window.__allowsAutoplay, query: window.__query }));

/** A new player in its own context: boots the client, signs up, opens Tài Xỉu Live; the page once 1950 has come. */
async function openTaiXiuLive(browser, label, userAgent) {
  const context = await browser.newContext({ viewport: { width: 1280, height: 720 }, serviceWorkers: 'block', ignoreHTTPSErrors: true, ...(userAgent ? { userAgent } : {}) });
  context.on('weberror', (e) => rec.pageErrors.push({ atMs: rec.now(), label, text: `${e.error().name}: ${e.error().message}`.slice(0, 500) }));
  await context.addInitScript(pageHelpers);
  const page = await context.newPage();
  page.on('dialog', (d) => d.dismiss().catch(() => {}));
  let subscribed = false;
  page.on('websocket', (ws) => {
    if (new URL(ws.url()).pathname !== '/ws/tx-live') return;
    ws.on('framereceived', (event) => {
      try {
        const frame = JSON.parse(typeof event.payload === 'string' ? event.payload : Buffer.from(event.payload).toString('utf8'));
        if (Array.isArray(frame) && frame[0] === 5 && frame[1]?.cmd === 1950) subscribed = true;
      } catch {
        // not JSON: nothing of 1950
      }
    });
  });

  const stamp = String(Date.now()).slice(-6);
  const player = { username: `lv${label}${stamp}`.slice(0, 15), password: 'secret123', displayName: `lvd${label}${stamp}`.slice(0, 15) };
  await page.goto(baseUrl, { waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
  let ok = rec.step(`${label}: the lobby is ready, logged out`, await waitFor(page, () => {
    const s = window.__lv && window.__lv.lobbyState();
    const popups = window.__lv && window.__lv.cls('PopupController');
    return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
  }, null, BOOT_TIMEOUT_MS));
  if (!ok) return { context, page, ok };
  await page.evaluate(() => { const lobby = window.__lv.lobby(); lobby.btn_register.node.emit('click', lobby.btn_register); });
  ok = rec.step(`${label}: the register popup opens`, await waitFor(page, () => Boolean(window.__lv.component('RegisterPopup')), null, STEP_TIMEOUT_MS));
  if (!ok) return { context, page, ok };
  await page.evaluate((p) => {
    const r = window.__lv.component('RegisterPopup');
    r.edtBox_username.string = p.username;
    r.edtBox_password.string = p.password;
    r.edtBox_retype_password.string = p.password;
    r.edtBox_displayname.string = p.displayName;
    r.registerAcc();
  }, player);
  ok = rec.step(`${label}: signed up`, await waitFor(page, (name) => {
    const s = window.__lv.lobbyState();
    return s.loggedIn && s.name === name;
  }, player.displayName, STEP_TIMEOUT_MS), await page.evaluate(() => window.__lv.lobbyState()));
  if (!ok) return { context, page, ok };
  await page.evaluate((gid) => window.__lv.lobby().playGame(gid), TAIXIU_LIVE);
  ok = rec.step(`${label}: Tài Xỉu Live opens and subscribes (1950)`, Boolean(await waitUntil(() => subscribed, JOIN_TIMEOUT_MS)));
  return { context, page, ok };
}

async function main() {
  await fs.mkdir(artifacts, { recursive: true });
  const browser = await chromium.launch({ headless: process.env.E2E_HEADED !== '1' });
  let ok = true;
  try {
    // ---- Desktop Chrome: the ticket's page, allowed to autoplay, told nothing about its sound.
    const desktop = await openTaiXiuLive(browser, 'pc', null);
    ok = desktop.ok && ok;
    if (!desktop.ok) return 1;
    const video = await stubFrame(desktop.page, (url) => url.pathname.endsWith('/stub_tx.html'), VIDEO_TIMEOUT_MS);
    ok = rec.step('pc: the video frame loads the ticket\'s operator page (the stub, another origin)', Boolean(video),
      { frames: await desktop.page.evaluate(() => window.__lv.frames()) }) && ok;
    if (!video) return 1;
    const query = new URLSearchParams(new URL(video.url()).search);
    ok = rec.step('pc: with the ticket\'s stream-name and jwtoken, and isMuted=0', query.get('stream-name') === 'stream-305' && query.get('jwtoken') === fakeTicket
      && query.get('isMuted') === '0', { streamName: query.get('stream-name'), jwtokenIsTheTicket: query.get('jwtoken') === fakeTicket, isMuted: query.get('isMuted') }) && ok;
    const element = (await desktop.page.evaluate(() => window.__lv.frames())).find((f) => (f.src ?? '').includes('/stub_tx.html'));
    ok = rec.step('pc: the iframe carries allow="autoplay; fullscreen; encrypted-media"', element?.allow === 'autoplay; fullscreen; encrypted-media', element) && ok;
    await sleep(3_000);
    const pc = await read(video);
    ok = rec.step('pc: the page may autoplay — the operator\'s page turns its sound on by itself (allowsFeature autoplay)', pc.allowsAutoplay === true, pc) && ok;
    ok = rec.step('pc: the page is told nothing of "soundOff" (sound on where the browser lets it)', !pc.got.some((m) => m.includes('soundOff')), pc.got) && ok;
    await desktop.page.screenshot({ path: path.join(artifacts, 'pc.png') }).catch(() => {});

    // ---- A WebView made on an inactive node, its URL set before the node turns active (Cocos makes the iframe late and loads at once).
    const probe = await desktop.page.evaluate(async (stub) => {
      let mod;
      try {
        mod = await window.System.import('chunks:///_virtual/GameConfigManager.ts');
      } catch (e) {
        return { error: `System.import: ${e.message}` };
      }

      const config = mod && mod.GameConfigManager;
      if (!config || typeof config.allowLiveVideo !== 'function') return { error: 'no GameConfigManager.allowLiveVideo', keys: mod ? Object.keys(mod) : null };
      // The engine's own classes, by their registered names; the WebView's from the controller's own webview if need be.
      const ctrl = window.__lv.cls('TaiXiuLiveStreamController')?.getInstance?.();
      const WebView = cc.js.getClassByName('cc.WebView') || ctrl?.webView?.constructor;
      const UITransform = cc.js.getClassByName('cc.UITransform');
      if (!WebView || !UITransform) return { error: 'no WebView or UITransform class', webView: Boolean(WebView), uiTransform: Boolean(UITransform) };
      const parent = ctrl?.webView?.node?.parent || cc.director.getScene().children[0];
      const node = new cc.Node('livevideo-probe');
      node.active = false;
      node.addComponent(UITransform);
      const view = node.addComponent(WebView);
      parent.addChild(node);
      const before = view.nativeWebView;
      config.allowLiveVideo(view);
      view.url = `${stub}/internal/livestream_page/stub_probe.html?probe=1`;
      node.active = true;
      const made = view.nativeWebView;
      return { noIframeBefore: before === null, made: Boolean(made), allow: made && made.getAttribute('allow'), src: made && made.getAttribute('src') };
    }, stubOrigin);
    ok = rec.step('late iframe: the WebView had no iframe while its node was inactive (the base bundle\'s module reached)', probe.noIframeBefore === true && probe.made === true, probe) && ok;
    ok = rec.step('late iframe: the iframe Cocos made carries allow', probe.allow === 'autoplay; fullscreen; encrypted-media', probe) && ok;
    const late = await stubFrame(desktop.page, (url) => url.searchParams.get('probe') === '1', VIDEO_TIMEOUT_MS);
    await sleep(1_000);
    const lateState = late ? await read(late) : null;
    ok = rec.step('late iframe: the page it ends on may autoplay (loaded again under the attribute)', lateState?.allowsAutoplay === true, lateState) && ok;
    await desktop.context.close();

    // ---- An iPhone: the page is told to show its "off" icon; the muted page.
    const phone = await openTaiXiuLive(browser, 'ios', IPHONE);
    ok = phone.ok && ok;
    if (!phone.ok) return 1;
    const phoneVideo = await stubFrame(phone.page, (url) => url.pathname.endsWith('/stub_tx.html'), VIDEO_TIMEOUT_MS);
    ok = rec.step('ios: the video frame loads the operator page', Boolean(phoneVideo), { frames: await phone.page.evaluate(() => window.__lv.frames()) }) && ok;
    if (!phoneVideo) return 1;
    ok = rec.step('ios: isMuted=1 (Apple lets no sound start but by a tap on the video)', new URL(phoneVideo.url()).searchParams.get('isMuted') === '1',
      phoneVideo.url().replace(fakeTicket, '<ticket>')) && ok;
    const told = await waitUntil(async () => (await read(phoneVideo)).got.includes("messagetogame://soundOff('')"), STEP_TIMEOUT_MS, 200);
    const ios = await read(phoneVideo);
    ok = rec.step('ios: the page is told "messagetogame://soundOff(\'\')" — it shows its "off" icon, a tap turns the sound on', Boolean(told), ios.got) && ok;
    ok = rec.step('ios: never a bare "soundOff" (that only muted the page, with no icon)', !ios.got.includes('soundOff'), ios.got) && ok;
    await phone.page.screenshot({ path: path.join(artifacts, 'ios.png') }).catch(() => {});
    await phone.context.close();

    const errors = rec.pageErrors.filter((e) => !/nanoplayer/i.test(e.text));
    ok = rec.step('no page error', errors.length === 0, errors.slice(0, 10)) && ok;
  } catch (error) {
    ok = false;
    rec.step('the flow ran to its end', false, { error: `${error.name}: ${error.message}`.slice(0, 500) });
  } finally {
    await browser.close();
    await fs.writeFile(path.join(artifacts, 'livevideo.json'), JSON.stringify(rec, null, 2));
  }

  const passed = rec.steps.filter((s) => s.ok).length;
  console.log(`${ok ? 'PASS' : 'FAIL'} ${passed}/${rec.steps.length}`);
  return ok ? 0 : 1;
}

process.exit(await main());
