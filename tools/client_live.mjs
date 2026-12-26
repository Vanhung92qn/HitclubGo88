#!/usr/bin/env node
// Plays a portal's client that is not released yet, in this machine's browser, against the portal's real server.
//
//   node tools/client_live.mjs <hitclub|go88>                 the Preview of the Cocos editor that has this portal's client open
//   node tools/client_live.mjs <hitclub|go88> --from URL|DIR  another Preview, or a build folder (the one holding index.html)
//
// The page is at a fixed address: http://127.0.0.1:7500 for Hitclub, :7501 for Go88. Bets made there are real bets of the portal's ledger.
//
//   - The paths the portal's door gives the server (every "@name path" of deploy/portal/Caddyfile, read at start) go to the portal, REST
//     and sockets, with the portal's own Host and Origin. Everything else comes from the client's source.
//   - What the server writes with its own address (the profile, Volta's setting) is rewritten to this one. Ban Ca's 1006 names the desk's
//     socket inside a frame: a WebSocket the page opens on the portal's address is opened here instead, by a script put in the page.
//   - /socket.io is the game's (Xi Dach 2422). Preview's own use of it, reloading the page after a compile, is off: press F5.
//   - The server's cross-site check sees the portal's Origin whatever page asked, so this does it: 127.0.0.1 alone, by its own address, and
//     no request from another page. No cookie goes out. Nothing of a request is logged but its method and path when it fails.
//   - No CSP here: Preview's page has inline scripts. A build is still checked under the portal's CSP before it is released.
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import http from 'node:http';
import https from 'node:https';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const PORTALS = {
  hitclub: { port: 7500, host: 'hitclub.varder4.online', project: 'hitclub' },
  go88: { port: 7501, host: 'go88.varder4.online', project: 'go88-m1' },
};
const MIME = {
  '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.css': 'text/css; charset=utf-8', '.json': 'application/json',
  '.wasm': 'application/wasm', '.png': 'image/png', '.jpg': 'image/jpeg', '.jpeg': 'image/jpeg', '.gif': 'image/gif', '.webp': 'image/webp',
  '.svg': 'image/svg+xml', '.ttf': 'font/ttf', '.woff': 'font/woff', '.woff2': 'font/woff2', '.mp3': 'audio/mpeg', '.ogg': 'audio/ogg',
  '.wav': 'audio/wav', '.mp4': 'video/mp4', '.txt': 'text/plain; charset=utf-8',
};
const HOP = new Set(['connection', 'keep-alive', 'proxy-authenticate', 'proxy-authorization', 'proxy-connection', 'te', 'trailer',
  'transfer-encoding', 'upgrade']);
// Headers of the portal's door that speak of its https site, not of this page.
const DOOR = new Set(['content-security-policy', 'strict-transport-security', 'alt-svc', 'set-cookie']);

const [name, flag, value, ...rest] = process.argv.slice(2);
const portal = Object.hasOwn(PORTALS, name ?? '') ? PORTALS[name] : null;
if (!portal || (flag !== undefined && (flag !== '--from' || !value)) || rest.length > 0) {
  console.error('usage: node tools/client_live.mjs <hitclub|go88> [--from <preview url | build folder>]');
  process.exit(2);
}
const fromBuild = value !== undefined && !/^https?:\/\//.test(value);
let preview = value !== undefined && !fromBuild ? new URL(value) : null;
const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const own = `127.0.0.1:${portal.port}`;

const doorPaths = [...fs.readFileSync(path.join(root, 'deploy/portal/Caddyfile'), 'utf8').matchAll(/^\s*@\w+ path (.+)$/gm)]
  .flatMap((m) => m[1].trim().split(/\s+/));
if (!doorPaths.includes('/ws/card') || !doorPaths.includes('/socket.io/*')) throw new Error('deploy/portal/Caddyfile: the door\'s paths were not read');
const isServer = (p) => doorPaths.some((d) => (d.endsWith('*') ? p.startsWith(d.slice(0, -1)) : p === d));

// The files a build takes from the client's build-templates (app-config.json above all): Preview does not serve them.
let templates = null;
if (!fromBuild) {
  const common = execFileSync('git', ['-C', root, 'rev-parse', '--path-format=absolute', '--git-common-dir'], { encoding: 'utf8' }).trim();
  templates = path.join(path.dirname(common), 'Client', portal.project, 'build-templates', 'web-mobile');
  if (!fs.existsSync(path.join(templates, 'app-config.json'))) throw new Error(`${templates}: no app-config.json`);
} else if (!fs.existsSync(path.join(value, 'index.html'))) {
  throw new Error(`${value}: no index.html, not a build folder`);
}

