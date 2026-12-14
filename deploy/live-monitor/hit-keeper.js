// Persistent HITCLUB (or B52) session keeper. The brief cron relogin only RE-PUSHES the stored token; it never rotates it
// (verified: a reload leaves the token unchanged), so the token dies at its server-side TTL and the feed goes dark until a
// human captcha login. This instead keeps ONE browser open on the live domain 24/7 with a FULL localStorage seed (the matched
// user_token + fingerprint + crypto keys captured from a real logged-in profile), so the client's own auto-login + verify
// heartbeats keep the session alive (sliding TTL) AND roll the token themselves; the keeper re-pushes the current (rolled)
// token to the monitor every couple of minutes. A persistent profile (userDataDir) ages the browser and carries the rolled
// token across restarts. The FULL seed is applied seed-IF-ABSENT so a later-rolled token is never clobbered. If the token
// ever stops verifying (inject 401), the session died server-side; the keeper logs it and, if a human seeds a fresh token,
// adopts it in-page without waiting for the age cap.
//
// Env: HIT_URL, HIT_SEED, HIT_FULL_SEED (full localStorage dump json), INJECT_URL, WS_PROXY (socks5://u:p@h:p),
//      ENVIROMENT (hit|b52), PROFILE_DIR, PUSH_MS, HEADLESS.
const { chromium } = require('playwright');
const fs = require('fs');
const { paceFrames, capFrames, shmArgs } = require('./chrome-light');

const CFG = {
  url: process.env.HIT_URL || 'https://v.hitclub.dealer/',
  seedFile: process.env.HIT_SEED || '/work/seed-hit/hit-seed.json',
  fullSeedFile: process.env.HIT_FULL_SEED || '/work/seed-hit/hit-localstorage.json',
  injectUrl: process.env.INJECT_URL || 'http://live-monitor:8899/api/live/hit-seed',
  proxy: process.env.WS_PROXY || 'socks5://live-gost:1080',
  enviroment: process.env.ENVIROMENT || 'hit',
  profileDir: process.env.PROFILE_DIR || '/work/hit-profile',
  pushMs: +(process.env.PUSH_MS || 120000),
  headless: process.env.HEADLESS !== '0',
};
const FRAME_CAP = +(process.env.FRAME_CAP ?? 4); // frames/sec while the session is alive; 0 = the browser's own pace (boot/recover)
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

function readJson(path) {
  try { return JSON.parse(fs.readFileSync(path, 'utf8')); } catch (e) { return null; }
}

