// What every page of a probe gets BEFORE any script of the client runs (context.addInitScript): eyes and ears, nothing
// else. No file of the client is edited and nothing the client does is changed:
//   - every WebSocket the page opens is noted — path, when it was asked for, opened, closed, and the close code the page
//     read (the stub knows what it sent; only the page knows what arrived);
//   - the client's own functions are wrapped FROM OUTSIDE (found by their registered class names, as the engine finds
//     them): a wrapper notes the call and its time, then calls the client's function unchanged. This is how a probe
//     knows WHEN the table view took a frame, which view a frame went to, when a countdown started;
//   - a sampler reads, some 60 times a second, what a player could see — the scene, the toast and its opacity, the black
//     transition screen, the loading overlay, the table's buttons and seats — and keeps every CHANGE with its time.
// Times are the page's Date.now(): the same clock as the stub's wire log (one machine).
// SELF-CONTAINED: it goes to the page by its source.
export function installPageProbe() {
  const p6 = { calls: [], sockets: [], samples: [], thrown: [], hooked: {}, seq: 0, sampling: true };
  window.__p6 = p6;
  const now = () => Date.now();
  const cls = (name) => (window.cc && cc.js && cc.js.getClassByName ? cc.js.getClassByName(name) : null);

  // ---- sockets ----------------------------------------------------------------------------------------------------------
  const RealWebSocket = window.WebSocket;
  function NotedWebSocket(url, protocols) {
    const socket = protocols === undefined ? new RealWebSocket(url) : new RealWebSocket(url, protocols);
    const entry = { n: p6.sockets.length + 1, path: new URL(String(url), location.href).pathname, askedAt: now(), openedAt: null,
      closeCalledAt: null, closedAt: null, code: null, wasClean: null };
    p6.sockets.push(entry);
    socket.__p6 = entry;
    socket.addEventListener('open', () => { entry.openedAt = now(); });
    socket.addEventListener('close', (e) => {
      entry.closedAt = now();
      entry.code = e.code;
      entry.wasClean = e.wasClean;
    });
    return socket;
  }
  NotedWebSocket.prototype = RealWebSocket.prototype;
  for (const name of ['CONNECTING', 'OPEN', 'CLOSING', 'CLOSED']) NotedWebSocket[name] = RealWebSocket[name];
  window.WebSocket = NotedWebSocket;
  const realClose = RealWebSocket.prototype.close;
  RealWebSocket.prototype.close = function close() {
    if (this.__p6 && this.__p6.closeCalledAt === null) this.__p6.closeCalledAt = now();
    return realClose.apply(this, arguments);
  };

  // ---- what the page shows ----------------------------------------------------------------------------------------------
  const sceneName = () => {
    const scene = window.cc && cc.director && cc.director.getScene();
    return scene ? scene.name : null;
  };
  // By its registered name: the build's global cc does not carry the class itself.
  const opacityOf = (node) => {
    const o = node && node.getComponent && node.getComponent('cc.UIOpacity');
    return o ? Math.round(o.opacity) : null;
  };
  // The view the client hands a frame to off the lobby scene (BaseFullScreenGameView.ts getCurrentBaseView).
  const currentView = () => {
    const base = cls('BaseFullScreenGameView');
    const scene = window.cc && cc.director && cc.director.getScene();
    const canvas = scene && scene.getChildByName('Canvas');
    const view = base && canvas ? canvas.getComponentInChildren(base) : null;
    return view ? cc.js.getClassName(view) : null;
  };
  const toast = () => {
    const c = cls('NotiView');
    const view = c && c.instance;
    if (!view || !view.bg_transform) return null;
    return { on: view.bg_transform.node.active, opacity: opacityOf(view.node), text: view.message ? view.message.string : null };
  };
  const fade = () => {
    const c = cls('TransitionFadeScreen');
    const view = c && c.instance;
    if (!view || !view.black_screen) return null;
    return { on: view.black_screen.node.active, opacity: Math.round(view.black_screen.opacity) };
  };
  const overlay = () => {
    const c = cls('LoadingView');
    const view = c && c.getInstance && c.getInstance();
    return Boolean(view && view.black_screen && view.black_screen.active);
  };
  const popup = () => {
    const c = cls('CommonPopup');
    const scene = window.cc && cc.director && cc.director.getScene();
    if (!c || !scene) return null;
    const open = scene.getComponentsInChildren(c).find((p) => cc.js.getClassName(p) === 'CommonPopup' && p.IsOpening && p.IsOpening());
    return open && open.lbl_message ? open.lbl_message.string : null;
  };
  const seat = (view) => {
    if (!view || !view.node) return null;
    const empty = view.isEmpty();
    const bubble = view.resultText;
    return {
      shown: view.node.active, empty, uid: empty ? '' : view.getUID(),
      // A seat of an anonymous table hides the name behind bg_igconito_name until the deal (BGPV setUserInfo).
      anonymous: Boolean(view.bg_igconito_name && view.bg_igconito_name.node.active),
      name: empty ? '' : view.lbl_displayName.string, money: empty ? '' : view.lbl_money.string,
      owner: Boolean(view.spr_host && view.spr_host.node.active), ready: Boolean(view.spr_ready && view.spr_ready.node.active),
      cards: view.cards.length, clock: view.nodeTimer.active, progress: Math.round(view.progressBar.progress * 100) / 100,
      bubble: bubble && bubble.node.active ? bubble.lbl_content.string : null,
      amount: view.result && view.result.active ? view.lbl_addmoney.string : null,
    };
  };
  const STATES = ['WAITING', 'PLAYING', 'VIEWING'];   // Define.ts GameState
  p6.table = () => {
    const c = cls('TienLenFullScreenGameView');
    const view = c && c.instance;
    if (!view || !view.node || !view.node.isValid || !view.root) return null;
    const on = (button) => Boolean(button && button.node.activeInHierarchy);
    const options = view.tienLenOptionsPopup;
    return {
      shown: view.root.active, state: STATES[view._state] ?? String(view._state), label: view.lbl_info ? view.lbl_info.string : null,
      seats: view.maxUser, mySit: view.mySit,
      buttons: { ready: on(view.btn_ready), start: on(view.btn_begin), play: on(view.btn_danhbai), pass: on(view.btn_boluot) },
      passes: view.boLuotCount, newTrick: view._isNewTurnRound, onTable: view._lastTurnCards.map((card) => card.getCode()),
      leaveAfterRound: Boolean(options && options.isWillExit), forceKick: view.forceKick, forceQuit: view.forceQuit,
      autoReady: Boolean(options && options.isAutoReady()), queued: view.pendingMessage.length,
      me: seat(view.my_info), hand: view.my_info ? view.my_info.cards.map((card) => card.getCode()) : [],
      others: view.opponent_info.map(seat),
    };
  };
  p6.toast = toast;
  p6.look = () => ({ scene: sceneName(), view: currentView(), toast: toast(), fade: fade(), overlay: overlay(), popup: popup(), hidden: document.hidden,
    paused: Boolean(window.cc && cc.game && cc.game.isPaused && cc.game.isPaused()), table: p6.table() });
  let last = '';
  const sample = () => {
    if (!p6.sampling || !(window.cc && cc.director)) return;
    let seen;
    try {
      seen = p6.look();
    } catch (error) {
      seen = { error: String(error && error.message ? error.message : error).slice(0, 200) };
    }
    const text = JSON.stringify(seen);
    if (text === last) return;
    last = text;
    if (p6.samples.length < 60_000) p6.samples.push({ at: now(), ...seen });
  };
  setInterval(sample, 16);

  // ---- the client's functions, heard -----------------------------------------------------------------------------------
  const note = (entry) => {
    p6.seq += 1;
    entry.seq = p6.seq;
    entry.at = now();
    if (p6.calls.length < 60_000) p6.calls.push(entry);
    return entry;
  };
  // A socket frame as the client's handlers take it: [type, {cmd,…}] or a room answer.
  const frameOf = (frame) => {
    let f = frame;
    if (typeof f === 'string') {
      try { f = JSON.parse(f); } catch { return { raw: String(frame).slice(0, 80) }; }
    }
    if (!Array.isArray(f)) return {};
    const body = f[1] && typeof f[1] === 'object' ? f[1] : null;
    return { type: f[0], cmd: body ? body.cmd ?? null : null, ...(f[0] === 3 || f[0] === 4 ? { ok: f[1], reason: f[4] ?? null, text: f[5] ?? f[4] ?? null } : {}),
      ...(body && body.cmd === 102 ? { mgs: body.mgs } : {}), ...(body && body.cmd === 1 ? { mgs: body.mgs } : {}) };
  };
  const describe = {
    handleMessage(frame) { return { ...frameOf(frame), scene: sceneName(), view: currentView(), ...(this && this.root ? { shown: this.root.active } : {}), ...(this && this._state !== undefined ? { state: STATES[this._state] } : {}) }; },
    handleLobbyMessage(frame) { return { ...frameOf(frame), scene: sceneName() }; },
    handleLeaveRoomResponse(frame) { return { ...frameOf(frame), scene: sceneName(), view: currentView() }; },
    handleJoinRoomResponse(frame) { return { ...frameOf(frame), scene: sceneName(), view: currentView() }; },
    showMessage(text, root) { return { text: String(text), anchored: Boolean(root), scene: sceneName() }; },
    startCountDown(seconds) { return { uid: this.getUID ? this.getUID() : null, seconds }; },
    stopCountDown() { return { uid: this.getUID ? this.getUID() : null }; },
    showResultText(text) { return { uid: this.getUID ? this.getUID() : null, text }; },
    joinRoom(rid, sid) { return { rid, sid }; },
    nextTurn(uid) { return { uid }; },
    setHostPlayer(uid) { return { uid }; },
    setReadyForPlayer(uid) { return { uid }; },
    checkConnection(id, delay) { return { id, delay: delay === undefined ? 5 : delay }; },
    init(url) { return { path: String(url).split('?')[0].replace(/^wss?:\/\/[^/]+/, '') }; },
    fadeIn(_, seconds) { return { seconds }; },
    fadeOut(_, seconds) { return { seconds }; },
    leaveRoom(ask) { return { ask: ask === undefined ? '(default)' : ask, scene: sceneName() }; },
    startGame(hand, first, dealt, _, instant) { return { cards: hand ? hand.length : null, first, dealt: dealt ? dealt.length : null, instantWin: instant === true }; },
  };
  // After the client's function returned: what it left behind, where a probe needs it.
  const after = {
    handleMessage(entry) { if (this && this._state !== undefined) entry.stateAfter = STATES[this._state]; },
    showMessage(entry) { const t = toast(); entry.shown = Boolean(t && t.on && t.text === entry.text); },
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
      } finally {
        try {
          if (after[name]) after[name].call(this, entry);
        } catch {
          // The probe's own reading: never the client's error.
        }
      }
    };
    heard.__p6 = true;
    owner[name] = heard;
    return true;
  };
  const HOOKS = {
    TienLenFullScreenGameView: { proto: ['handleMessage', 'handleLeaveRoomResponse', 'handleBackGameFromInterupt', 'initUI', 'show', 'startGame', 'finishPhatBai',
      'finishThisGame', 'prepareNewGame', 'reconnectLastGame', 'backToTableList', 'leaveRoom', 'forceRefresh', 'nextTurn', 'setHostPlayer', 'setReadyForPlayer',
      'doNewTurn', 'sendReady'] },
    TableViewController: { proto: ['handleMessage', 'handleJoinRoomResponse', 'runScene'] },
    BaseFullScreenGameView: { proto: ['handleLeaveRoomResponse', 'leaveRoom'] },
    LobbyViewController: { proto: ['handleLobbyMessage', 'handleJoinRoomResponse', 'playGame', 'backToPlayGame', 'backToLobby'] },
    NotiView: { proto: ['showMessage', 'hide', 'hideImmediately'] },
    TransitionFadeScreen: { proto: ['fadeIn', 'fadeOut', 'fade', 'transition'] },
    GameBaiPlayerView: { proto: ['startCountDown', 'stopCountDown', 'showResultText'] },
    GamePlayManager: { statics: ['joinRoom', 'leaveRoom', 'connectCardGameLobby', 'forceCardGameSocketReconnect', 'refreshInBackground', 'login', 'lobbySocketLost'] },
    GameNetworkReconnectHandler: { proto: ['socketDropped', 'checkConnection', 'onShowGame'] },
  };
  // A class the engine does not register by name, found as a module of the client's own loader once a registered class
  // of the same bundle is there (asked earlier, the loader would go and fetch the module's name as a URL).
  const MODULES = {
    GameNetworkHandler: { after: 'GamePlayManager', statics: ['init', 'close', 'reconnect'] },
  };
  const hookOne = (name, c, wanted) => {
    const missing = [];
    for (const method of wanted.proto ?? []) if (!wrap(c.prototype, method, `${name}.${method}`)) missing.push(method);
    for (const method of wanted.statics ?? []) if (!wrap(c, method, `${name}.${method}`)) missing.push(method);
    p6.hooked[name] = missing.length === 0 ? true : `no ${missing.join(', ')}`;
  };
  const hook = () => {
    let waiting = 0;
    for (const [name, wanted] of Object.entries(HOOKS)) {
      if (p6.hooked[name]) continue;
      const c = cls(name);
      if (c) hookOne(name, c, wanted);
      else waiting += 1;
    }
    for (const [name, wanted] of Object.entries(MODULES)) {
      if (p6.hooked[name]) continue;
      waiting += 1;
      if (!cls(wanted.after) || !window.System) continue;
      p6.hooked[name] = 'asked';
      window.System.import(`chunks:///_virtual/${name}.ts`).then((module) => {
        if (module && module[name]) hookOne(name, module[name], wanted);
        else p6.hooked[name] = 'no such export';
      }, (error) => { p6.hooked[name] = `not loaded: ${String(error && error.message ? error.message : error).slice(0, 80)}`; });
    }
    if (waiting > 0) setTimeout(hook, 25);
  };
  hook();
  // What a component's onLoad, start, update… threw: the engine catches it and only logs it (cc._throw; e2e/login-flow.mjs
  // watches the same door). A probe that broke the client without anyone seeing would prove nothing.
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

  // ---- a tab hidden and shown ------------------------------------------------------------------------------------------
  // Playwright's Chromium never hides a page (headless or not, measured): the probe makes the page's own document say
  // "hidden" and fires the event the browser fires. The engine's own listener does the rest (EVENT_HIDE, pause). What this
  // does NOT reproduce is the browser slowing a hidden tab's timers down — which could only make a hidden client slower.
  const visibility = (hidden) => {
    Object.defineProperty(document, 'hidden', { configurable: true, get: () => hidden });
    Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => (hidden ? 'hidden' : 'visible') });
    document.dispatchEvent(new Event('visibilitychange'));
    return { hidden: document.hidden, paused: Boolean(window.cc && cc.game && cc.game.isPaused && cc.game.isPaused()) };
  };
  p6.hideTab = () => visibility(true);
  p6.showTab = () => visibility(false);
  // A slower device, roughly: the page's main thread is kept busy for `ms` in every animation frame, so the engine draws
  // fewer frames a second and everything that is WORK takes longer, while what is a TIMER of the client does not move.
  // (Chromium's own CPU throttle — Emulation.setCPUThrottlingRate — took effect in one launch of the browser and not in
  // the next on this machine: measured, not used.)
  let heldMs = 0;
  const hold = () => {
    if (heldMs > 0) {
      const until = performance.now() + heldMs;
      while (performance.now() < until);
    }
    requestAnimationFrame(hold);
  };
  requestAnimationFrame(hold);
  p6.holdFrames = (ms) => { heldMs = ms; };
  // Frames the engine drew so far: the rate a probe's timings were sampled at.
  p6.frames = () => (window.cc && cc.director ? { at: now(), total: cc.director.getTotalFrames() } : null);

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
  // A point of the screen a real tap on this node lands on, in page pixels (e2e/login-flow.mjs screenPoint): the centre of
  // the points of a coarse scan that the node's own hit test takes. Null when none does.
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
  // The nodes a probe taps, by name.
  p6.target = (what, arg) => {
    const table = cls('TienLenFullScreenGameView');
    const view = table && table.instance;
    const list = p6.component('TableListView');
    if (what === 'tile') {
      const tile = p6.components('TableItemView').find((item) => Number(item.bet) === arg);
      return tile ? tile.node : null;
    }
    if (what === 'popup-ok' || what === 'popup-cancel') {
      const c = cls('CommonPopup');
      const scene = window.cc && cc.director && cc.director.getScene();
      const open = c && scene ? scene.getComponentsInChildren(c).find((p) => cc.js.getClassName(p) === 'CommonPopup' && p.IsOpening && p.IsOpening()) : null;
      return open ? (what === 'popup-ok' ? open.btn_ok : open.btn_close).node : null;
    }
    if (what === 'four-seats') return list ? list.tog_4_mode.node : null;
    if (what === 'solo') return list ? list.tog_solo_mode.node : null;
    if (what === 'list-back') return list ? list.btn_trove_in_list_cell.node : null;
    if (!view || !view.node || !view.node.isValid) return null;
    if (what === 'ready') return view.btn_ready.node;
    if (what === 'start') return view.btn_begin.node;
    if (what === 'play') return view.btn_danhbai.node;
    if (what === 'pass') return view.btn_boluot.node;
    if (what === 'menu') return view.btn_exit.node;
    if (what === 'leave') return view.tienLenOptionsPopup.btn_exit.node;
    if (what === 'menu-close') return view.tienLenOptionsPopup.btn_close.node;
    if (what === 'auto-ready') return view.tienLenOptionsPopup.tog_auto_ready.node;
    if (what === 'card') {
      const item = view.my_info.cards.find((one) => one.getCode() === arg);
      return item ? item.node : null;
    }
    return null;
  };
  p6.point = (what, arg) => p6.screenPoint(p6.target(what, arg));
  p6.since = (seq) => p6.calls.filter((entry) => entry.seq > seq);
}

