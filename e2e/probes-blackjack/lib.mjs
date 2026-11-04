// The hands and the notebook of the Blackjack client probes (docs/HOP-DONG-BLACKJACK.md §10): a real browser (Playwright's
// pinned Chromium), the REAL client build served by the stub (e2e/stub/blackjack-world.mjs — no backend), and what a probe needs
// to drive the client to a table the way a player gets there: the table list's row, JoinRoom. Buttons are pressed with REAL
// taps; two exceptions, as in e2e/probes/lib.mjs: the lobby's game icon and the sign-up form.
// Same shape as e2e/probes-poker/lib.mjs, kept apart so that neither game's probes reach into the other's world.
import { chromium } from 'playwright';
import fs from 'node:fs/promises';
import path from 'node:path';
import { BLACKJACK, startBlackjackWorld } from '../stub/blackjack-world.mjs';
import { installBlackjackProbe } from './page-probe.mjs';

export const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, Math.max(0, ms)));
const BOOT_TIMEOUT_MS = 120_000;
const STEP_TIMEOUT_MS = 30_000;
const TAP_SETTLE_MS = 150;
const firstLine = (error) => String(error?.message ?? error).split('\n')[0];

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

  static async open({ id, codec, dir }) {
    await fs.rm(dir, { recursive: true, force: true });
    await fs.mkdir(dir, { recursive: true });
    const world = await startBlackjackWorld({ buildDir: process.env.CLIENT_BUILD || undefined });
    const browser = await chromium.launch();
    const session = new Session({ id, codec, dir, world, browser, context: null });
    session.context = await session.makeContext();
    return session;
  }

  async makeContext() {
    const context = await this.browser.newContext({ viewport: { width: 1280, height: 720 }, serviceWorkers: 'block' });
    context.on('console', (m) => this.console.push({ atMs: this.now(), type: m.type(), text: m.text().replace(/\b(at|rt|sg|ws)_[A-Za-z0-9_-]{8,}/g, '$1_…').slice(0, 400) }));
    context.on('weberror', (e) => this.pageErrors.push({ atMs: this.now(), text: `${e.error().name}: ${e.error().message}`.slice(0, 400) }));
    await context.addInitScript(installBlackjackProbe);
    return context;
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

  socketPath(slot = 0) { return `/ws/cardgame${slot ? `-s${slot}` : ''}${this.codec === 'json' ? '-json' : ''}`; }

  note(text, detail) {
    this.notes.push({ atMs: this.now(), text, detail: detail ?? null });
    if (process.env.PROBE_VERBOSE) console.log(`    [${this.id} ${this.codec} ${String(this.now()).padStart(6)} ms] ${text}${detail === undefined ? '' : ` ${JSON.stringify(detail)}`}`);
  }

  check(name, ok, detail) {
    this.checks.push({ name, ok: ok === true, atMs: this.now(), detail: detail ?? null });
    this.note(`${ok === true ? 'as recorded' : 'CHANGED'}: ${name}`, detail);
    return ok === true;
  }

  measure(name, value) {
    this.measured[name] = value;
    this.note(`measured: ${name}`, value);
  }

  async newPage({ ownProfile = this.pages.length > 0 } = {}) {
    const page = await (ownProfile ? await this.makeContext() : this.context).newPage();
    this.pages.push(page);
    page.on('dialog', (d) => d.dismiss().catch(() => {}));
    return page;
  }

  async shot(page, name) {
    this.shots += 1;
    const file = `${String(this.shots).padStart(2, '0')}-${name}.png`;
    await page.screenshot({ path: path.join(this.dir, file) }).catch((error) => this.note(`screenshot ${file} failed`, firstLine(error)));
    return file;
  }

  table(page) { return page.evaluate(() => window.__p6.table()); }

  calls(page, sinceSeq = 0) { return page.evaluate((seq) => window.__p6.since(seq), sinceSeq); }

  seq(page) { return page.evaluate(() => window.__p6.seq); }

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

  // A tap on a button that must come up: waits for it, taps it, and waits for the room command it sends.
  async press(page, what, cmd, arg) {
    const shown = await this.waitFor(page, ([w, a]) => Boolean(window.__p6.point(w, a)), [what, arg ?? null], 15_000);
    if (!shown) throw new Error(`${what} never came up`);
    const from = this.world.front.wire.length;
    await sleep(350);          // The slide of the button (0,2 s) ends: a button still moving takes no tap (BFS:498-522).
    if (!(await this.tap(page, what, arg))) throw new Error(`${what} takes no tap`);
    return this.world.sentRoom(cmd, 5_000, from).catch(() => null);
  }

  async boot(page) {
    await page.goto(this.pageUrl, { waitUntil: 'commit', timeout: BOOT_TIMEOUT_MS });
    const ready = await this.waitFor(page, () => {
      const popups = window.__p6 && window.__p6.cls('PopupController');
      return Boolean(window.__p6 && window.__p6.lobby() && popups && popups.getInstance && popups.getInstance());
    }, null, BOOT_TIMEOUT_MS);
    if (!ready) throw new Error('the lobby did not come up');
  }

  async signUp(page) {
    const suffix = `${Date.now()}`.slice(-9);
    const player = { username: `bj${suffix}`, displayName: `bjn${suffix}`, password: `Pw${suffix}x9` };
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
    const loggedIn = await this.waitFor(page, () => {
      const lobby = window.__p6.lobby();
      return Boolean(lobby && lobby.loggedin_node && lobby.loggedin_node.active);
    });
    if (!loggedIn) throw new Error('the sign-up did not log the lobby in');
    const known = this.world.front.identity.players.get(player.username);
    return { ...player, uid: String(known.id), id: known.id };
  }

  async openTableList(page) {
    await page.evaluate((gid) => window.__p6.lobby().playGame(gid, false), BLACKJACK);
    const shown = await this.waitFor(page, () => {
      const list = window.__p6.component('TableListView');
      return Boolean(list && list.root && list.root.active && window.__p6.components('TableItemView').length > 0);
    }, null, BOOT_TIMEOUT_MS);
    if (!shown) throw new Error('the table list did not come up');
    await sleep(800);
  }

  // From the table list: the table's row tapped (onJoinRoom, TIV:112), the switch to the table server's socket, JoinRoom, the 202.
  async sitDown(page) {
    if (!(await this.tap(page, 'row', this.world.table.rid))) throw new Error('the table\'s row takes no tap');
    if (!(await this.waitTable(page, (t) => t.shown && t.me !== null))) throw new Error('the table did not come up');
    await sleep(800);
  }

  async playerAtTable() {
    const page = await this.newPage();
    await this.boot(page);
    const player = await this.signUp(page);
    await this.openTableList(page);
    await this.sitDown(page);
    return { page, player };
  }

  async close() {
    const evidence = { calls: [], sockets: [], thrown: [] };
    for (const [i, page] of this.pages.entries()) {
      if (page.isClosed()) continue;
      const got = await page.evaluate(() => ({ calls: window.__p6.calls, sockets: window.__p6.sockets, hooked: window.__p6.hooked, thrown: window.__p6.thrown }))
        .catch((error) => ({ error: firstLine(error) }));
      for (const key of ['calls', 'sockets']) evidence[key].push({ page: i + 1, ...(got.error ? { error: got.error } : { entries: got[key] }) });
      evidence.hooked = got.hooked ?? null;
      for (const text of got.thrown ?? []) evidence.thrown.push({ page: i + 1, text });
    }
    const mask = (text) => text.replace(/("signature":")[^"]*"/g, '$1…"').replace(/\b(at|rt|sg|ws)_[A-Za-z0-9_-]{8,}/g, '$1_…');
    const t0 = this.startedAt;
    const wire = this.world.front.wire.map((w) => mask(JSON.stringify({ atMs: w.atMs - t0, socket: w.socket, path: w.path, direction: w.direction, ...(w.frame ? { frame: w.frame } : {}) })));
    await fs.writeFile(path.join(this.dir, 'wire.jsonl'), `${wire.join('\n')}\n`);
    await fs.writeFile(path.join(this.dir, 'calls.json'), `${JSON.stringify(evidence.calls)}\n`);
    await fs.writeFile(path.join(this.dir, 'sockets.json'), `${JSON.stringify(evidence.sockets, null, 1)}\n`);
    await fs.writeFile(path.join(this.dir, 'console.txt'), `${this.console.map((c) => `${String(c.atMs).padStart(7)} [${c.type}] ${c.text}`).join('\n')}\n`);
    await fs.writeFile(path.join(this.dir, 'notes.txt'), `${this.notes.map((n) => `${String(n.atMs).padStart(7)} ${n.text}${n.detail === null ? '' : ` ${JSON.stringify(n.detail)}`}`).join('\n')}\n`);
    await this.browser.close().catch(() => {});
    await this.world.front.close();
    return { hooked: evidence.hooked, thrown: evidence.thrown };
  }
}

// Frames the client sent on card-game sockets from wire index `from`, pings left out.
export function sent(world, from = 0) {
  return world.front.wire.slice(from).filter((w) => w.direction === 'in' && w.path.startsWith('/ws/cardgame') && w.frame?.[0] !== 7);
}

// Calls of `fn` from `sinceSeq` on, by the probe's short name of it.
export const namesOf = (calls, fn) => calls.filter((c) => c.fn === `AloneBlackjackFullScreenGameView.${fn}`);

// The money the client set on a seat from `sinceSeq` on, in order.
export const moneySet = (calls, uid) => calls.filter((c) => c.fn === 'AloneBlackjackPlayerView.setMoney' && c.uid === uid).map((c) => c.money);

// The client back to its table's rest after a round: handlePendingPlayers, gameState PREPARING_TO_START (BFS:424-431).
export async function waitForRest(s, page, sinceSeq, timeoutMs = 40_000) {
  const rested = await s.call(page, 'AloneBlackjackFullScreenGameView.handlePendingPlayers', sinceSeq, () => true, timeoutMs);
  if (!rested) throw new Error('the table did not clean up after the 1012');
  await s.waitTable(page, (t) => t.game === 'PREPARING', undefined, 5_000);
  return rested;
}
