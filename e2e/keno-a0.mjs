#!/usr/bin/env node
// Step A0 of Keno (docs/THIET-KE-KENO.md §7): the bundle cc30-keno-3995 has never run against a server. This opens its scene R3995L in the real web build, with no server at
// all, and drives the table through the client's OWN writer (GameWriter3995.makeScriptJoinTable / makeScriptPlayerState) with frames shaped as docs/HOP-DONG-KENO.md says:
// joining in the betting phase (rates, ticket paytable, caps, chips, ticket steps, jackpots, the tickets one holds), the ticket panel, the ten balls of the result phase,
// the payout phase. It proves the bundle loads and renders, and that the client reads the contract's fields; it proves nothing about a server.
//
// Environment:
//   E2E_CLIENT_ROOT     the web build (default C:/SourceCode/Client/build/web-mobile, read only)
//   E2E_ARTIFACTS_DIR   screenshots and the report (required: keep them out of the repo)
//   E2E_CHROME          the browser (default the machine's Chrome)
//   E2E_PYTHON          python (default on the PATH): the release tool makes the files of a release the server owns
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import http from 'node:http';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { chromium } from 'playwright';

const here = path.dirname(fileURLToPath(import.meta.url));
const clientRoot = process.env.E2E_CLIENT_ROOT ?? 'C:/SourceCode/Client/build/web-mobile';
const artifacts = process.env.E2E_ARTIFACTS_DIR;
if (!artifacts) {
  console.error('E2E_ARTIFACTS_DIR is required');
  process.exit(2);
}
fs.mkdirSync(artifacts, { recursive: true });
const PORT = 18300;
const SITE = `http://127.0.0.1:${PORT}`;

// ---- The files of a release the server owns (tools/client_release.py), as e2e/roulette-local.mjs makes them.
const owned = path.join(artifacts, 'server-owned');
const generated = spawnSync(process.env.E2E_PYTHON ?? 'python', ['-B', '-c', `
import os, sys
sys.path.insert(0, sys.argv[1])
import client_release as c
build, client, out = sys.argv[2], sys.argv[3], sys.argv[4]
template = open(os.path.join(client, 'swebv363.template.json'), 'rb').read()
games = open(os.path.join(client, 'available-games.json'), 'rb').read()
files = {c.WEB_CONFIG_PATH: c.generate_web_config(template, games), c.BUNDLE_CONFIG_PATH: c.generate_bundle_config(build), c.DEFAULT_BANNER_PATH: c.placeholder_png()}
files.update(c.generate_avatars(build))
for name, data in files.items():
    target = os.path.join(out, *name.split('/'))
    os.makedirs(os.path.dirname(target), exist_ok=True)
    open(target, 'wb').write(data)
`, path.join(here, '..', 'tools'), clientRoot, path.join(here, '..', 'deploy', 'client'), owned], { encoding: 'utf8' });
if (generated.status !== 0) {
  console.error(`the server's files of the release: ${generated.stderr}`);
  process.exit(2);
}

const TYPES = {
  '.html': 'text/html', '.js': 'text/javascript', '.json': 'application/json', '.css': 'text/css', '.png': 'image/png', '.jpg': 'image/jpeg', '.webp': 'image/webp',
  '.wasm': 'application/wasm', '.bin': 'application/octet-stream', '.cconb': 'application/octet-stream', '.txt': 'text/plain', '.mp3': 'audio/mpeg', '.ttf': 'font/ttf',
};
const site = http.createServer((request, response) => {
  const pathname = decodeURIComponent(new URL(request.url, 'http://x').pathname).replace(/\/{2,}/g, '/');
  if (pathname.startsWith('/socket.io/') || pathname.startsWith('/cc30/') || pathname.startsWith('/id') || pathname.startsWith('/gw/') || pathname.startsWith('/api100/')) {
    response.writeHead(503); // no server: the client's network layer fails as it does when the host is away
    response.end();
    return;
  }
  const bundle = /^\/rs\/bundles\/([A-Za-z0-9_-]+)-[0-9a-f]{32}\/(.+)$/.exec(pathname);
  const relative = bundle ? `assets/${bundle[1]}/${bundle[2]}` : pathname === '/' ? 'index.html' : pathname.slice(1);
  const inOwned = path.join(owned, relative);
  const file = fs.existsSync(inOwned) && fs.statSync(inOwned).isFile() ? inOwned : path.join(clientRoot, relative);
  if (!path.resolve(file).startsWith(path.resolve(clientRoot)) && !path.resolve(file).startsWith(path.resolve(owned))) {
    response.writeHead(403);
    response.end();
    return;
  }
  fs.readFile(file, (error, body) => {
    if (error) {
      response.writeHead(404);
      response.end();
      return;
    }
    response.writeHead(200, { 'content-type': TYPES[path.extname(file)] ?? 'application/octet-stream' });
    response.end(body);
  });
});
await new Promise((resolve) => site.listen(PORT, '127.0.0.1', resolve));

