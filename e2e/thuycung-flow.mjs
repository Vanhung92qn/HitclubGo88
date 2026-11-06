#!/usr/bin/env node
// Acceptance check of client patch #26 (docs/THIET-KE-SLOT-LON.md §16.4, docs/HOP-DONG-SLOT-LON.md §14 item 10): the real web client, against a real game host and database
// started by e2e/thuycung-local.mjs. One player signs up, opens Thủy Cung (game 205) from the lobby, sits at the stake of 100 on its 20 lines and spins with an operator's
// order of three bottles on line 1: the spin pays its line ×1 and opens "Kho báu". Nothing is clicked: the round ends on its 15 s timer, and its total is read where the
// client writes it (MIBSummaryView.setText, "TỪ KHO BÁU VỪA RỒI"). On a round with a compass the client before the patch multiplies by the compasses OPENED - none here -
// and shows less than the round paid; patched, it multiplies by MG.rate and shows what the round paid. The verdict holds the total shown against the money: the client's
// own MG (m), the database (bonus_won) and the wallet's move. A round with no compass shows the same either way: the flow spins again, an order each time, until a round
// has one.
//
// Environment:
//   BASE_URL            the site e2e/thuycung-local.mjs serves
//   E2E_PG              the database's connection, for psql (a libpq URL): only the harness's own database
//   E2E_PSQL            psql (default on the PATH)
//   E2E_ARTIFACTS_DIR   where to write the artifacts (default ./e2e-artifacts/thuycung-<UTC stamp>)
//   E2E_CHROME          the browser (default the machine's Chrome)
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawnSync } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const THUY_CUNG = 205;
const STAKE = 100;
const LINES = 20;
// Three bottles from reel 1 on the middle row (line 1); the bottom and top rows run on no line (backend ThuyCungSpinStoreTests).
const BOTTLES = [2, 3, 4, 2, 3, 0, 0, 0, 4, 2, 2, 3, 4, 2, 3];
const COMPASS = -1;
const ATTEMPTS = 10;
const BOOT_MS = 180_000;
const STEP_MS = 30_000;
const JOIN_MS = 180_000;
// The round's 15 s timer after its 2.5 s, the summary's 0 s: well within a minute.
const ROUND_MS = 60_000;
const TOTAL_WORDS = 'TỪ KHO BÁU VỪA RỒI';

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

class Recorder {
  constructor(dir) {
    this.dir = dir;
    this.started = Date.now();
    this.steps = [];
    this.pageErrors = [];
    this.httpErrors = [];
  }

  now() { return Date.now() - this.started; }

  step(name, ok, detail) {
    this.steps.push({ atMs: this.now(), name, ok: Boolean(ok), detail });
    console.log(`${ok ? 'ok  ' : 'FAIL'} ${name}${detail === undefined ? '' : ` :: ${JSON.stringify(detail).slice(0, 700)}`}`);
    return Boolean(ok);
  }

  async save() {
    await fs.mkdir(this.dir, { recursive: true });
    await fs.writeFile(path.join(this.dir, 'steps.json'), JSON.stringify(this.steps, null, 1));
    await fs.writeFile(path.join(this.dir, 'errors.json'), JSON.stringify({ page: this.pageErrors, http: this.httpErrors }, null, 1));
  }
}

