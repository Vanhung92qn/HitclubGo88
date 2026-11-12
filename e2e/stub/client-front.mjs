// A stand-in for the platform's single origin, for the REAL client build (Client/build/web-mobile, read-only): what
// Caddy and the api serve a browser, on one http port of this machine, with no backend behind it.
//   - the release layout of tools/client_release.py: the build's files as they are, a bundle reached under
//     /rs/bundles/<name>-<md5(name)>/… (the Caddy rewrite), and the files the server layout adds (the web config, the
//     bundle config, the default banner, the 20 avatars) — generated here from the same inputs, by the same rules;
//   - production's Content-Security-Policy and caching rule (deploy/caddy/Caddyfile), with ws:// of this origin where
//     production says wss://;
//   - the three boot calls (backend ClientConfigEndpoints.cs), the logged-in lobby's (LobbyEndpoints.cs) and /id
//     (docs/HOP-DONG-DANG-NHAP.md: getTime, register, login, loginToken, logout) with logins, rotation and the wsToken;
//   - WebSocket (RFC 6455, written out: the harness has no dependency but Playwright) in both codecs: text frames of JSON
//     on a path ending in -json, binary frames of MessagePack (stub/msgpack.mjs) on the others. What a socket is answered
//     is NOT decided here: every opening and every frame goes to the world given to startClientFront (tienlen-world.mjs).
// It stands in for the server so that the CLIENT can be asked what it does (e2e/probes): nothing here is a design of the
// server. Never reachable from outside: it listens on 127.0.0.1.
import crypto from 'node:crypto';
import fs from 'node:fs';
import http from 'node:http';
import path from 'node:path';
import zlib from 'node:zlib';
import { fileURLToPath } from 'node:url';
import { msgpackCodec } from './msgpack.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
export const DEFAULT_BUILD = 'C:/SourceCode/Client/build/web-mobile';
const DEPLOY_CLIENT = path.join(here, '..', '..', 'deploy', 'client');
const SIGNUP_GRANT = 10_000_000;                    // Identity__SignupGrant in deploy/compose.yml
const WS_GUID = '258EAFA5-E914-47DA-95CA-C5AB0DC85B11';
// deploy/caddy/Caddyfile @hashed (tools/client_release.py CADDY_HASHED_RE), on the cleaned path.
const HASHED = /^\/(assets|cocos-js|src)\/|^\/index\.[0-9a-f]{5}\.js$|^\/rs\/bundles\/[A-Za-z0-9_-]+-[0-9a-f]{32}\//;
const codec = msgpackCodec();

const TYPES = {
  '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.json': 'application/json', '.css': 'text/css; charset=utf-8',
  '.png': 'image/png', '.jpg': 'image/jpeg', '.jpeg': 'image/jpeg', '.webp': 'image/webp', '.gif': 'image/gif', '.svg': 'image/svg+xml',
  '.ico': 'image/x-icon', '.mp3': 'audio/mpeg', '.ogg': 'audio/ogg', '.wav': 'audio/wav', '.mp4': 'video/mp4', '.wasm': 'application/wasm',
  '.ttf': 'font/ttf', '.woff': 'font/woff', '.woff2': 'font/woff2', '.txt': 'text/plain; charset=utf-8', '.atlas': 'text/plain; charset=utf-8',
  '.plist': 'text/plain; charset=utf-8', '.webmanifest': 'application/manifest+json',
};

// ---- the files the server layout adds to a build (tools/client_release.py, same rules) -------------------------------------
const readJson = (file) => JSON.parse(fs.readFileSync(file, 'utf8'));

// rs/bundles/bundle_config.json (generate_bundle_config): every bundle of the build's settings but internal and main.
function bundleConfig(buildDir) {
  const src = path.join(buildDir, 'src');
  const settings = fs.readdirSync(src).filter((name) => /^settings(\.[0-9a-f]+)?\.json$/.test(name));
  if (settings.length !== 1) throw new Error(`expected exactly one src/settings*.json in ${buildDir}, found ${settings.length}`);
  const versions = readJson(path.join(src, settings[0])).assets.bundleVers;
  const config = {};
  for (const name of Object.keys(versions).sort()) {
    if (name === 'internal' || name === 'main') continue;
    const entry = { md5: crypto.createHash('md5').update(name).digest('hex'), version: versions[name] };
    const deps = readJson(path.join(buildDir, 'assets', name, `config.${versions[name]}.json`)).deps;
    if (Array.isArray(deps)) entry.deps = deps;
    config[name] = entry;
  }
  return Buffer.from(JSON.stringify(config));
}

