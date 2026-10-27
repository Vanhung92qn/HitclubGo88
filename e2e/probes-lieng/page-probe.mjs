// What every page of a Liêng probe gets BEFORE any script of the client runs (context.addInitScript): eyes and ears,
// nothing else — the same kind of ears as e2e/probes/page-probe.mjs, put on the classes a Liêng table is made of. No file
// of the client is edited and nothing the client does is changed:
//   - every WebSocket the page opens is noted (path, opened, closed, the code the page read);
//   - the client's own functions are wrapped FROM OUTSIDE (found by their registered class names): a wrapper notes the
//     call, its arguments a probe needs and its time, then calls the client's function unchanged;
//   - table() reads the table view's own state: its phase, its buttons, every seat's chips, real money, bet, state and
//     clock, the cards, the pots; bookRoom() / raise() / reveal() the three popups of a buy-in table.
// Times are the page's Date.now(): the same clock as the stub's wire log (one machine).
// SELF-CONTAINED: it goes to the page by its source.
export function installLiengProbe() {
  const p6 = { calls: [], sockets: [], thrown: [], hooked: {}, seq: 0 };
  window.__p6 = p6;
  const now = () => Date.now();
  const cls = (name) => (window.cc && cc.js && cc.js.getClassByName ? cc.js.getClassByName(name) : null);

  // ---- sockets ----------------------------------------------------------------------------------------------------------
  const RealWebSocket = window.WebSocket;
  function NotedWebSocket(url, protocols) {
    const socket = protocols === undefined ? new RealWebSocket(url) : new RealWebSocket(url, protocols);
    const entry = { n: p6.sockets.length + 1, path: new URL(String(url), location.href).pathname, askedAt: now(), openedAt: null, closedAt: null, code: null };
    p6.sockets.push(entry);
    socket.addEventListener('open', () => { entry.openedAt = now(); });
    socket.addEventListener('close', (e) => {
      entry.closedAt = now();
      entry.code = e.code;
    });
    return socket;
  }
  NotedWebSocket.prototype = RealWebSocket.prototype;
  for (const name of ['CONNECTING', 'OPEN', 'CLOSING', 'CLOSED']) NotedWebSocket[name] = RealWebSocket[name];
  window.WebSocket = NotedWebSocket;

  // ---- what the page shows ----------------------------------------------------------------------------------------------
  const sceneName = () => {
    const scene = window.cc && cc.director && cc.director.getScene();
    return scene ? scene.name : null;
  };
  const toast = () => {
    const c = cls('NotiView');
    const view = c && c.instance;
    if (!view || !view.bg_transform) return null;
    return { on: view.bg_transform.node.active, text: view.message ? view.message.string : null };
  };
  const STATES = ['WAITING', 'PLAYING', 'VIEWING'];   // Define.ts GameState
  const tableView = () => {
    const c = cls('AloneLiengFullScreenGameView');
    const view = c && c.getInstance && c.getInstance();
    return view && view.node && view.node.isValid && view.root ? view : null;
  };
  const on = (button) => Boolean(button && button.node && button.node.activeInHierarchy);
  const codes = (items) => (items || []).map((item) => (item && item.getCode ? item.getCode() : null));
  const seatOf = (p) => (p ? {
    uid: p.getUID(), money: p._money, real: p._realMoney, bet: p._currentBet, state: p.getCurrentState ? p.getCurrentState() : null,
    clock: p.nodeTimer_isVisible ? p.nodeTimer_isVisible() : null, host: p._isHost, ready: p._isReady, cards: codes(p._cards), sit: p._seat,
  } : null);
  p6.table = () => {
    const view = tableView();
    if (!view) return null;
    return {
      shown: view.root.active, state: STATES[view._state] ?? String(view._state), bet: view.bet, maxBet: view._currentMaxBet,
      minBuyIn: view.minMoneyBuyIn, maxBuyIn: view.maxMoneyBuyIn, resultSeconds: view._timeToFinish, seated: view._daNgoi, host: view._isHost,
      buttons: { ready: on(view.readyBtn), start: on(view.startBtn), raise: on(view.toBtn), call: on(view.theoBtn), fold: on(view.upBtn), check: on(view.xemBtn),
        topUp: on(view.rutTienBtn), show: on(view.latBtn), showAll: on(view.latTatBtn), allInCall: Boolean(view.theoBtnAllIn && view.theoBtnAllIn.activeInHierarchy) },
      callLabel: view.theoBtnLabel ? view.theoBtnLabel.string : null,
      hand: codes(view._thisPlayerCards), revealed: [...(view._revealedCards || [])],
      me: seatOf(view._thisPlayerView), players: (view.players || []).map(seatOf), pending: (view.pendingJoinPlayers || []).map(seatOf),
      pots: (view._pots || []).map((pot) => ({ id: pot.id, money: pot.money })),
    };
  };
  p6.bookRoom = () => {
    const c = cls('AloneBookRoomView');
    const view = c && c.getInstance && c.getInstance();
    if (!view) return null;
    const slider = view.slider;
    return { open: Boolean(view.IsOpened && view.IsOpened()), ok: view.okLabel ? view.okLabel.string : null, money: view.money ? view.money.string : null,
      min: slider ? slider._min : null, max: slider ? slider._max : null, step: slider ? slider._step : null, choice: slider ? slider.BuyIn : null,
      list: slider ? [...(slider._scrollViewList || [])] : null, auto: Boolean(view.autoBuyIn) };
  };
  p6.raise = () => {
    const c = cls('AlonePokerRaisePopup');
    const view = c && c.getInstance && c.getInstance();
    if (!view) return null;
    return { open: Boolean(view.isVisible && view.isVisible()), limit: view._betLimit, step: view._step, value: view._currentBetMoneyOnSlider };
  };
  p6.reveal = () => {
    const view = tableView();
    const popup = view && view.revealCardPopup;
    if (!popup) return null;
    const holder = view.revealCardPopupCardNode;
    const items = holder ? holder.children.map((node) => node.getComponent('AloneCardItem')).filter(Boolean) : [];
    return { open: Boolean(popup.IsOpened && popup.IsOpened()), cards: codes(items), okEnabled: Boolean(view.revealCardPopupOkBtn && view.revealCardPopupOkBtn.interactable) };
  };
  p6.toast = toast;
  p6.look = () => ({ scene: sceneName(), toast: toast(), table: p6.table() });

  // ---- the client's functions, heard -----------------------------------------------------------------------------------
  const note = (entry) => {
    p6.seq += 1;
    entry.seq = p6.seq;
    entry.at = now();
    if (p6.calls.length < 60_000) p6.calls.push(entry);
    return entry;
  };
  const frameOf = (frame) => {
    let f = frame;
    if (typeof f === 'string') {
      try { f = JSON.parse(f); } catch { return {}; }
    }
    if (!Array.isArray(f)) return {};
    const body = f[1] && typeof f[1] === 'object' ? f[1] : null;
    return { type: f[0], cmd: body ? body.cmd ?? null : null };
  };
  const describe = {
    handleMessage(frame) { return { ...frameOf(frame), scene: sceneName(), ...(this && this._state !== undefined ? { state: STATES[this._state] } : {}) }; },
    handleLeaveRoomResponse(frame) { return { ...frameOf(frame), ok: Array.isArray(frame) ? frame[1] : null, reason: Array.isArray(frame) ? frame[4] : null, text: Array.isArray(frame) ? frame[5] : null }; },
    startCountDown(seconds) { return { uid: this.getUID ? this.getUID() : null, seconds }; },
    stopCountDown() { return { uid: this.getUID ? this.getUID() : null }; },
    nextTurn(uid) { return { uid }; },
    startBetting(seconds, fromSnapshot) { return { seconds, fromSnapshot: fromSnapshot === true }; },
    setReadyForPlayer(uid) { return { uid }; },
    setHostPlayer(uid) { return { uid }; },
    startGame(hand, dealt) { return { cards: hand ? hand.length : null, dealt: dealt ? dealt.length : null }; },
    moneyWithdrawalResponse(uid, m) { return { uid, m }; },
    latBaiResponse(uid, cs) { return { uid, cs: cs ? [...cs] : null }; },
    latBaiLieng(uid) { return { uid }; },
    showBookRoom(seconds, rid, sid, min, max, step) { return { seconds, rid, sid, min, max, step }; },
    showIngame(seconds, min, max, step) { return { seconds, min, max, step }; },
    showMessage(text) { return { text: String(text), scene: sceneName() }; },
    joinRoom(rid, sid) { return { rid, sid }; },
    bookRoom(rid, sid) { return { rid, sid }; },
    playGame(gid) { return { gid }; },
    showTextFx(text, win) { return { uid: this.getUID ? this.getUID() : null, text: String(text), win: win === true }; },
    runWinAction() { return { uid: this.getUID ? this.getUID() : null, winning: this.winning }; },
  };
  const wrap = (owner, name, label) => {
    const real = owner[name];
    if (typeof real !== 'function' || real.__p6) return typeof real === 'function';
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
      }
    };
    heard.__p6 = true;
    owner[name] = heard;
    return true;
  };
  const HOOKS = {
    AloneLiengFullScreenGameView: { proto: ['handleMessage', 'handleLeaveRoomResponse', 'startGame', 'finishPhatBai', 'finishThisGame', 'nextTurn',
      'startBetting', 'setReadyForPlayer', 'setHostPlayer', 'buyIn', 'withdrawMoney', 'moneyWithdrawalResponse', 'reconnectLastGame', 'latBaiLieng',
      'latBaiResponse', 'handlePendingPlayers', 'setBetStateForPlayer', 'forceRefresh', 'reJoinRoom', 'updatePots', 'setPots'] },
    AloneBookRoomView: { proto: ['showBookRoom', 'showIngame', 'ok', 'joinRoom', 'sendBuyIn', 'sendBookRoom', 'cancel'] },
    AlonePokerRaisePopup: { proto: ['setBetsListView', 'bet'] },
    AlonePokerTable: { proto: ['startCountDown', 'stopCountDown'] },
    AlonePokerPlayerView: { proto: ['startCountDown', 'showTextFx', 'runWinAction'] },
    TableViewController: { proto: ['handleMessage'] },
    LobbyViewController: { proto: ['playGame'] },
    NotiView: { proto: ['showMessage'] },
    GamePlayManager: { statics: ['joinRoom', 'bookRoom', 'sendBookRoom', 'leaveRoom', 'connectCardGameLobby'] },
  };
  const hook = () => {
    let waiting = 0;
    for (const [name, wanted] of Object.entries(HOOKS)) {
      if (p6.hooked[name]) continue;
      const c = cls(name);
      if (!c) {
        waiting += 1;
        continue;
      }
      const missing = [];
      for (const method of wanted.proto ?? []) if (!wrap(c.prototype, method, `${name}.${method}`)) missing.push(method);
      for (const method of wanted.statics ?? []) if (!wrap(c, method, `${name}.${method}`)) missing.push(method);
      p6.hooked[name] = missing.length === 0 ? true : `no ${missing.join(', ')}`;
    }
    if (waiting > 0) setTimeout(hook, 25);
  };
  hook();
  const watchThrown = () => {
    if (!(window.cc && typeof cc._throw === 'function')) {
      setTimeout(watchThrown, 50);
      return;
    }
    const thrown = cc._throw;
    cc._throw = function heardThrow(error) {
      if (p6.thrown.length < 50) p6.thrown.push(String((error && error.stack) || error).split('\n').slice(0, 3).join(' | ').slice(0, 400));
      return thrown.apply(this, arguments);
    };
  };
  watchThrown();

  // ---- for the harness's hands ------------------------------------------------------------------------------------------
  p6.cls = cls;
  p6.components = (name) => {
    const c = cls(name);
    const scene = window.cc && cc.director && cc.director.getScene();
    if (!c || !scene) return [];
    return scene.getComponentsInChildren(c).filter((one) => cc.js.getClassName(one) === name && one.node && one.node.activeInHierarchy);
  };
  p6.component = (name) => p6.components(name)[0] || null;
  p6.lobby = () => { const c = cls('LobbyViewController'); return c ? c.instance : null; };
  // A point of the screen a real tap on this node lands on (e2e/probes/page-probe.mjs screenPoint).
  p6.screenPoint = (node) => {
    const ui = node && node.activeInHierarchy && node.getComponent('cc.UITransform');
    const canvas = document.getElementById('GameCanvas');
    if (!ui || !canvas) return null;
    const r = canvas.getBoundingClientRect();
    const dpr = window.devicePixelRatio || 1;
    let hits = 0;
    let sx = 0;
    let sy = 0;
    for (let y = r.top + 2; y < r.bottom; y += 6) {
      for (let x = r.left + 2; x < r.right; x += 6) {
        if (ui.hitTest(new cc.Vec2((x - r.left) * dpr, (r.bottom - y) * dpr))) {
          hits += 1;
          sx += x;
          sy += y;
        }
      }
    }
    return hits === 0 ? null : { x: sx / hits, y: sy / hits };
  };
  // The button of a component whose click calls `handler` (a prefab's ClickEvent), searched under the component's node.
  const buttonCalling = (component, handler) => {
    if (!component || !component.node) return null;
    const buttons = component.node.getComponentsInChildren('cc.Button');
    const found = buttons.find((b) => (b.clickEvents || []).some((e) => e.handler === handler) && b.node.activeInHierarchy);
    return found ? found.node : null;
  };
  p6.target = (what, arg) => {
    const view = tableView();
    if (what === 'row') {
      const item = p6.components('TableItemView').find((one) => (arg === 'create' ? !one.roomID : String(one.roomID) === String(arg)));
      return item ? item.node : null;
    }
    if (what === 'book-ok') {
      const c = cls('AloneBookRoomView');
      return buttonCalling(c && c.getInstance && c.getInstance(), 'ok');
    }
    if (what === 'raise-send') {
      const c = cls('AlonePokerRaisePopup');
      const popup = c && c.getInstance && c.getInstance();
      return popup && popup.send ? popup.send.node : null;
    }
    if (!view) return null;
    const buttons = { ready: view.readyBtn, start: view.startBtn, raise: view.toBtn, call: view.theoBtn, fold: view.upBtn, check: view.xemBtn, topUp: view.rutTienBtn,
      show: view.latBtn, showAll: view.latTatBtn, 'reveal-ok': view.revealCardPopupOkBtn };
    if (buttons[what]) return buttons[what].node;
    if (what === 'reveal-card') {
      const holder = view.revealCardPopupCardNode;
      const node = holder ? holder.children.find((child) => { const item = child.getComponent('AloneCardItem'); return item && item.getCode() === arg; }) : null;
      return node ?? null;
    }
    return null;
  };
  p6.point = (what, arg) => p6.screenPoint(p6.target(what, arg));
  p6.since = (seq) => p6.calls.filter((entry) => entry.seq > seq);
}

