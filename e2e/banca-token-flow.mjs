#!/usr/bin/env node
// Acceptance harness for client patch #31 (docs/VA-CLIENT.md): a cc30 game opens on a renewed lobby token. The real web client, one headless
// browser on this machine, against a real game host and database started here (e2e/banca-token-local.mjs). The page is never reloaded:
//   1. a player signs up and opens Chắn (a socket.io cc30 game, gid 408) from the lobby (its own playGame): it joins;
//   2. back in the lobby, every access token of the player runs out (the database's expires_at, as 15 minutes would) and the game host restarts
//      (as a deploy does): the open cc30 socket reconnects with its dead token and is refused;
//   3. Chắn opens again: it joins (client-join-game-result) — the patched lobby renewed the token first, initSocket took the new one;
//   4. back in the lobby, the tokens run out again; Bắn Cá (gid 400, the fish's gf lobby on /ws/banca) opens: its lobby login is answered (1001),
//      never kicked (3000);
//   5. the player enters room 1: the board (2002) and, every 250 ms for 15 s, the fish the client holds (SpineFish1993, SpriteFish1993), where
//      and how opaque; at 1, 5, 10 and 15 s a shot and what the fish draw with and what is drawn over them (fish-detail-*.json). Before client
//      patch #32 the fish were held, placed and opaque at once, and not drawn (their materials' effects were lost: docs/THIET-KE-BAN-CA.md §18);
//      e2e/banca-fish-flow.mjs checks what they draw.
// The control: an unpatched build (E2E_CLIENT_ROOT of e2e/banca-token-local.mjs), or the patched one with every renewal blocked (E2E_BLOCK_RENEWAL=1:
// the request is aborted; the game opens after the patch's wait, on the dead token) — steps 3 and 4 must fail.
//
// Environment:
//   BASE_URL            the site (e2e/banca-token-local.mjs sets it)
//   E2E_PG              the database's connection, for psql (a libpq URL): only the harness's own database
//   E2E_CONTROL_URL     the runner's control port (POST /restart-host)
//   E2E_ARTIFACTS_DIR   where to write the artifacts (default ./e2e-artifacts/banca-token-<UTC stamp>)
//   E2E_CHROME          the browser (default the machine's Chrome)
//   E2E_BLOCK_RENEWAL   1: the control above
//   E2E_HEADFUL         1: a window on the machine's GPU instead of headless swiftshader
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';
import { Recorder, psql, attach, waitFor, shot, sleep } from './xihoanggia-flow.mjs';

const CHAN = 408;
const BAN_CA = 400;
const BOOT_MS = 180_000;
const STEP_MS = 30_000;
const JOIN_MS = 120_000;