// cau-hinh/swebv363.json (generate_web_config): the template with the lobby's layout.
function webConfig() {
  const template = readJson(path.join(DEPLOY_CLIENT, 'swebv363.template.json'));
  template.availableGames = readJson(path.join(DEPLOY_CLIENT, 'available-games.json')).availableGames;
  return Buffer.from(JSON.stringify(template));
}

// rs/static/sun_default_banner/banner0.png (placeholder_png): a plain-colour PNG.
function placeholderPng(width = 64, height = 32, rgb = [40, 40, 48]) {
  const chunk = (kind, data) => {
    const body = Buffer.concat([Buffer.from(kind, 'latin1'), data]);
    const head = Buffer.alloc(4);
    head.writeUInt32BE(data.length);
    const tail = Buffer.alloc(4);
    tail.writeUInt32BE(zlib.crc32(body) >>> 0);
    return Buffer.concat([head, body, tail]);
  };
  const header = Buffer.alloc(13);
  header.writeUInt32BE(width, 0);
  header.writeUInt32BE(height, 4);
  header.set([8, 2, 0, 0, 0], 8);
  const row = Buffer.concat([Buffer.from([0]), Buffer.concat(Array.from({ length: width }, () => Buffer.from(rgb)))]);
  const pixels = Buffer.concat(Array.from({ length: height }, () => row));
  return Buffer.concat([Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]), chunk('IHDR', header),
    chunk('IDAT', zlib.deflateSync(pixels, { level: 9 })), chunk('IEND', Buffer.alloc(0))]);
}

// rs/static/avatar/avatar_NN.png (generate_avatars): the 20 avatars of the base bundle, found through its own config.
function avatars(buildDir) {
  const base = path.join(buildDir, 'assets', 'base');
  const configs = fs.readdirSync(base).filter((name) => /^config\.[0-9a-f]{5}\.json$/.test(name));
  if (configs.length !== 1) throw new Error(`expected exactly one assets/base/config.<hash>.json, found ${configs.length}`);
  const config = readJson(path.join(base, configs[0]));
  const imageType = config.types.indexOf('cc.ImageAsset');
  const natives = config.versions.native;
  const md5Of = new Map();
  for (let i = 0; i < natives.length; i += 2) md5Of.set(natives[i], natives[i + 1]);
  const base64 = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/';
  const decompress = (value) => {
    if (value.length === 36) return value;
    let hex = value.slice(0, 2);
    for (let i = 2; i < 22; i += 2) hex += (base64.indexOf(value[i]) * 64 + base64.indexOf(value[i + 1])).toString(16).padStart(3, '0');
    return `${hex.slice(0, 8)}-${hex.slice(8, 12)}-${hex.slice(12, 16)}-${hex.slice(16, 20)}-${hex.slice(20)}`;
  };
  const found = new Map();
  for (const [index, entry] of Object.entries(config.paths)) {
    const match = /^data\/sprites\/avatar\/avatar_(\d\d)$/.exec(entry[0]);
    if (!match || entry[1] !== imageType) continue;
    const uuid = decompress(config.uuids[Number(index)]);
    found.set(`rs/static/avatar/avatar_${match[1]}.png`, fs.readFileSync(path.join(base, 'native', uuid.slice(0, 2), `${uuid}.${md5Of.get(Number(index))}.png`)));
  }
  if (found.size !== 20) throw new Error(`the base bundle must hold avatars 01..20, found ${found.size}`);
  return found;
}

function generatedFiles(buildDir) {
  const files = new Map(avatars(buildDir));
  files.set('cau-hinh/swebv363.json', webConfig());
  files.set('rs/bundles/bundle_config.json', bundleConfig(buildDir));
  files.set('rs/static/sun_default_banner/banner0.png', placeholderPng());
  return files;
}

// ---- identity (docs/HOP-DONG-DANG-NHAP.md) ----------------------------------------------------------------------------------
const WRONG = 'Tên đăng nhập hoặc mật khẩu không đúng.';
const ENDED = 'Phiên đăng nhập đã hết hạn. Vui lòng đăng nhập lại.';
const token = (prefix, length) => prefix + crypto.randomBytes(48).toString('base64url').slice(0, length);

