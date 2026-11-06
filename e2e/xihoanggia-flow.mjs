#!/usr/bin/env node
// Acceptance harness for Xì Hoàng Gia (game 422, bundle cc30-xi-hoang-gia-3966; docs/THIET-KE-XI-HOANG-GIA.md §11, step G): the real web client, on a machine of its own,
// against a real game host and database started here (e2e/xihoanggia-local.mjs): one player signs up, opens the game from the lobby (its own playGame) and plays through
// the client's own components, never by screen coordinates: a room of the game's lobby (RoomItem3966's click), a chip (ChipHolder3966.activeItemByValue), the main bet
// (BettingState3966._onBet), "Dằn" (ButtonHolder3966.onStandCardlick), "Bắt đầu" (onConfirmBet), the solo table (Lobby3966.onClickJoinPrivateTable).
//   Public table: a bet; its cards drawn with faces from the card atlas client patch (cards.png); stands; the round paid as the database says; then a bet, the socket
//                 closed under the client as a lost network closes it, the client back by itself (glt -> mst), that round paid too.
//   Solo table:   a bet on the middle hand, "Bắt đầu", stands; paid.
// The money is held against the database (game.xidach_round_player: what came back less what a double loss took) and the ledger's balance; the wire is heard where the page
// sends and receives it (sicbo-frames.mjs: the same cc30). Contract: docs/HOP-DONG-XI-HOANG-GIA.md.
//
// Environment:
//   BASE_URL            the site (e2e/xihoanggia-local.mjs sets it)
//   E2E_PG              the database's connection, for psql (a libpq URL): only the harness's own database
//   E2E_ARTIFACTS_DIR   where to write the artifacts (default ./e2e-artifacts/xihoanggia-<UTC stamp>)
//   E2E_CHROME          the browser (default the machine's Chrome)
//   E2E_SIGNUP_GRANT    what a new player is given (default 10,000,000, as e2e/xihoanggia-local.mjs's default)
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawnSync } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';
import { fileURLToPath } from 'node:url';
import { createCc30Decoder } from './sicbo-frames.mjs';

const XI = 422;
const SIGNUP_GRANT = Number(process.env.E2E_SIGNUP_GRANT ?? 10_000_000);
const BOOT_MS = 180_000;
const STEP_MS = 30_000;
const JOIN_MS = 180_000;
const ROUND_MS = 150_000;
const CHIP = 1_000;
const MAIN_BET = 1;

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
// A table's state carries its phase first in cs ("phase:start:end", GameWriterPublicTable3966 / GameWriterPrivateTable3966).
const phaseOf = (data) => Number(String(data?.cs ?? '').split(':')[0]);
const STATES = new Set(['state-updated', 'pbt', 'psb', 'cb', 'pdc', 'png', 'mst']);

export class Recorder {
  constructor(dir) {
    this.dir = dir;
    this.started = Date.now();
    this.steps = [];
    this.messages = [];
    this.pageErrors = [];
    this.httpErrors = [];
    this.calls = [];
    this.notFound = [];
    this.sockets = 0;
  }

  now() { return Date.now() - this.started; }

  step(name, ok, detail) {
    this.steps.push({ atMs: this.now(), name, ok: Boolean(ok), detail });
    console.log(`${ok ? 'ok  ' : 'FAIL'} ${name}${ok || detail === undefined ? '' : ` :: ${JSON.stringify(detail).slice(0, 600)}`}`);
    return Boolean(ok);
  }

  heard(direction, ev, since = 0) { return this.messages.filter((m) => m.direction === direction && m.ev === ev && m.atMs >= since); }

  async next(direction, ev, test, since, timeoutMs = STEP_MS) {
    const until = Date.now() + timeoutMs;
    while (Date.now() < until) {
      const found = this.heard(direction, ev, since).find((m) => !test || test(m.data));
      if (found) return found;
      await sleep(50);
    }
    return null;
  }

  /** The next table state (any of the frames that carry one, cs and gn at their top) that <test> takes. */
  async state(test, since, timeoutMs = ROUND_MS) {
    const until = Date.now() + timeoutMs;
    while (Date.now() < until) {
      const found = this.messages.find((m) => m.direction === 'in' && STATES.has(m.ev) && m.atMs >= since && m.data && typeof m.data === 'object' && m.data.cs !== undefined && test(m.data));
      if (found) return found;
      await sleep(50);
    }
    return null;
  }