async function oneSession() {
  const seed = readJson(CFG.seedFile) || {};
  const opToken = seed.accessToken || '';           // operator-pushed token (fallback / adopt source)
  const fullSeed = (fs.existsSync(CFG.fullSeedFile) && readJson(CFG.fullSeedFile)) || {};
  // The matched token lives in the full localStorage dump (its fingerprint + crypto keys were captured with it); prefer it.
  const seedToken = (fullSeed.user_token && fullSeed.user_token.length) ? fullSeed.user_token : opToken;
  if (!seedToken) throw new Error('no token: neither full-seed user_token nor accessToken in ' + CFG.seedFile);
  log('keeping session alive (seed token len', seedToken.length, '| full-seed keys', Object.keys(fullSeed).length + '), profile', CFG.profileDir);

  const launch = {
    headless: CFG.headless,
    args: ['--disable-blink-features=AutomationControlled', '--no-sandbox', '--disable-setuid-sandbox', ...shmArgs(), '--disable-gpu'],
    viewport: { width: 1280, height: 800 }, locale: 'vi-VN',
    userAgent: 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36',
  };
  const proxy = parseProxy(CFG.proxy);
  if (proxy) { launch.proxy = proxy; }

  // A persistent context (keeps cookies/localStorage/reCAPTCHA reputation across restarts). Chrome's profile lock names the
  // host it was taken on; a re-created container is a new host, so drop a stale lock first (this process is its only user).
  for (const f of ['SingletonLock', 'SingletonSocket', 'SingletonCookie']) { try { fs.rmSync(`${CFG.profileDir}/${f}`, { force: true }); } catch (e) {} }
  const ctx = await chromium.launchPersistentContext(CFG.profileDir, launch);
  try {
    // Lighten the page so a 24/7 headless session stays stable: drop live media/stream only; KEEP images/fonts (the Cocos
    // client stalls its boot before the auth/verify step without them, so the seeded session never logs in).
    await ctx.route(/\.(mp3|mp4|webm|ogg|m3u8|ts|flv)(\?|$)/i, r => r.abort().catch(() => {}));
    await ctx.addInitScript((arg) => {
      try {
        // Seed every captured localStorage key ONCE (fresh profile), seed-if-absent so nothing the client later rolls
        // (above all a refreshed user_token) is ever clobbered. This carries the fingerprint + crypto keys the old
        // 5-key seed was missing, which is why verify/auto-login now succeeds headless from the proxy IP.
        const full = arg.full || {};
        for (const k in full) {
          const v = full[k];
          if (v !== '' && v != null && localStorage.getItem(k) === null) localStorage.setItem(k, v);
        }
        // Essentials, in case no full dump was provided (e.g. first B52 run before its dump exists).
        if (localStorage.getItem('user_token') === null) localStorage.setItem('user_token', arg.tok);
        if (localStorage.getItem('enviroment') === null) localStorage.setItem('enviroment', arg.env);
        if (localStorage.getItem('available_to_login') === null) localStorage.setItem('available_to_login', 'true');
      } catch (e) {}
    }, { full: fullSeed, tok: seedToken, env: CFG.enviroment });
    // Pace the page's rendering: the Cocos lobby asks for ~60 software-drawn frames/sec (~3 cores with no GPU on this box).
    // paceFrames wraps requestAnimationFrame now, before any page script; capFrames (in the loop) sets the cap once the
    // session is confirmed alive, so boot/verify still runs at full pace.
    await ctx.addInitScript(paceFrames);

    const page = ctx.pages()[0] || await ctx.newPage();
    let crashed = false;
    page.on('crash', () => { crashed = true; });
    // Read-only heartbeat trace: shows whether the seeded session is accepted (verify 200) or the client had to fall back to a
    // credential re-login (login.aspx appears = the seed was rejected / the session died). Tags only, no URLs (no host leak).
    page.on('response', r => {
      try {
        const u = r.url();
        const tag = /login\.aspx/i.test(u) ? 'LOGIN.ASPX' : /verify/i.test(u) ? 'verify' : /lobby\/info/i.test(u) ? 'lobby' : null;
        if (tag) log('net', tag, r.status());
      } catch (e) {}
    });
    log('navigating', CFG.url);
    await page.goto(CFG.url, { waitUntil: 'load', timeout: 60000 }).catch(e => log('goto warn', e.message));

    let dead = 0;
    let current = seedToken;                 // the token this session last pushed/adopted
    const start = Date.now();
    while (!crashed && !page.isClosed() && Date.now() - start < 6 * 60 * 60 * 1000) {
      await page.waitForTimeout(CFG.pushMs);
      if (crashed || page.isClosed()) break;
      const cur = await page.evaluate(() => localStorage.getItem('user_token') || localStorage.getItem('token') || '').catch(() => '');
      if (!cur) { log('no token in page (session lost); restarting'); break; }
      if (cur !== current) { log('client rolled the token (len', cur.length + ')'); current = cur; }
      const st = await post(CFG.injectUrl, cur);
      if (st === 200) { dead = 0; log('alive — token re-verified & pushed'); }
      else {
        dead++; log('inject status', st, '(dead streak', dead + ')');
        // Operator re-seed adoption: while THIS session's token is failing, the inject endpoint is NOT rewriting the seed
        // file (it 401s a dead token). So if the seed file's token changed, a human seeded a FRESH token; adopt it IN-PAGE
        // on this persistent profile (a plain restart would not re-seed, because seeding is if-absent) and reload.
        const latest = (readJson(CFG.seedFile) || {}).accessToken;
        if (latest && latest !== current) {
          log('operator re-seeded a fresh token while this one is failing; adopting it in-page');
          await page.evaluate((t) => { try { localStorage.setItem('user_token', t); localStorage.setItem('token', t); } catch (e) {} }, latest);
          current = latest; dead = 0;
          await page.reload({ waitUntil: 'load', timeout: 60000 }).catch(() => {});
          continue;
        }
      }
      if (dead >= 5) { log('session appears DEAD (token no longer verifies) — a human re-login is required; keeping the page open to recover when a fresh token is seeded'); dead = 0; }
      // Throttle rendering only while the session verifies; lift the cap otherwise so a boot/re-verify/recover runs full pace.
      await capFrames(page, st === 200 ? FRAME_CAP : 0);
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
