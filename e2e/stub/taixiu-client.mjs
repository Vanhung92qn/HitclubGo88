// A MODEL of the web client, for the Tài Xỉu harness's local self-test only (taixiu-self-test.mjs, stub/taixiu-world.mjs).
// It is not the client and proves nothing about it: it is what the harness's author read in the client's code, written
// down so that the harness's own logic — its steps, their order, the step each mutation fails first at — can be run on a
// workstation, with no staging stack. Every piece the harness touches is here under the name the client gives it, and
// each behaviour is cited at the client line it was read from (Client/assets/…/_restored_scripts):
//   TXGV  minigame r001/TaiXiuGameView.ts            TXMH  minigame r002/TaiXiuMessageHandler.ts
//   TXSAV minigame r001/TaiXiuSessionAnalyticsView.ts TXBHV minigame r001/TaiXiuBetHistoryView.ts
//   TXRV  minigame r001/TaiXiuBetRankView.ts          MGNC  minigame r002/MiniGameNodeController.ts
//   MGNH  minigame r003/MiniGameNetworkHandler.ts     NV    base r001/NotiView.ts
//   CP    base r001/CommonPopup.ts                    LVC   lobby r002/LobbyViewController.ts
//   GHN   base r001/GameHTTPNetwork.ts                SU    base r003/StringUtils.ts
// Where the model is wrong about the client, the local self-test is wrong with it; staging is what proves the harness.
// SELF-CONTAINED: it runs in the page's realm, handed over by source. It reaches the world through window.__host alone.
export function clientModel(boot) {
  const host = window.__host;
  const codec = window.__stubCodec;
  const now = () => Date.now();

  // ---- the engine: nodes, labels, buttons, and tweens that sleep with the tab ----------------------------------------
  // cc.UIOpacity: a component of its node, found by getComponent — by its class or its name.
  class UIOpacity {
    constructor(opacity) { this.opacity = opacity; }
  }
  // opacity: null for a node with no UIOpacity; else what the prefab starts it at.
  const mkNode = (active = true, parent = null, opacity = null) => {
    const fade = opacity === null ? null : new UIOpacity(opacity);
    return {
      active,
      parent,
      listeners: {},
      get activeInHierarchy() { return this.active && (this.parent === null || this.parent.activeInHierarchy); },
      getComponent(type) { return type === UIOpacity || type === 'cc.UIOpacity' ? fade : null; },
      on(type, fn) { (this.listeners[type] = this.listeners[type] || []).push(fn); },
      off(type) { delete this.listeners[type]; },
      emit(type, ...args) { for (const fn of [...(this.listeners[type] || [])]) fn(...args); },
    };
  };
  // cc.Label: `string` is an accessor of the class — what the harness's hook on the lobby's balance takes the place of —
  // taking anything and holding a string.
  class Label {
    constructor(text, node) {
      this._string = String(text);
      this.enabled = true;
      this.node = node;
    }
    get string() { return this._string; }
    set string(value) { this._string = value === null || value === undefined ? '' : String(value); }
  }
  const mkLabel = (text = '', holderActive = true) => new Label(text, mkNode(true, mkNode(holderActive)));
  const mkButton = () => ({ node: mkNode(), interactable: true });
  // SU:92-101.
  const formatNumber = (value) => {
    let rest = Math.abs(value);
    let text = '';
    while (rest >= 1e3) {
      const part = rest % 1e3;
      text = ',' + (part < 10 ? '00' + part : part < 100 ? '0' + part : String(part)) + text;
      rest = Math.floor(rest / 1e3);
    }
    return rest + text;
  };
  // SU:55-60.
  const formatMoneyNumber = (amount) => {
    let value = amount;
    let unit = '';
    if (value >= 1e9) { value /= 1e9; unit = 'B'; } else if (value >= 1e6) { value /= 1e6; unit = 'M'; } else if (value >= 1e3) { value /= 1e3; unit = 'K'; }
    return (Math.round(100 * value) / 100) + unit;
  };
  // Tweens run on the engine's clock: paused with the tab (cc.game.pause), they pick up where they stopped.
  const engine = { paused: false, timers: new Set(), last: now() };
  setInterval(() => {
    const at = now();
    const elapsed = at - engine.last;
    engine.last = at;
    if (engine.paused) return;
    for (const timer of [...engine.timers]) {
      if (!engine.timers.has(timer)) continue;
      timer.left -= elapsed;
      if (timer.left <= 0) {
        engine.timers.delete(timer);
        timer.fn(-timer.left);
      }
    }
  }, 10);
  // steps: [[ms, fn], …] one after the other on `target`; what a step overran is taken off the next.
  const sequence = (target, steps, overran = 0) => {
    if (steps.length === 0) return;
    const [[ms, fn], ...rest] = steps;
    engine.timers.add({ target, left: ms - overran, fn(over) { fn(); sequence(target, rest, over); } });
  };
  const stopAll = (target) => {
    for (const timer of [...engine.timers]) if (timer.target === target) engine.timers.delete(timer);
  };
  const shown = { hide: [], show: [] };

  // ---- the scene and its registered classes ---------------------------------------------------------------------------
  const classes = {};
  const components = [];
  const register = (name, cls) => {
    cls.__name = name;
    classes[name] = cls;
    return cls;
  };
  const component = (instance) => {
    components.push(instance);
    return instance;
  };
  window.cc = {
    UIOpacity,
    Label,
    js: { getClassByName: (name) => classes[name] || null, getClassName: (object) => (object && object.constructor && object.constructor.__name) || '' },
    director: { getScene: () => ({ getComponentsInChildren: (cls) => components.filter((c) => c instanceof cls) }) },
    game: {
      isPaused: () => engine.paused,
      // The engine's own hide and show (Game._onHide: EVENT_HIDE, then pause; Game._onShow: EVENT_SHOW, then resume).
      _onHide() { for (const fn of shown.hide) fn(); engine.paused = true; },
      _onShow() { for (const fn of shown.show) fn(); engine.paused = false; },
    },
  };

  // ---- toasts and the overlay ------------------------------------------------------------------------------------------
  const NotiView = register('NotiView', class {
    constructor() {
      this.node = mkNode();
      // base/data/prefabs/persistent.prefab: the label's own words, its background off.
      this.message = mkLabel('ĐANG QUAY');
      this.bg_transform = { node: mkNode(false) };
    }
    // NV:51-93: shown unless it names a window that is closed; on screen 0.2 + 2 + 0.3 s; the words stay in the label.
    showMessage(text, within = null) {
      if (within && !(within.active && within.opacity !== 1)) return;
      this.bg_transform.node.active = true;
      this.message.string = text;
      stopAll(this);
      sequence(this, [[2500, () => { this.bg_transform.node.active = false; }]]);
    }
  });
  NotiView.instance = component(new NotiView());
  const LoadingView = register('LoadingView', class {
    constructor() { this.node = mkNode(); this.black_screen = { active: false }; }
    show() { this.black_screen.active = true; }
    hide() { this.black_screen.active = false; }
  });
  const loading = component(new LoadingView());
  LoadingView.getInstance = () => loading;
  const PopupController = register('PopupController', class { constructor() { this.node = mkNode(); } });
  const popups = component(new PopupController());
  PopupController.getInstance = () => popups;

  // ---- the wire ------------------------------------------------------------------------------------------------------
  const config = { username: null, displayName: null, signature: null, gold: 0 };
  const json = boot.codec === 'json';
  const encode = (frame) => (json ? JSON.stringify(frame) : new Uint8Array(codec.encode(frame)).buffer);
  const decode = (data) => (typeof data === 'string' ? JSON.parse(data) : codec.decode(Array.from(new Uint8Array(data))));
  // A socket of the client (MGNH:39-125, and the lobby's the same way): opened once, logged in on open and again when
  // asked (the same socket), reconnected 0.5–2.5 s after a drop unless the tab sleeps (client patches #3 and #4).
  const mkSocket = (path, zone, onFrame) => {
    const socket = {
      ws: null,
      reconnectOnDrop: false,
      init() {
        if (socket.ws !== null && socket.ws.readyState <= 1) { socket.login(); return; }
        const ws = new WebSocket(boot.wsOrigin + path + '?token=stub');
        socket.ws = ws;
        if (!json) ws.binaryType = 'arraybuffer';
        ws.onopen = () => socket.login();
        ws.onmessage = (e) => onFrame(decode(e.data));
        ws.onclose = () => {
          if (ws !== socket.ws || !socket.reconnectOnDrop) return;
          socket.reconnectOnDrop = false;
          if (engine.paused) return;
          setTimeout(() => { if (socket.ws === ws && !engine.paused && config.signature !== null) { socket.ws = null; socket.init(); } }, 500 + Math.random() * 2000);
        };
      },
      login() { socket.send([1, zone, '', '', { info: JSON.stringify({ username: config.username }), signature: config.signature }]); },
      send(frame) { if (socket.ws !== null && socket.ws.readyState === 1) socket.ws.send(encode(frame)); },
    };
    return socket;
  };
  // LVC:2096-2118, 2160-2180: the login's answer (cmd 100) fills the header through loadUserInfo; a balance (cmd 310,
  // pushed or asked for) goes through handleRefreshMoney. Both write lb_tien — the only two that do.
  const lobbySocket = mkSocket(json ? '/ws/cardgame-json' : '/ws/cardgame', 'Simms', (frame) => {
    if (frame[0] === 1 && frame[1] === true) {
      lobbySocket.reconnectOnDrop = true;
      minigame();
    } else if (frame[0] === 5 && frame[1].cmd === 100) {
      config.gold = frame[1].As.gold;
      LobbyViewController.instance.loadUserInfo();
    } else if (frame[0] === 5 && frame[1].cmd === 310) {
      config.gold = frame[1].As.gold;
      LobbyViewController.instance.handleRefreshMoney(config.gold);
    }
  });
  // GamePlayManager.ts:465-473, 877: CallRefreshMoney asks the lobby socket for the balance (cmd 310).
  const refreshMoney = () => lobbySocket.send([6, 'Simms', 'lobbyPlugin', { cmd: 310 }]);
  const miniSocket = mkSocket(json ? '/ws/minigame-json' : '/ws/minigame', 'MiniGame', (frame) => MiniGameNodeController.instance.handleMiniGameMessage(frame));
  const sendTaiXiu = (body) => miniSocket.send([6, 'MiniGame', 'taixiuPlugin', body]);
  // GHN:159-207: the overlay up, a GET with the access token, the overlay down, then the answer's body.
  const getWithLoading = async (url, done) => {
    loading.show();
    const answer = await host.http('GET', url, null);
    loading.hide();
    if (answer.status >= 200 && answer.status < 400) done(answer.text);
  };

  // ---- the lobby -------------------------------------------------------------------------------------------------------
  const LobbyViewController = register('LobbyViewController', class {
    constructor() {
      this.node = mkNode();
      this.btn_register = mkButton();
      // lobby/data/game.prefab: the header off, its two labels empty.
      this.loggedin_node = mkNode(false);
      this.lb_name = mkLabel('');
      this.lb_tien = mkLabel('');
      this.time = now();
      this.btn_register.node.on('click', () => component(new RegisterPopup()));
      // LVC:547-560: away 2 s or more, a tab that returns logs in again (reloadLoginInfo, then refreshInBackground).
      shown.hide.push(() => { this.time = now(); });
      shown.show.push(() => {
        const away = (now() - this.time) / 1000;
        this.time = now();
        if (away >= 2 && config.signature !== null) this.reloadLoginInfo();
      });
    }
    async reloadLoginInfo() {
      const answer = JSON.parse((await host.http('POST', '/id', { command: 'loginToken', refreshToken: localStorage.getItem('refresh_token') })).text);
      if (answer.status !== 0) return;
      config.signature = answer.data.signature;
      loading.show();
      lobbySocket.login();
    }
    entered(data) {
      config.username = data.info.username;
      config.displayName = data.info.displayName;
      config.signature = data.signature;
      localStorage.setItem('refresh_token', data.refreshToken);
      this.lb_name.string = config.displayName;
      this.loggedin_node.active = true;
      lobbySocket.init();
    }
    // LVC:321-323.
    handleRefreshMoney(gold) { this.lb_tien.string = formatNumber(gold); }
    // LVC:2269-2276.
    loadUserInfo() {
      this.lb_name.string = config.displayName;
      this.lb_tien.string = formatNumber(config.gold);
    }
  });
  const RegisterPopup = register('RegisterPopup', class {
    constructor() {
      this.node = mkNode();
      for (const box of ['edtBox_username', 'edtBox_password', 'edtBox_retype_password', 'edtBox_displayname']) this[box] = { string: '' };
    }
    async registerAcc() {
      const answer = JSON.parse((await host.http('POST', '/id', { command: 'register', username: this.edtBox_username.string,
        password: this.edtBox_password.string, displayName: this.edtBox_displayname.string })).text);
      if (answer.status !== 0) { NotiView.instance.showMessage(answer.data.message); return; }
      this.node.active = false;
      LobbyViewController.instance.entered(answer.data);
    }
  });

  // ---- the minigame panel and its socket's frames (MGNC:829-915) ------------------------------------------------------
  const MiniGameNodeController = register('MiniGameNodeController', class {
    constructor() {
      this.node = mkNode();
      this.btn_game_tai_xiu = mkButton();
      this.btn_game_tai_xiu.node.on('click', () => TaiXiuGameView.instance.show());
    }
    handleMiniGameMessage(frame) {
      if (frame[0] === 1) {
        if (frame[1] !== true) return;
        // MGNC:839: every minigame login subscribes Tài Xỉu, and lifts the overlay a re-login put up.
        sendTaiXiu({ cmd: 1005 });
        miniSocket.reconnectOnDrop = true;
        loading.hide();
      } else if (frame[0] === 5) {
        const cmd = frame[1].cmd;
        // MGNC:892-897: an error is a toast, wherever the player is.
        if (cmd === 1) NotiView.instance.showMessage(frame[1].mgs && frame[1].mgs.length > 0 ? frame[1].mgs : 'Đã có lỗi xảy ra.!');
        else if (cmd >= 1000 && cmd < 1100) handleTaiXiu(frame[1]);
      }
    }
  });
  const minigame = () => {
    if (MiniGameNodeController.instance === undefined) {
      MiniGameNodeController.instance = component(new MiniGameNodeController());
      TaiXiuGameView.instance = component(new TaiXiuGameView());
    }
    miniSocket.init();
  };

  // TXMH:56-146.
  const handleTaiXiu = (a) => {
    const view = TaiXiuGameView.instance;
    if (a.cmd === 1005) {
      view.taiXiuChatView.loadChatHistory(a.cH);
      view.subcribleInfo(a.sid, a.gS, a.rmT / 1e3, a.htr, a.gi, a.tFB / 1e3, a.tFP / 1e3);
    } else if (a.cmd === 1000) {
      view.updateThisPlayerBetting(a.aid, a.eid, a.tB, a.tEB, a.tU, 0);
      refreshMoney();
    } else if (a.cmd === 1003) {
      view.showResult(a.d1, a.d2, a.d3, true, false);
    } else if (a.cmd === 1004) {
      // TXMH:103-118: the player's own numbers only when the frame carries them (G); the matched totals always.
      const own = a.G !== null && a.G !== undefined;
      const of = (value) => (own ? value : 0);
      view.updateResultMoney(of(a.G), of(a.C), of(a.GX), of(a.CX), of(a.ag), of(a.ac), of(a.gR), of(a.cR), of(a.gB), of(a.cB), a.gBB, a.cBB);
    } else if (a.cmd === 1002) {
      view.startNewGame(a.sid);
    } else if (a.cmd === 1007) {
      loading.hide();
      if (!a.ended) {
        if (view.taiXiuSessionAnalyticsView) view.taiXiuSessionAnalyticsView.enableButton();
        view.showNoti('Phiên chưa kết thúc');
        return;
      }
      view.fetchThongKe(a.bs, a.sid, a.d1, a.d2, a.d3, a.st);
    } else if (a.cmd === 1008) {
      view.updateBetInfo(a.gi);
    } else if (a.cmd === 1009) {
      loading.hide();
      view.fetchTXHistory(a.items, a.aid);
    } else if (a.cmd === 1011) {
      view.taiXiuChatView.updateChat([a]);
    }
  };

  // ---- a popup (CP:65-76, 266-280): its root on while shown, its opacity 1 when hidden ---------------------------------
  class Popup {
    constructor() {
      this.node = mkNode();
      this.root = mkNode(false);
      this.uiOpacity = { opacity: 1 };
      this.btn_close = mkButton();
      this.btn_close.node.on('click', () => this.hide());
    }
    IsShowing() { return this.root.active && this.uiOpacity.opacity > 1; }
    show() {
      if (this.root.active && this.uiOpacity.opacity !== 1) return;
      this.root.active = true;
      this.uiOpacity.opacity = 2;
      sequence(this.uiOpacity, [[300, () => { this.uiOpacity.opacity = 255; }]]);
    }
    showImmediately() { this.root.active = true; this.uiOpacity.opacity = 255; }
    hide() { stopAll(this.uiOpacity); this.uiOpacity.opacity = 1; this.root.active = false; }
  }
  // A prefab loaded on first use (TXGV:860-917): there a moment after it was asked for.
  const loadThen = (make, done) => setTimeout(() => done(component(make())), 50);

  // ---- the Tài Xỉu window (TXGV) ---------------------------------------------------------------------------------------
  const TaiXiuGameView = register('TaiXiuGameView', class extends Popup {
    constructor() {
      super();
      const view = this;
      this.main = { get active() { return view.root.active; }, get opacity() { return view.uiOpacity.opacity; } };
      // What the prefab carries before any frame (minigame/data/prefabs/mini_game_node.prefab, read 2026-10-10): a session
      // and totals of its author's day, both seconds labels on, BOTH sides lit, the dice off, the player's own amounts in
      // holders that are off — and the result text ON, faded to 0, with no words. A model that started these "off" or
      // "empty" let the harness take an off node for "nothing shown"; the client's node was on (staging, 2026-10-10).
      const prefab = { lblSession: '#1029083', remainTimeToBetting: '16', remainTimeToStartNew: '30', refundMoney: '', txt_bet_tai_amount: '0', txt_bet_xiu_amount: '0',
        taiPlayersCount: '1607', xiuPlayersCount: '1863', currentTaiMoney: '1,940,477,813', currentXiuMoney: '1,031,809,223' };
      for (const [name, text] of Object.entries(prefab)) this[name] = mkLabel(text);
      this.txt_bet_tai_current_amount = mkLabel('1,000', false);
      this.txt_bet_xiu_current_amount = mkLabel('1,000', false);
      for (const name of ['dice1', 'dice2', 'dice3']) this[name] = { node: mkNode(false), spriteFrame: null };
      this.dice_frames = [1, 2, 3, 4, 5, 6].map((face) => ({ name: 'xx' + face }));
      // Not in the prefab: loaded on the window's first show (TXGV:827-843).
      this.dice_rolling_anim = null;
      for (const name of ['tai_default', 'xiu_default', 'tai_on', 'xiu_on']) this[name] = mkNode(true);
      this.result_node = mkNode(true, null, 0);
      this.bet_panel = mkNode(false);
      // One node in the prefab: the seconds label's own.
      this.remainTimeToStartNewBG = this.remainTimeToStartNew.node;
      for (const name of ['btn_bet_tai', 'btn_bet_xiu', 'btn_bet_ok', 'btn_rank', 'btn_bet_history', 'btn_session_analytics', 'btn_huy', 'btn_all_in']) this[name] = mkButton();
      this.chip_values = [1e3, 1e4, 5e4, 1e5, 5e5, 5e6, 1e7, 5e7];
      this.btn_chips = this.chip_values.map(() => mkButton());
      this.btn_nan = { isChecked: false };
      this._infos = [];
      this._results = [];
      this._aid = 1;
      this._sessionID = '';
      this._playing = false;
      this._inputingMoney = 0;
      this.timeForBetting = 0;
      this.timeForPaying = 0;
      this.betSide = 0;
      this.isShowFirstTime = true;
      this.win_amount = 0;
      this.taiXiuSessionAnalyticsView = null;
      this.taiXiuBetHistoryView = null;
      this.taiXiuBetRankView = null;
      this.taiXiuChatView = {
        edbChat: { string: '' },
        loaded_chat_items: [],
        item(line) { return { txt_name: { string: line.fu }, txt_message: { string: line.fu + ': ' + line.mgs } }; },
        // TXCV:128-165: the history replaces what is shown; a line of 1011 is added; a line written is only sent.
        loadChatHistory(lines) { this.loaded_chat_items = lines.map((line) => this.item(line)); },
        updateChat(lines) { for (const line of lines) this.loaded_chat_items.push(this.item(line)); },
        sendMes() {
          if (this.edbChat.string !== '') sendTaiXiu({ cmd: 1011, mgs: this.edbChat.string });
          this.edbChat.string = '';
        },
      };
      // TXGV:276-358: the side, the chips (they add up), ĐẶT CƯỢC — which sends while the client believes betting is on.
      this.btn_bet_tai.node.on('click', () => { this.betSide = 1; this._inputingMoney = 0; });
      this.btn_bet_xiu.node.on('click', () => { this.betSide = 2; this._inputingMoney = 0; });
      this.btn_chips.forEach((chip, index) => chip.node.on('click', () => { this._inputingMoney += this.chip_values[index]; }));
      this.btn_bet_ok.node.on('click', () => {
        if (!this._playing) { NotiView.instance.showMessage('Phiên mới chưa bắt đầu!', this.main); return; }
        if (this._inputingMoney === 0) { NotiView.instance.showMessage('Vui lòng nhập tiền đặt!', this.main); return; }
        const bet = { cmd: 1000, b: this._inputingMoney, aid: this._aid, sid: this._sessionID, eid: this.betSide === 2 ? 2 : 1 };
        this._inputingMoney = 0;
        sendTaiXiu(bet);
      });
      this.btn_rank.node.on('click', () => this.showRank());
      this.btn_bet_history.node.on('click', () => { loading.show(); sendTaiXiu({ cmd: 1009, L: 500, S: 0, aid: this._aid }); });
      this.btn_session_analytics.node.on('click', () => { loading.show(); sendTaiXiu({ cmd: 1007, sid: +this._sessionID - 1, aid: this._aid }); });
    }

    // TXGV:821-831: the first show subscribes again; the dice's animation is loaded then.
    show() {
      if (this.isShowFirstTime) {
        this.isShowFirstTime = false;
        sendTaiXiu({ cmd: 1005 });
      }
      super.show();
      // Instantiated active, as a prefab is, until a round turns it off.
      if (this.dice_rolling_anim === null) setTimeout(() => { if (this.dice_rolling_anim === null) this.dice_rolling_anim = { node: mkNode(true), play() {} }; }, 100);
    }
    showNoti(text) { NotiView.instance.showMessage(text, this.main); }

    // TXGV:408-419: "waiting" (1) changes nothing but the totals — the labels stay as they were.
    subcribleInfo(sid, phase, remaining, results, info, betting, paying) {
      this.timeForBetting = betting;
      this.timeForPaying = paying;
      this._sessionID = sid;
      stopAll(this);
      this.setCau(results);
      if (phase === 2) this.startNewGame(sid, remaining);
      else if (phase === 3) {
        const last = this._results[this._results.length - 1];
        this.showResult(last.d1, last.d2, last.d3, false, false);
        this.prepareForNewGame(remaining);
        this.lblSession.string = '#' + sid;
      }
      this.updateBetInfo(info);
    }
    // TXGV:626-642: a new list each time.
    setCau(results) { this._results = results.map((r) => ({ d1: r.d1, d2: r.d2, d3: r.d3, sessionID: r.sid })); }
    // TXGV:421-436: the seconds to the next session, one a 0.98 s.
    prepareForNewGame(seconds) {
      stopAll(this);
      this.remainTimeToStartNew.node.active = true;
      this.remainTimeToStartNewBG.active = true;
      let left = Math.floor(seconds);
      const tick = () => {
        this.remainTimeToStartNew.string = String(left);
        left = Math.max(0, left - 1);
      };
      tick();
      sequence(this, Array.from({ length: Math.max(0, Math.floor(seconds)) }, () => [980, tick]));
    }
    // TXGV:438-480: a 1002 (remaining −1) zeroes the labels and toasts; a snapshot counts down from what is left. The
    // countdown stays at "00": the client never stops betting by itself.
    startNewGame(sid, remaining = -1) {
      this.win_amount = 0;
      stopAll(this);
      refreshMoney();
      this._playing = true;
      this._sessionID = sid;
      if (remaining === -1) {
        NotiView.instance.showMessage('Bắt đầu phiên mới.', this.main);
        for (const name of ['taiPlayersCount', 'xiuPlayersCount', 'currentTaiMoney', 'currentXiuMoney']) this[name].string = '0';
      }
      this.remainTimeToBetting.enabled = true;
      this.remainTimeToStartNew.node.active = false;
      this.remainTimeToStartNewBG.active = false;
      this.tai_default.active = true;
      this.xiu_default.active = true;
      this.tai_on.active = false;
      this.xiu_on.active = false;
      this.txt_bet_tai_current_amount.node.parent.active = false;
      this.txt_bet_xiu_current_amount.node.parent.active = false;
      if (this.dice_rolling_anim) this.dice_rolling_anim.node.active = false;
      for (const name of ['dice1', 'dice2', 'dice3']) this[name].node.active = false;
      this.lblSession.string = '#' + sid;
      let left = remaining === -1 ? this.timeForBetting : Math.floor(remaining);
      const ticks = left + 2;
      const tick = () => {
        this.remainTimeToBetting.string = (left < 10 ? '0' : '') + left;
        left = Math.max(0, left - 1);
      };
      tick();
      sequence(this, Array.from({ length: ticks - 1 }, () => [980, tick]));
    }
    // TXGV:507-553: a list of one, replaced; the player's own bet only when it is above 0.
    updateBetInfo(info) {
      const i = info[0];
      const own = { tai: 0, xiu: 0 };
      if (i.b !== null && i.b !== undefined) own[i.b.eid === 1 ? 'tai' : 'xiu'] = i.b.v;
      this._infos = [{ aid: i.aid, totalTaiBeting: i.B.tB, totalXiuBeting: i.S.tB, totalTaiUser: i.B.tU, totalXiuUser: i.S.tU, thisPlayerTaiBet: own.tai, thisPlayerXiuBet: own.xiu }];
      this.updateLabels();
    }
    updateLabels() {
      const i = this._infos[0];
      this.currentTaiMoney.string = formatNumber(i.totalTaiBeting);
      this.currentXiuMoney.string = formatNumber(i.totalXiuBeting);
      if (i.thisPlayerTaiBet > 0) { this.txt_bet_tai_current_amount.node.parent.active = true; this.txt_bet_tai_current_amount.string = formatNumber(i.thisPlayerTaiBet); }
      if (i.thisPlayerXiuBet > 0) { this.txt_bet_xiu_current_amount.node.parent.active = true; this.txt_bet_xiu_current_amount.string = formatNumber(i.thisPlayerXiuBet); }
      this.taiPlayersCount.string = i.totalTaiUser;
      this.xiuPlayersCount.string = i.totalXiuUser;
    }
    // TXGV:559-570: asks the balance, always; told 0 or less it does nothing more — the node and its words stay as they
    // were. Above 0: the node on, at full opacity, "+N" for 0.5 + 4 s; then faded to 1 over 0.3 s, and turned off.
    showResultText(amount) {
      refreshMoney();
      if (amount <= 0) return;
      const fade = this.result_node.getComponent(UIOpacity);
      this.result_node.active = true;
      stopAll(this.result_node);
      this.refundMoney.string = amount > 0 ? '+' + formatNumber(amount) : '';
      fade.opacity = 255;
      sequence(this.result_node, [[boot.resultTextMs, () => { fade.opacity = 1; this.result_node.active = false; }]]);
    }
    // TXGV:572-624: live (animate), the dice roll for the shake and are then revealed — unless "nặn" waits for the bowl;
    // from a snapshot, at once.
    showResult(d1, d2, d3, animate) {
      stopAll(this);
      this._playing = false;
      const showDice = () => {
        this.prepareForNewGame(this.timeForPaying - 3 - 3);
        if (this.dice_rolling_anim) this.dice_rolling_anim.node.active = false;
        [d1, d2, d3].forEach((face, index) => {
          const dice = this['dice' + (index + 1)];
          dice.node.active = true;
          dice.spriteFrame = this.dice_frames.filter((frame) => frame.name === 'xx' + face)[0];
        });
        if (!this._results.some((r) => r.sessionID === this._sessionID)) this._results.push({ d1, d2, d3, sessionID: this._sessionID });
      };
      const reveal = () => {
        const tai = d1 + d2 + d3 > 10;
        this.tai_default.active = !tai;
        this.xiu_default.active = tai;
        this.tai_on.active = tai;
        this.xiu_on.active = !tai;
        this.showResultText(this.win_amount);
        this.win_amount = 0;
      };
      if (!animate) {
        this.remainTimeToBetting.enabled = false;
        showDice();
        reveal();
        return;
      }
      sequence(this, [
        [boot.shakeMs / 2, () => {
          this.remainTimeToBetting.enabled = false;
          for (const name of ['dice1', 'dice2', 'dice3']) this[name].node.active = false;
          if (this.dice_rolling_anim) this.dice_rolling_anim.node.active = true;
        }],
        [boot.shakeMs / 2, () => {
          showDice();
          if (!this.btn_nan.isChecked) reveal();
        }],
      ]);
    }
    // TXGV:667-701, its twelve arguments as TXMH:103-118 hands them over (G, C, GX, CX, ag, ac, gR, cR, gB, cB, gBB, cBB:
    // the gold ones for the gold table, aid 1): the money of a close — betting stops, "Trả Tiền Cân Cửa." always, the
    // refund shown, the win (GX − gR) kept for the reveal, both totals the matched one, the player's own bet what
    // balancing left of it.
    updateResultMoney(G, C, GX, CX, ag, ac, gR, cR, gB, cB, gBB, cBB) {
      this._playing = false;
      this._inputingMoney = 0;
      this.txt_bet_tai_amount.string = '0';
      this.txt_bet_xiu_amount.string = '0';
      NotiView.instance.showMessage('Trả Tiền Cân Cửa.', this.main);
      const gold = this._aid === 1;
      const refund = gold ? gR : cR;
      this.win_amount = gold ? GX - gR : CX - cR;
      this.showResultText(refund);
      for (const i of this._infos) {
        const left = (i.aid === 1 ? gB : cB) - refund;
        const matched = i.aid === 1 ? gBB : cBB;
        this.updateThisPlayerBetting(i.aid, 1, i.thisPlayerTaiBet > 0 ? left : 0, matched, i.totalTaiUser, 0, false);
        this.updateThisPlayerBetting(i.aid, 2, i.thisPlayerXiuBet > 0 ? left : 0, matched, i.totalXiuUser, 0, false);
        if (this.txt_bet_tai_current_amount.node.parent.active) this.txt_bet_tai_current_amount.string = formatNumber(left);
        if (this.txt_bet_xiu_current_amount.node.parent.active) this.txt_bet_xiu_current_amount.string = formatNumber(left);
      }
    }
    // TXGV:792-794: a bet's answer — the toast, the player's own amount, and BOTH totals from the client's own copy.
    updateThisPlayerBetting(aid, side, own, sideTotal, sidePlayers, unused, toast = true) {
      if (own > 0 && toast) NotiView.instance.showMessage('Đặt cược thành công!', this.main);
      for (const i of this._infos) {
        if (i.aid !== aid) continue;
        const label = side === 1 ? this.txt_bet_tai_current_amount : this.txt_bet_xiu_current_amount;
        if (side === 1) { i.thisPlayerTaiBet = own; i.totalTaiBeting = sideTotal; i.totalTaiUser = sidePlayers; } else { i.thisPlayerXiuBet = own; i.totalXiuBeting = sideTotal; i.totalXiuUser = sidePlayers; }
        if (own > 0) { label.node.parent.active = true; label.string = formatNumber(own); }
        this.currentTaiMoney.string = formatNumber(i.totalTaiBeting);
        this.currentXiuMoney.string = formatNumber(i.totalXiuBeting);
      }
    }
    // TXGV:495-501, 895-905: the popup is loaded on its first answer.
    fetchThongKe(bets, sid, d1, d2, d3, openedAt) {
      const showIt = () => this.taiXiuSessionAnalyticsView.showSessionAnalytics(bets, sid, d1, d2, d3, openedAt, this._aid);
      if (this.taiXiuSessionAnalyticsView) showIt();
      else loadThen(() => new TaiXiuSessionAnalyticsView(), (popup) => { this.taiXiuSessionAnalyticsView = popup; showIt(); });
    }
    fetchTXHistory(items, aid) {
      if (this._aid !== aid) return;
      const showIt = () => this.taiXiuBetHistoryView.fetchHistory(items);
      if (this.taiXiuBetHistoryView) showIt();
      else loadThen(() => new TaiXiuBetHistoryView(), (popup) => { this.taiXiuBetHistoryView = popup; showIt(); });
    }
    showRank() {
      if (this.taiXiuBetRankView) this.taiXiuBetRankView.fetchRank();
      else loadThen(() => new TaiXiuBetRankView(), (popup) => { this.taiXiuBetRankView = popup; popup.fetchRank(); });
    }
  });

  // ---- the session detail (TXSAV) ---------------------------------------------------------------------------------------
  const TaiXiuSessionAnalyticsView = register('TaiXiuSessionAnalyticsView', class extends Popup {
    constructor() {
      super();
      const row = () => ({ txt_phien_username: mkLabel(''), txt_phien_datcuoc: mkLabel(''), txt_phien_tralai: mkLabel('') });
      this.tai_item_views = Array.from({ length: 7 }, row);
      this.xiu_item_views = Array.from({ length: 7 }, row);
      this.tai_blink_cmp = { node: mkNode(false) };
      this.xiu_blink_cmp = { node: mkNode(false) };
      this.txt_session = mkLabel('');
      this.txt_sum = mkLabel('');
      this.sprFrame_dices = [1, 2, 3, 4, 5, 6].map((face) => ({ name: 'dice' + face }));
      for (const name of ['spr_d1', 'spr_d2', 'spr_d3']) this[name] = { spriteFrame: null };
      this.btn_prev_session = mkButton();
      this.btn_next_session = mkButton();
      this._thongKeTai = [];
      this._thongKeXiu = [];
      this._sessionID = '';
      // TXSAV:136-161: an arrow locks both, raises the overlay and asks the session beside the one shown.
      const ask = (step) => () => {
        this.btn_prev_session.interactable = false;
        this.btn_next_session.interactable = false;
        loading.show();
        sendTaiXiu({ cmd: 1007, sid: +this._sessionID + step, aid: 1 });
      };
      this.btn_prev_session.node.on('click', ask(-1));
      this.btn_next_session.node.on('click', ask(1));
    }
    enableButton() { this.btn_prev_session.interactable = true; this.btn_next_session.interactable = true; }
    // TXSAV:267-304.
    showSessionAnalytics(bets, sid, d1, d2, d3, openedAt) {
      this.enableButton();
      this._sessionID = sid;
      const total = d1 + d2 + d3;
      this.tai_blink_cmp.node.active = total > 10;
      this.xiu_blink_cmp.node.active = !(total > 10);
      [d1, d2, d3].forEach((face, index) => { this['spr_d' + (index + 1)].spriteFrame = this.sprFrame_dices[face - 1]; });
      this.txt_sum.string = total;
      this.txt_session.string = '#' + sid + ' (' + new Date(openedAt).toISOString().slice(0, 10) + ')';
      const rows = bets.map((b) => ({ refund: b.rf, bet: b.b, displayName: b.dn, side: b.eid }));
      this._thongKeTai = rows.filter((r) => r.side === 1);
      this._thongKeXiu = rows.filter((r) => r.side !== 1);
      for (const [views, list] of [[this.tai_item_views, this._thongKeTai], [this.xiu_item_views, this._thongKeXiu]]) {
        views.forEach((view, index) => {
          const r = list[index];
          view.txt_phien_username.node.active = Boolean(r);
          if (!r) return;
          view.txt_phien_username.string = r.displayName;
          view.txt_phien_datcuoc.string = formatMoneyNumber(r.bet);
          view.txt_phien_tralai.string = formatMoneyNumber(r.refund);
        });
      }
      if (this.root.active) this.showImmediately();
      else this.show();
    }
  });

  // ---- the bet history (TXBHV) -------------------------------------------------------------------------------------------
  const TaiXiuBetHistoryView = register('TaiXiuBetHistoryView', class extends Popup {
    constructor() {
      super();
      this.item_views = Array.from({ length: 6 }, () => ({ txt_phien_title: mkLabel('') }));
      this.btn_prev = mkButton();
      this.btn_next = mkButton();
      this.lbl_page = mkLabel('1');
      this._bets = [];
      this.currentPage = 1;
      this.max_item = 6;
      // TXBHV:61-83: the page count is not rounded — a count that is a multiple of six never reaches its last page.
      this.btn_prev.node.on('click', () => {
        if (this.currentPage - 1 > 0) { this.currentPage -= 1; this.lbl_page.string = this.currentPage; }
        this.showBetHistory(false);
      });
      this.btn_next.node.on('click', () => {
        if (this.currentPage + 1 < this.getPagesCount()) { this.currentPage += 1; this.lbl_page.string = this.currentPage; }
        this.showBetHistory(false);
      });
    }
    getPagesCount() { return this._bets.length / this.max_item + (this._bets.length % this.max_item > 0 ? 1 : 0); }
    fetchHistory(items) {
      this.currentPage = 1;
      this.lbl_page.string = this.currentPage;
      this._bets = items.map((n) => ({ sessionID: n.sid, d1: n.d1, d2: n.d2, d3: n.d3, bet: n.b, refunded: n.rf, received: n.po, eid: n.eid }));
      this.showBetHistory();
    }
    showBetHistory(showIt = true) {
      this.item_views.forEach((view, index) => {
        const bet = this._bets[index + (this.currentPage - 1) * this.max_item];
        view.txt_phien_title.node.active = Boolean(bet);
        if (bet) view.txt_phien_title.string = '#' + bet.sessionID;
      });
      if (showIt) this.show();
    }
  });

  // ---- the ranking (TXRV:36-52) --------------------------------------------------------------------------------------------
  const TaiXiuBetRankView = register('TaiXiuBetRankView', class extends Popup {
    constructor() { super(); this._rank = []; }
    fetchRank() {
      getWithLoading('/gw?command=fetch-mini-game-ranking&gameName=T%C3%A0i%20X%E1%BB%89u', (body) => {
        this._rank = JSON.parse(body).data.topAssets[0].topUsers.map((user, index) => ({ rank: index + 1, displayName: user.displayName, amount: user.total }));
        this.show();
      });
    }
  });

  // ---- the page: the lobby, logged out — or logged in by itself, with the refresh token a reload still holds ------------
  LobbyViewController.instance = component(new LobbyViewController());
  const stored = localStorage.getItem('refresh_token');
  if (stored !== null) {
    host.http('POST', '/id', { command: 'loginToken', refreshToken: stored }).then((answer) => {
      const body = JSON.parse(answer.text);
      if (body.status === 0) LobbyViewController.instance.entered(body.data);
    });
  }
}
