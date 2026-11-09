// SXXBet Xóc Đĩa Live (VXD001) collector — a persistent Node/Playwright service on the VPS (VN proxy). SXXBet IP-blocks
// non-VN clients and its Xóc Đĩa Live is a 3-layer embed (SXXBet portal → intsxxb.net → AllBet 51shengce.com), so this runs
// the real client headless: login (cc-UI), join VXD001, let intsxxb auto-enter AllBet table 297, then taps the AllBet data WS
// (plain JSON) and reports VXD001's rounds to the monitor. The FLV video WS is BLOCKED (stubbed) so the heavy WASM video
// decode never runs — that was crashing headless Chromium. One session runs until it errors/crashes; the outer loop restarts.
//
// Env: SXX_SEED (session+creds snapshot), WS_PROXY (socks5), MONITOR_URL (POST sink), HEADLESS.
const { chromium } = require('playwright');
const fs = require('fs');
const http = require('http');

const seed = JSON.parse(fs.readFileSync(process.env.SXX_SEED || '/work/seed-sxx/sxx-seed.json', 'utf8'));
const ls = { ...(seed.localStorage || {}) };
const USER = ls.userName || ls.username || '';
const PASS = ls.userPass || ls.password || '';
for (const k of ['sb_remember_token', 'sb_resume_token', 'remember', 'sb_remember']) delete ls[k];
const PROXY = process.env.WS_PROXY || 'socks5://live-gost:1080';
const MONITOR = process.env.MONITOR_URL || 'http://live-monitor:8899/api/live/sxx-round';
const TABLE_AA = 297; // VXD001 = AllBet table 297 (from getBriefGameTableList / enterGameTable)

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
// AllBet JSON WS, forward VXD001 (table 297) rounds + the history road via console, and BLOCK the FLV video WS.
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

  const AA = 297;
  const emit = (tag, obj) => { try { console.log(tag + ' ' + JSON.stringify(obj)); } catch (e) {} };
  const onAllBet = (obj) => {
    try {
      if (!obj || !obj.c) return;
      const p = obj.p || {};
      if (obj.c === 'enterGameTable' && p.C && p.C.AA === AA) emit('SXR', { k: 'enter', name: p.C.BB, dd: p.C.DD, dealer: p.C.II, road: p.C.WW3 });
      else if (obj.c === 'pushGameStatus' && Array.isArray(p.A)) { const t = p.A.find(x => x.AA === AA); if (t) emit('SXR', { k: 'status', gid: t.CC, dd: t.DD, dealer: t.BB, nn: t.NN }); }
      else if (obj.c === 'pushRawCards' && p.A === AA) {
        // Xóc Đĩa = 4 coins; each sub-array holds one value (1 or 2); "-2" = not yet flipped. Decode only when all 4 are up.
        const coins = (p.B || []).map(x => Array.isArray(x) ? x[0] : x);
        if (coins.length === 4 && coins.every(c => c === '1' || c === '2')) {
          const reds = coins.filter(c => c === '2').length; // value 2 = red (đỏ); parity gives Chẵn/Lẻ either way
          emit('SXR', { k: 'result', gid: p.E, coins, reds, face: reds % 2 === 0 ? 'Chẵn' : 'Lẻ' });
        } else emit('SXR', { k: 'flip', gid: p.E, coins });
      }
      else if (obj.c === 'getCountDown' && Array.isArray(p.C)) { const t = p.C.find(x => x.AA === AA); if (t) emit('SXR', { k: 'count', gid: t.BB, total: t.CC, left: t.DD }); }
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
      try { if (window.__flvUrl !== url) { window.__flvUrl = url; console.log('SXR ' + JSON.stringify({ k: 'video', url })); } } catch (e) {}
      const noop = () => {}; const stub = { url, readyState: 0, bufferedAmount: 0, extensions: '', protocol: '', binaryType: 'blob', onopen: null, onclose: null, onerror: null, onmessage: null, send: noop, close: noop, addEventListener: noop, removeEventListener: noop, dispatchEvent: () => false };
      return stub;
    }
    const ws = new NativeWS(...a); window.__ws = ws;
    if (/thst86/i.test(url)) window.__sxws = ws;
    try { ws.addEventListener('message', ev => onFrame(ws.url || url, ev.data)); } catch (e) {}
    return ws;
  };
  Wrapped.prototype = NativeWS.prototype; ['CONNECTING', 'OPEN', 'CLOSING', 'CLOSED'].forEach(k => Wrapped[k] = NativeWS[k]);
  window.WebSocket = Wrapped;
  const OS = NativeWS.prototype.send;
  NativeWS.prototype.send = function (d) { try { if (typeof d !== 'string') { const o = mp(new Uint8Array(d), 5); if (o && o.Data && o.Data['249'] && !window.__ctx) window.__ctx = o.Data; } } catch (e) {} return OS.apply(this, arguments); };
}

async function oneSession() {
  const browser = await chromium.launch({ headless: process.env.HEADLESS !== '0', proxy: { server: PROXY },
    args: ['--no-sandbox', '--disable-setuid-sandbox', '--disable-dev-shm-usage', '--disable-gpu'] });
  try {
    const ctx = await browser.newContext({ viewport: { width: 1280, height: 800 }, locale: 'vi-VN',
      userAgent: 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36' });
    await ctx.addInitScript(pageTap, ls);
    const page = await ctx.newPage();
    let crashed = false;
    page.on('crash', () => { crashed = true; });
    page.on('console', m => { const t = m.text(); if (t.startsWith('SXR ')) { try { const r = JSON.parse(t.slice(4)); log('ROUND', JSON.stringify(r)); post(r); } catch (e) {} } });

    await page.goto('https://play.sxxbet.fun/', { waitUntil: 'load', timeout: 60000 });
    await page.waitForTimeout(12000);
    // Login (robust: open popup, poll for EditBoxes, fill, submit).
    await page.evaluate(() => { const n = cc.find('Canvas/top/Login/Login'); const b = n && n.getComponent(cc.Button); if (b && b.clickEvents) b.clickEvents.forEach(h => { try { h.emit([]); } catch (e) {} }); });
    let eb = false;
    for (let i = 0; i < 12 && !eb; i++) { await page.waitForTimeout(1000); eb = await page.evaluate(() => { try { return (cc.director.getScene().getComponentsInChildren(cc.EditBox) || []).filter(e => e.node && e.node.activeInHierarchy).length >= 2; } catch (e) { return false; } }); }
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
    log('entered intsxxb; collecting VXD001 rounds...');
    // Stay alive, processing rounds via console, until a crash/close. Heartbeat every 30s.
    const start = Date.now();
    while (!crashed && Date.now() - start < 60 * 60 * 1000) {
      await page.waitForTimeout(30000);
      if (page.isClosed()) break;
      // Re-post the known FLV URL every heartbeat: the monitor keeps it in memory, so a monitor restart (binary swap)
      // would otherwise blank the relay until this session ends. The URL is the table's dealer stream (stable per session).
      const flv = await page.evaluate(() => window.__flvUrl || null).catch(() => null);
      if (flv) post({ k: 'video', url: flv });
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
    await new Promise(r => setTimeout(r, 6000));
  }
})();