const toOwn = (text) => text.replaceAll(`https://${portal.host}`, `http://${own}`).replaceAll(`wss://${portal.host}`, `ws://${own}`);
const pageScript = `<script>(function () {
  var far = ${JSON.stringify(`wss://${portal.host}`)}, near = ${JSON.stringify(`ws://${own}`)};
  window.WebSocket = new Proxy(window.WebSocket, { construct: function (target, args) {
    var url = String(args[0]);
    if (url === far || url.indexOf(far + '/') === 0) args[0] = near + url.slice(far.length);
    return Reflect.construct(target, args);
  } });
  ${fromBuild ? '' : 'window.dkm = "";'}
})();</script>`;
// Preview's toolbar off: the game fills the window, as released. dkm: lib/boot.js of the build's page sets it, the login request reads it.
const pageStyle = fromBuild ? '' : '<style>.toolbar { display: none !important; }</style>';
const page = (html) => html.replace(/<head[^>]*>/i, (head) => head + pageScript + pageStyle);
const NO_RELOAD = 'window.io = function () { var s = { on: function () { return s; }, emit: function () { return s; } }; return s; };';

const pathOf = (req) => { try { return new URL(req.url, `http://${own}`).pathname; } catch { return null; } };
const isOurs = (req) => req.headers.host === own && (req.headers.origin === undefined || req.headers.origin === `http://${own}`);
const failed = (req, error) => console.error(`${req.method} ${pathOf(req)}: ${error.code ?? error.message}`);

function send(res, status, body, type) {
  res.writeHead(status, { 'content-type': type, 'content-length': Buffer.byteLength(body), 'cache-control': 'no-cache' });
  res.end(res.req.method === 'HEAD' ? undefined : body);
}

function fileUnder(folder, pathname) {
  let wanted;
  try { wanted = path.resolve(folder, `.${decodeURIComponent(pathname)}`); } catch { return null; }
  if (!wanted.startsWith(path.resolve(folder) + path.sep)) return null;
  return fs.existsSync(wanted) && fs.statSync(wanted).isFile() ? wanted : null;
}

const sendFile = (res, file) => send(res, 200, fs.readFileSync(file), MIME[path.extname(file).toLowerCase()] ?? 'application/octet-stream');

function toPortal(req) {
  const headers = {};
  for (const [key, v] of Object.entries(req.headers)) if (!HOP.has(key) && key !== 'cookie' && key !== 'accept-encoding') headers[key] = v;
  headers.host = portal.host;
  if (headers.origin) headers.origin = `https://${portal.host}`;
  if (headers.referer) headers.referer = `https://${portal.host}/`;
  return { host: portal.host, servername: portal.host, port: 443, method: req.method, path: req.url, headers };
}

function relayHeaders(up) {
  const headers = {};
  for (const [key, v] of Object.entries(up.headers)) if (!HOP.has(key) && !DOOR.has(key)) headers[key] = v;
  return headers;
}

const agent = new https.Agent({ keepAlive: true });

// One request in, one request out: a call that fails is never sent again (it may have moved money).
function askPortal(req, res) {
  const out = https.request({ ...toPortal(req), agent }, (up) => {
    const headers = relayHeaders(up);
    if (!/^(application\/json|text\/)/.test(up.headers['content-type'] ?? '') || up.headers['content-encoding']) {
      res.writeHead(up.statusCode, headers);
      up.pipe(res);
      return;
    }
    const parts = [];
    up.on('data', (part) => parts.push(part));
    up.on('end', () => {
      const body = Buffer.from(toOwn(Buffer.concat(parts).toString('utf8')));
      if (req.method !== 'HEAD') headers['content-length'] = body.length;
      res.writeHead(up.statusCode, headers);
      res.end(req.method === 'HEAD' ? undefined : body);
    });
    up.on('error', (error) => { failed(req, error); res.destroy(); });
  });
  out.on('error', (error) => { failed(req, error); if (res.headersSent) res.destroy(); else send(res, 502, 'the portal did not answer', 'text/plain'); });
  res.on('close', () => { if (!res.writableFinished) out.destroy(); });
  req.pipe(out);
}

