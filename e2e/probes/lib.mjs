// The hands and the notebook of the client probes (docs/THIET-KE-P6.md §9, P6.0a): a real browser (Playwright's pinned
// Chromium), the REAL client build served by the stub (e2e/stub/tienlen-world.mjs — no backend), and what a probe needs
// to drive the client to a Tiến Lên table the way a player gets there. Buttons are pressed with REAL taps wherever the
// player taps (a stake's tile, SẴN SÀNG, BẮT ĐẦU, a card, ĐÁNH BÀI…): the mouse at the node's own spot, through the
// engine's input path — never a function called in the player's place. Two exceptions, both noted where they are made:
// the lobby's game icon (LobbyViewController.playGame, what the icon's click calls — the lobby is not what is probed)
// and the sign-up form (RegisterPopup.registerAcc, as e2e/login-flow.mjs does).
// A probe's verdict comes from what the page showed (page-probe.mjs) and from the stub's wire log; a run leaves its
// evidence in its artifacts directory: wire.jsonl, http.jsonl, calls.json, samples.json, sockets.json, console.txt, screenshots.
import { chromium } from 'playwright';
import fs from 'node:fs/promises';
import path from 'node:path';
import { card, frames, sorted, startTienLenWorld, TIEN_LEN } from '../stub/tienlen-world.mjs';
import { installMutation, installPageProbe } from './page-probe.mjs';

export const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, Math.max(0, ms)));
const BOOT_TIMEOUT_MS = 120_000;                  // a cold load of the build from disk, software GL
const STEP_TIMEOUT_MS = 30_000;                   // a scene to come up, a frame to be answered
const TAP_SETTLE_MS = 120;                        // a button is hit-tested where it stands after its own tween

const firstLine = (error) => String(error?.message ?? error).split('\n')[0];

// One run of one probe in one codec: its own stub (its own port), its own browser.
export class Session {
  constructor({ id, codec, dir, world, browser, context }) {
    Object.assign(this, { id, codec, dir, world, browser, context });
    this.startedAt = Date.now();
    this.console = [];
    this.pageErrors = [];
    this.notes = [];
    this.checks = [];
    this.measured = {};
    this.shots = 0;
    this.pages = [];
  }

  static async open({ id, codec, dir, mutation = null }) {
    await fs.rm(dir, { recursive: true, force: true });
    await fs.mkdir(dir, { recursive: true });
    const world = await startTienLenWorld({ buildDir: process.env.CLIENT_BUILD || undefined });
    const browser = await chromium.launch();
    const context = await browser.newContext({ viewport: { width: 1280, height: 720 }, serviceWorkers: 'block' });
    const session = new Session({ id, codec, dir, world, browser, context });
    context.on('console', (m) => session.console.push({ atMs: session.now(), page: session.pages.indexOf(m.page()) + 1, type: m.type(),
      text: m.text().replace(/\b(at|rt|sg|ws)_[A-Za-z0-9_-]{8,}/g, '$1_…').slice(0, 400) }));
    context.on('weberror', (e) => session.pageErrors.push({ atMs: session.now(), text: `${e.error().name}: ${e.error().message}`.slice(0, 400) }));
    // The client's own switch past its console policy (app_core/plugins/chinh-sach-console.js), as e2e/login-flow.mjs sets it.
    await context.addInitScript(() => {
      try {
        localStorage.setItem('debug', '1');
      } catch {
        // Storage blocked: the console stays quiet.
      }
    });
    await context.addInitScript(installPageProbe);
    if (mutation !== null) await context.addInitScript(installMutation, mutation);
    return session;
  }

  now() { return Date.now() - this.startedAt; }

  get pageUrl() {
    const url = new URL(this.world.front.origin);
    if (this.codec === 'json') {
      url.searchParams.set('useWSJson', 'true');
      url.searchParams.set('useCardGameWSJson', 'true');
    }
    return url.href;
  }

  // The card-game socket paths of this codec.
  socketPath(slot = 0) { return `/ws/cardgame${slot ? `-s${slot}` : ''}${this.codec === 'json' ? '-json' : ''}`; }

