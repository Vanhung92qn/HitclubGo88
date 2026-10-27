// The hands and the notebook of the Sâm client probes (docs/HOP-DONG-SAM-LOC.md §10): the session of ../probes/lib.mjs —
// a real browser, the REAL client build, real taps — at a Sâm table of the stub (../stub/sam-world.mjs), with the Sâm
// table's own eyes (sam-page-probe.mjs) beside the general ones (../probes/page-probe.mjs).
import { chromium } from 'playwright';
import fs from 'node:fs/promises';
import path from 'node:path';
import { Session, sleep } from '../probes/lib.mjs';
import { installPageProbe } from '../probes/page-probe.mjs';
import { SAM, startSamWorld } from '../stub/sam-world.mjs';
import { installSamProbe } from './sam-page-probe.mjs';

export { sleep };

const BOOT_TIMEOUT_MS = 120_000;
const STEP_TIMEOUT_MS = 30_000;
const TAP_SETTLE_MS = 120;
const firstLine = (error) => String(error?.message ?? error).split('\n')[0];

export class SamSession extends Session {
  static async open({ id, codec, dir }) {
    await fs.rm(dir, { recursive: true, force: true });
    await fs.mkdir(dir, { recursive: true });
    const world = await startSamWorld({ buildDir: process.env.CLIENT_BUILD || undefined });
    const browser = await chromium.launch();
    const context = await browser.newContext({ viewport: { width: 1280, height: 720 }, serviceWorkers: 'block' });
    const session = new SamSession({ id, codec, dir, world, browser, context });
    context.on('console', (m) => session.console.push({ atMs: session.now(), page: session.pages.indexOf(m.page()) + 1, type: m.type(),
      text: m.text().replace(/\b(at|rt|sg|ws)_[A-Za-z0-9_-]{8,}/g, '$1_…').slice(0, 400) }));
    context.on('weberror', (e) => session.pageErrors.push({ atMs: session.now(), text: `${e.error().name}: ${e.error().message}`.slice(0, 400) }));
    await context.addInitScript(() => {
      try {
        localStorage.setItem('debug', '1');
      } catch {
        // Storage blocked: the console stays quiet.
      }
    });
    await context.addInitScript(installPageProbe);
    await context.addInitScript(installSamProbe);
    return session;
  }

  // ---- reading the Sâm table ----
  sam(page) { return page.evaluate(() => window.__sam.table()); }

  samSeq(page) { return page.evaluate(() => window.__sam.seq); }

  samCalls(page, sinceSeq = 0) { return page.evaluate((seq) => window.__sam.since(seq), sinceSeq); }

  samSamples(page, sinceAt = 0) { return page.evaluate((at) => window.__sam.samples.filter((s) => s.at >= at), sinceAt); }

  // Waits until the Sâm table holds this — a predicate over window.__sam.table(), by its source.
  waitSam(page, predicate, arg, timeoutMs = STEP_TIMEOUT_MS) {
    return this.waitFor(page, ({ source, value }) => {
      const t = window.__sam.table();
      // eslint-disable-next-line no-new-func
      return t !== null && Boolean(new Function('t', 'arg', `return (${source})(t, arg);`)(t, value));
    }, { source: predicate.toString(), value: arg ?? null }, timeoutMs);
  }

  // The first call of the Sâm view's function `fn` noted after `sinceSeq` that the predicate takes, waited for.
  async samCall(page, fn, sinceSeq, predicate = () => true, timeoutMs = STEP_TIMEOUT_MS) {
    const until = Date.now() + timeoutMs;
    for (;;) {
      const found = (await this.samCalls(page, sinceSeq)).find((c) => c.fn === fn && predicate(c));
      if (found) return found;
      if (Date.now() >= until) return null;
      await sleep(50);
    }
  }

