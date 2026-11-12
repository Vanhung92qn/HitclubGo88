// The live video's CSP guard (docs/THIET-KE-LIVE.md §6.3, C3a.2): the player site's CSP, read from deploy/caddy/Caddyfile, lets
// the page frame the OPERATOR's https player page (V-B: the Dealer video plays there, on a web domain that rotates), and opens
// nothing else for it. In a real Chromium, with the policy served on a document of our origin:
//   - an https iframe of another origin loads, with the allow attribute the patched client sets (#38), and 0 violations;
//   - an http iframe is refused (frame-src);
//   - the document's own fetch, WebSocket and media to that other origin stay refused (connect-src, media-src): framing the
//     operator's page opens none of them for us.
// Nothing leaves the machine: every request is answered by page.route.
//
// Usage: node e2e/live-video-csp.mjs [Caddyfile]
// Exit 0 = every check passed. A Caddyfile with frame-src back to 'self' must make it exit 1 (the mutation of C3a.2).
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';

const here = path.dirname(fileURLToPath(import.meta.url));
const caddyfile = path.resolve(process.argv[2] ?? path.join(here, '..', 'deploy', 'caddy', 'Caddyfile'));
const SITE_HOST = 'lab.test';
const OURS = `https://${SITE_HOST}`;
const OPERATOR = 'https://web.operator.test';
const OPERATOR_PAGE = `${OPERATOR}/internal/livestream_page/taixiulive_withautoplay_213_017d.html`;
const ALLOW = 'autoplay; fullscreen; encrypted-media';

// The player site's CSP: the one header line that names the wss origin (the admin site has its own), as Caddy sends it.
function playerSiteCsp(file) {
  const lines = fs.readFileSync(file, 'utf8').split('\n').map((l) => l.trim());
  const csp = lines.filter((l) => l.startsWith('Content-Security-Policy ') && l.includes("connect-src 'self' wss://"));
  if (csp.length !== 1) throw new Error(`expected one player-site CSP in ${file}, found ${csp.length}`);
  const value = csp[0].slice('Content-Security-Policy '.length).trim().replace(/^"|"$/g, '');
  return value.replaceAll('{$PLATFORM_SITE_HOST}', SITE_HOST);
}

const csp = playerSiteCsp(caddyfile);

const ourDocument = `<!doctype html><meta charset="utf-8"><title>live video csp</title>
<body>
<script src="/probe.js"></script>
</body>`;

// The document's own script (script-src 'self': no inline script under this CSP). It does what cc.WebView does on the web: an
// iframe, the allow attribute set before the src (K3), and the page URL as the patched client builds it.
const probe = `
const seen = [];
window.addEventListener('message', (e) => { if (e.data && e.data.kind === 'framed') seen.push({ origin: e.origin, ...e.data }); });
window.__seen = seen;
function frame(id, src) {
  const f = document.createElement('iframe');
  f.id = id;
  f.setAttribute('allow', ${JSON.stringify(ALLOW)});
  f.src = src;
  document.body.appendChild(f);
}
frame('operator', ${JSON.stringify(`${OPERATOR_PAGE}?stream-name=XpjSI-test&jwtoken=e30.e30.sig&isMuted=1`)});
frame('plain-http', 'http://web.operator.test/internal/livestream_page/plain.html');
fetch(${JSON.stringify(`${OPERATOR}/api/anything`)}).catch(() => {});
try { new WebSocket('wss://web.operator.test/ws'); } catch (e) {}
const v = document.createElement('video');
v.src = 'https://cdn.operator.test/live.mp4';
document.body.appendChild(v);
`;

// The operator's page: tells its parent it ran, and what it may do (autoplay through the allow attribute).
const operatorPage = `<!doctype html><meta charset="utf-8"><title>operator player</title><script>
const allows = document.featurePolicy ? document.featurePolicy.allowsFeature('autoplay') : null;
parent.postMessage({ kind: 'framed', href: location.href, allowsAutoplay: allows }, '*');
</script>`;

const results = [];
const check = (name, ok, detail = '') => {
  results.push({ name, ok });
  console.log(`${ok ? 'PASS' : 'FAIL'} ${name}${detail ? ` — ${detail}` : ''}`);
};

