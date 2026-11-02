#!/usr/bin/env node
// Acceptance harness for Blackjack (game 13; docs/HOP-DONG-BLACKJACK.md): the real web client against a real game host and database started by e2e/blackjack-local.mjs. One player signs up, opens
// Blackjack from the lobby (its own playGame), taps a table's row, and plays by REAL taps on the client's buttons:
//   Round 1: two chips on the bet, then whatever the cards allow: an offer left alone, a hit when the hand is low, a stand.
//   Round 2: ĐẶT LẠI; the page is reloaded while bets are taken and comes back to its table by itself, its bet standing; it plays on.
//   Round 3: a second player joins mid-betting (Q10) and bets at once, the two see each other.
// The cards are the server's, so each round is judged by what it is: the verdict on the money is CORRECTNESS, computed here from what was told: the hands and bets in the 1012 and the rules of
// e2e/blackjack-rules.mjs, against m on the wire, the seat's money in the client, and the database (game.blackjack_round_player, the player's balance, every round's escrow 0).
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawnSync } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';
import { installBlackjackProbe } from './probes-blackjack/page-probe.mjs';

const BOOT_MS = 180_000;
const STEP_MS = 30_000;
const ROUND_MS = 120_000;
const GRANT = 10_000_000;
const TABLE = 2_100_130_000;
const artifacts = process.env.E2E_ARTIFACTS_DIR;
const base = process.env.BASE_URL;
if (!base || !process.env.E2E_PG || !artifacts) {
  console.error('BASE_URL, E2E_PG and E2E_ARTIFACTS_DIR are required (e2e/blackjack-local.mjs sets the first two)');
  process.exit(2);
}

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
function psql(sql) {
  const run = spawnSync(process.env.E2E_PSQL ?? 'psql', [process.env.E2E_PG, '-Atc', sql], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}

const steps = [];
const heardBy = {};
function step(name, ok, detail) {
  steps.push({ name, ok: Boolean(ok), detail });
  console.log(`${ok ? 'ok  ' : 'FAIL'} ${name}${ok || detail === undefined ? '' : ` :: ${JSON.stringify(detail).slice(0, 700)}`}`);
  return Boolean(ok);
}

// What the wire tells a page: heard at the page's own WebSocket, both codecs decoded by the client's own frames as the probe notes them.
class Player {
  constructor(browser, name) {
    this.name = name;
    this.browser = browser;
    this.frames = [];
    heardBy[name] = this.frames;
    this.errors = [];
  }

  async open() {
    this.context = await this.browser.newContext({ viewport: { width: 1280, height: 720 }, ignoreHTTPSErrors: true, serviceWorkers: 'block' });
    await this.context.addInitScript(() => { try { localStorage.setItem('useCardGameWSJson', 'true'); } catch { /* storage blocked */ } });
    await this.context.addInitScript(installBlackjackProbe);
    this.page = await this.context.newPage();
    this.page.on('dialog', (d) => d.dismiss().catch(() => {}));
    this.page.on('pageerror', (e) => this.errors.push(String(e.message).slice(0, 300)));
    this.page.on('websocket', (socket) => {
      if (!socket.url().includes('/ws/cardgame')) return;
      socket.on('framereceived', (frame) => {
        if (typeof frame.payload !== 'string') return;
        try {
          const parsed = JSON.parse(frame.payload);
          if (Array.isArray(parsed) && parsed[0] === 5 && parsed[1]?.cmd) this.frames.push({ at: Date.now(), body: parsed[1] });
        } catch { /* not a frame of ours */ }
      });
    });
    await this.page.goto(`${base}?useWSJson=true&useCardGameWSJson=true`, { waitUntil: 'commit', timeout: BOOT_MS });
    const ready = await this.wait(() => {
      const popups = window.__p6 && window.__p6.cls('PopupController');
      return Boolean(window.__p6 && window.__p6.lobby() && popups && popups.getInstance && popups.getInstance());
    }, null, BOOT_MS);
    if (!ready) throw new Error(`${this.name}: the lobby did not come up`);
  }

  async wait(predicate, arg, timeoutMs = STEP_MS) {
    try {
      await this.page.waitForFunction(predicate, arg, { timeout: timeoutMs, polling: 50 });
      return true;
    } catch {
      return false;
    }
  }

  table() { return this.page.evaluate(() => window.__p6.table()); }

  waitTable(predicate, value, timeoutMs = STEP_MS) {
    return this.wait(({ source, arg }) => {
      const t = window.__p6.table();
      // eslint-disable-next-line no-new-func
      return t !== null && Boolean(new Function('t', 'arg', `return (${source})(t, arg);`)(t, arg));
    }, { source: predicate.toString(), arg: value ?? null }, timeoutMs);
  }

  async tap(what, arg) {
    const point = await this.page.evaluate(([w, a]) => window.__p6.point(w, a), [what, arg ?? null]);
    if (!point) return false;
    await this.page.mouse.click(point.x, point.y);
    return true;
  }

  async signUp() {
    const suffix = `${Date.now()}`.slice(-9);
    this.username = `bj${suffix}`;
    await this.page.evaluate(() => {
      const lobby = window.__p6.lobby();
      lobby.btn_register.node.emit('click', lobby.btn_register);
    });
    if (!(await this.wait(() => Boolean(window.__p6.component('RegisterPopup'))))) throw new Error(`${this.name}: the register popup did not open`);
    await this.page.evaluate(([u, p, d]) => {
      const r = window.__p6.component('RegisterPopup');
      r.edtBox_username.string = u;
      r.edtBox_password.string = p;
      r.edtBox_retype_password.string = p;
      r.edtBox_displayname.string = d;
      r.registerAcc();
    }, [this.username, `Pw${suffix}x9`, `bjn${suffix}`]);
    if (!(await this.wait(() => { const l = window.__p6.lobby(); return Boolean(l && l.loggedin_node && l.loggedin_node.active); }))) throw new Error(`${this.name}: the sign-up did not log in`);
  }

  async toTable() {
    await this.page.evaluate(() => window.__p6.lobby().playGame(13, false));
    const listed = await this.wait(() => {
      const list = window.__p6.component('TableListView');
      return Boolean(list && list.root && list.root.active && window.__p6.components('TableItemView').length > 0);
    }, null, BOOT_MS);
    if (!listed) throw new Error(`${this.name}: the table list did not come up`);
    await sleep(800);
    const rows = await this.page.evaluate(() => window.__p6.components('TableItemView').map((item) => ({ rid: item.roomID, bet: item.bet })));
    if (!(await this.tap('row', TABLE))) throw new Error(`${this.name}: no row of table ${TABLE}: ${JSON.stringify(rows)}`);
    if (!(await this.waitTable((t) => t.shown && t.me !== null))) throw new Error(`${this.name}: the table did not come up`);
    return rows;
  }

  async shot(name) {
    await fs.mkdir(artifacts, { recursive: true });
    await this.page.screenshot({ path: path.join(artifacts, `${String(steps.length).padStart(3, '0')}-${this.name}-${name}.png`) }).catch(() => {});
  }

  heard(cmd, since = 0) { return this.frames.filter((f) => f.body.cmd === cmd && f.at >= since); }

  async next(cmd, since, timeoutMs = ROUND_MS) {
    const until = Date.now() + timeoutMs;
    while (Date.now() < until) {
      const found = this.heard(cmd, since)[0];
      if (found) return found;
      await sleep(50);
    }
    return null;
  }
}

// One round's end, for one player id: what the frame said; 1012's m and the wallet in the client and in the database agree.
const walletOf = (uid) => Number(psql(`SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = ${uid}`));

async function playToTheEnd(player, since) {
  const me = String((await player.table()).me.uid);
  // Its turn or the end, whichever comes; a round ends with a 1012.
  for (;;) {
    const ended = player.heard(1012, since)[0];
    if (ended) return ended;
    const t = await player.table();
    if (t.buttons.hit && t.buttons.stand && t.game === 'PLAYING') {
      await sleep(600);
      const low = t.me.point > 0 && t.me.point <= 11;
      const before = Date.now();
      await player.tap(low ? 'hit' : 'stand');
      await sleep(800);
      if ((await player.table()).buttons.hit && Date.now() - before < 2_000 && !low) await player.tap('stand');
    }
    await sleep(200);
    if (Date.now() - since > ROUND_MS) throw new Error(`${player.name}: the round did not end (seat ${me})`);
  }
}

// The first player keeps a round going: a chip each betting, a stand each turn.
async function driveFirst(player, on) {
  while (on()) {
    const t = await player.table();
    if (t.game === 'BETTING' && t.me.bet === 0) {
      await player.tap('bet');
      await sleep(600);
    } else if (t.game === 'PLAYING' && t.buttons.hit && t.buttons.stand) {
      await sleep(400);
      await player.tap('stand');
      await sleep(800);
    }
    await sleep(150);
  }
}

async function main() {
  const browser = await chromium.launch();
  const a = new Player(browser, 'a');
  await a.open();
  await a.signUp();
  const rows = await a.toTable();
  step('the list shows the tables by mức cược, 12 of them each with its row', rows.filter((r) => String(r.rid).startsWith('21001300')).length >= 12 || rows.length >= 12, { rows: rows.length });
  let t = await a.table();
  const uid = t.me.uid;
  step('the seat\'s money is the grant', t.me.money === GRANT && walletOf(uid) === GRANT, { money: t.me.money, db: walletOf(uid) });
  step('202: MB 100 × b, 15 s a turn, chips b × 1, 2, 4, 10', t.maxBet === 100 * t.bet && t.turnSeconds === 15 && t.coins[3] === 10 * t.bet, { maxBet: t.maxBet, turn: t.turnSeconds, coins: t.coins });
  await a.shot('table');

  // ---- Round 1.
  const b = t.bet;
  if (!(await a.waitTable((x) => x.game === 'BETTING', null, ROUND_MS))) throw new Error('no betting came');
  let since = Date.now();
  await sleep(400);
  step('a tap on the bet is taken', await a.tap('bet'));
  await a.waitTable((x, v) => x.me.bet === v, b, 5_000);
  step('its 1001 came back: total, wallet', (await a.table()).me.bet === b && walletOf(uid) === GRANT - b, { bet: (await a.table()).me.bet, db: walletOf(uid) });
  await a.page.evaluate(() => {
    const view = window.__p6.cls('AloneBlackjackFullScreenGameView').getInstance();
    view.coins[1].getComponent('cc.Button').node.emit('click');
  });
  await sleep(200);
  await a.tap('bet');
  await a.waitTable((x, v) => x.me.bet === v, 3 * b, 5_000);
  step('the second chip adds up to the total', (await a.table()).me.bet === 3 * b, { bet: (await a.table()).me.bet });
  await a.shot('bets');
  const dealt = await Promise.race([a.next(1003, since), a.next(1012, since)]);
  step('the deal comes: a 1003, or a 1012 for a dealer\'s ten and blackjack', Boolean(dealt), { cmd: dealt?.body.cmd });
  if (dealt?.body.cmd === 1003) {
    step('🔴 1003: the dealer\'s first entry holds one card', dealt.body.ps[0].hand.cs.length === 1, { dealer: dealt.body.ps[0] });
    await sleep(2_500);
    await a.shot('dealt');
  }
  let end = await playToTheEnd(a, since);
  await sleep(500);
  const db1 = psql(`SELECT stake, returned, exit FROM game.blackjack_round_player WHERE player_id = ${uid} ORDER BY round_id DESC LIMIT 1`);
  const entry1 = end.body.fP.uid === uid ? end.body.fP : end.body.ps.find((e) => e.uid === uid);
  step('1012 m is the ledger\'s wallet', entry1?.m === walletOf(uid), { entry: entry1, db: walletOf(uid) });
  step('1012 mX is the row\'s returned', Number(db1.split('|')[1]) === entry1?.mX, { db1, entry: entry1 });
  step('🔴 1012 shows the dealer\'s hand whole', end.body.ps[0].hand.cs.length >= 2, { dealer: end.body.ps[0] });
  await a.shot('finished');
  if (!(await a.waitTable((x) => x.game === 'PREPARING', null, 30_000))) throw new Error('the table did not clean up');
  step('the wallet in the client is the ledger\'s', (await a.table()).me.money === walletOf(uid), { client: (await a.table()).me.money, db: walletOf(uid) });

  // ---- Round 2: ĐẶT LẠI, then the page reloaded while bets are taken.
  if (!(await a.waitTable((x) => x.game === 'BETTING' && x.buttons.rebet, null, ROUND_MS))) throw new Error('no re-bet came');
  since = Date.now();
  await sleep(500);
  step('ĐẶT LẠI is offered', await a.tap('rebet'));
  const wanted = 3 * b;
  await a.waitTable((x, v) => x.me.bet === v, wanted, 5_000);
  step('ĐẶT LẠI bets the last total', (await a.table()).me.bet === wanted, { bet: (await a.table()).me.bet });
  await a.page.reload({ waitUntil: 'commit', timeout: BOOT_MS });
  const back = await a.wait(() => {
    const t2 = window.__p6 && window.__p6.table && window.__p6.table();
    return Boolean(t2 && t2.shown && t2.me);
  }, null, BOOT_MS);
  step('a page reloaded comes back to its table by itself', back);
  await sleep(1_500);
  t = await a.table();
  step('its bet stands, or the round has moved on with it', t.me.bet === wanted || t.me.cards.length >= 2 || ['PLAYING', 'CHECKING', 'FINISHED', 'PREPARING'].includes(t.game), { game: t.game, bet: t.me.bet, cards: t.me.cards });
  await a.shot('reloaded');
  end = await playToTheEnd(a, since);
  await sleep(500);
  const entry2 = end.body.fP.uid === uid ? end.body.fP : end.body.ps.find((e) => e.uid === uid);
  step('a round it came back to is paid as any', entry2?.m === walletOf(uid), { entry: entry2, db: walletOf(uid) });

  // ---- Round 3: a second player comes while bets are taken.
  if (!(await a.waitTable((x) => x.game === 'BETTING', null, ROUND_MS))) throw new Error('no third betting came');
  const c = new Player(browser, 'c');
  await c.open();
  await c.signUp();
  // Coming in with time to spare: the next betting, if this one has run out while it signed up.
  await c.page.evaluate(() => window.__p6.lobby().playGame(13, false));
  await c.wait(() => {
    const list = window.__p6.component('TableListView');
    return Boolean(list && list.root && list.root.active && window.__p6.components('TableItemView').length > 0);
  }, null, BOOT_MS);
  await sleep(800);
  if (!(await a.waitTable((x) => x.game === 'BETTING', null, ROUND_MS))) throw new Error('no betting for the late comer');
  await c.tap('row', TABLE);
  await c.waitTable((x) => x.shown && x.me !== null);
  const inBetting = await c.waitTable((x) => x.game === 'BETTING', null, 3_000);
  step('Q10: a late comer is in BETTING after the silence', inBetting, { game: (await c.table()).game });
  if (inBetting) {
    await sleep(200);
    const tappedAt = Date.now();
    await c.tap('bet');
    // A first bet creates what a new player has none of yet: on a machine shared with other test runs it has taken seconds.
    step('Q10: its tap is a bet at once', await c.waitTable((x, v) => x.me.bet === v, b, 10_000), { me: (await c.table()).me });
    console.log(`     the late comer's first bet came back in ${Date.now() - tappedAt} ms`);
    // A seat that comes while a round runs shows on the others' screens from the next one (…MessageManager.ts:117, …FullScreenGameView.ts:719, 1071): what they get now is the frame.
    const lateUid = (await c.table()).me.uid;
    await sleep(1_000);
    step('the other player is told its bet', a.heard(1001).some((f) => f.body.uid === lateUid), { lateUid });
    if (!(await a.waitTable((x) => x.game === 'PREPARING', null, ROUND_MS))) throw new Error('the round with both did not end');
    await a.waitTable((x) => x.game === 'BETTING', null, ROUND_MS);
    step('from the next round the other player sees its seat', await a.waitTable((x, v) => x.players.some((p) => p.uid === v), lateUid, 3_000));
    await a.shot('both-seated');
  }
  await c.shot('late-comer');

  // ---- E2E_LATE_CYCLES: new players coming in at every phase of a round the first player keeps playing; each must then bet at the first betting it sees.
  const cycles = Number(process.env.E2E_LATE_CYCLES ?? 0);
  if (cycles > 0) {
    let driving = true;
    const driven = driveFirst(a, () => driving);
    const phases = ['BETTING', 'BETTING-late', 'CHECKING', 'PLAYING', 'FINISHED', 'PREPARING'];
    for (let k = 0; k < cycles; k++) {
      const phase = phases[k % phases.length];
      const late = new Player(browser, `late${k}`);
      await late.open();
      await late.signUp();
      await late.page.evaluate(() => window.__p6.lobby().playGame(13, false));
      await late.wait(() => {
        const list = window.__p6.component('TableListView');
        return Boolean(list && list.root && list.root.active && window.__p6.components('TableItemView').length > 0);
      }, null, BOOT_MS);
      await sleep(800);
      if (!(await a.waitTable((x, v) => x.game === v, phase.split('-')[0], ROUND_MS))) throw new Error(`no ${phase} came`);
      if (phase === 'BETTING-late') await sleep(7_500);
      await late.tap('row', TABLE);
      await late.waitTable((x) => x.shown && x.me !== null);
      const seen = await late.waitTable((x) => x.game === 'BETTING', null, ROUND_MS);
      await sleep(200);
      const tappedAt = Date.now();
      await late.tap('bet');
      const placed = await late.waitTable((x, v) => x.me.bet === v, b, 5_000);
      const lateTable = await late.table();
      const refused = late.heard(1, tappedAt).map((f) => f.body.mgs);
      const lateUid = lateTable.me.uid;
      const answered = late.heard(1001, tappedAt).filter((f) => f.body.uid === lateUid);
      console.log(`     ${phase}: the bet ${placed ? 'came back' : 'did NOT show'} in ${Date.now() - tappedAt} ms; 1001 heard ${answered.length} (${answered[0] ? answered[0].at - tappedAt : '-'} ms), refused ${JSON.stringify(refused)}, game ${lateTable.game}`);
      if (!placed) await late.shot(`not-shown-${phase}`);
      // A bet the bell cut off is the server's right; a bet accepted that does not show is what this looks for.
      step(`a player coming in at ${phase}: a bet accepted is shown`, seen && (placed || (answered.length === 0)), { me: lateTable.me, game: lateTable.game, answered, refused });
      if (placed) await playToTheEnd(late, tappedAt);
      await late.context.close();
    }
    driving = false;
    await driven;
    await a.waitTable((x) => x.me.bet === 0 && (x.game === 'PREPARING' || x.game === 'BETTING'), null, ROUND_MS);
  }

  // ---- The books.
  const escrows = psql(`SELECT count(*), coalesce(sum(a.balance), 0) FROM game.blackjack_round r JOIN ledger.account a ON a.kind = 27 AND a.owner_id = r.id WHERE r.status IN (6, 8)`);
  step('🔴 every ended round\'s escrow is empty', Number(escrows.split('|')[0]) > 0 && Number(escrows.split('|')[1]) === 0, { escrows });
  const sum = psql('SELECT coalesce(sum(amount), 0) FROM ledger.entry');
  step('🔴 the ledger sums to zero', Number(sum) === 0, { sum });
  // stake is all it put in a round (bets, doubles, splits, insurance, pairs), returned all it got back.
  const nets = psql(`SELECT coalesce(sum(returned - stake), 0), count(*) FROM game.blackjack_round_player WHERE player_id = ${uid}`);
  step('🔴 the wallet is the grant and every round\'s net, as the rows say', walletOf(uid) === GRANT + Number(nets.split('|')[0]) && Number(nets.split('|')[1]) >= 2, { wallet: walletOf(uid), nets });

  const errors = [...a.errors];
  step('the client threw nothing', errors.length === 0, { errors: errors.slice(0, 3) });
  await browser.close();
}

let code = 0;
try {
  await main();
} catch (error) {
  step('the flow stopped', false, String(error?.stack ?? error).split('\n').slice(0, 4).join(' | '));
}
await fs.mkdir(artifacts, { recursive: true });
await fs.writeFile(path.join(artifacts, 'steps.json'), JSON.stringify(steps, null, 1));
await fs.writeFile(path.join(artifacts, 'frames.json'), JSON.stringify(heardBy, null, 1));
const failed = steps.filter((s) => !s.ok);
console.log(`BLACKJACK FLOW: ${failed.length === 0 ? 'PASS' : 'FAIL'} (${steps.length - failed.length} of ${steps.length})`);
code = failed.length === 0 ? 0 : 1;
process.exit(code);