function psql(sql) {
  const pg = process.env.E2E_PSQL ?? 'psql';
  const run = spawnSync(pg, [process.env.E2E_PG, '-Atc', sql], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}

const balanceOf = (playerId) => Number(psql(`SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = ${playerId}`));

// The page's own helpers, on the client's components.
function pageHelpers() {
  window.__tc = {
    summaries: [],
    cls(name) { return window.cc && cc.js.getClassByName(name); },
    anyComponent(name) {
      const cls = this.cls(name);
      const scene = window.cc && cc.director.getScene();
      return cls && scene ? scene.getComponentsInChildren(cls)[0] || null : null;
    },
    component(name) {
      const cls = this.cls(name);
      const scene = window.cc && cc.director.getScene();
      if (!cls || !scene) return null;
      return scene.getComponentsInChildren(cls).find((c) => c.node && c.node.activeInHierarchy) || null;
    },
    lobby() { const c = this.cls('LobbyViewController'); return c ? c.instance : null; },
    lobbyState() {
      const lobby = this.lobby();
      return { ready: Boolean(lobby), loggedIn: Boolean(lobby && lobby.loggedin_node && lobby.loggedin_node.active), name: lobby && lobby.lb_name ? lobby.lb_name.string : null };
    },
    view() { return this.anyComponent('MIBFullScreenGameView'); },
    viewState() {
      const v = this.view();
      if (!v) return null;
      return {
        lobby: Boolean(v.lobby_node && v.lobby_node.active),
        main: Boolean(v.main_node && v.main_node.active),
        bet: v.bet,
        lines: Array.isArray(v.lineArr) ? v.lineArr.length : -1,
        stopped: Boolean(v.mib_SlotMachineCmp && v.mib_SlotMachineCmp.isStopped()),
        trial: v.isTrial,
        jackpots: v.lblJackpot ? v.lblJackpot.string : null,
      };
    },
    // As the stake's button in its lobby does (MIBFullScreenGameView.showMain): every line checked.
    sit(index) {
      const v = this.view();
      if (!v) return false;
      v.showMain(index);
      return true;
    },
    // As the spin button does when the reels are still (MIBFullScreenGameView.spin).
    spin() {
      const v = this.view();
      if (!v || !v.mib_SlotMachineCmp.isStopped()) return false;
      v.spin();
      return true;
    },
    // Every total the client writes on its summary board, as it writes it.
    hookSummary() {
      const cls = this.cls('MIBSummaryView');
      if (!cls) return false;
      if (cls.prototype.__tcHooked) return true;
      const original = cls.prototype.setText;
      const summaries = this.summaries;
      cls.prototype.setText = function (title, amount, subtitle) {
        summaries.push({ title: String(title), amount: String(amount), subtitle: String(subtitle ?? ''), at: Date.now() });
        return original.apply(this, arguments);
      };
      cls.prototype.__tcHooked = true;
      return true;
    },
    bonusState() {
      const b = this.anyComponent('MIBBonusView');
      if (!b || !b.root || !b.root.active || !Array.isArray(b.wonMNGItems) || b.wonMNGItems.length === 0) return null;
      return {
        items: b.wonMNGItems.map((item) => Number(item.id)),
        b2: b.wonMNGItems.map((item) => Number(item.rate)),
        rate: Number(b.multiRateLast),
        multiRate: Number(b.multiRate),
        m: Number(b.totalMiniGameWonMoney),
        opened: Number(b.openedCount),
      };
    },
    bonusShown() {
      const b = this.anyComponent('MIBBonusView');
      return Boolean(b && b.root && b.root.active);
    },
  };
}

function attach(page, rec) {
  page.on('pageerror', (e) => rec.pageErrors.push({ atMs: rec.now(), text: `${e.name}: ${e.message}`.slice(0, 600) }));
  page.on('console', (m) => {
    const text = m.text();
    if (m.type() === 'error' && !text.includes('Failed to load resource')) rec.pageErrors.push({ atMs: rec.now(), text: `console: ${text}`.slice(0, 600) });
  });
  page.on('response', (response) => {
    if (response.status() >= 500) rec.httpErrors.push({ atMs: rec.now(), url: new URL(response.url()).pathname, status: response.status() });
  });
  page.on('dialog', (d) => d.dismiss().catch(() => {}));
}

async function waitFor(page, predicate, arg, timeoutMs) {
  try {
    await page.waitForFunction(predicate, arg, { timeout: timeoutMs, polling: 100 });
    return true;
  } catch {
    return false;
  }
}

async function shot(page, rec, name) {
  await page.screenshot({ path: path.join(rec.dir, `${name}.png`) });
}

// One spin under an order of three bottles, its round left to its timer: what the client showed, what the round paid, whether it had a compass.
async function treasure(page, rec, playerId, attempt) {
  const label = `spin ${attempt}`;
  psql(`INSERT INTO game.slot_force (game_id, player_id, symbols, created_by) VALUES (${THUY_CUNG}, ${playerId}, '{${BOTTLES.join(',')}}', 'e2e')`);
  const before = balanceOf(playerId);
  const summariesBefore = await page.evaluate(() => window.__tc.summaries.length);
  if (!rec.step(`${label}: the reels still, the spin pressed`, await waitFor(page, () => window.__tc.viewState().stopped, null, STEP_MS) && await page.evaluate(() => window.__tc.spin()), await page.evaluate(() => window.__tc.viewState()))) return null;
  if (!rec.step(`${label}: "Kho báu" opens`, await waitFor(page, () => window.__tc.bonusState() !== null, null, ROUND_MS), await page.evaluate(() => window.__tc.viewState()))) return null;
  const round = await page.evaluate(() => window.__tc.bonusState());
  const compasses = round.items.filter((item) => item === COMPASS).length;
  rec.step(`${label}: the round as told (${round.items.length} items, ${compasses} compass(es), MG.rate ${round.rate}), nothing clicked`, round.opened === 0 && round.rate === 1 + compasses, round);
  await shot(page, rec, `${label.replace(' ', '-')}-treasure`);

  // Left alone: the timer ends the round and the client writes its total.
  const written = await waitFor(page, ({ since, words }) => window.__tc.summaries.slice(since).some((s) => s.subtitle === words), { since: summariesBefore, words: TOTAL_WORDS }, ROUND_MS);
  const summary = (await page.evaluate((since) => window.__tc.summaries.slice(since), summariesBefore)).find((s) => s.subtitle === TOTAL_WORDS);
  if (!rec.step(`${label}: the timer ends the round, the client writes its total`, written && summary, summary)) return null;
  await shot(page, rec, `${label.replace(' ', '-')}-total`);
  const shown = Number(summary.amount.replace(/[^0-9]/g, ''));

  // The money: the client's own sum on MG (§11.7), the spin's row, the wallet.
  const sum = round.b2.reduce((total, b2) => total + b2, 0);
  const [won, bonusWon, totalBet, multiplier, items] = psql(
    `SELECT won, bonus_won, total_bet, bonus_multiplier, bonus_items FROM game.slot_spin WHERE player_id = ${playerId} AND game_id = ${THUY_CUNG} ORDER BY id DESC LIMIT 1`).split('|');
  rec.step(`${label}: MG.m is the client's own sum, Σ b2 × the line's stake × MG.rate`, round.m === sum * STAKE * round.rate, { m: round.m, sum, rate: round.rate });
  rec.step(`${label}: the database paid that round: bonus_won, its multiplier and items`, Number(bonusWon) === round.m && Number(multiplier) === round.rate && items === `{${round.items.join(',')}}`, { bonusWon, multiplier, items });
  const after = balanceOf(playerId);
  rec.step(`${label}: the wallet moved by the line, the round and the bet`, after - before === Number(won) + Number(bonusWon) - Number(totalBet), { before, after, won, bonusWon, totalBet });
  return { shown, paid: round.m, compasses, unpatched: sum * STAKE };
}

async function run(page, rec, player) {
  await page.goto(process.env.BASE_URL, { waitUntil: 'commit', timeout: BOOT_MS });
  if (!rec.step('the lobby is ready, logged out', await waitFor(page, () => {
    const s = window.__tc && window.__tc.lobbyState();
    const popups = window.__tc && window.__tc.cls('PopupController');
    return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
  }, null, BOOT_MS))) return;

  await page.evaluate(() => {
    const lobby = window.__tc.lobby();
    lobby.btn_register.node.emit('click', lobby.btn_register);
  });
  if (!rec.step('the register popup opens', await waitFor(page, () => Boolean(window.__tc.component('RegisterPopup')), null, STEP_MS))) return;
  await page.evaluate((p) => {
    const r = window.__tc.component('RegisterPopup');
    r.edtBox_username.string = p.username;
    r.edtBox_password.string = p.password;
    r.edtBox_retype_password.string = p.password;
    r.edtBox_displayname.string = p.displayName;
    r.registerAcc();
  }, player);
  if (!rec.step('signed up, logged in', await waitFor(page, (name) => {
    const s = window.__tc.lobbyState();
    return s.loggedIn && s.name === name;
  }, player.displayName, STEP_MS), await page.evaluate(() => window.__tc.lobbyState()))) return;
  const playerId = psql(`SELECT id FROM identity.player WHERE username = '${player.username}'`);

  await page.evaluate((gid) => window.__tc.lobby().playGame(gid), THUY_CUNG);
  if (!rec.step('Thủy Cung opens from the lobby', await waitFor(page, () => window.__tc.viewState() !== null && window.__tc.cls('MIBSummaryView') !== null, null, JOIN_MS), await page.evaluate(() => window.__tc.viewState()))) return;
  rec.step('the harness hears the summary board (hook on MIBSummaryView.setText)', await page.evaluate(() => window.__tc.hookSummary()));
  // showMain does nothing while the game's top bar still slides in (_topTweening): asked again until the table is up.
  let seated = false;
  for (let tries = 0; tries < 15 && !seated; tries++) {
    await sleep(2_000);
    await page.evaluate(() => window.__tc.sit(0));
    seated = await waitFor(page, ({ stake, lines }) => {
      const s = window.__tc.viewState();
      return s.main && s.bet === stake && s.lines === lines && s.stopped && !s.trial;
    }, { stake: STAKE, lines: LINES }, 2_000);
  }
  if (!rec.step(`seated at the stake of ${STAKE} on ${LINES} lines, the reels still`, seated, await page.evaluate(() => window.__tc.viewState()))) return;
  await shot(page, rec, 'seated');

  for (let attempt = 1; attempt <= ATTEMPTS; attempt++) {
    const result = await treasure(page, rec, playerId, attempt);
    if (!result) return;
    if (result.compasses === 0) {
      // No compass: the client's total is the same before and after the patch - still what the round paid.
      rec.step(`spin ${attempt}: no compass in the round, its total ${result.shown} is what it paid (the patch is not tested by it)`, result.shown === result.paid, result);
    } else {
      rec.step(`spin ${attempt}: a round with ${result.compasses} compass(es), none opened - the total shown is what the round paid (unpatched it would read ${result.unpatched})`, result.shown === result.paid, result);
      return;
    }

    // The next spin once the round has closed and the reels are still.
    await waitFor(page, () => !window.__tc.bonusShown() && window.__tc.viewState().stopped, null, ROUND_MS);
    await sleep(2_000);
  }

  rec.step(`a round with a compass within ${ATTEMPTS} spins`, false);
}

async function main() {
  for (const name of ['BASE_URL', 'E2E_PG']) {
    if (!process.env[name]) {
      console.error(`${name} is not set`);
      process.exit(2);
    }
  }
  const stamp = new Date().toISOString().replace(/[:.]/g, '-');
  const dir = process.env.E2E_ARTIFACTS_DIR ? path.join(process.env.E2E_ARTIFACTS_DIR, 'flow') : path.join('e2e-artifacts', `thuycung-${stamp}`);
  await fs.mkdir(dir, { recursive: true });
  const rec = new Recorder(dir);
  const suffix = stamp.slice(11, 19).replace(/-/g, '');
  const player = { username: `tcpatch${suffix}`, password: 'secret123', displayName: `tcp${suffix}` };
  const browser = await chromium.launch({
    executablePath: process.env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    headless: true,
    args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist', '--window-size=1400,800'],
  });
  let failed = false;
  try {
    const context = await browser.newContext({ viewport: { width: 1400, height: 720 }, serviceWorkers: 'block', ignoreHTTPSErrors: true });
    await context.addInitScript(pageHelpers);
    const page = await context.newPage();
    attach(page, rec);
    await run(page, rec, player);
  } catch (error) {
    rec.step('the run ended by an error', false, String(error?.stack ?? error));
  } finally {
    failed = rec.steps.some((s) => !s.ok) || rec.steps.length === 0;
    if (failed) await browser.contexts()[0]?.pages()[0]?.screenshot({ path: path.join(dir, 'at-failure.png') }).catch(() => {});
    await rec.save().catch(() => {});
    await browser.close();
  }
  console.log(`${failed ? 'FAIL' : 'PASS'} ${rec.steps.filter((s) => s.ok).length}/${rec.steps.length} — ${dir}`);
  process.exit(failed ? 1 : 0);
}

await main();
