// What a page of a Mậu Binh probe gets on top of page-probe.mjs (installed AFTER it, by context.addInitScript): eyes on
// the Binh table view and ears on its functions. Nothing of the client is edited and nothing it does is changed — the
// view's own functions are wrapped from outside, found by the class name the engine registered (BV =
// binh/_restored_scripts/r000/AloneBinhFullScreenGameView.ts; it extends BaseBettingGame, PK =
// poker/_restored_scripts/r000/AlonePokerFullScreenGameView.ts).
// SELF-CONTAINED: it goes to the page by its source.
export function installBinhPageProbe() {
  const ready = () => window.__p6 && window.cc && cc.js && cc.js.getClassByName;
  const start = () => {
    if (!ready()) {
      setTimeout(start, 20);
      return;
    }

    const p6 = window.__p6;
    const cls = (name) => cc.js.getClassByName(name);
    const STATES = ['WAITING', 'PLAYING', 'VIEWING'];
    const view = () => {
      const c = cls('AloneBinhFullScreenGameView');
      const v = c && c._instance;
      return v && v.node && v.node.isValid ? v : null;
    };
    const on = (button) => Boolean(button && button.node && button.node.activeInHierarchy);
    const usable = (button) => on(button) && button.interactable !== false;
    const label = (lb) => (lb && lb.node && lb.node.activeInHierarchy ? lb.string : null);
    const player = (p) => (p ? {
      uid: p.getUID(), ready: Boolean(p._isReady), host: Boolean(p._isHost), done: Boolean(p._mauBinhSoBai), fouled: Boolean(p._binhLung),
      natural: Boolean(p._mauBinh), points: p._totalPoint, scoop: p._pointSapHam, scoopAll: p._pointSapLang, showdown: p._pointSoBinh,
      money: p._money, cards: p._cards ? p._cards.length : 0,
    } : null);

    // The Binh table as a player sees it. hand: the client's own order (its card i is the wire's 12 − i, BV:579-591);
    // wire: the same cards in wire order, what a 603 of them would carry.
    p6.binh = () => {
      const v = view();
      if (!v || !v.root) return null;
      const hand = (v._thisPlayerCards || []).map((c) => (c && c.getCode ? c.getCode() : null));
      return {
        shown: v.root.active, state: STATES[v._state] ?? String(v._state), host: Boolean(v._isHost), incognito: Boolean(v._incognito), bet: v.bet,
        table: v.table && v.table.info ? v.table.info.string : null, remaining: Math.round((v.remainingTime || 0) * 10) / 10,
        layer: Boolean(v.layerXepBai && v.layerXepBai.node && v.layerXepBai.node.active),
        buttons: { ready: on(v.readyBtn), start: on(v.startBtn), done: usable(v.soBaiBtn), again: on(v.xepLaiBtn), declare: usable(v.baoBinhBtn) },
        labels: { chi1: label(v.chi1Lb), chi2: label(v.chi2Lb), chi3: label(v.chi3Lb), text: label(v.lblTextBinh), fouled: Boolean(v.binhLungStateLb && v.binhLungStateLb.node && v.binhLungStateLb.node.active) },
        me: player(v._thisPlayerView), players: (v.players || []).map(player), pending: (v.pendingJoinPlayers || []).length,
        hand, wire: [...hand].reverse(),
      };
    };

    // ---- the view's functions, heard ----
    const note = (entry) => {
      p6.seq += 1;
      entry.seq = p6.seq;
      entry.at = Date.now();
      if (p6.calls.length < 60_000) p6.calls.push(entry);
      return entry;
    };
    const bodyOf = (frame) => {
      let f = frame;
      if (typeof f === 'string') {
        try { f = JSON.parse(f); } catch { return {}; }
      }
      return Array.isArray(f) && f[1] && typeof f[1] === 'object' ? f[1] : {};
    };
    const describe = {
      handleMessage(frame) { const b = bodyOf(frame); return { type: Array.isArray(frame) ? frame[0] : null, cmd: b.cmd ?? null, state: STATES[this._state] }; },
      startGame(cs, lpi) { return { cards: cs ? cs.length : null, dealt: lpi ? lpi.length : null }; },
      finishThisGameBinh(body, resumed) { return { seats: body && body.ps ? body.ps.length : null, resumed: resumed === true, remaining: this.remainingTime }; },
      startBetting(seconds, resumed) { return { seconds, resumed: resumed === true }; },
      countDown(seconds) { return { seconds }; },
      soBaiResponse(uid, r) { return { uid, r: r === undefined ? -1 : r }; },
      xepLaiResponse(uid) { return { uid }; },
      reconnectLastGame(cs, rr) { return { cards: cs ? cs.length : null, rr }; },
      setReadyForPlayer(uid) { return { uid }; },
      setHostPlayer(uid) { return { uid }; },
      showNotification(text) { return { text: String(text) }; },
      showResult(stage) { return { stage }; },
      showResultForChi(chi) { return { chi }; },
    };
    const wrap = (owner, name, labelOf) => {
      const real = owner[name];
      if (typeof real !== 'function' || real.__binh) return typeof real === 'function';
      const heard = function heard() {
        const entry = note({ fn: labelOf, ...(describe[name] ? describe[name].apply(this, arguments) : {}) });
        try {
          return real.apply(this, arguments);
        } catch (error) {
          entry.threw = String(error && error.message ? error.message : error).slice(0, 200);
          throw error;
        } finally {
          if (name === 'handleMessage' && this && this._state !== undefined) entry.stateAfter = STATES[this._state];
        }
      };
      heard.__binh = true;
      owner[name] = heard;
      return true;
    };
    const WANTED = ['handleMessage', 'handleLeaveRoomResponse', 'startGame', 'finishPhatBai', 'finishThisGameBinh', 'handlePendingPlayers',
      'startBetting', 'countDown', 'soBaiResponse', 'xepLaiResponse', 'reconnectLastGame', 'showResultTable', 'setReadyForPlayer',
      'setHostPlayer', 'forceRefresh', 'showNotification', 'onSoBaiClick', 'onXepLaiClick', 'onConfirmBaoBinh', 'showResult', 'showResultForChi'];
    const hook = () => {
      const c = cls('AloneBinhFullScreenGameView');
      if (!c) {
        setTimeout(hook, 25);
        return;
      }
      const missing = WANTED.filter((name) => !wrap(c.prototype, name, `Binh.${name}`));
      p6.hooked.AloneBinhFullScreenGameView = missing.length === 0 ? true : `no ${missing.join(', ')}`;
    };
    hook();

    // ---- for the harness's hands: the nodes a probe taps ----
    p6.binhTarget = (what, arg) => {
      const v = view();
      if (!v) return null;
      if (what === 'ready') return v.readyBtn && v.readyBtn.node;
      if (what === 'start') return v.startBtn && v.startBtn.node;
      if (what === 'done') return v.soBaiBtn && v.soBaiBtn.node;
      if (what === 'again') return v.xepLaiBtn && v.xepLaiBtn.node;
      if (what === 'declare') return v.baoBinhBtn && v.baoBinhBtn.node;
      if (what === 'card') {
        const item = (v._thisPlayerCards || []).find((c) => c && c.getCode && c.getCode() === arg);
        return item ? item.node : null;
      }
      return null;
    };
    p6.binhPoint = (what, arg) => p6.screenPoint(p6.binhTarget(what, arg));
  };
  start();
}
