#!/usr/bin/env node
// Acceptance harness for Keno (game 415, bundle cc30-keno-3995; docs/THIET-KE-KENO.md §7, step F): the real web client, on a machine of its own, against a real game host and
// database started by e2e/keno-local.mjs: one player signs up, opens Keno from the lobby (its own playGame) and plays the money path through the client's own components,
// never by screen coordinates: a chip on the table's holder, a gate through BettingState3995.onBettingBox, a ticket through the ticket panel (BallSelectedPanel3995: its balls,
// its "lưu bộ số" toggle, its bet selector's buttons, its BUY button), a rebuy through the rebuy popup's ×2 and BUY, a saved set through the saved-sets popup.
//   Round 1: a gate of each group of the board, four tickets (2, 5, 6 and 8 numbers, two of them saved), the balls in the order they fall, the money.
//   Round 2: the four tickets bought again ×2 (the rebuy button), three more (3, 4 and 7 numbers), a side bet, the socket closed under the client as a lost network closes
//            it (glt -> mst with its stakes and its tickets), the six popups.
//   Round 3: a ticket from a saved set, the money, then the catch-up in phase 4.
// The verdict on the money is CORRECTNESS: what a round must give back is computed here from the stakes, the tickets, the balls told and the two tables the client was told
// at the join (gr, er) alone — the winning gates too, from the balls by the rules image's words — then held against what the client was told (pse gwr, bnw; pfe wam, nrs),
// the database (game.keno_round_player) and the balance after. The wire is heard where the page sends and receives it (sicbo-frames.mjs: the same cc30). Contract:
// docs/HOP-DONG-KENO.md.
//
// Environment:
//   BASE_URL            the site e2e/keno-local.mjs serves
//   E2E_PG              the database's connection, for psql (a libpq URL): only the harness's own database
//   E2E_PSQL            psql (default on the PATH)
//   E2E_ARTIFACTS_DIR   where to write the artifacts (default ./e2e-artifacts/keno-<UTC stamp>)
//   E2E_CHROME          the browser (default the machine's Chrome)
//   E2E_VIRTUAL         1: the game host runs the virtual table (e2e/keno-local.mjs sets it): its guests in the seats, its crowd's chips and tickets are checked too
//   E2E_JACKPOT         1: the game host runs the jackpots (e2e/keno-local.mjs sets it): round 4 pops JP6 on the player's ticket of six; with E2E_VIRTUAL,
//                       round 5 pops JP8 on a ticket of the virtual table's; the meters, the jackpot's screen, its notice, the money and the history popup
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawnSync } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';
import { createCc30Decoder } from './sicbo-frames.mjs';

const KENO = 415;
const TABLE_ID = '3995000001';
const SIGNUP_GRANT = 10_000_000;
const BOOT_MS = 180_000;
const STEP_MS = 30_000;
const JOIN_MS = 180_000;
// A round is 5 + 35 + 3 + 22 + 8 s.
const ROUND_MS = 150_000;
const CHIP = 1_000;
// The smallest of the ticket panel's buttons (ron "10" thousand).
const TICKET_STEP = 10_000;

// A gate of each group of the board (Config3995.ts MAP_BET_BOX; Games.Keno GateKind): Tài/Xỉu/205, Rồng/Hổ/Hòa, Trên/Dưới/Giữa, Chẵn/Lẻ, the five elements, the
// pairs — Xỉu twice.
const SIDE_BETS = [{ gate: 1, taps: 1 }, { gate: 2, taps: 2 }, { gate: 5, taps: 1 }, { gate: 9, taps: 1 }, { gate: 10, taps: 1 }, { gate: 14, taps: 1 }, { gate: 19, taps: 1 }];
const FIRST_TICKETS = [
  { numbers: [3, 17], steps: 1, save: false },
  { numbers: [5, 12, 23, 31, 40], steps: 2, save: true },
  { numbers: [1, 8, 15, 22, 29, 36], steps: 1, save: true },
  { numbers: [2, 9, 14, 20, 26, 33, 38, 39], steps: 1, save: false },
];
const MORE_TICKETS = [
  { numbers: [4, 11, 27], steps: 1, save: false },
  { numbers: [6, 13, 24, 35], steps: 1, save: false },
  { numbers: [7, 10, 16, 19, 25, 30, 34], steps: 1, save: false },
];
const SECOND_SIDE = { gate: 11, taps: 2 };
// The fewest hits that pay a ticket of n numbers (the third field of bnw; Games.Keno TicketPaytable.Threshold).
const THRESHOLD = { 2: 2, 3: 2, 4: 2, 5: 3, 6: 4, 7: 4, 8: 5 };
const VIRTUAL = process.env.E2E_VIRTUAL === '1';
const JACKPOT = process.env.E2E_JACKPOT === '1';
// Round 4's ticket of six: none of its numbers on another ticket the player holds then.
const JACKPOT_SIX = [4, 11, 18, 25, 32, 39];

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));
const phaseOf = (data) => Number(String(data?.cs ?? '').split(':')[0]);
const sorted = (numbers) => [...numbers].map(Number).sort((a, b) => a - b);
const same = (a, b) => JSON.stringify(a) === JSON.stringify(b);
// "gate:hundredths,…" in coins.
const hundredths = (text) => Object.fromEntries(String(text ?? '').split(',').filter(Boolean).map((pair) => {
  const [key, value] = pair.split(':');
  return [key, Math.round(Number(value) * 100)];
}));
// bn: "index|n1,n2,…|hundredths;…".
const ticketsOf = (bn) => Object.fromEntries(String(bn ?? '').split(';').filter(Boolean).map((entry) => {
  const [index, numbers, amount] = entry.split('|');
  return [index, { numbers: numbers.split(',').map(Number), amount: Math.round(Number(amount) * 100) }];
}));
// gr: "gate|1:N,…" — N the stake included — in hundredths of the stake.
const gateRates = (gr) => Object.fromEntries(String(gr).split(',').map((entry) => {
  const [gate, rate] = entry.split('|');
  return [gate, Math.round(Number(rate.split(':')[1]) * 100)];
}));
// er: "numbers|hits:multiple;…,…" in hundredths of the stake.
const ticketTable = (er) => Object.fromEntries(String(er).split(',').map((entry) => {
  const [numbers, lines] = entry.split('|');
  return [numbers, Object.fromEntries(lines.split(';').map((line) => {
    const [hits, multiple] = line.split(':');
    return [hits, Math.round(Number(multiple) * 100)];
  }))];
}));

// The gates the ten balls make win, by the rules image's words (resources/popups/Help_Info/content_huongdan.jpg; docs/HOP-DONG-KENO.md §8.2) — not by the server's.
function winningGates(balls) {
  const total = balls.reduce((sum, ball) => sum + ball, 0);
  const low = balls.filter((ball) => ball <= 20).length;
  const tens = Math.floor(total / 10) % 10;
  const units = total % 10;
  const wins = [];
  if (total > 205) wins.push(1);
  if (total < 205) wins.push(2);
  if (total === 205) wins.push(3);
  if (tens > units) wins.push(4);
  if (tens < units) wins.push(5);
  if (tens === units) wins.push(6);
  if (low < 5) wins.push(7);
  if (low > 5) wins.push(8);
  if (low === 5) wins.push(9);
  wins.push(total % 2 === 0 ? 10 : 11);
  wins.push(total <= 163 ? 12 : total <= 187 ? 13 : total <= 222 ? 14 : total <= 246 ? 15 : 16);
  if (total > 205) wins.push(total % 2 === 1 ? 17 : 18);
  if (total < 205) wins.push(total % 2 === 1 ? 19 : 20);
  return wins.sort((a, b) => a - b);
}

// What a round gives back to the player: each winning gate its stake × its rate, each ticket its stake × the line of its hits (none: nothing).
function returnsOf({ rates, table, stakes, tickets, balls }) {
  const wins = winningGates(balls);
  const gates = {};
  let total = 0;
  for (const [gate, stake] of Object.entries(stakes)) {
    if (stake > 0 && wins.includes(Number(gate))) {
      gates[gate] = (stake * rates[gate]) / 100;
      total += gates[gate];
    }
  }
  const perTicket = {};
  for (const [index, { numbers, amount }] of Object.entries(tickets)) {
    const matched = numbers.filter((number) => balls.includes(number));
    const back = (amount * (table[numbers.length]?.[matched.length] ?? 0)) / 100;
    perTicket[index] = { matched: sorted(matched), back };
    total += back;
  }
  return { wins, gates, perTicket, total };
}

