// Stand-in for the platform, used ONLY by self-test.mjs to prove that every assertion of boot-to-login.mjs fires. It never
// touches production. It serves a tiny page whose script issues the requests the real client issues while booting to the
// login screen, in the same order (Client: WebDownloadingView.ts:304-317, BEConfigLoaderView.ts:275-313 and 444-479,
// ForceUpdateHandler.ts:44-48), behind the same kind of lab gate (HTTP basic auth on the static paths only) and the same
// kind of CSP ('self' only, no inline script). A mutation adds exactly one deliberate fault.
import crypto from 'node:crypto';
import http from 'node:http';

// Throwaway credentials of this local stub, not a secret: the self-test passes them to the harness like the real gate's.
export const STUB_USER = 'stub-user';
export const STUB_PASSWORD = 'stub-password';

export const MUTATIONS = [
  'baseline', 'csp-meta', 'aborted', 'foreign', 'invalid-host', 'invalid-host-open', 'data-url', 'blob-url', 'csp-inline',
  'no-csp', 'csp-unsafe-inline', 'http-404', 'net-fail', 'ws-fail', 'page-error', 'late-jackpot', 'no-jackpot',
  'jackpot-code', 'regdis-status',
  'no-livestream', 'order', 'config-chain', 'service-worker', 'shared-worker', 'tracking', 'fast-poll', 'rest-poll',
  'few-requests', 'no-settings',
];

const API_PATH = /^\/(gw|api100|pay|mission|ca)(\/|$)|^\/id(\/|$)/; // not behind the gate, as in production
const BUNDLE_MD5 = crypto.createHash('md5').update('base').digest('hex');
const VERSION = 'ab12c';
const FOREIGN_HOST = '127.0.0.2'; // another origin served by this same server (127.0.0.0/8 is loopback)

// The policy, or null when the mutation serves none. Without frame-ancestors when delivered by <meta> (ignored there).
function csp(mutation, port, forMeta = false) {
  if (mutation === 'no-csp') return null;
  const connect = ["'self'", `ws://127.0.0.1:${port}`]; // like production: 'self' + the WebSocket of our own host
  if (mutation === 'foreign') connect.push(`http://${FOREIGN_HOST}:${port}`); // the request really leaves
  if (mutation === 'invalid-host-open') connect.push('https://khong-cau-hinh.invalid'); // the request really leaves
  if (mutation === 'data-url') connect.push('data:');
  if (mutation === 'blob-url') connect.push('blob:');
  const script = mutation === 'csp-unsafe-inline' ? "script-src 'self' 'unsafe-inline'" : "script-src 'self'";
  return ["default-src 'self'", script, `connect-src ${connect.join(' ')}`, "img-src 'self'", "style-src 'self'",
    "worker-src 'self'", "object-src 'none'", "base-uri 'self'", ...(forMeta ? [] : ["frame-ancestors 'none'"])].join('; ');
}

function indexHtml(mutation, port) {
  const inline = mutation === 'csp-inline' ? "\n<script>document.title = 'inline script';</script>" : '';
  const meta = mutation === 'csp-meta'
    ? `\n<meta http-equiv="Content-Security-Policy" content="${csp(mutation, port, true).replace(/'/g, '&#39;')}">` : '';
  return `<!doctype html>
<html lang="en">
<head>
<meta charset="utf-8">${meta}
<title>e2e stub</title>${inline}
<script src="boot.js" defer></script>
</head>
<body>
<p id="state">booting (stub)</p>
</body>
</html>
`;
}