function pageHelpers() {
  // The client's own logs (the console policy keeps them with localStorage.debug = '1').
  try { localStorage.setItem('debug', '1'); } catch { /* none */ }
  window.__calls = [];
  Object.defineProperty(document, 'hidden', { configurable: true, get: () => false });
  Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => 'visible' });
  window.__t = {
    cls(name) { return window.cc && cc.js.getClassByName(name); },
    all(name) {
      const cls = this.cls(name);
      const scene = window.cc && cc.director.getScene();
      return cls && scene ? scene.getComponentsInChildren(cls) : [];
    },
    component(name) { return this.all(name).find((c) => c.node && c.node.activeInHierarchy) || null; },
    lobby() { const c = this.cls('LobbyViewController'); return c ? c.instance : null; },
    lobbyState() {
      const lobby = this.lobby();
      const shown = Boolean(lobby && lobby.node && lobby.node.isValid && lobby.node.activeInHierarchy);
      return { ready: Boolean(lobby), shown, loggedIn: Boolean(lobby && lobby.loggedin_node && lobby.loggedin_node.active), name: lobby && lobby.lb_name ? lobby.lb_name.string : null };
    },
    // The fish the client holds, and how many of them are on the 1280x720 design screen (their node's world position).
    fish() {
      const held = [...this.all('SpineFish1993'), ...this.all('SpriteFish1993')].filter((f) => f.node && f.node.activeInHierarchy);
      let onScreen = 0;
      for (const f of held) {
        const p = f.node.worldPosition;
        if (p && p.x >= 0 && p.x <= 1280 && p.y >= 0 && p.y <= 720) onScreen++;
      }
      // Shown: every renderable of the fish opaque (utils2.setOpacity writes its colour's alpha) and no ancestor faded out.
      let shown = 0;
      for (const f of held) {
        if (this.alphaOf(f.node) > 0) shown++;
      }
      return { held: held.length, onScreen, shown };
    },
    // The alpha a fish is drawn with: its renderables' colour alpha (the least), times every UIOpacity from it up to the scene.
    alphaOf(node) {
      // The engine's classes by their registered names: cc.UIOpacity and sp.Skeleton are not on the build's globals (getComponent(undefined): error 3804).
      const sprite = cc.js.getClassByName('cc.Sprite');
      const skeleton = cc.js.getClassByName('sp.Skeleton');
      const renderables = [...(sprite ? node.getComponentsInChildren(sprite) : []), ...(skeleton ? node.getComponentsInChildren(skeleton) : [])].filter((r) => r.enabled && r.node.activeInHierarchy);
      if (renderables.length === 0) return -1;
      let alpha = Math.min(...renderables.map((r) => r.color.a)) / 255;
      for (let n = node; n; n = n.parent) {
        const o = (cc.js.getClassByName('cc.UIOpacity') ? n.getComponent(cc.js.getClassByName('cc.UIOpacity')) : null);
        if (o) alpha *= o.opacity / 255;
      }
      return Math.round(alpha * 255);
    },
    // The fish as the client moves them: drawn alpha, position, its path's clock and the window it shows them in; and the faded ancestors.
    fishDetail() {
      const held = [...this.all('SpineFish1993'), ...this.all('SpriteFish1993')].filter((f) => f.node && f.node.activeInHierarchy);
      const faded = [];
      const first = held[0];
      for (let n = first && first.node; n; n = n.parent) {
        const o = (cc.js.getClassByName('cc.UIOpacity') ? n.getComponent(cc.js.getClassByName('cc.UIOpacity')) : null);
        faded.push({ name: n.name, active: n.active, opacity: o ? o.opacity : null, scale: [n.scale.x, n.scale.y] });
      }
      // The game's node tree around the fish, in draw order: what is drawn over them.
      const tree = (n, depth) => ({
        name: n.name, active: n.active, at: n.getSiblingIndex(), layer: n.layer,
        components: n.components.map((c) => c.constructor && (c.constructor.__classname__ || c.constructor.name)).filter(Boolean),
        children: depth > 0 ? n.children.map((c) => tree(c, depth - 1)) : n.children.length,
      });
      let game = first && first.node;
      while (game && game.name !== 'ktfGame1993_1' && game.parent) game = game.parent;
      const cameras = (window.cc && cc.director.getScene()) ? cc.director.getScene().getComponentsInChildren(cc.js.getClassByName('cc.Camera')).map((c) => ({ node: c.node.name, visibility: c.visibility, priority: c.priority, enabled: c.enabled && c.node.activeInHierarchy })) : [];
      return {
        ancestors: faded,
        tree: game ? tree(game, 3) : null,
        // What MidLayer and AboveLayer (drawn after the fish) hold: every active node with a sprite, its frame and size.
        over: (() => {
          const sprite = cc.js.getClassByName('cc.Sprite');
          const transform = cc.js.getClassByName('cc.UITransform');
          const out = [];
          const layers = game ? game.getComponentsInChildren(transform).map((t) => t.node).filter((n) => n.name === 'MidLayer' || n.name === 'AboveLayer') : [];
          for (const layer of layers) {
            for (const s of layer.getComponentsInChildren(sprite)) {
              if (!s.node.activeInHierarchy || !s.enabled) continue;
              const t = s.node.getComponent(transform);
              let drawn = s.color.a / 255;
              const opacity = cc.js.getClassByName('cc.UIOpacity');
              for (let n = s.node; n && opacity; n = n.parent) { const o = n.getComponent(opacity); if (o) drawn *= o.opacity / 255; }
              out.push({ layer: layer.name, node: s.node.name, parent: s.node.parent && s.node.parent.name, frame: s.spriteFrame ? s.spriteFrame.name : null, size: t ? [Math.round(t.width * s.node.worldScale.x), Math.round(t.height * s.node.worldScale.y)] : null, alpha: s.color.a, drawn: Math.round(drawn * 255), at: [Math.round(s.node.worldPosition.x), Math.round(s.node.worldPosition.y)] });
            }
          }
          return out;
        })(),
        // What each of the first fish draws with: a sprite's frame and texture, a skeleton's data and animation.
        drawn: held.slice(0, 8).map((f) => {
          const sprite = cc.js.getClassByName('cc.Sprite');
          const skeleton = cc.js.getClassByName('sp.Skeleton');
          const parts = [];
          for (const r of (sprite ? f.node.getComponentsInChildren(sprite) : [])) {
            const frame = r.spriteFrame;
            parts.push({ type: 'sprite', node: r.node.name, enabled: r.enabled, active: r.node.activeInHierarchy, frame: frame ? frame.name : null, texture: frame && frame.texture ? [frame.texture.width, frame.texture.height] : null, scale: [r.node.worldScale.x, r.node.worldScale.y] });
          }
          for (const r of (skeleton ? f.node.getComponentsInChildren(skeleton) : [])) {
            parts.push({ type: 'spine', node: r.node.name, enabled: r.enabled, active: r.node.activeInHierarchy, data: r.skeletonData ? r.skeletonData.name : null, animation: r.animation || null, scale: [r.node.worldScale.x, r.node.worldScale.y] });
          }
          return { id: f._FishID, kind: f._FishKind, parts };
        }),
        cameras,
        fishLayer: first ? first.node.layer : null,
        fish: held.slice(0, 40).map((f) => {
          const m = f.movePath || {};
          const p = f.node.worldPosition;
          return {
            id: f._FishID, kind: f._FishKind, buildTick: f._buildTick, timeLost: f._timeLost, alpha: this.alphaOf(f.node), x: Math.round(p.x), y: Math.round(p.y),
            path: { current: m.currentTime, spent: m._timeSpent, real: m.realDuration, duration: m.pathDuration, visible: m.visibleTime },
          };
        }),
      };
    },
    toast() { const c = this.cls('NotiView'); const n = c && (c.instance || (c.getInstance && c.getInstance())); return n && n.message ? n.message.string : null; },
    // Every call of the lobby's two game openers, with when.
    watchOpeners() {
      const cls = this.cls('LobbyViewController');
      if (!cls || cls.prototype.__watched) return Boolean(cls);
      for (const name of ['playGame', 'backToPlayGame']) {
        const original = cls.prototype[name];
        cls.prototype[name] = function (...args) {
          window.__calls.push({ name, gid: args[0], at: Date.now() });
          return original.apply(this, args);
        };
      }
      cls.prototype.__watched = true;
      return true;
    },
  };
}

