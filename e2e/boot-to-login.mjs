#!/usr/bin/env node
// P2 acceptance harness: a real browser loads the real web client from BASE_URL up to the login screen, talking only to
// that origin. Every verdict comes from NETWORK and CONSOLE evidence, never from how the page looks: the client swallows
// every failure and shows the login screen anyway after a 10 s failsafe (Client: LobbyViewController.ts:718-727).
// How to run, what it proves, where the artifacts land: docs/VAN-HANH.md section 10.
//
// Environment:
//   BASE_URL                            page to open (default https://varder4.online/); must not carry credentials
//   LAB_GATE_USER / LAB_GATE_PASSWORD   HTTP basic auth of the lab gate (both or neither); never written anywhere
//   E2E_ARTIFACTS_DIR                   where to write the artifacts (default ./e2e-artifacts/<UTC stamp>)
//   PLAYWRIGHT_IMAGE                    the Docker image this runs in; its tag must match the pinned Playwright version
// Exit code: 0 = PASS · 1 = FAIL (an assertion failed, or the run could not complete) · 2 = misconfiguration.
import { chromium } from 'playwright';
import { createRequire } from 'node:module';
import fs from 'node:fs/promises';
import path from 'node:path';
import { performance } from 'node:perf_hooks';

// ---------------------------------------------------------------------------------------------------------- constants
const DEFAULT_BASE_URL = 'https://varder4.online/';
const JACKPOT_WAIT_MS = 60_000;        // jackpot/all must be ANSWERED within this time after navigation start
const FAILSAFE_MS = 10_000;            // the client's failsafe shows the login screen after 10 s (LobbyViewController.ts:719)
const IDLE_MS = 70_000;                // observation window after the jackpot/all answer: polling
const MAX_IDLE_BUNDLE_CONFIG = 2;      // bundle_config is polled every 60 s (was every 10 s: ForceUpdateHandler.ts:44-48)
const MIN_REQUESTS = 51;               // "the check saw data": a real boot issues hundreds of requests
const STEP_TIMEOUT_MS = 15_000;        // screenshot, page evaluation
const BODY_LIMIT = 4096;               // characters of an API answer kept in summary.json
const URL_LIMIT = 2048;                // characters of a URL kept in the artifacts (data: URLs can be huge)
// REST = the API routes of the single origin (docs/KE-HOACH-NEN-TANG.md section 3.2), any method other than GET/HEAD, or
// a `command=` query (the client's REST style, e.g. distributor?command=regdis).
const REST_PATH = /^\/(gw|api100|pay|mission|ca|health)(\/|$)|^\/id(\/|$)/;
// data: and blob: requests are failures unless listed here, each with a written justification: { pattern, reason }.
const DATA_BLOB_ALLOWLIST = [];
// Target types whose network traffic Playwright does not report (it detaches from them): their requests are invisible.
const BLIND_TARGET_TYPES = new Set(['shared_worker']);
const NETWORK_SCHEMES = new Set(['http:', 'https:', 'ws:', 'wss:']);
const ABORTED = 'net::ERR_ABORTED';
const SENSITIVE_QUERY_KEY = /token|pass|secret|signature|auth|key/i;
// The enforced CSP may only allow the origin itself: 'self' or a host source on the base host. Keywords that do not open
// another origin or inline script are listed here; anything else (hosts, schemes, *, 'unsafe-inline', hashes) fails.
const CONNECT_SRC_KEYWORDS = new Set(["'self'", "'none'", "'report-sample'"]);
// 'unsafe-eval' is allowed because Cocos Creator 3.6.3 cannot start without it: the engine builds its component
// invokers with Function() while its module is evaluated (cocos-js/instantiated-*.js), and the deserializer/prefab
// JIT does the same. It opens no other origin and no inline script, which is what this check is about.
const SCRIPT_SRC_KEYWORDS = new Set(["'self'", "'none'", "'report-sample'", "'wasm-unsafe-eval'", "'unsafe-eval'"]);

const pathOf = (u) => u?.pathname ?? '';
const isRegdis = (u) => pathOf(u).endsWith('/distributor') && u.searchParams.get('command') === 'regdis';
const isGetBid = (u) => pathOf(u).endsWith('/acs') && u.searchParams.get('command') === 'get-bid';
const isJackpot = (u) => pathOf(u).endsWith('/gameapi/public/jackpot/all');
const isBundleConfig = (u) => pathOf(u).endsWith('/bundles/bundle_config.json');
const isSettings = (u) => /\/src\/settings(\.[0-9a-z]+)?\.json$/.test(pathOf(u));
const isBundleManifest = (u) => /\/(bundles|assets)\/[^/]+\/config(\.[0-9a-z]+)?\.json$/.test(pathOf(u));

// ------------------------------------------------------------------------------------------------------------ helpers
const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, Math.max(0, ms)));
const utcStamp = (d) => d.toISOString().replace(/[-:]/g, '').replace(/\.\d+Z$/, 'Z');
const firstLine = (e) => String(e?.message ?? e).split('\n')[0];

function timer(ms) {
  let id;
  const done = new Promise((resolve) => {
    id = setTimeout(resolve, Math.max(0, ms), 'timeout');
  });
  return { done, cancel: () => clearTimeout(id) };
}

async function withTimeout(promise, ms, label) {
  const t = timer(ms);
  try {
    const result = await Promise.race([promise, t.done]);
    if (result === 'timeout') throw new Error(`${label} timed out after ${ms} ms`);
    return result;
  } finally {
    t.cancel();
  }
}

function parseUrl(raw) {
  try {
    return new URL(raw);
  } catch {
    return null;
  }
}

// Artifacts and messages never carry credentials or tokens: userinfo and sensitive query values are masked.
function redactUrl(raw) {
  const u = parseUrl(raw);
  let out = String(raw);
  if (u && NETWORK_SCHEMES.has(u.protocol)) {
    let changed = false;
    if (u.username || u.password) {
      u.username = 'REDACTED';
      u.password = '';
      changed = true;
    }
    for (const key of [...u.searchParams.keys()]) {
      if (SENSITIVE_QUERY_KEY.test(key)) {
        u.searchParams.set(key, 'REDACTED');
        changed = true;
      }
    }
    if (changed) out = u.href;
  }
  return out.length > URL_LIMIT ? `${out.slice(0, URL_LIMIT)}...[${out.length} chars]` : out;
}

// ws:/wss: belong to the http:/https: origin of the same host and port (the CSP allows wss for our host).
function networkOrigin(u) {
  if (!u || !NETWORK_SCHEMES.has(u.protocol)) return null;
  const scheme = { 'ws:': 'http:', 'wss:': 'https:' }[u.protocol] ?? u.protocol;
  const port = u.port || { 'http:': '80', 'https:': '443' }[scheme];
  return `${scheme}//${u.hostname}:${port}`;
}