const browser = await chromium.launch({ headless: true });
let exitCode = 1;
try {
  const context = await browser.newContext({ ignoreHTTPSErrors: true });
  const violations = [];
  await context.exposeBinding('__cspViolation', (_source, v) => violations.push(v));
  // Injected by the browser, outside the page's CSP: every securitypolicyviolation of every frame.
  await context.addInitScript(() => {
    window.addEventListener('securitypolicyviolation', (e) => {
      window.__cspViolation({ directive: e.effectiveDirective, blocked: e.blockedURI, document: e.documentURI });
    });
  });
  const requests = [];
  await context.route('**/*', async (route) => {
    const url = new URL(route.request().url());
    requests.push(url.href);
    if (url.origin === OURS && url.pathname === '/') {
      return route.fulfill({ status: 200, contentType: 'text/html; charset=utf-8', headers: { 'Content-Security-Policy': csp }, body: ourDocument });
    }
    if (url.origin === OURS && url.pathname === '/probe.js') {
      return route.fulfill({ status: 200, contentType: 'text/javascript; charset=utf-8', headers: { 'Content-Security-Policy': csp }, body: probe });
    }
    if (url.href.startsWith(OPERATOR_PAGE)) {
      // The operator's own page, under its own (permissive) policy: our CSP is not its CSP.
      return route.fulfill({ status: 200, contentType: 'text/html; charset=utf-8', body: operatorPage });
    }
    return route.fulfill({ status: 200, contentType: 'text/plain', body: 'reached' });
  });

  const page = await context.newPage();
  await page.goto(`${OURS}/`, { waitUntil: 'load' });
  await page.waitForTimeout(1500);
  const seen = await page.evaluate(() => window.__seen);

  check('the served CSP is the Caddyfile\'s', /frame-src [^;]+/.test(csp), (csp.match(/frame-src [^;]+/) ?? [''])[0]);
  const framed = seen.find((s) => s.origin === OPERATOR);
  check('the operator\'s https player page loads in an iframe of our document', Boolean(framed),
    framed ? framed.href.split('?')[0] : 'no message from the framed page');
  check('the framed page may autoplay (allow attribute)', framed?.allowsAutoplay === true, `allowsAutoplay = ${framed?.allowsAutoplay}`);
  const frameViolations = violations.filter((v) => v.directive === 'frame-src' || v.directive === 'child-src');
  const httpsFrameRefused = frameViolations.filter((v) => v.blocked.startsWith('https:'));
  check('no https frame is refused', httpsFrameRefused.length === 0, httpsFrameRefused.map((v) => v.blocked).join(', '));
  check('an http frame is refused (frame-src)', frameViolations.some((v) => v.blocked.startsWith('http:')),
    `${frameViolations.length} frame violation(s)`);
  check('the document\'s fetch to the operator stays refused (connect-src)',
    violations.some((v) => v.directive === 'connect-src' && v.blocked.startsWith(OPERATOR)));
  check('the document\'s WebSocket to the operator stays refused (connect-src)',
    violations.some((v) => v.directive === 'connect-src' && v.blocked.startsWith('wss://web.operator.test')));
  check('the document\'s media from another origin stays refused (media-src)',
    violations.some((v) => v.directive === 'media-src' && v.blocked.startsWith('https://cdn.operator.test')));
  check('the framed page itself reported no violation (it runs under its own policy)',
    !violations.some((v) => (v.document ?? '').startsWith(OPERATOR)));
  // The guard saw what it checks: our document, its script and the framed page were all requested.
  check('the guard saw the document, its script and the framed page',
    requests.includes(`${OURS}/`) && requests.includes(`${OURS}/probe.js`) && requests.some((r) => r.startsWith(OPERATOR_PAGE)),
    `${requests.length} request(s)`);

  exitCode = results.every((r) => r.ok) ? 0 : 1;
} finally {
  await browser.close();
}

console.log(exitCode === 0 ? `OK: ${results.length} checks` : `FAILED: ${results.filter((r) => !r.ok).length} of ${results.length}`);
process.exit(exitCode);