/** The request id of a gf frame (MessagePack {requestId, content}, the key first: 0x82 0xa9 "requestId" then the integer). */
function gfRequestId(payload) {
  const b = Buffer.isBuffer(payload) ? payload : Buffer.from(String(payload));
  if (b.length < 12 || b[0] !== 0x82 || b[1] !== 0xa9 || b.toString('latin1', 2, 11) !== 'requestId') return null;
  const t = b[11];
  if (t < 0x80) return t;
  if (t === 0xcc) return b[12];
  if (t === 0xcd) return b.readUInt16BE(12);
  if (t === 0xce) return b.readUInt32BE(12);
  return null;
}

function attachGf(page, rec) {
  rec.gf = [];
  rec.renewals = [];
  page.on('websocket', (ws) => {
    const url = new URL(ws.url());
    if (!url.pathname.startsWith('/ws/banca')) return;
    rec.gfSockets = (rec.gfSockets ?? 0) + 1;
    ws.on('framesent', (f) => rec.gf.push({ atMs: rec.now(), direction: 'out', id: gfRequestId(f.payload) }));
    ws.on('framereceived', (f) => rec.gf.push({ atMs: rec.now(), direction: 'in', id: gfRequestId(f.payload) }));
  });
  rec.console = [];
  rec.fishFiles = 0;
  page.on('request', (request) => {
    const url = new URL(request.url());
    if (url.searchParams.get('command') === 'refreshToken') rec.renewals.push({ atMs: rec.now() });
    if (url.pathname.includes('cc30-fish4-1993')) rec.fishFiles++;
  });
  page.on('console', (m) => rec.console.push({ atMs: rec.now(), type: m.type(), text: m.text().slice(0, 400) }));
  rec.failed = [];
  page.on('requestfailed', (r) => rec.failed.push({ atMs: rec.now(), url: r.url().slice(0, 200), failure: r.failure() && r.failure().errorText }));
}

