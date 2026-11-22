// SXXBet Live collector — a persistent Node/Playwright service on the VPS (VN proxy). SXXBet IP-blocks non-VN clients and its
// live tables are a 3-layer embed (SXXBet portal → intsxxb.net → AllBet 51shengce.com), so this runs the real client headless:
// login (cc-UI), join VXD001 (the intsxxb page connects the AllBet data WS), then enters ALL six live tables on that one WS and
// decodes each round from the raw cards/dice. The FLV video WS is BLOCKED (stubbed) so the heavy WASM video decode never runs
// (that crashed headless Chromium); each table's video URL is taken from getBriefGameTableList (field OO) and relayed by the
// monitor instead. One session runs until it errors/crashes; the outer loop restarts.
//
// Tables (AllBet AA → dashboard tile gid, game type): 291 VB001 Baccarat→1331, 292 VB002→1332, 293 VB003→1333,
// 296 VD001 Dragon Tiger→1334 (301), 297 VXD001 Xóc Đĩa→1330 (203), 298 VS001 Sicbo→1335 (201). Baccarat is 101.
//
// Env: SXX_SEED (session+creds snapshot), WS_PROXY (socks5), MONITOR_URL (POST sink), HEADLESS, FRAME_CAP (frames a second once
// the tables are entered; 0 = the browser's own pace).
const { chromium } = require('playwright');
const fs = require('fs');
const http = require('http');
const { paceFrames, capFrames, shmArgs } = require('./chrome-light');

const FRAME_CAP = +(process.env.FRAME_CAP ?? 4);

const seed = JSON.parse(fs.readFileSync(process.env.SXX_SEED || '/work/seed-sxx/sxx-seed.json', 'utf8'));
const ls = { ...(seed.localStorage || {}) };
const USER = ls.userName || ls.username || '';
const PASS = ls.userPass || ls.password || '';
for (const k of ['sb_remember_token', 'sb_resume_token', 'remember', 'sb_remember']) delete ls[k];
const PROXY = process.env.WS_PROXY || 'socks5://live-gost:1080';
const MONITOR = process.env.MONITOR_URL || 'http://live-monitor:8899/api/live/sxx-round';

const log = (...a) => console.log(new Date().toISOString(), ...a);

function post(obj) {
  try {
    const body = Buffer.from(JSON.stringify(obj));
    const u = new URL(MONITOR);
    const req = http.request({ hostname: u.hostname, port: u.port || 80, path: u.pathname, method: 'POST', headers: { 'Content-Type': 'application/json', 'Content-Length': body.length }, timeout: 8000 }, r => { r.resume(); });
    req.on('error', () => {}); req.on('timeout', () => req.destroy());
    req.write(body); req.end();
  } catch (e) {}
}