// Each editor serves its Preview on the next free port from 7456, and the page names the project: two clients may be open at once.
async function editorPreview() {
  const asks = [7456, 7457, 7458, 7459].map(async (port) => {
    const url = new URL(`http://localhost:${port}`);
    const html = await (await fetch(url, { signal: AbortSignal.timeout(30000) })).text();
    if (!html.includes(`<title>CocosCreator | ${portal.project}</title>`)) throw new Error(`${port}: not ${portal.project}`);
    return url;
  });
  return Promise.any(asks).catch(() => null);
}

async function askPreview(req, res, pathname) {
  if (pathname === '/socket.io/socket.io.js') return send(res, 200, NO_RELOAD, MIME['.js']);
  if (value === undefined && (pathname === '/' || !preview)) preview = await editorPreview();
  if (!preview) return send(res, 502, `No Cocos Creator 2.4.15 has the project ${portal.project} open, or it is still loading: press F5 in a minute.`, 'text/plain');
  const headers = { ...req.headers, host: preview.host };
  delete headers['accept-encoding'];
  const out = http.request({ host: preview.hostname, port: preview.port || 80, method: req.method, path: req.url, headers }, (up) => {
    const template = up.statusCode === 404 && fileUnder(templates, pathname);
    if (template) { up.resume(); return sendFile(res, template); }
    if (pathname !== '/') { res.writeHead(up.statusCode, relayHeaders(up)); up.pipe(res); return undefined; }
    const parts = [];
    up.on('data', (part) => parts.push(part));
    up.on('end', () => send(res, up.statusCode, page(Buffer.concat(parts).toString('utf8')), MIME['.html']));
    return undefined;
  });
  out.on('error', (error) => {
    failed(req, error);
    if (res.headersSent) res.destroy(); else send(res, 502, `Preview does not answer at ${preview.origin}: open the client in Cocos Creator 2.4.15.`, 'text/plain');
  });
  req.pipe(out);
  return undefined;
}

function askBuild(res, pathname) {
  if (pathname === '/' || pathname === '/index.html') return send(res, 200, page(fs.readFileSync(path.join(value, 'index.html'), 'utf8')), MIME['.html']);
  const file = fileUnder(value, pathname);
  return file ? sendFile(res, file) : send(res, 404, 'not found', 'text/plain');
}

const server = http.createServer((req, res) => {
  const pathname = pathOf(req);
  if (!pathname || !isOurs(req)) return send(res, 403, `open http://${own}/`, 'text/plain');
  if (!fromBuild && pathname === '/socket.io/socket.io.js') return askPreview(req, res, pathname);
  if (isServer(pathname)) return askPortal(req, res);
  return fromBuild ? askBuild(res, pathname) : askPreview(req, res, pathname);
});

server.on('upgrade', (req, socket, head) => {
  const pathname = pathOf(req);
  socket.on('error', () => socket.destroy());
  // A browser always names the page a socket is opened from.
  if (!pathname || !isOurs(req) || !req.headers.origin || !isServer(pathname)) { socket.end('HTTP/1.1 403 Forbidden\r\nConnection: close\r\n\r\n'); return; }
  const wanted = toPortal(req);
  wanted.headers.connection = 'Upgrade';
  wanted.headers.upgrade = 'websocket';
  const out = https.request(wanted);
  const statusLine = (up) => {
    let text = `HTTP/1.1 ${up.statusCode} ${up.statusMessage}\r\n`;
    for (let i = 0; i < up.rawHeaders.length; i += 2) if (!DOOR.has(up.rawHeaders[i].toLowerCase())) text += `${up.rawHeaders[i]}: ${up.rawHeaders[i + 1]}\r\n`;
    return `${text}\r\n`;
  };
  out.on('upgrade', (up, far, farHead) => {
    far.setNoDelay(true);
    socket.setNoDelay(true);
    far.on('error', () => socket.destroy());
    far.on('close', () => socket.destroy());
    socket.on('close', () => far.destroy());
    socket.write(statusLine(up));
    if (farHead.length > 0) socket.write(farHead);
    if (head.length > 0) far.write(head);
    far.pipe(socket);
    socket.pipe(far);
  });
  out.on('response', (up) => { console.error(`socket ${pathname}: refused, HTTP ${up.statusCode}`); socket.end(`HTTP/1.1 ${up.statusCode} Refused\r\nConnection: close\r\n\r\n`); up.resume(); });
  out.on('error', (error) => { failed(req, error); socket.destroy(); });
  socket.on('close', () => out.destroy());
  out.end();
});

server.listen(portal.port, '127.0.0.1', () => {
  console.log(`${name}: http://${own}/  client: ${fromBuild ? path.resolve(value) : value ?? `the editor with ${portal.project} open`}  server: https://${portal.host}`);
});
