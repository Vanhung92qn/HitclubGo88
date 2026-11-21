#!/usr/bin/env node
// The admin's Slot section, step C (docs/THIET-KE-ADMIN-SLOT.md §9): after a game's flow has played sessions in the real web client (its runner's
// artifacts hold every frame the client heard, messages.json), the admin signs in to the admin host's own page, opens "Slot → Lịch sử lượt /
// phiên", picks the game, opens each session the client played and reads every step's grid as the page draws it (each cell's data-code: the
// client's own code, docs §8.1) — row by row from the top. Each must be the frame the client drew for that step (mx: by reel, row 0 on top,
// cc-common SlotUtils.ts:110-117), cell for cell. A step the page draws no grid for (a pick, an option, Na Tra's Luyện Công) is counted apart.
// A screenshot of every replay goes to the artifacts.
//
// Run by a cc30 runner after its flow when E2E_SLOT_ADMIN=1 (e2e/natra-local.mjs and its kin), with the runner's environment:
//   E2E_ADMIN_URL, E2E_ADMIN_USER, E2E_ADMIN_PASSWORD, E2E_ADMIN_OTPAUTH   the admin host and an admin made for the run
//   E2E_ARTIFACTS_DIR                                                       the flow's artifacts (messages.json); the screenshots go there too
//   E2E_SLOT_GAME                                                           the game (gid); E2E_SLOT_REELS its reels (5; Momotaro 6)
//   E2E_CHROME                                                              Chrome, as the flows use it (default the machine's Chrome)
// Exit code: 0 = PASS · 1 = FAIL · 2 = misconfiguration.
import crypto from 'node:crypto';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from 'playwright';

const game = Number(process.env.E2E_SLOT_GAME);
const reels = Number(process.env.E2E_SLOT_REELS ?? 5);
const dir = process.env.E2E_ARTIFACTS_DIR;
if (!process.env.E2E_ADMIN_URL || !process.env.E2E_ADMIN_OTPAUTH || !dir || !game) {
  console.error('E2E_ADMIN_URL, E2E_ADMIN_USER, E2E_ADMIN_PASSWORD, E2E_ADMIN_OTPAUTH, E2E_ARTIFACTS_DIR and E2E_SLOT_GAME are required');
  process.exit(2);
}

// RFC 6238 with the otpauth URI's own parameters (SHA1, 6 digits, 30 s unless it says otherwise): e2e/coup-admin.mjs's.
function totp(uri, at = Date.now()) {
  const query = new URL(uri).searchParams;
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
  let bits = '';
  for (const c of query.get('secret').replace(/=+$/, '').toUpperCase()) bits += alphabet.indexOf(c).toString(2).padStart(5, '0');
  const key = Buffer.from(bits.match(/.{8}/g).map((byte) => parseInt(byte, 2)));
  const period = Number(query.get('period') ?? 30);
  const digits = Number(query.get('digits') ?? 6);
  const counter = Buffer.alloc(8);
  counter.writeBigUInt64BE(BigInt(Math.floor(at / 1000 / period)));
  const mac = crypto.createHmac((query.get('algorithm') ?? 'SHA1').toLowerCase(), key).update(counter).digest();
  const offset = mac[mac.length - 1] & 15;
  return String((mac.readUInt32BE(offset) & 0x7fffffff) % 10 ** digits).padStart(digits, '0');
}

// The frames the client drew, by its session id and step: mx as the frame wrote it.
const messages = JSON.parse(await fs.readFile(path.join(dir, 'messages.json'), 'utf8'));
const drawn = new Map();
for (const m of messages) {
  if (m.direction !== 'in' || (m.ev !== 'state-updated' && m.ev !== 'state-pushed') || !m.data || typeof m.data !== 'object' || !Array.isArray(m.data.mx)) continue;
  const id = m.data.id;
  if (typeof id !== 'string') continue;
  if (!drawn.has(id)) drawn.set(id, new Map());
  drawn.get(id).set(Number(m.data.v), m.data.mx.map(String));
}

// A frame's grid in screen order: row by row from the top (cell = reel × rows + row).
function screen(mx) {
  const rows = mx.length / reels;
  const out = [];
  for (let row = 0; row < rows; row++) for (let reel = 0; reel < reels; reel++) out.push(mx[reel * rows + row]);
  return out;
}