// The in-page tap (runs before page scripts, survives navigation): seed session, decode the SXXBet framed-msgpack AND the
// AllBet JSON WS, enter all six tables, decode each round, forward results + per-table video URLs via console. The FLV WS is
// blocked so the WASM video decode never runs.
function pageTap(lsArg) {
  try { for (const k in lsArg) localStorage.setItem(k, lsArg[k]); } catch (e) {}
  window.__ctx = null;
  function mp(buf, start) { let o = start || 0; const dv = new DataView(buf.buffer, buf.byteOffset, buf.byteLength);
    function rd() { const b = buf[o++]; if (b < 0x80) return b; if (b >= 0xe0) return b - 256;
      if (b <= 0x8f) return rmap(b & 0xf); if (b <= 0x9f) return rarr(b & 0xf); if (b <= 0xbf) return rstr(b & 0x1f);
      switch (b) { case 0xc0: return null; case 0xc2: return false; case 0xc3: return true;
        case 0xcc: return buf[o++]; case 0xcd: { const v = dv.getUint16(o); o += 2; return v; } case 0xce: { const v = dv.getUint32(o); o += 4; return v; } case 0xcf: { const v = Number(dv.getBigUint64(o)); o += 8; return v; }
        case 0xd0: return dv.getInt8(o++); case 0xd1: { const v = dv.getInt16(o); o += 2; return v; } case 0xd2: { const v = dv.getInt32(o); o += 4; return v; } case 0xd3: { const v = Number(dv.getBigInt64(o)); o += 8; return v; }
        case 0xca: { const v = dv.getFloat32(o); o += 4; return v; } case 0xcb: { const v = dv.getFloat64(o); o += 8; return v; }
        case 0xd9: { const n = buf[o++]; return rstr(n); } case 0xda: { const n = dv.getUint16(o); o += 2; return rstr(n); }
        case 0xc4: { const n = buf[o++]; const s = '<bin' + n + '>'; o += n; return s; }
        case 0xdc: { const n = dv.getUint16(o); o += 2; return rarr(n); } case 0xde: { const n = dv.getUint16(o); o += 2; return rmap(n); } case 0xdf: { const n = dv.getUint32(o); o += 4; return rmap(n); }
        default: return null; } }
    function rstr(n) { const s = new TextDecoder().decode(buf.subarray(o, o + n)); o += n; return s; }
    function rarr(n) { const a = []; for (let i = 0; i < n; i++) a.push(rd()); return a; }
    function rmap(n) { const m = {}; for (let i = 0; i < n; i++) { const k = rd(); m[k] = rd(); } return m; }
    return rd(); }
  function enc(obj) { const out = [];
    const wStr = s => { const b = new TextEncoder().encode(s); if (b.length < 32) out.push(0xa0 | b.length); else if (b.length < 256) out.push(0xd9, b.length); else out.push(0xda, (b.length >> 8) & 0xff, b.length & 0xff); for (const x of b) out.push(x); };
    const wInt = n => { if (n >= 0 && n < 128) out.push(n); else if (n < 0 && n >= -32) out.push(0x100 + n); else if (n >= 0 && n < 256) out.push(0xcc, n); else if (n >= 0 && n < 65536) out.push(0xcd, (n >> 8) & 0xff, n & 0xff); else out.push(0xce, (n >>> 24) & 0xff, (n >>> 16) & 0xff, (n >>> 8) & 0xff, n & 0xff); };
    const wVal = v => { if (typeof v === 'string') wStr(v); else if (typeof v === 'number') wInt(v); else if (typeof v === 'boolean') out.push(v ? 0xc3 : 0xc2); else if (v && typeof v === 'object') wMap(v); else out.push(0xc0); };
    function wMap(m) { const ks = Object.keys(m); if (ks.length < 16) out.push(0x80 | ks.length); else out.push(0xde, (ks.length >> 8) & 0xff, ks.length & 0xff); for (const k of ks) { wStr(k); wVal(m[k]); } }
    wVal(obj); return new Uint8Array(out); }
  window.__frame = obj => { const body = enc(obj); const t = new Uint8Array(5 + body.length); t[0] = 3; const L = body.length; t[1] = L & 0xff; t[2] = (L >> 8) & 0xff; t[3] = (L >> 16) & 0xff; t[4] = (L >> 24) & 0xff; t.set(body, 5); return t; };

  // AllBet table AA → { tile: dashboard gid, gt: game type }.
  const TABLES = { 291: { tile: 1331, gt: 101 }, 292: { tile: 1332, gt: 101 }, 293: { tile: 1333, gt: 101 }, 296: { tile: 1334, gt: 301 }, 297: { tile: 1330, gt: 203 }, 298: { tile: 1335, gt: 201 } };
  const VIDEO_BASE = 'wss://v-wsc.intsxxb.net/live/';
  const emit = (obj) => { try { console.log('SXR ' + JSON.stringify(obj)); } catch (e) {} };
  const state = {}; // per tile: { round: gameId, settled: gameId }

  // A card code is "SRR": suit 1..4 + rank 01..13 (A=1,J=11,Q=12,K=13). rawCards use "-2" for a slot not yet dealt.
  const rank = c => parseInt(String(c).slice(1), 10);
  const baccValue = c => { const r = rank(c); return r >= 10 ? 0 : r; }; // 10/J/Q/K = 0, A = 1
  const live = arr => (arr || []).filter(c => c !== '-2' && c !== -2);

  function decodeXocDia(B) { // 203: four coins, each "1" or "2" (value 2 = red). Parity → Chẵn/Lẻ.
    const coins = (B || []).map(x => Array.isArray(x) ? x[0] : x);
    if (coins.length !== 4 || !coins.every(c => c === '1' || c === '2')) return null;
    const reds = coins.filter(c => c === '2').length;
    return { chip: String(reds), text: reds + ' đỏ · ' + (reds % 2 === 0 ? 'Chẵn' : 'Lẻ') };
  }
  function decodeSicbo(B) { // 201: three dice 1..6.
    const d = (B || []).map(x => Array.isArray(x) ? x[0] : x).filter(v => v !== '-2' && v !== -2);
    if (d.length < 3 || !d.every(v => /^[1-6]$/.test(String(v)))) return null;
    const n = d.slice(0, 3).map(Number), sum = n[0] + n[1] + n[2];
    const triple = n[0] === n[1] && n[1] === n[2];
    const face = triple ? 'Bão' : (sum >= 11 ? 'Tài' : 'Xỉu');
    return { chip: triple ? ('B' + n[0]) : String(sum), text: n.join('-') + ' = ' + sum + ' · ' + face };
  }
  function decodeDragonTiger(B) { // 301: one card each side, [[dragon],[tiger]]. Higher rank wins; Ace low.
    const dr = live(B[0])[0], tg = live(B[1])[0];
    if (!dr || !tg) return null;
    const r = rank(dr), t = rank(tg);
    if (r === t) return { chip: 'Hoà', text: 'Hoà (' + r + ')' };
    return r > t ? { chip: 'R', text: 'Rồng ' + r } : { chip: 'H', text: 'Hổ ' + t };
  }
  function decodeBaccarat(B) { // 101: [[player cards],[banker cards]]; return null until the hand is complete per drawing rules.
    const P = live(B[0]), Bk = live(B[1]);
    if (P.length < 2 || Bk.length < 2) return null;
    const pts = cs => cs.reduce((s, c) => s + baccValue(c), 0) % 10;
    const p2 = pts(P.slice(0, 2)), b2 = pts(Bk.slice(0, 2));
    let complete;
    if (p2 >= 8 || b2 >= 8) { complete = true; } // a natural: both stand on two cards
    else {
      const playerDraws = p2 <= 5;
      const pFinal = playerDraws ? 3 : 2;
      let bFinal;
      if (!playerDraws) { bFinal = b2 <= 5 ? 3 : 2; } // player stood (6-7): banker draws on 0-5
      else {
        const p3 = P.length >= 3 ? baccValue(P[2]) : -1; // player's third-card value drives the banker rule
        if (p3 < 0) return null; // player's third card not dealt yet
        const draws = b2 <= 2 || (b2 === 3 && p3 !== 8) || (b2 === 4 && p3 >= 2 && p3 <= 7) || (b2 === 5 && p3 >= 4 && p3 <= 7) || (b2 === 6 && (p3 === 6 || p3 === 7));
        bFinal = draws ? 3 : 2;
      }
      complete = P.length >= pFinal && Bk.length >= bFinal;
    }
    if (!complete) return null;
    const pp = pts(P), bp = pts(Bk);
    const pair = cs => cs.length >= 2 && rank(cs[0]) === rank(cs[1]);
    const tags = []; if (pair(P)) tags.push('Con đôi'); if (pair(Bk)) tags.push('Cái đôi');
    const win = pp > bp ? 'Con (Player) ' + pp : bp > pp ? 'Cái (Banker) ' + bp : 'Hoà ' + pp;
    const chip = pp > bp ? 'C' : bp > pp ? 'B' : 'H';
    return { chip, text: win + (tags.length ? ' · ' + tags.join(', ') : '') };
  }
  const DECODERS = { 101: decodeBaccarat, 201: decodeSicbo, 203: decodeXocDia, 301: decodeDragonTiger };

  function onRawCards(aa, gid, B) {
    const t = TABLES[aa]; if (!t) return;
    const st = state[t.tile] || (state[t.tile] = { round: null, settled: null });
    const E = String(gid);
    if (st.round !== E) { st.round = E; emit({ k: 'count', tile: t.tile, gid: E }); } // a new round started
    if (st.settled === E) return;
    const dec = DECODERS[t.gt]; if (!dec) return;
    const r = dec(B);
    if (r) { st.settled = E; emit({ k: 'result', tile: t.tile, gid: E, chip: r.chip, text: r.text }); }
  }

  const onAllBet = (obj) => {
    try {
      if (!obj || !obj.c) return;
      const p = obj.p || {};
      if (obj.c === 'pushRawCards' && TABLES[p.A]) onRawCards(p.A, p.E, p.B || []);
      else if (obj.c === 'getCountDown' && Array.isArray(p.C)) p.C.forEach(x => { const t = TABLES[x.AA]; if (t) emit({ k: 'count', tile: t.tile, gid: String(x.BB), total: x.CC, left: x.DD }); });
      else if (obj.c === 'getBriefGameTableList' && Array.isArray(p.C)) p.C.forEach(x => { const t = TABLES[x.AA]; if (t && x.OO) emit({ k: 'video', tile: t.tile, url: VIDEO_BASE + x.OO }); });
    } catch (e) {}
  };
  const onFrame = (host, data) => {
    try {
      if (/51shengce|shengce|maofeiyan/i.test(host)) { // AllBet data WS = JSON text
        const handle = txt => { if (!txt || txt === 'ping') return; try { onAllBet(JSON.parse(txt)); } catch (e) {} };
        if (typeof data === 'string') handle(data);
        else if (data instanceof ArrayBuffer) handle(new TextDecoder().decode(new Uint8Array(data)));
        else if (data && data.arrayBuffer) data.arrayBuffer().then(ab => handle(new TextDecoder().decode(new Uint8Array(ab)))).catch(() => {});
      } else if (/thst86/i.test(host)) { // SXXBet WS = framed-msgpack; grab the ABG_JOIN_GAME response URL
        const handleBuf = u8 => { try { if (u8.length < 6) return; const o = mp(u8, 5); if (o && o.Code === 'ABG_JOIN_GAME' && o.Data && typeof o.Data['1'] === 'string' && /^https?:/.test(o.Data['1'])) window.__joinUrl = o.Data['1']; } catch (e) {} };
        if (data instanceof ArrayBuffer) handleBuf(new Uint8Array(data));
        else if (data && data.arrayBuffer) data.arrayBuffer().then(ab => handleBuf(new Uint8Array(ab))).catch(() => {});
      }
    } catch (e) {}
  };

  const NativeWS = window.WebSocket;
  const Wrapped = function (...a) {
    const url = String(a[0] || '');
    if (/v-wsc\.intsxxb|\.flv/i.test(url)) { // BLOCK the FLV video WS — stub that never connects (no WASM decode, no crash)
      const noop = () => {}; const stub = { url, readyState: 0, bufferedAmount: 0, extensions: '', protocol: '', binaryType: 'blob', onopen: null, onclose: null, onerror: null, onmessage: null, send: noop, close: noop, addEventListener: noop, removeEventListener: noop, dispatchEvent: () => false };
      return stub;
    }
    const ws = new NativeWS(...a); window.__ws = ws;
    if (/thst86/i.test(url)) window.__sxws = ws;
    if (/51shengce|shengce/i.test(url)) window.__abws = ws;
    try { ws.addEventListener('message', ev => onFrame(ws.url || url, ev.data)); } catch (e) {}
    return ws;
  };
  Wrapped.prototype = NativeWS.prototype; ['CONNECTING', 'OPEN', 'CLOSING', 'CLOSED'].forEach(k => Wrapped[k] = NativeWS[k]);
  window.WebSocket = Wrapped;
  const OS = NativeWS.prototype.send;
  NativeWS.prototype.send = function (d) { try { if (typeof d !== 'string') { const o = mp(new Uint8Array(d), 5); if (o && o.Data && o.Data['249'] && !window.__ctx) window.__ctx = o.Data; } } catch (e) {} return OS.apply(this, arguments); };

  // Enter every table on the AllBet WS, ONCE — each then pushes its raw cards for the whole session (re-entering repeatedly
  // destabilised the session and the pushes stopped). Also ask for the brief list (per-table video URLs).
  window.__enterAll = () => { const w = window.__abws; if (!w || w.readyState !== 1) return false; for (const aa of Object.keys(TABLES)) { try { w.send(JSON.stringify({ c: 'enterGameTable', p: { a: Number(aa), b: 200 } })); } catch (e) {} } try { w.send(JSON.stringify({ c: 'getBriefGameTableList', p: { a: 1, b: 1 } })); } catch (e) {} return true; };
  // Just the brief list — refreshes per-table video URLs (and lets a monitor restart recover them) without re-entering tables.
  window.__briefList = () => { const w = window.__abws; if (!w || w.readyState !== 1) return false; try { w.send(JSON.stringify({ c: 'getBriefGameTableList', p: { a: 1, b: 1 } })); } catch (e) {} return true; };
}