// The probes' own self-test (CLAUDE.md §4): each mutation makes the client in the page behave as a release that CHANGED
// one recorded behaviour would — from outside, as the probe's ears are put on; the probe named for it must then say
// CHANGED (node e2e/probes-lieng/run.mjs --mutation <name>).
export const MUTATIONS = {
  'no-auto-buy-in': 'L1',        // a 202 that seats the player with no chips no longer makes the client send 699
  'raise-uncapped': 'L4',        // the raise popup no longer stops at what the other seats could answer
};

// SELF-CONTAINED: it goes to the page by its source.
export function installLiengMutation(name) {
  const when = (className, apply) => {
    const timer = setInterval(() => {
      const c = window.cc && cc.js && cc.js.getClassByName && cc.js.getClassByName(className);
      if (!c) return;
      clearInterval(timer);
      apply(c.prototype);
    }, 10);
  };
  if (name === 'no-auto-buy-in') {
    when('AloneLiengFullScreenGameView', (proto) => {
      proto.buyIn = function buyIn() {};
    });
  }
  if (name === 'raise-uncapped') {
    when('AlonePokerRaisePopup', (proto) => {
      const real = proto.setBetsListView;
      proto.setBetsListView = function setBetsListView(view, onRaise) {
        const answer = real.apply(this, arguments);
        this._betLimit = view._thisPlayerView._money - view._currentMaxBet + view._thisPlayerView._currentBet;
        return answer;
      };
    });
  }
}