async function gfHeard(rec, id, since, timeoutMs) {
  const until = Date.now() + timeoutMs;
  while (Date.now() < until) {
    const found = rec.gf.find((m) => m.direction === 'in' && m.id === id && m.atMs >= since);
    if (found) return found;
    await sleep(100);
  }
  return null;
}

/** Every access token of the player runs out, as 15 minutes would: how many there were. */
function expireTokens(playerId) {
  return Number(psql(`WITH x AS (UPDATE identity.access_token SET expires_at = now() - interval '1 second' WHERE login_id IN (SELECT id FROM identity.login WHERE player_id = ${playerId}) RETURNING 1) SELECT count(*) FROM x`));
}

async function backToLobby(page, rec, label) {
  await page.evaluate(() => cc.director.emit('INTEGRATION_BACK_TO_LOBBY'));
  const shown = rec.step(label, await waitFor(page, () => { const s = window.__t.lobbyState(); return s.shown && s.loggedIn; }, null, JOIN_MS), await page.evaluate(() => window.__t.lobbyState()).catch(() => null));
  // The lobby releases the game's bundles after it shows; a game opened before that fails at once ("load game scene failed"): settle first.
  await waitFor(page, () => !cc.assetManager.getBundle('cc30-chan-7992') && !cc.assetManager.getBundle('cc30-fish4-1993'), null, STEP_MS);
  await sleep(1_000);
  return shown;
}

let reopenedAt = Infinity;

