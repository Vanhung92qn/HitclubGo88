#!/usr/bin/env node
// Acceptance harness for client patch #32 (docs/VA-CLIENT.md): the fish are drawn as soon as a player enters a Bắn Cá room, in a desk the player
// opens and in a desk already running. The real web client, headless (swiftshader) unless E2E_HEADFUL=1, against a real game host and database
// started on this machine: e2e/banca-token-local.mjs runs it with E2E_FLOW=banca-fish-flow.mjs.
//   1. player A signs up — the lobby's Bắn Cá icon shows the larger of the two jackpots, both seeded by the host as the game opened
//      (owner 2026-11-08) — opens Bắn Cá (gid 400) from the lobby and enters room 1, alone: the host opens a new desk for A;
//   2. what the fish draw, from 0.25 s to 5 s after the board (2002): the scene is paused (it still draws every frame), the frame's triangles
//      are counted by the graphics device with the fish's own renderers on, then off — the difference is what the fish draw; at 3 and 5 s a shot
//      is taken of each too (A-<t>ms-fish.png, A-<t>ms-nofish.png, and how many pixels differ). The first fish must be drawn within 2 s;
//   3. A stays; 20 s on, player B enters room 1 and is seated at A's desk, running since A opened it;
//   4. the same for B.
// Before the patch (the #31 build) the client held the same fish, placed and opaque, with materials of no pass (their effect null): nothing to
// draw — measured with a page probe (docs/VA-CLIENT.md #32), not by this flow.
//
// Environment:
//   BASE_URL            the site (e2e/banca-token-local.mjs sets it)
//   E2E_PG              the database's connection, for psql (a libpq URL): only the harness's own database
//   E2E_ARTIFACTS_DIR   where to write the artifacts (default ./e2e-artifacts/banca-fish-<UTC stamp>)
//   E2E_CHROME          the browser (default the machine's Chrome)
//   E2E_HEADFUL         1: a window on the machine's GPU instead of headless swiftshader
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';
import { Recorder, psql, attach, waitFor, sleep } from './xihoanggia-flow.mjs';

const BAN_CA = 400;
const BOOT_MS = 180_000;
const STEP_MS = 30_000;
const JOIN_MS = 120_000;
// When to look, after the board: quick looks (the device's count only) until DRAWN_WITHIN_MS, by when the first fish must be drawn; then
// looks with the two shots.
const QUICK_MS = [250, 500, 750, 1_000, 1_500, 2_000];
const SHOT_MS = [3_000, 5_000];
const DRAWN_WITHIN_MS = 2_000;
// How long A's desk runs before B comes.
const RUNNING_MS = 20_000;
// A pixel differs when its three channels move by more than this in all (the shots are PNG, so only the fish themselves move them).
const PIXEL_STEP = 48;