class Recorder {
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
    console.log(`${ok ? 'ok  ' : 'FAIL'} ${name}${ok || detail === undefined ? '' : ` :: ${JSON.stringify(detail).slice(0, 700)}`}`);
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

  async save() {
    await fs.mkdir(this.dir, { recursive: true });
    await fs.writeFile(path.join(this.dir, 'steps.json'), JSON.stringify(this.steps, null, 1));
    await fs.writeFile(path.join(this.dir, 'messages.json'), JSON.stringify(this.messages.map((m) => ({ ...m, data: m.ev === 'update-token' ? '(token)' : m.data })), (key, value) => (key === 'token' ? '(token)' : value), 0));
    await fs.writeFile(path.join(this.dir, 'errors.json'), JSON.stringify({ page: this.pageErrors, http: this.httpErrors, notFound: this.notFound }, null, 1));
  }
}

function psql(sql) {
  const pg = process.env.E2E_PSQL ?? 'psql';
  const run = spawnSync(pg, [process.env.E2E_PG, '-Atc', sql], { encoding: 'utf8' });
  if (run.status !== 0) throw new Error(`psql: ${run.stderr}`);
  return run.stdout.trim();
}

// The page's own helpers, on the client's components.
function pageHelpers() {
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
  const clicked = (node) => {
    node.emit('click', node);
    return true;
  };
  const usable = (node) => Boolean(node && node.active && node.activeInHierarchy !== false && (!node.getComponent('cc.Button') || node.getComponent('cc.Button').interactable));
  window.__kn = {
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
    dropSocket() {
      const open = sockets.filter((s) => s.readyState === RealWebSocket.OPEN && new URL(s.url, location.href).pathname === '/socket.io/');
      open.forEach((s) => s.close());
      return open.length;
    },
    director() { return this.anyComponent('GameDirector3995'); },
    data() { const d = this.director(); return d ? d.getTableData() : null; },
    state() { return this.anyComponent('BettingState3995'); },
    table() {
      const holder = this.component('ChipHolder3995');
      const state = this.state();
      return {
        scene: window.cc && cc.director.getScene() ? cc.director.getScene().name : null,
        director: Boolean(this.director()),
        chips: holder && Array.isArray(holder.chipsArr) ? holder.chipsArr.map((node) => Number(node.chipValue)) : [],
        running: Boolean(state && state.isRunning && state.isRunning()),
      };
    },
    chooseChip(value) {
      const holder = this.component('ChipHolder3995');
      const node = holder && Array.isArray(holder.chipsArr) ? holder.chipsArr.find((n) => Number(n.chipValue) === value) : null;
      if (!node) return false;
      holder.activeItem(node.id);
      return Number(holder.getDataStore().getCurrentChipInfo().chipValue) === value;
    },
    // A tap on a box, as CompoBet3995._touchEnd hands it on: only while the boxes take taps.
    tap(gate) {
      const state = this.state();
      const boxes = this.anyComponent('CompoBet3995');
      if (!state || !state.isRunning() || state._enableBettingBox !== true || (boxes && boxes.isDisableAllBets)) return false;
      state.onBettingBox(gate);
      return true;
    },
    // What the client means to hold on a gate: confirmed and on its way (BTBetWriter: Keno keeps no map of its own for it, as Roulette's BetWriter3959 does).
    meant(gate) {
      const writer = this.data() && this.data().betWriter;
      return writer ? (writer.mapTotalAmountByGateOfCtxPlayer[gate] ?? 0) + (writer.processingAmountByGateOfCtxPlayer[gate] ?? 0) : 0;
    },
    myStakes() { const d = this.data(); return d && d.betWriter ? { ...d.betWriter.mapTotalAmountByGateOfCtxPlayer } : null; },
    // The tickets the client holds as bought (GameWriter3995 mapGateTicketInfo, from bn).
    tickets() {
      const d = this.data();
      if (!d) return null;
      const out = {};
      for (const [index, ticket] of Object.entries(d.mapGateTicketInfo ?? {})) out[index] = { numbers: (ticket.numbers ?? []).map(Number).sort((a, b) => a - b), amount: ticket.betAmount };
      return out;
    },
    panel() { const d = this.director(); return d && d.ballSelectedPanel ? d.ballSelectedPanel.getComponent('BallSelectedPanel3995') : null; },
    panelState() {
      const p = this.panel();
      if (!p) return null;
      return {
        shown: Boolean(p._isShow),
        index: p._curGateIndex,
        numbers: p._isShow ? p.getListBallSelected().map(Number).sort((a, b) => a - b) : [],
        buy: p.btnConfirmBallNumbers ? p.btnConfirmBallNumbers.getComponent('cc.Button').interactable : null,
        amount: p.betAmount ? p.betAmount.getComponent('cc.Label').string : null,
      };
    },
    ticketBox() { const d = this.director(); return d && d.gateTicketBox ? d.gateTicketBox.getComponent('GateTicketBox3995') : null; },
    // "MUA VÉ +": an empty slot of the ticket strip (GateTicketItem3995, three of them: its click opens the panel for the next ticket, GateTicketBox3995._setupMapNumberBox),
    // or once they are all bought the strip's own button (btnBuyMoreTicket, hidden until then).
    openTicketPanel() {
      const box = this.ticketBox();
      if (!box) return false;
      const slot = (box.content ? box.content.children : []).find((node) => {
        const item = node.getComponent('GateTicketItem3995');
        return item && item._enableBet && !node.isConfirm && node.activeInHierarchy;
      });
      if (slot) return clicked(slot);
      return usable(box.btnBuyMoreTicket) ? clicked(box.btnBuyMoreTicket) : false;
    },
    // The balls touched on the panel, and its "Lưu bộ số khi mua" toggle as the player leaves it.
    pickBalls(numbers, save) {
      const p = this.panel();
      if (!p || !p._isShow) return null;
      p.saveNumber.getComponent('cc.Toggle').isChecked = save;
      for (const number of numbers) p.onBallTouched(number, false);
      return p.getListBallSelected().map(Number).sort((a, b) => a - b);
    },
    // A button of the panel's bet selector (BetSelector3995: one per ron step), clicked.
    addStep(value) {
      const p = this.panel();
      const selector = p && p.betSelector ? p.betSelector.getComponent('BetSelector3995') : null;
      const item = selector ? selector.MAP_BET[value] : null;
      return item ? clicked(item) : false;
    },
    stepValues() {
      const p = this.panel();
      const selector = p && p.betSelector ? p.betSelector.getComponent('BetSelector3995') : null;
      return selector ? Object.keys(selector.MAP_BET).map(Number) : [];
    },
    processing(index) {
      const d = this.data();
      const map = d && d.getProcessingMapGateTicketInfo ? d.getProcessingMapGateTicketInfo() : null;
      return map && map[index] ? map[index].betAmount ?? 0 : 0;
    },
    // BUY (btnConfirmBallNumbers), only when the panel lets it be pressed.
    buy() {
      const p = this.panel();
      return p && usable(p.btnConfirmBallNumbers) ? clicked(p.btnConfirmBallNumbers) : false;
    },
    hidePanel() { const p = this.panel(); if (p && p._isShow) p.hide(); return true; },
    rebuyPopup() { const d = this.director(); return d && d.popupReBuyTicket ? d.popupReBuyTicket.getComponent('PopupReBuyTicket3995') : null; },
    rebuyOffered() { const box = this.ticketBox(); return Boolean(box && usable(box.btnRebuyTicket)); },
    openRebuy() { const box = this.ticketBox(); return box && usable(box.btnRebuyTicket) ? clicked(box.btnRebuyTicket) : false; },
    rebuyState() {
      const p = this.rebuyPopup();
      if (!p) return null;
      return { shown: Boolean(p.isShow), x2: Boolean(p.isCheckX2), selected: p._getSelectedTickets().map(Number), total: p.lblTotalAmount ? p.lblTotalAmount.string : null, buy: p.buttonBuy.getComponent('cc.Button').interactable };
    },
    rebuyX2() { const p = this.rebuyPopup(); return p && p.checkBoxX2 ? clicked(p.checkBoxX2) : false; },
    rebuyBuy() { const p = this.rebuyPopup(); return p && usable(p.buttonBuy) ? clicked(p.buttonBuy) : false; },
    savedPopup() { const d = this.director(); return d && d.popupSaveTicket ? d.popupSaveTicket.getComponent('PopupSaveTicket3995') : null; },
    // The panel's own button to the saved sets (btnShowPopupSaveTicket), or the director's popup when the panel is closed.
    openSaved() {
      const p = this.panel();
      if (p && p._isShow && usable(p.btnShowPopupSaveTicket)) return clicked(p.btnShowPopupSaveTicket);
      this.director().popupSaveTicket.show();
      return true;
    },
    savedSets() {
      const p = this.savedPopup();
      if (!p || !p.isShow) return null;
      return p.arrTicket.filter((node) => node.active).map((node) => (node.getComponent('SaveTicket3995').data ?? []).map(Number).sort((a, b) => a - b));
    },
    // A saved set chosen, as SaveTicket3995's click calls it.
    pickSaved(position) {
      const p = this.savedPopup();
      const node = p && p.arrTicket[position];
      if (!node || !node.active) return null;
      const set = node.getComponent('SaveTicket3995');
      const numbers = (set.data ?? []).map(Number).sort((a, b) => a - b);
      set.selectTicket();
      return numbers;
    },
    // The result as the client's result layer is handed it (ResultLayer3995.showResult: its machine drops ballResult.balls one by one, in that order, adding each to
    // its board's total) — recorded, since after the round the layer is filled again with the last result in rising order (initData).
    shows: [],
    // The director calls the layer through its NODE, on which ResultLayer3995._bindProps bound the component's methods: the node's function is the one to wrap.
    hookBalls() {
      const d = this.director();
      const node = d && d.resultLayer;
      const layer = node ? node.getComponent('ResultLayer3995') : null;
      if (!node || !layer || typeof node.showResult !== 'function') return false;
      const self = this;
      const show = node.showResult;
      node.showResult = function (t, e) {
        const balls = (t && t.ballResult && t.ballResult.ballResult ? t.ballResult.ballResult.balls : []).map(Number);
        const entry = { balls, animated: e !== false, dropped: [], total: null };
        self.shows.push(entry);
        // Each ball as the machine lets it fall (the animation's per-ball callback): the layer's ball and its board's total right after.
        const animation = layer.resultAnimNode;
        if (animation && typeof animation.setData === 'function') {
          const setData = animation.__knSetData ?? animation.setData;
          animation.__knSetData = setData;
          animation.setData = function (order, onBall, onEffect) {
            return setData.call(this, order, function (i) {
              const result = onBall(i);
              entry.dropped.push(Number(layer.arrBallsResult[i].score));
              entry.total = Number(layer.totalScore);
              return result;
            }, onEffect);
          };
        }
        return show.call(this, t, e);
      };
      return true;
    },
    // What the layer shows now: its balls in its order and the total on its board.
    shownBalls() {
      const d = this.director();
      const layer = d && d.resultLayer ? d.resultLayer.getComponent('ResultLayer3995') : null;
      return layer ? { total: Number(layer.totalScore), balls: (layer.arrBallsResult ?? []).map((ball) => Number(ball.score)) } : null;
    },
    // The events the table's own buttons fire for their popups (BTSettingButton / MenuOptions3995 → BTPopupManager, PopupManager3995).
    fire(name) { const d = this.director(); if (!d) return false; d.fireEvent(name); return true; },
    openStatistics() { this.director().showAnalyticPopup(); return true; },
    openPlayers() { this.director().onClickShowUserPopup(); return true; },
    closePopups() {
      for (const name of ['PopupHistory3995', 'PopupAnalytic3995', 'PopupTopWinner3995', 'PopupListUser3995', 'PopupSaveTicket3995', 'PopupHistoryJP3995', 'PopupHelp3995']) {
        const popup = this.component(name);
        if (popup && popup.hide) popup.hide();
        else if (popup) popup.node.active = false;
      }
    },
    toast() { const c = this.cls('NotiView'); const n = c && (c.instance || (c.getInstance && c.getInstance())); return n && n.message ? n.message.string : null; },
    // The jackpots as the client shows them (GameDirector3995: the meters' updateJP, the notices' showJpNotice, the jackpot layer's show — each bound on its NODE
    // or component, wrapped there): what each was handed, in order.
    jackpots: { meters: [], notices: [], screens: [] },
    hookJackpots() {
      const d = this.director();
      if (!d) return false;
      const self = this;
      const wrap = (holder, name, record) => {
        if (!holder || typeof holder[name] !== 'function') return false;
        const real = holder[name];
        holder[name] = function (...args) {
          record(...args);
          return real.apply(this, args);
        };
        return true;
      };
      return wrap(d.jackpotAmount6, 'updateJP', (v) => self.jackpots.meters.push({ tier: 6, value: Number(v) }))
        && wrap(d.jackpotAmount8, 'updateJP', (v) => self.jackpots.meters.push({ tier: 8, value: Number(v) }))
        && wrap(d.jackpotNotice6, 'showJpNotice', (p) => self.jackpots.notices.push({ tier: 6, players: (p ?? []).map((x) => ({ name: x.displayName, coins: Math.floor(100 * Number(x.winMoney)) })) }))
        && wrap(d.jackpotNotice8, 'showJpNotice', (p) => self.jackpots.notices.push({ tier: 8, players: (p ?? []).map((x) => ({ name: x.displayName, coins: Math.floor(100 * Number(x.winMoney)) })) }))
        && wrap(d.jackpotLayer, 'show', (t) => self.jackpots.screens.push({ coins: Math.floor(Number(t?.jackpotWin?.jpAmounts)), numbers: (t?.jackpotNumber ?? []).map(Number) }));
    },
    // The jackpot history popup's rows as it shows them (PopupHistoryJP3995.updateUI): the round, its tier's badge, how many won, whether one is the player's.
    jackpotHistoryRows() {
      const popup = this.component('PopupHistoryJP3995');
      if (!popup) return null;
      return (popup.listHistoryItem ?? []).filter((item) => item.active).map((item) => {
        const data = item.getChildByName('data');
        const label = (name) => data.getChildByName(name).getComponent('cc.Label').string;
        return { gn: label('TXTDN'), winners: Number(label('TXTCapacity')), jp6: data.getChildByName('jp6').active, jp8: data.getChildByName('jp8').active, mine: data.getChildByName('isCUBg').active };
      });
    },
  };
}

