// Sunwin live auto-relogin: drive the client's OWN login via the Cocos scene graph (NO pixel coordinates), capture
// /auth/token, reconstruct the whole monitor seed. The token is account-scoped (one wsToken drives both games), so one
// login refreshes everything. Writes into OUT: storage.json (user_token=accessToken), auth-tx.json, auth-xd.json (same
// frame), ws-tx.url, ws-xd.url.
//
// Why scene-graph, not coordinates: the client is a Cocos build with `window.cc` exposed, so we find the login button by
// its stable node path (unlogged_in_node/btn_login) and fire its click event through the engine, fill the two DOM input
// fields, then fire the popup's submit (loginPopup/.../btn_login). This survives any visual re-layout — only a prefab node
// rename would break it. Falls back to canvas coordinates if a node is ever not found.
//
// Env: SUNWIN_URL, SUNWIN_USERNAME, SUNWIN_PASSWORD, WS_PROXY (socks5://u:p@h:p), OUT, HEADLESS=0/1, PW_CHANNEL, BOOT_MS.
const { chromium } = require('playwright');
const fs = require('fs');
const path = require('path');

const CFG = {
  url: process.env.SUNWIN_URL || 'https://web.sunwin.airforce/?affId=Sunwin',
  username: process.env.SUNWIN_USERNAME || '',
  password: process.env.SUNWIN_PASSWORD || '',
  proxy: process.env.WS_PROXY || '',
  out: process.env.OUT || path.join(__dirname, 'seed'),
  bootMs: +(process.env.BOOT_MS || 52000),
  headless: process.env.HEADLESS !== '0',
  channel: process.env.PW_CHANNEL || undefined,
  // Operator-specific (default = Sunwin). A second operator (789Club on atpman.net) runs the SAME script with these
  // overridden: LIVE_WEB_ORIGIN for the auth-frame/storage origin, LIVE_WS_TX/LIVE_WS_XD for the two type-1 feed sockets.
  // The login UI is the same Cocos client, so the node paths are identical — only the URL/account/hosts change.
  webOrigin: process.env.LIVE_WEB_ORIGIN || 'https://web.sunwin.airforce',
  wsTx: process.env.LIVE_WS_TX || 'wss://ws-taixiu-ls.azhkthg1.com/websocket',
  wsXd: process.env.LIVE_WS_XD || 'wss://ws-xocdia-ls.azhkthg1.com/websocket',
  // The lobby's "open login" button node path — the one operator-specific UI path (the popup's submit is
  // layout/Node/btn_login on both). Sunwin: unlogged_in_node/btn_login. 789Club: root_footer/btn_login.
  openLogin: process.env.LIVE_OPEN_LOGIN || 'unlogged_in_node/btn_login',
};
const log = (...a) => console.log(new Date().toISOString(), '[RELOGIN]', ...a);

function parseProxy(u) {
  if (!u) return null;
  const m = u.match(/^(https?|socks\d?):\/\/(?:([^:@]+):([^@]+)@)?([^:\/]+):(\d+)/);
  if (!m) return null;
  const p = { server: `${m[1]}://${m[4]}:${m[5]}` };
  if (m[2]) { p.username = m[2]; p.password = m[3]; }
  return p;
}

// Injected into the page: find a node by a path suffix, fire a Cocos Button's click through the engine, set a DOM input.
function cocosHelpers() {
  const cc = window.cc;
  const pathOf = (n) => { const a = []; while (n && n.parent) { a.unshift(n.name); n = n.parent; } return a.join('/'); };
  window.__cc = {
    find(sub, mustBeActive = true) {
      const scene = cc.director.getScene(); let found = null;
      const walk = (n) => { if (found) return; if ((!mustBeActive || n.activeInHierarchy) && pathOf(n).includes(sub)) { found = n; return; } n.children.forEach(walk); };
      walk(scene); return found;
    },
    has(sub) { return !!this.find(sub); },
    // The screen position of a node, derived from the scene graph (no hardcoded pixels): the node's world centre through
    // the UI camera to DOM client coordinates.
    pos(node) {
      const scene = cc.director.getScene();
      const cam = scene.getComponentInChildren(cc.Canvas).cameraComponent;
      const sp = cam.worldToScreen(node.worldPosition);
      const el = cc.game.canvas, rect = el.getBoundingClientRect();
      return { x: rect.left + (sp.x / el.width) * rect.width, y: rect.top + ((el.height - sp.y) / el.height) * rect.height };
    },
    // Dispatch a REAL click at a node's own position — reliable (Cocos hit-tests DOM events) and layout-robust (the
    // position follows the node, unlike a hardcoded coordinate).
    click(sub) {
      const n = this.find(sub); if (!n) return 'NOTFOUND:' + sub;
      const btn = n.getComponent(cc.Button) || n.getComponentInChildren(cc.Button);
      const node = btn ? btn.node : n;
      const p = this.pos(node);
      const el = cc.game.canvas;
      const o = { bubbles: true, cancelable: true, clientX: p.x, clientY: p.y, button: 0, buttons: 1 };
      el.dispatchEvent(new MouseEvent('mousedown', o));
      el.dispatchEvent(new MouseEvent('mouseup', o));
      el.dispatchEvent(new MouseEvent('click', o));
      return 'click@' + Math.round(p.x) + ',' + Math.round(p.y);
    },
    setInput(i, v) {
      const inp = document.querySelectorAll('input')[i]; if (!inp) return false;
      inp.focus(); inp.value = v;
      inp.dispatchEvent(new InputEvent('input', { bubbles: true }));
      inp.dispatchEvent(new Event('change', { bubbles: true }));
      inp.dispatchEvent(new FocusEvent('blur', { bubbles: true }));
      return true;
    },
  };
}

