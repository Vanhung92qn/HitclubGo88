// Persistent HITCLUB (or B52) session keeper. The brief cron relogin only RE-PUSHES the stored token; it never rotates it
// (verified: a reload leaves the token unchanged), so the token dies at its server-side TTL and the feed goes dark until a
// human captcha login. This instead keeps ONE browser open on v.hitclub.dealer 24/7 with the seeded token, so the client's own
// heartbeats (verifytoken / lobby) keep the session alive (sliding TTL), and re-pushes the current token to the monitor every
// couple of minutes. A persistent profile (userDataDir) ages the browser so a later credential re-login has a chance past
// reCAPTCHA. If the token ever stops verifying (inject 401), HITCLUB killed the session (TTL hit or a backend rotation) and a
// human re-login is still required — the keeper logs that and keeps trying so it recovers the moment a fresh token is seeded.
//
// Env: HIT_URL, HIT_SEED, INJECT_URL, WS_PROXY (socks5://u:p@h:p), ENVIROMENT (hit|b52), PROFILE_DIR, PUSH_MS, HEADLESS.
const { chromium } = require('playwright');
const fs = require('fs');

const CFG = {
  url: process.env.HIT_URL || 'https://v.hitclub.dealer/',
  seedFile: process.env.HIT_SEED || '/work/seed-hit/hit-seed.json',
  injectUrl: process.env.INJECT_URL || 'http://live-monitor:8899/api/live/hit-seed',
  proxy: process.env.WS_PROXY || 'socks5://live-gost:1080',
  enviroment: process.env.ENVIROMENT || 'hit',
  profileDir: process.env.PROFILE_DIR || '/work/hit-profile',
  pushMs: +(process.env.PUSH_MS || 120000),
  headless: process.env.HEADLESS !== '0',
};
const log = (...a) => console.log(new Date().toISOString(), '[HIT-KEEPER]', ...a);

function parseProxy(u) {
  if (!u) return null;
  const m = u.match(/^(https?|socks\d?):\/\/(?:([^:@]+):([^@]+)@)?([^:\/]+):(\d+)/);
  if (!m) return null;
  const p = { server: `${m[1]}://${m[4]}:${m[5]}` };
  if (m[2]) { p.username = m[2]; p.password = m[3]; }
  return p;
}

async function post(url, token) {
  try {
    const r = await fetch(url, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ token }) });
    return r.status;
  } catch (e) { return -1; }
}

async function oneSession() {
  const seed = JSON.parse(fs.readFileSync(CFG.seedFile, 'utf8'));
  const token = seed.accessToken;
  if (!token) throw new Error('no accessToken in ' + CFG.seedFile);
  log('keeping session alive with stored token (len', token.length + '), profile', CFG.profileDir);

  const launch = {
    headless: CFG.headless,
    args: ['--disable-blink-features=AutomationControlled', '--no-sandbox', '--disable-setuid-sandbox', '--disable-dev-shm-usage', '--disable-gpu'],
    viewport: { width: 1280, height: 800 }, locale: 'vi-VN',
    userAgent: 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36',
  };
  const proxy = parseProxy(CFG.proxy);
  if (proxy) { launch.proxy = proxy; }

  // A persistent context (keeps cookies/localStorage/reCAPTCHA reputation across restarts).
  const ctx = await chromium.launchPersistentContext(CFG.profileDir, launch);
  try {
    // Lighten the page so a 24/7 headless session stays stable: drop media/images/fonts (we only need the auth/session logic).
    await ctx.route(/\.(mp3|mp4|webm|ogg|png|jpg|jpeg|webp|gif|woff2?|ttf)(\?|$)/i, r => r.abort().catch(() => {}));
    await ctx.addInitScript((arg) => {
      try {
        localStorage.setItem('user_token', arg.tok);
        localStorage.setItem('token', arg.tok);
        localStorage.setItem('isAutoLogin', 'true');
        localStorage.setItem('available_to_login', 'true');
        localStorage.setItem('enviroment', arg.env);
      } catch (e) {}
    }, { tok: token, env: CFG.enviroment });

    const page = ctx.pages()[0] || await ctx.newPage();
    let crashed = false;
    page.on('crash', () => { crashed = true; });
    log('navigating', CFG.url);
    await page.goto(CFG.url, { waitUntil: 'load', timeout: 60000 }).catch(e => log('goto warn', e.message));

    let dead = 0;
    const start = Date.now();
    while (!crashed && !page.isClosed() && Date.now() - start < 6 * 60 * 60 * 1000) {
      await page.waitForTimeout(CFG.pushMs);
      if (crashed || page.isClosed()) break;
      const cur = await page.evaluate(() => localStorage.getItem('user_token') || localStorage.getItem('token') || '').catch(() => '');
      if (!cur) { log('no token in page (session lost); restarting'); break; }
      const st = await post(CFG.injectUrl, cur);
      if (st === 200) { dead = 0; log('alive — token re-verified & pushed'); }
      else {
        dead++; log('inject status', st, '(dead streak', dead + ')');
        // Operator re-seed adoption (fixes a re-login that otherwise takes up to 6h to stick): while THIS session's token
        // is failing, the inject endpoint is NOT rewriting the seed file (it 401s a dead token rather than persisting it).
        // So if the seed file's token has changed, a human seeded a FRESH token (F12/bookmarklet -> /api/live/hit-seed);
        // adopt it now by ending the session (the outer loop re-reads the file) instead of waiting for the 6h age cap.
        try {
          const latest = JSON.parse(fs.readFileSync(CFG.seedFile, 'utf8')).accessToken;
          if (latest && latest !== token) { log('operator re-seeded a fresh token while this one is failing; restarting to adopt it'); break; }
        } catch (e) {}
      }
      if (dead >= 5) { log('session appears DEAD (token no longer verifies) — a human re-login is required; keeping the page open to recover when a fresh token is seeded'); dead = 0; }
    }
    throw new Error(crashed ? 'page crashed' : (page.isClosed() ? 'page closed' : 'session age cap'));
  } finally {
    try { await ctx.close(); } catch (e) {}
  }
}

(async () => {
  log('HITCLUB keeper starting; url', CFG.url, 'inject', CFG.injectUrl);
  for (;;) {
    try { await oneSession(); } catch (e) { log('session ended:', e.message); }
    await new Promise(r => setTimeout(r, 10000));
  }
})();