// ---- The frames, as the contract has them (docs/HOP-DONG-KENO.md §4, §5; the proposal of docs/THIET-KE-KENO.md §4.1), already in the client's long names: the writer is
// handed what BTGameState._parseTableData / _parseUserData make of the wire (cs split, tbd -> tbds, gwr -> gwrs, pbd -> pbds, ttb -> ttbam, tbr -> tbrs, pwr -> pwrs).
const ME = '1001';
const GN = '#4150001';
const GR = '1|1:1.95,2|1:1.95,3|1:78,4|1:2.1,5|1:2.1,6|1:9.4,7|1:2.7,8|1:2.7,9|1:3.4,10|1:1.95,11|1:1.95,12|1:9.7,13|1:4.9,14|1:2.35,15|1:4.9,16|1:9.7,17|1:3.95,18|1:3.85,19|1:3.95,20|1:3.85';
const ER = '2|2:16.5,3|2:3;3:45,4|2:1.5;3:9;4:120,5|3:6;4:35;5:400,6|4:23;5:200,7|4:15;5:30;6:200;7:2000,8|5:38;6:300;7:2000';
const MXA = '1:1000000000,2:1000000000,3:20000000,4:900000000,5:900000000,6:200000000,7:700000000,8:700000000,9:500000000,10:1000000000,11:1000000000,12:200000000,'
  + '13:400000000,14:800000000,15:400000000,16:200000000,17:500000000,18:500000000,19:500000000,20:500000000,21:10000000';
const SEATS = `${ME}:Nguoi thu:avatar_01:1000000,2001:Lan Anh:avatar_02:2500000,2002:Minh Quan:avatar_03:830000`;
// The previous round, shown in rising order (lhr), and the same balls as they fell (lrb, lbr).
const LAST_SHOWN = '5,6,7,8,9,16,35,38,39,40';
const LAST_FELL = '35,5,40,9,16,6,38,7,39,8';
// This round: 13 2 27 5 33 18 40 3 21 9, total 171: Xỉu 2, Rồng 4 (7 > 1), Dưới 8 (six balls of 1..20), Lẻ 11, Mộc 13, Lẻ Xỉu 19.
const DRAW = '13,2,27,5,33,18,40,3,21,9';
const WINNING_GATES = '2,4,8,11,13,19';

function phaseTimes(phase, seconds) {
  const now = Date.now();
  return { cs: phase, st: now, nt: now + seconds * 1000, svt: now, clt: now };
}

const tableAtJoin = {
  tableId: '3995000001', version: 1, gn: GN, ps: SEATS, cps: 23,
  rob: '1,5,10,50,100,500,1000,5000,10000,50000', ron: '10,50,100,500,1000', gr: GR, er: ER, mxa: MXA,
  ja: '6:52584000,8:500545000', hc: '6,13,18,25,33|30,2,11,27,40',
  tbds: '1:50000,2:12000,10:20000,14:9000', rh: '2,1,1,3,2,1,2,2,1,2,1,2',
  lhr: `${LAST_SHOWN}:203:2`, lrb: LAST_FELL,
  hn: '6:70:6,2;1,5;7,9|8:90:8,2,3;4,5,6;7,1',
};
const playerAtJoin = {
  version: 1, gn: GN, pi: `${ME}:Nguoi thu:avatar_01:1000000`,
  pbds: '1:1000,10:500', ttbam: 450000,
  bn: '1|1,2,3,4,5|1000;2|6,12,18,24,30,36|2000',
};