  // A REAL tap on a node of the Sâm table (sam-page-probe.mjs knows them by name).
  async tapSam(page, what, arg) {
    await sleep(TAP_SETTLE_MS);
    const point = await page.evaluate(([w, a]) => window.__sam.point(w, a), [what, arg ?? null]);
    if (!point) {
      this.note(`tap ${what}${arg === undefined ? '' : ` ${arg}`}: nowhere to tap`);
      return false;
    }
    await page.mouse.click(point.x, point.y);
    this.note(`tap ${what}${arg === undefined ? '' : ` ${arg}`}`, { x: Math.round(point.x), y: Math.round(point.y) });
    return true;
  }

  // ---- the way to a Sâm table ----
  // The lobby's Sâm icon: LobbyViewController.playGame(2), what its click calls. Up to the table list, answered.
  async openTableList(page) {
    await page.evaluate((gid) => window.__p6.lobby().playGame(gid, false), SAM);
    const shown = await this.waitFor(page, () => {
      const list = window.__p6.component('TableListView');
      return Boolean(list && list.root && list.root.active && window.__p6.components('TableItemView').length > 0);
    }, null, BOOT_TIMEOUT_MS);
    if (!shown) throw new Error('the table list did not come up');
    await sleep(700);
  }

  // The list's tab: "solo" (2 seats) or the other one, which is five at Sâm (TLV:285-290).
  async chooseSeats(page, seats) {
    const five = await page.evaluate(() => window.__p6.component('TableListView').tog_4_mode.isChecked);
    if (five === (seats === 5)) return;
    const from = this.world.front.wire.length;
    if (!(await this.tap(page, seats === 5 ? 'four-seats' : 'solo'))) throw new Error(`the ${seats}-seat tab takes no tap`);
    await this.world.until((w) => w.direction === 'out' && w.frame?.[1]?.cmd === 300, STEP_TIMEOUT_MS, 'the table list asked again after the tab', from);
    await sleep(700);
  }

  async sitDown(page, { stake = 1000, seats = 2 } = {}) {
    await this.tapTile(page, { stake, seats });
    const seated = await this.waitSam(page, (t) => t.shown && t.me !== null && !t.me.empty, null, BOOT_TIMEOUT_MS);
    if (!seated) throw new Error('the Sâm table did not come up after the tile');
    await this.waitFor(page, () => {
      const f = window.__p6.look().fade;
      return !f || !f.on;
    });
  }

  async playerAtTable({ stake = 1000, seats = 2 } = {}) {
    const { page, player } = await this.playerAtList();
    this.world.table.stake = stake;
    this.world.table.seats = seats;
    await this.sitDown(page, { stake, seats });
    return { page, player };
  }

  // SẴN SÀNG tapped, up to the icon the server's echo lights.
  async ready(page) {
    if (!(await this.tapSam(page, 'ready'))) throw new Error('SẴN SÀNG takes no tap');
    if (!(await this.waitSam(page, (t) => t.me.ready && !t.buttons.ready))) throw new Error('the ready icon did not come on');
  }

  // ---- the end of a run: the general evidence, and the Sâm table's ----
  async close() {
    const evidence = [];
    for (const [i, page] of this.pages.entries()) {
      if (page.isClosed()) continue;
      const got = await page.evaluate(() => ({ calls: window.__sam.calls, samples: window.__sam.samples, hooked: window.__sam.hooked }))
        .catch((error) => ({ error: firstLine(error) }));
      evidence.push({ page: i + 1, ...got });
    }
    await fs.writeFile(path.join(this.dir, 'sam.json'), `${JSON.stringify(evidence)}\n`);
    const closed = await super.close();
    return { ...closed, samHooked: evidence.map((e) => e.hooked ?? e.error ?? null) };
  }
}

// The samples of a Sâm page are CHANGES: the stretches over which `holds` held, the last one closed at `endAt`.
export function samSpans(samples, holds, endAt) {
  const spans = [];
  let open = null;
  for (const s of samples) {
    if (holds(s) && open === null) open = { from: s.at };
    else if (!holds(s) && open !== null) {
      spans.push({ ...open, to: s.at, ms: s.at - open.from });
      open = null;
    }
  }
  if (open !== null) spans.push({ ...open, to: endAt, ms: endAt - open.from, stillAtEnd: true });
  return spans;
}