function attach(context, page, rec) {
  page.on('pageerror', (e) => rec.pageErrors.push({ atMs: rec.now(), text: `${e.name}: ${e.message}`.slice(0, 600) }));
  page.on('console', (m) => {
    const text = m.text();
    if (m.type() === 'error' && !text.includes('Failed to load resource')) rec.pageErrors.push({ atMs: rec.now(), text: `console: ${text}`.slice(0, 600) });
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

async function waitFor(page, predicate, arg, timeoutMs) {
  try {
    await page.waitForFunction(predicate, arg, { timeout: timeoutMs, polling: 100 });
    return true;
  } catch {
    return false;
  }
}

// As a person taps, each tap seen to land: the client drops a tap that comes while it is not ready, and at the frame rate of a machine with no GPU that is often. Once the
// table is ready for it; again if the client did not take it. Never more than the plan: a tap taken is never repeated.
async function tapGates(page, plan) {
  for (const { gate, taps } of plan) {
    for (let i = 0; i < taps; i++) {
      const before = await page.evaluate((g) => window.__kn.meant(g), gate);
      let taken = false;
      for (let attempt = 0; attempt < 8 && !taken; attempt++) {
        await waitFor(page, () => {
          const state = window.__kn.state();
          return Boolean(state && state._enableBettingBox === true);
        }, null, STEP_MS);
        await page.evaluate((g) => window.__kn.tap(g), gate);
        taken = await waitFor(page, ({ g, was }) => window.__kn.meant(g) > was, { g: gate, was: before }, 1_000);
      }

      if (!taken) return false;
    }
  }
  return true;
}

// A ticket as a person buys one: the panel open (it stays open, emptied, for the next ticket once one is bought), its balls touched, its toggle, the bet buttons, BUY.
// The order heard on the wire, its answer under its own command, and the client holding the ticket as bought.
async function buyTicket(page, rec, label, { numbers, steps, save }) {
  if (!(await page.evaluate(() => window.__kn.panelState()?.shown))) {
    if (!rec.step(`${label}: "MUA VÉ +" opens the ticket panel`, await page.evaluate(() => window.__kn.openTicketPanel()) && await waitFor(page, () => window.__kn.panelState()?.shown, null, STEP_MS), await page.evaluate(() => window.__kn.panelState()))) return null;
  }
  await waitFor(page, () => window.__kn.panelState()?.numbers.length === 0, null, STEP_MS);
  const index = await page.evaluate(() => window.__kn.panelState().index);
  const picked = await page.evaluate(({ n, s }) => window.__kn.pickBalls(n, s), { n: numbers, s: save });
  if (!rec.step(`${label}: ${numbers.length} balls picked on the panel (ticket ${index})`, same(picked, sorted(numbers)), picked)) return null;
  for (let i = 1; i <= steps; i++) {
    const added = await page.evaluate((v) => window.__kn.addStep(v), TICKET_STEP);
    const counted = added && await waitFor(page, ({ index: x, amount }) => window.__kn.processing(x) === amount, { index, amount: i * TICKET_STEP }, STEP_MS);
    if (!rec.step(`${label}: +${TICKET_STEP / 1000}K on the panel (${i}/${steps})`, counted, { added, processing: await page.evaluate((x) => window.__kn.processing(x), index), steps: await page.evaluate(() => window.__kn.stepValues()) })) return null;
  }
  const since = rec.now();
  await waitFor(page, () => window.__kn.panelState()?.buy === true, null, STEP_MS);
  if (!rec.step(`${label}: BUY pressed`, await page.evaluate(() => window.__kn.buy()), await page.evaluate(() => window.__kn.panelState()))) return null;
  const order = await rec.next('out', 'bet-number-request', null, since);
  const commandId = order?.data?.commandId;
  const answer = commandId ? await rec.next('in', 'cbr', (d) => d.cId === commandId, since) : null;
  const refused = rec.heard('in', 'ep', since);
  const amount = steps * TICKET_STEP;
  const line = order?.data?.bettingDetails?.[0];
  rec.step(`${label}: bet-number-request as the contract has it ({index, betAmount, numbers, save}, one ticket)`, order && order.data.bettingDetails.length === 1 && Number(line.index) === index && line.betAmount === amount && same(sorted(line.numbers), sorted(numbers)) && line.save === save && order.data.idx === undefined, order?.data && { ...order.data, token: undefined });
  const bought = answer ? ticketsOf(answer.data.bn)[String(index)] : null;
  if (!rec.step(`${label}: cbr under its command (cId exactly it), the ticket in bn`, bought && same(bought.numbers, sorted(numbers)) && bought.amount === amount, { answer: answer?.data, refused: refused.map((m) => m.data) })) return null;
  const held = await waitFor(page, ({ x, n, a }) => {
    const ticket = (window.__kn.tickets() ?? {})[x];
    return Boolean(ticket && ticket.amount === a && JSON.stringify(ticket.numbers) === JSON.stringify(n));
  }, { x: String(index), n: sorted(numbers), a: amount }, STEP_MS);
  rec.step(`${label}: the client holds ticket ${index} as bought`, held, await page.evaluate(() => window.__kn.tickets()));
  return { index: String(index), numbers: sorted(numbers), amount, answer };
}

function requireNoPanic(rec, label, since) {
  return rec.step(`${label}: no catch-up the test did not cause (glt)`, rec.heard('out', 'glt', since).length === 0, rec.heard('out', 'glt', since).map((m) => m.atMs));
}

// A picture of the table as a player has it.
async function shot(page, rec, name) {
  await page.screenshot({ path: path.join(rec.dir, `${name}.png`) });
}

const balanceOf = (playerId) => Number(psql(`SELECT balance FROM ledger.account WHERE kind = 1 AND owner_id = ${playerId}`));

// The end of a round the player played: the lock with nothing of the balls, the balls to the player, the client's own ball machine, the money told and booked.
async function settle(page, rec, label, { gn, since, rules, playerId, stakes, tickets, before, catchUp = false, share = 0 }) {
  const locked = await rec.next('in', 'tsu', (d) => d.gn === gn && phaseOf(d) === 2, since, ROUND_MS);
  rec.step(`${label}: the lock (tsu 2) tells nothing of the balls`, locked && locked.data.br === undefined && locked.data.gwr === undefined && locked.data.bnw === undefined, locked?.data);
  const pse = await rec.next('in', 'pse', (d) => d.gn === gn, since, ROUND_MS);
  if (!rec.step(`${label}: pse comes in phase 3`, pse && phaseOf(pse.data) === 3, pse?.data)) return null;
  const [drawn, total] = String(pse.data.br).split(':');
  const balls = drawn.split(',').map(Number);
  rec.step(`${label}: br has ten different balls of 1..40 and their total`, balls.length === 10 && new Set(balls).size === 10 && balls.every((b) => b >= 1 && b <= 40) && Number(total) === balls.reduce((s, b) => s + b, 0), pse.data.br);
  const expected = returnsOf({ ...rules, stakes, tickets, balls });
  rec.step(`${label}: gwr = the gates the balls make win by the rules image`, same(String(pse.data.gwr).split(',').map(Number).sort((a, b) => a - b), expected.wins), { gwr: pse.data.gwr, wins: expected.wins });
  const marks = Object.fromEntries(String(pse.data.bnw ?? '').split(';').filter(Boolean).map((entry) => {
    const [index, matched, threshold] = entry.split('|');
    return [index, { matched: matched ? sorted(matched.split(',')) : [], threshold: Number(threshold) }];
  }));
  rec.step(`${label}: bnw marks every ticket, its balls that fell and its threshold`, Object.keys(tickets).length === Object.keys(marks).length && Object.entries(tickets).every(([index, ticket]) => marks[index] && same(marks[index].matched, expected.perTicket[index].matched) && marks[index].threshold === THRESHOLD[ticket.numbers.length]), { bnw: pse.data.bnw, expected: expected.perTicket });
  const handed = await waitFor(page, (n) => JSON.stringify(window.__kn.shows.at(-1)?.balls ?? []) === JSON.stringify(n), balls, STEP_MS);
  rec.step(`${label}: the client's result layer is handed the ten balls in the order told`, handed, await page.evaluate(() => window.__kn.shows.at(-1)));
  // Its machine drops them one by one (about 2 s a ball): each as it falls, and the total on its board once the last is down.
  const dropped = await waitFor(page, ({ n, sum }) => {
    const show = window.__kn.shows.at(-1);
    return Boolean(show && JSON.stringify(show.dropped) === JSON.stringify(n) && show.total === sum);
  }, { n: balls, sum: Number(total) }, 40_000);
  rec.step(`${label}: the client's machine drops all ten in that order, the total on its board`, dropped, { show: await page.evaluate(() => window.__kn.shows.at(-1)), balls, total });
  await shot(page, rec, `${label.replace(/\s+/g, '-')}-balls`);
  const pfe = await rec.next('in', 'pfe', (d) => d.gn === gn, since, ROUND_MS);
  if (!rec.step(`${label}: pfe comes, after the settlement`, pfe && phaseOf(pfe.data) === 4, pfe?.data)) return null;
  if (catchUp) {
    // The socket closed under the client in phase 4 (8 s): its catch-up (glt -> mst) has the round as it ends — the balls, the tickets, the phase.
    const dropped = rec.now();
    await page.evaluate(() => window.__kn.dropSocket());
    const mst = await rec.next('in', 'mst', null, dropped, 60_000);
    const row = mst?.data?.[playerId];
    rec.step(`${label}: a catch-up in phase 4 has the balls, the tickets and the phase`, row && phaseOf(row) === 4 && String(row.br ?? '').split(':')[0] === balls.join(',') && same(ticketsOf(row.bn), tickets), row);
  }

  rec.step(`${label}: pfe wam = what the harness computes from the stakes, the tickets, the balls, gr and er`, pfe.data.wam === expected.total && pfe.data.tam === 0, { wam: pfe.data.wam, expected });
  const nets = hundredths(pfe.data.nrs);
  rec.step(`${label}: pfe nrs = each paying ticket's net`, Object.entries(expected.perTicket).every(([index, t]) => (t.back > 0 ? nets[index] === t.back - tickets[index].amount : nets[index] === undefined)), { nrs: pfe.data.nrs, expected: expected.perTicket });
  const staked = Object.values(stakes).reduce((s, a) => s + a, 0) + Object.values(tickets).reduce((s, t) => s + t.amount, 0);
  // A jackpot's share (round 4) is the house's transfer before the settlement: in the balance beside what the round gave back.
  const balance = before - staked + expected.total + share;
  // Keno's pfe carries no wallet (GameWriter3995.ts:282-325): the narrator tells it after the frames, and the balance bus (Cc30Bus) may have told it already, up to a
  // narrator's tick before them, as soon as the settlement committed (docs/THIET-KE-KENO.md §4.8). A round that gave nothing back moves no wallet: the last wallet
  // told (at the last purchase) is already the one after it.
  const moved = expected.total + share > 0;
  const wallet = moved
    ? await rec.next('in', 'wallet-updated', (d) => d.amount === balance, pfe.atMs - 2_000, STEP_MS)
    : rec.heard('in', 'wallet-updated', 0).filter((m) => m.atMs <= pfe.atMs).at(-1);
  rec.step(`${label}: the wallet as told = the wallet after the settlement${moved ? ' (told about the pfe)' : ' (nothing won: as told before)'}`, wallet && wallet.data.amount === balance && pfe.data.mn === undefined, { wallet: wallet?.data, balance, mn: pfe.data.mn });
  rec.step(`${label}: the balance in the database`, balanceOf(playerId) === balance, balanceOf(playerId));
  const row = psql(`SELECT p.stake || ' ' || coalesce(p.returned, -1) || ' ' || r.status FROM game.keno_round_player AS p JOIN game.keno_round AS r ON r.id = p.round_id WHERE p.player_id = ${playerId} AND r.gn = ${gn.slice(1)}`);
  rec.step(`${label}: the round's row: stake, returned, settled`, row === `${staked} ${expected.total} 3`, row);
  await sleep(2_500);
  await shot(page, rec, `${label.replace(/\s+/g, '-')}-paid`);
  return { balls, balance, pfe };
}

async function run(page, rec, player) {
  await page.goto(process.env.BASE_URL, { waitUntil: 'commit', timeout: BOOT_MS });
  if (!rec.step('the lobby is ready, logged out', await waitFor(page, () => {
    const s = window.__kn && window.__kn.lobbyState();
    const popups = window.__kn && window.__kn.cls('PopupController');
    return s && s.ready && !s.loggedIn && Boolean(popups && popups.getInstance && popups.getInstance());
  }, null, BOOT_MS))) return;

  await page.evaluate(() => {
    const lobby = window.__kn.lobby();
    lobby.btn_register.node.emit('click', lobby.btn_register);
  });
  if (!rec.step('the register popup opens', await waitFor(page, () => Boolean(window.__kn.component('RegisterPopup')), null, STEP_MS))) return;
  await page.evaluate((p) => {
    const r = window.__kn.component('RegisterPopup');
    r.edtBox_username.string = p.username;
    r.edtBox_password.string = p.password;
    r.edtBox_retype_password.string = p.password;
    r.edtBox_displayname.string = p.displayName;
    r.registerAcc();
  }, player);
  if (!rec.step('signed up, logged in', await waitFor(page, (name) => {
    const s = window.__kn.lobbyState();
    return s.loggedIn && s.name === name;
  }, player.displayName, STEP_MS), await page.evaluate(() => [window.__kn.lobbyState(), window.__kn.toast()]))) return;
  const playerId = psql(`SELECT id FROM identity.player WHERE username = '${player.username}'`);

  await page.evaluate((gid) => window.__kn.lobby().playGame(gid), KENO);
  const joined = await rec.next('in', 'nlr', null, 0, JOIN_MS);
  if (!rec.step('Keno opens from the lobby and joins the table (nlr)', joined, { sockets: rec.sockets, errors: rec.pageErrors.slice(-5) })) return;
  const table = joined.data[TABLE_ID];
  const rules = { rates: gateRates(table.gr), table: ticketTable(table.er) };
  rec.step('nlr: ten chips and five ticket steps in thousands, 20 rates, the 18 lines of er, 21 caps', table.rob === '1,5,10,50,100,500,1000,5000,10000,50000' && table.ron === '10,50,100,500,1000'
    && Object.keys(rules.rates).length === 20 && Object.values(rules.table).reduce((n, lines) => n + Object.keys(lines).length, 0) === 18 && String(table.mxa).split(',').length === 21, { rob: table.rob, ron: table.ron, gr: table.gr, er: table.er, mxa: table.mxa });
  if (!rec.step('the table is on screen: the board, ten chips', await waitFor(page, () => {
    const t = window.__kn.table();
    return t.director && t.chips.length === 10;
  }, null, JOIN_MS), await page.evaluate(() => window.__kn.table()))) return;
  rec.step('the harness hears the result layer (hook on ResultLayer3995.showResult)', await page.evaluate(() => window.__kn.hookBalls()));
  if (JACKPOT) rec.step('the harness hears the jackpots (the meters, the notices, the jackpot layer)', await page.evaluate(() => window.__kn.hookJackpots()));
  await sleep(3_000);
  await page.evaluate(() => window.__kn.closePopups());
  await shot(page, rec, 'joined');
  const joinedAt = rec.now();

  // ---- Round 1, from a betting phase of its own.
  const betting = await rec.next('in', 'tsu', (d) => phaseOf(d) === 1, joinedAt, ROUND_MS);
  if (!rec.step('round 1: bets open', betting)) return;
  const gn1 = betting.data.gn;
  const since1 = rec.now();
  await waitFor(page, () => window.__kn.table().running, null, STEP_MS);
  rec.step('a chip of 1K chosen on the table', await page.evaluate((c) => window.__kn.chooseChip(c), CHIP));
  if (!rec.step('a gate of each group tapped (Xỉu twice)', await tapGates(page, SIDE_BETS))) return;
  const stakes1 = Object.fromEntries(SIDE_BETS.map(({ gate, taps }) => [String(gate), taps * CHIP]));
  const side1 = Object.values(stakes1).reduce((s, a) => s + a, 0);
  rec.step('every gate confirmed by the server, as the client holds them', await waitFor(page, (e) => {
    const mine = window.__kn.myStakes() ?? {};
    return Object.keys(e).every((gate) => mine[gate] === e[gate]);
  }, stakes1, STEP_MS), await page.evaluate(() => window.__kn.myStakes()));
  rec.step('no bet refused', rec.heard('in', 'ep', since1).length === 0, rec.heard('in', 'ep', since1).map((m) => m.data));
  const cbrs = rec.heard('in', 'cbr', since1);
  const sideOrders = rec.heard('out', 'client-betting-request', since1);
  rec.step('one cbr per order, under its own command', cbrs.length === sideOrders.length && sideOrders.every((o) => cbrs.some((c) => c.data.cId === o.data.commandId)), { orders: sideOrders.map((o) => o.data.commandId), answers: cbrs.map((c) => c.data.cId) });
  const lastSide = cbrs.at(-1);
  rec.step('cbr: hundredths on each gate, the total and the wallet whole', lastSide && same(hundredths(lastSide.data.pbd), stakes1) && lastSide.data.ttb === side1 && lastSide.data.mn === SIGNUP_GRANT - side1, lastSide?.data);
  await shot(page, rec, 'round-1-bets');

  const tickets1 = {};
  for (const [i, ticket] of FIRST_TICKETS.entries()) {
    const bought = await buyTicket(page, rec, `round 1 ticket ${i + 1}`, ticket);
    if (!bought) return;
    tickets1[bought.index] = { numbers: bought.numbers, amount: bought.amount };
  }
  const spent1 = side1 + Object.values(tickets1).reduce((s, t) => s + t.amount, 0);
  const lastTicket = rec.heard('in', 'cbr', since1).at(-1);
  rec.step('the last cbr: every ticket in bn, the gates in pbd, ttb = gates + tickets, the wallet', lastTicket && same(ticketsOf(lastTicket.data.bn), tickets1) && same(hundredths(lastTicket.data.pbd), stakes1) && lastTicket.data.ttb === spent1 && lastTicket.data.mn === SIGNUP_GRANT - spent1, lastTicket?.data);
  rec.step('the database: the round\'s stake, four tickets, the two saved sets', psql(`SELECT p.stake || ' ' || (SELECT count(*) FROM game.keno_ticket AS t WHERE t.round_id = p.round_id AND t.player_id = p.player_id) || ' ' || (SELECT count(*) FROM game.keno_saved_set AS s WHERE s.player_id = p.player_id) FROM game.keno_round_player AS p JOIN game.keno_round AS r ON r.id = p.round_id WHERE p.player_id = ${playerId} AND r.gn = ${gn1.slice(1)}`) === `${spent1} 4 2`);
  await shot(page, rec, 'round-1-tickets');
  if (VIRTUAL) {
    // The virtual table (docs/THIET-KE-KENO.md §4.14): crowd names in the seats, the crowd's chips under "a", its tickets on the boxes beside the player's.
    const told = rec.heard('in', 'tbr', since1);
    const seats = String(rec.heard('in', 'tsu', since1 - 60_000).filter((m) => m.data.ps).at(-1)?.data.ps ?? '').split(',').filter(Boolean).map((seat) => seat.split(':')[0]);
    const kind = seats.length > 0 ? psql(`SELECT string_agg(DISTINCT kind::text, ',') FROM identity.player WHERE id IN (${seats.filter((seat) => seat !== playerId).join(',') || 0})`) : '';
    rec.step("virtual: seven seats, the crowd's names in them", seats.length === 7 && kind === '3', { seats, kind });
    rec.step("virtual: the crowd's chips under 'a'", told.some((m) => (m.data.lbd ?? []).some((entry) => entry.a)), told.length);
    const sixes = Math.max(0, ...told.filter((m) => m.data.hn).map((m) => Number(String(m.data.hn).split('|')[0].split(':')[1])));
    rec.step("virtual: the boxes count the crowd's tickets of six beside the player's one", sixes > 1, sixes);
    rec.step('virtual: nothing of it in the database', psql(`SELECT count(*) FROM game.keno_bet WHERE player_id <> ${playerId}`) === '0' && psql(`SELECT count(*) FROM game.keno_ticket WHERE player_id <> ${playerId}`) === '0');
    await page.evaluate(() => window.__kn.hidePanel());
    await sleep(800);
    await shot(page, rec, 'virtual-table');
  }
  await page.evaluate(() => window.__kn.hidePanel());
  const round1 = await settle(page, rec, 'round 1', { gn: gn1, since: since1, rules, playerId, stakes: stakes1, tickets: tickets1, before: SIGNUP_GRANT });
  if (!round1) return;
  requireNoPanic(rec, 'round 1', joinedAt);

  // ---- Round 2: the rebuy ×2, more tickets, a side bet, a lost network.
  const start2 = await rec.next('in', 'tsu', (d) => phaseOf(d) === 0 && d.gn !== gn1, rec.now() - 10_000, ROUND_MS);
  rec.step('round 2 opens with round 1\'s balls as they fell (lrb) and its code first on the road (rh)', start2 && same(String(start2.data.lrb).split(',').map(Number), round1.balls)
    && String(start2.data.rh).split(',')[0] === String(round1.balls.reduce((s, b) => s + b, 0) > 205 ? 1 : round1.balls.reduce((s, b) => s + b, 0) < 205 ? 2 : 3), start2 && { lrb: start2.data.lrb, rh: start2.data.rh, lhr: start2.data.lhr });
  const betting2 = await rec.next('in', 'tsu', (d) => phaseOf(d) === 1 && d.gn !== gn1, rec.now() - 5_000, ROUND_MS);
  if (!rec.step('round 2: bets open', betting2)) return;
  const gn2 = betting2.data.gn;
  const since2 = rec.now();
  await waitFor(page, () => window.__kn.table().running, null, STEP_MS);
  if (!rec.step('"MUA LẠI 4 Vé" is offered', await waitFor(page, () => window.__kn.rebuyOffered(), null, STEP_MS))) return;
  await page.evaluate(() => window.__kn.openRebuy());
  if (!rec.step('the rebuy popup lists round 1\'s four tickets, all checked', await waitFor(page, () => {
    const s = window.__kn.rebuyState();
    return s && s.shown && s.selected.length === 4;
  }, null, STEP_MS), await page.evaluate(() => window.__kn.rebuyState()))) return;
  await page.evaluate(() => window.__kn.rebuyX2());
  rec.step('×2 checked', await waitFor(page, () => window.__kn.rebuyState()?.x2 === true, null, STEP_MS), await page.evaluate(() => window.__kn.rebuyState()));
  const rebuySince = rec.now();
  await waitFor(page, () => window.__kn.rebuyState()?.buy === true, null, STEP_MS);
  rec.step('BUY pressed on the rebuy popup', await page.evaluate(() => window.__kn.rebuyBuy()));
  const rebuyOrder = await rec.next('out', 'bet-number-request', null, rebuySince);
  const rebuyAnswer = rebuyOrder ? await rec.next('in', 'cbr', (d) => d.cId === rebuyOrder.data.commandId, rebuySince) : null;
  const tickets2 = Object.fromEntries(Object.entries(tickets1).map(([index, t]) => [index, { numbers: t.numbers, amount: t.amount * 2 }]));
  const sent = rebuyOrder?.data?.bettingDetails ?? [];
  rec.step('the rebuy: one order, the same indexes and numbers, the money ×2, saved', sent.length === 4 && sent.every((d) => tickets2[String(d.index)] && same(sorted(d.numbers), tickets2[String(d.index)].numbers) && d.betAmount === tickets2[String(d.index)].amount && d.save === true), rebuyOrder?.data && { ...rebuyOrder.data, token: undefined });
  rec.step('the rebuy\'s numbers go as the client keeps them (strings)', sent.length > 0 && sent.every((d) => d.numbers.every((n) => typeof n === 'string')), sent.map((d) => d.numbers));
  if (!rec.step('cbr under the rebuy\'s command: the four tickets in bn', rebuyAnswer && same(ticketsOf(rebuyAnswer.data.bn), tickets2), { answer: rebuyAnswer?.data, refused: rec.heard('in', 'ep', rebuySince).map((m) => m.data) })) return;
  rec.step('the client holds the four as bought', await waitFor(page, (e) => JSON.stringify(window.__kn.tickets()) === JSON.stringify(e), tickets2, STEP_MS), await page.evaluate(() => window.__kn.tickets()));
  await shot(page, rec, 'round-2-rebuy');

  for (const [i, ticket] of MORE_TICKETS.entries()) {
    const bought = await buyTicket(page, rec, `round 2 ticket ${i + 5}`, ticket);
    if (!bought) return;
    tickets2[bought.index] = { numbers: bought.numbers, amount: bought.amount };
  }
  rec.step('the new tickets numbered on from the rebuy\'s (5, 6, 7)', same(Object.keys(tickets2).map(Number).sort((a, b) => a - b), [1, 2, 3, 4, 5, 6, 7]), Object.keys(tickets2));
  await page.evaluate(() => window.__kn.hidePanel());
  await sleep(800);
  if (!rec.step('a side bet of round 2', await tapGates(page, [SECOND_SIDE]))) return;
  const stakes2 = { [String(SECOND_SIDE.gate)]: SECOND_SIDE.taps * CHIP };
  rec.step('the side bet confirmed', await waitFor(page, (e) => Object.keys(e).every((gate) => (window.__kn.myStakes() ?? {})[gate] === e[gate]), stakes2, STEP_MS), await page.evaluate(() => window.__kn.myStakes()));
  rec.step('the database: seven tickets of round 2, four saved sets', psql(`SELECT (SELECT count(*) FROM game.keno_ticket AS t JOIN game.keno_round AS r ON r.id = t.round_id WHERE t.player_id = ${playerId} AND r.gn = ${gn2.slice(1)}) || ' ' || (SELECT count(*) FROM game.keno_saved_set WHERE player_id = ${playerId})`) === '7 4');

  const dropped = rec.now();
  rec.step('the socket closed under the client', await page.evaluate(() => window.__kn.dropSocket()) >= 1);
  const mst = await rec.next('in', 'mst', null, dropped, 60_000);
  if (!rec.step('the client comes back by itself (glt -> mst)', mst)) return;
  const myRow = mst.data[playerId];
  rec.step('mst: its side stake, its seven tickets, no ball', myRow && same(hundredths(myRow.pbd), stakes2) && same(ticketsOf(myRow.bn), tickets2) && myRow.br === undefined, myRow);
  rec.step('the client holds its stake and its tickets again', await waitFor(page, ({ s, t }) => {
    const mine = window.__kn.myStakes() ?? {};
    return Object.keys(s).every((gate) => mine[gate] === s[gate]) && JSON.stringify(window.__kn.tickets()) === JSON.stringify(t);
  }, { s: stakes2, t: tickets2 }, STEP_MS), await page.evaluate(() => [window.__kn.myStakes(), window.__kn.tickets()]));

  // The popups, while round 2 lasts.
  const popups = [
    ['History', () => window.__kn.fire('SHOW_HISTORY'), '/cc30/history/getUserHistory'],
    ['Statistics', () => window.__kn.openStatistics(), '/cc30/history/getStatisticHistoryFull'],
    ['Top winners', () => window.__kn.fire('SHOW_TOP_WINNERS'), '/cc30/action/3995/getTopWinnersInfo'],
    ['Players', () => window.__kn.openPlayers(), '/cc30/action/3995/getTablePlayers'],
    ['Saved sets', () => window.__kn.openSaved(), '/cc30/action/3995/getSaveNumbers'],
    ['Jackpot history', () => window.__kn.fire('SHOW_JP_HISTORY_POPUP'), '/cc30/jackpothistory/rng'],
  ];
  for (const [name, open, pathname] of popups) {
    const since = rec.now();
    await page.evaluate(open);
    let call = null;
    for (let i = 0; i < 100 && !call; i++) {
      call = rec.calls.find((c) => c.atMs >= since && c.path === pathname);
      await sleep(100);
    }
    rec.step(`${name}: the popup asks ${pathname}, answered 200`, call?.status === 200, call);
    await sleep(1_500);
    if (name === 'Saved sets') {
      const sets = await page.evaluate(() => window.__kn.savedSets());
      const saved = [...FIRST_TICKETS.map((t) => sorted(t.numbers))];
      rec.step('the saved-sets popup shows the four saved sets', sets && sets.length === 4 && saved.every((set) => sets.some((shown) => same(shown, set))), sets);
    }
    await shot(page, rec, `popup-${name.replace(' ', '-').toLowerCase()}`);
    await page.evaluate(() => window.__kn.closePopups());
    await sleep(600);
  }

  const round2 = await settle(page, rec, 'round 2', { gn: gn2, since: since2, rules, playerId, stakes: stakes2, tickets: tickets2, before: round1.balance });
  if (!round2) return;

  // ---- Round 3: a ticket from a saved set, then the catch-up in phase 4.
  const betting3 = await rec.next('in', 'tsu', (d) => phaseOf(d) === 1 && d.gn !== gn2, rec.now() - 5_000, ROUND_MS);
  if (!rec.step('round 3: bets open', betting3)) return;
  const gn3 = betting3.data.gn;
  const since3 = rec.now();
  await waitFor(page, () => window.__kn.table().running, null, STEP_MS);
  await page.evaluate(() => window.__kn.openSaved());
  if (!rec.step('the saved sets shown again', await waitFor(page, () => (window.__kn.savedSets() ?? []).length === 4, null, STEP_MS), await page.evaluate(() => window.__kn.savedSets()))) return;
  const chosen = await page.evaluate(() => window.__kn.pickSaved(0));
  if (!rec.step('a saved set chosen opens the panel with its numbers', chosen && await waitFor(page, (n) => {
    const s = window.__kn.panelState();
    return s && s.shown && JSON.stringify(s.numbers) === JSON.stringify(n);
  }, chosen, STEP_MS), { chosen, panel: await page.evaluate(() => window.__kn.panelState()) })) return;
  const index3 = await page.evaluate(() => window.__kn.panelState().index);
  await page.evaluate((v) => window.__kn.addStep(v), TICKET_STEP);
  await waitFor(page, ({ x, a }) => window.__kn.processing(x) === a, { x: index3, a: TICKET_STEP }, STEP_MS);
  const buySince = rec.now();
  await waitFor(page, () => window.__kn.panelState()?.buy === true, null, STEP_MS);
  rec.step('BUY pressed on the saved set', await page.evaluate(() => window.__kn.buy()));
  const order3 = await rec.next('out', 'bet-number-request', null, buySince);
  const answer3 = order3 ? await rec.next('in', 'cbr', (d) => d.cId === order3.data.commandId, buySince) : null;
  const tickets3 = { [String(index3)]: { numbers: chosen, amount: TICKET_STEP } };
  if (!rec.step('the saved set bought: cbr under its command, the ticket in bn', answer3 && same(ticketsOf(answer3.data.bn), tickets3), { order: order3?.data && { ...order3.data, token: undefined }, answer: answer3?.data })) return;
  await page.evaluate(() => window.__kn.hidePanel());
  const round3 = await settle(page, rec, 'round 3', { gn: gn3, since: since3, rules, playerId, stakes: {}, tickets: tickets3, before: round2.balance, catchUp: true });
  if (!round3) return;
  if (JACKPOT && !await jackpotRounds(page, rec, { rules, playerId, after: gn3, before: round3.balance })) return;

  rec.step('no 5xx', rec.httpErrors.length === 0, rec.httpErrors);
  rec.step('no 404 on a game path', rec.notFound.filter((p) => p.startsWith('/cc30/') || p.startsWith('/socket.io/')).length === 0, rec.notFound);
  rec.step('no page error', rec.pageErrors.length === 0, rec.pageErrors.slice(0, 8));
  rec.step('the books: escrow of every ended round is empty', psql('SELECT count(*) FROM game.keno_round AS r JOIN ledger.account AS a ON a.kind = 64 AND a.owner_id = r.id WHERE r.status IN (3, 4) AND a.balance <> 0') === '0');
}

// The jackpots (docs/THIET-KE-KENO.md §4.15; E2E_JACKPOT): an operator's ask through the admin's function (V243) — as the admin page asks it — of a round taking
// bets. Round 4: JP6 laid on the player's ticket of six; round 5 (E2E_VIRTUAL): JP8 laid on a ticket of the virtual table's, the player holding none.
async function jackpotRounds(page, rec, { rules, playerId, after, before }) {
  const ask = (tier) => JSON.parse(psql(`SELECT game.admin_ask_keno_jackpot(415::smallint, ${tier}::smallint, 'admin:e2e', 'e2e')::text`));
  const pool = (tier) => Number(psql(`SELECT amount FROM game.jackpot_pool WHERE game_id = ${4150 + tier}`));

  // ---- Round 4: JP6 on the player's ticket.
  const betting4 = await rec.next('in', 'tsu', (d) => phaseOf(d) === 1 && d.gn !== after, rec.now() - 5_000, ROUND_MS);
  if (!rec.step('round 4: bets open, the two meters on the table (ja)', betting4 && betting4.data.ja === `6:${pool(6)},8:${pool(8)}`, { ja: betting4?.data.ja, six: pool(6), eight: pool(8) })) return false;
  rec.step('round 4: the client\'s meters show the pools', await waitFor(page, (m) => {
    const meters = window.__kn.jackpots.meters;
    return meters.some((x) => x.tier === 6 && x.value === m.six) && meters.some((x) => x.tier === 8 && x.value === m.eight);
  }, { six: pool(6), eight: pool(8) }, STEP_MS), await page.evaluate(() => window.__kn.jackpots.meters.slice(-4)));
  const gn4 = betting4.data.gn;
  const since4 = rec.now();
  await waitFor(page, () => window.__kn.table().running, null, STEP_MS);
  const six = await buyTicket(page, rec, 'round 4 ticket of six', { numbers: JACKPOT_SIX, steps: 1, save: false });
  if (!six) return false;
  await page.evaluate(() => window.__kn.hidePanel());
  const asked4 = ask(6);
  if (!rec.step('round 4: the admin\'s JP6 ask stands for the round', asked4.id > 0 && `#${asked4.gn}` === gn4, asked4)) return false;
  const pse4 = await rec.next('in', 'pse', (d) => d.gn === gn4, since4, ROUND_MS);
  const balls4 = String(pse4?.data.br ?? '').split(':')[0].split(',').map(Number);
  rec.step('round 4: the balls hold the six (laid at the close), pse marks the ticket (jpd)', JACKPOT_SIX.every((n) => balls4.includes(n)) && pse4.data.jpd === `${six.index}:6`, { br: pse4?.data.br, jpd: pse4?.data.jpd });
  const share = Number(psql(`SELECT coalesce(sum(s.won), 0) FROM game.jackpot_share AS s JOIN game.jackpot_pop AS p ON p.id = s.pop_id WHERE p.game_id = 4156 AND p.gn = ${gn4.slice(1)} AND p.status = 2 AND s.wallet AND s.player_id = ${playerId}`));
  if (!rec.step('round 4: popped, the player\'s share in the database', share > 0, share)) return false;
  const round4 = await settle(page, rec, 'round 4', { gn: gn4, since: since4, rules, playerId, stakes: {}, tickets: { [six.index]: { numbers: six.numbers, amount: six.amount } }, before, share });
  if (!round4) return false;
  const pfe4 = round4.pfe;
  rec.step('round 4: pfe tells the share and the numbers (jpw + jpn), the notice (jpp), the meters after it (ja)',
    String(pfe4.data.jpw ?? '').startsWith('6:') && Math.floor(100 * Number(String(pfe4.data.jpw).split(':')[1])) === share
      && pfe4.data.jpn === JACKPOT_SIX.join(',') && String(pfe4.data.jpp ?? '').startsWith('6|') && pfe4.data.ja === `6:${pool(6)},8:${pool(8)}`,
    { jpw: pfe4.data.jpw, jpn: pfe4.data.jpn, jpp: pfe4.data.jpp, ja: pfe4.data.ja, share });
  rec.step('round 4: the client\'s jackpot screen shows the share and the six', await waitFor(page, (e) => {
    const screen = window.__kn.jackpots.screens.at(-1);
    return Boolean(screen && screen.coins === e.share && JSON.stringify(screen.numbers) === JSON.stringify(e.six));
  }, { share, six: JACKPOT_SIX }, STEP_MS), await page.evaluate(() => window.__kn.jackpots.screens));
  rec.step('round 4: the client\'s JP6 notice names the player with its share', await waitFor(page, (e) => {
    const notice = window.__kn.jackpots.notices.filter((n) => n.tier === 6).at(-1);
    return Boolean(notice && notice.players.some((p) => p.coins === e.share));
  }, { share }, STEP_MS), await page.evaluate(() => window.__kn.jackpots.notices));
  rec.step('round 4: the JP6 meter back at its seed (and this round\'s part in JP8 only)', pool(6) === 50_000_000, pool(6));
  await shot(page, rec, 'round-4-jackpot');

  let rows = 1;
  if (VIRTUAL) {
    // ---- Round 5: JP8 on a ticket of the virtual table's — the player holds none.
    const betting5 = await rec.next('in', 'tsu', (d) => phaseOf(d) === 1 && d.gn !== gn4, rec.now() - 5_000, ROUND_MS);
    if (!rec.step('round 5: bets open', betting5)) return false;
    const gn5 = betting5.data.gn;
    const since5 = rec.now();
    const eightBefore = round4.balance;
    await sleep(8_000);
    const asked5 = ask(8);
    if (!rec.step('round 5: the admin\'s JP8 ask stands for the round', asked5.id > 0 && `#${asked5.gn}` === gn5, asked5)) return false;
    const pfe5 = await rec.next('in', 'pfe', (d) => d.gn === gn5, since5, ROUND_MS);
    const names = psql(`SELECT count(*) || ' ' || count(*) FILTER (WHERE s.wallet) FROM game.jackpot_share AS s JOIN game.jackpot_pop AS p ON p.id = s.pop_id WHERE p.game_id = 4158 AND p.gn = ${gn5.slice(1)} AND p.status = 2`);
    rec.step('round 5: popped on the virtual table\'s names alone', /^[1-9]\d* 0$/.test(names), names);
    rec.step('round 5: pfe tells the notice (jpp, JP8), no share of the player\'s (no jpw, no jpn)', pfe5 && String(pfe5.data.jpp ?? '').startsWith('8|') && pfe5.data.jpw === undefined && pfe5.data.jpn === undefined, pfe5?.data);
    rec.step('round 5: the client\'s JP8 notice', await waitFor(page, () => window.__kn.jackpots.notices.some((n) => n.tier === 8 && n.players.length > 0), null, STEP_MS), await page.evaluate(() => window.__kn.jackpots.notices));
    rec.step('round 5: the player\'s money untouched', balanceOf(playerId) === eightBefore, balanceOf(playerId));
    await shot(page, rec, 'round-5-jackpot');
    rows = 2;
  }

  // The history popup: the pops, newest first, the player's own marked.
  const since = rec.now();
  await page.evaluate(() => window.__kn.fire('SHOW_JP_HISTORY_POPUP'));
  const shown = await waitFor(page, (n) => (window.__kn.jackpotHistoryRows() ?? []).length === n, rows, STEP_MS);
  const history = await page.evaluate(() => window.__kn.jackpotHistoryRows());
  const call = rec.calls.find((c) => c.atMs >= since && c.path === '/cc30/jackpothistory/rng');
  rec.step('the jackpot history popup: answered 200, a row a pop, JP6 marked the player\'s',
    shown && call?.status === 200 && history.some((r) => r.gn === gn4 && r.jp6 && !r.jp8 && r.mine) && (!VIRTUAL || history[0].jp8 && !history[0].mine), history);
  await shot(page, rec, 'popup-jackpot-history');
  await page.evaluate(() => window.__kn.closePopups());
  rec.step('the jackpots\' books: every popped share of a real player paid once, by the house', psql('SELECT count(*) FROM game.jackpot_pop AS p WHERE p.game_id IN (4156, 4158) AND p.status = 2 AND EXISTS (SELECT 1 FROM game.jackpot_share AS s WHERE s.pop_id = p.id AND s.wallet) AND (SELECT count(*) FROM ledger.transaction AS t WHERE t.reference_kind = 24 AND t.reference_id = p.id) <> 1') === '0');
  return true;
}

async function main() {
  for (const name of ['BASE_URL', 'E2E_PG']) {
    if (!process.env[name]) {
      console.error(`${name} is not set`);
      process.exit(2);
    }
  }
  const stamp = new Date().toISOString().replace(/[:.]/g, '-');
  const dir = process.env.E2E_ARTIFACTS_DIR ? path.join(process.env.E2E_ARTIFACTS_DIR, 'flow') : path.join('e2e-artifacts', `keno-${stamp}`);
  await fs.mkdir(dir, { recursive: true });
  const rec = new Recorder(dir);
  const suffix = stamp.slice(11, 19).replace(/-/g, '');
  const player = { username: `keno${suffix}`, password: 'secret123', displayName: `kns${suffix}` };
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
    attach(context, page, rec);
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
