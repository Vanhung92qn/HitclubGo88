// Sunwin live auto-relogin: canvas login with credentials, capture /auth/token, reconstruct the whole monitor seed.
// The token is account-scoped (one wsToken drives both games), so one login refreshes everything. Writes into OUT:
//   storage.json (user_token=accessToken), auth-tx.json, auth-xd.json (same frame), ws-tx.url, ws-xd.url
// Env: SUNWIN_URL, SUNWIN_USERNAME, SUNWIN_PASSWORD, WS_PROXY (socks5://u:p@h:p), OUT, HEADLESS=0/1, PW_CHANNEL,
//      BOOT_MS, and coordinate overrides LX/LY/UX/UY/PX/PY/SX/SY.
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
  C: { LX:+(process.env.LX||755), LY:+(process.env.LY||30), UX:+(process.env.UX||640), UY:+(process.env.UY||347),
       PX:+(process.env.PX||640), PY:+(process.env.PY||423), SX:+(process.env.SX||727), SY:+(process.env.SY||500) },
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
async function canvasClick(page, x, y) {
  await page.evaluate(({x,y}) => {
    const c = document.getElementById('GameCanvas') || document.querySelector('canvas');
    const r = c.getBoundingClientRect();
    const o = {bubbles:true,cancelable:true,clientX:r.left+x,clientY:r.top+y,button:0,buttons:1};
    c.dispatchEvent(new MouseEvent('mousedown',o)); c.dispatchEvent(new MouseEvent('mouseup',o)); c.dispatchEvent(new MouseEvent('click',o));
  }, {x,y});
  await page.waitForTimeout(250);
}
async function setInput(page, index, val) {
  await page.evaluate(({index,val}) => {
    const inp = document.querySelectorAll('input')[index];
    if (!inp) return;
    inp.focus(); inp.value = val;
    inp.dispatchEvent(new InputEvent('input',{bubbles:true}));
    inp.dispatchEvent(new Event('change',{bubbles:true}));
    inp.dispatchEvent(new FocusEvent('blur',{bubbles:true}));
  }, {index,val});
  await page.waitForTimeout(250);
}

function buildSeed(dd, username, password) {
  // Position 2 is the server-side account name (e.g. "SC_s1u1n1w2i2n2"), which is info.username — NOT the typed login
  // name. Match the captured frame exactly.
  const frame = JSON.stringify([1, 'Livestream', dd.info.username, password,
    { info: JSON.stringify(dd.info), signature: dd.signature, pid: dd.info.platformId || 4, subi: true }]);
  return {
    frame,
    txUrl: 'wss://ws-taixiu-ls.azhkthg1.com/websocket?token=' + dd.wsToken,
    xdUrl: 'wss://ws-xocdia-ls.azhkthg1.com/websocket?token=' + dd.wsToken,
    storage: JSON.stringify({ origins: [{ origin: 'https://web.sunwin.airforce',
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
    const ctx = await browser.newContext({ viewport:{width:1280,height:800}, locale:'vi-VN',
      userAgent:'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36' });
    const page = await ctx.newPage();
    let dd = null;
    const got = new Promise((resolve) => {
      const onResp = async (resp) => {
        if (!/\/auth\/token/.test(resp.url()) || resp.status() !== 200) return;
        try { const b = await resp.json(); const d = b && b.data && b.data.data;
          if (d && d.wsToken && d.accessToken && d.signature && d.info) { dd = d; resolve(d); } } catch {}
      };
      page.on('response', onResp); ctx.on('page', p => p.on('response', onResp));
    });
    log('navigating', CFG.url);
    await page.goto(CFG.url, { waitUntil:'load', timeout:60000 }).catch(e => log('goto warn', e.message));
    log('booting', CFG.bootMs, 'ms...'); await page.waitForTimeout(CFG.bootMs);
    const C = CFG.C;
    await canvasClick(page, C.LX, C.LY); await page.waitForTimeout(1500);     // open login dialog
    await canvasClick(page, C.UX, C.UY); await setInput(page, 0, CFG.username); // username
    await canvasClick(page, C.PX, C.PY); await setInput(page, 1, CFG.password); // password
    await canvasClick(page, C.SX, C.SY); log('submit clicked, waiting for /auth/token...');
    await Promise.race([got, new Promise((_,rej)=>setTimeout(()=>rej(new Error('timeout /auth/token')), 30000))]);

    const s = buildSeed(dd, CFG.username, CFG.password);
    fs.writeFileSync(path.join(CFG.out,'auth-tx.json'), s.frame);
    fs.writeFileSync(path.join(CFG.out,'auth-xd.json'), s.frame);
    fs.writeFileSync(path.join(CFG.out,'ws-tx.url'), s.txUrl);
    fs.writeFileSync(path.join(CFG.out,'ws-xd.url'), s.xdUrl);
    fs.writeFileSync(path.join(CFG.out,'storage.json'), s.storage);
    const jwt = JSON.parse(Buffer.from(dd.wsToken.split('.')[1].replace(/-/g,'+').replace(/_/g,'/')+'==','base64').toString());
    log('OK user', jwt.username, '| frame', s.frame.length, 'B | wsToken', dd.wsToken.length, '| seed ->', CFG.out);
  } finally { await browser.close(); }
})().catch(e => { console.error('[FATAL]', e.message); process.exit(1); });