async function run(page, rec, player) {
  // 1. Sign up; Chắn opens on a fresh token.
  await page.goto(process.env.BASE_URL, { waitUntil: 'commit', timeout: BOOT_MS });
  if (!rec.step('the lobby is ready, logged out', await waitFor(page, () => {
    const s = window.__t && window.__t.lobbyState();
    const popups = window.__t && window.__t.cls('PopupController');
    return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
  }, null, BOOT_MS))) return;
  await page.evaluate(() => {
    const lobby = window.__t.lobby();
    lobby.btn_register.node.emit('click', lobby.btn_register);
  });
  if (!rec.step('the register popup opens', await waitFor(page, () => Boolean(window.__t.component('RegisterPopup')), null, STEP_MS))) return;
  await page.evaluate((p) => {
    const r = window.__t.component('RegisterPopup');
    r.edtBox_username.string = p.username;
    r.edtBox_password.string = p.password;
    r.edtBox_retype_password.string = p.password;
    r.edtBox_displayname.string = p.displayName;
    r.registerAcc();
  }, player);
  if (!rec.step('signed up, logged in', await waitFor(page, (name) => { const s = window.__t.lobbyState(); return s.loggedIn && s.name === name; }, player.displayName, STEP_MS))) return;
  const playerId = psql(`SELECT id FROM identity.player WHERE username = '${player.username}'`);
  rec.step('the lobby\'s openers are watched', await page.evaluate(() => window.__t.watchOpeners()));

  let since = rec.now();
  await page.evaluate((gid) => window.__t.lobby().playGame(gid), CHAN);
  if (!rec.step('1. Chắn opens on a fresh token (client-join-game-result)', await rec.next('in', 'client-join-game-result', null, since, JOIN_MS), { sockets: rec.sockets, errors: rec.pageErrors.slice(-5) })) return;
  await sleep(2_000);
  if (!await backToLobby(page, rec, '1. back in the lobby, the page not reloaded')) return;

  // 2. The tokens run out; the game host restarts, as a deploy does.
  const expired = expireTokens(playerId);
  rec.step('2. the player\'s access tokens ran out', expired > 0, { expired });
  const restarted = await fetch(`${process.env.E2E_CONTROL_URL}/restart-host`, { method: 'POST' });
  if (!rec.step('2. the game host restarted', restarted.ok, { status: restarted.status })) return;
  await sleep(5_000);

  // 3. Chắn opens again, the page not reloaded.
  since = rec.now();
  const renewalsBefore = rec.renewals.length;
  await page.evaluate((gid) => window.__t.lobby().playGame(gid), CHAN);
  const joined = await rec.next('in', 'client-join-game-result', null, since, JOIN_MS);
  reopenedAt = joined ? joined.atMs : Infinity;
  rec.step('3. the lobby asked to renew its token before Chắn opened', rec.renewals.length > renewalsBefore, { renewals: rec.renewals.length - renewalsBefore });
  // A failure here goes on to step 4: the control run (an unpatched build) shows both.
  if (!rec.step('3. Chắn opens again after the restart, on a renewed token (client-join-game-result)', joined, { errors: rec.pageErrors.slice(-5) })) {
    await shot(page, rec, 'chan-after-restart');
  }
  await sleep(2_000);
  if (!await backToLobby(page, rec, '3. back in the lobby, the page not reloaded')) return;

  // 4. The tokens run out again; Bắn Cá opens.
  rec.step('4. the player\'s access tokens ran out again', expireTokens(playerId) > 0);
  since = rec.now();
  const renewalsBeforeFish = rec.renewals.length;
  await page.evaluate((gid) => window.__t.lobby().playGame(gid), BAN_CA);
  const loggedIn = await gfHeard(rec, 1001, since, JOIN_MS);
  const kicked = rec.gf.find((m) => m.direction === 'in' && m.id === 3000 && m.atMs >= since);
  rec.step('4. the lobby asked to renew its token before Bắn Cá opened', rec.renewals.length > renewalsBeforeFish, { renewals: rec.renewals.length - renewalsBeforeFish });
  if (!rec.step('4. Bắn Cá\'s lobby login is answered (1001), never kicked (3000)', loggedIn && !kicked, { gfSockets: rec.gfSockets ?? 0, fishFiles: rec.fishFiles, calls: await page.evaluate(() => window.__calls).catch(() => null), frames: rec.gf.filter((m) => m.atMs >= since).slice(0, 12), errors: rec.pageErrors.slice(-5) })) {
    await shot(page, rec, 'fish-after-expiry');
    return;
  }
  await sleep(1_000);
  rec.step('4. still not kicked a second later', !rec.gf.some((m) => m.direction === 'in' && m.id === 3000 && m.atMs >= since));

  // 5. Room 1: the board, and when the fish show.
  if (!rec.step('5. the fish lobby shows its rooms', await waitFor(page, () => Boolean(window.__t.component('LobbyLayer1993')), null, JOIN_MS))) return;
  since = rec.now();
  await page.evaluate(() => window.__t.component('LobbyLayer1993').onRoomNormalClick());
  const board = await gfHeard(rec, 2002, since, JOIN_MS);
  if (!rec.step('5. room 1 opens: the board (2002)', board, { frames: rec.gf.filter((m) => m.atMs >= since).slice(0, 12) })) return;
  const samples = [];
  for (let t = 0; t <= 15_000; t += 250) {
    samples.push({ t, ...(await page.evaluate(() => window.__t.fish())) });
    if (t === 1_000 || t === 5_000 || t === 10_000 || t === 15_000) {
      await shot(page, rec, `room1-${t}ms`);
      await fs.writeFile(path.join(rec.dir, `fish-detail-${t}ms.json`), JSON.stringify(await page.evaluate(() => window.__t.fishDetail()), null, 1));
    }
    await sleep(250);
  }
  // What the client holds, not what it draws (e2e/banca-fish-flow.mjs checks that): before client patch #32 the fish were placed and opaque at
  // once and not drawn (docs/THIET-KE-BAN-CA.md §18: their materials had lost their effects).
  const first = samples.find((s) => s.onScreen > 0);
  await fs.writeFile(path.join(rec.dir, 'fish-samples.json'), JSON.stringify(samples));
  rec.step('5. the client holds fish on the screen after the board', first, { firstOnScreenMs: first?.t, at1s: samples.find((s) => s.t === 1_000), at5s: samples.find((s) => s.t === 5_000) });

  // The socket left on the dead token, refused at its handshake while the host was down or on the dead token (the symptom on prod) —
  // only until a game opened on the renewed token; nothing else on the page.
  const deadSocket = (e) => /WebSocket connection to '[^']*' failed: (HTTP Authentication failed|Connection closed before receiving a handshake response)/.test(e.text);
  const refused = rec.pageErrors.filter((e) => e.text.includes('HTTP Authentication failed'));
  rec.step('the socket on the dead token was refused only until Chắn opened on the renewed one', refused.every((e) => e.atMs <= reopenedAt), { refused: refused.map((e) => e.atMs), reopenedAt });
  rec.step('the page threw nothing else', rec.pageErrors.filter((e) => !deadSocket(e)).length === 0, rec.pageErrors.filter((e) => !deadSocket(e)).slice(0, 5));
}