class Identity {
  constructor() {
    this.players = new Map();   // username -> {id, username, password, displayName, gold, safe}
    this.logins = [];           // {player, ended, wsToken, signatures, accessTokens}
    this.refreshTokens = new Map();
    this.nextId = 1001;
  }

  issue(login) {
    const refreshToken = token('rt_', 43);
    this.refreshTokens.set(refreshToken, { login, rotatedAt: null });
    const signature = token('sg_', 43);
    login.signatures.add(signature);
    const accessToken = token('at_', 43);
    login.accessTokens.add(accessToken);
    const p = login.player;
    return { status: 0, data: { signature, accessToken, refreshToken, wsToken: login.wsToken, info: { username: p.username, displayName: p.displayName } } };
  }

  begin(player) {
    const login = { player, ended: false, wsToken: token('ws_', 22), signatures: new Set(), accessTokens: new Set() };
    this.logins.push(login);
    return this.issue(login);
  }

  post(body) {
    if (body.command === 'register') {
      if (this.players.has(body.username)) return { status: 1, data: { message: 'Tên đăng nhập đã tồn tại.' } };
      const player = { id: this.nextId++, username: body.username, password: body.password, displayName: body.displayName, gold: SIGNUP_GRANT, safe: 0 };
      this.players.set(player.username, player);
      return this.begin(player);
    }
    if (body.command === 'login') {
      const player = this.players.get(body.username);
      return player && player.password === body.password ? this.begin(player) : { status: 1, data: { message: WRONG } };
    }
    if (body.command === 'loginToken') {
      const entry = this.refreshTokens.get(body.refreshToken);
      if (!entry || entry.login.ended) return { status: 401, data: { message: ENDED } };
      // A rotated token stays good for a minute (two tabs of one browser refresh with the same one).
      if (entry.rotatedAt !== null && Date.now() - entry.rotatedAt > 60_000) {
        entry.login.ended = true;
        return { status: 401, data: { message: ENDED } };
      }
      if (entry.rotatedAt === null) entry.rotatedAt = Date.now();
      return this.issue(entry.login);
    }
    if (body.command === 'logout') {
      const entry = this.refreshTokens.get(body.refreshToken);
      if (entry) entry.login.ended = true;
      return { status: 0, data: {} };
    }
    return { status: 400, data: { message: 'unknown command' } };
  }

  byWsToken(wsToken) { return this.logins.find((login) => !login.ended && login.wsToken === wsToken) ?? null; }

  bySignature(signature) { return this.logins.find((login) => !login.ended && login.signatures.has(signature)) ?? null; }

  byAccessToken(accessToken) { return this.logins.find((login) => !login.ended && login.accessTokens.has(accessToken)) ?? null; }
}

// ---- WebSocket (RFC 6455) -----------------------------------------------------------------------------------------------------
function wireFrame(opcode, payload) {
  const n = payload.length;
  let head;
  if (n < 126) head = Buffer.from([0x80 | opcode, n]);
  else if (n < 65536) head = Buffer.from([0x80 | opcode, 126, n >> 8, n & 255]);
  else {
    head = Buffer.alloc(10);
    head[0] = 0x80 | opcode;
    head[1] = 127;
    head.writeBigUInt64BE(BigInt(n), 2);
  }
  return Buffer.concat([head, payload]);
}

// One socket of the client, as the world sees it: frames in and out as VALUES, in the codec of its path.
class Connection {
  constructor(front, tcp, request) {
    const url = new URL(request.url, 'http://front.invalid');
    this.front = front;
    this.tcp = tcp;
    this.id = ++front.connections;
    this.path = url.pathname;
    this.json = url.pathname.endsWith('-json');
    this.wsToken = url.searchParams.get('token');
    this.login = front.identity.byWsToken(this.wsToken);
    this.openedAt = Date.now();
    this.closedAt = null;
    this.closedBy = null;     // 'server' | 'client' | 'lost'
    this.closeCode = null;
    this.onFrame = null;      // (frame) => void, set by the world
    this.onClosed = null;     // () => void, set by the world
    this.held = null;         // frames kept back while hold() is on
    this.buffer = Buffer.alloc(0);
    this.fragments = [];
    tcp.on('data', (chunk) => this.read(chunk));
    tcp.on('error', () => {});
    tcp.on('close', () => this.ended('lost', null));
  }

