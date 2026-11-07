#!/usr/bin/env node
// Acceptance check of the big slots' second batch on the real web client (docs/THIET-KE-SLOT-LON.md §19; client patch #34), against a real game host and
// database started by e2e/bigslot-local.mjs. One game a run (GAME = 204, 205, 218 or 217): a player signs up, opens the game from the lobby and
//   * plays the trial until every kind has come (CT1): each 1307 pays, its free spins count down (CT1b);
//   * wins free spins with an operator's order (P2: the spin shows its own pay before FREE — Thủy Cung, Avenger, Hải Tặc), reloads the page and finds them
//     waiting at the stake as soon as it sits (P1; Hải Tặc on its free spins' set, P7);
//   * Thủy Cung: wins one more free spin in its free spins and keeps the server's count (P5);
//   * Thủy Cung, Avenger, Hải Tặc: a pop beside a bonus round shows once the round is over (P3); a stop with nothing after it plays no round again (P4);
//   * Thần Tài, Hải Tặc: an X2 refusal shows its words (P6); Thần Tài's X pays the money held out at once (P6);
//   * Hải Tặc: a bonus cell clicked twice opens once (P7);
//   * opens its history popup: the virtual board among the real (VH1, VT1).
// What the client shows is read where it writes it (its own components), the money where it is (the database).
//
// Environment: BASE_URL, E2E_PG (libpq URL of the harness's database), E2E_PSQL, GAME, E2E_ARTIFACTS_DIR, E2E_CHROME. Exit: 0 PASS · 1 FAIL · 2 misconfiguration.
import { spawnSync } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const GAMES = {
  204: {
    name: 'Thần Tài', view: 'ASFullScreenGameView', slot: 'as_SlotMachineCmp', bonus: 'ASBonusView', history: 'ASJackpotHistoryView', historyIsTop: false, lines: 25,
    x2: 'asX2View', freeWon: [8, 7, 7, 1, 6, 1, 8, 8, 9, 0, 8, 8, 9, 9, 0], plain: [4, 8, 0, 8, 8, 7, 1, 0, 8, 10, 0, 1, 2, 1, 8],
  },
  205: {
    name: 'Thủy Cung', view: 'MIBFullScreenGameView', slot: 'mib_SlotMachineCmp', bonus: 'MIBBonusView', history: 'MIBJackpotHistoryView', historyIsTop: true, lines: 20,
    freeWon: [4, 5, 3, 0, 6, 5, 6, 6, 4, 1, 6, 5, 5, 5, 5], popBonus: [1, 6, 0, 6, 1, 0, 1, 4, 1, 1, 5, 0, 1, 6, 4], oneFree: [6, 5, 2, 0, 5, 4, 6, 6, 5, 4, 5, 5, 3, 4, 5],
  },
  218: {
    name: 'Avenger', view: 'DiabloFullScreenGameView', slot: 'diablo_SlotMachineCmp', bonus: 'DiabloBonusView', history: 'DiabloJackpotHistoryView', historyIsTop: false, lines: 20,
    freeWon: [12, 5, 14, 1, 11, 11, 11, 11, 1, 13, 14, 12, 14, 1, 14], popBonus: [13, 0, 13, 1, 13, 2, 0, 2, 1, 2, 12, 0, 2, 1, 13],
  },
  217: {
    name: 'Hải Tặc', view: 'BigCityFullScreenGameView', slot: 'diablo_SlotMachineCmp', bonus: 'BigCityBonusView', history: 'BigCityJackpotHistoryView', historyIsTop: false, lines: 25,
    x2: 'bigCityX2View', freeSet: true, freeWon: [2, 7, 7, 6, 7, 9, 1, 9, 3, 8, 10, 2, 9, 5, 9], popBonus: [1, 5, 10, 3, 1, 7, 1, 1, 1, 3, 2, 10, 1, 4, 10],
    bonusOnly: [8, 5, 8, 7, 6, 8, 8, 7, 5, 9, 7, 10, 9, 10, 10], plain: [8, 8, 6, 3, 2, 8, 8, 7, 2, 6, 6, 8, 8, 7, 6],
  },
};