async function main() {
  for (const name of ['BASE_URL', 'E2E_PG', 'E2E_CONTROL_URL']) {
    if (!process.env[name]) {
      console.error(`${name} is not set`);
      process.exit(2);
    }
  }
  const stamp = new Date().toISOString().replace(/[:.]/g, '-');
  const dir = process.env.E2E_ARTIFACTS_DIR ? path.join(process.env.E2E_ARTIFACTS_DIR, 'flow') : path.join('e2e-artifacts', `banca-token-${stamp}`);
  await fs.mkdir(dir, { recursive: true });
  const rec = new Recorder(dir);
  const suffix = stamp.slice(11, 19).replace(/-/g, '');
  const player = { username: `tok${suffix}`, password: 'secret123', displayName: `tk${suffix}` };
  const browser = await chromium.launch({
    executablePath: process.env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    // E2E_HEADFUL=1: a window on the machine's GPU instead of headless swiftshader.
    headless: process.env.E2E_HEADFUL !== '1',
    args: process.env.E2E_HEADFUL === '1' ? ['--window-size=1400,800'] : ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist', '--window-size=1400,800'],
  });
  let failed = false;
  let page = null;
  try {
    const context = await browser.newContext({ viewport: { width: 1400, height: 720 }, serviceWorkers: 'block', ignoreHTTPSErrors: true });
    await context.addInitScript(pageHelpers);
    page = await context.newPage();
    attach(page, rec);
    attachGf(page, rec);
    // The control on the patched build: its renewal never answered (as a lost request) — the game opens after the wait, on the dead token.
    if (process.env.E2E_BLOCK_RENEWAL === '1') {
      await page.route((url) => url.searchParams.get('command') === 'refreshToken', (route) => route.abort());
      rec.step('control: every token renewal is blocked', true);
    }
    page.on('pageerror', (e) => rec.pageErrors.push({ atMs: rec.now(), text: `stack: ${String(e.stack ?? '').slice(0, 2_500)}` }));
    await run(page, rec, player);
  } catch (error) {
    rec.step('the run ended by an error', false, String(error?.stack ?? error));
  } finally {
    failed = rec.steps.some((s) => !s.ok) || rec.steps.length === 0;
    if (failed && page) await page.screenshot({ path: path.join(dir, 'at-failure.png') }).catch(() => {});
    await rec.save().catch(() => {});
    await fs.writeFile(path.join(dir, 'gf-frames.json'), JSON.stringify({ gf: rec.gf ?? [], renewals: rec.renewals ?? [] })).catch(() => {});
    await fs.writeFile(path.join(dir, 'console.json'), JSON.stringify(rec.console ?? [])).catch(() => {});
    await fs.writeFile(path.join(dir, 'failed.json'), JSON.stringify(rec.failed ?? [], null, 1)).catch(() => {});
    await browser.close();
  }
  console.log(`${failed ? 'FAIL' : 'PASS'} ${rec.steps.filter((s) => s.ok).length}/${rec.steps.length} — ${dir}`);
  process.exit(failed ? 1 : 0);
}

await main();
