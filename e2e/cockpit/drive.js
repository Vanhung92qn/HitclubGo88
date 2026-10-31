// The agent's cockpit: the hands and the brains that play a live card table through the REAL web client, injected with
// chrome-devtools MCP (evaluate_script, format "script") as part of dist/cockpit.js — see README.md. It stands on the
// e2e harness's own eyes, which build.mjs puts before it: window.__e2e (login-flow.mjs PAGE_HELPERS), window.__p6
// (probes/page-probe.mjs + probes/binh-page-probe.mjs), window.__tl (tienlen-flow.mjs installTableHands), window.__sam
// (sam-probes/sam-page-probe.mjs) and window.__lg (probes-lieng/page-probe.mjs, renamed from window.__p6).
// A tap goes through the engine's own input path: mouse events on #GameCanvas at a point the node's hit test takes — the
// client's listeners run as for a player (cc.Button clickEvents included). A drag is the same with mouse moves between.
// No credential lives here: login() takes them as arguments, from the owner, at call time.
// Plain script, no imports: it runs in the page.
(function installCockpit() {
  const GAME = Object.freeze({ TIEN_LEN: 1, SAM: 2, MAU_BINH: 4, LIENG: 5, POKER: 6, XI_TO: 7, PHOM: 8 });
  // The games whose list has a row per table and a buy-in popup: the list's rows and the popups are Liêng's (window.__lg).
  const ROW_LISTS = [GAME.LIENG, GAME.POKER, GAME.XI_TO];
  const cls =(name) => (window.cc && cc.js && cc.js.getClassByName ? cc.js.getClassByName(name) : null);
  const instanceOf = (name) => { const c = cls(name); const v = c && (c.instance || c._instance || (c.getInstance && c.getInstance())); return v && v.node && v.node.isValid ? v : null; };
  const on = (button) => Boolean(button && button.node && button.node.activeInHierarchy && button.interactable !== false);
  const FACES = ['A', '2', '3', '4', '5', '6', '7', '8', '9', '10', 'J', 'Q', 'K'];
  const SUITS = ['♠', '♣', '♦', '♥'];

  const d = window.__drive || {};
  window.__drive = d;
  Object.assign(d, {
    GAME,
    sleep: (ms) => new Promise((resolve) => setTimeout(resolve, ms)),
    async until(fn, ms, every = 150) {
      const end = Date.now() + ms;
      while (Date.now() < end) {
        try { const v = fn(); if (v) return v; } catch (error) { /* not there yet */ }
        await d.sleep(every);
      }
      return false;
    },
    // Card code = (face − 1) × 4 + suit, face 1 = A … 13 = K, suit ♠ ♣ ♦ ♥ — every card game of the client.
    name(code) { return code === null || code === undefined || code < 0 ? '?' : FACES[Math.floor(code / 4)] + SUITS[code % 4]; },
    look() {
      const l = window.__p6.look();
      return { scene: l.scene, view: l.view, toast: l.toast && l.toast.on ? l.toast.text : null, popup: l.popup, hidden: l.hidden, paused: l.paused };
    },

    // ---- hands ----------------------------------------------------------------------------------------------------------
    tap(pt) {
      const canvas = document.getElementById('GameCanvas');
      if (!pt || !canvas) return false;
      const base = { clientX: pt.x, clientY: pt.y, screenX: pt.x, screenY: pt.y, bubbles: true, cancelable: true, view: window, button: 0 };
      canvas.dispatchEvent(new MouseEvent('mousedown', { ...base, buttons: 1 }));
      canvas.dispatchEvent(new MouseEvent('mouseup', { ...base, buttons: 0 }));
      return true;
    },
    tapNode(node) { return d.tap(window.__p6.screenPoint(node)); },
    async drag(a, b, steps = 8) {
      const canvas = document.getElementById('GameCanvas');
      if (!a || !b || !canvas) return false;
      const ev = (type, p, buttons) => canvas.dispatchEvent(new MouseEvent(type, { clientX: p.x, clientY: p.y, screenX: p.x, screenY: p.y, bubbles: true, cancelable: true, view: window, button: 0, buttons }));
      ev('mousedown', a, 1);
      await d.sleep(50);
      for (let k = 1; k <= steps; k += 1) { ev('mousemove', { x: a.x + (b.x - a.x) * k / steps, y: a.y + (b.y - a.y) * k / steps }, 1); await d.sleep(25); }
      ev('mouseup', b, 0);
      return true;
    },
    // A point where cards[idx] is the card on top: a later card of a fanned hand is drawn over the earlier ones.
    cardPointAt(cards, idx) {
      const canvas = document.getElementById('GameCanvas');
      if (!canvas || !cards || !cards[idx]) return null;
      const ui = (item) => item.node.getComponent('cc.UITransform');
      const mine = ui(cards[idx]);
      const over = cards.slice(idx + 1).map(ui);
      const r = canvas.getBoundingClientRect();
      const dpr = window.devicePixelRatio || 1;
      let hits = 0; let sx = 0; let sy = 0;
      for (let y = r.top + 2; y < r.bottom; y += 4) {
        for (let x = r.left + 2; x < r.right; x += 4) {
          const p = new cc.Vec2((x - r.left) * dpr, (r.bottom - y) * dpr);
          if (mine.hitTest(p) && !over.some((o) => o.hitTest(p))) { hits += 1; sx += x; sy += y; }
        }
      }
      return hits ? { x: sx / hits, y: sy / hits } : null;
    },
    cardPoint(cards, code) { return d.cardPointAt(cards, (cards || []).findIndex((c) => c && c.getCode && c.getCode() === code)); },

    // ---- login ----------------------------------------------------------------------------------------------------------
    // Through LoginPopup, as e2e/login-flow.mjs signIn does.
    async login(user, pass, ms = 20000) {
      const lobbyReady = () => { try { return window.__e2e.state().lobbyReady; } catch (error) { return false; } };
      if (!(await d.until(lobbyReady, 60000))) return { ok: false, why: 'lobby-not-ready' };
      if (window.__e2e.state().loggedIn) return { ok: true, already: true, name: window.__e2e.state().name };
      const lobby = window.__e2e.lobby();
      lobby.btn_login.node.emit('click', lobby.btn_login);
      if (!(await d.until(() => window.__e2e.component('LoginPopup'), 10000))) return { ok: false, why: 'no-login-popup' };
      const popup = window.__e2e.component('LoginPopup');
      popup.is_logging = false;
      popup.edtBox_username.string = user;
      popup.edtBox_password.string = pass;
      popup.loginAcc();
      const ok = await d.until(() => window.__e2e.state().loggedIn, ms);
      const s = window.__e2e.state();
      return { ok: Boolean(ok), name: s.name, gold: s.gold, toast: window.__e2e.toast() };
    },

    // ---- where the page is, and getting to a table ----------------------------------------------------------------------
    // A seat the table sent out lands on the lobby with the probe's view still the table list's: the lobby's tab being tappable says it too.
    onLobby() { return window.__p6.look().view === 'LobbyViewController' || Boolean(window.__tl.lobbyPoint('tab')); },
    atList() { const l = window.__p6.look(); const list = window.__p6.component('TableListView'); return l.scene === 'scene_tableView' && Boolean(list && list.root && list.root.active) && window.__p6.components('TableItemView').length > 0; },
    listGame() { const list = window.__p6.component('TableListView'); return list ? Number(list.gameID) : null; },
    // The room this page joined last: the probe hears every GamePlayManager.joinRoom(rid, sid).
    currentRoom() { const call = [...(window.__p6.calls || [])].reverse().find((c) => c.fn === 'GamePlayManager.joinRoom'); return call ? call.rid : null; },
    // 🔴 The real leave: GamePlayManager.leaveRoom sends [4,"Simms",roomId], what the options popups' leave ends in. The
    // view's own leaveRoom() of BaseFullScreenGameView only moves the CLIENT back: the server keeps the seat and the lobby's
    // "lr" brings the player back to it.
    leaveTable() {
      if (d.onLobby() || d.atList()) return false;
      const gpm = cls('GamePlayManager');
      if (!gpm || typeof gpm.leaveRoom !== 'function') return false;
      gpm.leaveRoom();
      return true;
    },
    async toLobby() {
      if (d.onLobby()) return true;
      await d.until(() => d.atList(), 10000);
      await d.sleep(1800);                                    // the list's own transition: a tap before it ends is lost
      const list = window.__p6.component('TableListView');
      // Liêng's list keeps its back button outside the list cell (btn_trove); the other games use btn_trove_in_list_cell.
      const back = () => [list && list.btn_trove_in_list_cell, list && list.btn_trove].find((b) => b && b.node && b.node.activeInHierarchy);
      for (let i = 0; i < 3 && !d.onLobby(); i += 1) {
        const b = back();
        if (b) d.tapNode(b.node);
        await d.until(() => d.onLobby(), 7000);
      }
      return d.onLobby();
    },
    // Lobby → GAME BÀI → the game's icon, only once the lobby is still (a tap while it fades hits whatever moves under it);
    // a list of another game is never taken for this one (TableListView.gameID).
    async openGame(gameId, tries = 2) {
      for (let i = 0; i < tries; i += 1) {
        if (!(await d.toLobby())) return { ok: false, why: 'no-lobby', look: d.look() };
        await d.sleep(1500);
        d.tap(window.__tl.lobbyPoint('tab'));
        await d.sleep(1800);
        let icon = window.__tl.lobbyPoint('icon', gameId);
        if (!icon) {
          // Off the screen, at the far end of the strip (Xì Tố): the strip is scrolled there first.
          const item = window.__p6.components('FullScreenGameItemView').find((one) => Number(one.gameID) === gameId);
          let node = item ? item.node : null;
          let strip = null;
          while (node && !(strip = node.getComponent('cc.ScrollView'))) node = node.parent;
          if (strip) { if (strip.horizontal) strip.scrollToRight(0.2); else strip.scrollToBottom(0.2); await d.sleep(900); }
          icon = window.__tl.lobbyPoint('icon', gameId);
        }
        if (!icon) return { ok: false, why: 'no-icon' };
        d.tap(icon);
        await d.until(() => window.__p6.look().scene === 'scene_tableView' && window.__p6.components('TableItemView').length > 0, 15000);
        await d.sleep(800);
        if (d.listGame() === gameId) return { ok: true };
      }
      return { ok: false, why: 'wrong-list', gameID: d.listGame() };
    },
    async sitTile(stake, gameId, ms = 20000) {
      if (d.listGame() !== gameId) return { ok: false, why: 'not-on-the-list', gameID: d.listGame() };
      if (!(await d.until(() => window.__p6.point('tile', stake), 6000))) return { ok: false, why: 'no-tile', stake };
      d.tap(window.__p6.point('tile', stake));
      const ok = await d.until(() => d.game(gameId).seated(), ms);
      return { ok: Boolean(ok), room: d.currentRoom() };
    },
    // Liêng, Poker, Xì Tố: a table's row (315) → the buy-in popup → VÀO BÀN → JoinRoom → 202; the client sends the buy-in (699) itself.
    tableRows(stake) {
      return window.__p6.components('TableItemView').filter((t) => Number(t.bet) === stake && t.roomID).map((t) => {
        const users = t.line_lbl_user && t.line_lbl_user.string ? t.line_lbl_user.string.split('/').map(Number) : [null, null];
        return { room: t.roomID, seated: users[0], seats: users[1] };
      });
    },
    async sitRow(room, gameId = GAME.LIENG, ms = 20000) {
      const pt = window.__lg.point('row', room);
      if (!pt) return { ok: false, why: 'row-not-tappable', room };
      d.tap(pt);
      if (!(await d.until(() => { const b = window.__lg.bookRoom(); return b && b.open; }, 10000))) return { ok: false, why: 'no-buy-in-popup', toast: (window.__lg.toast() || {}).text };
      const offer = window.__lg.bookRoom();
      await d.sleep(700);
      d.tap(window.__lg.point('book-ok'));
      const ok = await d.until(() => d.game(gameId).seated(), ms);
      return { ok: Boolean(ok), room: d.currentRoom(), buyIn: { least: offer.min, most: offer.max, step: offer.step, chosen: offer.choice } };
    },
    // Leave wherever the page sits, open the game's list, sit. opts: { stake } — the games with a row per table also { room }
    // to join a table a first seat opened (its currentRoom()); without it, the first open table of the stake.
    async goTo(gameId, opts = {}) {
      const stake = opts.stake || 100;
      const left = d.leaveTable();
      const opened = await d.openGame(gameId);
      if (!opened.ok) return { ok: false, step: 'list', left, ...opened };
      if (ROW_LISTS.includes(gameId)) {
        // room: a table id, 'occupied' (the table of the stake someone already sits at, not full), or none (an empty one).
        // The list does not refresh by itself: a table opened a moment ago shows only after its btn_reload.
        if (opts.room === 'occupied') {
          const list = window.__p6.component('TableListView');
          if (list && list.btn_reload && list.btn_reload.node.activeInHierarchy) d.tapNode(list.btn_reload.node);
          await d.until(() => d.tableRows(stake).find((r) => r.seated >= 1 && r.seated < r.seats), 10000);
        }
        const rows = d.tableRows(stake);
        const room = opts.room === 'occupied'
          ? (rows.find((r) => r.seated >= 1 && r.seated < r.seats) || {}).room
          : opts.room || (rows.find((r) => r.seated === 0) || {}).room;
        if (!room) return { ok: false, step: 'row', why: opts.room === 'occupied' ? 'no-occupied-table' : 'no-open-table', stake, rows };
        return { left, ...(await d.sitRow(room, gameId)) };
      }
      // Tiến Lên's and Sâm's lists have two sizes: "Bàn Solo" (2 seats) and "Bàn 4/4"; opts.seats picks one.
      if (opts.seats) {
        const list = window.__p6.component('TableListView');
        const toggle = list && (opts.seats === 4 ? list.tog_4_mode : list.tog_solo_mode);
        if (toggle && !toggle.isChecked) { d.tap(window.__p6.point(opts.seats === 4 ? 'four-seats' : 'solo')); await d.sleep(1500); }
      }
      return { left, ...(await d.sitTile(stake, gameId)) };
    },

    // ---- one game's eyes and brain: seated(), playing(), turn(allowStart), status() ------------------------------------
    game(gameId) {
      const g = d.games[gameId];
      if (!g) throw new Error(`no brain for game ${gameId}`);
      return g;
    },
    games: {},

    // ---- autoplay: a game's turn() on a timer, starting at most `rounds` rounds (SẴN SÀNG / BẮT ĐẦU) -------------------
    autoplay(gameId, opts = {}) {
      if (d._auto) { clearInterval(d._auto.timer); d._auto = null; }
      if (gameId === null || gameId === undefined) return 'stopped';
      const { rounds = 1, everyMs = 600, cooldownMs = 1500, players = 0, styles = null } = opts;
      const g = d.game(gameId);
      if (styles) g.styles = styles;
      const auto ={ gameId, roundsLeft: rounds, players, wasPlaying: false, busy: false, last: 0, log: [] };
      auto.timer = setInterval(async () => {
        if (auto.busy || Date.now() - auto.last < cooldownMs) return;
        auto.busy = true;
        try {
          const playing = g.playing();
          if (auto.wasPlaying && !playing) auto.roundsLeft -= 1;
          auto.wasPlaying = playing;
          const r = d.handlePopup() || await g.turn(auto.roundsLeft > 0);
          if (r.acted) { auto.last = Date.now(); auto.log.push({ at: Date.now(), ...r }); }
        } catch (error) {
          auto.log.push({ at: Date.now(), error: String(error && error.message ? error.message : error) });
        }
        auto.busy = false;
      }, everyMs);
      d._auto = auto;
      return 'started';
    },
    log(n = 12) { return d._auto ? d._auto.log.slice(-n) : []; },
    // SẴN SÀNG / BẮT ĐẦU stay on screen until the server answers: one press per 4 s, not one per tick.
    startish() { const now = Date.now(); if (now - (d._startishAt || 0) < 4000) return false; d._startishAt = now; return true; },
    // BẮT ĐẦU waits for autoplay's `players` seats and for every other seat's SẴN SÀNG, so every seat can run autoplay and
    // sit in any order. Pressed earlier, a table of four asks "Có người chơi chưa sẵn sàng, bạn có muốn chơi không?" — a
    // popup that, left open, takes every later tap (and the owner who never answers loses the table).
    mayStart(g) { const need = d._auto ? d._auto.players : 0; return (!need || g.seatedCount() >= need) && g.othersReady(); },
    // A CommonPopup open over the table: the owner's start-without-the-unready question is declined (wait for them);
    // any other popup is acknowledged, so that it does not swallow the taps behind it.
    handlePopup() {
      const text = window.__p6.look().popup;
      if (!text) return null;
      const decline = /chưa sẵn sàng/i.test(text);
      const pt = window.__p6.point(decline ? 'popup-cancel' : 'popup-ok');
      if (!pt) return null;
      d.tap(pt);
      return { acted: true, move: decline ? 'popup-decline' : 'popup-ok', text };
    },
    status(gameId) { return { look: d.look(), ...d.game(gameId).status(), roundsLeft: d._auto ? d._auto.roundsLeft : null, log: d.log() }; },
  });

  // ---- shedding games (Tiến Lên, Sâm): plays of one kind — single, pair, triple, straight — chosen and put down --------
  // rank: 3 = 0 … K = 10, A = 11, 2 = 12. Tiến Lên ranks a card by rank then suit; Sâm by rank only. A straight is three
  // or more consecutive ranks without a 2. A play beats the table's when it is of the same kind and length with a higher
  // top. Bombs (tứ quý, đôi thông chặt heo) are not tried.
  const shedRank = (c) => { const ri = Math.floor(c / 4); return ri >= 2 ? ri - 2 : ri + 11; };
  const shedding = (bySuit) => {
    const key = (c) => (bySuit ? shedRank(c) * 4 + (c % 4) : shedRank(c));
    const kind = (cards) => {
      const top = Math.max(...cards.map(key));
      if (cards.length === 1) return { type: 'single', len: 1, top };
      const ranks = cards.map(shedRank);
      if (ranks.every((r) => r === ranks[0])) return { type: ['', '', 'pair', 'triple', 'quad'][cards.length] || 'other', len: cards.length, top };
      const run = [...new Set(ranks)].sort((a, b) => a - b);
      if (run.length === cards.length && !run.includes(12) && run.every((r, i) => i === 0 || r === run[i - 1] + 1)) return { type: 'straight', len: cards.length, top };
      return { type: 'other', len: cards.length, top };
    };
    const plays = (hand) => {
      const byRank = new Map();
      for (const c of hand) { const r = shedRank(c); if (!byRank.has(r)) byRank.set(r, []); byRank.get(r).push(c); }
      for (const cs of byRank.values()) cs.sort((a, b) => key(a) - key(b));
      const out = [];
      for (const cs of byRank.values()) {
        cs.forEach((c) => out.push([c]));
        if (cs.length >= 2) { out.push(cs.slice(0, 2)); out.push(cs.slice(-2)); }
        if (cs.length >= 3) out.push(cs.slice(0, 3));
      }
      const ranks = [...byRank.keys()].filter((r) => r !== 12).sort((a, b) => a - b);
      for (let i = 0; i < ranks.length; i += 1) {
        const run = [ranks[i]];
        for (let j = i + 1; j < ranks.length && ranks[j] === run[run.length - 1] + 1; j += 1) run.push(ranks[j]);
        for (let len = 3; len <= run.length; len += 1) {
          const low = run.slice(0, len - 1).map((r) => byRank.get(r)[0]);
          const tops = byRank.get(run[len - 1]);
          out.push([...low, tops[0]]);
          if (tops.length > 1) out.push([...low, tops[tops.length - 1]]);
        }
      }
      return out.map((cards) => ({ cards, k: kind(cards) }));
    };
    // Lead: the longest play holding my lowest card when that is a combination; when it would go alone, the longest play
    // without a 2 (more of the multi-card frames get played). Holding 3♠ keeps it in the lead (a table's first round opens
    // with it). Follow: the play of the table's kind and length with the lowest top that is still higher; none → pass.
    const choose = (hand, onTable, mayPass, refused) => {
      const all = plays(hand).filter((p) => !refused.has(p.cards.slice().sort((a, b) => a - b).join(',')));
      if (!mayPass || onTable.length === 0) {
        const longest = (a, b) => b.cards.length - a.cards.length || a.k.top - b.k.top;
        const lowest = hand.slice().sort((a, b) => key(a) - key(b))[0];
        const withLowest = all.filter((p) => p.cards.includes(lowest)).sort(longest);
        if (hand.includes(8) || (withLowest[0] && withLowest[0].cards.length > 1)) return withLowest[0] || null;
        const noTwo = all.filter((p) => !p.cards.some((c) => shedRank(c) === 12)).sort(longest);
        return noTwo[0] || withLowest[0] || all.sort(longest)[0] || null;
      }
      const t = kind(onTable);
      if (!['single', 'pair', 'triple', 'straight'].includes(t.type)) return null;
      return all.filter((p) => p.k.type === t.type && p.k.len === t.len && p.k.top > t.top).sort((a, b) => a.k.top - b.k.top)[0] || null;
    };
    return { key, kind, choose };
  };
  // The choice rules themselves, for a check from the console: __drive._rules.tienLen.choose(hand, onTable, mayPass, new Set()).
  d._rules = { tienLen: shedding(true), sam: shedding(false) };
  // Choose exactly these cards in the view's hand, as a player does (a tap on each), then check what the client holds as
  // chosen — its own tap logic may add or drop cards (it suggests straights and pairs) — and set it right with the cards'
  // own selected(bool) when it differs. What ĐÁNH BÀI sends is my_info.getSelectedCards() (TLFS sendDanhBai).
  const chooseCards = async (view, codes) => {
    const items = view.my_info.cards;
    const picked = () => view.my_info.getSelectedCards().map((c) => c.getCode());
    const same = () => { const p = picked(); return p.length === codes.length && codes.every((c) => p.includes(c)); };
    for (const it of items) if (it.selected && picked().includes(it.getCode()) && !codes.includes(it.getCode())) it.selected(false);
    for (const code of codes) {
      if (picked().includes(code)) continue;
      const pt = d.cardPoint(view.my_info.cards, code);
      if (pt) { d.tap(pt); await d.sleep(180); }
    }
    if (same()) return 'tap';
    items.forEach((it) => { if (it.selected) it.selected(codes.includes(it.getCode())); });
    await d.sleep(150);
    return same() ? 'selected()' : 'failed';
  };
  // One brain for both games: a play refused by the server (the same hand and table seen again on my turn) is remembered
  // for the rest of that turn and not tried again.
  const sheddingBrain = (opts) => {
    const rules = shedding(opts.bySuit);
    return {
      refused: new Set(),
      lastTry: null,
      seated() { const t = opts.table(); return Boolean(t && t.shown && t.me && t.me.name); },
      playing() { const t = opts.table(); return Boolean(t && t.state === 'PLAYING'); },
      seatedCount() { const t = opts.table(); return t ? 1 + t.others.filter((o) => o && !o.empty).length : 0; },
      othersReady() { const t = opts.table(); return Boolean(t) && t.others.filter((o) => o && !o.empty).every((o) => o.ready); },
      async turn(allowStart) {
        const t = opts.table();
        if (!t) return { acted: false, why: 'no-table' };
        if (opts.before) { const r = opts.before(t); if (r) return r; }
        if (t.state !== 'PLAYING') {
          this.refused.clear(); this.lastTry = null;
          if (allowStart && t.buttons.ready && d.startish()) { d.tap(opts.point('ready')); return { acted: true, move: 'ready' }; }
          if (allowStart && t.buttons.start && d.mayStart(this) && d.startish()) { d.tap(opts.point('start')); return { acted: true, move: 'start' }; }
          return { acted: false, why: `waiting:${t.state}` };
        }
        if (!(t.buttons.play || t.buttons.pass)) return { acted: false, why: 'not-my-turn' };
        const onTable = t.onTable || [];
        const seen = `${t.hand.slice().sort((a, b) => a - b).join(',')}|${onTable.join(',')}`;
        if (this.lastTry && this.lastTry.seen === seen) this.refused.add(this.lastTry.play);
        else if (!this.lastTry || this.lastTry.seen.split('|')[1] !== onTable.join(',')) this.refused.clear();
        const pick = rules.choose(t.hand, onTable, t.buttons.pass, this.refused);
        const over = onTable.map(d.name);
        if (!pick) {
          this.lastTry = null;
          if (t.buttons.pass) { d.tap(opts.point('pass')); return { acted: true, move: 'pass', over }; }
          return { acted: false, why: 'nothing-to-lead' };
        }
        const via = await chooseCards(opts.view(), pick.cards);
        await d.sleep(250);
        d.tap(opts.point('play'));
        this.lastTry = { seen, play: pick.cards.slice().sort((a, b) => a - b).join(',') };
        return { acted: true, move: pick.k.type, cards: pick.cards.map(d.name).join(' '), over, via };
      },
      status() {
        const t = opts.table();
        return t ? { state: t.state, label: t.label, hand: t.hand.map(d.name).join(' '), onTable: t.onTable.map(d.name), me: t.me && { money: t.me.money, amount: t.me.amount }, others: t.others.filter((o) => o && !o.empty).map((o) => ({ cards: o.cards, amount: o.amount })) } : { state: null };
      },
    };
  };

  // ---- Tiến Lên (gid 1) ----------------------------------------------------------------------------------------------------
  d.games[GAME.TIEN_LEN] = sheddingBrain({
    bySuit: true,
    table: () => window.__p6.table(),
    point: (what) => window.__p6.point(what),
    view: () => instanceOf('TienLenFullScreenGameView'),
  });

  // ---- Sâm Lốc (gid 2): "Không Sâm" at the asking, then as Tiến Lên with ranks only -------------------------------------
  d.games[GAME.SAM] = sheddingBrain({
    bySuit: false,
    table: () => window.__sam.table(),
    point: (what) => window.__sam.point(what),
    view: () => { const v = instanceOf('SamFullScreenGameView'); return v && v.root ? v : null; },
    before: (t) => (t.buttons.noSam ? (d.tap(window.__sam.point('no-sam')), { acted: true, move: 'no-sam' }) : null),
  });

  // ---- Phỏm (gid 8): draw, lay the best melds in the laying turn, throw the highest deadwood, declare Ù when offered ----
  // AlonePhomFullScreenGameView.ts: onBocBaiClick 852, onHaPhomClick 854 (the chosen cards), onDanhBaiClick 857 (exactly
  // one chosen card), onBaoUClick 858; a card is chosen by a touch on selectCard (its TOUCH_START, PFS:174).
  const phomView = () => instanceOf('AlonePhomFullScreenGameView');
  const face = (c) => Math.floor(c / 4) + 1;
  const meldsBy = (codes, runsFirst) => {
    const left = new Set(codes.filter((c) => c >= 0));
    const melds = [];
    const runs = () => {
      for (let s = 0; s < 4; s += 1) {
        const faces = [...left].filter((c) => c % 4 === s).map(face).sort((a, b) => a - b);
        let run = [];
        const flush = () => { if (run.length >= 3) { const m = run.map((f) => (f - 1) * 4 + s); melds.push(m); m.forEach((c) => left.delete(c)); } run = []; };
        for (const f of faces) { if (run.length && f === run[run.length - 1] + 1) run.push(f); else { flush(); run = [f]; } }
        flush();
      }
    };
    const sets = () => { for (let f = 1; f <= 13; f += 1) { const same = [...left].filter((c) => face(c) === f); if (same.length >= 3) { melds.push(same); same.forEach((c) => left.delete(c)); } } };
    if (runsFirst) { runs(); sets(); } else { sets(); runs(); }
    const deadwood = [...left];
    return { melds, deadwood, points: deadwood.reduce((p, c) => p + face(c), 0) };
  };
  const bestMelds = (codes) => { const a = meldsBy(codes, true); const b = meldsBy(codes, false); return a.points <= b.points ? a : b; };
  d._rules.phomMelds = bestMelds;
  const phomChoose = async (codes) => {
    const v = phomView();
    const chosen = () => (v._choosingCards || []).map((c) => c.getCode());
    const via = [];
    for (const code of codes) {
      if (chosen().includes(code)) continue;
      const pt = d.cardPoint(v._thisPlayerCards, code);
      if (pt) { d.tap(pt); await d.sleep(160); }
      if (chosen().includes(code)) { via.push('tap'); continue; }
      const card = v._thisPlayerCards.find((c) => c.getCode() === code);   // what selectCard's TOUCH_START does
      if (card) { card.node.setPosition(card.node.position.x, card.node.position.y + 20); v._choosingCards.push(card); via.push('direct'); }
    }
    return via;
  };
  const phomClear = () => { const v = phomView(); if (v && v._choosingCards && v._choosingCards.length) v.onBoChonClick(); };
  const phomPress = (name) => { const v = phomView(); const b = v && v[name]; return b && b.node ? d.tapNode(b.node) : false; };
  d.games[GAME.PHOM] = {
    seated() { const v = phomView(); return Boolean(v && v.node.activeInHierarchy); },
    playing() { const v = phomView(); return Boolean(v && v._state === 1); },
    seatedCount() { const v = phomView(); return v ? (v.players || []).filter((p) => p && p.getUID && p.getUID()).length : 0; },
    othersReady() { const v = phomView(); return Boolean(v) && (v.players || []).filter((p) => p && p.getUID && p.getUID() && p !== v._thisPlayerView).every((p) => p._isReady); },
    read() {
      const v = phomView();
      if (!v) return null;
      return { state: v._state, dealing: Boolean(v._dangPhatBai), myTurn: Boolean(v._isThisPlayerTurn), hand: (v._thisPlayerCards || []).map((c) => c.getCode()),
        b: { ready: on(v.readyBtn), start: on(v.startBtn), draw: on(v.bocBaiBtn), eat: on(v.anBaiBtn), lay: on(v.haPhomBtn), send: on(v.guiBaiBtn), discard: on(v.danhBaiBtn), u: on(v.baoUBtn) } };
    },
    async turn(allowStart) {
      const r = this.read();
      if (!r) return { acted: false, why: 'no-table' };
      if (r.state !== 1) {
        if (allowStart && r.b.ready && d.startish()) { phomPress('readyBtn'); return { acted: true, move: 'ready' }; }
        if (allowStart && r.b.start && d.mayStart(this) && d.startish()) { phomPress('startBtn'); return { acted: true, move: 'start' }; }
        return { acted: false, why: `state:${r.state}` };
      }
      if (r.dealing || !r.myTurn) return { acted: false, why: r.dealing ? 'dealing' : 'not-my-turn' };
      if (r.b.u) { phomPress('baoUBtn'); return { acted: true, move: 'u' }; }
      // ĂN: the client shows anBaiBtn only when the last discard completes a meld of this hand (853).
      if (r.b.eat) { phomPress('anBaiBtn'); return { acted: true, move: 'eat' }; }
      if (r.b.draw) { phomPress('bocBaiBtn'); return { acted: true, move: 'draw' }; }
      const best = bestMelds(r.hand);
      if (r.b.lay && best.melds.length) {
        phomClear();
        const via = await phomChoose(best.melds.flat());
        await d.sleep(250);
        phomPress('haPhomBtn');
        return { acted: true, move: 'lay', melds: best.melds.map((m) => m.map(d.name).join(' ')), via };
      }
      if (r.b.discard) {
        const pool = (best.deadwood.length ? best.deadwood : r.hand.filter((c) => c >= 0)).slice().sort((a, b) => face(b) - face(a));
        phomClear();
        const via = await phomChoose([pool[0]]);
        await d.sleep(250);
        phomPress('danhBaiBtn');
        return { acted: true, move: 'discard', card: d.name(pool[0]), via };
      }
      return { acted: false, why: 'no-action', b: r.b };
    },
    status() { const r = this.read(); return r ? { state: r.state, myTurn: r.myTurn, hand: r.hand.map(d.name).join(' '), buttons: r.b } : { state: null }; },
  };

  // ---- Mậu Binh (gid 4): find rows bottom ≥ middle ≥ top, put them in place by DRAGS, then XẾP XONG ---------------------
  // AloneBinhFullScreenGameView.ts: client order 0–2 = the 3-card top row (_chi1), 3–7 = middle (_chi2), 8–12 = the 5-card
  // bottom row (_chi3) (BV:236-240); a card moves by a drag on movingCard onto another card, which the client swaps, then
  // relabels the rows and sends its own update (BV:167-253).
  const binhView = () => instanceOf('AloneBinhFullScreenGameView');
  const pkFace = (c) => { const f = face(c); return f === 1 ? 14 : f; };
  const pkEval = (cards) => {
    const faces = cards.map(pkFace).sort((a, b) => b - a);
    const counts = {};
    faces.forEach((f) => { counts[f] = (counts[f] || 0) + 1; });
    const groups = Object.entries(counts).map(([f, n]) => [n, +f]).sort((a, b) => b[0] - a[0] || b[1] - a[1]);
    if (cards.length === 5) {
      const flush = cards.every((c) => c % 4 === cards[0] % 4);
      const uniq = [...new Set(faces)];
      let high = 0;
      if (uniq.length === 5) { if (uniq[0] - uniq[4] === 4) high = uniq[0]; else if (uniq.join(',') === '14,5,4,3,2') high = 5; }
      if (high && flush) return [8, high];
      if (groups[0][0] === 4) return [7, groups[0][1], groups[1][1]];
      if (groups[0][0] === 3 && groups[1][0] === 2) return [6, groups[0][1], groups[1][1]];
      if (flush) return [5, ...faces];
      if (high) return [4, high];
      if (groups[0][0] === 3) return [3, groups[0][1], ...groups.slice(1).map((g) => g[1])];
      if (groups[0][0] === 2 && groups[1][0] === 2) return [2, groups[0][1], groups[1][1], groups[2][1]];
      if (groups[0][0] === 2) return [1, groups[0][1], ...groups.slice(1).map((g) => g[1])];
      return [0, ...faces];
    }
    if (groups[0][0] === 3) return [3, groups[0][1]];
    if (groups[0][0] === 2) return [1, groups[0][1], groups[1][1]];
    return [0, ...faces];
  };
  const pkCmp = (a, b) => { for (let i = 0; i < Math.max(a.length, b.length); i += 1) { const x = a[i] ?? -1; const y = b[i] ?? -1; if (x !== y) return x - y; } return 0; };
  const combos = (arr, k) => { const out = []; const rec = (s, cur) => { if (cur.length === k) { out.push(cur.slice()); return; } for (let i = s; i < arr.length; i += 1) { cur.push(arr[i]); rec(i + 1, cur); cur.pop(); } }; rec(0, []); return out; };
  const binhPlan = (cards) => {
    const backs = combos(cards, 5).map((c) => ({ c, e: pkEval(c) })).sort((a, b) => pkCmp(b.e, a.e));
    for (const back of backs.slice(0, 60)) {
      const rest = cards.filter((x) => !back.c.includes(x));
      const mids = combos(rest, 5).map((c) => ({ c, e: pkEval(c) })).sort((a, b) => pkCmp(b.e, a.e));
      for (const mid of mids) {
        if (pkCmp(back.e, mid.e) < 0) continue;
        const front = rest.filter((x) => !mid.c.includes(x));
        if (pkCmp(mid.e, pkEval(front)) >= 0) return { back: back.c, middle: mid.c, front };
      }
    }
    return null;
  };
  Object.assign(d._rules, { binhPlan, pkEval, pkCmp });
  const binhArrange = async () => {
    const v = binhView();
    if (!v) return { ok: false, why: 'no-view' };
    const codes = () => v._thisPlayerCards.map((c) => c.getCode());
    const plan = binhPlan(codes());
    if (!plan) return { ok: false, why: 'no-plan' };
    const target = [...plan.front, ...plan.middle, ...plan.back];
    let drags = 0; let misses = 0;
    for (let i = 0; i < 13; i += 1) {
      for (let attempt = 0; attempt < 2; attempt += 1) {
        const cur = codes();
        if (cur[i] === target[i]) break;
        const j = cur.indexOf(target[i]);
        await d.drag(d.cardPointAt(v._thisPlayerCards, j), d.cardPointAt(v._thisPlayerCards, i));
        await d.sleep(320);                                   // the swap tween (0.1 s) and the client's drag lock (0.1 s)
        drags += 1;
        if (codes()[i] !== target[i]) misses += 1;
      }
    }
    return { ok: codes().every((c, i) => c === target[i]), drags, misses, top: plan.front.map(d.name).join(' '), middle: plan.middle.map(d.name).join(' '), bottom: plan.back.map(d.name).join(' ') };
  };
  d.games[GAME.MAU_BINH] = {
    seated() { const b = window.__p6.binh(); return Boolean(b && b.shown); },
    playing() { const b = window.__p6.binh(); return Boolean(b && b.state === 'PLAYING'); },
    seatedCount() { const b = window.__p6.binh(); return b ? (b.players || []).filter(Boolean).length : 0; },
    othersReady() { const b = window.__p6.binh(); return Boolean(b) && (b.players || []).filter((p) => p && (!b.me || p.uid !== b.me.uid)).every((p) => p.ready); },
    async turn(allowStart) {
      const b = window.__p6.binh();
      if (!b) return { acted: false, why: 'no-table' };
      if (b.state !== 'PLAYING') {
        this.arranged = null;
        if (allowStart && b.buttons.ready && d.startish()) { d.tap(window.__p6.binhPoint('ready')); return { acted: true, move: 'ready' }; }
        if (allowStart && b.buttons.start && d.mayStart(this) && d.startish()) { d.tap(window.__p6.binhPoint('start')); return { acted: true, move: 'start' }; }
        return { acted: false, why: `waiting:${b.state}` };
      }
      if (!(b.buttons.done && !(b.me && b.me.done))) return { acted: false, why: 'nothing' };
      const key = b.hand.slice().sort((x, y) => x - y).join(',');
      if (this.arranged !== key) { const r = await binhArrange(); this.arranged = key; return { acted: true, move: 'arrange', ...r }; }
      const labels = window.__p6.binh().labels;
      const rows = [labels.chi1, labels.chi2, labels.chi3];
      // The client writes "Binh Lủng" into a row's label; the probe's binhLungStateLb flag does not always follow.
      if (labels.fouled || rows.some((t) => t && /Lủng/i.test(t))) return { acted: false, why: 'fouled-left-to-the-timer', rows };
      d.tap(window.__p6.binhPoint('done'));
      return { acted: true, move: 'submit', rows };
    },
    status() { const b = window.__p6.binh(); return b ? { state: b.state, table: b.table, remaining: b.remaining, labels: b.labels, hand: b.hand.map(d.name).join(' '), me: b.me && { done: b.me.done, fouled: b.me.fouled, points: b.me.points } } : { state: null }; },
  };

  // ---- Liêng (gid 5): raise once a round (TỐ, the raise popup's own amount), else check, else call; never fold ---------
  d.games[GAME.LIENG] = {
    raised: false,
    seated() { const t = window.__lg.table(); return Boolean(t && t.shown && t.me); },
    playing() { const t = window.__lg.table(); return Boolean(t && t.state === 'PLAYING'); },
    seatedCount() { const t = window.__lg.table(); return t ? (t.players || []).filter(Boolean).length : 0; },
    othersReady() { const t = window.__lg.table(); return Boolean(t) && (t.players || []).filter((p) => p && (!t.me || p.uid !== t.me.uid)).every((p) => p.ready); },
    async turn(allowStart) {
      const t = window.__lg.table();
      if (!t) return { acted: false, why: 'no-table' };
      if (t.state !== 'PLAYING') {
        this.raised = false;
        if (allowStart && t.buttons.ready && d.startish()) { d.tap(window.__lg.point('ready')); return { acted: true, move: 'ready' }; }
        if (allowStart && t.buttons.start && d.mayStart(this) && d.startish()) { d.tap(window.__lg.point('start')); return { acted: true, move: 'start' }; }
        return { acted: false, why: `waiting:${t.state}` };
      }
      if (!this.raised && t.buttons.raise && (t.buttons.check || t.buttons.call)) {
        d.tap(window.__lg.point('raise'));
        const open = await d.until(() => { const r = window.__lg.raise(); return r && r.open; }, 4000);
        this.raised = true;
        if (open) {
          const offer = window.__lg.raise();
          await d.sleep(400);
          d.tap(window.__lg.point('raise-send'));
          return { acted: true, move: 'raise', amount: offer.value, limit: offer.limit, step: offer.step };
        }
      }
      if (t.buttons.check) { d.tap(window.__lg.point('check')); return { acted: true, move: 'check' }; }
      if (t.buttons.call) { d.tap(window.__lg.point('call')); return { acted: true, move: 'call', label: t.callLabel }; }
      return { acted: false, why: 'not-my-turn' };
    },
    status() { const t = window.__lg.table(); return t ? { state: t.state, bet: t.bet, hand: t.hand.map(d.name).join(' '), me: t.me && { chips: t.me.money, bet: t.me.bet }, players: t.players.map((p) => p && { uid: p.uid, chips: p.money, bet: p.bet }), pots: t.pots } : { state: null }; },
  };

  // ---- Poker (gid 6), Xì Tố (gid 7): one family of screens (BaseBettingGame, "BBG"), the raise popup of Liêng --------------
  // A seat plays each round by a style, in turn, so that a few rounds press every button: call (check, else call) · raise
  // (raise once a street by the popup's own amount, then as call) · fold (fold to a bet, check otherwise) · allin (the popup's
  // all, then as call) · idle (touch nothing: the table's clock plays the seat).
  const STATES = ['WAITING', 'PLAYING', 'VIEWING'];           // Define.ts GameState
  const shownCards = (items) => (items || []).filter((item) => item && item.node && item.node.active);
  const codesOf = (items) => (items || []).map((item) => (item && item.getCode ? item.getCode() : null));
  d.thrown = d.thrown || [];
  d.frames = d.frames || [];
  // The message manager swallows what its handler throws (BBG:372-378): noted here, or a frame that broke the screen looks
  // like a slow table. The frames as the client read them are kept too, for the check of what each seat was told.
  const hearFrames = (view) => {
    const manager = view.messageManager;
    if (!manager || typeof manager.handle !== 'function' || manager.handle.__drive) return;
    const real = manager.handle;
    const heard = function heardHandle(frame) {
      try { if (d.frames.length < 20000) d.frames.push({ at: Date.now(), frame: JSON.parse(JSON.stringify(frame)) }); } catch (error) { /* not a plain frame */ }
      try {
        return real.apply(this, arguments);
      } catch (error) {
        d.thrown.push(String((error && error.stack) || error).split('\n').slice(0, 3).join(' | ').slice(0, 400));
        throw error;
      }
    };
    heard.__drive = true;
    manager.handle = heard;
  };
  const bettingBrain = (viewName, before) => {
    const view = () => { const v = instanceOf(viewName); return v && v.root ? v : null; };
    const press = (button) => (button && button.node ? d.tapNode(button.node) : false);
    const seats = (v) => (v.players || []).filter((p) => p && p.getUID && p.getUID());
    return {
      styles: ['call', 'raise', 'fold', 'allin'],
      round: 0,
      wasIn: false,
      raisedAt: null,
      turnSeen: 0,
      style() { return this.styles[this.round % this.styles.length]; },
      seated() { const v = view(); return Boolean(v && v.root.active && v._thisPlayerView); },
      playing() { const v = view(); return Boolean(v && STATES[v._state] === 'PLAYING'); },
      seatedCount() { const v = view(); return v ? seats(v).length : 0; },
      othersReady() { const v = view(); return Boolean(v) && seats(v).filter((p) => p !== v._thisPlayerView).every((p) => p._isReady); },
      read() {
        const v = view();
        if (!v) return null;
        hearFrames(v);
        return { state: STATES[v._state] ?? String(v._state), dealing: Boolean(v._dangPhatBai), bet: v.bet, maxBet: v._currentMaxBet,
          b: { ready: on(v.readyBtn), start: on(v.startBtn), raise: on(v.toBtn), call: on(v.theoBtn), fold: on(v.upBtn), check: on(v.xemBtn) },
          street: shownCards(v._thisPlayerCards).length + shownCards(v._communityCards).length };
      },
      async turn(allowStart) {
        const v = view();
        const r = this.read();
        if (!r) return { acted: false, why: 'no-table' };
        const offer = window.__lg.bookRoom();
        if (offer && offer.open) { d.tap(window.__lg.point('book-ok')); return { acted: true, move: 'buy-in', chosen: offer.choice, least: offer.min, most: offer.max }; }
        if (r.state !== 'PLAYING') {
          if (this.wasIn) { this.wasIn = false; this.round += 1; this.raisedAt = null; }
          if (allowStart && r.b.ready && d.startish()) { press(v.readyBtn); return { acted: true, move: 'ready' }; }
          if (allowStart && r.b.start && d.mayStart(this) && d.startish()) { press(v.startBtn); return { acted: true, move: 'start' }; }
          return { acted: false, why: `waiting:${r.state}` };
        }
        this.wasIn = true;
        const style = this.style();
        if (style === 'idle') return { acted: false, why: 'idle' };
        if (before) { const done = before(v, this); if (done) return done; }
        if (!(r.b.raise || r.b.call || r.b.check || r.b.fold)) { this.turnSeen = 0; return { acted: false, why: 'not-my-turn' }; }
        // A seat that answers the moment its deal ends can beat another seat's deal animation: that client's finishPhatBai then
        // replays the first turn over the next one and hides the next seat's buttons (BBG:1250, 2250) — the machine plays that
        // seat. No person is that fast; a seat here waits as one.
        if (!this.turnSeen) this.turnSeen = Date.now();
        if (Date.now() - this.turnSeen < 1500) return { acted: false, why: 'thinking' };
        this.turnSeen = 0;
        if (r.b.raise && (style === 'allin' || style === 'raise') && this.raisedAt !== r.street) {
          press(v.toBtn);
          this.raisedAt = r.street;
          if (await d.until(() => { const p = window.__lg.raise(); return p && p.open; }, 4000)) {
            const popup = cls('AlonePokerRaisePopup').getInstance();
            const halfway = window.__lg.raise();
            // Every notch the slider can stop at, for the check of Xì Tố's ceiling (VA-CLIENT #13).
            const notches = [...new Set(Array.from({ length: 101 }, (_, at) => popup.getBetMoneyOnSliderWith(at)))].filter((m) => m > 0);
            if (style === 'allin') popup.all();
            const sent = window.__lg.raise();
            // A tap while the popup still opens is lost: the popup closes when it took one, and is tapped again until then.
            let taps = 0;
            for (; taps < 3 && window.__lg.raise().open; taps += 1) {
              await d.sleep(700);
              d.tap(window.__lg.point('raise-send'));
              await d.until(() => !window.__lg.raise().open, 1500);
            }
            return { acted: true, style, move: 'raise', amount: sent.value, halfway: halfway.value, limit: sent.limit, step: sent.step, street: r.street, taps, closed: !window.__lg.raise().open, notches: notches.length > 8 ? [...notches.slice(0, 2), `…${notches.length}…`, ...notches.slice(-3)] : notches };
          }
        }
        if (style === 'fold' && r.b.fold && !r.b.check) { press(v.upBtn); return { acted: true, style, move: 'fold', street: r.street }; }
        if (r.b.check) { press(v.xemBtn); return { acted: true, style, move: 'check', street: r.street }; }
        if (r.b.call) { press(v.theoBtn); return { acted: true, style, move: 'call', street: r.street }; }
        return { acted: false, why: 'no-button', b: r.b };
      },
      status() {
        const v = view();
        const r = this.read();
        if (!r) return { state: null };
        const me = v._thisPlayerView;
        return { ...r, style: this.style(), round: this.round, hand: codesOf(v._thisPlayerCards).map(d.name).join(' '), board: codesOf(shownCards(v._communityCards)).map(d.name).join(' '),
          me: me && { uid: me.getUID(), chips: me._money, inWallet: me._realMoney, bet: me._currentBet, st: me.getCurrentState() },
          players: seats(v).map((p) => ({ uid: p.getUID(), chips: p._money, bet: p._currentBet, st: p.getCurrentState(), ready: p._isReady, host: p._isHost })),
          pots: (v._pots || []).map((pot) => ({ id: pot.id, money: pot.money })), thrown: d.thrown.length, frames: d.frames.length };
      },
    };
  };
  d.games[GAME.POKER] = bettingBrain('AlonePokerFullScreenGameView');
  // Xì Tố's rounds open with the choice of the card to show (XFS:670-711): one of the two by the round's number, in turn.
  d.games[GAME.XI_TO] = bettingBrain('AloneXitoFullScreenGameView', (v, brain) => {
    const popup = v.revealCardPopup;
    if (!popup || !popup.IsOpened || !popup.IsOpened()) return null;
    const cards = v.revealCardPopupCardNode ? v.revealCardPopupCardNode.children : [];
    if (cards.length < 2) return null;
    const card = cards[brain.round % 2];
    const item = card.getComponent('AloneCardItem');
    return d.tapNode(card) ? { acted: true, move: 'reveal', card: item ? d.name(item.getCode()) : null } : null;
  });
}());