  async save() {
    await fs.mkdir(this.dir, { recursive: true });
    await fs.writeFile(path.join(this.dir, 'steps.json'), JSON.stringify(this.steps, null, 1));
    await fs.writeFile(path.join(this.dir, 'messages.json'), JSON.stringify(this.messages, (key, value) => (key === 'token' ? '(token)' : value), 0));
    await fs.writeFile(path.join(this.dir, 'errors.json'), JSON.stringify({ page: this.pageErrors, http: this.httpErrors, notFound: this.notFound }, null, 1));
  }
}

export function psql(sql) {
  const pg = process.env.E2E_PSQL ?? 'psql';
  const run = spawnSync(pg, [process.env.E2E_PG, '-Atc', sql], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}

// The page's own helpers, on the client's components.
export function pageHelpers() {
  const RealWebSocket = window.WebSocket;
  const sockets = [];
  function Tracked(url, protocols) {
    const socket = protocols === undefined ? new RealWebSocket(url) : new RealWebSocket(url, protocols);
    sockets.push(socket);
    return socket;
  }
  Tracked.prototype = RealWebSocket.prototype;
  for (const name of ['CONNECTING', 'OPEN', 'CLOSING', 'CLOSED']) Tracked[name] = RealWebSocket[name];
  window.WebSocket = Tracked;
  window.__xd = {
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
    dropSocket() {
      const open = sockets.filter((s) => s.readyState === RealWebSocket.OPEN && new URL(s.url, location.href).pathname === '/socket.io/');
      open.forEach((s) => s.close());
      return open.length;
    },
    // The game's lobby: its rooms as RoomItem3966 holds them (setData: tableId), on screen.
    rooms() { return this.all('RoomItem3966').filter((r) => r.node && r.node.activeInHierarchy).map((r) => String(r.tableId)); },
    // A room's own click (RoomItem3966.setData: JOIN_TABLE_WITH_ID with its tableId).
    joinRoom(tableId) {
      const room = this.all('RoomItem3966').find((r) => String(r.tableId) === String(tableId) && r.node && r.node.activeInHierarchy);
      if (!room) return false;
      room.node.emit('click', room.node);
      return true;
    },
    joinSolo() {
      const lobby = this.all('Lobby3966')[0];
      if (!lobby) return false;
      lobby.onClickJoinPrivateTable();
      return true;
    },
    chooseChip(value) {
      const holder = this.component('ChipHolder3966');
      if (!holder) return false;
      holder.activeItemByValue(value);
      const info = holder.gameDataStore && holder.gameDataStore.getCurrentChipInfo();
      return Boolean(info) && Number(info.chipValue) === value;
    },
    // A tap on a betting region, as BetRegionGroups' callback makes it (BettingState3966.registerBetUIEvents -> _onBet), when the state lets one through.
    bet(betId) {
      const state = this.all('BettingState3966')[0];
      if (!state || !state._checkCanBet(betId, {})) return false;
      state._onBet(betId);
      return true;
    },
    buttons() { return this.all('ButtonHolder3966').find((b) => b.node && b.node.activeInHierarchy) || null; },
    stand() { const b = this.buttons(); if (!b) return false; b.onStandCardlick(); return true; },
    confirm() { const b = this.buttons(); if (!b) return false; b.onConfirmBet(); return true; },
    // The sprites the card atlas draws (cards.plist: the deck by the dealer in R3966L.scene, every card of the history popup — the table's own cards are the
    // squeeze's spine, CardItem3966.changeCard): the atlas's frames, and the names of the frames shown under <under> (a component's node, or the whole scene).
    atlasSprites(under) {
      const sprite = this.cls('cc.Sprite');
      const scene = window.cc && cc.director.getScene();
      const host = under ? this.component(under) : null;
      const root = under ? (host && host.node) : scene;
      if (!sprite || !root) return { frames: 0, sprites: 0, shown: [] };
      const all = root.getComponentsInChildren(sprite).filter((s) => s.spriteAtlas && s.spriteAtlas.name === 'cards');
      const atlas = all.map((s) => s.spriteAtlas).find(Boolean);
      return {
        frames: atlas ? atlas.getSpriteFrames().length : 0,
        sprites: all.length,
        shown: all.filter((s) => s.node.activeInHierarchy && s.spriteFrame).map((s) => s.spriteFrame.name),
      };
    },
    // The game menu's "Lịch sử": its button's own click. The scene's menu is SettingButton3966 (R3966L.scene, node SettingButton; its btnHistory
    // click bound by BTSettingButton.ts:226) — MenuOption3966 is in no prefab of the bundle.
    openHistory() {
      const menu = this.all('SettingButton3966')[0];
      if (!menu || !menu.btnHistory) return false;
      menu.btnHistory.emit('click', menu.btnHistory);
      return true;
    },
    closePopups() {
      for (const name of ['PopupHelp3966', 'PopupHistory3966', 'PopupTopWinner3966', 'PopupSetting3966']) {
        const popup = this.component(name);
        if (popup && popup.hide) popup.hide();
        else if (popup) popup.node.active = false;
      }
    },
    // What the scene holds of menus and histories, by class name: the trail when the menu is not where the harness looks.
    menus() {
      const scene = window.cc && cc.director.getScene();
      const base = window.cc && cc.Component;
      if (!scene || !base) return [];
      const names = new Set();
      for (const c of scene.getComponentsInChildren(base)) {
        const name = cc.js.getClassName(c);
        if (/Menu|History|Popup/.test(name)) names.add(`${name}${c.node && c.node.activeInHierarchy ? '' : ' (inactive)'}`);
      }
      return [...names];
    },
    toast() { const c = this.cls('NotiView'); const n = c && (c.instance || (c.getInstance && c.getInstance())); return n && n.message ? n.message.string : null; },
  };
}

export function attach(page, rec) {
  page.on('pageerror', (e) => rec.pageErrors.push({ atMs: rec.now(), text: `${e.name}: ${e.message}`.slice(0, 600) }));
  page.on('console', (m) => {
    const text = m.text();
    // The harness closes the client's socket itself (a lost network): sends in flight then meet a closed socket, and say so — in the seconds after a drop the harness made.
    const ofTheDrop = text.includes('WebSocket is already in CLOSING or CLOSED state') && rec.droppedAt !== undefined && rec.now() - rec.droppedAt < 5_000;
    if (m.type() === 'error' && !text.includes('Failed to load resource') && !ofTheDrop) rec.pageErrors.push({ atMs: rec.now(), text: `console: ${text}`.slice(0, 600) });
  });
  page.on('response', (response) => {
    const url = new URL(response.url());
    if (url.pathname.startsWith('/cc30/')) rec.calls.push({ atMs: rec.now(), path: url.pathname, status: response.status() });
    if (response.status() >= 500) rec.httpErrors.push({ atMs: rec.now(), url: url.pathname, status: response.status() });
    if (response.status() === 404) rec.notFound.push(url.pathname);
  });
  page.on('websocket', (ws) => {
    const url = new URL(ws.url());
    if (url.pathname !== '/socket.io/') return;
    rec.sockets++;
    const decoder = createCc30Decoder();
    const hear = (direction) => (frame) => {
      for (const decoded of decoder.push(direction, frame.payload)) {
        if (decoded.kind !== 'error') rec.messages.push({ atMs: rec.now(), ...decoded });
      }
    };
    ws.on('framesent', hear('out'));
    ws.on('framereceived', hear('in'));
  });
  page.on('dialog', (d) => d.dismiss().catch(() => {}));
}

export async function waitFor(page, predicate, arg, timeoutMs) {
  try {
    await page.waitForFunction(predicate, arg, { timeout: timeoutMs, polling: 100 });
    return true;
  } catch {
    return false;
  }
}

/** Taps the main bet until the client takes one (it drops a tap that comes before it is ready): once taken, never again. */
async function betOnce(page, rec, label) {
  const since = rec.now();
  let tapped = false;
  for (let i = 0; i < 40 && !tapped; i++) {
    tapped = await page.evaluate((id) => window.__xd.bet(id), MAIN_BET);
    if (!tapped) await sleep(250);
  }
  await sleep(500);
  const request = rec.messages.find((m) => m.direction === 'out' && m.atMs >= since && /betting/.test(m.ev ?? ''));
  return rec.step(`${label}: the main bet is sent (${request?.ev ?? 'nothing'})`, tapped && request, { tapped });
}

export function money(playerId) {
  return {
    balance: Number(psql(`SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = ${playerId}`)),
    rounds: psql(`SELECT string_agg(r.gn || ':' || r.status || ':' || p.stake || ':' || coalesce(p.returned - p.extra_paid, -1), ',' ORDER BY r.id)
                    FROM game.xidach_round_player AS p JOIN game.xidach_round AS r ON r.id = p.round_id WHERE p.player_id = ${playerId}`),
  };
}

export async function shot(page, rec, name) {
  await page.screenshot({ path: path.join(rec.dir, `${name}.png`) });
}

/**
 * One round from its betting phase to its end at the table the page is at: a chip, the main bet, a stand; checked against the database.
 * stand: false — a round whose hands have no turn (a natural at the deal) is only watched to its end. Its game number on success, else false.
 */
export async function playRound(page, rec, playerId, label, { solo = false, drop = false, stand = true } = {}) {
  const betting = await rec.state((d) => phaseOf(d) === 4, rec.now(), ROUND_MS);
  if (!rec.step(`${label}: bets open (phase 4)`, betting)) return false;
  const gn = String(betting.data.gn ?? '').replace('#', '');
  const ofThisRound = (d) => String(d.gn ?? '').replace('#', '') === gn;
  const since = rec.now();
  rec.step(`${label}: a chip of 1K chosen`, await page.evaluate((c) => window.__xd.chooseChip(c), CHIP));
  if (!await betOnce(page, rec, label)) return false;
  if (!rec.step(`${label}: the database took the bet`, await (async () => {
    for (let i = 0; i < 60; i++) {
      if (psql(`SELECT coalesce(sum(p.stake), 0) FROM game.xidach_round_player AS p JOIN game.xidach_round AS r ON r.id = p.round_id WHERE p.player_id = ${playerId} AND r.gn = ${gn}`) === String(CHIP)) return true;
      await sleep(250);
    }
    return false;
  })())) return false;
  rec.step(`${label}: no bet refused (ep)`, rec.heard('in', 'ep', since).length === 0, rec.heard('in', 'ep', since).map((m) => m.data));
  if (solo) {
    const confirmSince = rec.now();
    rec.step(`${label}: "Bắt đầu" pressed`, await page.evaluate(() => window.__xd.confirm()));
    rec.step(`${label}: cb answers it`, await rec.next('in', 'cb', null, confirmSince, STEP_MS));
  }

  if (drop) {
    const dropped = rec.now();
    rec.droppedAt = dropped;
    rec.step(`${label}: the socket closed under the client`, (await page.evaluate(() => window.__xd.dropSocket())) > 0);
    rec.step(`${label}: the client back by itself asks the table (glt)`, await rec.next('out', 'glt', null, dropped, 60_000));
    rec.step(`${label}: and is told it (mst)`, await rec.next('in', 'mst', null, dropped, 60_000));
  }

  const drawing = await rec.state((d) => ofThisRound(d) && phaseOf(d) >= 7, since, ROUND_MS);
  if (!rec.step(`${label}: the draw phase (7)`, drawing)) return false;
  await sleep(2_500);
  await shot(page, rec, `${label}-drawing`);
  const atlas = await page.evaluate(() => window.__xd.atlasSprites());
  rec.step(`${label}: the card atlas is there, its 53 frames (client patch: cards.png)`, atlas.frames === 53 && atlas.sprites > 0, atlas);
  if (stand) {
    const standSince = rec.now();
    for (let i = 0; i < 20 && !(await page.evaluate(() => window.__xd.stand())); i++) await sleep(250);
    rec.step(`${label}: "Dằn" sent`, await rec.next('out', 'client-stop-draw-card-request', null, standSince, STEP_MS),
      rec.messages.filter((m) => m.direction === 'out' && m.atMs >= standSince).map((m) => m.ev));
  }

  const finished = await rec.state((d) => ofThisRound(d) && phaseOf(d) >= 10, since, ROUND_MS);
  if (!rec.step(`${label}: the round ends (phase 10)`, finished)) return false;
  await sleep(1_500);
  await shot(page, rec, `${label}-finished`);
  const after = money(playerId);
  const row = after.rounds.split(',').find((r) => r.startsWith(`${gn}:`));
  const [, status, stake, back] = (row ?? '').split(':').map(Number);
  // What came back less what a double loss took: never below minus the stake — the extra a double loss asks is the stake once more (Q10).
  rec.step(`${label}: settled in the database, the stake and what came back`, status === 4 && stake === CHIP && back >= -stake, { row });
  return Number(gn);
}

/** Signs up from the lobby and opens Xì Hoàng Gia: the player's id and the public tables the game listed (tl), or null. */
export async function enterGame(page, rec, player) {
  await page.goto(process.env.BASE_URL, { waitUntil: 'commit', timeout: BOOT_MS });
  if (!rec.step('the lobby is ready, logged out', await waitFor(page, () => {
    const s = window.__xd && window.__xd.lobbyState();
    const popups = window.__xd && window.__xd.cls('PopupController');
    return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
  }, null, BOOT_MS))) return;

  await page.evaluate(() => {
    const lobby = window.__xd.lobby();
    lobby.btn_register.node.emit('click', lobby.btn_register);
  });
  if (!rec.step('the register popup opens', await waitFor(page, () => Boolean(window.__xd.component('RegisterPopup')), null, STEP_MS))) return;
  await page.evaluate((p) => {
    const r = window.__xd.component('RegisterPopup');
    r.edtBox_username.string = p.username;
    r.edtBox_password.string = p.password;
    r.edtBox_retype_password.string = p.password;
    r.edtBox_displayname.string = p.displayName;
    r.registerAcc();
  }, player);
  if (!rec.step('signed up, logged in', await waitFor(page, (name) => {
    const s = window.__xd.lobbyState();
    return s.loggedIn && s.name === name;
  }, player.displayName, STEP_MS), await page.evaluate(() => [window.__xd.lobbyState(), window.__xd.toast()]))) return;
  const playerId = psql(`SELECT id FROM identity.player WHERE username = '${player.username}'`);

  // ---- The game's lobby.
  await page.evaluate((gid) => window.__xd.lobby().playGame(gid), XI);
  const joined = await rec.next('in', 'client-join-game-result', null, 0, JOIN_MS);
  if (!rec.step('Xì Hoàng Gia opens from the lobby (client-join-game-result)', joined, { sockets: rec.sockets, errors: rec.pageErrors.slice(-5) })) return;
  const tables = String(joined.data?.['3966']?.tl ?? '').split(',').filter(Boolean).map((t) => t.split(':')[0]);
  rec.step('six public tables listed (tl)', tables.length === 6, joined.data?.['3966']);
  if (!rec.step('the rooms are on screen (RoomItem3966)', await waitFor(page, (n) => window.__xd.rooms().length >= n, 6, JOIN_MS), await page.evaluate(() => window.__xd.rooms()))) return;
  await page.evaluate(() => window.__xd.closePopups());
  await shot(page, rec, 'lobby');
  return { playerId, tables };
}

async function run(page, rec, player) {
  const entered = await enterGame(page, rec, player);
  if (!entered) return;
  const { playerId, tables } = entered;

  // ---- A public table: the second room (the first plays with nobody).
  const tableId = tables[1];
  const joinSince = rec.now();
  rec.step(`the room ${tableId} clicked`, await page.evaluate((t) => window.__xd.joinRoom(t), tableId));
  const jtr = await rec.next('in', 'jtr', null, joinSince, JOIN_MS);
  if (!rec.step('jtr: at the public table', jtr && jtr.data?.[tableId]?.pt === 0, jtr?.data)) return;
  await sleep(2_000);
  await page.evaluate(() => window.__xd.closePopups());
  const before = money(playerId).balance;
  if (!await playRound(page, rec, playerId, 'public 1')) return;

  // ---- The history popup: the round just settled, its cards drawn from the card atlas — the frames shown are the round's own cards (CARDS_CODE index).
  const historySince = rec.now();
  rec.step('the menu opens the history', await page.evaluate(() => window.__xd.openHistory()), await page.evaluate(() => window.__xd.menus()));
  const historyCall = await (async () => {
    for (let i = 0; i < 120; i++) {
      const call = rec.calls.find((c) => c.atMs >= historySince && c.path === '/cc30/history/getUserHistory');
      if (call) return call;
      await sleep(250);
    }
    return null;
  })();
  rec.step('history/getUserHistory answered 200', historyCall && historyCall.status === 200, historyCall);
  const expected = psql(`SELECT array_to_string(r.dealer_cards || h.cards, ',')
                           FROM game.xidach_round AS r JOIN game.xidach_hand AS h ON h.round_id = r.id AND h.player_id = ${playerId}
                          WHERE r.status = 4 ORDER BY r.id DESC LIMIT 1`).split(',').filter(Boolean);
  const drawn = await waitFor(page, (cards) => {
    const shown = window.__xd.atlasSprites('PopupHistory3966').shown;
    return cards.every((card) => shown.includes(card));
  }, expected, STEP_MS);
  await sleep(1_000);
  await shot(page, rec, 'history');
  rec.step("the history popup shows the round's cards, each from the atlas", drawn, { expected, shown: await page.evaluate(() => window.__xd.atlasSprites('PopupHistory3966').shown) });
  await page.evaluate(() => window.__xd.closePopups());
  if (!await playRound(page, rec, playerId, 'public 2', { drop: true })) return;
  const afterPublic = money(playerId);
  const backs = afterPublic.rounds.split(',').filter(Boolean).map((r) => r.split(':').map(Number)).filter(([, status]) => status === 4);
  rec.step('the wallet moved by exactly the rounds\' money', afterPublic.balance === before - backs.reduce((s, [, , stake, back]) => s + stake - back, 0),
    { before, after: afterPublic.balance, rounds: afterPublic.rounds });

  // ---- The solo table.
  const soloSince = rec.now();
  rec.step('"Bàn riêng" pressed', await page.evaluate(() => window.__xd.joinSolo()));
  const soloJtr = await rec.next('in', 'jtr', (d) => d && Object.values(d).some((v) => v && typeof v === 'object' && v.pt === 1), soloSince, JOIN_MS);
  if (!rec.step('jtr: at the solo table', soloJtr, rec.heard('in', 'jtr', soloSince).map((m) => m.data))) return;
  await sleep(2_000);
  await page.evaluate(() => window.__xd.closePopups());
  const soloBefore = money(playerId).balance;
  if (!await playRound(page, rec, playerId, 'solo', { solo: true })) return;
  const afterSolo = money(playerId);
  const soloRow = afterSolo.rounds.split(',').filter(Boolean).at(-1).split(':').map(Number);
  rec.step('the solo round moved the wallet by its money', afterSolo.balance === soloBefore - soloRow[2] + soloRow[3], { soloBefore, after: afterSolo.balance, row: soloRow });

  rec.step('no 5xx', rec.httpErrors.length === 0, rec.httpErrors);
  rec.step('no card image missing (404)', !rec.notFound.some((p) => /cards/.test(p)), rec.notFound);
  rec.step('no page error', rec.pageErrors.length === 0, rec.pageErrors.slice(0, 8));
  rec.step('the books: no ended round\'s escrow holds money', psql('SELECT count(*) FROM game.xidach_round AS r JOIN ledger.account AS a ON a.kind = 66 AND a.owner_id = r.id WHERE r.status IN (4, 5, 6) AND a.balance <> 0') === '0');
}

async function main() {
  for (const name of ['BASE_URL', 'E2E_PG']) {
    if (!process.env[name]) {
      console.error(`${name} is not set`);
      process.exit(2);
    }
  }
  const stamp = new Date().toISOString().replace(/[:.]/g, '-');
  const dir = process.env.E2E_ARTIFACTS_DIR ? path.join(process.env.E2E_ARTIFACTS_DIR, 'flow') : path.join('e2e-artifacts', `xihoanggia-${stamp}`);
  await fs.mkdir(dir, { recursive: true });
  const rec = new Recorder(dir);
  const suffix = stamp.slice(11, 19).replace(/-/g, '');
  const player = { username: `xihg${suffix}`, password: 'secret123', displayName: `xhg${suffix}` };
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

// Run as a script; imported (e2e/xihoanggia-steer.mjs), it only lends its pieces.
if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) await main();

export { CHIP, XI, phaseOf, sleep, STEP_MS, ROUND_MS, JOIN_MS, BOOT_MS };