  get open() { return this.closedAt === null; }

  note(direction, frame, extra) { this.front.wire.push({ atMs: Date.now(), socket: this.id, path: this.path, direction, frame, ...extra }); }

  // A frame to the client: on the wire now, or kept back in order while the world holds this socket.
  send(frame) {
    if (!this.open) return false;
    if (this.held !== null) {
      this.held.push(frame);
      return true;
    }
    this.note('out', frame);
    this.tcp.write(this.json ? wireFrame(1, Buffer.from(JSON.stringify(frame))) : wireFrame(2, Buffer.from(codec.encode(frame))));
    return true;
  }

  hold() { if (this.held === null) this.held = []; }

  release() {
    const kept = this.held ?? [];
    this.held = null;
    for (const frame of kept) this.send(frame);
    return kept.length;
  }

  // A close frame with this code, then the end of the connection: what the client's onclose reads.
  close(code, reason = '') {
    if (!this.open) return;
    const text = Buffer.from(reason);
    const payload = Buffer.alloc(2 + text.length);
    payload.writeUInt16BE(code);
    text.copy(payload, 2);
    this.tcp.write(wireFrame(8, payload));
    this.ended('server', code);
    this.tcp.end();
  }

  // The connection cut with no close frame: a host that died (the browser reads 1006).
  cut() {
    if (!this.open) return;
    this.ended('server', 1006);
    this.tcp.destroy();
  }

  ended(by, code) {
    if (!this.open) return;
    this.closedAt = Date.now();
    this.closedBy = by;
    this.closeCode = code;
    this.note('closed', null, { by, code });
    this.front.sockets.delete(this);
    if (this.onClosed) this.onClosed();
  }

  read(chunk) {
    this.buffer = Buffer.concat([this.buffer, chunk]);
    for (;;) {
      const b = this.buffer;
      if (b.length < 2) return;
      const opcode = b[0] & 15;
      const fin = (b[0] & 0x80) !== 0;
      let length = b[1] & 127;
      let offset = 2;
      if (length === 126) {
        if (b.length < 4) return;
        length = b.readUInt16BE(2);
        offset = 4;
      } else if (length === 127) {
        if (b.length < 10) return;
        length = Number(b.readBigUInt64BE(2));
        offset = 10;
      }
      const masked = (b[1] & 128) !== 0;
      if (b.length < offset + (masked ? 4 : 0) + length) return;
      const mask = masked ? b.subarray(offset, offset + 4) : null;
      offset += masked ? 4 : 0;
      const data = Buffer.from(b.subarray(offset, offset + length));
      this.buffer = b.subarray(offset + length);
      if (mask) for (let i = 0; i < data.length; i++) data[i] ^= mask[i & 3];
      if (opcode === 8) {
        const code = data.length >= 2 ? data.readUInt16BE(0) : 1005;
        if (this.open) {
          this.tcp.write(wireFrame(8, data.subarray(0, 2)));
          this.ended('client', code);
        }
        this.tcp.end();
        return;
      }
      if (opcode === 9) {
        this.tcp.write(wireFrame(10, data));
        continue;
      }
      if (opcode === 10) continue;
      this.fragments.push(data);
      if (!fin) continue;
      const whole = Buffer.concat(this.fragments);
      this.fragments = [];
      if (!this.open) continue;
      let frame;
      try {
        frame = this.json ? JSON.parse(whole.toString('utf8')) : codec.decode([...whole]);
      } catch (error) {
        this.note('in', null, { unreadable: String(error.message).slice(0, 200), bytes: whole.length });
        continue;
      }
      this.note('in', frame);
      if (this.onFrame) this.onFrame(frame);
    }
  }
}

