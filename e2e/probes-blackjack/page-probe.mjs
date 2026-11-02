// What every page of a Blackjack probe gets BEFORE any script of the client runs (context.addInitScript): eyes and ears,
// nothing else — the same kind of ears as e2e/probes-poker/page-probe.mjs, put on the classes a Blackjack table is made of. No
// file of the client is edited and nothing the client does is changed.
// SELF-CONTAINED: it goes to the page by its source.
export function installBlackjackProbe() {
  const p6 = { calls: [], sockets: [], thrown: [], hooked: {}, seq: 0 };
  window.__p6 = p6;
  const now = () => Date.now();
  const cls = (name) => (window.cc && cc.js && cc.js.getClassByName ? cc.js.getClassByName(name) : null);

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

  const STATES = ['WAITING', 'PLAYING', 'VIEWING'];                                            // Define.ts GameState
  const GAME = { 1: 'WAITING', 3: 'PREPARING', 4: 'BETTING', 5: 'CHECKING', 6: 'PLAYING', 7: 'FINISHED' };   // BFS:37-42
  const tableView = () => {
    const c = cls('AloneBlackjackFullScreenGameView');
    const view = c && c.getInstance && c.getInstance();
    return view && view.node && view.node.isValid && view.root ? view : null;
  };
  // A tween's hide() disables the renderers and leaves the node active (the turn buttons slide away so, BFS:233, 246): what is up is active and drawn.
  const on = (button) => {
    if (!button || !button.node || !button.node.activeInHierarchy) return false;
    const sprites = button.node.getComponentsInChildren('cc.Sprite');
    return sprites.length === 0 || sprites.some((sprite) => sprite.enabled);
  };
  const codes = (items) => (items || []).map((item) => (item && item.getCode ? item.getCode() : null));
  const gray = (items) => (items || []).some((item) => item && item.node && item.node.getComponent && item.isGray === true);
  const seatOf = (p) => (p ? {
    uid: p.getUID(), money: p._money, bet: p._currentBet, state: p.getCurrentState ? p.getCurrentState() : null, clock: p.nodeTimer_isVisible ? p.nodeTimer_isVisible() : null,
    cards: codes(p._cards), split: codes(p.splitCards), hand1: [...(p._hand_1?.cards ?? [])], hand2: [...(p._hand_2?.cards ?? [])], stood1: p._hand_1?.isStanded === true, stood2: p._hand_2?.isStanded === true,
    current: p._currentHand, bet1: p._hand1Bet, bet2: p._hand2Bet, insured: Boolean(p.iconInsurance && p.iconInsurance.node && p.iconInsurance.node.active), gray: gray(p._cards),
    betLabel: p._currentBetLb ? p._currentBetLb.string : null, sit: p._seat, pairShown: Boolean(p.getBetPairButton && p.getBetPairButton() && p.getBetPairButton().node.active),
    pairTotal: p.getBetPairButton && p.getBetPairButton() ? p.getBetPairButton().totalBet : null, pairTag: p.getBetPairButton && p.getBetPairButton() ? p.getBetPairButton()._tag : null,
    point: p.getPointIndicator && p.getPointIndicator() ? p.getPointIndicator().getPoint() : null,
  } : null);
  p6.table = () => {
    const view = tableView();
    if (!view) return null;
    return {
      shown: view.root.active, game: GAME[view.gameState] ?? String(view.gameState), state: STATES[view._state] ?? String(view._state), bet: view.bet, maxBet: view._maxBet,
      maxBetLabel: view.maxBetLb ? view.maxBetLb.string : null, turnSeconds: view._timeForTurn, lastBet: view._lastBet, coin: view._currentChoosingCoinValue, coins: [...(view._betValues || [])],
      dealer: codes(view._dealerCards), dealerPoint: view.dealerPointIndicator ? view.dealerPointIndicator.getPoint() : null,
      buttons: { hit: on(view.btnHit), stand: on(view.btnStand), double: on(view.btnDoubleDown), split: on(view.btnSplit), surrender: on(view.btnSurrender), insurance: on(view.btnInsurance),
        evenMoney: on(view.btnTakeEvenMoney), rebet: on(view.btnRebet), x2: on(view.btnBetX2), bet: Boolean(view._betBtn && view._betBtn.interactable !== false && view._betBtn.node && view._betBtn.node.activeInHierarchy) },
      checkingBar: Boolean(view.countDownClock && view.countDownClock.node && view.countDownClock.node.parent && view.countDownClock.node.parent.active),
      me: seatOf(view._thisPlayerView), players: (view.players || []).map(seatOf), pending: (view.pendingJoinPlayers || []).map(seatOf),
    };
  };
  const toast = () => {
    const c = cls('NotiView');
    const view = c && c.instance;
    return view && view.bg_transform ? { on: view.bg_transform.node.active, text: view.message ? view.message.string : null } : null;
  };
  p6.toast = toast;
  p6.bookRoom = () => {
    const c = cls('AloneBookRoomView');
    const view = c && c.getInstance && c.getInstance();
    return view ? { open: Boolean(view.IsOpened && view.IsOpened()) } : null;
  };

  const note = (entry) => {
    p6.seq += 1;
    entry.seq = p6.seq;
    entry.at = now();
    if (p6.calls.length < 60_000) p6.calls.push(entry);
    return entry;
  };
  const cmdOf = (frame) => {
    let f = frame;
    if (typeof f === 'string') {
      try { f = JSON.parse(f); } catch { return {}; }
    }
    if (!Array.isArray(f)) return {};
    const body = f[1] && typeof f[1] === 'object' ? f[1] : null;
    return { type: f[0], cmd: body ? body.cmd ?? null : null };
  };
  const describe = {
    handleMessage(frame) { return cmdOf(frame); },
    startBetting(seconds) { return { seconds }; },
    startChecking(seconds) { return { seconds }; },
    nextTurn(uid, seconds) { return { uid, seconds: seconds ?? null }; },
    previousTurn(fP, finishing) { return { uid: fP ? fP.uid ?? null : null, pS: fP ? fP.pS ?? null : null, finishing: finishing === true }; },
    finishThisGameBlackjack(ps, fP) { return { entries: ps ? ps.length : null, fP: fP ? fP.uid ?? null : null }; },
    startDealingCards(ps, finishing) { return { entries: ps ? ps.length : null, finishing: finishing === true }; },
    finishPhatBaiBlackjack(finishing) { return { finishing: finishing === true }; },
    dealCardForDealer(code) { return { code }; },
    payChipsForPlayer(uid, amount) { return { uid, amount }; },
    payChipsForDealer(uid) { return { uid }; },
    showMoneyFxForPlayer(uid, amount) { return { uid, amount }; },
    payBetPairChipsForPlayer(uid, amount, gold) { return { uid, amount, gold }; },
    setMoney(money) { return { uid: this.getUID ? this.getUID() : null, money }; },
    showMessage(text) { return { text: String(text) }; },
    showNotification(text) { return { text: String(text) }; },
    joinRoom(rid, sid) { return { rid, sid }; },
    playGame(gid) { return { gid }; },
    changeHand(uid) { return { uid }; },
    standFirstHand(fP) { return { uid: fP ? fP.uid : null }; },
    splitHand(fP) { return { uid: fP ? fP.uid : null }; },
    buyInsurance(uid, cost, gold) { return { uid, cost, gold }; },
    takeEventMoneyResponse(fP) { return { uid: fP ? fP.uid : null, m: fP ? fP.m : null, mX: fP ? fP.mX : null }; },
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
    AloneBlackjackFullScreenGameView: { proto: ['handleMessage', 'startBetting', 'startChecking', 'startDealingCards', 'finishPhatBaiBlackjack', 'finishThisGameBlackjack', 'nextTurn', 'previousTurn', 'splitHand',
      'standFirstHand', 'changeHand', 'buyInsurance', 'takeEventMoneyResponse', 'payChipsForPlayer', 'payChipsForDealer', 'showMoneyFxForPlayer', 'payBetPairChipsForPlayer', 'dealCardForDealer', 'handlePendingPlayers',
      'withdrawMoney', 'buyIn', 'reJoinRoom', 'reconnectLastGame', 'forceRefresh', 'showNotification'] },
    AloneBlackjackPlayerView: { proto: ['setMoney'] },
    LobbyViewController: { proto: ['playGame'] },
    NotiView: { proto: ['showMessage'] },
    GamePlayManager: { statics: ['joinRoom', 'leaveRoom', 'connectCardGameLobby'] },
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
  // The message manager's handler: what it throws is swallowed by the view's handleMessage (BBG:372-378) — noted first.
  const watchHandler = () => {
    const view = tableView();
    const manager = view && view.messageManager;
    if (manager && typeof manager.handle === 'function' && !manager.handle.__p6) {
      const real = manager.handle;
      const heard = function heardHandle(frame) {
        try {
          return real.apply(this, arguments);
        } catch (error) {
          if (p6.thrown.length < 50) p6.thrown.push(`handle ${JSON.stringify(cmdOf(frame))}: ${String((error && error.stack) || error).split('\n').slice(0, 3).join(' | ').slice(0, 400)}`);
          throw error;
        }
      };
      heard.__p6 = true;
      manager.handle = heard;
      p6.hooked.BlackjackMessage = true;
    }
    setTimeout(watchHandler, 100);
  };
  watchHandler();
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
  p6.target = (what, arg) => {
    const view = tableView();
    if (what === 'row') {
      const item = p6.components('TableItemView').find((one) => String(one.roomID) === String(arg));
      return item ? item.node : null;
    }
    if (!view) return null;
    if (what === 'bet') return view._betBtn ? view._betBtn.node : null;
    if (what === 'coin') {
      const coin = view.coins && view.coins[arg];
      return coin ? (coin.node ?? coin) : null;
    }
    if (what === 'pair') {
      const seat = (view.players || []).find((p) => p.getUID() === arg);
      const pair = seat && seat.getBetPairButton && seat.getBetPairButton();
      if (!pair) return null;
      const button = pair.node.getComponentInChildren('cc.Button');
      return button ? button.node : pair.node;
    }
    const buttons = { hit: view.btnHit, stand: view.btnStand, double: view.btnDoubleDown, split: view.btnSplit, surrender: view.btnSurrender, insurance: view.btnInsurance, evenMoney: view.btnTakeEvenMoney, rebet: view.btnRebet, x2: view.btnBetX2 };
    return buttons[what] ? buttons[what].node : null;
  };
  p6.point = (what, arg) => p6.screenPoint(p6.target(what, arg));
  p6.since = (seq) => p6.calls.filter((entry) => entry.seq > seq);
}