  note(text, detail) {
    this.notes.push({ atMs: this.now(), text, detail: detail ?? null });
    if (process.env.PROBE_VERBOSE) console.log(`    [${this.id} ${this.codec} ${String(this.now()).padStart(6)} ms] ${text}${detail === undefined ? '' : ` ${typeof detail === 'string' ? detail : JSON.stringify(detail)}`}`);
  }

  // One thing the probe recorded of the client: true = the client still does it.
  check(name, ok, detail) {
    this.checks.push({ name, ok: ok === true, atMs: this.now(), detail: detail ?? null });
    this.note(`${ok === true ? 'as recorded' : 'CHANGED'}: ${name}`, detail);
    return ok === true;
  }

  measure(name, value) {
    this.measured[name] = value;
    this.note(`measured: ${name}`, value);
  }

  async newPage() {
    const page = await this.context.newPage();
    this.pages.push(page);
    page.on('dialog', (d) => d.dismiss().catch(() => {}));
    return page;
  }

  async shot(page, name) {
    this.shots += 1;
    const file = `${String(this.shots).padStart(2, '0')}-${name}.png`;
    await page.screenshot({ path: path.join(this.dir, file) }).catch((error) => this.note(`screenshot ${file} failed`, firstLine(error)));
    this.note(`screenshot ${file}`);
    return file;
  }

  // ---- reading the page ----
  look(page) { return page.evaluate(() => window.__p6.look()); }

  table(page) { return page.evaluate(() => window.__p6.table()); }

  calls(page, sinceSeq = 0) { return page.evaluate((seq) => window.__p6.since(seq), sinceSeq); }

  seq(page) { return page.evaluate(() => window.__p6.seq); }

  samples(page, sinceAt = 0) { return page.evaluate((at) => window.__p6.samples.filter((s) => s.at >= at), sinceAt); }

  sockets(page) { return page.evaluate(() => window.__p6.sockets); }

  async waitFor(page, predicate, arg, timeoutMs = STEP_TIMEOUT_MS) {
    try {
      await page.waitForFunction(predicate, arg, { timeout: timeoutMs, polling: 50 });
      return true;
    } catch {
      return false;
    }
  }

  // Waits until the table view holds this — a predicate over window.__p6.table(), by its source.
  waitTable(page, predicate, arg, timeoutMs = STEP_TIMEOUT_MS) {
    return this.waitFor(page, ({ source, value }) => {
      const t = window.__p6.table();
      // eslint-disable-next-line no-new-func
      return t !== null && Boolean(new Function('t', 'arg', `return (${source})(t, arg);`)(t, value));
    }, { source: predicate.toString(), value: arg ?? null }, timeoutMs);
  }

  // The first call of the client's function `fn` noted after `sinceSeq` that the predicate takes, waited for.
  async call(page, fn, sinceSeq, predicate = () => true, timeoutMs = STEP_TIMEOUT_MS) {
    const until = Date.now() + timeoutMs;
    for (;;) {
      const found = (await this.calls(page, sinceSeq)).find((c) => c.fn === fn && predicate(c));
      if (found) return found;
      if (Date.now() >= until) return null;
      await sleep(50);
    }
  }

  // ---- the player's hands ----
  // A REAL tap on one of the nodes page-probe.mjs knows by name. False when the node takes no tap where it stands.
  async tap(page, what, arg) {
    await sleep(TAP_SETTLE_MS);
    const point = await page.evaluate(([w, a]) => window.__p6.point(w, a), [what, arg ?? null]);
    if (!point) {
      this.note(`tap ${what}${arg === undefined ? '' : ` ${arg}`}: nowhere to tap`);
      return false;
    }
    await page.mouse.click(point.x, point.y);
    this.note(`tap ${what}${arg === undefined ? '' : ` ${arg}`}`, { x: Math.round(point.x), y: Math.round(point.y) });
    return true;
  }