async function oneSession() {
  const browser = await chromium.launch({ headless: process.env.HEADLESS !== '0', proxy: { server: PROXY },
    args: ['--no-sandbox', '--disable-setuid-sandbox', ...shmArgs(), '--disable-gpu'] });
  try {
    const ctx = await browser.newContext({ viewport: { width: 960, height: 600 }, locale: 'vi-VN',
      userAgent: 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36' });
    await ctx.addInitScript(paceFrames);
    await ctx.addInitScript(pageTap, ls);
    const page = await ctx.newPage();
    let crashed = false;
    let lastResultAt = Date.now(); // stall watchdog: with six tables a result lands every few seconds
    page.on('crash', () => { crashed = true; });
    page.on('console', m => { const t = m.text(); if (t.startsWith('SXR ')) { try { const r = JSON.parse(t.slice(4)); if (r.k === 'result') { log('ROUND', JSON.stringify(r)); lastResultAt = Date.now(); } post(r); } catch (e) {} } });

    await page.goto('https://play.sxxbet.fun/', { waitUntil: 'load', timeout: 60000 });
    await page.waitForTimeout(12000);
    // Login (robust): the popup renders async and the open click sometimes misses, so re-open it every few seconds while
    // polling for the two EditBoxes (up to ~30s) before filling and submitting.
    let eb = false;
    for (let i = 0; i < 30 && !eb; i++) {
      if (i % 4 === 0) await page.evaluate(() => { const n = cc.find('Canvas/top/Login/Login'); const b = n && n.getComponent(cc.Button); if (b && b.clickEvents) b.clickEvents.forEach(h => { try { h.emit([]); } catch (e) {} }); }).catch(() => {});
      await page.waitForTimeout(1000);
      eb = await page.evaluate(() => { try { return (cc.director.getScene().getComponentsInChildren(cc.EditBox) || []).filter(e => e.node && e.node.activeInHierarchy).length >= 2; } catch (e) { return false; } }).catch(() => false);
    }
    if (!eb) throw new Error('login editboxes not ready');
    await page.evaluate(({ user, pass }) => {
      const ebs = (cc.director.getScene().getComponentsInChildren(cc.EditBox) || []).filter(e => e.node && e.node.activeInHierarchy);
      const pw = ebs.find(e => e.inputFlag === cc.EditBox.InputFlag.PASSWORD), un = ebs.find(e => e !== pw);
      const set = (e, v) => { if (!e) return; try { e.string = v; if (e._editBoxImpl && e._editBoxImpl.setString) e._editBoxImpl.setString(v); e.node.emit('editing-did-ended', e); } catch (x) {} };
      set(un, user); set(pw, pass);
      const btns = (cc.director.getScene().getComponentsInChildren(cc.Button) || []).filter(b => b.node && b.node.activeInHierarchy);
      const pathOf = n => { const a = []; let c = n; while (c && c.name !== 'Canvas' && c.parent) { a.unshift(c.name); c = c.parent; } return a.join('/'); };
      const sb = btns.map(b => ({ b, p: pathOf(b.node) })).find(x => /LoginView\//i.test(x.p) && /btnLogin$/i.test(x.p));
      if (sb) { const bb = sb.b.getComponent(cc.Button); if (bb && bb.clickEvents) bb.clickEvents.forEach(h => { try { h.emit([]); } catch (e) {} }); }
    }, { user: USER, pass: PASS });
    // Wait for auth, then send ABG_JOIN_GAME for VXD001 on the SXXBet WS; the tap fills window.__joinUrl from the response.
    await page.waitForTimeout(4000);
    await page.evaluate(() => { try { const ws = window.__sxws || window.__ws, c = window.__ctx; if (ws && c && ws.readyState === 1) { const d = { '1': 'VXD001', '3': 'vi', '4': 9, '249': c['249'], '250': c['250'] || 'vi', '251': c['251'] ?? 1, '252': c['252'] ?? 1, '253': c['253'] || 'https://play.sxxbet.fun', '254': c['254'] || '', '255': c['255'] || '' }; ws.send(window.__frame({ Code: 'ABG_JOIN_GAME', Data: d })); } } catch (e) {} });
    let joinUrl = null;
    for (let i = 0; i < 24 && !joinUrl; i++) { await page.waitForTimeout(600); joinUrl = await page.evaluate(() => window.__joinUrl || null).catch(() => null); }
    log('joinUrl', joinUrl ? 'got' : 'none');
    if (!joinUrl) throw new Error('no join url');
    await page.goto(joinUrl, { waitUntil: 'domcontentloaded', timeout: 60000 });
    log('entered intsxxb; collecting all tables...');
    // Once the AllBet WS is up, enter all six tables and request the brief list (per-table video URLs).
    for (let i = 0; i < 20; i++) { await page.waitForTimeout(1500); const ok = await page.evaluate(() => window.__enterAll && window.__enterAll()).catch(() => false); if (ok) { log('entered all tables'); break; } }
    // From here on the data comes off the sockets only and no one looks at this page: draw nothing (login and the join ran
    // at full pace).
    await capFrames(page, FRAME_CAP, { hide: true });
    // Stay alive; every 30s refresh the brief list (keeps video URLs current, so a monitor restart — which clears the in-memory
    // URLs — self-heals within ~30s). If no result has arrived for 120s the AllBet feed has silently stalled (the page stays
    // alive, so no crash fires) — throw to restart the whole session. Also ends on crash or the 1h age cap.
    const start = Date.now();
    while (!crashed && Date.now() - start < 60 * 60 * 1000) {
      await page.waitForTimeout(30000);
      if (page.isClosed()) break;
      await page.evaluate(() => window.__briefList && window.__briefList()).catch(() => {});
      await capFrames(page, FRAME_CAP, { hide: true }); // a frame the page opened since gets it too
      if (Date.now() - lastResultAt > 120000) throw new Error('data stalled (no result 120s)');
      log('alive', Math.round((Date.now() - start) / 1000) + 's');
    }
    throw new Error(crashed ? 'page crashed' : 'session age cap');
  } finally {
    try { await browser.close(); } catch (e) {}
  }
}

(async () => {
  log('SXXBet collector starting; monitor=' + MONITOR);
  for (;;) {
    try { await oneSession(); } catch (e) { log('session ended:', e.message); }
    await new Promise(r => setTimeout(r, 15000)); // back off between sessions so repeated login attempts don't hammer SXXBet
  }
})();