function bootJs(mutation, port) {
  return `'use strict';
// Stand-in client (e2e/stub/server.mjs). Mutation: ${mutation}
const MUTATION = ${JSON.stringify(mutation)};
const BUNDLE = ${JSON.stringify(`rs/bundles/base-${BUNDLE_MD5}/`)};
const FOREIGN = ${JSON.stringify(`http://${FOREIGN_HOST}:${port}/rs/foreign.json`)};

function xhr(method, url, body) {
  return new Promise((resolve) => {
    const request = new XMLHttpRequest();
    request.open(method, url, true);
    request.onloadend = () => {
      let json = null;
      try { json = JSON.parse(request.responseText); } catch (e) { json = null; }
      resolve(json);
    };
    request.send(body === undefined ? null : body);
  });
}
const get = (url) => fetch(url).then((r) => r.text()).catch(() => null);
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

async function boot() {
  const files = ['endpoints.json', 'rs/bundles/bundle_config.json?time=' + Date.now(), BUNDLE + 'config.${VERSION}.json'];
  if (MUTATION !== 'no-settings') files.push('src/settings.${VERSION}.json');
  const imports = MUTATION === 'few-requests' ? 20 : 60;
  for (let i = 0; i < imports; i += 1) files.push(BUNDLE + 'import/' + i + '.json');
  await Promise.all(files.map(get));

  if (MUTATION === 'foreign') await get(FOREIGN);
  if (MUTATION.startsWith('invalid-host')) await get('https://khong-cau-hinh.invalid/ws_mini_binary');
  if (MUTATION === 'data-url') await get('data:application/json,%7B%7D');
  if (MUTATION === 'blob-url') await get(URL.createObjectURL(new Blob(['{}'], { type: 'application/json' })));
  if (MUTATION === 'http-404') await get('rs/missing.png');
  if (MUTATION === 'net-fail') await get('rs/broken.json');
  if (MUTATION === 'ws-fail') new WebSocket('ws://' + location.host + '/ws/nowhere');
  if (MUTATION === 'aborted') {
    const slow = new XMLHttpRequest();
    slow.open('GET', 'rs/slow.json', true);
    slow.send();
    setTimeout(() => slow.abort(), 200);
  }
  if (MUTATION === 'tracking') await xhr('POST', 'gw/tracking', '{"action":1}');
  if (MUTATION === 'service-worker') await navigator.serviceWorker.register('sw.js').catch(() => null);
  if (MUTATION === 'shared-worker') new SharedWorker('shared-worker.js');
  if (MUTATION === 'page-error') setTimeout(() => { throw new Error('stub: deliberate uncaught error'); }, 0);

  const regdisUrl = 'gw/distributor?command=regdis&bundle=stub.bundle&appName=stubprod';
  const getBidUrl = (distId, appId) => 'gw/acs?command=get-bid&distId=' + distId + '&versionId=1&platformId=4&appId=' + appId;
  if (MUTATION === 'order') {
    await xhr('GET', getBidUrl('stub-dist', 'stub-app'));
    await xhr('GET', regdisUrl);
  } else {
    const regdis = await xhr('GET', regdisUrl);
    const data = (regdis && regdis.data) || {};
    await xhr('GET', getBidUrl(MUTATION === 'config-chain' ? 'other-dist' : data.distId, data.applicationId));
  }
  if (MUTATION === 'late-jackpot') await sleep(11000);
  if (MUTATION !== 'no-jackpot') await xhr('GET', 'api100/gameapi/public/jackpot/all');
  document.getElementById('state').textContent = 'login screen (stub)';

  setInterval(() => get('rs/bundles/bundle_config.json?time=' + Date.now()), MUTATION === 'fast-poll' ? 10000 : 60000);
  if (MUTATION === 'rest-poll') setInterval(() => xhr('GET', 'api100/gameapi/public/jackpot/all'), 30000);
}
boot();
`;
}

function api(mutation, url) {
  const command = url.searchParams.get('command');
  if (url.pathname === '/gw/distributor' && command === 'regdis') {
    return { status: mutation === 'regdis-status' ? 1 : 0, data: { distId: 'stub-dist', applicationId: 'stub-app' } };
  }
  if (url.pathname === '/gw/acs' && command === 'get-bid') {
    const config = { gameRulesUrl: '', servers: [], services: {} };
    if (mutation !== 'no-livestream') config.livestreamConfigs = { enable_popup_phissing: false, enable_popup_idol: false };
    return { status: 0, data: { config } };
  }
  if (url.pathname === '/gw/tracking') return { status: 0 };
  if (url.pathname === '/api100/gameapi/public/jackpot/all') {
    return { code: mutation === 'jackpot-code' ? 1 : 0, data: { jackpots: [] } };
  }
  return null;
}

function staticFile(mutation, port, pathname) {
  const js = 'text/javascript; charset=utf-8';
  const json = 'application/json; charset=utf-8';
  if (pathname === '/' || pathname === '/index.html') return [indexHtml(mutation, port), 'text/html; charset=utf-8'];
  if (pathname === '/boot.js') return [bootJs(mutation, port), js];
  if (pathname === '/sw.js') return ["self.addEventListener('install', () => self.skipWaiting());\n", js];
  if (pathname === '/shared-worker.js') return ['self.onconnect = () => {};\n', js];
  if (pathname === '/endpoints.json') return ['{}', json];
  if (pathname === `/src/settings.${VERSION}.json`) return [JSON.stringify({ assets: { bundleVers: { base: VERSION } } }), json];
  if (pathname === '/rs/bundles/bundle_config.json') return [JSON.stringify({ base: { md5: BUNDLE_MD5, version: VERSION } }), json];
  const prefix = `/rs/bundles/base-${BUNDLE_MD5}/`;
  if (pathname === `${prefix}config.${VERSION}.json`) return [JSON.stringify({ name: 'base', importBase: 'import' }), json];
  const m = pathname.startsWith(`${prefix}import/`) && /^(\d+)\.json$/.exec(pathname.slice(prefix.length + 7));
  if (m && Number(m[1]) < 60) return [JSON.stringify({ n: Number(m[1]) }), json];
  if (pathname === '/rs/foreign.json') return ['{}', json];
  return null;
}

export function startStub({ mutation = 'baseline', host = '0.0.0.0', port = 0 } = {}) {
  if (!MUTATIONS.includes(mutation)) throw new Error(`unknown mutation ${mutation}`);
  const expectedAuth = `Basic ${Buffer.from(`${STUB_USER}:${STUB_PASSWORD}`).toString('base64')}`;
  const stats = { requests: 0, challenged: 0 }; // proves the gate really challenged the browser
  const server = http.createServer((req, res) => {
    stats.requests += 1;
    const url = new URL(req.url, 'http://stub.invalid');
    const local = server.address().port;
    const headers = { 'Cache-Control': 'no-store', 'X-Content-Type-Options': 'nosniff' };
    const policy = mutation === 'csp-meta' ? null : csp(mutation, local);
    if (policy) headers['Content-Security-Policy'] = policy;
    const send = (status, body, type) => {
      res.writeHead(status, { ...headers, 'Content-Type': type });
      res.end(body);
    };
    if (url.pathname === '/rs/foreign.json') headers['Access-Control-Allow-Origin'] = '*';
    // The lab gate: basic auth on the static paths only. The foreign origin has no credentials in the browser.
    if (!API_PATH.test(url.pathname) && url.pathname !== '/rs/foreign.json' && req.headers.authorization !== expectedAuth) {
      // Only the browser counts: the harness's own unauthenticated probe (Node) must not satisfy the gate proof.
      if (/Chrome\//.test(req.headers['user-agent'] ?? '')) stats.challenged += 1;
      res.writeHead(401, { ...headers, 'WWW-Authenticate': 'Basic realm="lab"', 'Content-Type': 'text/plain' });
      res.end('authentication required');
      return;
    }
    if (url.pathname === '/rs/broken.json') {
      req.socket.destroy(); // no HTTP answer at all
      return;
    }
    if (url.pathname === '/rs/slow.json') {
      setTimeout(() => send(200, '{}', 'application/json; charset=utf-8'), 2000); // the page aborts it before
      return;
    }
    const body = api(mutation, url);
    if (body) {
      send(200, JSON.stringify(body), 'application/json; charset=utf-8');
      return;
    }
    const file = req.method === 'GET' ? staticFile(mutation, local, url.pathname) : null;
    if (file) send(200, file[0], file[1]);
    else send(404, 'not found', 'text/plain');
  });
  return new Promise((resolve, reject) => {
    server.once('error', reject);
    server.listen(port, host, () => resolve({
      port: server.address().port,
      stats: () => ({ ...stats }),
      close: () => new Promise((done) => {
        server.closeAllConnections();
        server.close(() => done());
      }),
    }));
  });
}
