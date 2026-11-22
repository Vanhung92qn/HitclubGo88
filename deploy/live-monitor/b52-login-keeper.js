// B52 one-time manual login + 24/7 keeper (headful, shown over noVNC).
// The B52 token dies at its server-side TTL and headless relogin cannot revive a fully-dead session (captcha).
// So: open play.b52r.club in a VPS browser the operator logs into once via noVNC; the moment a fresh "13-" token
// appears in localStorage, push it to the monitor's /api/live/b52-seed; then hold the session open forever,
// re-reading + re-pushing the token every couple of minutes (sliding TTL), exactly like hit-keeper for HITCLUB.
const { chromium } = require('playwright');
const { paceFrames, capFrames, shmArgs } = require('./chrome-light');
const URL = process.env.B52_URL || 'https://play.b52r.club/';
const INJECT = process.env.INJECT_URL || 'http://live-monitor:8899/api/live/b52-seed';
const PROXY = process.env.WS_PROXY || 'socks5://live-gost:1080';
const PROFILE = process.env.PROFILE_DIR || '/work/b52-profile';
const PUSH_MS = +(process.env.PUSH_MS || 120000);
const PREFIX = process.env.TOKEN_PREFIX || '13-';   // HITCLUB "1-", B52 "13-"
const TAG = process.env.KEEPER_TAG || 'B52-KEEPER';
const FRAME_CAP = +(process.env.FRAME_CAP ?? 4); // frames a second while the session is alive; 0 = the browser's own pace
const log = (...a) => console.log(new Date().toISOString(), '[' + TAG + ']', ...a);

function parseProxy(u) {
  const m = u && u.match(/^(socks\d?|https?):\/\/(?:([^:@]+):([^@]+)@)?([^:/]+):(\d+)/);
  if (!m) return null;
  const p = { server: `${m[1]}://${m[4]}:${m[5]}` };
  if (m[2]) { p.username = m[2]; p.password = m[3]; }
  return p;
}
async function push(tok) {
  try {
    const r = await fetch(INJECT, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ token: tok }) });
    return r.status + ' ' + (await r.text()).slice(0, 80);
  } catch (e) { return 'ERR ' + String(e).slice(0, 60); }
}

(async () => {
  const launch = {
    headless: false,
    args: ['--no-sandbox', '--disable-setuid-sandbox', ...shmArgs(), '--disable-gpu', '--disable-blink-features=AutomationControlled', '--autoplay-policy=no-user-gesture-required'],
    viewport: { width: 960, height: 600 }, locale: 'vi-VN',
    userAgent: 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36',
  };
  const p = parseProxy(PROXY);
  if (p) launch.proxy = p;
  const ctx = await chromium.launchPersistentContext(PROFILE, launch);
  await ctx.addInitScript(paceFrames); // before the goto below, so the first page load carries it too
  const page = ctx.pages()[0] || await ctx.newPage();
  await page.goto(URL, { waitUntil: 'domcontentloaded', timeout: 60000 }).catch(() => {});
  log('opened', URL, '— log in via noVNC; waiting for a', PREFIX, 'token…');
  let last = '', lastPush = 0, alive = false;
  for (;;) {
    await new Promise(r => setTimeout(r, 6000));
    let tok = '';
    try { tok = await page.evaluate(() => localStorage.getItem('user_token') || localStorage.getItem('token') || ''); } catch (e) {}
    if (tok && tok.startsWith(PREFIX)) {
      const now = Date.now();
      if (tok !== last || now - lastPush > PUSH_MS) {
        const r = await push(tok); lastPush = now;
        alive = /^200/.test(r);
        if (alive) { last = tok; log('token pushed -> b52-seed', r); }
        else log('push not accepted:', r);
      }
    } else alive = false;
    // A live session only needs holding, so the page draws a few frames a second. A dead one (no token, or the monitor
    // refuses it — the token stays in localStorage after the session dies) may need a human on noVNC: back to full pace.
    // Re-applied every pass, so a reload or a new frame gets it within 6 s.
    await capFrames(page, alive ? FRAME_CAP : 0);
  }
})();