const errors = [];
const report = { steps: [] };
const step = (name, ok, detail) => {
  report.steps.push({ name, ok: Boolean(ok), detail });
  console.log(`${ok ? 'ok  ' : 'FAIL'} ${name}${detail === undefined ? '' : ` :: ${JSON.stringify(detail).slice(0, 400)}`}`);
  return Boolean(ok);
};

const browser = await chromium.launch({
  executablePath: process.env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe',
  headless: true,
  args: ['--use-angle=swiftshader', '--enable-unsafe-swiftshader', '--ignore-gpu-blocklist', '--window-size=1400,800', '--autoplay-policy=no-user-gesture-required'],
});
let passed = true;
try {
  const page = await browser.newPage({ viewport: { width: 1360, height: 720 } });
  page.on('pageerror', (error) => errors.push({ kind: 'pageerror', text: String(error?.stack ?? error) }));
  page.on('console', (message) => {
    if (message.type() === 'error') errors.push({ kind: 'console', text: message.text() });
  });
  await page.goto(`${SITE}/`, { waitUntil: 'load' });
  await page.waitForFunction(() => window.cc && cc.director && cc.director.getScene && cc.director.getScene(), null, { timeout: 120_000 });
  passed &&= step('engine up', true);

  // ---- The scene, with no lobby: the bundle and what it depends on (base Define.ts:322-334, 588-593), then the scene GameInfo.ts:170-172 names. SystemJS keeps a bundle
  // that failed for a missing chunk failed, so the order is worked out beforehand, off the build: a bundle comes after the owners of the chunks its scripts import. The
  // scene's assets may name more bundles ("Please load bundle X first"): those, with what their scripts need, are loaded and the scene asked for again.
  const assets = path.join(clientRoot, 'assets');
  const registered = {};
  const imports = {};
  for (const bundle of fs.readdirSync(assets)) {
    const folder = path.join(assets, bundle);
    if (!fs.statSync(folder).isDirectory()) continue;
    imports[bundle] = new Set();
    for (const file of fs.readdirSync(folder).filter((name) => /^index\..*\.js$/.test(name))) {
      const text = fs.readFileSync(path.join(folder, file), 'utf8');
      for (const match of text.matchAll(/System\.register\("chunks:\/\/\/_virtual\/([^"]+)",\s*\[([^\]]*)\]/g)) {
        registered[match[1]] ??= bundle;
        for (const dependency of match[2].matchAll(/"\.\/([^"]+)"/g)) imports[bundle].add(dependency[1]);
      }
    }
  }
  // The bundles a bundle needs first: the owners of the chunks it imports and does not register.
  const needs = (bundle) => new Set([...imports[bundle] ?? []].map((chunk) => registered[chunk]).filter((owner) => owner && owner !== bundle));
  const order = [];
  const visit = (bundle, path0 = []) => {
    if (order.includes(bundle) || path0.includes(bundle)) return;
    for (const owner of needs(bundle)) visit(owner, [...path0, bundle]);
    order.push(bundle);
  };
  visit('cc30-keno-3995');
  let opened = 'not tried';
  for (let attempt = 0; attempt < 6; attempt++) {
    step('bundles to load, in order', true, order);
    opened = await page.evaluate((order) => new Promise((resolve) => {
      const next = (index) => {
        if (index === order.length) {
          cc.assetManager.getBundle('cc30-keno-3995').loadScene('R3995L', (error, scene) => {
            if (error) return resolve(`R3995L: ${error}`);
            cc.director.runScene(scene, null, () => resolve('ok'));
          });
          return;
        }
        if (cc.assetManager.getBundle(order[index])) return next(index + 1);
        cc.assetManager.loadBundle(order[index], (error) => (error ? resolve(`${order[index]}: ${error}`) : next(index + 1)));
      };
      next(0);
    }), order);
    const first = /Please load bundle (\S+) first/.exec(opened);
    if (!first) break;
    const keno = order.pop();
    visit(first[1]);
    order.push(keno);
    // A scene asked for before its bundles were there stays broken in the cache ("… is not a scene"): start again from a fresh page.
    await page.reload({ waitUntil: 'load' });
    await page.waitForFunction(() => window.cc && cc.director && cc.director.getScene && cc.director.getScene(), null, { timeout: 120_000 });
  }
  passed &&= step('scene R3995L opened', opened === 'ok', opened);
  errors.length = 0; // what came before is this harness's own loading (a bundle asked for too early); from here on, errors are the bundle's
  await page.waitForFunction(() => window.GameDirector && window.GameDirector.writer, null, { timeout: 60_000 });
  passed &&= step('GameDirector3995 up', true);
  // No server, no login: the director has no game state, and leaving a phase asks it for its betting gates (BTDirector.ts:112, onClearBetProcessing). A stand-in whose every
  // member is a no-op answers those calls; nothing of what this run checks goes through it.
  const stoodIn = await page.evaluate(() => {
    const director = cc.director.getScene().getComponentInChildren('Director3995');
    if (!director) return 'no Director3995';
    if (!director.gameStateManager) {
      const nothing = new Proxy(function () {}, { get: (_, key) => (key === 'then' || typeof key === 'symbol' ? undefined : nothing), apply: () => undefined });
      director.gameStateManager = nothing;
    }
    return 'ok';
  });
  passed &&= step('a stand-in game state', stoodIn === 'ok', stoodIn);
  await page.waitForTimeout(3_000);
  await page.screenshot({ path: path.join(artifacts, '01-scene.png') });

  // ---- Joining in the betting phase.
  const joined = await page.evaluate(({ table, player, me, times }) => {
    const director = window.GameDirector;
    const writer = director.writer;
    const scripts = writer.makeScriptJoinTable({ tableData: { ...table, ...times }, playerData: { ...player }, extendData: { mdu: { eui: me } } });
    director.executeScripts(scripts);
    return scripts.map((s) => s.code);
  }, { table: tableAtJoin, player: playerAtJoin, me: ME, times: phaseTimes(1, 35) });
  passed &&= step('join scripts', joined.includes('_setupTable') && joined.includes('_changeGameState'), joined);
  await page.waitForTimeout(2_500);
  await page.screenshot({ path: path.join(artifacts, '02-betting.png') });

  const board = await page.evaluate(() => {
    const store = window.GameDirector.gameDataStore;
    const config = window.GameDirector.getConfig();
    const extra = store.getDataByKey(config.DATA_STORE_KEY.EXTRA_RATE, null);
    const rates = store.getDataByKey(config.DATA_STORE_KEY.GATE_RATE, null);
    const caps = store.getDataByKey(config.DATA_STORE_KEY.MAX_BET, null);
    const tickets = window.GameDirector.getTableData().mapGateTicketInfo;
    return {
      extraKeys: extra ? Object.keys(extra) : null,
      fiveOfFive: extra?.['5']?.['5'],
      sixOfSix: extra?.['6']?.['6'] ?? null,
      rates: rates ? rates.length : null,
      ticketCap: caps ? caps['21'] : null,
      tickets: Object.keys(tickets ?? {}),
    };
  });
  passed &&= step('er read as the paytable', board.fiveOfFive === 'x400' && board.sixOfSix === null && board.extraKeys?.length === 7, board);
  passed &&= step('gr, mxa and the tickets read', board.rates === 20 && board.ticketCap === 10000000 && board.tickets.join() === '1,2', board);

  // ---- The ticket panel (BettingState3995.onGateTicket), five balls picked, the rate the panel shows.
  const panel = await page.evaluate(() => {
    const node = window.GameDirector.ballSelectedPanel;
    node.show(3);
    const component = node.getComponent('BallSelectedPanel3995');
    [3, 11, 19, 27, 35].forEach((ball) => component.onBallTouched(ball, false));
    return { rate: component.ticketRate.active ? component.ticketRate.getComponent('cc.Label').string : null, jackpotIcon: component.jpIcon.active };
  });
  await page.waitForTimeout(1_500);
  await page.screenshot({ path: path.join(artifacts, '03-ticket-panel.png') });
  passed &&= step('a five-ball ticket shows x400', panel.rate === 'x400' && !panel.jackpotIcon, panel);
  const six = await page.evaluate(() => {
    const component = window.GameDirector.ballSelectedPanel.getComponent('BallSelectedPanel3995');
    component.onBallTouched(40, false);
    return { rate: component.ticketRate.active, jackpotIcon: component.jpIcon.active };
  });
  passed &&= step('a six-ball ticket shows the JACKPOT icon', !six.rate && six.jackpotIcon, six);
  await page.screenshot({ path: path.join(artifacts, '04-ticket-six.png') });
  await page.evaluate(() => window.GameDirector.ballSelectedPanel.hide());

  // ---- Betting closes, then the result phase: the ten balls fall (pse).
  await page.evaluate(({ times }) => {
    const director = window.GameDirector;
    director.executeScripts(director.writer._makeScriptChangeState({ gn: '#4150001', ...times }));
  }, { times: phaseTimes(2, 3) });
  await page.waitForTimeout(1_500);
  const shown = await page.evaluate(({ times, draw, gates }) => {
    const director = window.GameDirector;
    const scripts = director.writer.makeScriptPlayerState({
      ...times, gn: '#4150001', version: 2,
      br: `${draw}:171:2`, gwrs: gates,
      bnw: '1|2,3,5|3;2|18|4', nwr: '1', sw: '18|8,9|2;4;11;13;19', lbr: '5,6,7,8,9,16,35,38,39,40',
      pbds: '1:1000,10:500', bn: '1|1,2,3,4,5|1000;2|6,12,18,24,30,36|2000', ttbam: 450000,
    });
    director.executeScripts(scripts);
    return scripts.map((s) => s.code);
  }, { times: phaseTimes(3, 22), draw: DRAW, gates: WINNING_GATES });
  passed &&= step('pse scripts', shown.includes('_showGameResults'), shown);
  for (const second of [5, 12, 23]) {
    await page.waitForTimeout(second === 5 ? 5_000 : second === 12 ? 7_000 : 11_000);
    await page.screenshot({ path: path.join(artifacts, `05-result-${second}s.png`) });
  }
  const result = await page.evaluate(() => {
    const layer = window.GameDirector.resultLayer.getComponent('ResultLayer3995');
    return { total: layer.totalScore, balls: layer.arrBallsResult.map((ball) => ball.score) };
  });
  passed &&= step('the ten balls fell in order, total 171', Number(result.total) === 171 && result.balls.join() === '13,2,27,5,33,18,40,3,21,9', result);

  // ---- The payout phase (pfe): side gates won (net), ticket 1 won x6 on 100,000 = 600,000 gross, 500,000 net.
  const paid = await page.evaluate(({ times, gates }) => {
    const director = window.GameDirector;
    const scripts = director.writer.makeScriptPlayerState({
      ...times, gn: '#4150001', version: 3, gwrs: gates,
      brs: '', nrs: '1:5000', pwrs: '2001:3900,1001:6000', wam: 600000, tam: 0,
      tbrs: '2:11400', prd: '2001:2|3900', ttbam: 450000,
    });
    director.executeScripts(scripts);
    return scripts.map((s) => s.code);
  }, { times: phaseTimes(4, 8), gates: WINNING_GATES });
  passed &&= step('pfe scripts', paid.includes('_showWinnerResults') && paid.includes('_showPlayerWinBetBoxes'), paid);
  await page.waitForTimeout(5_000);
  await page.screenshot({ path: path.join(artifacts, '06-finish.png') });

  // ---- Errors: the network ones are expected (no server); anything else is the bundle's.
  const NETWORK = /socket\.io|ERR_CONNECTION|503|Failed to load resource|net::|websocket|WebSocket|cc30\/config|xhr|XMLHttpRequest|status of 404/i;
  // The boot scene's loading view, gone once this run swaps the scene under it, still gets progress from the lobby's bundles (main updateProgress): the harness's own doing.
  const BOOT_VIEW = /updateProgress[\s\S]*assets\/main\//;
  const own = errors.filter((error) => !NETWORK.test(error.text) && !BOOT_VIEW.test(error.text));
  passed &&= step('no error of the bundle', own.length === 0, own.slice(0, 10));
} catch (error) {
  passed = step('run', false, String(error?.stack ?? error));
} finally {
  report.errors = errors;
  fs.writeFileSync(path.join(artifacts, 'report.json'), JSON.stringify(report, null, 2));
  await browser.close();
  site.close();
}
console.log(passed ? 'PASS' : 'FAIL');
process.exit(passed ? 0 : 1);