// ---- the origin -----------------------------------------------------------------------------------------------------------------
// world: { socketOpening(request) -> 'serve' | {status} | {close}, socketOpened(connection) }, both optional.
export async function startClientFront({ buildDir = DEFAULT_BUILD, port = 0, world = {} } = {}) {
  if (!fs.existsSync(path.join(buildDir, 'index.html'))) throw new Error(`not a client build (no index.html): ${buildDir}`);
  const root = path.resolve(buildDir);
  const generated = generatedFiles(buildDir);
  const identity = new Identity();
  const front = { identity, connections: 0, sockets: new Set(), wire: [], requests: [], world };
  const origin = () => `http://127.0.0.1:${server.address().port}`;
  const wsOrigin = () => `ws://127.0.0.1:${server.address().port}`;
  const securityHeaders = () => ({
    'X-Content-Type-Options': 'nosniff',
    'Referrer-Policy': 'strict-origin-when-cross-origin',
    // deploy/caddy/Caddyfile, with this origin's ws:// for production's wss://<host>.
    'Content-Security-Policy': `default-src 'self'; script-src 'self' 'unsafe-eval' 'wasm-unsafe-eval'; style-src 'self' 'unsafe-inline'; img-src 'self'; font-src 'self'; media-src 'self'; connect-src 'self' ${wsOrigin()}; worker-src 'none'; frame-src 'self' https:; manifest-src 'self'; object-src 'none'; base-uri 'none'; form-action 'none'; frame-ancestors 'self'`,
  });
  const json = (res, status, value) => {
    const body = Buffer.from(JSON.stringify(value));
    res.writeHead(status, { ...securityHeaders(), 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-store', 'Content-Length': body.length });
    res.end(body);
  };
  // get-bid (backend BootReplies.BuildGetBid), with the two table servers of docs/THIET-KE-P6.md §4.4 — unless the world says otherwise.
  const getBid = () => ({ status: 0, data: { config: {
    gameRulesUrl: '', liveChatUrl: '', vipLiveChatUrl: '', fanpage: '', topSport: '', sport_domain: '', landing_page_url: '', phishing_domain: [], hotlines: [],
    cardGameLobby: { jsonWebsocketEndpoint: `${wsOrigin()}/ws/cardgame-json`, binaryWebsocketEndpoint: `${wsOrigin()}/ws/cardgame` },
    servers: (world.tableServers ? world.tableServers() : [1, 2]).map((id) => ({ id, websocketEndpoint: `${wsOrigin()}/ws/cardgame-s${id}-json`, binaryWebsocketEndpoint: `${wsOrigin()}/ws/cardgame-s${id}` })),
    miniGameServer: { websocketEndpoint: `${wsOrigin()}/ws/minigame-json`, binaryWebsocketEndpoint: `${wsOrigin()}/ws/minigame` },
    livestreamConfigs: { enable_popup_phissing: false, enable_popup_idol: false, tx88_livestream_ws_url: `${wsOrigin()}/ws/tx88-live` },
    isShowEventPopup: false,
    services: { id: `${origin()}/id`, sa: `${origin()}/gw/sa/`, paygate: `${origin()}/gw/paygate/`, mission: `${origin()}/gw/mission`, ca: `${origin()}/gw/ca/` },
    dragon_ball_ws_url: `${wsOrigin()}/ws/dragonball`, ws_sport_domain: `${wsOrigin()}/ws/sport`, c5_config: {}, ncc_games: {}, sportConfigs: {},
  } } });
  // The logged-in lobby's calls (LobbyEndpoints.cs): each the empty form the client reads as valid.
  const sa = (command) => {
    if (command === 'fetchBanner' || command === 'getTopNews') return { status: 0, data: { items: [] } };
    if (command === 'fetchInbox') return { status: 0, data: { items: [], unread: 0 } };
    if (command === 'fetch-mini-game-ranking') return { status: 0, data: { topAssets: [{ topUsers: [] }] } };
    return { status: 1, data: { message: 'Chức năng chưa được hỗ trợ.' } };
  };

  const server = http.createServer((req, res) => {
    const url = new URL(req.url, origin());
    const seen = { atMs: Date.now(), method: req.method, path: url.pathname + url.search, status: null };
    front.requests.push(seen);
    res.on('finish', () => { seen.status = res.statusCode; });
    if (url.pathname === '/id') {
      if (req.method === 'GET') {
        json(res, 200, url.searchParams.get('command') === 'getTime' ? { status: 0, data: { message: String(Date.now()) } } : { status: 400, data: { message: 'unknown command' } });
        return;
      }
      let body = '';
      req.on('data', (chunk) => { body += chunk; });
      req.on('end', () => {
        let reply;
        try {
          reply = identity.post(JSON.parse(body));
        } catch (error) {
          reply = { status: 400, data: { message: String(error.message) } };
        }
        json(res, 200, reply);
      });
      return;
    }
    if (url.pathname === '/gw/distributor') return json(res, 200, { status: 0, data: { distId: 'default', applicationId: 'web' } });
    if (url.pathname === '/gw/acs') return json(res, 200, getBid());
    if (url.pathname === '/api100/gameapi/public/jackpot/all') return json(res, 200, { code: 0, data: { jackpots: [] } });
    if (url.pathname === '/gw/sa/' || url.pathname === '/api100/gameapi/public/history/config') {
      if (!identity.byAccessToken(req.headers.authorization ?? '')) return json(res, 200, { status: 500, data: { message: ENDED } });
      return json(res, 200, url.pathname === '/gw/sa/' ? sa(url.searchParams.get('command')) : { status: 0, data: { timeCountDown: 0 } });
    }
    let pathname;
    try {
      pathname = decodeURIComponent(url.pathname).replace(/\/{2,}/g, '/');
    } catch {
      pathname = '/';
    }
    // Caddy's caching rule: everything is revalidated, except the names the build content-hashes — kept for a year.
    // A scene the client loads again must find its bundle in the browser's cache, as it does in production.
    const hashed = HASHED.test(pathname);
    const send = (status, type, body) => {
      res.writeHead(status, { ...securityHeaders(), 'Content-Type': type, 'Cache-Control': hashed && status === 200 ? 'public, max-age=31536000, immutable' : 'no-cache',
        'Content-Length': body.length });
      res.end(req.method === 'HEAD' ? undefined : body);
    };
    const made = generated.get(pathname.slice(1));
    if (made) return send(200, TYPES[path.extname(pathname).toLowerCase()] ?? 'application/octet-stream', made);
    // The Caddy rewrite: /rs/bundles/<name>-<md5>/<file> is the build's assets/<name>/<file>.
    const bundle = /^\/rs\/bundles\/([A-Za-z0-9_-]+)-[0-9a-f]{32}\/(.+)$/.exec(pathname);
    if (bundle) pathname = `/assets/${bundle[1]}/${bundle[2]}`;
    if (pathname.endsWith('/')) pathname += 'index.html';
    const file = path.join(root, pathname);
    if (!file.startsWith(root + path.sep)) return send(403, 'text/plain', Buffer.from('no'));
    fs.readFile(file, (error, data) => {
      if (error) return send(404, 'text/plain', Buffer.from('not found'));
      return send(200, TYPES[path.extname(file).toLowerCase()] ?? 'application/octet-stream', data);
    });
    return undefined;
  });

  server.on('upgrade', (request, tcp) => {
    const refuse = (status) => tcp.end(`HTTP/1.1 ${status} Refused\r\nConnection: close\r\nContent-Length: 0\r\n\r\n`);
    const url = new URL(request.url, origin());
    front.requests.push({ atMs: Date.now(), method: 'UPGRADE', path: url.pathname, status: null });
    if (!/^\/ws\/(cardgame|minigame)(-s\d)?(-json)?$/.test(url.pathname)) return refuse(404);
    // What the world makes of the opening, BEFORE the wsToken is looked at (docs/THIET-KE-P6.md §5.9).
    const verdict = world.socketOpening ? world.socketOpening({ path: url.pathname, wsToken: url.searchParams.get('token') }) : 'serve';
    if (verdict && verdict.status) {
      front.wire.push({ atMs: Date.now(), socket: null, path: url.pathname, direction: 'refused', frame: null, status: verdict.status });
      return refuse(verdict.status);
    }
    if (!identity.byWsToken(url.searchParams.get('token')) && !(verdict && verdict.close)) return refuse(401);
    const accept = crypto.createHash('sha1').update(request.headers['sec-websocket-key'] + WS_GUID).digest('base64');
    tcp.write(`HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: ${accept}\r\n\r\n`);
    tcp.setNoDelay(true);
    const connection = new Connection(front, tcp, request);
    front.sockets.add(connection);
    connection.note('opened', null);
    if (verdict && verdict.close) {
      connection.close(verdict.close);
      return undefined;
    }
    if (world.socketOpened) world.socketOpened(connection);
    return undefined;
  });

  await new Promise((resolve, reject) => {
    server.once('error', reject);
    server.listen(port, '127.0.0.1', resolve);
  });
  return Object.assign(front, {
    port: server.address().port,
    origin: origin(),
    wsOrigin: wsOrigin(),
    close: () => new Promise((done) => {
      for (const socket of [...front.sockets]) socket.cut();
      server.closeAllConnections();
      server.close(() => done());
    }),
  });
}