function buildSeed(dd, cfg) {
  // Position 2 is the account name (info.username); the frame otherwise is info + signature verbatim from the response.
  const frame = JSON.stringify([1, 'Livestream', dd.info.username, cfg.password,
    { info: JSON.stringify(dd.info), signature: dd.signature, pid: dd.info.platformId || 4, subi: true }]);
  return {
    frame,
    txUrl: cfg.wsTx + '?token=' + dd.wsToken,
    xdUrl: cfg.wsXd + '?token=' + dd.wsToken,
    storage: JSON.stringify({ origins: [{ origin: cfg.webOrigin,
      localStorage: [{ name: 'user_token', value: dd.accessToken }, { name: 'refresh_token', value: dd.refreshToken }] }] }),
  };
}

(async () => {
  if (!CFG.username || !CFG.password) throw new Error('SUNWIN_USERNAME/PASSWORD required');
  fs.mkdirSync(CFG.out, { recursive: true });
  const launch = { headless: CFG.headless, channel: CFG.channel,
    args: ['--disable-blink-features=AutomationControlled','--no-sandbox','--disable-setuid-sandbox','--disable-dev-shm-usage','--disable-gpu'] };
  const proxy = parseProxy(CFG.proxy);
  if (proxy) { launch.proxy = proxy; log('proxy', proxy.server); }
  const browser = await chromium.launch(launch);
  try {
    const ctx = await browser.newContext({ viewport: { width: 1280, height: 800 }, locale: 'vi-VN',
      userAgent: 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36' });
    const page = await ctx.newPage();
    let dd = null;
    const got = new Promise((resolve) => {
      const onResp = async (resp) => {
        if (resp.status() !== 200) return;
        let b; try { b = await resp.json(); } catch { return; }
        // Shape-based (URL-agnostic): the provider moved the auth call /auth/token -> /id and flattened the body, so match
        // by the token shape, not the path. New domain: tokens under data; old: under data.data. Both are accepted.
        const d = b && b.data && (b.data.wsToken ? b.data : b.data.data);
        if (d && d.wsToken && d.accessToken && d.signature && d.info) { dd = d; resolve(d); }
      };
      page.on('response', onResp); ctx.on('page', p => p.on('response', onResp));
    });
    log('navigating', CFG.url);
    await page.goto(CFG.url, { waitUntil: 'load', timeout: 60000 }).catch(e => log('goto warn', e.message));
    log('booting', CFG.bootMs, 'ms...'); await page.waitForTimeout(CFG.bootMs);

    await page.addScriptTag({ content: `(${cocosHelpers})()` });
    // Asset load over the proxy varies run to run; wait (up to 30s) until the lobby login button node exists before clicking.
    for (let i = 0; i < 30 && !(await page.evaluate(s => { try { return window.__cc.has(s); } catch (e) { return false; } }, CFG.openLogin)); i++) { await page.waitForTimeout(1000); }
    // Open the login popup — the click event can be dropped if the button isn't interactable yet, so retry until the
    // popup's submit node is present (active). All identification is by stable node path, no pixels.
    let opened = false;
    for (let i = 0; i < 8 && !opened; i++) {
      const r = await page.evaluate((s) => window.__cc.click(s), CFG.openLogin);
      if (i === 0) log('open click =>', r);
      await page.waitForTimeout(1000);
      opened = await page.evaluate(() => window.__cc.has('layout/Node/btn_login'));
    }
    log('popup opened =>', opened);
    await page.waitForTimeout(600);
    const filled = await page.evaluate(({ u, p }) => [window.__cc.setInput(0, u), window.__cc.setInput(1, p)], { u: CFG.username, p: CFG.password });
    log('filled fields =>', JSON.stringify(filled));
    await page.waitForTimeout(400);
    // Submit — retry until /auth/token comes back (dd set), since the click event can likewise be dropped.
    const deadline = Date.now() + 28000;
    for (let i = 0; i < 10 && !dd && Date.now() < deadline; i++) {
      const r = await page.evaluate(() => window.__cc.click('layout/Node/btn_login'));
      if (i === 0) log('submit =>', r);
      await Promise.race([got.catch(() => {}), page.waitForTimeout(2500)]);
    }
    await Promise.race([got, new Promise((_, rej) => setTimeout(() => rej(new Error('timeout /auth/token')), 3000))]);

    const s = buildSeed(dd, CFG);
    // seed.json is the single file the monitor hot-reads (promoted atomically). The separate files are for the probe/debug.
    fs.writeFileSync(path.join(CFG.out, 'seed.json'), JSON.stringify({ accessToken: dd.accessToken, authFrame: s.frame, txUrl: s.txUrl, xdUrl: s.xdUrl }));
    fs.writeFileSync(path.join(CFG.out, 'auth-tx.json'), s.frame);
    fs.writeFileSync(path.join(CFG.out, 'auth-xd.json'), s.frame);
    fs.writeFileSync(path.join(CFG.out, 'ws-tx.url'), s.txUrl);
    fs.writeFileSync(path.join(CFG.out, 'ws-xd.url'), s.xdUrl);
    fs.writeFileSync(path.join(CFG.out, 'storage.json'), s.storage);
    log('OK user', dd.info.username, '| frame', s.frame.length, 'B | wsToken', dd.wsToken.length, '| seed ->', CFG.out);
  } finally { await browser.close(); }
})().catch(e => { console.error('[FATAL]', e.message); process.exit(1); });
