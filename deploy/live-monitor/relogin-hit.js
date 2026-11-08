// HITCLUB headless re-login (docs/NHIEM-VU-GAME-LIVESTREAM.md — the third live operator). HITCLUB's login needs a human
// captcha, so it cannot be driven headlessly like Sunwin. BUT a stored token + isAutoLogin makes the client AUTO-LOGIN with
// NO captcha (verified 2026-11-08: a reload on v.hitclub.dealer re-auths to a fresh token). So this keeps the account alive
// headlessly: seed localStorage with the CURRENT token, let the client auto-login to a FRESH token, and push it to the
// monitor's inject endpoint. The token self-chains (each run uses the last token to get the next); only a FULL session
// death (auto-login stops working) needs a human captcha again — then the operator re-seeds via the browser bookmarklet.
//
// Env: HIT_URL, HIT_SEED (path to hit-seed.json the monitor reads), INJECT_URL, WS_PROXY (socks5://u:p@h:p), BOOT_MS, HEADLESS.
const { chromium } = require('playwright');
const fs = require('fs');

const CFG = {
  url: process.env.HIT_URL || 'https://v.hitclub.dealer/',
  seedFile: process.env.HIT_SEED || '/work/seed-hit/hit-seed.json',
  injectUrl: process.env.INJECT_URL || 'http://live-monitor:8899/api/live/hit-seed',
  proxy: process.env.WS_PROXY || '',
  bootMs: +(process.env.BOOT_MS || 32000),
  headless: process.env.HEADLESS !== '0',
  // The brand env key the client reads to pick its backend (HITCLUB 'hit', B52 'b52'). Same Cocos 2.1.3 client, so this one
  // script drives both operators' captcha-free auto-login — only the URL, seed file, inject endpoint and this key differ.
  enviroment: process.env.ENVIROMENT || 'hit',
};
const log = (...a) => console.log(new Date().toISOString(), '[HIT-RELOGIN]', ...a);

function parseProxy(u) {
  if (!u) return null;
  const m = u.match(/^(https?|socks\d?):\/\/(?:([^:@]+):([^@]+)@)?([^:\/]+):(\d+)/);
  if (!m) return null;
  const p = { server: `${m[1]}://${m[4]}:${m[5]}` };
  if (m[2]) { p.username = m[2]; p.password = m[3]; }
  return p;
}

(async () => {
  const seed = JSON.parse(fs.readFileSync(CFG.seedFile, 'utf8'));
  const token = seed.accessToken;
  if (!token) throw new Error('no accessToken in ' + CFG.seedFile);
  log('seeding auto-login with the stored token (len', token.length + ')');

  const launch = { headless: CFG.headless,
    args: ['--disable-blink-features=AutomationControlled', '--no-sandbox', '--disable-setuid-sandbox', '--disable-dev-shm-usage', '--disable-gpu'] };
  const proxy = parseProxy(CFG.proxy);
  if (proxy) { launch.proxy = proxy; log('proxy', proxy.server); }
  const browser = await chromium.launch(launch);
  try {
    const ctx = await browser.newContext({ viewport: { width: 1280, height: 800 }, locale: 'vi-VN',
      userAgent: 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36' });
    // Pre-seed localStorage BEFORE any page script runs, so the client auto-logs-in with it (captcha-free).
    await ctx.addInitScript((arg) => {
      try {
        localStorage.setItem('user_token', arg.tok);
        localStorage.setItem('token', arg.tok);
        localStorage.setItem('isAutoLogin', 'true');
        localStorage.setItem('available_to_login', 'true');
        localStorage.setItem('enviroment', arg.env);
      } catch (e) {}
    }, { tok: token, env: CFG.enviroment });
    const page = await ctx.newPage();
    log('navigating', CFG.url);
    await page.goto(CFG.url, { waitUntil: 'load', timeout: 60000 }).catch(e => log('goto warn', e.message));
    log('booting', CFG.bootMs, 'ms for auto-login...');
    await page.waitForTimeout(CFG.bootMs);

    // The fresh token after auto-login (it may be rotated, or the same token with the session kept alive — either is fine).
    const fresh = await page.evaluate(() => localStorage.getItem('user_token') || localStorage.getItem('token') || '');
    if (!fresh) throw new Error('no token after auto-login (session may be dead; needs a browser re-seed)');
    log('fresh token len', fresh.length, fresh === token ? '(unchanged — session kept alive)' : '(rotated)');

    // Push it to the monitor's inject endpoint. We hit the monitor DIRECTLY on the docker network (no proxy, no mixed-content
    // from the https page), and the endpoint re-verifies the token by minting (server-side, with the required Origin) before
    // it writes hit-seed.json — so a dead token never overwrites a good seed.
    const res = await fetch(CFG.injectUrl, {
      method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ token: fresh }),
    });
    log('inject status', res.status);
    if (res.status !== 200) { throw new Error('inject did not succeed: ' + res.status); }
    log('OK — hit-seed refreshed');
  } finally {
    await browser.close();
  }
})().catch(e => { console.error('[FATAL]', e.message); process.exit(1); });