const BOOT_MS = 180_000;
const STEP_MS = 30_000;
const JOIN_MS = 180_000;
const SPIN_MS = 90_000;
// A spin shown to its end: the view called nothing more for this long, still and with its button up.
const QUIET_MS = 2_500;
const TRIAL_MOST = 40;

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
    console.log(`${ok ? 'ok  ' : 'FAIL'} ${name}${detail === undefined ? '' : ` :: ${JSON.stringify(detail).slice(0, 600)}`}`);
    return Boolean(ok);
  }

  async save() {
    await fs.mkdir(this.dir, { recursive: true });
    await fs.writeFile(path.join(this.dir, 'steps.json'), JSON.stringify(this.steps, null, 1));
    await fs.writeFile(path.join(this.dir, 'errors.json'), JSON.stringify({ page: this.pageErrors, http: this.httpErrors }, null, 1));
  }
}

function psql(sql) {
  const run = spawnSync(process.env.E2E_PSQL ?? 'psql', [process.env.E2E_PG, '-Atc', sql], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}

const order = (game, playerId, symbols) =>
  psql(`INSERT INTO game.slot_force (game_id, player_id, symbols, created_by) VALUES (${game}, ${playerId}, '{${symbols.join(',')}}', 'e2e') RETURNING id`);

// The page's own helpers, on the client's components (window.__bs). The game's names come in with the script.
function pageHelpers(cfg) {
  window.__bs = {
    cfg,
    events: [],
    messages: [],
    x2: [],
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
    view() { return this.anyComponent(cfg.view); },
    slot() { const v = this.view(); return v ? v[cfg.slot] : null; },
    // The pop's screen waits for a tap once it offers one (…NoHuView.activeClick, 7 s in): tapped as a player taps it. Whether it did.
    closePop() {
      for (const name of ['ASNoHuView', 'MIBNoHuView', 'DiabloNoHuView', 'BigCityNoHuView']) {
        const p = this.anyComponent(name);
        if (p && p.activated_click && p.root && p.root.active) {
          p.black_screen.emit('click');
          this.events.push({ at: Date.now(), kind: 'popClosed' });
          return true;
        }
      }
      return false;
    },
    bonusOpen() {
      const b = this.anyComponent(cfg.bonus);
      return Boolean(b && b.node && b.node.activeInHierarchy && (!b.root || b.root.active));
    },
    viewState() {
      const v = this.view();
      if (!v) return null;
      const slot = this.slot();
      return {
        main: Boolean(v.main_node && v.main_node.active),
        bet: v.bet,
        lines: Array.isArray(v.lineArr) ? v.lineArr.length : -1,
        stopped: Boolean(slot && slot.isStopped()),
        ready: Boolean(slot && slot.isStopped() && v.btn_spin && v.btn_spin.interactable) && !this.bonusOpen(),
        trial: v.isTrial,
        free: v.currentFreeSpin,
        freeLabel: v.lbl_freespinCount ? v.lbl_freespinCount.string : null,
        freeSet: typeof v.IsFreeSpin === 'function' ? v.IsFreeSpin() : null,
        wonJackpot: v.wonJackpot,
        bonus: this.bonusOpen(),
      };
    },
    sit(index) { const v = this.view(); if (!v) return false; v.showMain(index); return true; },
    trialIndex() { const v = this.view(); return v ? v.bet_array.length - 1 : -1; },
    spin() {
      const v = this.view();
      const slot = this.slot();
      if (!v || !slot || !slot.isStopped() || !v.btn_spin.interactable) return false;
      v.spin();
      return true;
    },
    // Every reply the view reads, the results it shows, the rounds it ends, the free spins it opens: as the client calls them.
    hook() {
      const v = this.view();
      if (!v) return false;
      const proto = Object.getPrototypeOf(v);
      if (proto.__bsHooked) return true;
      const events = this.events;
      const wrap = (name, record) => {
        const original = proto[name];
        if (typeof original !== 'function') return;
        proto[name] = function () {
          events.push({ at: Date.now(), kind: name, ...record(arguments) });
          return original.apply(this, arguments);
        };
      };
      wrap('receiveData', (a) => ({ mX: Number(a[1]), lines: (a[2] || []).map((line) => ({ lid: line.lid, iJ: line.iJ })), sbs: Array.from(a[3] || []), fss: Number(a[5]), hMG: Boolean(a[6]) }));
      wrap('showResult', () => ({}));
      wrap('showFreeSpinsWon', () => ({}));
      wrap('finishedBonus', () => ({}));
      proto.__bsHooked = true;
      const noti = this.cls('NotiView');
      if (noti && !noti.prototype.__bsHooked) {
        const messages = this.messages;
        const original = noti.prototype.showMessage;
        noti.prototype.showMessage = function (text) {
          // Shown, not only asked for: the toast's own label and backdrop as the call leaves them (a call that throws shows nothing,
          // and stays shown: false — NotiView.ts:53 reads the given node's UIOpacity).
          const entry = { at: Date.now(), text: String(text), shown: false };
          messages.push(entry);
          const result = original.apply(this, arguments);
          entry.shown = Boolean(this.message && this.message.string === String(text) && this.bg_transform && this.bg_transform.node.active);
          return result;
        };
        noti.prototype.__bsHooked = true;
      }
      if (cfg.x2 && v[cfg.x2]) {
        const x2 = v[cfg.x2];
        const answers = this.x2;
        const original = x2.x2GameResponse.bind(x2);
        x2.x2GameResponse = function (t) {
          answers.push({ at: Date.now(), iid: t.iid, crd: t.crd, mgs: t.mgs });
          return original(t);
        };
      }
      return true;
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
    await page.waitForFunction(predicate, arg, { timeout: timeoutMs, polling: 150 });
    return true;
  } catch {
    return false;
  }
}

async function shot(page, rec, name) {
  await page.screenshot({ path: path.join(rec.dir, `${name}.png`) }).catch(() => {});
}

const state = (page) => page.evaluate(() => window.__bs.viewState());

async function sit(page, index, trial) {
  // showMain is refused while the top bar still slides in (Thủy Cung's _topTweening): asked again until the table is up.
  for (let tries = 0; tries < 15; tries++) {
    await page.evaluate((i) => window.__bs.sit(i), index);
    if (await waitFor(page, (t) => { const s = window.__bs.viewState(); return s && s.main && s.trial === t; }, trial, 2_000)) return true;
    await sleep(1_500);
  }
  return false;
}

// One spin: pressed when the reels are still and the button is up; done when they are again and no round is open. The view's records of it come back.
async function spinOnce(page) {
  let since = -1;
  // A spin the server refuses (its board not read in time on a busy machine: "Busy", rule 16) is answered with words and no reels:
  // pressed again, three times at the most.
  for (let attempt = 0; attempt < 3 && since < 0; attempt++) {
    if (!await waitFor(page, () => window.__bs.viewState().ready, null, SPIN_MS)) return null;
    const at = await page.evaluate(() => ({ events: window.__bs.events.length, messages: window.__bs.messages.length }));
    if (!await page.evaluate(() => window.__bs.spin())) return null;
    if (!await waitFor(page, (n) => window.__bs.events.slice(n.events).some((e) => e.kind === 'receiveData') || window.__bs.messages.length > n.messages, at, SPIN_MS)) return null;
    if (await page.evaluate((n) => window.__bs.events.slice(n).some((e) => e.kind === 'receiveData'), at.events)) since = at.events;
    else await sleep(3_000);
  }
  if (since < 0) return null;
  // Done when the view has shown all of it. The last column reports still 0.2 s before it calls the machine's onMachineStopped
  // (Thủy Cung: MIB_SlotMachineColumn.ts:182-197), and a result is shown in parts one after another (MIBFullScreenGameView.ts:600:
  // showResult resets the button, its callback opens the free spins' entrance a second later): "still, button up" alone is too early.
  const settled = await quiet(page, SPIN_MS);
  return { since, events: await page.evaluate((n) => window.__bs.events.slice(n), since), settled };
}

// Still, the button up, and no new call for QUIET_MS. (No 0 for waitFor: Playwright's timeout 0 waits for ever.)
async function quiet(page, timeoutMs) {
  const until = Date.now() + timeoutMs;
  while (Date.now() < until) {
    // Waited a little at a time, the pop's screen tapped when it asks for it (the button stays down behind it).
    if (!await waitFor(page, () => { window.__bs.closePop(); return window.__bs.viewState().ready; }, null, Math.max(1, Math.min(5_000, until - Date.now())))) continue;
    const count = await page.evaluate(() => window.__bs.events.length);
    await sleep(QUIET_MS);
    if (await page.evaluate((c) => window.__bs.events.length === c && window.__bs.viewState().ready, count)) return true;
  }
  return false;
}

async function signIn(page, rec, player, fresh) {
  await page.goto(process.env.BASE_URL, { waitUntil: 'commit', timeout: BOOT_MS });
  if (!rec.step(`${fresh ? '' : 'again: '}the lobby is ready`, await waitFor(page, () => {
    const s = window.__bs && window.__bs.lobbyState();
    return s && s.ready && Boolean(window.__bs.cls('PopupController'));
  }, null, BOOT_MS))) return false;
  if (await page.evaluate(() => window.__bs.lobbyState().loggedIn)) return true;
  if (fresh) {
    await page.evaluate(() => { const lobby = window.__bs.lobby(); lobby.btn_register.node.emit('click', lobby.btn_register); });
    if (!rec.step('the register popup opens', await waitFor(page, () => Boolean(window.__bs.component('RegisterPopup')), null, STEP_MS))) return false;
    await page.evaluate((p) => {
      const r = window.__bs.component('RegisterPopup');
      r.edtBox_username.string = p.username;
      r.edtBox_password.string = p.password;
      r.edtBox_retype_password.string = p.password;
      r.edtBox_displayname.string = p.displayName;
      r.registerAcc();
    }, player);
  } else {
    await page.evaluate(() => { const lobby = window.__bs.lobby(); lobby.btn_login.node.emit('click', lobby.btn_login); });
    if (!rec.step('the login popup opens', await waitFor(page, () => Boolean(window.__bs.component('LoginPopup')), null, STEP_MS))) return false;
    await page.evaluate((p) => {
      const l = window.__bs.component('LoginPopup');
      l.edtBox_username.string = p.username;
      l.edtBox_password.string = p.password;
      l.loginAcc();
    }, player);
  }
  return rec.step(`${fresh ? 'signed up' : 'logged in again'}, in the lobby`, await waitFor(page, (name) => {
    const s = window.__bs.lobbyState();
    return s.loggedIn && s.name === name;
  }, player.displayName, STEP_MS), await page.evaluate(() => window.__bs.lobbyState()));
}

async function openGame(page, rec, game) {
  await page.evaluate((gid) => window.__bs.lobby().playGame(gid), game);
  if (!rec.step(`${GAMES[game].name} opens from the lobby`, await waitFor(page, () => window.__bs.viewState() !== null, null, JOIN_MS))) return false;
  if (!rec.step('the harness hears the view', await page.evaluate(() => window.__bs.hook()))) return false;
  // 1300 read before any stake is chosen, as a player meets it (initUI subscribes, then sits a second later): what P1 is about.
  if (!rec.step('1300 has come (isSubcribed)', await waitFor(page, () => window.__bs.view().isSubcribed === true, null, STEP_MS))) return false;
  // And the client's own first screen a second after initUI — Thủy Cung, Avenger, Hải Tặc show their stakes (showLobby), Thần Tài sits at
  // the cheapest — before a stake is chosen, as a player chooses it: a seat taken sooner is undone by that showLobby.
  return rec.step('the game\'s first screen is up', await waitFor(page, () => {
    const v = window.__bs.view();
    return Boolean((v.lobby_node && v.lobby_node.active) || (v.main_node && v.main_node.active));
  }, null, STEP_MS));
}

const classify = (record, stake) => record.lines.some((line) => line.iJ === 1) ? 'jackpot' : record.hMG ? 'bonus' : record.mX >= 100 * stake ? 'big win' : 'win';

async function trial(page, rec, cfg) {
  const index = await page.evaluate(() => window.__bs.trialIndex());
  if (!rec.step('seated at the trial', await sit(page, index, true), await state(page))) return;
  const stake = (await state(page)).bet;
  const kinds = [];
  let held = 0;
  for (let n = 0; n < TRIAL_MOST && (held > 0 || new Set(kinds.filter((k) => k !== 'free spin')).size < 5); n++) {
    const spun = await spinOnce(page);
    const record = spun && spun.events.find((e) => e.kind === 'receiveData');
    if (!rec.step(`trial ${n + 1}: answered`, record, spun && spun.settled === false ? 'the reels did not settle' : undefined)) return;
    let kind;
    if (held > 0) {
      if (!rec.step(`trial ${n + 1}: a free spin of the trial, ${held} → ${record.fss}, and it pays`, record.fss === held - 1 && record.mX > 0, record)) return;
      kind = 'free spin';
    } else {
      kind = record.fss > 0 ? 'free spins' : classify(record, stake);
      if (!rec.step(`trial ${n + 1}: ${kind}, it pays ${record.mX}`, record.mX > 0 || kind === 'jackpot', { mX: record.mX, fss: record.fss, hMG: record.hMG })) return;
    }
    kinds.push(kind);
    held = record.fss;
    if (n === 0) await shot(page, rec, 'trial-first');
  }
  const dealt = kinds.filter((k) => k !== 'free spin');
  rec.step('the trial showed every kind, none twice in a row, its free spins spun', new Set(dealt).size === 5 && dealt.every((k, i) => i === 0 || k !== dealt[i - 1]) && held === 0, kinds);
  rec.step('the trial moved no money and wrote no spin', psql(`SELECT count(*) FROM game.slot_spin WHERE player_id = ${cfg.playerId}`) === '0');
}

async function run(page, rec, game, player) {
  const cfg = GAMES[game];
  if (!await signIn(page, rec, player, true)) return;
  cfg.playerId = psql(`SELECT id FROM identity.player WHERE username = '${player.username}'`);
  if (!await openGame(page, rec, game)) return;

  // ---- The trial (CT1, CT1b).
  await trial(page, rec, cfg);

  // ---- Free spins won at the cheapest stake (P2), then waiting there after a reload (P1, P7).
  if (!rec.step('seated at the cheapest stake', await sit(page, 0, false), await state(page))) return;
  const stake = (await state(page)).bet;
  order(game, cfg.playerId, cfg.freeWon);
  const won = await spinOnce(page);
  const award = won && won.events.find((e) => e.kind === 'receiveData');
  if (!rec.step('the spin of the order wins free spins and pays its lines', award && award.fss > 0 && award.mX > 0, award)) return;
  await shot(page, rec, 'free-spins-won');
  if (game !== 204) {
    // The free spins' entrance comes in the result's callback, after the lines and any big win: waited for, on a busy machine too.
    await waitFor(page, (n) => window.__bs.events.slice(n).some((e) => e.kind === 'showFreeSpinsWon'), won.since, 20_000);
    const kinds = (await page.evaluate((n) => window.__bs.events.slice(n), won.since)).map((e) => e.kind);
    rec.step('P2: the spin that won free spins showed its pay first (showResult, then the free spins\' entrance)',
      kinds.indexOf('showResult') >= 0 && kinds.indexOf('showFreeSpinsWon') > kinds.indexOf('showResult'), kinds);
  }
  const waiting = Number(psql(`SELECT remaining FROM game.slot_free_spin WHERE player_id = ${cfg.playerId} AND game_id = ${game} AND stake = ${stake}`));
  rec.step(`the database keeps ${waiting} free spins at ${stake}`, waiting === award.fss, { waiting, fss: award.fss });

  if (!await signIn(page, rec, player, false)) return;
  if (!await openGame(page, rec, game)) return;
  if (!rec.step('seated at the cheapest stake again', await sit(page, 0, false), await state(page))) return;
  await sleep(1_500);
  const entered = await state(page);
  rec.step(`P1: the ${waiting} free spins waiting show as soon as the stake is chosen`, entered.main && entered.free === waiting && String(entered.freeLabel) === String(waiting), entered);
  if (cfg.freeSet) rec.step('P7: on the free spins\' own set', entered.freeSet === true, entered);
  await shot(page, rec, 'free-spins-waiting');

  // ---- Thủy Cung: one more free spin won in its free spins keeps the server's count (P5).
  if (cfg.oneFree) {
    order(game, cfg.playerId, cfg.oneFree);
    const one = await spinOnce(page);
    const answer = one && one.events.find((e) => e.kind === 'receiveData');
    const left = Number(psql(`SELECT remaining FROM game.slot_free_spin WHERE player_id = ${cfg.playerId} AND game_id = ${game} AND stake = ${stake}`));
    const after = await state(page);
    rec.step('P5: a free spin that wins exactly one more keeps the count the server keeps', answer && answer.fss === left && after.free === left && left === waiting, { left, answer, after });
  }

  // ---- A pop beside a bonus round (P3), then a stop with nothing (P4): at the middle stake, where no free spin waits.
  if (cfg.popBonus) {
    if (!rec.step('seated at the middle stake', await sit(page, 1, false), await state(page))) return;
    order(game, cfg.playerId, cfg.popBonus);
    const since = await page.evaluate(() => window.__bs.events.length);
    await waitFor(page, () => window.__bs.viewState().ready, null, SPIN_MS);
    await page.evaluate(() => window.__bs.spin());
    rec.step('the pop with a bonus round: the round opens', await waitFor(page, () => window.__bs.viewState().bonus, null, SPIN_MS), await state(page));
    await shot(page, rec, 'pop-bonus-round');
    const ended = await waitFor(page, (n) => {
      const kinds = window.__bs.events.slice(n).map((e) => e.kind);
      return kinds.includes('finishedBonus') && kinds.lastIndexOf('showResult') > kinds.indexOf('finishedBonus');
    }, since, 120_000);
    rec.step('P3: once the round is over the spin\'s pop shows (showResult after finishedBonus)', ended && (await state(page)).wonJackpot === true,
      await page.evaluate((n) => window.__bs.events.slice(n).map((e) => e.kind), since));
    await shot(page, rec, 'pop-after-round');
    await waitFor(page, () => window.__bs.viewState().ready, null, SPIN_MS);

    psql(`UPDATE game.game_switch SET open = false, changed_by = 'e2e', changed_at = now() WHERE game_id = ${game}`);
    await sleep(5_000);
    const refused = await page.evaluate(() => window.__bs.spin());
    await sleep(6_000);
    rec.step('P4: a refused spin after the round plays no round again', refused && !(await state(page)).bonus, await state(page));
    psql(`UPDATE game.game_switch SET open = true, changed_by = 'e2e', changed_at = now() WHERE game_id = ${game}`);
    await sleep(5_000);
    await waitFor(page, () => window.__bs.viewState().ready, null, SPIN_MS);
  }

  // ---- Hải Tặc: a bonus cell opens once (P7).
  if (cfg.bonusOnly) {
    order(game, cfg.playerId, cfg.bonusOnly);
    await page.evaluate(() => window.__bs.spin());
    if (rec.step('the bonus round opens', await waitFor(page, () => window.__bs.viewState().bonus, null, SPIN_MS))) {
      await sleep(4_000);
      const counts = await page.evaluate((name) => {
        const b = window.__bs.anyComponent(name);
        const before = b.openedCount;
        b.items[0].emit('click');
        const once = b.openedCount;
        b.items[0].emit('click');
        return { before, once, twice: b.openedCount };
      }, cfg.bonus);
      rec.step('P7: a cell clicked twice opens once', counts.once === counts.before + 1 && counts.twice === counts.once, counts);
      await waitFor(page, () => window.__bs.viewState().ready, null, 120_000);
    }
  }

  // ---- X2 (P6).
  if (cfg.x2) {
    // A pick refused for sure, as a player meets it: a spin that wins, X2 opened from its button, the game closed by its switch (the
    // server says why in mgs), a card picked. The words must SHOW — the toast's label and backdrop — the popup close, and nothing throw.
    order(game, cfg.playerId, cfg.plain);
    const spun = await spinOnce(page);
    const win = spun && spun.events.find((e) => e.kind === 'receiveData');
    if (rec.step('a spin that wins, for X2', win && win.mX > 0, win)) {
      await page.evaluate(() => { const v = window.__bs.view(); v.btn_x2.node.emit('click', v.btn_x2); });
      rec.step('X2 opens from its button', await waitFor(page, (x2) => window.__bs.view()[x2].IsShowing(), cfg.x2, STEP_MS));
      psql(`UPDATE game.game_switch SET open = false, changed_by = 'e2e', changed_at = now() WHERE game_id = ${game}`);
      await sleep(5_000);
      const before = await page.evaluate(() => ({ x2: window.__bs.x2.length, messages: window.__bs.messages.length }));
      const errorsBefore = rec.pageErrors.length;
      await page.evaluate((x2) => { const view = window.__bs.view()[x2]; view.items[0].node.emit('click', view.items[0]); }, cfg.x2);
      await waitFor(page, (n) => window.__bs.x2.length > n.x2 && window.__bs.messages.length > n.messages, before, STEP_MS);
      await sleep(1_500);
      const said = await page.evaluate((n) => ({ x2: window.__bs.x2.slice(n.x2), messages: window.__bs.messages.slice(n.messages) }), before);
      const closed = await page.evaluate((x2) => !window.__bs.view()[x2].IsShowing(), cfg.x2);
      const errors = rec.pageErrors.slice(errorsBefore);
      rec.step('P6: an X2 refused shows the server\'s words, and the popup closes',
        said.x2.length > 0 && Boolean(said.x2[0].mgs) && said.messages.some((m) => m.text === said.x2[0].mgs && m.shown) && closed && errors.length === 0,
        { said, closed, errors });
    }
    psql(`UPDATE game.game_switch SET open = true, changed_by = 'e2e', changed_at = now() WHERE game_id = ${game}`);
    await sleep(5_000);
    if (game === 204) {
      let paid = false;
      for (let attempt = 1; attempt <= 6 && !paid; attempt++) {
        order(game, cfg.playerId, cfg.plain);
        const spun = await spinOnce(page);
        if (!spun) break;
        await sleep(1_500);
        await page.evaluate((x2) => { const v = window.__bs.view(); v.btn_x2.node.emit('click', v.btn_x2); }, cfg.x2);
        await sleep(1_500);
        const n = await page.evaluate(() => window.__bs.x2.length);
        await page.evaluate((x2) => { const view = window.__bs.view()[x2]; view.items[0].node.emit('click', view.items[0]); }, cfg.x2);
        if (!await waitFor(page, (k) => window.__bs.x2.length > k, n, STEP_MS)) break;
        const pick = await page.evaluate(() => window.__bs.x2.slice(-1)[0]);
        if (pick.iid !== 0) {
          await sleep(3_500);
          continue;
        }
        await page.evaluate((x2) => window.__bs.view()[x2].onCancel(), cfg.x2);
        await sleep(2_000);
        const row = psql(`SELECT status || ' ' || coalesce(collected_by::text, '') FROM game.slot_gamble WHERE player_id = ${cfg.playerId} ORDER BY id DESC LIMIT 1`);
        paid = rec.step(`P6: X2's X after a win pays the money held out at once (attempt ${attempt})`, row === '3 1', { row, pick });
        if (paid) {
          // As "Dừng" does (ASX2View.stop): the summary of what X2 paid, then closed as a player closes it.
          const summary = await page.evaluate((x2) => {
            const s = window.__bs.view()[x2].bigCitySummaryView;
            return { showing: Boolean(s && s.IsShowing()), paid: s && s.lbl_3 ? s.lbl_3.string : null };
          }, cfg.x2);
          rec.step('P6: the X shows the summary of what X2 paid, as "Dừng" does', summary.showing, summary);
          await shot(page, rec, 'x2-closed-by-x');
          await page.evaluate((x2) => { const s = window.__bs.view()[x2].bigCitySummaryView; if (s && s.IsShowing()) s.hide(); }, cfg.x2);
          await sleep(1_500);
        }
      }
      if (!paid) rec.step('P6: no winning X2 pick within six spins to close with the X', false);
    }
  }

  // ---- The history popup: the virtual board among the real (VH1, VT1).
  const crowd = psql('SELECT string_agg(display_name, \'|\') FROM identity.player WHERE kind = 3').split('|');
  await page.evaluate((name) => window.__bs.anyComponent(name).fetchHistory(), cfg.history);
  if (rec.step('the history popup reads its page', await waitFor(page, (name) => { const h = window.__bs.anyComponent(name); return h && Array.isArray(h._bets) && h._bets.length > 0; }, cfg.history, STEP_MS))) {
    const bets = await page.evaluate((name) => window.__bs.anyComponent(name)._bets.map((b) => ({ name: b.displayName, money: b.money, type: String(b.type), bet: b.bet })), cfg.history);
    const invented = bets.filter((b) => crowd.includes(b.name));
    rec.step(`the ${cfg.historyIsTop ? 'top' : 'jackpot history'} shows the virtual board among the real (${invented.length} of ${bets.length} lines the crowd's)`,
      invented.length > 0 && (cfg.historyIsTop ? bets.every((b, i) => i === 0 || Number(bets[i - 1].money) >= Number(b.money)) : bets.every((b) => b.type === 'Nổ Hũ')), bets);
  }
  await shot(page, rec, 'history');
}

async function main() {
  const game = Number(process.env.GAME);
  if (!process.env.BASE_URL || !process.env.E2E_PG || !GAMES[game]) {
    console.error('BASE_URL, E2E_PG and GAME (204, 205, 218 or 217) are required');
    process.exit(2);
  }
  const stamp = new Date().toISOString().replace(/[:.]/g, '-');
  const dir = process.env.E2E_ARTIFACTS_DIR ? path.join(process.env.E2E_ARTIFACTS_DIR, 'flow') : path.join('e2e-artifacts', `bigslot-${game}-${stamp}`);
  await fs.mkdir(dir, { recursive: true });
  const rec = new Recorder(dir);
  const suffix = stamp.slice(11, 19).replace(/-/g, '');
  // The display name must not be the username (RegisterPopup.ts:459, "Tên hiển thị không trùng tên đăng nhập!").
  const player = { username: `bs${game}${suffix}`, password: 'secret123', displayName: `p${game}x${suffix}` };
  const browser = await chromium.launch({
    executablePath: process.env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
    headless: true,
    args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist', '--window-size=1400,800'],
  });
  let failed = false;
  try {
    const context = await browser.newContext({ viewport: { width: 1400, height: 720 }, serviceWorkers: 'block', ignoreHTTPSErrors: true });
    const { name, view, slot, bonus, history, x2 } = GAMES[game];
    await context.addInitScript(pageHelpers, { name, view, slot, bonus, history, x2 });
    const page = await context.newPage();
    attach(page, rec);
    await run(page, rec, game, player);
  } catch (error) {
    rec.step('the run ended by an error', false, String(error?.stack ?? error));
  } finally {
    failed = rec.steps.some((s) => !s.ok) || rec.steps.length === 0;
    if (failed) await browser.contexts()[0]?.pages()[0]?.screenshot({ path: path.join(dir, 'at-failure.png') }).catch(() => {});
    await rec.save().catch(() => {});
    await browser.close();
  }
  console.log(`${failed ? 'FAIL' : 'PASS'} ${GAMES[game].name}: ${rec.steps.filter((s) => s.ok).length}/${rec.steps.length} — ${dir}`);
  process.exit(failed ? 1 : 0);
}

await main();
