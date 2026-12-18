#!/usr/bin/env node
// Measures what a player of a gen B portal waits through and how smoothly the page runs at Xóc Đĩa 2009 (the client's gid 9, tile vgcg_9),
// with Bầu Cua 2012 (the client's gid 14, tile vgcg_14) on the same machine to compare (docs/cong/go88/HOP-DONG-XOC-DIA.md, step 0 of the
// rooms' ticket of 18/12: "the lag when Xóc Đĩa is pressed, measured, not guessed"). Run by e2e/genb-local.mjs (phase xocdia-measure) on
// the site it makes: the portal's release, the real hosts, this run's own database — never a production site.
//   Xóc Đĩa: logged in through the login popup; the tile pressed → the room list shown (window "tile→list"); 10 s on the list
//   ("list"); the first house row pressed (Mu ≥ 1000) → the room's 202 handled ("row→room"); 30 s in the room ("room").
//   Bầu Cua 2012 (its switch opened on this run's database and closed again): a page of its own, logged in again; the tile pressed → its
//   room's 202 handled (the client joins the first row by itself, HOP-DONG-BAU-CUA.md §2) ("tile→room"); 30 s in the room ("room").
// Each window: its length, the frames drawn (requestAnimationFrame) — per second, the longest gap, the 95th percentile gap —, the long
// tasks (PerformanceObserver "longtask": count, total, longest), the resources fetched (count, bytes over the wire, the slowest), Chrome's
// own task and script time (CDP Performance.getMetrics), and the socket frames by socket, direction and cmd (count, per second, bytes,
// the largest). Written to genb-<portal>-xocdia-measure.json in E2E_ARTIFACTS_DIR, and summed up on the console.
// A measurement, not a check: it fails only when a screen never comes (or the page errs as genb-flow.mjs's checks would say).
import { spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { chromium, devices } from 'playwright';

const env = process.env;
const cfg = {
  base: env.BASE_URL,
  portal: env.E2E_PORTAL,
  pg: env.E2E_PG,
  psql: env.E2E_PSQL ?? 'C:/pg-test/pgsql/bin/psql.exe',
  username: env.E2E_USERNAME,
  password: env.E2E_PASSWORD,
  artifacts: env.E2E_ARTIFACTS_DIR,
  workerDll: env.E2E_WORKER_DLL,
  appConnection: env.E2E_APP_CONNECTION,
};
if (Object.values(cfg).some((v) => !v)) {
  console.error('genb-xocdia-measure.mjs is run by e2e/genb-local.mjs');
  process.exit(2);
}
cfg.host = new URL(cfg.base).host;
cfg.siteAddress = new URL(env.E2E_SITE_ADDRESS ?? cfg.base);
cfg.clientCommit = env.E2E_CLIENT_COMMIT ?? '';
const LIST_MS = Number(env.E2E_MEASURE_LIST_MS ?? '10000');
const ROOM_MS = Number(env.E2E_MEASURE_ROOM_MS ?? '30000');
const BAUCUA = 2012;

function query(statement) {
  const run = spawnSync(cfg.psql, [cfg.pg, '-v', 'ON_ERROR_STOP=1', '-Atc', statement], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}
const answerOf = (token) => query(`SELECT answer FROM identity.captcha WHERE token_hash = '\\x${crypto.createHash('sha256').update(token, 'utf8').digest('hex')}'::bytea AND used_at IS NULL`);
function worker(args) {
  const run = spawnSync('dotnet', [cfg.workerDll, ...args], {
    encoding: 'utf8',
    cwd: path.dirname(cfg.workerDll),
    env: { ...env, ConnectionStrings__Platform: cfg.appConnection, Platform__Portal: cfg.portal, BusinessCalendar__TimeZoneId: 'Asia/Ho_Chi_Minh' },
  });
  if (run.status !== 0) throw new Error(`worker ${args[0]} (${run.status}): ${run.stdout} ${run.stderr}`);
  return run.stdout.trim();
}
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
async function until(check, timeoutMs, everyMs = 200) {
  const deadline = Date.now() + timeoutMs;
  for (;;) {
    const found = await check();
    if (found) return found;
    if (Date.now() > deadline) return null;
    await sleep(everyMs);
  }
}

// ------------------------------------------------------------------------------------------------ in the page
function installHelpers() {
  // The page's own clock of frames and long tasks, from its first script on.
  const perf = { frames: [], longTasks: [] };
  window.__perf = perf;
  const tick = (t) => { perf.frames.push(t); requestAnimationFrame(tick); };
  requestAnimationFrame(tick);
  try {
    new PerformanceObserver((list) => {
      for (const e of list.getEntries()) perf.longTasks.push({ start: e.startTime, duration: e.duration });
    }).observe({ type: 'longtask', buffered: true });
  } catch (e) { perf.noLongTasks = String(e); }
  const h = {
    scene() { return window.cc && cc.director ? cc.director.getScene() : null; },
    cls(name) { try { return window.cc && cc.js ? cc.js.getClassByName(name) || null : null; } catch (e) { return null; } },
    seen(node) {
      const s = this.scene();
      if (!node || !node.activeInHierarchy) return false;
      for (let n = node; n && n !== s; n = n.parent) if (n.opacity === 0 || n.scaleX === 0 || n.scaleY === 0) return false;
      return true;
    },
    pathOf(node, root) { const a = []; for (let n = node; n && n !== (root || this.scene()); n = n.parent) a.unshift(n.name); return a.join('/'); },
    manager(name) {
      let c = this.cls(name);
      if (!c && typeof window.__require === 'function') {
        try { const m = window.__require(name); c = (m && m.default) || m; } catch (e) { c = null; }
      }
      if (!c) return null;
      return typeof c.getInstance === 'function' ? c.getInstance() : c.instance || null;
    },
    all(name) { const s = this.scene(); const c = this.cls(name); return s && c ? s.getComponentsInChildren(c) : []; },
    live(name) { return this.all(name).find((x) => x.isValid && x.enabledInHierarchy) || null; },
    press(button) {
      if (!button || !this.seen(button.node) || !button.enabledInHierarchy || !button.interactable) return false;
      cc.Component.EventHandler.emitEvents(button.clickEvents, new cc.Event.EventCustom('touchend', true));
      button.node.emit('click', button);
      return true;
    },
    pressAt(path) {
      const s = this.scene();
      const b = s && s.getComponentsInChildren(cc.Button).find((x) => this.pathOf(x.node) === path);
      return b ? (this.press(b) ? 'pressed' : 'not pressable') : 'no button';
    },
    buttonWith(handler, data, root) {
      const r = root || this.scene();
      return (r && r.getComponentsInChildren(cc.Button).find((b) => this.seen(b.node) && b.enabledInHierarchy && b.interactable
        && b.clickEvents.some((e) => e.handler === handler && (data === undefined || e.customEventData === data)))) || null;
    },
    pressHandler(handler, data, root) { return this.press(this.buttonWith(handler, data, root)); },
    // A lobby tile, as e2e/genb-bigslot-flow.mjs opens one.
    openGame(id) {
      const tile = this.buttonWith('onClickIConGame', id);
      if (tile) return this.press(tile) ? 'tile pressed' : 'the tile cannot be pressed';
      const gp = this.manager('GamePlayManager');
      if (gp && gp.dataLobby && typeof gp.dataLobby.onClickIConGame === 'function') {
        gp.dataLobby.onClickIConGame(null, id);
        return 'opened as a banner opens it (no tile on screen)';
      }
      return 'no tile';
    },
    state() {
      const gp = this.manager('GamePlayManager');
      const login = this.all('PopupDangNhap').find((x) => x.enabledInHierarchy && this.seen(x.node));
      return { loggedIn: Boolean(gp && gp.token), loginSeen: Boolean(login) };
    },
    captchaToken() { const m = this.manager('CaptchaManager'); return m ? m.getToken() : null; },
    logIn(username, password, captcha) {
      const p = this.all('PopupDangNhap').find((x) => x.enabledInHierarchy && this.seen(x.node));
      if (!p) return 'no login popup';
      p.username.string = username;
      p.password.string = password;
      if (p.textBoxcaptcha) p.textBoxcaptcha.string = captcha;
      if (p.tgAutoLogin) p.tgAutoLogin.isChecked = false;
      return this.press(p.btnDangNhap) ? 'pressed' : 'the login button cannot be pressed';
    },
    // ---- Xóc Đĩa's room list (T638/TableCellRoomXocDia.ts): the rows shown, as each was given.
    xocDiaRows() {
      return this.all('TableCellRoomXocDia').filter((c) => c.isValid && this.seen(c.node) && c.data).map((c) => ({
        index: c.index, rid: c.data.rid, b: c.data.b, Mu: c.data.Mu, uC: c.data.uC, mM: c.data.mM, jpa: c.data.jpa ?? null,
        label: c.lbMucCuoc && c.lbMucCuoc.node.active ? c.lbMucCuoc.string : null, least: c.lbMucTienCuocMin ? c.lbMucTienCuocMin.string : null,
      }));
    },
    // The first house row (Mu ≥ 1000; the client lists them first, TableListRoomChongQuayNew.ts:191) pressed as a tap presses it.
    enterHouseRow() {
      const cell = this.all('TableCellRoomXocDia').filter((c) => c.isValid && this.seen(c.node) && c.data && c.data.Mu >= 1000 && c.data.rid > 0)
        .sort((a, b) => a.index - b.index)[0];
      if (!cell) return 'no house row';
      const button = cell.node.getComponent(cc.Button) || this.buttonWith('onClickChoseRoom', undefined, cell.node);
      if (button && this.press(button)) return `pressed row ${cell.index} (rid ${cell.data.rid})`;
      cell.onClickChoseRoom();
      return `called onClickChoseRoom of row ${cell.index} (rid ${cell.data.rid})`;
    },
    // The experiment of the list: its rows' spines (IconBanCHoiXocdia's bgSpine, BANCHOIXOCDIAMD5 — a clipping mask over its meshes)
    // run REALTIME (_preCacheMode 0); switched to SHARED_CACHE as a client patch would, each playing on its animation.
    cacheRowSpines() {
      const mode = sp.Skeleton.AnimationCacheMode.SHARED_CACHE;
      const done = [];
      for (const cell of this.all('TableCellRoomXocDia').filter((c) => c.isValid && c.data)) {
        for (const sk of cell.node.getComponentsInChildren(sp.Skeleton)) {
          if (!sk.enabledInHierarchy || (typeof sk.isAnimationCached === 'function' && sk.isAnimationCached())) continue;
          const name = sk.animation;
          sk.setAnimationCacheMode(mode);
          if (name) sk.setAnimation(0, name, true);
          done.push(`${cell.index}:${name}`);
        }
      }
      return done;
    },
    // In the room: XocDiaController (XDC) once its 202 is handled (isFetchNewData, the last line of onGetInGameTableInfo, XDC:466).
    xocDiaRoom() { const x = this.live('XocDiaController'); return x ? { ready: Boolean(x.isFetchNewData), banChung: Boolean(x.IsBanChung) } : null; },
    bauCuaRoom() { const b = this.live('BauCuaController'); return b ? { live: true } : null; },
  };
  window.__m = h;
}

// ------------------------------------------------------------------------------------------------ the recorder
class StepFailed extends Error {}
const rec = {
  startedAt: Date.now(), steps: [], frames: [], pageErrors: [], windows: [], profiles: [], notes: [],
  now() { return Date.now() - this.startedAt; },
  step(name, ok, detail) {
    this.steps.push({ name, ok, atMs: this.now(), detail: detail ?? null });
    console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail === undefined ? '' : ` — ${JSON.stringify(detail)}`}`);
    if (!ok) throw new StepFailed(name);
  },
};
function cmdOf(payload) {
  if (typeof payload !== 'string') return { cmd: null, bytes: payload?.length ?? 0, binary: true };
  try {
    const frame = JSON.parse(payload);
    const body = Array.isArray(frame) ? frame.find((part, i) => i > 0 && part && typeof part === 'object' && !Array.isArray(part)) : null;
    return { type: Array.isArray(frame) ? frame[0] : null, cmd: body && typeof body.cmd === 'number' ? body.cmd : null, bytes: Buffer.byteLength(payload, 'utf8') };
  } catch {
    return { cmd: null, bytes: Buffer.byteLength(payload, 'utf8') };
  }
}
async function attach(context, page, game) {
  context.on('weberror', (e) => {
    const stack = String(e.error().stack ?? `${e.error().name}: ${e.error().message}`);
    rec.pageErrors.push({ game, atMs: rec.now(), text: stack.split('\n').slice(0, 3).join(' | ').slice(0, 400) });
  });
  await context.addInitScript(installHelpers);
  page.on('websocket', (ws) => {
    const socket = new URL(ws.url()).pathname;
    ws.on('framesent', (f) => rec.frames.push({ game, at: Date.now(), socket, direction: 'sent', ...cmdOf(f.payload) }));
    ws.on('framereceived', (f) => rec.frames.push({ game, at: Date.now(), socket, direction: 'received', ...cmdOf(f.payload) }));
  });
  page.on('dialog', (d) => d.dismiss().catch(() => {}));
}
const ev = (page, fn, arg) => page.evaluate(fn, arg);

// A window's numbers, between two marks: each mark is the node clock (Date.now) and the page's (performance.now) and Chrome's metrics.
async function mark(page, cdp) {
  const [pageNow, metrics] = await Promise.all([
    ev(page, () => performance.now()),
    cdp.send('Performance.getMetrics').then((r) => Object.fromEntries(r.metrics.map((m) => [m.name, m.value]))),
  ]);
  return { at: Date.now(), pageNow, metrics };
}
const round = (x, d = 1) => (x == null || Number.isNaN(x) ? null : Math.round(x * 10 ** d) / 10 ** d);
function quantile(sorted, q) { return sorted.length ? sorted[Math.min(sorted.length - 1, Math.floor(q * sorted.length))] : null; }
async function windowOf(page, game, name, from, to, extra) {
  const inPage = await ev(page, ([a, b]) => {
    const p = window.__perf;
    const frames = p.frames.filter((t) => t >= a && t <= b);
    const gaps = frames.slice(1).map((t, i) => t - frames[i]).sort((x, y) => x - y);
    const long = p.longTasks.filter((t) => t.start >= a && t.start <= b);
    const resources = performance.getEntriesByType('resource').filter((r) => r.startTime >= a && r.startTime <= b);
    return {
      frames: frames.length, gaps,
      longTasks: { count: long.length, totalMs: long.reduce((s, t) => s + t.duration, 0), longestMs: long.reduce((m, t) => Math.max(m, t.duration), 0) },
      resources: {
        count: resources.length,
        transferBytes: resources.reduce((s, r) => s + (r.transferSize || 0), 0),
        bodyBytes: resources.reduce((s, r) => s + (r.encodedBodySize || 0), 0),
        slowest: resources.sort((x, y) => y.duration - x.duration).slice(0, 5).map((r) => ({ path: new URL(r.name).pathname.slice(-90), ms: Math.round(r.duration), bytes: r.transferSize })),
        byFolder: Object.entries(resources.reduce((m, r) => {
          const parts = new URL(r.name).pathname.split('/');
          const key = parts.slice(0, 3).join('/');
          m[key] = m[key] || { count: 0, bytes: 0 };
          m[key].count += 1;
          m[key].bytes += r.transferSize || 0;
          return m;
        }, {})).sort((x, y) => y[1].bytes - x[1].bytes).slice(0, 8),
      },
      noLongTasks: p.noLongTasks ?? null,
    };
  }, [from.pageNow, to.pageNow]);
  const seconds = (to.pageNow - from.pageNow) / 1000;
  const socketFrames = rec.frames.filter((f) => f.game === game && f.at >= from.at && f.at <= to.at);
  const byCmd = {};
  for (const f of socketFrames) {
    const key = `${f.socket} ${f.direction} ${f.cmd ?? (f.type ?? '?')}`;
    const c = byCmd[key] || (byCmd[key] = { count: 0, bytes: 0, largest: 0 });
    c.count += 1;
    c.bytes += f.bytes;
    c.largest = Math.max(c.largest, f.bytes);
  }
  const cmds = Object.entries(byCmd).map(([key, c]) => ({ key, ...c, perSecond: round(c.count / seconds, 2) })).sort((x, y) => y.bytes - x.bytes);
  const delta = (k) => round((to.metrics[k] ?? 0) - (from.metrics[k] ?? 0), 3);
  const w = {
    game, name, seconds: round(seconds, 2),
    fps: round(inPage.frames / seconds), longestGapMs: round(inPage.gaps.at(-1) ?? null), p95GapMs: round(quantile(inPage.gaps, 0.95)),
    gapsOver50ms: inPage.gaps.filter((g) => g > 50).length,
    longTasks: { count: inPage.longTasks.count, totalMs: round(inPage.longTasks.totalMs), longestMs: round(inPage.longTasks.longestMs) },
    chrome: { taskSeconds: delta('TaskDuration'), scriptSeconds: delta('ScriptDuration'), layoutSeconds: delta('LayoutDuration'), heapMB: round((to.metrics.JSHeapUsedSize ?? 0) / 1048576) },
    resources: inPage.resources,
    socket: { frames: socketFrames.length, bytes: socketFrames.reduce((s, f) => s + f.bytes, 0), cmds },
    ...(extra ?? {}),
  };
  if (inPage.noLongTasks) w.noLongTasks = inPage.noLongTasks;
  rec.windows.push(w);
  console.log(`---- ${game} ${name}: ${w.seconds} s, ${w.fps} fps (longest gap ${w.longestGapMs} ms, p95 ${w.p95GapMs} ms, ${w.gapsOver50ms} gaps > 50 ms); `
    + `long tasks ${w.longTasks.count} (${w.longTasks.totalMs} ms, longest ${w.longTasks.longestMs} ms); Chrome task ${w.chrome.taskSeconds} s, script ${w.chrome.scriptSeconds} s; `
    + `resources ${w.resources.count} (${w.resources.transferBytes} B); socket ${w.socket.frames} frames, ${w.socket.bytes} B`);
  for (const c of cmds.slice(0, 12)) console.log(`       ${c.key}: ${c.count} (${c.perSecond}/s), ${c.bytes} B, largest ${c.largest} B`);
  return w;
}

// Where a window's main-thread time went: a sampled CPU profile (1 ms), self time summed by function and script, the top 12.
async function profileStart(cdp) {
  await cdp.send('Profiler.enable');
  await cdp.send('Profiler.setSamplingInterval', { interval: 1000 });
  await cdp.send('Profiler.start');
}
async function profileStop(cdp, game, name) {
  const { profile } = await cdp.send('Profiler.stop');
  const byNode = new Map(profile.nodes.map((n) => [n.id, n]));
  const self = new Map();
  let total = 0;
  profile.samples.forEach((id, i) => {
    const us = profile.timeDeltas[i] ?? 0;
    total += us;
    const f = byNode.get(id)?.callFrame ?? {};
    const script = f.url ? new URL(f.url, cfg.base).pathname.split('/').slice(-3).join('/') : '';
    const key = `${f.functionName || '(anonymous)'} ${script}${f.url ? `:${f.lineNumber + 1}:${f.columnNumber + 1}` : ''}`;
    self.set(key, (self.get(key) ?? 0) + us);
  });
  const top = [...self.entries()].sort((x, y) => y[1] - x[1]).slice(0, 12).map(([key, us]) => ({ key, ms: round(us / 1000), share: round((100 * us) / Math.max(1, total)) }));
  rec.profiles.push({ game, name, totalMs: round(total / 1000), top });
  console.log(`     profile ${game} ${name}: ${round(total / 1000)} ms sampled; self time, top 12:`);
  for (const t of top) console.log(`       ${t.ms} ms (${t.share} %) ${t.key}`);
}

async function newPage(browser, game) {
  const context = await browser.newContext({ ...devices['Pixel 7 landscape'], ignoreHTTPSErrors: true });
  const page = await context.newPage();
  await attach(context, page, game);
  const cdp = await context.newCDPSession(page);
  await cdp.send('Performance.enable');
  return { context, page, cdp };
}

async function logIn(page, game) {
  await page.goto(cfg.base);
  let lastPress = 0;
  const popup = await until(async () => {
    const s = await ev(page, () => (window.__m ? { ...window.__m.state(), token: window.__m.captchaToken() } : null)).catch(() => null);
    if (s?.loginSeen && s.token) return s;
    if (s && Date.now() - lastPress > 5_000 && await ev(page, () => window.__m.pressHandler('onClickDangNhap')).catch(() => false)) lastPress = Date.now();
    return null;
  }, 150_000, 250);
  rec.step(`${game}: the login popup with a captcha`, Boolean(popup));
  await page.waitForTimeout(1_200);
  const token = await ev(page, () => window.__m.captchaToken());
  const pressed = await ev(page, ([u, p, c]) => window.__m.logIn(u, p, c), [cfg.username, cfg.password, answerOf(token)]);
  const lobby = await until(() => ev(page, () => window.__m.state()).then((s) => (s.loggedIn ? s : null)).catch(() => null), 60_000);
  rec.step(`${game}: logged in`, pressed === 'pressed' && Boolean(lobby));
  await until(() => ev(page, () => window.__m.pressAt('MiniGameNode/PopupNode/PopupWarningPhishing/popup/full/btnClose')).then((r) => r === 'pressed'), 10_000, 500);
  // The lobby settles (its tiles, its jackpots) before the clock starts.
  await page.waitForTimeout(5_000);
}

async function xocDia(browser) {
  const { context, page, cdp } = await newPage(browser, 'xocdia');
  try {
    await logIn(page, 'xocdia');
    // The lobby alone, idle: what the list's numbers are read against.
    const l0 = await mark(page, cdp);
    await profileStart(cdp);
    await page.waitForTimeout(LIST_MS);
    await profileStop(cdp, 'xocdia', 'lobby');
    const a = await mark(page, cdp);
    await windowOf(page, 'xocdia', 'lobby', l0, a);
    const tile = await ev(page, () => window.__m.openGame('vgcg_9'));
    const rows = await until(() => ev(page, () => window.__m.xocDiaRows()).then((r) => (r.length > 0 ? r : null)).catch(() => null), 120_000, 100);
    const b = await mark(page, cdp);
    await page.screenshot({ path: path.join(cfg.artifacts, `measure-${cfg.portal}-xocdia-list.png`) });
    rec.step('xocdia: the tile vgcg_9 pressed, the room list shown', tile !== 'no tile' && Boolean(rows), { tile, rows });
    await windowOf(page, 'xocdia', 'tile→list', a, b, { rows });
    await profileStart(cdp);
    await page.waitForTimeout(LIST_MS);
    await profileStop(cdp, 'xocdia', 'list');
    const c = await mark(page, cdp);
    await windowOf(page, 'xocdia', 'list', b, c);
    // The same list, its rows' spines cached: what a client patch would buy (the list's CPU went to clipping them, profile above).
    const cached = await ev(page, () => window.__m.cacheRowSpines());
    rec.notes.push(`the rows' spines switched to SHARED_CACHE: ${cached.join(', ') || 'none'}`);
    console.log(`NOTE ${rec.notes.at(-1)}`);
    const c0 = await mark(page, cdp);
    await profileStart(cdp);
    await page.waitForTimeout(LIST_MS);
    await profileStop(cdp, 'xocdia', 'list, spines cached');
    const c1 = await mark(page, cdp);
    await page.screenshot({ path: path.join(cfg.artifacts, `measure-${cfg.portal}-xocdia-list-cached.png`) });
    await windowOf(page, 'xocdia', 'list, spines cached', c0, c1);
    const entered = await ev(page, () => window.__m.enterHouseRow());
    const room = await until(() => ev(page, () => window.__m.xocDiaRoom()).then((r) => (r?.ready ? r : null)).catch(() => null), 60_000, 100);
    const d = await mark(page, cdp);
    rec.step('xocdia: a house row pressed, its room\'s 202 handled', !entered.startsWith('no') && Boolean(room), { entered, room });
    await windowOf(page, 'xocdia', 'row→room', c1, d, { entered, room });
    await page.waitForTimeout(ROOM_MS);
    const e = await mark(page, cdp);
    await page.screenshot({ path: path.join(cfg.artifacts, `measure-${cfg.portal}-xocdia-room.png`) });
    await windowOf(page, 'xocdia', 'room', d, e);
  } finally {
    await context.close();
  }
}

async function bauCua(browser) {
  try {
    worker(['game-switch', String(BAUCUA), 'open', '--by', 'e2e-measure', '--note', 'genb-xocdia-measure: the comparison']);
  } catch (error) {
    rec.notes.push(`Bầu Cua 2012 not measured: its switch did not open (${String(error.message).slice(0, 300)})`);
    console.log(`NOTE ${rec.notes.at(-1)}`);
    return;
  }
  const { context, page, cdp } = await newPage(browser, 'baucua');
  try {
    await logIn(page, 'baucua');
    const a = await mark(page, cdp);
    const tile = await ev(page, () => window.__m.openGame('vgcg_14'));
    // The client joins the list's first row by itself (MainBauCuaViewModel), then its 202.
    const room = await until(async () => {
      const r = await ev(page, () => window.__m.bauCuaRoom()).catch(() => null);
      return r && rec.frames.some((f) => f.game === 'baucua' && f.at >= a.at && f.direction === 'received' && f.cmd === 202) ? r : null;
    }, 120_000, 100);
    const b = await mark(page, cdp);
    rec.step('baucua: the tile vgcg_14 pressed, its room\'s 202 received', tile !== 'no tile' && Boolean(room), { tile });
    await windowOf(page, 'baucua', 'tile→room', a, b);
    await page.waitForTimeout(ROOM_MS);
    const c = await mark(page, cdp);
    await page.screenshot({ path: path.join(cfg.artifacts, `measure-${cfg.portal}-baucua-room.png`) });
    await windowOf(page, 'baucua', 'room', b, c);
  } finally {
    await context.close();
    worker(['game-switch', String(BAUCUA), 'close', '--by', 'e2e-measure', '--note', 'genb-xocdia-measure over']);
  }
}

let ok = true;
const browser = await chromium.launch({
  headless: env.E2E_HEADED !== '1',
  executablePath: env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
  args: cfg.siteAddress.hostname === new URL(cfg.base).hostname ? [] : [`--host-resolver-rules=MAP ${new URL(cfg.base).hostname} ${cfg.siteAddress.hostname}`],
});
const machine = { cpus: os.cpus().length, model: os.cpus()[0]?.model, loadavg: os.loadavg(), freeMB: Math.round(os.freemem() / 1048576), headless: env.E2E_HEADED !== '1' };
try {
  await xocDia(browser);
  await bauCua(browser);
} catch (error) {
  ok = false;
  if (!(error instanceof StepFailed)) console.log(`FAIL the measurement stopped: ${String(error?.stack ?? error).slice(0, 800)}`);
} finally {
  await browser.close();
}
const errorsOk = rec.pageErrors.length === 0;
console.log(`${errorsOk ? 'PASS' : 'NOTE'} page errors: ${rec.pageErrors.length}${errorsOk ? '' : ` — ${JSON.stringify(rec.pageErrors.slice(0, 3))}`}`);
const { frames, ...kept } = rec;
fs.writeFileSync(path.join(cfg.artifacts, `genb-${cfg.portal}-xocdia-measure.json`), JSON.stringify({
  portal: cfg.portal, client: cfg.clientCommit, machine, ok, ...kept,
}, null, 1));
console.log(`${ok ? 'PASS' : 'FAIL'} genb ${cfg.portal}-xocdia-measure`);
process.exit(ok ? 0 : 1);