function parseJson(text) {
  try {
    return { ok: true, value: JSON.parse(text) };
  } catch (e) {
    return { ok: false, error: e.message };
  }
}

function describe(r) {
  const outcome = r.status ?? (r.failure ? `failed: ${r.failure}` : 'no answer');
  return `${r.method} ${redactUrl(r.url)} [${r.resourceType}, ${outcome}, t=${r.requestedAtMs}ms, ${r.source}]`;
}

function list(items, format, limit = 20) {
  const shown = items.slice(0, limit).map((x) => `  - ${format(x)}`);
  if (items.length > limit) shown.push(`  - ... and ${items.length - limit} more (see the artifacts)`);
  return shown.join('\n');
}

function isMainFrame(response) {
  try {
    return response.frame().parentFrame() === null;
  } catch {
    return false; // a service worker's response has no frame
  }
}

// The CSP of a document: enforced policies from the header and from <meta http-equiv>, and report-only ones.
function servedCsp(doc) {
  const split = (value) => String(value ?? '').split(/[,\n]/).map((p) => p.trim()).filter(Boolean);
  const meta = [];
  for (const tag of String(doc?.body ?? '').match(/<meta\b[^>]*>/gi) ?? []) {
    if (!/http-equiv\s*=\s*["']?content-security-policy["'\s>]/i.test(tag)) continue;
    const content = /content\s*=\s*"([^"]*)"|content\s*=\s*'([^']*)'/i.exec(tag);
    if (content) {
      meta.push((content[1] ?? content[2]).replace(/&#39;|&apos;/g, "'").replace(/&quot;/g, '"').replace(/&amp;/g, '&'));
    }
  }
  return {
    header: split(doc?.headers?.['content-security-policy']),
    meta,
    reportOnly: split(doc?.headers?.['content-security-policy-report-only']),
  };
}

function parsePolicy(policy) {
  const directives = new Map();
  for (const part of policy.split(';')) {
    const [name, ...tokens] = part.trim().split(/\s+/);
    if (name && !directives.has(name.toLowerCase())) directives.set(name.toLowerCase(), tokens);
  }
  return directives;
}

// A host source on the base host (any of http/https/ws/wss, the base port or none, any path).
function isOwnHostSource(token, base) {
  const m = /^(https?|wss?):\/\/([^/:]+)(?::(\d+))?(\/.*)?$/i.exec(token);
  if (!m) return false;
  const defaultPort = { http: '80', ws: '80', https: '443', wss: '443' }[m[1].toLowerCase()];
  return m[2].toLowerCase() === base.hostname && (m[3] ?? defaultPort) === (base.port || ({ 'http:': '80', 'https:': '443' }[base.protocol]));
}

function newRecord(fields) {
  return { status: null, contentType: null, fromServiceWorker: false, failure: null, respondedAtMs: null,
    finishedAtMs: null, timing: null, isNavigation: false, ...fields };
}

// ------------------------------------------------------------------------------------------------------ configuration
function readConfig() {
  const errors = [];
  const require = createRequire(import.meta.url);
  const pinned = require('./package.json').dependencies.playwright;
  const running = require('playwright/package.json').version;
  if (pinned !== running) errors.push(`playwright ${running} is installed but package.json pins ${pinned} (run npm ci)`);
  const image = process.env.PLAYWRIGHT_IMAGE || null;
  if (image && !image.endsWith(`:v${running}-noble`)) {
    errors.push(`PLAYWRIGHT_IMAGE ${image} does not match playwright ${running}: the tag must be v${running}-noble`);
  }

  const raw = process.env.BASE_URL || DEFAULT_BASE_URL;
  const baseUrl = parseUrl(raw);
  if (!baseUrl || (baseUrl.protocol !== 'https:' && baseUrl.protocol !== 'http:')) {
    errors.push(`BASE_URL must be an http(s) URL, got ${JSON.stringify(redactUrl(raw))}`);
  } else if (baseUrl.username || baseUrl.password) {
    errors.push('BASE_URL must not carry credentials: use LAB_GATE_USER / LAB_GATE_PASSWORD');
  }

  const user = process.env.LAB_GATE_USER || '';
  const password = process.env.LAB_GATE_PASSWORD || '';
  if (Boolean(user) !== Boolean(password)) errors.push('LAB_GATE_USER and LAB_GATE_PASSWORD must be set together');

  // Staging (deploy/scripts/stage.sh): Chromium trusts the staging CA's keys and nothing else; verification stays on.
  const trustSpki = process.env.E2E_TRUST_SPKI || '';
  if (trustSpki && !/^[A-Za-z0-9+/]{43}=(,[A-Za-z0-9+/]{43}=)*$/.test(trustSpki)) {
    errors.push('E2E_TRUST_SPKI must be base64 SHA-256 public key hashes, comma-separated');
  }

  const startedAt = new Date();
  return {
    errors,
    startedAt,
    playwrightVersion: running,
    image,
    baseUrl: baseUrl?.href,
    baseOrigin: networkOrigin(baseUrl),
    // Sent only to the base origin, and only in answer to a 401 challenge (Playwright's default).
    credentials: user && baseUrl ? { username: user, password, origin: baseUrl.origin } : null,
    launchArgs: trustSpki ? [`--ignore-certificate-errors-spki-list=${trustSpki}`] : [],
    artifactsDir: path.resolve(process.env.E2E_ARTIFACTS_DIR || path.join('e2e-artifacts', utcStamp(startedAt))),
  };
}

// --------------------------------------------------------------------------------------------------------- recording
class Recorder {
  constructor() {
    this.t0 = 0;
    this.navigated = false;           // every *AtMs is "ms after navigation start"; null = before navigation
    this.recording = true;            // cleared before shutdown, so teardown aborts are not reported as failures
    this.seq = 0;
    this.requests = [];               // canonical request log, one record per request (and per redirect hop)
    this.byRequest = new Map();       // Playwright Request -> record
    this.cdpRequests = [];            // Network.requestWillBeSent seen by our own CDP session on the page
    this.cdpFailures = new Map();     // CDP requestId -> { errorText, blockedReason }
    this.cdpSockets = [];             // Network.webSocketCreated seen by our own CDP session
    this.console = [];                // console messages, page errors, CSP events, dialogs, crashes (console.jsonl)
    this.cspEvents = [];              // securitypolicyviolation events reported by the init script
    this.pageErrors = [];
    this.crashes = [];
    this.serviceWorkers = [];         // BrowserContext 'serviceworker' events
    this.targets = new Map();         // every CDP target the browser had: targetId -> { type, urls, firstSeenAtMs }
    this.mainFrameUrls = [];
    this.bodies = new Map();          // record -> body text (the three config answers only)
    this.documents = [];              // main-frame documents: { rec, headers, body } (for the CSP actually served)
    this.pendingBodies = new Set();
    this.watch = { regdis: null, getBid: null, jackpot: null };
    this.jackpotSettled = null;
    this.jackpotAnswered = new Promise((resolve) => {
      this.jackpotSettled = resolve;
    });
  }

  startNavigationClock() {
    this.t0 = performance.now();
    this.navigated = true;
  }

  now() {
    return this.navigated ? Math.round(performance.now() - this.t0) : null;
  }

  note(entry) {
    if (this.recording) this.console.push({ atMs: this.now(), ...entry });
  }

  onRequest(request) {
    if (!this.recording) return;
    const rec = newRecord({
      seq: ++this.seq,
      source: request.serviceWorker() ? 'service-worker' : 'page',
      url: request.url(),
      method: request.method(),
      resourceType: request.resourceType(),
      isNavigation: request.isNavigationRequest(),
      requestedAtMs: this.now(),
    });
    this.byRequest.set(request, rec);
    this.requests.push(rec);
    const u = parseUrl(rec.url);
    for (const [name, matches] of [['regdis', isRegdis], ['getBid', isGetBid], ['jackpot', isJackpot]]) {
      if (u && matches(u) && !this.watch[name]) this.watch[name] = rec;
    }
  }

  onResponse(response) {
    const rec = this.byRequest.get(response.request());
    if (!rec || !this.recording) return;
    rec.status = response.status();
    rec.respondedAtMs = this.now();
    rec.contentType = response.headers()['content-type'] ?? null;
    rec.fromServiceWorker = response.fromServiceWorker();
    if (rec.isNavigation && rec.resourceType === 'document' && isMainFrame(response)) {
      const doc = { rec, headers: null, body: null, error: null };
      this.documents.push(doc);
      const read = Promise.all([response.allHeaders(), response.text()])
        .then(([headers, body]) => {
          doc.headers = headers;
          doc.body = body;
        })
        .catch((e) => {
          doc.error = firstLine(e);
        })
        .finally(() => this.pendingBodies.delete(read));
      this.pendingBodies.add(read);
    }
    if (rec === this.watch.regdis || rec === this.watch.getBid || rec === this.watch.jackpot) {
      const read = response.text()
        .then((text) => this.bodies.set(rec, text))
        .catch((e) => this.bodies.set(rec, new Error(firstLine(e))))
        .finally(() => {
          this.pendingBodies.delete(read);
          if (rec === this.watch.jackpot) this.jackpotSettled(rec);
        });
      this.pendingBodies.add(read);
    }
  }

  onFinished(request) {
    const rec = this.byRequest.get(request);
    if (!rec || !this.recording) return;
    rec.finishedAtMs = this.now();
    rec.timing = request.timing();
  }

  onFailed(request) {
    const rec = this.byRequest.get(request);
    if (!rec || !this.recording) return;
    rec.failure = request.failure()?.errorText ?? 'unknown failure';
    rec.finishedAtMs = this.now();
    rec.timing = request.timing();
    if (rec === this.watch.jackpot) this.jackpotSettled(rec);
  }

  onTarget(targetInfo) {
    const known = this.targets.get(targetInfo.targetId);
    if (known) {
      if (targetInfo.url && !known.urls.includes(targetInfo.url)) known.urls.push(targetInfo.url);
      return;
    }
    if (this.recording) {
      this.targets.set(targetInfo.targetId, { type: targetInfo.type, urls: targetInfo.url ? [targetInfo.url] : [],
        firstSeenAtMs: this.now() });
    }
  }

  // Requests our own CDP session saw but Playwright did not report (Playwright drops data: URLs, for one), matched as a
  // multiset on (method, url): a URL requested twice but reported once still yields one extra record.
  mergeCdpOnly() {
    const remaining = new Map();
    const take = (key) => {
      const left = remaining.get(key) ?? 0;
      if (left > 0) remaining.set(key, left - 1);
      return left > 0;
    };
    for (const r of this.requests) {
      const key = `${r.resourceType === 'websocket' ? 'WS' : r.method} ${r.url}`;
      remaining.set(key, (remaining.get(key) ?? 0) + 1);
    }
    for (const c of this.cdpRequests) {
      if (take(`${c.method} ${c.url}`)) continue;
      const failure = this.cdpFailures.get(c.requestId);
      this.requests.push(newRecord({ seq: ++this.seq, source: 'cdp-only', url: c.url, method: c.method,
        resourceType: String(c.type || 'other').toLowerCase(), requestedAtMs: c.atMs,
        failure: failure ? (failure.blockedReason ? `blocked:${failure.blockedReason}` : failure.errorText) : null }));
    }
    for (const s of this.cdpSockets) {
      if (take(`WS ${s.url}`)) continue;
      this.requests.push(newRecord({ seq: ++this.seq, source: 'cdp-only', url: s.url, method: 'GET',
        resourceType: 'websocket', requestedAtMs: s.atMs }));
    }
  }
}

// ---------------------------------------------------------------------------------------------------------- the run
async function run(cfg, rec, facts) {
  facts.gateProbe = await probeGate(cfg.baseUrl);
  const browser = await chromium.launch({ headless: true, args: cfg.launchArgs });
  try {
    facts.browserVersion = browser.version();
    facts.webgl = await probeWebGl(browser).catch((e) => ({ error: firstLine(e) }));

    // Every target the browser creates from now on (pages, frames, workers of any kind), seen from the browser itself.
    const browserSession = await browser.newBrowserCDPSession();
    browserSession.on('Target.targetCreated', (e) => rec.onTarget(e.targetInfo));
    browserSession.on('Target.targetInfoChanged', (e) => rec.onTarget(e.targetInfo));
    await browserSession.send('Target.setDiscoverTargets', { discover: true });

    const context = await browser.newContext({
      httpCredentials: cfg.credentials ?? undefined,
      serviceWorkers: 'allow',   // a registration must really happen, so that the check can see it
      viewport: { width: 1280, height: 720 },
    });
    context.on('request', (r) => rec.onRequest(r));
    context.on('response', (r) => rec.onResponse(r));
    context.on('requestfinished', (r) => rec.onFinished(r));
    context.on('requestfailed', (r) => rec.onFailed(r));
    context.on('console', (m) => {
      const loc = m.location();
      rec.note({ kind: 'console', type: m.type(), text: m.text(), worker: Boolean(m.worker()),
        location: loc?.url ? `${redactUrl(loc.url)}:${loc.lineNumber}` : null });
    });
    context.on('weberror', (e) => {
      const err = e.error();
      const entry = { kind: 'pageerror', text: `${err.name}: ${err.message}`, stack: err.stack ?? null };
      if (rec.recording) rec.pageErrors.push({ atMs: rec.now(), ...entry });
      rec.note(entry);
    });
    context.on('serviceworker', (w) => {
      if (rec.recording) rec.serviceWorkers.push({ atMs: rec.now(), url: w.url() });
      rec.note({ kind: 'serviceworker', text: `service worker started: ${redactUrl(w.url())}` });
    });

    // securitypolicyviolation events from every frame of every page, reported through a binding (CDP-injected, so the
    // page's own CSP does not apply to it).
    await context.exposeBinding('__e2eReportCspViolation', (source, v) => {
      if (!rec.recording) return;
      const entry = { kind: 'csp-event', frame: redactUrl(source.frame?.url() ?? ''), ...v };
      rec.cspEvents.push({ atMs: rec.now(), ...entry });
      rec.note(entry);
    });
    await context.addInitScript(() => {
      window.addEventListener('securitypolicyviolation', (e) => {
        const reportViolation = window.__e2eReportCspViolation;
        if (typeof reportViolation === 'function') {
          reportViolation({ effectiveDirective: e.effectiveDirective, violatedDirective: e.violatedDirective,
            blockedURI: e.blockedURI, sourceFile: e.sourceFile, lineNumber: e.lineNumber, disposition: e.disposition,
            sample: e.sample });
        }
      }, true);
    });

    context.on('page', (page) => {
      page.on('websocket', (ws) => {
        if (!rec.recording) return;
        const socket = newRecord({ seq: ++rec.seq, source: 'page', url: ws.url(), method: 'GET',
          resourceType: 'websocket', requestedAtMs: rec.now() });
        rec.requests.push(socket);
        ws.on('socketerror', (error) => {
          if (rec.recording && !socket.failure) socket.failure = `websocket error: ${String(error).slice(0, 200)}`;
        });
      });
      page.on('framenavigated', (frame) => {
        if (frame === page.mainFrame() && rec.recording) rec.mainFrameUrls.push({ atMs: rec.now(), url: frame.url() });
      });
      page.on('dialog', (d) => {
        rec.note({ kind: 'dialog', type: d.type(), text: d.message() });
        d.dismiss().catch(() => {});
      });
      page.on('crash', () => {
        if (rec.recording) rec.crashes.push({ atMs: rec.now() });
        rec.note({ kind: 'crash', text: 'page crashed' });
        rec.jackpotSettled(null);
      });
    });

    const page = await context.newPage();
    // Our own CDP view of the page's network: what Playwright filters out (data: URLs) or never surfaces.
    const cdp = await context.newCDPSession(page);
    cdp.on('Network.requestWillBeSent', (e) => {
      if (rec.recording) {
        rec.cdpRequests.push({ requestId: e.requestId, url: e.request.url, method: e.request.method, type: e.type,
          atMs: rec.now() });
      }
    });
    cdp.on('Network.loadingFailed', (e) => {
      rec.cdpFailures.set(e.requestId, { errorText: e.errorText, blockedReason: e.blockedReason ?? null });
    });
    cdp.on('Network.webSocketCreated', (e) => {
      if (rec.recording) rec.cdpSockets.push({ url: e.url, atMs: rec.now() });
    });
    await cdp.send('Network.enable');

    // -------------------------------------------------------------------------------------------- navigate, wait
    rec.startNavigationClock();
    facts.navigationStartedAt = new Date().toISOString();
    const navigation = page.goto(cfg.baseUrl, { waitUntil: 'commit', timeout: JACKPOT_WAIT_MS }).catch((e) => {
      facts.navigationError = firstLine(e);
      rec.jackpotSettled(null);
    });
    const deadline = timer(JACKPOT_WAIT_MS - rec.now());
    await Promise.race([rec.jackpotAnswered, deadline.done]);
    deadline.cancel();
    await navigation;
    const jackpot = rec.watch.jackpot;
    facts.jackpotWait = { answered: Boolean(jackpot && (jackpot.status !== null || jackpot.failure)),
      waitedUntilMs: rec.now() };

    if (facts.jackpotWait.answered) {
      facts.screenshots.afterJackpot = await screenshot(page, cfg, 'after-jackpot.png', facts);
      // Idle: what the client keeps doing by itself after the login screen.
      const startMs = jackpot.respondedAtMs ?? jackpot.finishedAtMs;
      facts.idle = { startMs, endMs: startMs + IDLE_MS };
      await sleep(facts.idle.endMs - rec.now());
    }

    facts.registrations = await withTimeout(page.evaluate(async () => {
      if (!('serviceWorker' in navigator)) return { available: false, scopes: [] };
      const registrations = await navigator.serviceWorker.getRegistrations();
      return { available: true, scopes: registrations.map((r) => r.scope) };
    }), STEP_TIMEOUT_MS, 'getRegistrations').catch((e) => ({ error: firstLine(e) }));
    facts.screenshots.end = await screenshot(page, cfg, 'end.png', facts);
    facts.endedAtMs = rec.now();
    await withTimeout(Promise.allSettled([...rec.pendingBodies]), 5000, 'reading API answers').catch((e) => {
      facts.notes.push(firstLine(e));
    });
  } finally {
    rec.recording = false;
    await browser.close().catch(() => {});
  }
}

// Information only, not a browser request: how the origin answers WITHOUT credentials (401 = the lab gate is up), so a
// green run says whether it went through the gate.
async function probeGate(url) {
  try {
    const res = await fetch(url, { redirect: 'manual', signal: AbortSignal.timeout(10_000) });
    await res.body?.cancel();
    return { status: res.status, meaning: res.status === 401 ? 'gate up: challenged without credentials' : 'no gate challenge' };
  } catch (e) {
    return { error: firstLine(e) };
  }
}

async function probeWebGl(browser) {
  // A throwaway context, before anything is recorded: the client renders with WebGL and cannot boot without it.
  const context = await browser.newContext();
  try {
    const page = await context.newPage();
    return await page.evaluate(() => {
      const canvas = document.createElement('canvas');
      const gl = canvas.getContext('webgl2') || canvas.getContext('webgl');
      if (!gl) return { available: false };
      const info = gl.getExtension('WEBGL_debug_renderer_info');
      return { available: true, version: gl.getParameter(gl.VERSION),
        renderer: info ? gl.getParameter(info.UNMASKED_RENDERER_WEBGL) : gl.getParameter(gl.RENDERER) };
    });
  } finally {
    await context.close();
  }
}

async function screenshot(page, cfg, name, facts) {
  const file = path.join(cfg.artifactsDir, name);
  try {
    await page.screenshot({ path: file, fullPage: true, timeout: STEP_TIMEOUT_MS });
    return file;
  } catch (e) {
    facts.notes.push(`screenshot ${name}: ${firstLine(e)}`);
    return null;
  }
}

// ------------------------------------------------------------------------------------------------------- assertions
function evaluate(cfg, rec, facts) {
  const results = [];
  const check = (id, title, failures, extra = {}) => results.push({ id, title, ok: failures.length === 0, failures, ...extra });
  const skip = (id, title, reason) => results.push({ id, title, ok: null, skipped: reason, failures: [] });
  const reqs = rec.requests;
  const idle = facts.idle;
  for (const r of reqs) {
    r.phase = !idle || r.requestedAtMs === null || r.requestedAtMs < idle.startMs ? 'boot'
      : r.requestedAtMs <= idle.endMs ? 'idle' : 'after';
  }
  const urlOf = (r) => parseUrl(r.url);
  const targets = [...rec.targets.values()];
  const describeTarget = (t) => `${t.type} ${t.urls.map(redactUrl).join(' -> ') || '(no url)'}`;

  // A request the CSP blocks never reaches the network log (Chromium refuses it before creating it — seen in the
  // self-test): the CSP event's blockedURI is the only trace of the attempt, so it counts as a request here.
  const blockedAttempts = rec.cspEvents.filter((e) => /^(https?|wss?|data|blob)(:|$)/i.test(e.blockedURI ?? ''))
    .map((e) => ({ url: e.blockedURI, what: `attempt blocked by CSP (${e.effectiveDirective}): ${redactUrl(e.blockedURI)}` }));

  // origin: every URL the browser touched — requests, websockets, frame and worker targets, main-frame navigations, and
  // attempts the CSP blocked.
  {
    const touched = [
      ...reqs.map((r) => ({ url: r.url, what: describe(r) })),
      ...targets.flatMap((t) => t.urls.map((url) => ({ url, what: `target ${t.type} ${redactUrl(url)}` }))),
      ...rec.mainFrameUrls.map((n) => ({ url: n.url, what: `main frame navigated to ${redactUrl(n.url)}` })),
      ...blockedAttempts.filter((a) => /^(https?|wss?):/i.test(a.url)),
    ];
    const foreign = [];
    for (const t of touched) {
      const u = parseUrl(t.url);
      if (u && ['about:', 'chrome-error:', 'data:', 'blob:'].includes(u.protocol)) continue; // data:, blob: -> data-blob
      if (!u || networkOrigin(u) !== cfg.baseOrigin) {
        foreign.push(`${t.what}${u?.hostname.endsWith('.invalid') ? '   <- .invalid host' : ''}`);
      }
    }
    check('origin', `every URL the browser touched is on ${cfg.baseOrigin}`,
      foreign.length ? [`${foreign.length} URL(s) off the origin:\n${list(foreign, (x) => x)}`] : []);
  }

  // data: and blob: (Playwright never reports data: URLs; our CDP session does).
  {
    const allowed = (url) => DATA_BLOB_ALLOWLIST.some((a) => a.pattern.test(url));
    const bad = reqs.filter((r) => /^(data|blob):/i.test(r.url) && !allowed(r.url));
    const badTargets = targets.filter((t) => t.urls.some((x) => /^(data|blob):/i.test(x) && !allowed(x)));
    const badAttempts = blockedAttempts.filter((a) => /^(data|blob)(:|$)/i.test(a.url)); // CSP reports just "data"/"blob"
    const failures = [];
    if (bad.length) failures.push(`${bad.length} data:/blob: request(s) without justification:\n${list(bad, describe)}`);
    if (badTargets.length) failures.push(`${badTargets.length} target(s) loaded from data:/blob:\n${list(badTargets, describeTarget)}`);
    if (badAttempts.length) failures.push(`${badAttempts.length} data:/blob: attempt(s) blocked by CSP:\n${list(badAttempts, (a) => a.what)}`);
    check('data-blob', 'no data: or blob: request (allowlist: empty)', failures);
  }

  // blind spots: a target whose requests the harness cannot see makes "only our origin" unprovable.
  {
    const blind = targets.filter((t) => BLIND_TARGET_TYPES.has(t.type));
    check('blind-spot', 'no shared worker (its requests would be invisible to the harness)',
      blind.length ? [`${blind.length} unobservable target(s):\n${list(blind, describeTarget)}`] : []);
  }

  // the three config calls: answered 200, JSON, success code.
  const api = (name, label, rule) => {
    const r = rec.watch[name];
    if (!r) return [`${label} was never requested`];
    if (r.status === null) return [`${label} got no answer (${r.failure ?? 'none before the end'}): ${describe(r)}`];
    const failures = [];
    if (r.status !== 200) failures.push(`${label} answered ${r.status}, expected 200: ${describe(r)}`);
    const body = rec.bodies.get(r);
    if (body === undefined) failures.push(`${label}: body not read`);
    else if (body instanceof Error) failures.push(`${label}: body unreadable: ${body.message}`);
    else {
      const json = parseJson(body);
      if (!json.ok) failures.push(`${label}: body is not JSON (${json.error}): ${JSON.stringify(body.slice(0, 200))}`);
      else failures.push(...rule(json.value).map((m) => `${label}: ${m}`));
    }
    return failures;
  };
  const isObject = (v) => v !== null && typeof v === 'object' && !Array.isArray(v);
  check('regdis', 'distributor?command=regdis answers 200, JSON, status 0',
    api('regdis', 'regdis', (j) => (j?.status === 0 ? [] : [`status is ${JSON.stringify(j?.status)}, expected 0`])));
  check('get-bid', 'acs?command=get-bid answers 200, JSON, status 0, data.config.livestreamConfigs present',
    api('getBid', 'get-bid', (j) => {
      const m = [];
      if (j?.status !== 0) m.push(`status is ${JSON.stringify(j?.status)}, expected 0`);
      // BEConfigLoaderView.ts:359-360 dereferences livestreamConfigs unconditionally: missing => TypeError, boot stops.
      if (!isObject(j?.data?.config?.livestreamConfigs)) m.push('data.config.livestreamConfigs is missing or not an object');
      return m;
    }));
  check('jackpot', 'gameapi/public/jackpot/all answers 200, JSON, code 0',
    api('jackpot', 'jackpot/all', (j) => (j?.code === 0 ? [] : [`code is ${JSON.stringify(j?.code)}, expected 0`])));

  // order: regdis < get-bid < jackpot/all (BEConfigLoaderView.loadConfig -> parseConfig, ts:275-313 and 444-479).
  {
    const { regdis, getBid, jackpot } = rec.watch;
    const missing = [['regdis', regdis], ['get-bid', getBid], ['jackpot/all', jackpot]].filter(([, r]) => !r).map(([n]) => n);
    const failures = [];
    if (missing.length) failures.push(`cannot establish the order: ${missing.join(', ')} never requested`);
    else if (!(regdis.seq < getBid.seq && getBid.seq < jackpot.seq)) {
      failures.push(`wrong order: regdis #${regdis.seq} at ${regdis.requestedAtMs} ms, get-bid #${getBid.seq} at ${getBid.requestedAtMs} ms, jackpot/all #${jackpot.seq} at ${jackpot.requestedAtMs} ms`);
    }
    check('order', 'regdis, then get-bid, then jackpot/all', failures);
  }

  // the chain: get-bid is built from regdis's answer (BEConfigLoaderView.ts:289-295: data.distId, data.applicationId).
  {
    const { regdis, getBid } = rec.watch;
    const body = regdis ? rec.bodies.get(regdis) : undefined;
    const json = typeof body === 'string' ? parseJson(body) : null;
    const failures = [];
    if (!regdis || !getBid) failures.push('cannot check: regdis or get-bid was never requested');
    else if (!json?.ok) failures.push('cannot check: regdis gave no JSON answer');
    else {
      const q = urlOf(getBid).searchParams;
      const { distId, applicationId } = isObject(json.value?.data) ? json.value.data : {};
      if (distId === undefined || applicationId === undefined) failures.push('regdis has no data.distId / data.applicationId');
      else if (q.get('distId') !== String(distId) || q.get('appId') !== String(applicationId)) {
        failures.push(`get-bid asked distId=${q.get('distId')} appId=${q.get('appId')}, regdis answered distId=${distId} applicationId=${applicationId}`);
      }
    }
    check('config-chain', "get-bid carries regdis's distId and applicationId", failures);
  }

  // the wait itself.
  {
    const why = [facts.navigationError && `navigation failed: ${facts.navigationError}`, rec.crashes.length && 'page crashed']
      .filter(Boolean).join('; ');
    check('jackpot-wait', `jackpot/all answered within ${JACKPOT_WAIT_MS / 1000} s of navigation start`,
      facts.jackpotWait?.answered ? [] : [`no jackpot/all answer within ${JACKPOT_WAIT_MS / 1000} s${why ? ` (${why})` : ''}`]);
  }

  // timing: the login screen came from parsing the config, not from the 10 s failsafe. The failsafe's clock starts in
  // LobbyViewController.start(), which arms the 10 s tween and then calls load(), whose first act is the regdis request
  // (LobbyViewController.ts:718-729 -> BEConfigLoaderView.ts:275-285). So regdis is the failsafe's start, not the
  // navigation: everything before it is asset download and engine start-up (first real run: regdis at 10,068 ms after
  // navigation under software WebGL, jackpot/all 214 ms later).
  {
    const j = rec.watch.jackpot;
    const r = rec.watch.regdis;
    let failures = [];
    if (!j) failures = ['jackpot/all was never requested'];
    else if (!r) failures = ['regdis was never requested: the failsafe start cannot be placed'];
    else if (!(j.requestedAtMs - r.requestedAtMs < FAILSAFE_MS)) {
      failures = [`jackpot/all requested ${j.requestedAtMs - r.requestedAtMs} ms after regdis (limit ${FAILSAFE_MS} ms): the failsafe may be what showed the login screen`];
    }
    check('jackpot-timing', `jackpot/all requested less than ${FAILSAFE_MS / 1000} s after regdis (the failsafe's start)`,
      failures, { requestedAtMs: j?.requestedAtMs ?? null, afterRegdisMs: j && r ? j.requestedAtMs - r.requestedAtMs : null });
  }

  // CSP: events from the page, console lines, requests blocked by CSP. Chromium 153 words some violations "Refused to ..."
  // and others "... violates the following Content Security Policy directive ..." (inline script: only the latter).
  {
    const refused = rec.console.filter((c) => c.kind === 'console' && /Refused to |Content Security Policy/i.test(c.text));
    const blocked = reqs.filter((r) => /csp/i.test(r.failure ?? ''));
    const blockedCdp = [...rec.cdpFailures.values()].filter((f) => f.blockedReason === 'csp');
    const failures = [];
    if (rec.cspEvents.length) {
      failures.push(`${rec.cspEvents.length} securitypolicyviolation event(s):\n${list(rec.cspEvents,
        (e) => `${e.effectiveDirective} blocked ${redactUrl(e.blockedURI || '(empty)')} at ${redactUrl(e.sourceFile || e.frame)}:${e.lineNumber}`)}`);
    }
    if (refused.length) failures.push(`${refused.length} CSP console line(s):\n${list(refused, (c) => c.text.slice(0, 300))}`);
    if (blocked.length || blockedCdp.length) {
      failures.push(`${Math.max(blocked.length, blockedCdp.length)} request(s) blocked by CSP${blocked.length ? `:\n${list(blocked, describe)}` : ''}`);
    }
    check('csp', '0 CSP violations', failures);
  }

  // The CSP is really there: without an enforced policy, "0 CSP violations" proves nothing.
  {
    const base = parseUrl(cfg.baseUrl);
    const doc = [...rec.documents].reverse().find((d) => d.rec.status === 200 && networkOrigin(urlOf(d.rec)) === cfg.baseOrigin);
    const served = servedCsp(doc);
    const enforced = [...served.header, ...served.meta].map(parsePolicy);
    const failures = [];
    const offending = (tokens, keywords, schemes) => tokens.filter((t) => !keywords.has(t.toLowerCase())
      && !(isOwnHostSource(t, base) && schemes.test(t)));
    const restricted = (names, keywords, schemes) => {
      // Some enforced policy must restrict it: its first present directive among `names` allows only the origin.
      const verdicts = enforced.map((p) => {
        const name = names.find((n) => p.has(n));
        return name ? { name, bad: offending(p.get(name), keywords, schemes) } : null;
      }).filter(Boolean);
      return { ok: verdicts.some((v) => v.bad.length === 0), verdicts };
    };
    if (!doc) failures.push('no 200 document from the origin: no CSP to inspect');
    else if (doc.error) failures.push(`could not read the document's headers: ${doc.error}`);
    else if (!enforced.length) {
      failures.push(served.reportOnly.length ? 'only Content-Security-Policy-Report-Only is served: nothing is enforced'
        : 'no Content-Security-Policy (header or <meta>) on the document: "0 CSP violations" would prove nothing');
    } else {
      const connect = restricted(['connect-src', 'default-src'], CONNECT_SRC_KEYWORDS, /^(https?|wss?):/i);
      if (!connect.ok) {
        failures.push(connect.verdicts.length
          ? `connections are not limited to the origin: ${connect.verdicts.map((v) => `${v.name} also allows ${v.bad.join(' ')}`).join('; ')}`
          : 'no connect-src or default-src: connections are unrestricted');
      }
      // <script> elements and inline event handlers: each falls back to script-src, then default-src.
      for (const names of [['script-src-elem', 'script-src', 'default-src'], ['script-src-attr', 'script-src', 'default-src']]) {
        const script = restricted(names, SCRIPT_SRC_KEYWORDS, /^https?:/i);
        if (!script.ok) {
          failures.push(script.verdicts.length
            ? `scripts are not limited to the origin without inline script: ${script.verdicts.map((v) => `${v.name} also allows ${v.bad.join(' ')}`).join('; ')}`
            : 'no script-src or default-src: scripts are unrestricted');
        }
      }
    }
    check('csp-present', "an enforced CSP limits connect-src and script-src to the origin ('self'), no inline script",
      [...new Set(failures)], { served });
  }

  // uncaught errors and crashes.
  check('page-errors', '0 uncaught page errors, no crash', [
    ...(rec.pageErrors.length ? [`${rec.pageErrors.length} uncaught error(s):\n${list(rec.pageErrors, (e) => e.text.slice(0, 300))}`] : []),
    ...(rec.crashes.length ? [`the page crashed ${rec.crashes.length} time(s)`] : []),
  ]);

  // HTTP errors, and requests that never got an HTTP answer.
  {
    const bad = reqs.filter((r) => r.status !== null && r.status >= 400);
    check('http-errors', '0 responses with status >= 400', bad.length ? [`${bad.length} response(s) >= 400:\n${list(bad, describe)}`] : []);
    // net::ERR_ABORTED is the page cancelling its own request (an element removed, abort(), a timeout): listed in the
    // summary, not failed — the client destroys its intro VideoPlayer in browsers (BEConfigLoaderView.ts:163-165).
    const failed = reqs.filter((r) => r.failure && r.failure !== ABORTED);
    check('failed-requests', '0 requests that failed without an HTTP answer (net::ERR_ABORTED listed apart)',
      failed.length ? [`${failed.length} failed request(s):\n${list(failed, describe)}`] : [],
      { aborted: reqs.filter((r) => r.failure === ABORTED).map(describe) });
  }

  // service worker: none registered, none started, no request made or answered by one.
  {
    const failures = [];
    const regs = facts.registrations;
    if (!regs || regs.error) failures.push(`could not read navigator.serviceWorker.getRegistrations(): ${regs?.error ?? 'not reached'}`);
    else if (!regs.available) failures.push('navigator.serviceWorker is unavailable: cannot prove that none is registered');
    else if (regs.scopes.length) failures.push(`${regs.scopes.length} registration(s): ${regs.scopes.map(redactUrl).join(', ')}`);
    if (rec.serviceWorkers.length) failures.push(`${rec.serviceWorkers.length} service worker(s) started: ${rec.serviceWorkers.map((w) => redactUrl(w.url)).join(', ')}`);
    const swTargets = targets.filter((t) => t.type === 'service_worker');
    if (swTargets.length) failures.push(`${swTargets.length} service_worker target(s): ${swTargets.map(describeTarget).join(', ')}`);
    const swRequests = reqs.filter((r) => r.source === 'service-worker' || r.fromServiceWorker);
    if (swRequests.length) failures.push(`${swRequests.length} request(s) made or answered by a service worker:\n${list(swRequests, describe)}`);
    check('service-worker', 'no service worker registered, started or answering', failures);
  }

  // tracking is off: nothing is POSTed to a tracking URL (TrackingManager.sendSimpleHttpPost).
  {
    const posts = reqs.filter((r) => r.method === 'POST' && /track/i.test(pathOf(urlOf(r))));
    check('tracking', 'no POST to a tracking URL', posts.length ? [`${posts.length} tracking POST(s):\n${list(posts, describe)}`] : []);
  }

  // idle: what the client does by itself during the 70 s after the jackpot/all answer.
  const pollTitle = `idle ${IDLE_MS / 1000} s: bundle_config requested at most ${MAX_IDLE_BUNDLE_CONFIG} times`;
  const restTitle = `idle ${IDLE_MS / 1000} s: no other REST request`;
  if (!idle) {
    const reason = 'not run: jackpot/all was never answered';
    skip('idle-bundle-config', pollTitle, reason);
    skip('idle-rest', restTitle, reason);
  } else {
    const inIdle = reqs.filter((r) => r.phase === 'idle');
    const polls = inIdle.filter((r) => isBundleConfig(urlOf(r)));
    check('idle-bundle-config', pollTitle,
      polls.length > MAX_IDLE_BUNDLE_CONFIG ? [`bundle_config requested ${polls.length} times while idle:\n${list(polls, describe)}`] : [],
      { count: polls.length });
    const rest = inIdle.filter((r) => {
      const u = urlOf(r);
      if (!u || isBundleConfig(u)) return false;
      return REST_PATH.test(u.pathname) || !['GET', 'HEAD'].includes(r.method) || u.searchParams.has('command');
    });
    check('idle-rest', restTitle, rest.length ? [`${rest.length} REST request(s) while idle:\n${list(rest, describe)}`] : [],
      { count: rest.length });
  }

  // the check saw data.
  check('saw-data', `at least ${MIN_REQUESTS} requests recorded`,
    reqs.length >= MIN_REQUESTS ? [] : [`only ${reqs.length} request(s) recorded: the client did not boot, or the recorder saw nothing`],
    { count: reqs.length });
  {
    const loaded = (pred) => reqs.some((r) => r.status === 200 && pred(r));
    const missing = [];
    if (!loaded((r) => r.isNavigation && r.resourceType === 'document' && /^text\/html/i.test(r.contentType ?? '')
      && networkOrigin(urlOf(r)) === cfg.baseOrigin)) missing.push('index.html (a 200 text/html document from the origin)');
    if (!loaded((r) => isSettings(urlOf(r)))) missing.push('src/settings.<hash>.json');
    if (!loaded((r) => isBundleConfig(urlOf(r)))) missing.push('bundles/bundle_config.json');
    if (!loaded((r) => isBundleManifest(urlOf(r)))) missing.push('a bundle config.json (assets/<bundle>/ or bundles/<bundle>-<md5>/)');
    check('boot-files', 'index.html, settings, bundle_config and a bundle config.json loaded with 200',
      missing.length ? [`missing: ${missing.join('; ')}`] : []);
  }
  return results;
}

// ---------------------------------------------------------------------------------------------------------- output
function summarize(cfg, rec, facts, results, harnessError) {
  const failed = results.filter((r) => r.ok === false);
  const verdict = !harnessError && failed.length === 0 && results.length > 0 ? 'PASS' : 'FAIL';
  const tally = (items, key) => items.reduce((acc, x) => {
    const k = key(x);
    acc[k] = (acc[k] ?? 0) + 1;
    return acc;
  }, {});
  const apiCall = (r) => {
    if (!r) return null;
    const body = rec.bodies.get(r);
    return { url: redactUrl(r.url), requestedAtMs: r.requestedAtMs, respondedAtMs: r.respondedAtMs, status: r.status,
      failure: r.failure, body: typeof body === 'string' ? body.slice(0, BODY_LIMIT) : body ? `unreadable: ${body.message}` : null };
  };
  return {
    verdict,
    failed: failed.map((r) => r.id),
    skipped: results.filter((r) => r.skipped).map((r) => r.id),
    harnessError,
    baseUrl: cfg.baseUrl,
    gateCredentials: cfg.credentials ? 'provided' : 'none',
    gateProbe: facts.gateProbe,
    startedAt: cfg.startedAt.toISOString(),
    navigationStartedAt: facts.navigationStartedAt,
    navigationError: facts.navigationError,
    environment: { playwright: cfg.playwrightVersion, image: cfg.image, browser: facts.browserVersion, webgl: facts.webgl },
    limits: { jackpotWaitMs: JACKPOT_WAIT_MS, failsafeMs: FAILSAFE_MS, idleMs: IDLE_MS,
      maxIdleBundleConfig: MAX_IDLE_BUNDLE_CONFIG, minRequests: MIN_REQUESTS },
    timings: {
      regdis: apiCall(rec.watch.regdis),
      getBid: apiCall(rec.watch.getBid),
      jackpot: apiCall(rec.watch.jackpot),
      jackpotWait: facts.jackpotWait,
      idle: facts.idle,
      endedAtMs: facts.endedAtMs,
    },
    counts: {
      requests: rec.requests.length,
      bySource: tally(rec.requests, (r) => r.source),
      byResourceType: tally(rec.requests, (r) => r.resourceType),
      byStatus: tally(rec.requests, (r) => (r.status === null ? (r.failure ? 'failed' : 'no-answer') : String(r.status))),
      byPhase: tally(rec.requests, (r) => r.phase),
      byOrigin: tally(rec.requests, (r) => networkOrigin(parseUrl(r.url)) ?? (parseUrl(r.url)?.protocol ?? 'unparsable')),
      mainFrameNavigations: rec.mainFrameUrls.length,
      consoleMessages: rec.console.filter((c) => c.kind === 'console').length,
      cspEvents: rec.cspEvents.length,
      pageErrors: rec.pageErrors.length,
      targetsByType: tally([...rec.targets.values()], (t) => t.type),
    },
    targets: [...rec.targets.values()].map((t) => ({ type: t.type, urls: t.urls.map(redactUrl), firstSeenAtMs: t.firstSeenAtMs })),
    serviceWorkerRegistrations: facts.registrations,
    pendingAtEnd: rec.requests.filter((r) => r.status === null && !r.failure && r.source !== 'cdp-only'
      && r.resourceType !== 'websocket').map(describe),
    notes: facts.notes,
    assertions: results,
  };
}

async function writeArtifacts(cfg, rec, facts, summary) {
  const dir = cfg.artifactsDir;
  const files = {
    requests: path.join(dir, 'requests.jsonl'),
    console: path.join(dir, 'console.jsonl'),
    summary: path.join(dir, 'summary.json'),
  };
  const lines = (items) => items.map((x) => JSON.stringify(x)).join('\n') + (items.length ? '\n' : '');
  await fs.writeFile(files.requests, lines(rec.requests.map((r) => ({ ...r, url: redactUrl(r.url) }))));
  await fs.writeFile(files.console, lines(rec.console));
  summary.artifacts = { dir, ...files, screenshotAfterJackpot: facts.screenshots.afterJackpot ?? null,
    screenshotEnd: facts.screenshots.end ?? null };
  await fs.writeFile(files.summary, `${JSON.stringify(summary, null, 2)}\n`);
}

function report(summary) {
  const out = [];
  const env = summary.environment;
  const t = summary.timings;
  const gate = summary.gateProbe;
  out.push(`boot-to-login ${summary.baseUrl} (gate credentials: ${summary.gateCredentials}; without them the origin answers ${gate?.status ?? gate?.error ?? '-'}${gate?.meaning ? `: ${gate.meaning}` : ''})`);
  out.push(`  ${env.browser ? `chromium ${env.browser}` : 'no browser'} · playwright ${env.playwright} · WebGL: ${env.webgl?.available ? env.webgl.renderer : JSON.stringify(env.webgl)}`);
  out.push(`  ${summary.counts.requests} requests · regdis at ${t.regdis?.requestedAtMs ?? '-'} ms · get-bid at ${t.getBid?.requestedAtMs ?? '-'} ms · jackpot/all requested at ${t.jackpot?.requestedAtMs ?? '-'} ms, answered at ${t.jackpot?.respondedAtMs ?? '-'} ms (after navigation start)`);
  for (const a of summary.assertions) {
    const mark = a.ok === true ? 'ok  ' : a.ok === false ? 'FAIL' : 'skip';
    out.push(`  ${mark} ${a.id.padEnd(18)} ${a.title}${a.skipped ? ` (${a.skipped})` : ''}`);
    for (const f of a.failures) out.push(f.split('\n').map((l) => `         ${l}`).join('\n'));
  }
  if (summary.harnessError) out.push(`  harness error: ${summary.harnessError}`);
  for (const n of summary.notes) out.push(`  note: ${n}`);
  const aborted = summary.assertions.find((a) => a.id === 'failed-requests')?.aborted ?? [];
  if (aborted.length) out.push(`  note: ${aborted.length} request(s) cancelled by the page (net::ERR_ABORTED, not a failure):\n${list(aborted, (x) => x).split('\n').map((l) => `    ${l}`).join('\n')}`);
  if (summary.counts.mainFrameNavigations > 1) out.push(`  note: the main frame navigated ${summary.counts.mainFrameNavigations} times (a reload or redirect during boot)`);
  out.push(`  artifacts: ${summary.artifacts.dir}`);
  for (const [k, v] of Object.entries(summary.artifacts)) if (k !== 'dir') out.push(`    ${k}: ${v ?? '(none)'}`);
  const failedCount = summary.failed.length;
  out.push(`VERDICT: ${summary.verdict} (${failedCount} of ${summary.assertions.length} checks failed${summary.skipped.length ? `, ${summary.skipped.length} not run` : ''}${summary.harnessError ? ', harness error' : ''})`);
  console.log(out.join('\n'));
}

// ------------------------------------------------------------------------------------------------------------ main
async function main() {
  const cfg = readConfig();
  if (cfg.errors.length) {
    for (const e of cfg.errors) console.error(`misconfiguration: ${e}`);
    return 2;
  }
  await fs.mkdir(cfg.artifactsDir, { recursive: true });
  const rec = new Recorder();
  const facts = { gateProbe: null, browserVersion: null, webgl: null, navigationStartedAt: null, navigationError: null,
    jackpotWait: null, idle: null, registrations: null, endedAtMs: null, screenshots: {}, notes: [] };
  let harnessError = null;
  try {
    await run(cfg, rec, facts);
  } catch (e) {
    harnessError = firstLine(e);
  }
  rec.mergeCdpOnly();
  const results = harnessError && !rec.navigated ? [] : evaluate(cfg, rec, facts);
  const summary = summarize(cfg, rec, facts, results, harnessError);
  await writeArtifacts(cfg, rec, facts, summary);
  report(summary);
  return summary.verdict === 'PASS' ? 0 : 1;
}

process.exitCode = await main();