function pageHelpers() {
  // The client's own logs (the console policy keeps them with localStorage.debug = '1').
  try { localStorage.setItem('debug', '1'); } catch { /* none */ }
  Object.defineProperty(document, 'hidden', { configurable: true, get: () => false });
  Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => 'visible' });
  window.__f = {
    // The engine's classes by their registered names (cc.UIOpacity and sp.Skeleton are not on the build's globals).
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
      return { ready: Boolean(lobby), loggedIn: Boolean(lobby && lobby.loggedin_node && lobby.loggedin_node.active), name: lobby && lobby.lb_name ? lobby.lb_name.string : null };
    },
    // What a lobby icon's first jackpot label reads (FullScreenGameItemView.jackpotItemView[0].lbl_jackpot), null for no such icon.
    iconJackpot(gameId) {
      const icon = this.all('FullScreenGameItemView').find((v) => v.gameID === gameId);
      const item = icon && icon.jackpotItemView && icon.jackpotItemView[0];
      return item && item.lbl_jackpot ? item.lbl_jackpot.string : null;
    },
    // The fish the client holds.
    fish() { return [...this.all('SpineFish1993'), ...this.all('SpriteFish1993')].filter((f) => f.node && f.node.activeInHierarchy); },
    // What draws them: the skeletons and sprites under each fish that are on.
    renderers() {
      const kinds = [this.cls('sp.Skeleton'), this.cls('cc.Sprite')].filter(Boolean);
      const out = [];
      for (const f of this.fish()) {
        for (const kind of kinds) {
          for (const r of f.node.getComponentsInChildren(kind)) {
            if (r.enabled && r.node.activeInHierarchy) out.push(r);
          }
        }
      }
      return out;
    },
    // Resolves once n more frames have been drawn.
    frames(n) {
      return new Promise((resolve) => {
        let left = n;
        const drawn = () => {
          left -= 1;
          if (left <= 0) resolve();
          else cc.director.once(cc.Director.EVENT_AFTER_DRAW, drawn);
        };
        cc.director.once(cc.Director.EVENT_AFTER_DRAW, drawn);
      });
    },
    // The last frame as the graphics device counted it (set at its present).
    counted() {
      const device = cc.director.root.device;
      return { triangles: device.numTris, drawCalls: device.numDrawCalls };
    },
    // The scene stops moving and still draws: the frame with the fish on, and what the fish are drawn with.
    async freeze() {
      cc.director.pause();
      await this.frames(3);
      const fish = this.fish();
      const renderers = this.renderers();
      const material = (r) => r.customMaterial || (r.getMaterial ? r.getMaterial(0) : null);
      const onScreen = fish.filter((f) => { const p = f.node.worldPosition; return p.x >= 0 && p.x <= 1280 && p.y >= 0 && p.y <= 720; }).length;
      return {
        ...this.counted(),
        fish: fish.length,
        onScreen,
        renderers: renderers.length,
        // A material without a pass (its effect lost) draws nothing: the cause patch #32 removes.
        withPasses: renderers.filter((r) => { const m = material(r); return Boolean(m && m.passes && m.passes.length > 0); }).length,
        materials: [...new Set(renderers.map((r) => { const m = material(r); return m ? m.name || m._uuid : null; }))],
      };
    },
    // The same frame with the fish's renderers off.
    async hide() {
      this.hidden = this.renderers();
      for (const r of this.hidden) r.enabled = false;
      await this.frames(3);
      return this.counted();
    },
    // The fish back on, and the scene moving again.
    async thaw() {
      for (const r of this.hidden || []) r.enabled = true;
      this.hidden = null;
      if (cc.director.isPaused()) {
        await this.frames(1);
        cc.director.resume();
      }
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

/** One player in a browser context of their own: the page, its gf frames, and its own recorder's clock. */
async function openPlayer(browser, rec, who) {
  const context = await browser.newContext({ viewport: { width: 1400, height: 720 }, serviceWorkers: 'block', ignoreHTTPSErrors: true });
  await context.addInitScript(pageHelpers);
  const page = await context.newPage();
  attach(page, rec);
  const gf = [];
  page.on('websocket', (ws) => {
    if (!new URL(ws.url()).pathname.startsWith('/ws/banca')) return;
    ws.on('framereceived', (f) => gf.push({ atMs: rec.now(), id: gfRequestId(f.payload) }));
  });
  return { who, context, page, gf };
}

async function heard(player, id, since, timeoutMs) {
  const until = Date.now() + timeoutMs;
  while (Date.now() < until) {
    const found = player.gf.find((m) => m.id === id && m.atMs >= since);
    if (found) return found;
    await sleep(100);
  }
  return null;
}

/** Signs a new player up, opens Bắn Cá and enters room 1: the board's arrival (the recorder's clock), or null. */
async function enterRoom(rec, player, account) {
  const { page, who } = player;
  await page.goto(process.env.BASE_URL, { waitUntil: 'commit', timeout: BOOT_MS });
  if (!rec.step(`${who}: the lobby is ready, logged out`, await waitFor(page, () => {
    const s = window.__f && window.__f.lobbyState();
    const popups = window.__f && window.__f.cls('PopupController');
    return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
  }, null, BOOT_MS))) return null;
  await page.evaluate(() => { const lobby = window.__f.lobby(); lobby.btn_register.node.emit('click', lobby.btn_register); });
  if (!rec.step(`${who}: the register popup opens`, await waitFor(page, () => Boolean(window.__f.component('RegisterPopup')), null, STEP_MS))) return null;
  await page.evaluate((p) => {
    const r = window.__f.component('RegisterPopup');
    r.edtBox_username.string = p.username;
    r.edtBox_password.string = p.password;
    r.edtBox_retype_password.string = p.password;
    r.edtBox_displayname.string = p.displayName;
    r.registerAcc();
  }, account);
  if (!rec.step(`${who}: signed up, logged in`, await waitFor(page, (name) => { const s = window.__f.lobbyState(); return s.loggedIn && s.name === name; }, account.displayName, STEP_MS))) return null;
  // The icon's one label: the larger of Hũ Rồng and Hũ Thiềm Thừ (owner 2026-11-08), both seeded by the host as the game opened.
  const seeds = Number(psql("SELECT count(*) FROM ledger.transaction WHERE idempotency_key LIKE 'banca:seed:%'"));
  const larger = Number(psql(`SELECT coalesce(max(balance), 0) FROM ledger.account WHERE kind = 40 AND owner_id IN (${400_000_000_003}, ${400_000_000_004})`));
  rec.step(`${who}: the lobby's Bắn Cá icon shows the larger jackpot, ${larger}`, seeds === 2 && larger > 0
    && await waitFor(page, (n) => { const s = window.__f.iconJackpot(400); return s !== null && Number(String(s).replace(/[^0-9]/g, '')) === n; }, larger, STEP_MS),
  { seeds, larger, label: await page.evaluate(() => window.__f.iconJackpot(400)).catch(() => null) });
  await sleep(1_500);
  await page.evaluate((gid) => window.__f.lobby().playGame(gid), BAN_CA);
  if (!rec.step(`${who}: the fish lobby shows its rooms`, await waitFor(page, () => Boolean(window.__f.component('LobbyLayer1993')), null, JOIN_MS))) return null;
  await sleep(500);
  const since = rec.now();
  await page.evaluate(() => window.__f.component('LobbyLayer1993').onRoomNormalClick());
  const board = await heard(player, 2002, since, JOIN_MS);
  if (!rec.step(`${who}: room 1 opens: the board (2002)`, board, { frames: player.gf.filter((m) => m.atMs >= since).slice(0, 12) })) return null;
  return { askedAt: since, boardAt: board.atMs };
}

/** How many pixels differ between two shots, decoded on a page of its own (no site, no CSP). */
async function changedPixels(browser, a, b) {
  const page = await browser.newPage();
  try {
    return await page.evaluate(async ([x, y, step]) => {
      const load = async (b64) => {
        const image = new Image();
        image.src = `data:image/png;base64,${b64}`;
        await image.decode();
        const canvas = document.createElement('canvas');
        canvas.width = image.width;
        canvas.height = image.height;
        const g = canvas.getContext('2d');
        g.drawImage(image, 0, 0);
        return g.getImageData(0, 0, canvas.width, canvas.height).data;
      };
      const p = await load(x);
      const q = await load(y);
      let changed = 0;
      for (let i = 0; i < p.length; i += 4) {
        if (Math.abs(p[i] - q[i]) + Math.abs(p[i + 1] - q[i + 1]) + Math.abs(p[i + 2] - q[i + 2]) > step) changed++;
      }
      return { changed, of: p.length / 4 };
    }, [a.toString('base64'), b.toString('base64'), PIXEL_STEP]);
  } finally {
    await page.close();
  }
}

/** What the fish draw at <t> ms after the board: the frame with them and without them, counted by the device, and shot when <shoot>. */
async function look(browser, rec, player, t, shoot) {
  const { page, who } = player;
  try {
    const on = await page.evaluate(() => window.__f.freeze());
    const withFish = shoot ? await page.screenshot({ path: path.join(rec.dir, `${who}-${t}ms-fish.png`) }) : null;
    const off = await page.evaluate(() => window.__f.hide());
    const withoutFish = shoot ? await page.screenshot({ path: path.join(rec.dir, `${who}-${t}ms-nofish.png`) }) : null;
    const pixels = shoot ? await changedPixels(browser, withFish, withoutFish) : null;
    return { ...on, trianglesOff: off.triangles, drawCallsOff: off.drawCalls, fishTriangles: on.triangles - off.triangles, ...(pixels ? { pixels: pixels.changed, of: pixels.of } : {}) };
  } finally {
    await page.evaluate(() => window.__f.thaw()).catch(() => {});
  }
}

/** The looks after the board; every look with when it began (ms after the board: a look takes a while, the next waits for it). */
async function looks(browser, rec, player, boardAt) {
  const out = [];
  for (const [t, shoot] of [...QUICK_MS.map((t) => [t, false]), ...SHOT_MS.map((t) => [t, true])]) {
    const wait = boardAt + t - rec.now();
    if (wait > 0) await sleep(wait);
    const startedMs = rec.now() - boardAt;
    out.push({ t, startedMs, ...(await look(browser, rec, player, t, shoot)) });
  }
  await fs.writeFile(path.join(rec.dir, `${player.who}-looks.json`), JSON.stringify(out, null, 1));
  return out;
}

/** The player's open session: its desk, the desk's opening and the session's, as the database has them. */
function seating(username) {
  const row = psql(`SELECT s.desk_id, s.seat, d.room_kind,
                           round(extract(epoch FROM s.opened_at - d.opened_at) * 1000),
                           (SELECT count(*) FROM game.banca_session o WHERE o.desk_id = s.desk_id AND o.id <> s.id AND o.opened_at < s.opened_at)
                      FROM game.banca_session s
                      JOIN game.banca_desk d ON d.id = s.desk_id
                      JOIN identity.player p ON p.id = s.player_id
                     WHERE p.username = '${username}' AND s.status = 1
                     ORDER BY s.id DESC LIMIT 1`);
  if (!row) return null;
  const [desk, seat, room, deskAgeMs, before] = row.split('|');
  return { desk: Number(desk), seat: Number(seat), room: Number(room), deskAgeMs: Number(deskAgeMs), seatedBefore: Number(before) };
}

/** The checks on one player's looks: the first fish drawn within DRAWN_WITHIN_MS by the device's count, and on the shots after. */
function judge(rec, who, all) {
  const held = all.filter((l) => l.renderers > 0);
  const drawn = all.find((l) => l.fishTriangles > 0);
  const shot = all.filter((l) => l.pixels !== undefined);
  rec.step(`${who}: the client holds fish on the screen`, all.some((l) => l.onScreen > 0), all.map((l) => ({ t: l.t, fish: l.fish, onScreen: l.onScreen })));
  rec.step(`${who}: every renderer of a fish has a material that draws (a pass)`, held.length > 0 && held.every((l) => l.withPasses === l.renderers),
    all.map((l) => ({ t: l.t, renderers: l.renderers, withPasses: l.withPasses, materials: l.materials })));
  rec.step(`${who}: the first fish is drawn within ${DRAWN_WITHIN_MS} ms of the board (the device's triangles)`, drawn && drawn.startedMs <= DRAWN_WITHIN_MS,
    all.map((l) => ({ t: l.t, startedMs: l.startedMs, triangles: l.triangles, trianglesOff: l.trianglesOff, fishTriangles: l.fishTriangles })));
  rec.step(`${who}: the fish stay drawn at every look after the first`, drawn && all.filter((l) => l.startedMs >= drawn.startedMs).every((l) => l.fishTriangles > 0));
  rec.step(`${who}: and the shots show them (pixels the fish change)`, shot.length > 0 && shot.every((l) => l.pixels > 0), shot.map((l) => ({ t: l.t, pixels: l.pixels, of: l.of })));
}

async function run(browser, rec, stamp) {
  const suffix = stamp.slice(11, 19).replace(/-/g, '');
  const a = await openPlayer(browser, rec, 'A');
  const entered = await enterRoom(rec, a, { username: `fsa${suffix}`, password: 'secret123', displayName: `fa${suffix}` });
  if (!entered) return;
  const aLooks = await looks(browser, rec, a, entered.boardAt);
  const aSeat = seating(`fsa${suffix}`);
  rec.step('A: seated at a new desk of room 1 (opened as A sat, no one before)', aSeat && aSeat.room === 1 && aSeat.seatedBefore === 0 && aSeat.deskAgeMs < 5_000, aSeat);
  judge(rec, 'A', aLooks);

  // B comes to A's desk once it has run a while.
  const wait = entered.boardAt + RUNNING_MS - rec.now();
  if (wait > 0) await sleep(wait);
  const b = await openPlayer(browser, rec, 'B');
  const bEntered = await enterRoom(rec, b, { username: `fsb${suffix}`, password: 'secret123', displayName: `fb${suffix}` });
  if (!bEntered) return;
  const bLooks = await looks(browser, rec, b, bEntered.boardAt);
  const bSeat = seating(`fsb${suffix}`);
  rec.step(`B: seated at A's desk, running for ${RUNNING_MS / 1_000} s and more`, bSeat && aSeat && bSeat.desk === aSeat.desk && bSeat.deskAgeMs >= RUNNING_MS && bSeat.seatedBefore >= 1, { a: aSeat, b: bSeat });
  judge(rec, 'B', bLooks);
  rec.step('the pages threw nothing', rec.pageErrors.length === 0, rec.pageErrors.slice(0, 5));
}

async function main() {
  for (const name of ['BASE_URL', 'E2E_PG']) {
    if (!process.env[name]) {
      console.error(`${name} is not set`);
      process.exit(2);
    }
  }
  const stamp = new Date().toISOString().replace(/[:.]/g, '-');
  const dir = process.env.E2E_ARTIFACTS_DIR ? path.join(process.env.E2E_ARTIFACTS_DIR, 'flow') : path.join('e2e-artifacts', `banca-fish-${stamp}`);
  await fs.mkdir(dir, { recursive: true });
  const rec = new Recorder(dir);
  const browser = await chromium.launch({
    executablePath: process.env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    headless: process.env.E2E_HEADFUL !== '1',
    args: process.env.E2E_HEADFUL === '1' ? ['--window-size=1400,800'] : ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist', '--window-size=1400,800'],
  });
  let failed = false;
  try {
    await run(browser, rec, stamp);
  } catch (error) {
    rec.step('the run ended by an error', false, String(error?.stack ?? error));
  } finally {
    failed = rec.steps.some((s) => !s.ok) || rec.steps.length === 0;
    await rec.save().catch(() => {});
    await browser.close();
  }
  console.log(`${failed ? 'FAIL' : 'PASS'} ${rec.steps.filter((s) => s.ok).length}/${rec.steps.length} — ${dir}`);
  process.exit(failed ? 1 : 0);
}

await main();
