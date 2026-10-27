// What every page of a Sâm probe gets BEFORE any script of the client runs (context.addInitScript), beside the eyes of
// ../probes/page-probe.mjs (sockets, toasts, the lobby, the table list, real taps): the Sâm table's own. No file of the
// client is edited and nothing the client does is changed:
//   - the table view's functions (SamFullScreenGameView, found by its registered class name) are wrapped FROM OUTSIDE: a
//     wrapper notes the call and its time, then calls the client's function unchanged;
//   - a sampler reads, some 60 times a second, what a player could see at the table — its buttons, the "Báo Sâm" bar,
//     the words under each seat — and keeps every CHANGE with its time.
// Times are the page's Date.now(): the same clock as the stub's wire log (one machine).
// SELF-CONTAINED: it goes to the page by its source.
export function installSamProbe() {
  const sam = { calls: [], samples: [], seq: 0, hooked: {}, sampling: true };
  window.__sam = sam;
  const now = () => Date.now();
  const cls = (name) => (window.cc && cc.js && cc.js.getClassByName ? cc.js.getClassByName(name) : null);
  const STATES = ['WAITING', 'PLAYING', 'VIEWING'];   // Define.ts GameState

  // ---- what the table shows ---------------------------------------------------------------------------------------------
  const seat = (view) => {
    if (!view || !view.node) return null;
    const empty = view.isEmpty();
    const bubble = view.resultText;
    return {
      node: view.node.name, shown: view.node.active, empty, uid: empty ? '' : view.getUID(), x: Math.round(view.node.position.x), y: Math.round(view.node.position.y),
      name: empty ? '' : view.lbl_displayName.string, money: empty ? '' : view.lbl_money.string,
      owner: Boolean(view.spr_host && view.spr_host.node.active), ready: Boolean(view.spr_ready && view.spr_ready.node.active),
      cards: view.cards.length, clock: view.nodeTimer.active,
      words: bubble && bubble.node.active ? bubble.lbl_content.string : null,
      amount: view.result && view.result.active ? view.lbl_addmoney.string : null,
    };
  };
  const instance = () => {
    const c = cls('SamFullScreenGameView');
    const view = c && c.instance;
    return view && view.node && view.node.isValid && view.root ? view : null;
  };
  sam.table = () => {
    const view = instance();
    if (!view) return null;
    const on = (button) => Boolean(button && button.node.activeInHierarchy);
    const bar = view.lbl_countdown;
    return {
      shown: view.root.active, state: STATES[view._state] ?? String(view._state), label: view.lbl_info ? view.lbl_info.string : null,
      seats: view.maxUser, mySit: view.mySit,
      buttons: { ready: on(view.btn_ready), start: on(view.btn_begin), play: on(view.btn_danhbai), pass: on(view.btn_boluot), sam: on(view.btn_sam), noSam: on(view.btn_khongsam) },
      // The bar of the asking: its node's parent is what initUI / stopAllSamCountDown switch (SFS:509, 1373-1376).
      bar: { on: Boolean(bar && bar.node.parent && bar.node.parent.activeInHierarchy), progress: bar ? String(Math.round(bar.progress * 100) / 100) : null },
      declareSeconds: String(view._thoiGianBaoSam), resultSeconds: String(view._timeToFinish), remaining: String(view.remainingTime),
      passes: view.boLuotCount, newTrick: view._isNewTurnRound, onTable: view._lastTurnCards.map((card) => card.getCode()),
      queued: view.pendingMessage.length,
      me: seat(view.my_info), hand: view.my_info ? view.my_info.cards.map((card) => card.getCode()) : [],
      others: view.opponent_info.map(seat),
    };
  };
  let last = '';
  const sample = () => {
    if (!sam.sampling) return;
    let seen;
    try {
      seen = sam.table();
    } catch (error) {
      seen = { error: String(error && error.message ? error.message : error).slice(0, 200) };
    }
    if (seen === null) return;
    const text = JSON.stringify(seen);
    if (text === last) return;
    last = text;
    if (sam.samples.length < 60_000) sam.samples.push({ at: now(), ...seen });
  };
  setInterval(sample, 16);

  // ---- the client's functions, heard -----------------------------------------------------------------------------------
  const frameOf = (frame) => {
    let f = frame;
    if (typeof f === 'string') {
      try { f = JSON.parse(f); } catch { return { raw: String(frame).slice(0, 80) }; }
    }
    if (!Array.isArray(f)) return {};
    const body = f[1] && typeof f[1] === 'object' ? f[1] : null;
    return { type: f[0], cmd: body ? body.cmd ?? null : null, ...(body && body.cmd === 1 ? { mgs: body.mgs } : {}) };
  };
  const uidOf = (view) => (view && view.getUID && !view.isEmpty() ? view.getUID() : null);
  const describe = {
    handleMessage(frame) { return { ...frameOf(frame), ...(this && this._state !== undefined ? { state: STATES[this._state] } : {}) }; },
    startGame(hand, dealt, _, instant) { return { cards: hand ? hand.length : null, dealt: dealt ? dealt.length : null, instantWin: instant === true }; },
    finishPhatBai(instant) { return { instantWin: instant === true, state: STATES[this._state] }; },
    finishThisGame(rows, instant) { return { rows: rows ? rows.length : null, instantWin: instant === true }; },
    baoSamResponse(uid, declared) { return { uid, declared }; },
    setBaoSamState(rows) { return { rows: rows ? rows.length : null }; },
    reconnectLastGame(hand, onTable, seconds) { return { cards: hand ? hand.length : null, onTable: onTable ? onTable.length : null, seconds }; },
    nextTurn(uid) { return { uid }; },
    runActionFinishForPlayer(player, net, wcr, _, lt) { return { uid: uidOf(player), net, wcr, lt }; },
    danhBai(uid, cards, next, mX) { return { uid, cards: cards ? cards.length : null, next, mX }; },
    sendBaoSam(declare) { return { declare: declare === undefined ? true : declare }; },
    showResultText(text) { return { uid: uidOf(this), text }; },
    startCountDown(seconds) { return { uid: uidOf(this), seconds }; },
    showWinFx() { return { uid: uidOf(this), winning: this.winning }; },
    showLoseFx() { return { uid: uidOf(this), winning: this.winning }; },
  };
  const after = {
    handleMessage(entry) { if (this && this._state !== undefined) entry.stateAfter = STATES[this._state]; },
    finishPhatBai(entry) { entry.samButtons = Boolean(this.btn_sam && this.btn_sam.node.active); },
  };
  const note = (entry) => {
    sam.seq += 1;
    entry.seq = sam.seq;
    entry.at = now();
    if (sam.calls.length < 60_000) sam.calls.push(entry);
    return entry;
  };
  const wrap = (owner, name, label) => {
    const real = owner[name];
    if (typeof real !== 'function' || real.__sam) return typeof real === 'function';
    const heard = function heard() {
      let entry = null;
      try {
        entry = note({ fn: label, ...(describe[name] ? describe[name].apply(this, arguments) : {}) });
      } catch (error) {
        entry = note({ fn: label, probeError: String(error && error.message ? error.message : error).slice(0, 120) });
      }
      try {
        return real.apply(this, arguments);
      } catch (error) {
        entry.threw = String(error && error.message ? error.message : error).slice(0, 200);
        throw error;
      } finally {
        try {
          if (after[name]) after[name].call(this, entry);
        } catch {
          // The probe's own reading: never the client's error.
        }
      }
    };
    heard.__sam = true;
    owner[name] = heard;
    return true;
  };
  const HOOKS = {
    SamFullScreenGameView: ['handleMessage', 'startGame', 'finishPhatBai', 'finishThisGame', 'baoSamResponse', 'setBaoSamState', 'reconnectLastGame',
      'nextTurn', 'prepareNewGame', 'runActionFinishForPlayer', 'danhBai', 'sendBaoSam', 'stopAllSamCountDown', 'initUI'],
    GameBaiPlayerView: ['showResultText', 'startCountDown', 'showWinFx', 'showLoseFx'],
  };
  const hook = () => {
    let waiting = 0;
    for (const [name, methods] of Object.entries(HOOKS)) {
      if (sam.hooked[name]) continue;
      const c = cls(name);
      if (!c) {
        waiting += 1;
        continue;
      }
      const missing = methods.filter((method) => !wrap(c.prototype, method, `${name}.${method}`));
      sam.hooked[name] = missing.length === 0 ? true : `no ${missing.join(', ')}`;
    }
    if (waiting > 0) setTimeout(hook, 25);
  };
  hook();

  // ---- for the harness's hands: the Sâm table's nodes a probe taps, by name ------------------------------------------------
  sam.target = (what, arg) => {
    const view = instance();
    if (!view) return null;
    if (what === 'sam') return view.btn_sam.node;
    if (what === 'no-sam') return view.btn_khongsam.node;
    if (what === 'ready') return view.btn_ready.node;
    if (what === 'start') return view.btn_begin.node;
    if (what === 'play') return view.btn_danhbai.node;
    if (what === 'pass') return view.btn_boluot.node;
    if (what === 'card') {
      const item = view.my_info.cards.find((one) => one.getCode() === arg);
      return item ? item.node : null;
    }
    return null;
  };
  sam.point = (what, arg) => window.__p6.screenPoint(sam.target(what, arg));
  sam.since = (seq) => sam.calls.filter((entry) => entry.seq > seq);
}