// The probes' own self-test (CLAUDE.md §4: a check never seen failing is decoration). Each mutation makes the client in
// the page behave as a release that CHANGED one recorded behaviour would — from outside, as the probe's ears are put on;
// the probe named for it must then say CHANGED and name that behaviour (node e2e/probes/run.mjs --mutation <name> <probe>).
export const MUTATIONS = {
  'ready-button-lost': 'S1',     // SẴN SÀNG no longer comes up after a 202
  'ping-every-8s': 'S2',         // the ping loop waits 8 s instead of 5
  'toast-1s': 'S4',              // a toast is held for 1 s instead of 2
  'start-stays-up': 'S11',       // BẮT ĐẦU no longer hides itself when it is tapped
};

// SELF-CONTAINED: it goes to the page by its source.
export function installMutation(name) {
  const when = (className, apply) => {
    const timer = setInterval(() => {
      const c = window.cc && cc.js && cc.js.getClassByName && cc.js.getClassByName(className);
      if (!c) return;
      clearInterval(timer);
      apply(c.prototype);
    }, 10);
  };
  if (name === 'ready-button-lost') {
    when('TienLenFullScreenGameView', (proto) => {
      const real = proto.prepareNewGame;
      proto.prepareNewGame = function prepareNewGame() {
        const answer = real.apply(this, arguments);
        this.btn_ready.node.active = false;
        return answer;
      };
    });
  }
  if (name === 'ping-every-8s') {
    when('GameNetworkReconnectHandler', (proto) => {
      const real = proto.checkConnection;
      proto.checkConnection = function checkConnection(id, delay) {
        return real.call(this, id, delay === undefined ? 8 : delay);
      };
    });
  }
  if (name === 'toast-1s') {
    when('NotiView', (proto) => {
      const real = proto.showMessage;
      proto.showMessage = function showMessage(text, root, a, type, scale, offset) {
        return real.call(this, text, root, a, type, scale, offset, 1);
      };
    });
  }
  if (name === 'start-stays-up') {
    // The click hides the button and then sends (TLFS:254): put back right after the send, it never hid.
    when('TienLenFullScreenGameView', (proto) => {
      const real = proto.sendReady;
      proto.sendReady = function sendReady() {
        const answer = real.apply(this, arguments);
        if (this.getIsHost()) this.btn_begin.node.active = true;
        return answer;
      };
    });
  }
}
