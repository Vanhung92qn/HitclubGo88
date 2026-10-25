// The hands of the Mậu Binh probes: the Tiến Lên probes' Session (lib.mjs — a real Chromium, the real client build, the
// wire log, the notebook) on the Mậu Binh stub (e2e/stub/maubinh-world.mjs), with the eyes of binh-page-probe.mjs.
// Buttons are pressed with REAL taps where the player taps (a stake's tile, SẴN SÀNG, BẮT ĐẦU, Xếp Xong, Xếp Lại, Báo
// Binh) and cards are moved with a REAL drag; one exception, as in lib.mjs: the lobby's game icon (playGame(4)).
import { chromium } from 'playwright';
import fs from 'node:fs/promises';
import { BINH, startMauBinhWorld } from '../stub/maubinh-world.mjs';
import { Session, sleep } from './lib.mjs';
import { installPageProbe } from './page-probe.mjs';
import { installBinhPageProbe } from './binh-page-probe.mjs';

const BOOT_TIMEOUT_MS = 120_000;
const STEP_TIMEOUT_MS = 30_000;
const TAP_SETTLE_MS = 120;

export class BinhSession extends Session {
  static async open({ id, codec, dir }) {
    await fs.rm(dir, { recursive: true, force: true });
    await fs.mkdir(dir, { recursive: true });
    const world = await startMauBinhWorld({ buildDir: process.env.CLIENT_BUILD || undefined });
    const browser = await chromium.launch();
    const context = await browser.newContext({ viewport: { width: 1280, height: 720 }, serviceWorkers: 'block' });
    const session = new BinhSession({ id, codec, dir, world, browser, context });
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
    await context.addInitScript(installBinhPageProbe);
    return session;
  }

  binh(page) { return page.evaluate(() => window.__p6.binh()); }

  // Waits until the Binh view holds this — a predicate over window.__p6.binh(), by its source.
  waitBinh(page, predicate, arg, timeoutMs = STEP_TIMEOUT_MS) {
    return this.waitFor(page, ({ source, value }) => {
      const t = window.__p6.binh && window.__p6.binh();
      // eslint-disable-next-line no-new-func
      return Boolean(t) && Boolean(new Function('t', 'arg', `return (${source})(t, arg);`)(t, value));
    }, { source: predicate.toString(), value: arg ?? null }, timeoutMs);
  }

  async tapBinh(page, what, arg) {
    await sleep(TAP_SETTLE_MS);
    const point = await page.evaluate(([w, a]) => window.__p6.binhPoint(w, a), [what, arg ?? null]);
    if (!point) {
      this.note(`tap ${what}: nowhere to tap`);
      return false;
    }
    await page.mouse.click(point.x, point.y);
    this.note(`tap ${what}${arg === undefined ? '' : ` ${arg}`}`, { x: Math.round(point.x), y: Math.round(point.y) });
    return true;
  }

  // A real drag of one of my cards onto another (BV:167-254: touch start on a card, move, end over another: they swap).
  async drag(page, fromCode, toCode) {
    await sleep(TAP_SETTLE_MS);
    const [from, to] = await page.evaluate(([a, b]) => [window.__p6.binhPoint('card', a), window.__p6.binhPoint('card', b)], [fromCode, toCode]);
    if (!from || !to) return false;
    await page.mouse.move(from.x, from.y);
    await page.mouse.down();
    for (let step = 1; step <= 8; step++) {
      await page.mouse.move(from.x + ((to.x - from.x) * step) / 8, from.y + ((to.y - from.y) * step) / 8);
      await sleep(16);
    }
    await page.mouse.up();
    this.note(`drag ${fromCode} onto ${toCode}`);
    return true;
  }

  // The lobby's Mậu Binh icon: LobbyViewController.playGame(4), what its click calls. Up to the table list, answered.
  async openTableList(page) {
    await page.evaluate((gid) => window.__p6.lobby().playGame(gid, false), BINH);
    const shown = await this.waitFor(page, () => {
      const list = window.__p6.component('TableListView');
      return Boolean(list && list.root && list.root.active && window.__p6.components('TableItemView').length > 0);
    }, null, BOOT_TIMEOUT_MS);
    if (!shown) throw new Error('the table list did not come up');
    await sleep(700);
  }

  // From the table list: the stake's cell, tapped (cmd 313); the client switches server and sends JoinRoom; up to the
  // Binh table on the page, its fade over.
  async sitDown(page, { stake = 1000 } = {}) {
    const from = this.world.front.wire.length;
    if (!(await this.tap(page, 'tile', stake))) throw new Error(`the cell of stake ${stake} takes no tap`);
    const asked = await this.world.until((w) => w.direction === 'in' && w.frame?.[0] === 6 && w.frame[3]?.cmd === 313, STEP_TIMEOUT_MS, 'cmd 313', from);
    const seated = await this.waitBinh(page, (t) => t.shown && t.me !== null, null, BOOT_TIMEOUT_MS);
    if (!seated) throw new Error('the Binh table did not come up after the cell');
    await this.waitFor(page, () => {
      const f = window.__p6.look().fade;
      return !f || !f.on;
    });
    await sleep(500);
    return asked.frame[3];
  }

  async playerAtTable({ stake = 1000 } = {}) {
    const page = await this.newPage();
    await this.boot(page);
    const player = await this.signUp(page);
    await this.openTableList(page);
    this.world.table.stake = stake;
    const asked = await this.sitDown(page, { stake });
    return { page, player, asked };
  }

  // The room commands the client sent since `from` (an index of world.roomLog), by cmd.
  sentInRoom(from = 0, cmd = null) { return this.world.roomLog.slice(from).filter((e) => cmd === null || e.cmd === cmd); }

  async waitSent(cmd, from, what = `cmd ${cmd}`, timeoutMs = STEP_TIMEOUT_MS) {
    const until = Date.now() + timeoutMs;
    for (;;) {
      const found = this.sentInRoom(from, cmd)[0];
      if (found) return found;
      if (Date.now() >= until) throw new Error(`the client did not send ${what} within ${timeoutMs} ms`);
      await sleep(25);
    }
  }
}

export { sleep };