  // Boots a page to a lobby that can open its popups.
  async boot(page) {
    await page.goto(this.pageUrl, { waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
    const ready = await this.waitFor(page, () => {
      const popups = window.__p6 && window.__p6.cls('PopupController');
      return Boolean(window.__p6 && window.__p6.lobby() && popups && popups.getInstance && popups.getInstance());
    }, null, BOOT_TIMEOUT_MS);
    if (!ready) throw new Error('the lobby did not come up');
  }

  // Signs a new player up through RegisterPopup (its own registerAcc, as e2e/login-flow.mjs): the client logs in at once.
  async signUp(page) {
    const suffix = `${Date.now()}`.slice(-9);
    const player = { username: `p6s${suffix}`, displayName: `p6n${suffix}`, password: `Pw${suffix}x9` };
    await page.evaluate(() => {
      const lobby = window.__p6.lobby();
      lobby.btn_register.node.emit('click', lobby.btn_register);
    });
    if (!(await this.waitFor(page, () => Boolean(window.__p6.component('RegisterPopup'))))) throw new Error('the register popup did not open');
    await page.evaluate((p) => {
      const r = window.__p6.component('RegisterPopup');
      r.edtBox_username.string = p.username;
      r.edtBox_password.string = p.password;
      r.edtBox_retype_password.string = p.password;
      r.edtBox_displayname.string = p.displayName;
      r.registerAcc();
    }, player);
    if (!(await this.loggedIn(page))) throw new Error('the sign-up did not log the lobby in');
    const known = this.world.front.identity.players.get(player.username);
    return { ...player, uid: String(known.id), id: known.id };
  }

  loggedIn(page, timeoutMs = STEP_TIMEOUT_MS) {
    return this.waitFor(page, () => {
      const lobby = window.__p6.lobby();
      return Boolean(lobby && lobby.loggedin_node && lobby.loggedin_node.active);
    }, null, timeoutMs);
  }

  // The lobby's Tiến Lên icon: LobbyViewController.playGame(1), what its click calls. Up to the table list, answered.
  async openTableList(page) {
    await page.evaluate((gid) => window.__p6.lobby().playGame(gid, false), TIEN_LEN);
    const shown = await this.waitFor(page, () => {
      const list = window.__p6.component('TableListView');
      return Boolean(list && list.root && list.root.active && window.__p6.components('TableItemView').length > 0);
    }, null, BOOT_TIMEOUT_MS);
    if (!shown) throw new Error('the table list did not come up');
    // The list fades in over 0.2 s and its tiles pulse for 0.4 s (TableItemView.show): tapped only once they stand still.
    await sleep(700);
  }

  // The table list's tab of this many seats, tapped unless it is the one on (the client keeps the last one: Define.ts
  // state.IsTableSoloMode).
  async chooseSeats(page, seats) {
    const four = await page.evaluate(() => window.__p6.component('TableListView').tog_4_mode.isChecked);
    if (four === (seats === 4)) return;
    const from = this.world.front.wire.length;
    if (!(await this.tap(page, seats === 4 ? 'four-seats' : 'solo'))) throw new Error(`the ${seats}-seat tab takes no tap`);
    await this.world.until((w) => w.direction === 'out' && w.frame?.[1]?.cmd === 300, STEP_TIMEOUT_MS, 'the table list asked again after the tab', from);
    await sleep(700);
  }

  // From the table list: the stake's tile, tapped (cmd 313). The client then switches server and sends JoinRoom.
  async tapTile(page, { stake = 1000, seats = 2 } = {}) {
    await this.chooseSeats(page, seats);
    const from = this.world.front.wire.length;
    if (!(await this.tap(page, 'tile', stake))) throw new Error(`the tile of stake ${stake} takes no tap`);
    await this.world.until((w) => w.direction === 'in' && w.frame?.[0] === 6 && w.frame[3]?.cmd === 313, STEP_TIMEOUT_MS, 'cmd 313', from);
  }

  // …and on to a seat: JoinRoom, the 202, the scene of the table.
  async sitDown(page, { stake = 1000, seats = 2 } = {}) {
    await this.tapTile(page, { stake, seats });
    const seated = await this.waitTable(page, (t) => t.shown && t.me !== null && !t.me.empty);
    if (!seated) throw new Error('the table did not come up after the tile');
    // The scene's own fade-out (0.25 s) over: a tap during it would land on the black screen.
    await this.waitFor(page, () => {
      const f = window.__p6.look().fade;
      return !f || !f.on;
    });
  }

  // The whole way of a new player to the table list.
  async playerAtList() {
    const page = await this.newPage();
    await this.boot(page);
    const player = await this.signUp(page);
    await this.openTableList(page);
    return { page, player };
  }

  // …and to a seat. The table of the stub is set up by the probe BEFORE (who else sits there).
  async playerAtTable({ stake = 1000, seats = 2 } = {}) {
    const { page, player } = await this.playerAtList();
    this.world.table.stake = stake;
    this.world.table.seats = seats;
    await this.sitDown(page, { stake, seats });
    return { page, player };
  }

  // The table list, shown and answered, nothing over it: where a player stands after leaving a table.
  async atList(page, timeoutMs = STEP_TIMEOUT_MS) {
    const shown = await this.waitFor(page, () => {
      const look = window.__p6.look();
      const list = window.__p6.component('TableListView');
      return look.scene === 'scene_tableView' && Boolean(list && list.root && list.root.active) && !look.overlay && !(look.fade && look.fade.on)
        && window.__p6.components('TableItemView').length > 0;
    }, null, timeoutMs);
    if (shown) await sleep(700);
    return shown;
  }

  // From a seat back to the table list the way the server sends a player there (one [4,true,0,0,0,""]), then a new
  // table in the stub — set up by `arrange` — and the player seated at it again. One page serves a probe's cases.
  async seatAgain(page, player, arrange, { stake = 1000, seats = 2 } = {}) {
    const look = await this.look(page);
    if (look.scene !== 'scene_tableView') {
      this.world.remove(player.uid, '');
      if (!(await this.atList(page))) throw new Error('the client did not come back to the table list');
    }
    this.world.resetTable({ stake, seats });
    if (arrange) arrange(this.world);
    await this.sitDown(page, { stake, seats });
  }

  // Every frame of the page held up for `ms` (0 = as it is): a slower device, roughly — see page-probe.mjs.
  holdFrames(page, ms) { return page.evaluate((held) => window.__p6.holdFrames(held), ms); }

  // A tab hidden / shown: see page-probe.mjs.
  hideTab(page) { return page.evaluate(() => window.__p6.hideTab()); }

  showTab(page) { return page.evaluate(() => window.__p6.showTab()); }

  // SẴN SÀNG tapped, up to the icon the server's echo lights (TLFS:628-633).
  async ready(page) {
    if (!(await this.tap(page, 'ready'))) throw new Error('SẴN SÀNG takes no tap');
    if (!(await this.waitTable(page, (t) => t.me.ready && !t.buttons.ready))) throw new Error('the ready icon did not come on');
  }

  // A round dealt by the stub, up to the first turn's countdown on the page. The real seat holds MY_HAND.
  async deal(page, player, { first }) {
    const seq = await this.seq(page);
    const sentAt = Date.now();
    this.world.deal({ first, hands: { [player.uid]: MY_HAND } });
    const taken = await this.call(page, 'TienLenFullScreenGameView.handleMessage', seq, (c) => c.cmd === 250);
    const clock = await this.call(page, 'GameBaiPlayerView.startCountDown', seq, (c) => c.uid === first);
    if (!taken || !clock) throw new Error('the deal did not reach its first turn on the page');
    return { sentAt, takenAt: taken.at, firstTurnAt: clock.at };
  }

  // The frames the table view took since `sinceSeq`, in order: their cmd (or "[3]" / "[4]" for a room answer).
  async tookSince(page, sinceSeq) {
    return (await this.calls(page, sinceSeq)).filter((c) => c.fn === 'TienLenFullScreenGameView.handleMessage' || c.fn === 'TienLenFullScreenGameView.handleLeaveRoomResponse')
      .map((c) => (c.fn.endsWith('handleMessage') ? c.cmd : `[4]`));
  }

  // ---- the end of a run ----
  async close() {
    const evidence = { calls: [], samples: [], sockets: [], thrown: [] };
    for (const [i, page] of this.pages.entries()) {
      if (page.isClosed()) continue;
      const got = await page.evaluate(() => ({ calls: window.__p6.calls, samples: window.__p6.samples, sockets: window.__p6.sockets, hooked: window.__p6.hooked, thrown: window.__p6.thrown }))
        .catch((error) => ({ error: firstLine(error) }));
      for (const key of ['calls', 'samples', 'sockets']) evidence[key].push({ page: i + 1, ...(got.error ? { error: got.error } : { entries: got[key] }) });
      evidence.hooked = got.hooked ?? null;
      for (const text of got.thrown ?? []) evidence.thrown.push({ page: i + 1, text });
    }
    const mask = (text) => text.replace(/("signature":")[^"]*"/g, '$1…"').replace(/\b(at|rt|sg|ws)_[A-Za-z0-9_-]{8,}/g, '$1_…');
    const t0 = this.startedAt;
    const wire = this.world.front.wire.map((w) => mask(JSON.stringify({ atMs: w.atMs - t0, socket: w.socket, path: w.path, direction: w.direction,
      ...(w.frame ? { frame: w.frame } : {}), ...(w.by ? { by: w.by, code: w.code } : {}), ...(w.status ? { status: w.status } : {}), ...(w.unreadable ? { unreadable: w.unreadable } : {}) })));
    await fs.writeFile(path.join(this.dir, 'wire.jsonl'), `${wire.join('\n')}\n`);
    await fs.writeFile(path.join(this.dir, 'http.jsonl'),
      `${this.world.front.requests.map((r) => JSON.stringify({ atMs: r.atMs - t0, method: r.method, path: mask(r.path), status: r.status })).join('\n')}\n`);
    await fs.writeFile(path.join(this.dir, 'calls.json'), `${JSON.stringify(evidence.calls)}\n`);
    await fs.writeFile(path.join(this.dir, 'samples.json'), `${JSON.stringify(evidence.samples)}\n`);
    await fs.writeFile(path.join(this.dir, 'sockets.json'), `${JSON.stringify(evidence.sockets, null, 1)}\n`);
    await fs.writeFile(path.join(this.dir, 'console.txt'), `${this.console.map((c) => `${String(c.atMs).padStart(7)} p${c.page} [${c.type}] ${c.text}`).join('\n')}\n`);
    await fs.writeFile(path.join(this.dir, 'notes.txt'), `${this.notes.map((n) => `${String(n.atMs).padStart(7)} ${n.text}${n.detail === null ? '' : ` ${typeof n.detail === 'string' ? n.detail : JSON.stringify(n.detail)}`}`).join('\n')}\n`);
    await this.browser.close().catch(() => {});
    await this.world.front.close();
    return { hooked: evidence.hooked, thrown: evidence.thrown };
  }
}

// ---- reading a timeline -------------------------------------------------------------------------------------------------------
// The samples are CHANGES: what one says holds until the next. spansWhere gives the stretches over which `holds` held,
// the last one closed at `endAt` (when the samples were read).
export function spansWhere(samples, holds, endAt) {
  const spans = [];
  let open = null;
  for (const s of samples) {
    if (holds(s) && open === null) open = { from: s.at, scene: s.scene, view: s.view };
    else if (!holds(s) && open !== null) {
      spans.push({ ...open, to: s.at, ms: s.at - open.from });
      open = null;
    }
  }
  if (open !== null) spans.push({ ...open, to: endAt, ms: endAt - open.from, stillAtEnd: true });
  return spans;
}

// How long a toast with this text was ON the screen and how long it could be READ: on, at 80 % opacity or more, and the
// black transition screen — drawn over the toast (persistent/transition_fade_screen is a later sibling of
// persistent/noti) — under 20 %. With the scene it was read on.
export function toastReadable(samples, text, endAt) {
  const on = (s) => Boolean(s.toast && s.toast.on && s.toast.text === text && s.toast.opacity > 1);
  const readable = (s) => on(s) && s.toast.opacity >= 204 && !(s.fade && s.fade.on && s.fade.opacity >= 51);
  const onSpans = spansWhere(samples, on, endAt);
  const readSpans = spansWhere(samples, readable, endAt);
  return { readableMs: readSpans.reduce((sum, span) => sum + span.ms, 0), onScreenMs: onSpans.reduce((sum, span) => sum + span.ms, 0),
    firstOnAt: onSpans.length > 0 ? onSpans[0].from : null, scenes: [...new Set(readSpans.map((span) => span.scene))],
    onScenes: [...new Set(onSpans.map((span) => span.scene))], spans: readSpans.map((span) => ({ scene: span.scene, ms: span.ms })) };
}

// The scenes the page went through, in order, with the time each came up.
export function sceneTrail(samples) {
  const trail = [];
  for (const s of samples) if (trail.length === 0 || trail[trail.length - 1].scene !== s.scene) trail.push({ scene: s.scene, at: s.at });
  return trail;
}

// Frames of the stub's wire log from index `from`: what the client sent on card-game sockets, pings left out unless asked.
export function sent(world, from = 0, { pings = false } = {}) {
  return world.front.wire.slice(from).filter((w) => w.direction === 'in' && w.path.startsWith('/ws/cardgame') && (pings || w.frame?.[0] !== 7));
}

// ---- a round, as a probe plays it ---------------------------------------------------------------------------------------------
// The real seat's hand in every round a probe deals: 3♠ 3♣ 4♦ 5♠ 6♥ 7♣ 8♦ 9♠ 10♣ J♦ Q♥ K♠ A♣ — in the order the client shows it.
export const MY_HAND = sorted([card(3, 0), card(3, 1), card(4, 2), card(5, 0), card(6, 3), card(7, 1), card(8, 2), card(9, 0), card(10, 1), card(11, 2),
  card(12, 3), card(13, 0), card(1, 1)]);
// A hand that wins at the deal (3 … A, a "dragon": whR 10 has its banner in the prefab) plus a 2 — none of MY_HAND's cards.
export const DRAGON = sorted([card(3, 2), card(4, 3), card(5, 3), card(6, 2), card(7, 3), card(8, 3), card(9, 3), card(10, 3), card(11, 3), card(12, 2),
  card(13, 3), card(1, 3), card(2, 3)]);

// Cards nobody has shown yet: what a seat the probe plays turns out to have held, when the round ends.
function unseen(seen, count, skip = 0) {
  const taken = new Set([...MY_HAND, ...seen]);
  const free = [];
  for (let code = 0; code < 52; code++) if (!taken.has(code)) free.push(code);
  return sorted(free.slice(skip, skip + count));
}

// The round ends with `winner` playing `lastPlay` (§5.10: fP is the last play and the winner's row; ps the others, each
// with what it still held). Every loser pays its cards left × the stake; no fee (the client has no field for one).
export function endRound(world, { winner, lastPlay }) {
  const table = world.table;
  table.seen.push(...lastPlay);
  let total = 0;
  let skip = 0;
  const rows = [];
  for (const p of table.players.filter((one) => one.dealt && one.uid !== winner)) {
    const left = p.hand ? [...p.hand] : unseen(table.seen, p.left, skip);
    if (!p.hand) skip += p.left;
    const bill = left.length * table.stake;
    p.gold -= bill;
    total += bill;
    rows.push({ uid: p.uid, m: p.gold, mX: -bill, cs: left });
  }
  const won = table.seat(winner);
  won.gold += total;
  const frame = frames.finished({ uid: winner, dCs: lastPlay, m: won.gold, mX: total }, rows);
  world.endRound();
  world.toTable(frame);
  return frame;
}

// A round won at the deal (§5.10: no 250; ONE 252 without fP, a row for every seat dealt, each with its 13 cards, whR on
// the winner's). The owner and every ready seat are in; a real seat in it holds MY_HAND; the winner — a seat the probe
// plays — holds DRAGON. Everyone else pays 26 cards.
export function instantWin(world, { winner, whR = 10, watchersSnapshot = true }) {
  const table = world.table;
  const dealt = table.players.filter((p) => p.owner || p.ready);
  if (watchersSnapshot) {
    table.playing = true;
    for (const p of table.players) p.dealt = dealt.includes(p);
    for (const p of table.players) if (!p.dealt && p.bound !== null) p.bound.send(table.snapshot(p.uid));
  }
  const rows = [];
  let total = 0;
  let skip = 0;
  for (const p of dealt.filter((one) => one.uid !== winner)) {
    const bill = 26 * table.stake;
    p.gold -= bill;
    total += bill;
    const hand = p.real ? [...MY_HAND] : unseen(DRAGON, 13, skip);
    if (!p.real) skip += 13;
    rows.push({ uid: p.uid, m: p.gold, mX: -bill, cs: hand });
  }
  const won = table.seat(winner);
  won.gold += total;
  rows.push({ uid: winner, m: won.gold, mX: total, cs: [...DRAGON], whR });
  rows.sort((x, y) => table.seat(x.uid).sit - table.seat(y.uid).sit);
  const frame = frames.instantWin(rows);
  world.endRound();
  for (const p of table.players) p.ready = false;
  world.toTable(frame);
  return frame;
}

// A player sent away from a table, read off the page and the wire: from `sentAt` (wire index `from`, call number `seq`)
// to the end of the toast of `text` (pass null when no text is expected: the read then lasts `quietMs`).
export async function departure(s, page, { sentAt, from, seq, socket, text, quietMs = 4000 }) {
  const world = s.world;
  if (text !== null) {
    await s.waitFor(page, (wanted) => {
      const t = window.__p6.toast();
      return Boolean(t && t.on && t.text === wanted);
    }, text, 15_000);
    await sleep(3400);
  } else await sleep(quietMs);
  const endAt = Date.now();
  const samples = await s.samples(page, sentAt);
  const calls = await s.calls(page, seq);
  const trail = sceneTrail(samples);
  const list = trail.find((x) => x.scene === 'scene_tableView');
  const lobby = trail.find((x) => x.scene === 'game');
  const wire = world.front.wire.slice(from);
  const lobbyLogIn = wire.find((w) => w.direction === 'in' && w.frame?.[0] === 1 && w.path === s.socketPath(0));
  const took = calls.find((c) => c.fn === 'TienLenFullScreenGameView.handleLeaveRoomResponse') ?? null;
  const fadeStart = calls.find((c) => c.fn === 'TransitionFadeScreen.fadeIn') ?? null;
  const read = text === null ? null : toastReadable(samples, text, endAt);
  return {
    took, read, samples, calls,
    scenes: trail.map((x) => x.scene),
    tookAfterMs: took ? took.at - sentAt : null,
    // The table stays on the screen until the client's loader starts the fade to the next scene.
    tableStillShownMs: fadeStart ? fadeStart.at - sentAt : null,
    listAfterMs: list ? list.at - sentAt : null,
    lobbyAfterMs: lobby ? lobby.at - sentAt : null,
    toastAfterListMs: list && read && read.firstOnAt ? read.firstOnAt - list.at : null,
    socketClosedAfterMs: socket && socket.closedAt ? socket.closedAt - sentAt : null,
    socketClosedBy: socket ? socket.closedBy : null,
    lobbyLogInAfterMs: lobbyLogIn ? lobbyLogIn.atMs - sentAt : null,
    sent: sent(world, from).map((w) => ({ path: w.path, frame: w.frame[0] === 6 ? `6:${w.frame[3]?.cmd}` : w.frame[0] === 5 ? `5:${w.frame[3]?.cmd}` : w.frame[0] })),
  };
}