const result = { game, sessions: 0, steps: 0, cells: 0, gridless: 0, unmatched: 0, mismatches: [] };
const browser = await chromium.launch({ headless: true, executablePath: process.env.E2E_CHROME ?? 'C:/Program Files/Google/Chrome/Application/chrome.exe' });
try {
  const context = await browser.newContext({ ignoreHTTPSErrors: true, viewport: { width: 1440, height: 1000 } });
  const page = await context.newPage();
  await page.goto(process.env.E2E_ADMIN_URL, { waitUntil: 'load', timeout: 60_000 });
  const signedIn = await page.evaluate(async (body) => {
    const res = await fetch('/api/admin/login', { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify(body) });
    return res.status;
  }, { username: process.env.E2E_ADMIN_USER, password: process.env.E2E_ADMIN_PASSWORD, totp: totp(process.env.E2E_ADMIN_OTPAUTH) });
  if (signedIn !== 200) throw new Error(`the admin did not sign in (${signedIn})`);
  await page.reload({ waitUntil: 'load' });

  // The page's own list: the game's plays of today, as "Lịch sử lượt / phiên" asks for them.
  await page.locator('.nav-item', { hasText: 'Lịch sử lượt / phiên' }).first().click();
  await page.locator('.sl-hero select.sl-scope').selectOption(`g:${game}`);
  await page.locator('.sl-table .sl-row').first().waitFor({ timeout: 60_000 });
  const lines = await page.evaluate(async (gid) => {
    const res = await fetch(`/api/admin/slot/plays?games=${gid}&limit=200`, { headers: { Accept: 'application/json' } })
    return (await res.json()).page.lines.map((l) => l.id)
  }, game);

  // The page shows 50 lines a page: the first page is what the flow played today.
  for (let i = 0; i < Math.min(lines.length, 50); i++) {
    const session = await page.evaluate(async (id) => (await fetch(`/api/admin/slot/sessions/${id}`, { headers: { Accept: 'application/json' } })).json(), lines[i]);
    const frames = drawn.get(session.publicId);
    if (!frames) {
      result.unmatched++;
      continue;
    }

    // Open the line on the page, as the admin does.
    await page.locator('.sl-table .sl-row').nth(i).click();
    await page.locator('.sl-drawer .sl-steps > li').first().waitFor({ timeout: 30_000 });
    const steps = await page.locator('.sl-drawer .sl-steps > li').evaluateAll((items) =>
      items.map((li) => ({
        head: li.querySelector('.sl-step-head b')?.textContent ?? '',
        cells: Array.from(li.querySelectorAll('.sl-grid [data-code]')).map((c) => c.getAttribute('data-code')),
      })));
    await page.screenshot({ path: path.join(dir, `slot-admin-${game}-session-${session.id}.png`), fullPage: false });
    result.sessions++;
    steps.forEach((step, k) => {
      const version = k + 1;
      if (step.cells.length === 0) {
        result.gridless++;
        return;
      }
      const mx = frames.get(version);
      if (!mx) {
        result.mismatches.push({ session: session.id, version, why: 'the client heard no frame of this step', page: step.cells });
        return;
      }
      const want = screen(mx);
      result.steps++;
      result.cells += want.length;
      if (JSON.stringify(want) !== JSON.stringify(step.cells)) {
        result.mismatches.push({ session: session.id, version, head: step.head, client: want, page: step.cells });
      }
    });
    await page.locator('.sl-drawer .sl-close').click();
  }
} finally {
  await browser.close();
}

await fs.writeFile(path.join(dir, `slot-admin-${game}.json`), JSON.stringify(result, null, 1));
const pass = result.mismatches.length === 0 && result.steps > 0;
console.log(`${pass ? 'ok  ' : 'FAIL'} the admin's Slot history draws game ${game} as the client drew it: ${result.sessions} sessions, ${result.steps} steps, `
  + `${result.cells} cells compared; ${result.gridless} steps without a grid; ${result.unmatched} sessions the client did not play here; ${result.mismatches.length} mismatches`);
for (const m of result.mismatches.slice(0, 5)) console.log(`     ${JSON.stringify(m).slice(0, 400)}`);
process.exit(pass ? 0 : 1);
